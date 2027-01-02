using System;
using System.Windows.Forms;

using BveEx.Extensions.Native;
using BveEx.PluginHost;
using BveEx.PluginHost.Plugins;
using BveTypes.ClassWrappers;

using Lcf100Dt.Map;

namespace Lcf100Dt
{
    /// <summary>
    /// LCF100-DT 车载 ATP 显示/声音插件（BveEX 车辆插件）。
    /// 输出面板与声音；模式 0 位、ATP 未就绪/自检期间切除牵引；超速与最大安全速度防护时
    /// 切除牵引并施加常用/紧急制动。ATP 自检仅在驾驶室钥匙激活且换向手柄在前位时进行；
    /// 速度码和 PSD 状态由轨旁 MAP 插件提供。
    /// </summary>
    [Plugin(PluginType.VehiclePlugin)]
    public sealed class PluginMain : AssemblyPluginBase
    {
        private readonly LcfConfig config;
        private readonly LcfOnboardModel model = new LcfOnboardModel();
        private readonly INative native;
        private readonly object modelSync = new object();

        private bool keyHooksAttached;
        private bool ccwKeyDown;
        private bool cwKeyDown;
        private bool scenarioActive;
        private double selfTestStartMs = -1;
        private bool selfTestPassed;
        private string lastSelfTestStatus = "";
        private bool scenarioReadyForJumpDetection;
        private SoundPlayMode? lastBuzzerDesiredMode;
        private bool lastOutputMasked;
        private bool modeSwitchSoundPending;

        private string lastSignature = "";

        public PluginMain(PluginBuilder builder) : base(builder)
        {
            config = LcfConfig.Load();
            LcfLog.Initialize(config.PluginDir, config.LogFile);
            native = Extensions.GetExtension<INative>();
            if (native != null) native.Started += OnStarted;
            model = new LcfOnboardModel(config.Logic);

            BveHacker.ScenarioCreated += OnScenarioCreated;
            BveHacker.ScenarioClosed += OnScenarioClosed;
            TryAttachKeyHooks();

            LcfLog.Write("LCF100-DT vehicle plugin loaded. version=" + typeof(PluginMain).Assembly.GetName().Version
                         + $", keys: ccw={config.ModeCounterClockwise}, cw={config.ModeClockwise}");
        }

        public override void Tick(TimeSpan elapsed)
        {
            TryAttachKeyHooks();
            if (!scenarioActive || native == null || !native.IsAvailable) return;
            VehicleState state = native.VehicleState;
            if (state == null) return;
            var panel = native.AtsPanelArray;
            var sound = native.AtsSoundArray;
            if (panel == null) return;

            bool outputMasked = LcfOutputMaskInterface.IsOutputMasked;
            if (outputMasked != lastOutputMasked)
            {
                lastOutputMasked = outputMasked;
                LcfLog.Write(outputMasked
                    ? "Output mask enabled: inputs masked as cab inactive + handles N/EB; "
                      + "ATS handle writes suppressed; panel/sound continue"
                    : "Output mask disabled: real cab/handle inputs restored; ATS handle writes resumed");
            }

            double nowMs = state.Time.TotalMilliseconds;
            // 新旧信号系统转换：车载屏蔽期间把车辆侧输入按“驾驶室未激活、手柄 N+EB”处理
            // （牵引 N、换向 N、制动 EB、定速禁用）。实际 BVE 钥匙/手柄不被改写，
            // 车辆侧示例与 MAP/PSD 照常工作；解除后恢复真实输入。
            bool cabActive = LcfOnboardInputPolicy.EffectiveCabActive(
                LcfCabInterface.KeySwitchOn, outputMasked);
            bool reverserForward = LcfOnboardInputPolicy.EffectiveReverserForward(
                ReadReverserForward(), outputMasked);
            UpdateSelfTest(nowMs, cabActive, reverserForward, out double selfTestElapsed, out bool atpInhibited);
            bool reverse = LcfOnboardInputPolicy.EffectiveReverse(ReadReverse(), outputMasked);
            bool brakeApplied = LcfOnboardInputPolicy.EffectiveBrakeApplied(ReadBrakeApplied(), outputMasked);
            int driverPowerNotch = LcfOnboardInputPolicy.EffectivePowerNotch(
                ReadDriverPowerNotch(), outputMasked);
            int signalIndex = ReadCurrentSignalIndex();
            LcfSpeedCodes.TryByIndex(signalIndex, out LcfSpeedCode currentCode);

            LcfOnboardOutputs output;
            lock (modelSync)
            {
                output = model.Update(
                    nowMs,
                    currentCode,
                    state.Speed,
                    reverse,
                    selfTestElapsed,
                    PsdInterface.HasPlatformDoors,
                    PsdInterface.StopAligned,
                    PsdInterface.CommunicationActive,
                    PsdInterface.IsFault,
                    LcfDoorInterface.DoorEnable,
                    brakeApplied,
                    driverPowerNotch,
                    atpInhibited);
            }

            WritePanel(panel, config.PanelTargetSpeed, output.TargetSpeedDeciKmh);
            WritePanel(panel, config.PanelActualSpeed, output.ActualSpeedDeciKmh);
            WritePanel(panel, config.PanelRunning, output.Running ? 1 : 0);
            WritePanel(panel, config.PanelZeroTarget, output.ZeroTargetSpeed ? 1 : 0);
            WritePanel(panel, config.PanelOverspeedAlarm, output.OverspeedAlarm ? 1 : 0);
            WritePanel(panel, config.PanelOverspeedBuzzer, output.OverspeedBuzzer ? 1 : 0);
            WritePanel(panel, config.PanelAtpFault, output.AtpFault ? 1 : 0);
            WritePanel(panel, config.PanelCodeValid, output.CodeValidLamp ? 1 : 0);
            WritePanel(panel, config.PanelModeSwitch, output.ModePosition);
            WritePanel(panel, config.PanelPsdRunning, output.PsdRunning ? 1 : 0);
            WritePanel(panel, config.PanelPsdAligned, output.PsdAligned ? 1 : 0);
            WritePanel(panel, config.PanelPsdCommunication, output.PsdCommunication ? 1 : 0);
            WritePanel(panel, config.PanelPsdFault, output.PsdFault ? 1 : 0);

            UpdateBuzzerSound(sound, output.BuzzerSoundActive);
            PlayPendingModeSwitchSound(sound);
            // 输出屏蔽期间不写 AtsHandles；面板 300–312、蜂鸣声音仍按屏蔽后的内部状态输出。
            if (!outputMasked) ApplyAtsProtection(output);

            LogOutputChanges(state, output, brakeApplied, outputMasked);
        }

        public override void Dispose()
        {
            BveHacker.ScenarioCreated -= OnScenarioCreated;
            BveHacker.ScenarioClosed -= OnScenarioClosed;
            ReleaseKeyHooks();
            if (native != null) native.Started -= OnStarted;
        }

        private void OnScenarioCreated(ScenarioCreatedEventArgs e)
        {
            lock (modelSync)
            {
                model.Reset();
            }
            selfTestStartMs = -1;
            selfTestPassed = false;
            lastSelfTestStatus = "";
            scenarioReadyForJumpDetection = true;
            lastOutputMasked = false;
            scenarioActive = true;
            lastSignature = "";
            lastBuzzerDesiredMode = null;
            modeSwitchSoundPending = false;
            ccwKeyDown = false;
            cwKeyDown = false;
            LcfLog.Write("ScenarioCreated; mode default = 0 position; self-test awaits cab active + reverser forward");
        }

        private void OnScenarioClosed(EventArgs e)
        {
            scenarioActive = false;
            selfTestStartMs = -1;
            selfTestPassed = false;
            lastSelfTestStatus = "";
            scenarioReadyForJumpDetection = false;
            lastOutputMasked = false;
            modeSwitchSoundPending = false;
            LcfOutputMaskInterface.Reset();
            lastBuzzerDesiredMode = null;
            ccwKeyDown = false;
            cwKeyDown = false;
            try
            {
                if (native != null && native.IsAvailable)
                {
                    var sound = native.AtsSoundArray;
                    if (sound != null && config.SoundOverspeedBuzzer >= 0 && config.SoundOverspeedBuzzer < sound.Count)
                        sound[config.SoundOverspeedBuzzer] = SoundPlayMode.Stop.ToCommand();
                }
            }
            catch { }
        }

        /// <summary>
        /// 参考 CASCO 主插件的跳站检测：首次启动时 OnStarted 先于 ScenarioCreated；
        /// ScenarioCreated 之后再次收到 Started 即为 BVE 跳站（或重新初始化）。
        /// 跳站时模式开关复位到 0 位并清除告警/防护状态；自检按 Started 的初始制动位置处理：
        /// 初始 N+EB 需重新自检，非 N+EB 按直接完成处理。
        /// </summary>
        private void OnStarted(object sender, StartedEventArgs e)
        {
            if (!scenarioReadyForJumpDetection) return;

            bool initialNeb = e.DefaultBrakePosition == BrakePosition.Emergency;
            lock (modelSync)
            {
                model.Reset();
            }
            selfTestStartMs = -1;
            selfTestPassed = !initialNeb;
            lastSelfTestStatus = "";
            lastSignature = "";
            lastBuzzerDesiredMode = null;
            modeSwitchSoundPending = false;
            ccwKeyDown = false;
            cwKeyDown = false;
            LcfLog.Write($"Station jump detected: mode switch reset to 0 position; "
                         + $"initialBrake={e.DefaultBrakePosition}, initialN+EB={initialNeb}, selfTestPassed={selfTestPassed}");
        }

        /// <summary>
        /// ATP 自检门控：必须驾驶室钥匙激活且换向手柄在前位。
        /// 条件不满足时 ATP 未就绪（整机不工作、牵引切除、故障灯不闪）；
        /// 条件满足后开始 20s 自检（故障灯 500ms 闪）；中途失去条件则重新计时。
        /// 钥匙关闭后 ATP 复位未就绪，再次激活需重新自检。
        /// </summary>
        private void UpdateSelfTest(
            double nowMs,
            bool cabActive,
            bool reverserForward,
            out double elapsedMs,
            out bool atpInhibited)
        {
            elapsedMs = -1;
            string status;
            if (!cabActive)
            {
                selfTestPassed = false;
                selfTestStartMs = -1;
                atpInhibited = true;
                status = "waiting: cab inactive";
            }
            else if (config.Logic.SelfTestSeconds <= 0.0)
            {
                selfTestPassed = true;
                selfTestStartMs = -1;
                atpInhibited = false;
                status = "disabled";
            }
            else if (selfTestPassed)
            {
                atpInhibited = false;
                status = "passed";
            }
            else if (!reverserForward)
            {
                selfTestStartMs = -1;
                atpInhibited = true;
                status = "waiting: reverser not forward";
            }
            else
            {
                if (selfTestStartMs < 0) selfTestStartMs = nowMs;
                elapsedMs = LcfTime.ForwardDeltaMs(selfTestStartMs, nowMs);
                if (elapsedMs >= config.Logic.SelfTestSeconds * 1000.0)
                {
                    selfTestPassed = true;
                    selfTestStartMs = -1;
                    elapsedMs = -1;
                    atpInhibited = false;
                    status = "passed";
                }
                else
                {
                    atpInhibited = true;
                    status = "running";
                }
            }

            if (status != lastSelfTestStatus)
            {
                lastSelfTestStatus = status;
                if (status == "running")
                    LcfLog.Write($"ATP self-test started (cab active, reverser forward, {config.Logic.SelfTestSeconds:F0}s)");
                else if (status == "passed")
                    LcfLog.Write("ATP self-test passed");
                else
                    LcfLog.Write("ATP self-test: " + status);
            }
        }

        private bool ReadReverserForward()
        {
            try
            {
                var cab = BveHacker.Scenario?.Vehicle?.Instruments?.Cab;
                if (cab?.Handles != null) return cab.Handles.ReverserPosition == ReverserPosition.F;
            }
            catch { }
            try
            {
                var handles = BveHacker.Scenario?.Vehicle?.Instruments?.AtsPlugin?.Handles;
                return handles != null && handles.ReverserPosition == ReverserPosition.F;
            }
            catch { }
            return false;
        }

        private bool ReadReverse()
        {
            try
            {
                var cab = BveHacker.Scenario?.Vehicle?.Instruments?.Cab;
                if (cab?.Handles != null) return cab.Handles.ReverserPosition == ReverserPosition.B;
            }
            catch { }
            try
            {
                var handles = BveHacker.Scenario?.Vehicle?.Instruments?.AtsPlugin?.Handles;
                return handles != null && handles.ReverserPosition == ReverserPosition.B;
            }
            catch { }
            return false;
        }

        /// <summary>
        /// 制动已施加：司机手柄或 ATS 手柄的制动位大于 0（含常用/紧急制动）。
        /// 八通线操规：超速音响报警期间司机置于制动位后切除音响，只保留报警灯。
        /// </summary>
        private bool ReadBrakeApplied()
        {
            try
            {
                var cab = BveHacker.Scenario?.Vehicle?.Instruments?.Cab;
                if (cab?.Handles != null && cab.Handles.BrakeNotch > 0) return true;
            }
            catch { }
            try
            {
                var ats = BveHacker.Scenario?.Vehicle?.Instruments?.AtsPlugin;
                if (ats?.Handles != null && ats.Handles.BrakeNotch > 0) return true;
            }
            catch { }
            return false;
        }

        /// <summary>司机牵引手柄级位（用于 EB 锁存：停车且牵引回零后才允许缓解）。</summary>
        private int ReadDriverPowerNotch()
        {
            try
            {
                var cab = BveHacker.Scenario?.Vehicle?.Instruments?.Cab;
                if (cab?.Handles != null) return Math.Max(0, cab.Handles.PowerNotch);
            }
            catch { }
            try
            {
                var ats = BveHacker.Scenario?.Vehicle?.Instruments?.AtsPlugin;
                if (ats?.Handles != null) return Math.Max(0, ats.Handles.PowerNotch);
            }
            catch { }
            return 0;
        }

        /// <summary>更新超速蜂鸣声音：循环播放 2s WAV，制动后停止，缓解后恢复。</summary>
        private void UpdateBuzzerSound(System.Collections.Generic.IList<int> sound, bool active)
        {
            if (sound == null) return;
            int index = config.SoundOverspeedBuzzer;
            if (index < 0 || index >= sound.Count) return;

            SoundPlayMode mode = SoundPlayCommands.GetMode(sound[index]);
            SoundPlayMode desired = active ? SoundPlayMode.PlayLooping : SoundPlayMode.Stop;
            bool needWrite;
            if (active)
            {
                needWrite = mode == SoundPlayMode.Stop || mode == SoundPlayMode.Play;
            }
            else
            {
                needWrite = mode != SoundPlayMode.Stop;
            }
            if (needWrite) sound[index] = desired.ToCommand();

            if (lastBuzzerDesiredMode != desired)
            {
                lastBuzzerDesiredMode = desired;
                LcfLog.Write($"buzzer sound[{index}]: desired={desired}, current={mode}, wrote={needWrite}");
            }
        }

        /// <summary>
        /// 把模型的最大安全速度防护输出写入 ATS 手柄：
        ///   - TractionCut（0 位/自检/超速报警/常用或紧急制动）→ PowerNotch=0、定速禁用；
        ///   - ServiceBrakeActive → 至少施加最大常用制动（BrakeNotchCount）；
        ///   - EmergencyBrakeActive → 施加紧急制动（EmergencyBrakeNotch）；
        /// 制动取司机手柄与 ATP 请求的较大值，不削弱司机已施加的制动；换向器不修改。
        /// 未干预时把手柄恢复为司机输入，确保解除防护后列车可正常由司机操纵。
        /// </summary>
        private void ApplyAtsProtection(LcfOnboardOutputs output)
        {
            try
            {
                AtsPlugin ats = BveHacker.Scenario?.Vehicle?.Instruments?.AtsPlugin;
                if (ats == null) return;
                HandleSet atsHandles = ats.AtsHandles;
                if (atsHandles == null) return;
                HandleSet driverHandles = ats.Handles;
                NotchInfo notch = atsHandles.NotchInfo;

                int driverPower = driverHandles?.PowerNotch ?? 0;
                int driverBrake = driverHandles?.BrakeNotch ?? 0;
                ConstantSpeedMode driverConstantSpeed = driverHandles?.ConstantSpeedMode ?? ConstantSpeedMode.Disable;

                int requiredBrake = 0;
                if (output.EmergencyBrakeActive)
                {
                    requiredBrake = notch != null
                        ? notch.EmergencyBrakeNotch
                        : driverBrake + 1;
                }
                else if (output.ServiceBrakeActive)
                {
                    requiredBrake = notch != null ? notch.BrakeNotchCount : driverBrake;
                }

                int power = output.TractionCut ? 0 : driverPower;
                int brake = Math.Max(driverBrake, requiredBrake);
                ConstantSpeedMode constantSpeed = output.TractionCut
                    ? ConstantSpeedMode.Disable
                    : driverConstantSpeed;
                if (atsHandles.PowerNotch != power) atsHandles.PowerNotch = power;
                if (atsHandles.BrakeNotch != brake) atsHandles.BrakeNotch = brake;
                if (atsHandles.ConstantSpeedMode != constantSpeed)
                    atsHandles.ConstantSpeedMode = constantSpeed;
            }
            catch
            {
                // 车辆/ATS 接口尚不可用时跳过；下一次 Tick 会重试。
            }
        }

        /// <summary>
        /// 与 CS-ATC 相同：读取当前闭塞的 CurrentSignalIndex，再查 LCF 速度码表。
        /// 站台门打开时 MAP 插件会把站台/下一闭塞的索引改写为 9（0/0）。
        /// </summary>
        private int ReadCurrentSignalIndex()
        {
            try
            {
                SectionManager sectionManager = BveHacker.Scenario?.SectionManager;
                if (sectionManager?.Sections == null || sectionManager.Sections.Count == 0) return -1;
                double location = native?.VehicleState?.Location ?? 0.0;
                int pointer = 0;
                while (pointer < sectionManager.Sections.Count
                       && sectionManager.Sections[pointer].Location < location)
                {
                    pointer++;
                }
                if (pointer >= sectionManager.Sections.Count)
                    pointer = sectionManager.Sections.Count - 1;
                Section current = sectionManager.Sections[pointer == 0 ? 0 : pointer - 1] as Section;
                return current?.CurrentSignalIndex ?? -1;
            }
            catch
            {
                return -1;
            }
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
            if (e.Alt || e.Control || e.Shift) return;
            bool changed = false;
            string direction = "";
            lock (modelSync)
            {
                if (e.KeyCode == config.ModeCounterClockwise)
                {
                    if (ccwKeyDown) return;
                    ccwKeyDown = true;
                    LcfMode before = model.Mode;
                    changed = model.RotateMode(-1);
                    direction = "逆时针";
                    if (changed) LcfLog.Write($"Mode {before.ToDisplayText()} -> {model.Mode.ToDisplayText()} ({direction})");
                }
                else if (e.KeyCode == config.ModeClockwise)
                {
                    if (cwKeyDown) return;
                    cwKeyDown = true;
                    LcfMode before = model.Mode;
                    changed = model.RotateMode(+1);
                    direction = "顺时针";
                    if (changed) LcfLog.Write($"Mode {before.ToDisplayText()} -> {model.Mode.ToDisplayText()} ({direction})");
                }
            }
            if (changed)
            {
                modeSwitchSoundPending = true;
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == config.ModeCounterClockwise) ccwKeyDown = false;
            else if (e.KeyCode == config.ModeClockwise) cwKeyDown = false;
        }

        private static void WritePanel(System.Collections.Generic.IList<int> panel, int index, int value)
        {
            if (index < 0 || index >= panel.Count) return;
            panel[index] = value;
        }

        /// <summary>
        /// 模式选择开关切换音：每次实际换档播放一次（顺/逆时针共用同一 ATS 声音索引）。
        /// 屏蔽期间也照常播放（物理开关操作反馈），不受 AtsHandles/面板屏蔽影响。
        /// </summary>
        private void PlayPendingModeSwitchSound(System.Collections.Generic.IList<int> sound)
        {
            if (!modeSwitchSoundPending) return;
            modeSwitchSoundPending = false;
            if (sound == null) return;
            int index = config.SoundModeSwitch;
            if (index < 0 || index >= sound.Count) return;
            try
            {
                sound[index] = SoundPlayMode.Play.ToCommand();
                LcfLog.Write($"mode switch sound[{index}]: Play");
            }
            catch { }
        }

        private void LogOutputChanges(
            VehicleState state,
            LcfOnboardOutputs output,
            bool brakeApplied,
            bool outputMasked)
        {
            string handles = ReadHandleSummary();
            string signature = string.Join("|",
                output.ModePosition, output.SpeedCode, output.TargetSpeedDeciKmh,
                output.Running, output.ZeroTargetSpeed, output.OverspeedAlarm,
                output.AtpFault, output.PsdAligned, output.PsdCommunication, output.PsdFault,
                output.DoorEnable, brakeApplied, output.SelfTestActive,
                output.AtpInhibited, outputMasked,
                output.TractionCut, output.TractionCutRaw, output.ServiceBrakeActive, output.EmergencyBrakeActive,
                handles);
            if (signature == lastSignature) return;
            lastSignature = signature;
            LcfLog.Write($"state: mode={output.Mode.ToDisplayText()} code={output.SpeedCode} "
                         + $"target={output.TargetSpeedDeciKmh / 10.0:F1} actual={state.Speed:F1} "
                         + $"running={output.Running} zeroTarget={output.ZeroTargetSpeed} "
                         + $"overspeed={output.OverspeedAlarm} atpFault={output.AtpFault} "
                         + $"selfTest={output.SelfTestActive} atpInhibited={output.AtpInhibited} "
                         + $"outputMasked={outputMasked} brake={brakeApplied} "
                         + $"tractionCut={output.TractionCut} tractionCutRaw={output.TractionCutRaw} "
                         + $"serviceBrake={output.ServiceBrakeActive} "
                         + $"emergencyBrake={output.EmergencyBrakeActive} mss={output.MaxSafeSpeedKmh:F1} "
                         + $"serviceThreshold={output.ServiceBrakeOnThresholdKmh:F1}/{output.ServiceBrakeOffThresholdKmh:F1} "
                         + $"ebThreshold={output.EmergencyBrakeThresholdKmh:F1} "
                         + $"buzzer={output.OverspeedBuzzer} sound={output.BuzzerSoundActive} "
                         + $"psdAligned={output.PsdAligned} psdComm={output.PsdCommunication} "
                         + $"psdFault={output.PsdFault} doorEnable={output.DoorEnable} "
                         + $"handles=[{handles}]");
        }

        private string ReadHandleSummary()
        {
            try
            {
                AtsPlugin ats = BveHacker.Scenario?.Vehicle?.Instruments?.AtsPlugin;
                if (ats == null) return "n/a";
                HandleSet driver = ats.Handles;
                HandleSet applied = ats.AtsHandles;
                string driverText = driver == null
                    ? "null"
                    : $"P={driver.PowerNotch},B={driver.BrakeNotch},R={(int)driver.ReverserPosition}";
                string appliedText = applied == null
                    ? "null"
                    : $"P={applied.PowerNotch},B={applied.BrakeNotch},R={(int)applied.ReverserPosition}";
                return $"driver({driverText}) ats({appliedText})";
            }
            catch (Exception ex)
            {
                return "err:" + ex.Message;
            }
        }
    }
}
