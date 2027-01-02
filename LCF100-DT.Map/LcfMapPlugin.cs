using System;
using System.Collections.Generic;

using BveEx.Extensions.Native;
using BveEx.Extensions.SignalPatch;
using BveEx.PluginHost;
using BveEx.PluginHost.Plugins;
using BveTypes.ClassWrappers;

namespace Lcf100Dt.Map
{
    /// <summary>
    /// LCF100-DT 轨旁 MAP 插件（BveEX MapPlugin）。
    ///
    /// 速度码模型：
    ///   Section.Begin 中的索引直接对应一种 LCF 速度码：
    ///   9=0/0、10=20/0、11=28/19、12=28/27、13=38/27、14=38/37、
    ///   15=59/37、16=59/58、17=74/58、18=74/73。
    ///   一个索引只对应一种速度码，0..8 及 19 以上视为无有效码。
    ///   信号机外观由 Signal.csv 对这些索引的映射决定（如 9=0/0 映射红灯），
    ///   普通信号现示不由本插件逐个改写。
    ///
    /// 站台门联动：
    ///   1. 读取 BVE 车站列表（不使用 JSON）并模拟站台门开/关延时。
    ///      默认读取 BVE 车门：开门边沿启动开门延时；车门开始关闭（关门指令发出、
    ///      CarDoor.TimeLeftToCompleteClosing&gt;0）即启动关门延时，不等待车门完全关好。
    ///      其他插件可通过 PsdControlInterface 接管车门输入并指定延时。
    ///   2. 站台门打开时，把站台所在闭塞和下一闭塞的当前信号索引设为 9（0/0）；
    ///      因此下一闭塞对应的信号机按 Signal.csv 的 0/0 映射显示红灯，表示占用。
    ///   3. 通过 PsdInterface 向车辆插件和其他插件提供只读 PSD 状态。
    /// </summary>
    [Plugin(PluginType.MapPlugin)]
    public sealed class LcfMapPlugin : AssemblyPluginBase
    {
        private readonly INative native;
        private readonly PsdSimulator psdSimulator = new PsdSimulator();
        private readonly List<PsdStation> stations = new List<PsdStation>();
        private readonly Dictionary<int, int> platformSectionIndexes = new Dictionary<int, int>();
        private readonly Dictionary<int, int> nextSectionIndexes = new Dictionary<int, int>();
        private readonly List<SignalPatch> signalPatches = new List<SignalPatch>();

        private Scenario scenario;
        private SectionManager sectionManager;
        private PsdSnapshot snapshot = new PsdSnapshot();
        private int currentSectionIndex = -1;
        private bool lastLoggedPsdOpen;
        private bool lastLoggedPsdMoving;
        private bool lastLoggedPsdTarget;
        private bool lastLoggedPsdOperating;
        private bool lastLoggedPsdOpening;
        private bool lastLoggedPsdClosing;
        private bool lastLoggedCommunication;
        private bool lastLoggedDoorOpen;
        private bool lastLoggedDoorClosing;
        private string lastLoggedDoorRaw = "";
        private int lastLoggedStationId;
        private int lastLoggedSection = -1;
        private int lastLoggedSignal = -1;
        private bool lastMasked;

        static LcfMapPlugin()
        {
            LcfMapConfig.Load();
            MapLog.Initialize(LcfMapConfig.PluginDir, LcfMapConfig.LogFile);
        }

        public LcfMapPlugin(PluginBuilder builder) : base(builder)
        {
            native = Extensions.GetExtension<INative>();
            BveHacker.ScenarioCreated += OnScenarioCreated;
            BveHacker.ScenarioClosed += OnScenarioClosed;
            MapLog.Write("LCF100-DT MAP loaded. version=" + typeof(LcfMapPlugin).Assembly.GetName().Version);
        }

        public override void Tick(TimeSpan elapsed)
        {
            if (scenario == null || sectionManager?.Sections == null) return;
            VehicleState state = native?.VehicleState;
            if (state == null) return;

            currentSectionIndex = FindSectionIndex(state.Location);

            bool masked = LcfOutputMaskInterface.IsOutputMasked;
            if (masked != lastMasked)
            {
                lastMasked = masked;
                MapLog.Write(masked
                    ? "Output mask enabled: wayside communication invalidated; PSD control unit idle"
                    : "Output mask disabled: wayside communication restored; PSD linkage resumed");
                if (!masked)
                {
                    // 解除屏蔽后强制重新记录当前状态。
                    lastLoggedSection = -1;
                    lastLoggedSignal = -1;
                    lastLoggedStationId = 0;
                    lastLoggedDoorRaw = "";
                }
            }

            LcfDoorState doorState;
            string doorRaw;
            double? openDelayOverrideMs = null;
            double? closeDelayOverrideMs = null;
            bool externallyControlled = PsdControlInterface.IsExternallyControlled;
            if (externallyControlled)
            {
                PsdControlState control = PsdControlInterface.ReadState();
                doorState = LcfDoorStateReader.FromExternal(control.DoorOpen, control.DoorClosing);
                openDelayOverrideMs = control.OpenDelayOverrideMs;
                closeDelayOverrideMs = control.CloseDelayOverrideMs;
                doorRaw = $"external(open={control.DoorOpen},closing={control.DoorClosing})";
            }
            else
            {
                doorState = ReadDoorState(out doorRaw);
                if (string.IsNullOrEmpty(doorRaw)) doorRaw = "unavailable";
            }

            snapshot = psdSimulator.Update(
                state.Time.TotalMilliseconds,
                state.Location,
                state.Speed,
                doorState.OpenTarget,
                doorState.Closing,
                stations,
                LcfMapConfig.PlatformLength,
                LcfMapConfig.StoppedSpeedKmh,
                LcfMapConfig.GlobalPsdFault,
                openDelayOverrideMs,
                closeDelayOverrideMs,
                masked);
            if (externallyControlled) PsdControlInterface.ConsumeDelayOverrides();

            PsdInterface.Update(snapshot);
            // LCF100-DT 门使能只看零速；PSD 的停准/通信灯仍按设站台门且停准判断。
            LcfDoorInterface.Update(masked
                ? false
                : LcfDoorEnablePolicy.IsDoorEnable(state.Speed, LcfMapConfig.StoppedSpeedKmh));
            if (masked) return;
            LogChanges(state, doorRaw);
        }

        public override void Dispose()
        {
            BveHacker.ScenarioCreated -= OnScenarioCreated;
            BveHacker.ScenarioClosed -= OnScenarioClosed;
            DisposeScenarioObjects();
            PsdInterface.Reset();
            LcfDoorInterface.Reset();
            PsdControlInterface.Reset();
            lastMasked = false;
            LcfOutputMaskInterface.Reset();
        }

        private void OnScenarioCreated(ScenarioCreatedEventArgs e)
        {
            DisposeScenarioObjects();
            scenario = e.Scenario;
            sectionManager = scenario?.SectionManager;
            psdSimulator.Reset();
            PsdInterface.Reset();
            LcfDoorInterface.Reset();
            PsdControlInterface.Reset();
            snapshot = new PsdSnapshot();
            currentSectionIndex = -1;
            lastMasked = false;
            lastLoggedSection = -1;
            lastLoggedSignal = -1;
            lastLoggedStationId = 0;
            lastLoggedPsdOpen = false;
            lastLoggedPsdMoving = false;
            lastLoggedPsdTarget = false;
            lastLoggedPsdOperating = false;
            lastLoggedPsdOpening = false;
            lastLoggedPsdClosing = false;
            lastLoggedCommunication = false;
            lastLoggedDoorOpen = false;
            lastLoggedDoorClosing = false;
            lastLoggedDoorRaw = "";

            BuildStations();
            InstallSignalPatches();
            MapLog.Write($"ScenarioCreated: sections={sectionManager?.Sections?.Count ?? 0}, "
                         + $"stations={stations.Count}, signalPatches={signalPatches.Count}");
            foreach (PsdStation station in stations)
            {
                int platform = GetIndex(platformSectionIndexes, station.Id);
                int next = GetIndex(nextSectionIndexes, station.Id);
                MapLog.Write($"Station {station.Id} \"{station.Name}\" stop={station.StopPosition:F1} "
                             + $"platformSection={platform} nextSection={next} fault={station.PsdFault} "
                             + $"psdDelay={station.PsdOpenDelayMs:F0}/{station.PsdCloseDelayMs:F0} "
                             + $"psdDuration={station.PsdOpenDurationMs:F0}/{station.PsdCloseDurationMs:F0} "
                             + $"psdRandom={station.PsdRandomRangeMs:F0}");
            }
        }

        private void OnScenarioClosed(EventArgs e)
        {
            DisposeScenarioObjects();
            scenario = null;
            sectionManager = null;
            psdSimulator.Reset();
            PsdInterface.Reset();
            LcfDoorInterface.Reset();
            PsdControlInterface.Reset();
            snapshot = new PsdSnapshot();
            lastMasked = false;
            LcfOutputMaskInterface.Reset();
        }

        private void DisposeScenarioObjects()
        {
            foreach (SignalPatch patch in signalPatches)
            {
                try { patch?.Dispose(); } catch { }
            }
            signalPatches.Clear();
            platformSectionIndexes.Clear();
            nextSectionIndexes.Clear();
            stations.Clear();
        }

        /// <summary>车站信息来自 BVE 的车站列表，不需要 JSON 配置。</summary>
        private void BuildStations()
        {
            stations.Clear();
            StationList stationList = scenario?.Map?.Stations;
            if (stationList == null) return;
            for (int i = 0; i < stationList.Count; i++)
            {
                Station station = stationList[i] as Station;
                if (station == null) continue;
                int id = i + 1;
                PsdStation psdStation = new PsdStation
                {
                    Id = id,
                    Name = station.Name ?? ("Station " + id),
                    StopPosition = station.Location,
                    PlatformLength = LcfMapConfig.PlatformLength,
                    HasPlatformDoors = !station.Pass,
                    Pass = station.Pass,
                    Virtual = false,
                    StopWindow = ResolveStopWindow(station),
                    PsdOpenDelayMs = LcfMapConfig.PsdOpenDelayMs,
                    PsdCloseDelayMs = LcfMapConfig.PsdCloseDelayMs,
                    PsdOpenDurationMs = LcfMapConfig.PsdOpenDurationMs,
                    PsdCloseDurationMs = LcfMapConfig.PsdCloseDurationMs,
                    PsdRandomRangeMs = LcfMapConfig.PsdRandomRangeMs,
                    PsdFault = LcfMapConfig.FaultStationNumber == id,
                };
                stations.Add(psdStation);

                if (sectionManager?.Sections == null || sectionManager.Sections.Count == 0) continue;
                int platformIndex = FindSectionIndex(station.Location);
                if (platformIndex >= 0)
                {
                    platformSectionIndexes[id] = platformIndex;
                    if (platformIndex + 1 < sectionManager.Sections.Count)
                        nextSectionIndexes[id] = platformIndex + 1;
                }
            }

            if (stations.Count == 0)
            {
                MapLog.Write("No BVE stations found; PSD outputs stay inactive.");
            }
        }

        private static double ResolveStopWindow(Station station)
        {
            if (LcfMapConfig.StopWindow > 0) return LcfMapConfig.StopWindow;
            double max = Math.Abs(station.MarginMax);
            double min = Math.Abs(station.MarginMin);
            double window = Math.Min(max, min);
            return window > 0 ? window : 1.0;
        }

        /// <summary>
        /// 站台门打开时，将站台所在闭塞与下一闭塞的当前索引设为 9（0/0）。
        /// 这同时覆盖速度码和 Signal.csv 中 0/0 对应的信号外观（红灯占用）。
        /// 普通信号不安装任何补丁，完全由 BVE 和 Signal.csv 决定。
        /// </summary>
        private void InstallSignalPatches()
        {
            if (sectionManager?.Sections == null) return;
            ISignalPatchFactory factory = Extensions.GetExtension<ISignalPatchFactory>();
            if (factory == null) return;

            Dictionary<int, int> sectionStations = new Dictionary<int, int>();
            foreach (PsdStation station in stations)
            {
                if (platformSectionIndexes.TryGetValue(station.Id, out int platformIndex))
                    sectionStations[platformIndex] = station.Id;
                if (nextSectionIndexes.TryGetValue(station.Id, out int nextIndex))
                    sectionStations[nextIndex] = station.Id;
            }

            foreach (KeyValuePair<int, int> pair in sectionStations)
            {
                int sectionIndex = pair.Key;
                int stationId = pair.Value;
                if (sectionIndex < 0 || sectionIndex >= sectionManager.Sections.Count) continue;
                Section section = sectionManager.Sections[sectionIndex] as Section;
                if (section == null) continue;
                int stopCode = LcfSpeedCodes.Stop.Index;
                signalPatches.Add(factory.Patch(
                    nameof(LcfMapPlugin) + ".PsdZero." + sectionIndex,
                    section,
                    source => IsPsdOpenForStation(stationId) ? stopCode : source));
            }
        }

        private bool IsPsdOpenForStation(int stationId)
        {
            return !LcfOutputMaskInterface.IsOutputMasked
                   && snapshot != null
                   && snapshot.IsOpen
                   && snapshot.HasPlatformDoors
                   && snapshot.StationId == stationId;
        }

        private static int GetIndex(Dictionary<int, int> map, int key) =>
            map.TryGetValue(key, out int value) ? value : -1;

        private int FindSectionIndex(double location)
        {
            if (sectionManager?.Sections == null || sectionManager.Sections.Count == 0) return -1;
            int index = 0;
            for (int i = 0; i < sectionManager.Sections.Count; i++)
            {
                if (sectionManager.Sections[i].Location <= location + 1e-6) index = i;
                else break;
            }
            return index;
        }

        /// <summary>
        /// 读取 BVE 车门。CarDoor 在关门动画期间 AreAllClosed 仍为 false，
        /// 因此分别读取 State / IsOpen 与 TimeLeftToCompleteClosing：
        /// 关门指令一发出 TimeLeftToCompleteClosing 就大于 0，可立即触发 PSD 关门延时。
        /// </summary>
        private LcfDoorState ReadDoorState(out string rawDetail)
        {
            rawDetail = "";
            try
            {
                DoorSet doors = scenario?.Vehicle?.Doors;
                if (doors == null) return default;

                bool anyStateOpen = false;
                bool anyIsOpen = false;
                int maxTimeLeft = 0;
                List<string> parts = new List<string>();
                foreach (DoorSide side in new[] { DoorSide.Left, DoorSide.Right })
                {
                    SideDoorSet sideDoors = doors.GetSide(side);
                    if (sideDoors == null)
                    {
                        parts.Add($"{side}:null");
                        continue;
                    }

                    bool sideStateOpen = false;
                    bool sideIsOpen = false;
                    int sideTimeLeft = 0;
                    foreach (CarDoor door in sideDoors.CarDoors)
                    {
                        if (door == null) continue;
                        if (door.State == DoorState.Open) sideStateOpen = true;
                        if (door.IsOpen) sideIsOpen = true;
                        if (door.TimeLeftToCompleteClosing > sideTimeLeft)
                            sideTimeLeft = door.TimeLeftToCompleteClosing;
                    }
                    anyStateOpen |= sideStateOpen;
                    anyIsOpen |= sideIsOpen;
                    if (sideTimeLeft > maxTimeLeft) maxTimeLeft = sideTimeLeft;
                    // timeLeft 每帧递减，不放进日志签名以免刷屏；关门过程由 doorClosing 标记。
                    parts.Add($"{side}:state={(sideStateOpen ? "Open" : "Close")},isOpen={sideIsOpen}");
                }

                bool allClosed;
                try { allClosed = doors.AreAllClosed; }
                catch { allClosed = !anyStateOpen && !anyIsOpen && maxTimeLeft <= 0; }
                rawDetail = $"L/R[{string.Join(" | ", parts)}] allClosed={allClosed}";
                return LcfDoorStateReader.FromRaw(anyStateOpen, anyIsOpen, maxTimeLeft, allClosed);
            }
            catch
            {
                // 个别情况下取不到车门包装对象时按关闭处理。
            }
            return default;
        }

        private void LogChanges(VehicleState state, string doorRaw)
        {
            int signal = sectionManager?.CurrentSectionSignalIndex ?? -1;
            bool changed = currentSectionIndex != lastLoggedSection
                           || signal != lastLoggedSignal
                           || snapshot.IsOpen != lastLoggedPsdOpen
                           || snapshot.IsMoving != lastLoggedPsdMoving
                           || snapshot.TargetOpen != lastLoggedPsdTarget
                           || snapshot.IsOperating != lastLoggedPsdOperating
                           || snapshot.IsOpening != lastLoggedPsdOpening
                           || snapshot.IsClosing != lastLoggedPsdClosing
                           || snapshot.CommunicationActive != lastLoggedCommunication
                           || snapshot.DoorOpen != lastLoggedDoorOpen
                           || snapshot.DoorClosing != lastLoggedDoorClosing
                           || doorRaw != lastLoggedDoorRaw
                           || snapshot.StationId != lastLoggedStationId;
            if (!changed) return;

            lastLoggedSection = currentSectionIndex;
            lastLoggedSignal = signal;
            lastLoggedPsdOpen = snapshot.IsOpen;
            lastLoggedPsdMoving = snapshot.IsMoving;
            lastLoggedPsdTarget = snapshot.TargetOpen;
            lastLoggedPsdOperating = snapshot.IsOperating;
            lastLoggedPsdOpening = snapshot.IsOpening;
            lastLoggedPsdClosing = snapshot.IsClosing;
            lastLoggedCommunication = snapshot.CommunicationActive;
            lastLoggedDoorOpen = snapshot.DoorOpen;
            lastLoggedDoorClosing = snapshot.DoorClosing;
            lastLoggedDoorRaw = doorRaw;
            lastLoggedStationId = snapshot.StationId;

            LcfSpeedCodes.TryByIndex(signal, out LcfSpeedCode code);
            MapLog.Write($"loc={state.Location:F1} speed={state.Speed:F1} sec={currentSectionIndex} "
                         + $"signal={signal} code={code} "
                         + $"station={snapshot.StationId} psdOpen={snapshot.IsOpen} psdOperating={snapshot.IsOperating} "
                         + $"moving={snapshot.IsMoving} targetOpen={snapshot.TargetOpen} "
                         + $"opening={snapshot.IsOpening} closing={snapshot.IsClosing} comm={snapshot.CommunicationActive} "
                         + $"aligned={snapshot.StopAligned} doorOpen={snapshot.DoorOpen} doorClosing={snapshot.DoorClosing} "
                         + $"raw={doorRaw}");
        }
    }
}
