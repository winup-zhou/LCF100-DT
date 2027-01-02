using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

using BveEx.Extensions;
using BveEx.Extensions.ConductorPatch;
using BveEx.Extensions.Native;
using BveEx.PluginHost;
using BveEx.PluginHost.Plugins;
using BveTypes.ClassWrappers;

using Lcf100Dt.Map;

namespace Lcf100Dt.VehicleExample
{
    /// <summary>
    /// LCF100-DT 车辆侧示例插件，只保留三项逻辑：
    ///   1. 钥匙激活：K 开关驾驶室钥匙；未激活时所有车门按钮无效，且手柄联锁为
    ///      牵引 N + 换向 N + 制动 off_brake（默认 EB），并保持到钥匙激活。
    ///      钥匙开关只能在列车停稳且手柄位于上述位置时操作；换向器只能在制动手柄
    ///      位于 reverser_brake（默认 EB）时改变，否则恢复原换向位（迁移自 CASCO 示例）。
    ///   2. 门控：直接读取 LCF100-DT.Map 的 LcfDoorInterface.DoorEnable；
    ///      零速时左右门同时使能，不监督开门方向，没有自动开关门。
    ///   3. 门控旁路：B 开关；打开后可越过门控开门，但仍要求钥匙激活和速度合格。
    ///
    /// 车门按钮：E/R 左开/关，O/I 右开/关。所有按键均为普通键盘按键
    /// （System.Windows.Forms.Keys），不占用 BVE AtsKey。
    /// 面板输出：只按 CASCO 示例插件恢复“开门允许”灯（ats313，默认值，可在
    /// LCF100VehicleExample.ini 的 [panel] dooropenallowed 配置，-1 关闭）：
    /// 门使能有效或门控旁路打开时点亮。钥匙/车门等调试状态仍只走 AssistantText。
    /// </summary>
    [Plugin(PluginType.VehiclePlugin)]
    public sealed class PluginMain : AssemblyPluginBase
    {
        private readonly INative native;
        private readonly IConductorPatchFactory patchFactory;

        private readonly Keys keySwitchKey;
        private readonly Keys bypassKey;
        private readonly Keys leftOpenKey;
        private readonly Keys leftCloseKey;
        private readonly Keys rightOpenKey;
        private readonly Keys rightCloseKey;

        private readonly bool initialKeyOn;
        private readonly bool initialBypass;
        private readonly string offBrakeSetting;
        private readonly string reverserBrakeSetting;
        private readonly double maxOpenSpeedKmh;
        private readonly int soundButtonPress;
        private readonly int soundButtonRelease;
        private readonly int soundKeyOn;
        private readonly int soundKeyOff;
        private readonly int soundBypass;
        private readonly int panelDoorOpenAllowed;
        private readonly bool logFile;
        private readonly AssistantText assistantText;

        private readonly List<int> pendingSounds = new List<int>();
        private readonly object pendingSoundLock = new object();

        private LcfConductor conductor;
        private ConductorPatch conductorPatch;
        private bool scenarioActive;
        private bool syncedOnce;
        private bool keySwitchOn;
        private bool bypassOn;
        private bool keySwitchHeld;
        private bool bypassHeld;
        private bool leftOpenHeld;
        private bool leftCloseHeld;
        private bool rightOpenHeld;
        private bool rightCloseHeld;
        private bool keyHooksAttached;
        private string lastLoggedState = "";
        private ReverserPosition lastReverserPosition;
        private bool reverserInitialized;
        private double lastReverserRejectLogMs = -1000;
        private bool startedInitialNeb;
        private double lastObservedLocation = double.NaN;
        private bool lastOutputMasked;

        public PluginMain(PluginBuilder builder) : base(builder)
        {
            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            IniFile ini = IniFile.Load(Path.Combine(dir, "LCF100VehicleExample.ini"));

            logFile = ini.GetBool("general", "logfile", true);
            keySwitchKey = ParseKey(ini.GetString("keys", "keyswitch", "K"), Keys.K);
            bypassKey = ParseKey(ini.GetString("keys", "doorbypass", "B"), Keys.B);
            leftOpenKey = ParseKey(ini.GetString("keys", "leftopen", "E"), Keys.E);
            leftCloseKey = ParseKey(ini.GetString("keys", "leftclose", "R"), Keys.R);
            rightOpenKey = ParseKey(ini.GetString("keys", "rightopen", "O"), Keys.O);
            rightCloseKey = ParseKey(ini.GetString("keys", "rightclose", "I"), Keys.I);

            initialKeyOn = ini.GetBool("key_switch", "initial_on", false);
            offBrakeSetting = ini.GetString("key_switch", "off_brake", "EB");
            reverserBrakeSetting = ini.GetString("key_switch", "reverser_brake", "EB");
            initialBypass = ini.GetBool("doors", "initialbypass", false);
            maxOpenSpeedKmh = Math.Max(0.0, ini.GetDouble("doors", "maxopenspeed", 0.5));

            soundButtonPress = ini.GetInt("sounds", "buttonpress", 16);
            soundButtonRelease = ini.GetInt("sounds", "buttonrelease", 17);
            soundKeyOn = ini.GetInt("sounds", "keyon", 18);
            soundKeyOff = ini.GetInt("sounds", "keyoff", 19);
            soundBypass = ini.GetInt("sounds", "bypass", 20);
            panelDoorOpenAllowed = ini.GetInt("panel", "dooropenallowed", 313);

            native = Extensions.GetExtension<INative>();
            patchFactory = Extensions.GetExtension<IConductorPatchFactory>();
            if (native != null) native.Started += OnStarted;
            if (ini.GetBool("general", "showdebug", true))
            {
                assistantText = new AssistantText(new Mackoy.Bvets.AssistantSettings
                {
                    Scale = 32,
                });
                BveHacker.Assistants.Items.Add(assistantText);
            }
            BveHacker.ScenarioCreated += OnScenarioCreated;
            BveHacker.ScenarioClosed += OnScenarioClosed;
            TryAttachKeyHooks();
            Log("LCF100-DT VehicleExample loaded: key switch, door enable, door bypass only.");
        }

        public override void Tick(TimeSpan elapsed)
        {
            TryAttachKeyHooks();
            if (!scenarioActive || BveHacker.Scenario == null) return;
            try
            {
                double currentLocation = BveHacker.Scenario.VehicleLocation?.Location ?? double.NaN;
                if (!double.IsNaN(lastObservedLocation)
                    && !double.IsNaN(currentLocation)
                    && Math.Abs(currentLocation - lastObservedLocation) > 100.0)
                {
                    HandleStationJump();
                }
                lastObservedLocation = currentLocation;

                bool outputMasked = LcfOutputMaskInterface.IsOutputMasked;
                if (outputMasked != lastOutputMasked)
                {
                    lastOutputMasked = outputMasked;
                    Log(outputMasked
                        ? "Output mask enabled: vehicle example ats313/LeverText/AssistantText outputs suppressed; "
                          + "controls and sounds continue"
                        : "Output mask disabled: vehicle example outputs resumed");
                }

                if (!syncedOnce)
                {
                    syncedOnce = true;
                    conductor?.Sync();
                }

                LcfCabInterface.SetKeySwitch(keySwitchOn);
                ApplyKeyInterlock();
                ApplyReverserInterlock();
                FlushSounds();
                UpdateLeverText();
                UpdateAssistantText();
                UpdatePanel();
                LogStateChanges();
            }
            catch (Exception ex)
            {
                Log("Tick exception: " + ex.Message);
            }
        }

        public override void Dispose()
        {
            BveHacker.ScenarioCreated -= OnScenarioCreated;
            BveHacker.ScenarioClosed -= OnScenarioClosed;
            ReleaseKeyHooks();
            UnpatchConductor();
            if (assistantText != null) BveHacker.Assistants.Items.Remove(assistantText);
            if (native != null) native.Started -= OnStarted;
            LcfCabInterface.Reset();
        }

        private void OnScenarioCreated(ScenarioCreatedEventArgs e)
        {
            UnpatchConductor();
            scenarioActive = e.Scenario != null;
            syncedOnce = false;
            keySwitchOn = initialKeyOn;
            bypassOn = initialBypass;
            reverserInitialized = false;
            lastReverserPosition = ReverserPosition.N;
            lastReverserRejectLogMs = -1000;
            startedInitialNeb = false;
            lastObservedLocation = double.NaN;
            lastOutputMasked = false;
            LcfCabInterface.SetKeySwitch(keySwitchOn);
            keySwitchHeld = bypassHeld = false;
            leftOpenHeld = leftCloseHeld = rightOpenHeld = rightCloseHeld = false;
            lastLoggedState = "";
            lock (pendingSoundLock) pendingSounds.Clear();
            WriteDoorOpenAllowedPanel(0);

            if (patchFactory == null || e.Scenario?.Vehicle?.Conductor == null)
            {
                Log("ConductorPatch unavailable; manual door buttons are disabled.");
                return;
            }

            conductor = new LcfConductor(e.Scenario.Vehicle.Conductor, Log);
            conductorPatch = patchFactory.Patch(conductor, DeclarationPriority.Sequentially);
            Log($"ScenarioCreated: key={(keySwitchOn ? "ON" : "OFF")}, bypass={(bypassOn ? "ON" : "OFF")}, "
                + $"keys: K={keySwitchKey}, B={bypassKey}, L={leftOpenKey}/{leftCloseKey}, R={rightOpenKey}/{rightCloseKey}");
        }

        private void OnScenarioClosed(EventArgs e)
        {
            UnpatchConductor();
            scenarioActive = false;
            syncedOnce = false;
            keySwitchOn = false;
            bypassOn = false;
            reverserInitialized = false;
            lastReverserPosition = ReverserPosition.N;
            lastReverserRejectLogMs = -1000;
            startedInitialNeb = false;
            lastObservedLocation = double.NaN;
            lastOutputMasked = false;
            LcfCabInterface.Reset();
            keySwitchHeld = bypassHeld = false;
            leftOpenHeld = leftCloseHeld = rightOpenHeld = rightCloseHeld = false;
            lastLoggedState = "";
            lock (pendingSoundLock) pendingSounds.Clear();
            WriteDoorOpenAllowedPanel(0);
        }

        private void OnStarted(object sender, StartedEventArgs e)
        {
            startedInitialNeb = e.DefaultBrakePosition == BrakePosition.Emergency;
            Log($"Started: 初始制动={e.DefaultBrakePosition}, N+EB={startedInitialNeb}");
            if (!startedInitialNeb || !keySwitchOn) return;

            // 与 CASCO 示例一致：初始位置为 N+EB 时钥匙恢复未激活。
            keySwitchOn = false;
            LcfCabInterface.SetKeySwitch(false);
            conductor?.Sync();
            Log("Started: 初始位置为 N+EB，钥匙恢复未激活");
        }

        /// <summary>
        /// BVE 跳站（位置突变 &gt;100m）：迁移 CASCO 示例处理。
        /// 初始位置为 N+EB 时钥匙恢复未激活；否则驾驶室视为已激活；换向联锁重新建立。
        /// （模式开关回零由 LCF100-DT 车载插件执行。）
        /// </summary>
        private void HandleStationJump()
        {
            reverserInitialized = false;
            if (startedInitialNeb)
            {
                if (!keySwitchOn) return;
                keySwitchOn = false;
                LcfCabInterface.SetKeySwitch(false);
                conductor?.Sync();
                Log("跳站: Started 初始位置为 N+EB，钥匙恢复未激活");
                return;
            }
            if (keySwitchOn) return;

            keySwitchOn = true;
            LcfCabInterface.SetKeySwitch(true);
            conductor?.Sync();
            Log("跳站: Started 初始位置不是 N+EB，驾驶室视为已激活");
        }

        private void UnpatchConductor()
        {
            if (conductorPatch == null) return;
            try { patchFactory?.Unpatch(conductorPatch); } catch { }
            conductorPatch = null;
            conductor = null;
        }

        private void TryAttachKeyHooks()
        {
            if (keyHooksAttached) return;
            try
            {
                if (BveHacker.MainFormSource == null) return;
                BveHacker.MainFormSource.KeyDown += OnKeyDown;
                BveHacker.MainFormSource.KeyUp += OnKeyUp;
                keyHooksAttached = true;
            }
            catch
            {
                keyHooksAttached = false;
            }
        }

        private void ReleaseKeyHooks()
        {
            if (!keyHooksAttached) return;
            try
            {
                if (BveHacker.MainFormSource != null)
                {
                    BveHacker.MainFormSource.KeyDown -= OnKeyDown;
                    BveHacker.MainFormSource.KeyUp -= OnKeyUp;
                }
            }
            catch { }
            keyHooksAttached = false;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!scenarioActive || e.Alt || e.Control || e.Shift) return;

            if (e.KeyCode == keySwitchKey)
            {
                if (keySwitchHeld) return;
                keySwitchHeld = true;
                HandleKeySwitch();
            }
            else if (e.KeyCode == bypassKey)
            {
                if (bypassHeld) return;
                bypassHeld = true;
                HandleBypass();
            }
            else if (e.KeyCode == leftOpenKey)
            {
                if (leftOpenHeld) return;
                leftOpenHeld = true;
                QueueSound(soundButtonPress);
                HandleDoorButton(DoorSide.Left, true);
            }
            else if (e.KeyCode == leftCloseKey)
            {
                if (leftCloseHeld) return;
                leftCloseHeld = true;
                QueueSound(soundButtonPress);
                HandleDoorButton(DoorSide.Left, false);
            }
            else if (e.KeyCode == rightOpenKey)
            {
                if (rightOpenHeld) return;
                rightOpenHeld = true;
                QueueSound(soundButtonPress);
                HandleDoorButton(DoorSide.Right, true);
            }
            else if (e.KeyCode == rightCloseKey)
            {
                if (rightCloseHeld) return;
                rightCloseHeld = true;
                QueueSound(soundButtonPress);
                HandleDoorButton(DoorSide.Right, false);
            }
            else
            {
                return;
            }

            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        private void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == keySwitchKey)
            {
                keySwitchHeld = false;
            }
            else if (e.KeyCode == bypassKey)
            {
                bypassHeld = false;
            }
            else if (e.KeyCode == leftOpenKey && leftOpenHeld)
            {
                leftOpenHeld = false;
                QueueSound(soundButtonRelease);
            }
            else if (e.KeyCode == leftCloseKey && leftCloseHeld)
            {
                leftCloseHeld = false;
                QueueSound(soundButtonRelease);
            }
            else if (e.KeyCode == rightOpenKey && rightOpenHeld)
            {
                rightOpenHeld = false;
                QueueSound(soundButtonRelease);
            }
            else if (e.KeyCode == rightCloseKey && rightCloseHeld)
            {
                rightCloseHeld = false;
                QueueSound(soundButtonRelease);
            }
        }

        private void HandleKeySwitch()
        {
            double speedKmh = CurrentSpeedKmh();
            if (speedKmh > 0.01)
            {
                CancelKeySounds();
                Log($"拒绝操作钥匙: 列车运行中 ({speedKmh:F2} km/h)");
                return;
            }

            if (keySwitchOn && IsAnyDoorOpen())
            {
                CancelKeySounds();
                Log("拒绝关闭钥匙: 车门尚未关闭");
                return;
            }

            if (!IsKeySwitchHandlePositionAllowed())
            {
                CancelKeySounds();
                Log($"拒绝操作钥匙: 手柄不在指定位置（牵引 N、换向 N、制动 {OffBrakeLabel}）");
                return;
            }

            keySwitchOn = !keySwitchOn;
            LcfCabInterface.SetKeySwitch(keySwitchOn);
            int keySound = keySwitchOn ? soundKeyOn : soundKeyOff;
            QueueSound(keySound);
            Log($"key switch sound[{keySound}]: Play");
            conductor?.Sync();
            Log("驾驶室钥匙: " + (keySwitchOn ? "激活 (ON)" : "未激活 (OFF)"));
        }

        /// <summary>
        /// 钥匙无法旋转时取消开/关音效：不排队新的开关键音，并停止可能仍在播放的开/关音。
        /// 门按钮的按压/释放音不受影响（被拒绝时仍照常播放）。
        /// </summary>
        private void CancelKeySounds()
        {
            lock (pendingSoundLock)
            {
                pendingSounds.RemoveAll(i => i == soundKeyOn || i == soundKeyOff);
            }
            try
            {
                if (native == null || !native.IsAvailable) return;
                var sound = native.AtsSoundArray;
                if (sound == null) return;
                foreach (int index in new[] { soundKeyOn, soundKeyOff })
                {
                    if (index >= 0 && index < sound.Count)
                        sound[index] = SoundPlayMode.Stop.ToCommand();
                }
            }
            catch { }
            Log("key sound suppressed: key switch cannot rotate");
        }

        /// <summary>钥匙未激活时手柄联锁：牵引 N、换向 N、制动 off_brake（默认 EB），持续强制。</summary>
        private void ApplyKeyInterlock()
        {
            if (keySwitchOn) return;
            HandleSet handles = GetDriverHandles();
            if (handles == null) return;

            if (handles.PowerNotch != 0) handles.PowerNotch = 0;
            if (handles.ReverserPosition != ReverserPosition.N) handles.ReverserPosition = ReverserPosition.N;

            NotchInfo notchInfo = handles.NotchInfo;
            if (notchInfo == null) return;
            int targetBrake = ResolveOffBrakeNotch(notchInfo);
            if (handles.BrakeNotch != targetBrake) handles.BrakeNotch = targetBrake;
        }

        /// <summary>换向器联锁：仅当制动手柄位于 reverser_brake（默认 EB）时才允许改变换向位。</summary>
        private void ApplyReverserInterlock()
        {
            HandleSet handles = GetDriverHandles();
            if (handles == null) return;

            ReverserPosition current = handles.ReverserPosition;
            if (!reverserInitialized)
            {
                lastReverserPosition = current;
                reverserInitialized = true;
                return;
            }
            if (current == lastReverserPosition) return;
            if (!keySwitchOn)
            {
                // 钥匙未激活时 ApplyKeyInterlock 已强制换向 N。
                lastReverserPosition = current;
                return;
            }

            NotchInfo notchInfo = handles.NotchInfo;
            if (notchInfo == null)
            {
                lastReverserPosition = current;
                return;
            }

            int requiredBrake = ResolveReverserBrakeNotch(notchInfo);
            if (!LcfCabInterlock.IsReverserChangeAllowed(handles.BrakeNotch, requiredBrake))
            {
                handles.ReverserPosition = lastReverserPosition;
                double now = BveHacker.Scenario?.TimeManager?.TimeMilliseconds ?? Environment.TickCount;
                if (now - lastReverserRejectLogMs >= 1000)
                {
                    lastReverserRejectLogMs = now;
                    Log($"拒绝切换换向器: 制动手柄不在指定位置（{ReverserBrakeLabel}）");
                }
                return;
            }

            Log($"换向器切换: {lastReverserPosition} -> {current} (制动手柄={handles.BrakeNotch})");
            lastReverserPosition = current;
        }

        private bool IsKeySwitchHandlePositionAllowed()
        {
            HandleSet handles = GetDriverHandles();
            if (handles?.NotchInfo == null) return false;
            int targetBrake = ResolveOffBrakeNotch(handles.NotchInfo);
            return LcfCabInterlock.IsKeySwitchPositionAllowed(
                handles.PowerNotch,
                (int)handles.ReverserPosition,
                handles.BrakeNotch,
                targetBrake);
        }

        private int ResolveOffBrakeNotch(NotchInfo notchInfo)
        {
            return LcfCabInterlock.ResolveBrakeNotch(offBrakeSetting, notchInfo.EmergencyBrakeNotch);
        }

        private int ResolveReverserBrakeNotch(NotchInfo notchInfo)
        {
            string setting = string.IsNullOrWhiteSpace(reverserBrakeSetting)
                ? offBrakeSetting
                : reverserBrakeSetting;
            return LcfCabInterlock.ResolveBrakeNotch(setting, notchInfo.EmergencyBrakeNotch);
        }

        private string OffBrakeLabel => string.IsNullOrWhiteSpace(offBrakeSetting) ? "EB" : offBrakeSetting;

        private string ReverserBrakeLabel
        {
            get
            {
                string setting = string.IsNullOrWhiteSpace(reverserBrakeSetting)
                    ? offBrakeSetting
                    : reverserBrakeSetting;
                return string.IsNullOrWhiteSpace(setting) ? "EB" : setting;
            }
        }

        private HandleSet GetDriverHandles()
        {
            try
            {
                var cab = BveHacker.Scenario?.Vehicle?.Instruments?.Cab;
                if (cab?.Handles != null) return cab.Handles;
            }
            catch { }
            try
            {
                return BveHacker.Scenario?.Vehicle?.Instruments?.AtsPlugin?.Handles;
            }
            catch { }
            return null;
        }

        private bool TryReadCabHandles(out int power, out int brake, out int reverser)
        {
            power = brake = reverser = 0;
            HandleSet handles = GetDriverHandles();
            if (handles == null) return false;
            power = handles.PowerNotch;
            brake = handles.BrakeNotch;
            reverser = (int)handles.ReverserPosition;
            return true;
        }

        private void HandleBypass()
        {
            bypassOn = !bypassOn;
            QueueSound(soundBypass);
            Log("门控旁路: " + (bypassOn ? "打开" : "关闭"));
        }

        private void HandleDoorButton(DoorSide side, bool open)
        {
            bool left = side == DoorSide.Left;
            string sideText = left ? "左门" : "右门";

            if (open)
            {
                if (!keySwitchOn)
                {
                    Log($"拒绝开门 {sideText}: 驾驶室钥匙未激活（先按 K）");
                    return;
                }

                TryOpenDoor(side, sideText);
            }
            else
            {
                if (!LcfDoorControlPolicy.CanClose(keySwitchOn))
                {
                    Log($"拒绝关门 {sideText}: 驾驶室钥匙未激活（先按 K）");
                    return;
                }

                if (conductor == null)
                {
                    Log($"拒绝关门 {sideText}: 车掌接口不可用");
                    return;
                }

                conductor.CloseDoors(side);
                Log($"关门请求 {sideText}");
            }
        }

        private void TryOpenDoor(DoorSide side, string sideText)
        {
            if (conductor == null)
            {
                Log($"拒绝开门 {sideText}: 车掌接口不可用");
                return;
            }

            double speedKmh = CurrentSpeedKmh();
            bool doorEnable = LcfDoorInterface.DoorEnable;
            if (!LcfDoorControlPolicy.CanOpen(keySwitchOn, doorEnable, bypassOn, speedKmh, maxOpenSpeedKmh))
            {
                if (speedKmh > maxOpenSpeedKmh)
                {
                    Log($"拒绝开门 {sideText}: 速度 {speedKmh:F2} km/h > {maxOpenSpeedKmh:F2} km/h");
                }
                else
                {
                    Log($"拒绝开门 {sideText}: LCF 门控未开放（非零速），且门控旁路未打开");
                }
                return;
            }

            conductor.OpenDoors(side);
            Log($"开门请求 {sideText}: 门控={(doorEnable ? "有效" : "无效")}, "
                + $"旁路={(bypassOn ? "开" : "关")}, 速度={speedKmh:F2} km/h");
        }

        /// <summary>
        /// 保留示例插件原有的文本显示：在 BVE 已有的 lever 文本后追加驾驶室激活状态。
        /// 不写入 BVE 面板数组，也不改动插件自身的杠杆控制逻辑。
        /// </summary>
        private void UpdateLeverText()
        {
            var items = BveHacker.MainForm?.Assistants?.Items;
            if (items == null) return;
            LeverText leverText = items.OfType<LeverText>().FirstOrDefault();
            if (leverText == null) return;

            string baseText = StripLeverActivation(leverText.Text ?? string.Empty);
            if (LcfOutputMaskInterface.IsOutputMasked)
            {
                // 新旧信号系统转换：车载屏蔽期间不追加驾驶室状态，只保留 BVE 原来的杠杆文本。
                if (leverText.Text != baseText) leverText.Text = baseText;
                return;
            }
            string stateText = keySwitchOn ? "驾驶室已激活" : "驾驶室未激活";
            string text = string.IsNullOrEmpty(baseText) ? stateText : baseText + " " + stateText;
            if (leverText.Text != text) leverText.Text = text;
        }

        private static string StripLeverActivation(string text)
        {
            string[] labels = { "驾驶室已激活", "驾驶室未激活" };
            foreach (string label in labels)
            {
                foreach (string prefix in new[] { "\r\n", "\n", " " })
                {
                    string suffix = prefix + label;
                    if (text.EndsWith(suffix, StringComparison.Ordinal))
                        return text.Substring(0, text.Length - suffix.Length);
                }
                if (text == label) return string.Empty;
            }
            return text;
        }

        /// <summary>
        /// 示例插件原有的 assistant 调试文本。只经 AssistantText 显示，
        /// 不占用 BVE 的 ats 面板输出（面板指示灯全部由 LCF100-DT 车辆插件输出）。
        /// </summary>
        private void UpdateAssistantText()
        {
            if (assistantText == null) return;
            if (LcfOutputMaskInterface.IsOutputMasked)
            {
                // 车载屏蔽期间示例不输出调试文本（保留 AssistantText 对象，解除后自动恢复）。
                if (!string.IsNullOrEmpty(assistantText.Text)) assistantText.Text = string.Empty;
                return;
            }
            bool leftOpen = false;
            bool rightOpen = false;
            try
            {
                DoorSet doors = BveHacker.Scenario?.Vehicle?.Doors;
                if (doors != null)
                {
                    leftOpen = doors.GetSide(DoorSide.Left).IsOpen;
                    rightOpen = doors.GetSide(DoorSide.Right).IsOpen;
                }
            }
            catch { }

            string key = keySwitchOn ? "开" : "关";
            string bypass = bypassOn ? "开" : "关";
            bool doorEnable = LcfDoorInterface.DoorEnable;
            string l = doorEnable ? "1" : "0";
            string r = doorEnable ? "1" : "0";
            string doorLeft = leftOpen ? "开" : "关";
            string doorRight = rightOpen ? "开" : "关";
            string handlesText = TryReadCabHandles(out int power, out int brake, out int reverser)
                ? $" 手柄:P{power} B{brake} R{reverser}"
                : "";
            assistantText.Text = $"钥匙:{key} 旁路:{bypass} 门:L{l} R{r} 车门:L{doorLeft} R{doorRight}{handlesText}";
        }

        /// <summary>
        /// 恢复 CASCO 示例插件的“开门允许”灯：门使能有效（零速）或门控旁路打开时点亮。
        /// 与 CASCO 示例一致，该灯不要求钥匙激活；其余状态不写入 BVE 面板。
        /// </summary>
        private void UpdatePanel()
        {
            // 新旧信号系统转换：车载屏蔽期间示例的“开门允许”灯也停止输出（写 0）。
            bool openAllowed = !LcfOutputMaskInterface.IsOutputMasked
                               && (LcfDoorInterface.DoorEnable || bypassOn);
            WriteDoorOpenAllowedPanel(openAllowed ? 1 : 0);
        }

        private void WriteDoorOpenAllowedPanel(int value)
        {
            if (panelDoorOpenAllowed < 0 || native == null || !native.IsAvailable) return;
            try
            {
                var panel = native.AtsPanelArray;
                if (panel != null && panelDoorOpenAllowed < panel.Count)
                    panel[panelDoorOpenAllowed] = value;
            }
            catch { }
        }

        private void LogStateChanges()
        {
            bool leftOpen = false;
            bool rightOpen = false;
            try
            {
                DoorSet doors = BveHacker.Scenario?.Vehicle?.Doors;
                if (doors != null)
                {
                    leftOpen = doors.GetSide(DoorSide.Left).IsOpen;
                    rightOpen = doors.GetSide(DoorSide.Right).IsOpen;
                }
            }
            catch { }

            bool doorEnable = LcfDoorInterface.DoorEnable;
            bool hasHandles = TryReadCabHandles(out int power, out int brake, out int reverser);
            bool masked = LcfOutputMaskInterface.IsOutputMasked;
            string signature = $"{keySwitchOn}|{bypassOn}|{doorEnable}|{leftOpen}|{rightOpen}|{hasHandles}|{power}|{brake}|{reverser}|{masked}";
            if (signature == lastLoggedState) return;
            lastLoggedState = signature;
            Log($"state: key={(keySwitchOn ? "ON" : "OFF")} bypass={(bypassOn ? "ON" : "OFF")} "
                + $"doorEnable={doorEnable} doors=L:{leftOpen}/R:{rightOpen} "
                + (hasHandles ? $"handles=P{power}/B{brake}/R{reverser}" : "handles=n/a")
                + $" outputMasked={masked}");
        }

        private double CurrentSpeedKmh()
        {
            try
            {
                return Math.Abs(BveHacker.Scenario?.VehicleLocation?.Speed ?? 0.0) * 3.6;
            }
            catch
            {
                return 0.0;
            }
        }

        private bool IsAnyDoorOpen()
        {
            try
            {
                DoorSet doors = BveHacker.Scenario?.Vehicle?.Doors;
                return doors != null && !doors.AreAllClosed;
            }
            catch
            {
                // 读不到车门状态时按“未关闭”处理，避免钥匙关闭后无法再关门。
                return true;
            }
        }

        private void QueueSound(int index)
        {
            if (index < 0) return;
            lock (pendingSoundLock) pendingSounds.Add(index);
        }

        private void FlushSounds()
        {
            if (native == null || !native.IsAvailable) return;
            lock (pendingSoundLock)
            {
                if (pendingSounds.Count == 0) return;
                var sound = native.AtsSoundArray;
                if (sound == null) return;
                foreach (int index in pendingSounds)
                {
                    if (index >= 0 && index < sound.Count) sound[index] = SoundPlayMode.Play.ToCommand();
                }
                pendingSounds.Clear();
            }
        }

        private static Keys ParseKey(string text, Keys fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            return Enum.TryParse(text.Trim(), true, out Keys key) && key != Keys.None ? key : fallback;
        }

        private void Log(string message)
        {
            if (!logFile) return;
            try
            {
                string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
                File.AppendAllText(Path.Combine(dir, "LCF100-VehicleExample.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + "\r\n");
            }
            catch { }
        }
    }
}
