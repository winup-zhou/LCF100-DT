using System;
using System.Collections.Generic;

namespace Lcf100Dt.Map
{
    public sealed class PsdStation
    {
        public int Id;
        public string Name = "";
        public double StopPosition;
        public double PlatformLength = 140.0;
        public bool HasPlatformDoors = true;
        public bool Virtual;
        public bool Pass;
        public double StopWindow = 1.0;

        /// <summary>检测到车门打开后，站台门“开始动作”前的延迟 [ms]。</summary>
        public double PsdOpenDelayMs = 2000.0;

        /// <summary>检测到车门开始关闭后，站台门“开始动作”前的延迟 [ms]。</summary>
        public double PsdCloseDelayMs = 2000.0;

        /// <summary>站台门从开始打开到完全打开所需时间 [ms]；0 表示瞬间到位。</summary>
        public double PsdOpenDurationMs;

        /// <summary>站台门从开始关闭到完全关闭所需时间 [ms]；0 表示瞬间到位。</summary>
        public double PsdCloseDurationMs;

        /// <summary>开始动作延迟的随机波动范围 [±ms]。</summary>
        public double PsdRandomRangeMs = 500.0;
        public bool PsdFault;
    }

    public sealed class PsdSnapshot
    {
        public int StationId;
        public double StopPosition;
        public bool HasPlatformDoors;

        /// <summary>
        /// 站台门是否处于打开/未完全关闭状态。
        /// 与 CASCO 轨旁最新接口一致：站台门开始动作后直到完全关闭前保持 true
        ///（包括开门动作、开门到位、关门等待与关门动作过程）。
        /// </summary>
        public bool IsOpen;

        /// <summary>站台门是否正在执行打开或关闭动作（开始动作延迟等待期间为 false）。</summary>
        public bool IsMoving;

        /// <summary>轨旁模拟的站台门目标状态（最近一次调度的目标）。</summary>
        public bool TargetOpen;

        /// <summary>站台门动作已调度或正在动作（等待开始动作延迟 || IsMoving）。</summary>
        public bool IsOperating;

        /// <summary>站台门开门操作进行中（目标为开且 IsOperating）。</summary>
        public bool IsOpening;

        /// <summary>站台门关门操作进行中（目标为关且 IsOperating）。</summary>
        public bool IsClosing;

        public bool IsFault;
        public bool StatusUnknown;
        public bool StopAligned;

        /// <summary>本次模拟采用的车门目标状态（外部控制优先，否则为 BVE 车门）。</summary>
        public bool DoorOpen;

        /// <summary>本次模拟采用的车门“关门进行中”状态（BVE 关门动画或外部控制标记）。</summary>
        public bool DoorClosing;

        /// <summary>
        /// 站台门通信原始条件（未做 500ms 闪烁）：有站台门 + 停准 + 无故障，
        /// 且在以下任一过程内：
        ///   1) 站台门开门操作全过程（从开门请求到完全打开）；
        ///   2) 实际车门关闭全过程（CarDoor.TimeLeftToCompleteClosing&gt;0，或外部控制标记）；
        ///   3) 站台门正在执行开关门动作（IsMoving，含关门动作）。
        /// 面板由车辆插件按 500ms 周期闪烁；过程结束后立即停止，无站台门/未停准则不显示。
        /// </summary>
        public bool CommunicationActive;

        public bool IsClosed => HasPlatformDoors && !IsOpen && !StatusUnknown;
    }

    /// <summary>
    /// 轨旁站台门联动模拟（对齐 CASCO 轨旁最新模型）。
    ///
    /// 输入使用两个独立的车门信号：
    ///   doorOpenTarget —— 车门目标为打开；其下降沿表示“车门开始关闭”，
    ///                     关门延时从此开始计时，不等待车门完全关闭；
    ///   doorClosing    —— 车门关闭动作进行中（BVE 的 TimeLeftToCompleteClosing&gt;0）。
    ///
    /// 每次调度的时序：
    ///   [开始动作延迟 delay（可叠加随机波动）] → [动作时长 duration，期间 IsMoving=true] → 到位。
    /// delay 为 null 覆盖时，使用调用方指定的精确延时且不叠加随机波动。
    /// 与 CASCO 一致：动作开始后、完全关闭前 IsOpen 保持 true；等待动作延迟期间 IsMoving=false。
    ///
    /// 联动前提：仅当车辆停准——位于当前车站停准窗内且速度不高于停稳阈值（StopAligned=true），
    /// 且本站设有站台门、无故障——才响应车门开/关边沿并驱动站台门。未停准（含区间运行、
    /// 越过停车点、未停稳）时立即复位站台门状态，不驱动开/关门动作；
    /// BVE 车门与 PsdControlInterface 的外部控制输入均受此前提约束。
    ///
    /// 车载输出屏蔽期间（outputMasked=true）：车载与轨旁通信无效化，PSD 控制单元不动作——
    /// 忽略车门/外部控制输入并复位为默认关闭状态，返回默认 PsdSnapshot（StationId=0、
    /// HasPlatformDoors=false、StopAligned=false 等）；解除后重新按停准与车门状态联动。
    /// </summary>
    public sealed class PsdSimulator
    {
        private readonly Random random;

        private PsdStation lastStation;
        private bool wasAligned;
        private bool lastDoorOpen;
        private bool isOpen;
        private bool isOperating;
        private bool targetOpen;
        private bool isMoving;
        private double actionStartMs = -1;
        private double actionDelayMs;
        private double actionDurationMs;
        private bool stopAligned;
        private bool isFault;

        public PsdSimulator(int? randomSeed = null)
        {
            random = randomSeed.HasValue ? new Random(randomSeed.Value) : new Random();
        }

        public PsdSnapshot Snapshot { get; private set; } = new PsdSnapshot();

        public PsdStation CurrentStation { get; private set; }

        public PsdStation FindStation(double location, IList<PsdStation> stations, double platformLength)
        {
            if (stations == null || stations.Count == 0) return null;
            PsdStation nearest = null;
            double nearestDistance = double.MaxValue;
            foreach (PsdStation station in stations)
            {
                double distance = Math.Abs(location - station.StopPosition);
                double area = Math.Max(station.PlatformLength, platformLength);
                if (area <= 0) area = 140.0;
                // 进入站台范围附近才视为“本站”；区间内不输出本站 PSD 状态。
                if (distance > area * 0.5 + 50.0) continue;
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = station;
                }
            }
            return nearest;
        }

        public void Reset()
        {
            lastStation = null;
            wasAligned = false;
            lastDoorOpen = false;
            isOpen = false;
            isOperating = false;
            targetOpen = false;
            isMoving = false;
            actionStartMs = -1;
            actionDelayMs = 0;
            actionDurationMs = 0;
            stopAligned = false;
            isFault = false;
            CurrentStation = null;
            Snapshot = new PsdSnapshot();
        }

        public PsdSnapshot Update(
            double timeMs,
            double location,
            double speedKmh,
            bool doorOpenTarget,
            bool doorClosing,
            IList<PsdStation> stations,
            double platformLength,
            double stoppedSpeedKmh,
            bool globalFault,
            double? openDelayOverrideMs = null,
            double? closeDelayOverrideMs = null,
            bool outputMasked = false)
        {
            if (outputMasked)
            {
                // 新旧信号系统转换：车载屏蔽期间与轨旁通信无效化，PSD 控制单元不动作。
                // 忽略所有车门/外部输入并复位为默认关闭状态，解除后重新建立联动。
                ClearSimulationState();
                lastStation = null;
                stopAligned = false;
                isFault = false;
                CurrentStation = null;
                Snapshot = new PsdSnapshot();
                return Snapshot;
            }

            PsdStation station = FindStation(location, stations, platformLength);
            CurrentStation = station;

            bool hasPlatformDoors = station != null && station.HasPlatformDoors && !station.Virtual;
            double window = station != null && station.StopWindow > 0 ? station.StopWindow : 1.0;
            bool aligned = station != null
                && Math.Abs(location - station.StopPosition) <= window
                && Math.Abs(speedKmh) <= Math.Max(0.0, stoppedSpeedKmh);
            bool fault = globalFault || (station != null && station.PsdFault);

            if (station != lastStation)
            {
                lastStation = station;
                ClearSimulationState();
            }

            // StopAligned 只表示停准窗条件；面板上的“站台门停准/通信”还要
            // 结合 HasPlatformDoors 显示。LCF100-DT 门使能按零速另行判断。
            stopAligned = aligned;
            isFault = fault;

            // 站台门联动必须满足“车辆停准”：位于当前车站停准窗内且速度不高于停稳阈值，
            // 同时本站设有站台门且无故障。不满足时立即复位，不响应车门开/关边沿；
            // BVE 车门和 PsdControlInterface 的外部输入都在该前提之后才处理。
            if (station == null || !hasPlatformDoors || !aligned || fault)
            {
                wasAligned = false;
                lastDoorOpen = false;
                isOpen = false;
                isOperating = false;
                targetOpen = false;
                isMoving = false;
                actionStartMs = -1;
                actionDelayMs = 0;
                actionDurationMs = 0;
            }
            else
            {
                if (!wasAligned)
                {
                    wasAligned = true;
                    // 重新停准后按当前车门目标重新建立联动：若车门已开着，
                    // 会从此刻开始按开门延时打开站台门。
                    lastDoorOpen = false;
                    isOpen = false;
                    isOperating = false;
                    targetOpen = false;
                    isMoving = false;
                    actionStartMs = -1;
                    actionDurationMs = 0;
                }

                if (doorOpenTarget != lastDoorOpen)
                {
                    // 车门开门/关门指令边沿：关门延时从“开始关门”起算，而不是等车门关好。
                    lastDoorOpen = doorOpenTarget;
                    ScheduleAction(
                        doorOpenTarget,
                        timeMs,
                        station,
                        doorOpenTarget ? openDelayOverrideMs : closeDelayOverrideMs);
                }

                if (isOperating && actionStartMs >= 0)
                {
                    double elapsed = LcfTime.ForwardDeltaMs(actionStartMs, timeMs);
                    if (elapsed >= actionDelayMs)
                    {
                        if (elapsed >= actionDelayMs + actionDurationMs)
                        {
                            // 动作到位。
                            isOpen = targetOpen;
                            isOperating = false;
                            isMoving = false;
                            actionStartMs = -1;
                        }
                        else
                        {
                            // 已开始动作但尚未到位：站台门仍按“未完全关闭”处理。
                            isOpen = true;
                            isMoving = true;
                        }
                    }
                    else
                    {
                        isMoving = false;
                    }
                }
            }

            bool isOpening = isOperating && targetOpen;
            bool isClosing = isOperating && !targetOpen;
            bool communicationActive = hasPlatformDoors
                && aligned
                && !fault
                && (isOpening || doorClosing || isMoving);

            Snapshot = new PsdSnapshot
            {
                StationId = station?.Id ?? 0,
                StopPosition = station?.StopPosition ?? 0.0,
                HasPlatformDoors = hasPlatformDoors,
                IsOpen = isOpen,
                IsMoving = isMoving,
                TargetOpen = targetOpen,
                IsOperating = isOperating,
                IsOpening = isOpening,
                IsClosing = isClosing,
                IsFault = fault,
                StatusUnknown = false,
                StopAligned = stopAligned,
                DoorOpen = doorOpenTarget,
                DoorClosing = doorClosing,
                CommunicationActive = communicationActive,
            };
            return Snapshot;
        }

        private void ClearSimulationState()
        {
            wasAligned = false;
            lastDoorOpen = false;
            isOpen = false;
            isOperating = false;
            targetOpen = false;
            isMoving = false;
            actionStartMs = -1;
            actionDelayMs = 0;
            actionDurationMs = 0;
        }

        private void ScheduleAction(
            bool open,
            double timeMs,
            PsdStation station,
            double? delayOverrideMs)
        {
            targetOpen = open;
            actionStartMs = timeMs;
            if (delayOverrideMs.HasValue)
            {
                // 指定延时用于精确同步，不再叠加随机波动。
                actionDelayMs = Math.Max(0.0, delayOverrideMs.Value);
            }
            else
            {
                double baseDelay = open ? station.PsdOpenDelayMs : station.PsdCloseDelayMs;
                double range = Math.Max(0.0, station.PsdRandomRangeMs);
                double jitter = range > 0.0 ? (random.NextDouble() * 2.0 - 1.0) * range : 0.0;
                actionDelayMs = Math.Max(0.0, baseDelay + jitter);
            }
            actionDurationMs = Math.Max(0.0, open ? station.PsdOpenDurationMs : station.PsdCloseDurationMs);
            isOperating = true;
            isMoving = false;
        }
    }
}
