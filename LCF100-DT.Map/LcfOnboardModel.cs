using System;

namespace Lcf100Dt.Map
{
    public sealed class LcfOnboardSettings
    {
        /// <summary>
        /// 距离目标速度不足该值 [km/h] 时点亮超速报警（13 号线课件：3 km/h；固定值，不从 INI 配置）。
        /// </summary>
        public double OverspeedWarningMarginKmh = 3.0;

        /// <summary>报警解除裕量 [km/h]；13 号线课件：距目标速度 6 km/h 时报警解除、可牵引；固定值。</summary>
        public double OverspeedReleaseMarginKmh = 6.0;

        /// <summary>距离最高安全速度不足该值 [km/h] 时施加最大常用制动（13 号线课件：2 km/h；固定值）。</summary>
        public double ServiceBrakeMarginKmh = 2.0;

        /// <summary>距最高安全速度达到该值 [km/h] 时缓解常用制动（13 号线课件：3 km/h；固定值）。</summary>
        public double ServiceBrakeReleaseMarginKmh = 3.0;

        /// <summary>RM 向前 / 向后目标与防护限速 [km/h]；固定值 25 / 20。</summary>
        public double RmForwardTargetKmh = 25.0;
        public double RmReverseTargetKmh = 20.0;
        public double SelfTestSeconds = 20.0;
        public double SelfTestBlinkPeriodMs = 500.0;
        public double CodeValidBlinkPeriodMs = 500.0;
        /// <summary>超速蜂鸣音响周期 [ms]：前半周期鸣响，后半周期静音（八通线操规：2 秒周期）。</summary>
        public double BuzzerPeriodMs = 2000.0;
        public double PsdCommunicationBlinkPeriodMs = 500.0;
        public bool SimulateAtpFault = false;
    }

    public sealed class LcfOnboardOutputs
    {
        public LcfMode Mode;
        public int ModePosition;
        public LcfSpeedCode SpeedCode;
        public bool HasValidCode;
        public double TargetSpeedKmh;
        public int TargetSpeedDeciKmh;
        public int ActualSpeedDeciKmh;
        public bool Running;
        public bool ZeroTargetSpeed;
        public bool OverspeedAlarm;
        public bool OverspeedBuzzer;
        public bool AtpFault;
        public bool CodeValidLamp;
        public bool PsdRunning;
        public bool PsdAligned;
        public bool PsdCommunication;
        public bool PsdFault;
        public bool DoorEnable;
        public bool BuzzerSoundActive;
        public bool SelfTestActive;
        public bool AtpInhibited;
        public bool TractionCut;
        public bool TractionCutRaw;
        public bool ServiceBrakeActive;
        public bool EmergencyBrakeActive;
        public double MaxSafeSpeedKmh;
        public double ServiceBrakeOnThresholdKmh;
        public double ServiceBrakeOffThresholdKmh;
        public double EmergencyBrakeThresholdKmh;
        public double OverspeedOnThresholdKmh;
        public double OverspeedOffThresholdKmh;
    }

    /// <summary>
    /// LCF100-DT 车载显示逻辑。与 BveEX / BVE 类型解耦，便于独立测试。
    /// 计算面板、声音、超速报警与最大安全速度防护（牵引切除/最大常用制动/紧急制动）；
    /// 车辆插件按输出写入 ATS 手柄。
    /// 依据 13 号线 ATP 课件：
    ///   - 超速报警（+蜂鸣+切除牵引）：距目标速度不足 3 km/h；距目标速度 6 km/h 解除、可牵引；
    ///   - 最大常用制动：接近最高安全速度（不足 2 km/h）；3 km/h 缓解；
    ///   - 紧急制动：达到最高安全速度（74/73 码即“超过目标速度 1 km/h”）；触发后必须停车才能缓解。
    /// </summary>
    public sealed class LcfOnboardModel
    {
        private readonly LcfOnboardSettings settings;
        private bool lastBrakeApplied;
        private bool tractionCutLatched;

        public LcfOnboardModel(LcfOnboardSettings settings = null)
        {
            this.settings = settings ?? new LcfOnboardSettings();
            Mode = LcfMode.Neutral; // 默认 0 位
        }

        public LcfOnboardSettings Settings => settings;
        public LcfMode Mode { get; private set; }
        public bool OverspeedWarning { get; private set; }
        public bool ServiceBrakeActive { get; private set; }
        public bool EmergencyBrakeActive { get; private set; }
        public double WarningStartMs { get; private set; } = -1;

        public void Reset()
        {
            Mode = LcfMode.Neutral;
            OverspeedWarning = false;
            ServiceBrakeActive = false;
            EmergencyBrakeActive = false;
            tractionCutLatched = false;
            WarningStartMs = -1;
            lastBrakeApplied = false;
        }

        /// <summary>
        /// 顺/逆时针旋转模式开关：+1 为顺时针（EUM→0→RM→CM），-1 为逆时针。
        /// 开关在 EUM 与 CM 两端有机械止挡，不循环。
        /// </summary>
        public bool RotateMode(int direction)
        {
            int next = (int)Mode + Math.Sign(direction);
            if (next < (int)LcfMode.EUM) next = (int)LcfMode.EUM;
            if (next > (int)LcfMode.CM) next = (int)LcfMode.CM;
            if (next == (int)Mode) return false;
            Mode = (LcfMode)next;
            if (Mode != LcfMode.CM && Mode != LcfMode.RM)
            {
                OverspeedWarning = false;
                WarningStartMs = -1;
            }
            return true;
        }

        public LcfOnboardOutputs Update(
            double timeMs,
            LcfSpeedCode currentCode,
            double speedKmh,
            bool reverse,
            double selfTestElapsedMs,
            bool psdHasPlatformDoors,
            bool psdStopAligned,
            bool psdCommunicationActive,
            bool psdFault,
            bool doorEnable = false,
            bool brakeApplied = false,
            int driverPowerNotch = 0,
            bool atpInhibited = false)
        {
            double speed = Math.Abs(speedKmh);
            bool hasCode = currentCode.IsValid;
            bool selfTestActive = settings.SelfTestSeconds > 0.0
                && selfTestElapsedMs >= 0.0
                && selfTestElapsedMs < settings.SelfTestSeconds * 1000.0;
            // ATP 未就绪：自检进行中，或尚未满足自检条件（驾驶室未激活/换向手柄不在前位等）。
            // 未就绪期间整机不工作、无故障闪灯；自检进行中额外点亮 ATP 故障灯闪烁。
            bool inhibit = atpInhibited || selfTestActive;

            double target;
            if (inhibit)
            {
                // ATP 未就绪/自检期间整机不进入运行：即使模式开关被打到 RM/CM，
                // 也不输出目标速度、运行/零目标指示、超速报警和实际速度。
                target = 0.0;
            }
            else if (Mode == LcfMode.CM)
            {
                target = hasCode ? currentCode.TargetSpeedKmh : 0.0;
            }
            else if (Mode == LcfMode.RM)
            {
                target = reverse ? settings.RmReverseTargetKmh : settings.RmForwardTargetKmh;
            }
            else
            {
                target = 0.0;
            }

            // 运行灯仅在 CM 位且目标速度 > 0 时点亮；RM 模式虽有目标速度（25/20 km/h），但不点运行灯。
            bool running = !inhibit && Mode == LcfMode.CM && target > 0.001;
            bool zeroTarget = !inhibit && Mode == LcfMode.CM && target <= 0.001;

            bool protectionActive = !inhibit && (Mode == LcfMode.CM || Mode == LcfMode.RM);

            // 13 号线课件：速度码 A/B 中 A 为当前闭塞最高安全速度，B 为下一闭塞目标速度。
            // 报警/切除牵引按目标速度 B；最大常用制动与紧急制动按最高安全速度 A。
            // RM 模式以 RM 限速（25/20 km/h）作为最高安全速度。
            double maxSafeSpeed = 0.0;
            if (protectionActive)
            {
                if (Mode == LcfMode.CM) maxSafeSpeed = hasCode ? currentCode.MaxSpeedKmh : 0.0;
                else if (Mode == LcfMode.RM) maxSafeSpeed = reverse ? settings.RmReverseTargetKmh : settings.RmForwardTargetKmh;
            }

            double onThreshold = target <= 0.001
                ? 0.0
                : Math.Max(0.0, target - Math.Max(0.0, settings.OverspeedWarningMarginKmh));
            double offThreshold = target <= 0.001
                ? 0.0
                : Math.Max(0.0, target - Math.Max(0.0, settings.OverspeedReleaseMarginKmh));

            if (!protectionActive)
            {
                OverspeedWarning = false;
                WarningStartMs = -1;
            }
            else if (!OverspeedWarning)
            {
                if (speed > onThreshold + 1e-6)
                {
                    OverspeedWarning = true;
                    WarningStartMs = timeMs;
                }
            }
            else if (speed <= offThreshold + 1e-6)
            {
                OverspeedWarning = false;
                WarningStartMs = -1;
            }

            // 最大常用制动（滞回）：speed > A-2 施加，speed <= A-3 缓解。
            double serviceBrakeOn = maxSafeSpeed <= 0.001
                ? 0.0
                : Math.Max(0.0, maxSafeSpeed - Math.Max(0.0, settings.ServiceBrakeMarginKmh));
            double serviceBrakeOff = maxSafeSpeed <= 0.001
                ? 0.0
                : Math.Max(0.0, maxSafeSpeed - Math.Max(0.0, settings.ServiceBrakeReleaseMarginKmh));
            if (!protectionActive || maxSafeSpeed <= 0.001)
            {
                ServiceBrakeActive = false;
            }
            else if (!ServiceBrakeActive)
            {
                if (speed > serviceBrakeOn + 1e-6) ServiceBrakeActive = true;
            }
            else if (speed <= serviceBrakeOff + 1e-6)
            {
                ServiceBrakeActive = false;
            }

            // 紧急制动（锁存）：达到最高安全速度时触发；触发后必须停车（speed<=0.05）才解除。
            // 牵引切除另行锁存：恢复牵引前司机必须将牵引手柄回零（离开牵引位）。
            // 速度码为 0/0（或 CM 无有效码，最高安全速度 0）时，任何移动都会触发紧急制动。
            bool emergencyCondition = maxSafeSpeed > 0.001
                ? speed >= maxSafeSpeed - 1e-6
                : speed > 0.01;
            if (!protectionActive)
            {
                EmergencyBrakeActive = false;
            }
            else if (!EmergencyBrakeActive)
            {
                if (emergencyCondition) EmergencyBrakeActive = true;
            }
            else if (speed <= 0.05)
            {
                EmergencyBrakeActive = false;
            }

            bool overspeedTractionCut = protectionActive && OverspeedWarning;
            bool rawTractionCut = LcfTractionPolicy.CutTraction(Mode, inhibit)
                                  || overspeedTractionCut
                                  || ServiceBrakeActive
                                  || EmergencyBrakeActive;
            // 牵引切除恢复锁存：只要发生过切除，即使原因已消失，也必须等司机牵引手柄
            // 回到 0 位（离开牵引位）才能恢复牵引；手柄在牵引位时继续保持 PowerNotch=0。
            if (rawTractionCut)
            {
                tractionCutLatched = true;
            }
            else if (driverPowerNotch <= 0)
            {
                tractionCutLatched = false;
            }
            bool tractionCut = rawTractionCut || tractionCutLatched;

            // 制动缓解后如仍处于超速报警状态，音响周期从头开始，
            // 使 2s 循环 WAV 与“超速蜂鸣”灯重新同步。
            if (OverspeedWarning && lastBrakeApplied && !brakeApplied)
            {
                WarningStartMs = timeMs;
            }
            lastBrakeApplied = brakeApplied;

            double warningElapsed = WarningStartMs >= 0
                ? LcfTime.ForwardDeltaMs(WarningStartMs, timeMs)
                : 0;
            // 八通线操规：速度接近目标速度时发出音响报警及报警灯；
            // 司机施加制动后切除音响，仅保留报警灯，直至速度降至解除值灯灭。
            bool soundActive = OverspeedWarning && !brakeApplied;
            bool buzzerOn = soundActive
                && LcfTime.IsBlinkOn(warningElapsed, settings.BuzzerPeriodMs);

            bool atpFault;
            if (settings.SimulateAtpFault)
            {
                atpFault = true;
            }
            else if (selfTestActive)
            {
                atpFault = LcfTime.IsBlinkOn(selfTestElapsedMs, settings.SelfTestBlinkPeriodMs);
            }
            else
            {
                atpFault = false;
            }

            bool codeValidLamp = hasCode
                && !inhibit
                && Mode != LcfMode.CM
                && LcfTime.IsBlinkOnAt(timeMs, settings.CodeValidBlinkPeriodMs);

            bool psdAligned = psdHasPlatformDoors && psdStopAligned;
            bool psdCommunication = psdAligned
                && psdCommunicationActive
                && LcfTime.IsBlinkOnAt(timeMs, settings.PsdCommunicationBlinkPeriodMs);

            int targetDeci = Math.Max(0, (int)Math.Round(target * 10.0));
            // 模式开关在 0 位或 ATP 自检期间速度表不工作：实际速度针输出为 0。
            int actualDeci = inhibit || Mode == LcfMode.Neutral
                ? 0
                : Math.Max(0, (int)Math.Round(speed * 10.0));

            return new LcfOnboardOutputs
            {
                Mode = Mode,
                ModePosition = (int)Mode,
                SpeedCode = currentCode,
                HasValidCode = hasCode,
                TargetSpeedKmh = target,
                TargetSpeedDeciKmh = targetDeci,
                ActualSpeedDeciKmh = actualDeci,
                Running = running,
                ZeroTargetSpeed = zeroTarget,
                OverspeedAlarm = OverspeedWarning,
                OverspeedBuzzer = buzzerOn,
                AtpFault = atpFault,
                CodeValidLamp = codeValidLamp,
                PsdRunning = true,
                PsdAligned = psdAligned,
                PsdCommunication = psdCommunication,
                PsdFault = psdFault,
                DoorEnable = doorEnable,
                BuzzerSoundActive = soundActive,
                SelfTestActive = selfTestActive,
                AtpInhibited = inhibit,
                TractionCut = tractionCut,
                TractionCutRaw = rawTractionCut,
                ServiceBrakeActive = ServiceBrakeActive,
                EmergencyBrakeActive = EmergencyBrakeActive,
                MaxSafeSpeedKmh = protectionActive ? maxSafeSpeed : 0.0,
                ServiceBrakeOnThresholdKmh = protectionActive ? serviceBrakeOn : 0.0,
                ServiceBrakeOffThresholdKmh = protectionActive ? serviceBrakeOff : 0.0,
                EmergencyBrakeThresholdKmh = protectionActive ? maxSafeSpeed : 0.0,
                OverspeedOnThresholdKmh = onThreshold,
                OverspeedOffThresholdKmh = offThreshold,
            };
        }
    }
}
