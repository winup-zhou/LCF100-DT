using System;

namespace Lcf100Dt.Map
{
    /// <summary>
    /// 其他插件控制 LCF100-DT 站台门模拟的写接口（与只读的 <see cref="PsdInterface"/> 配套）。
    ///
    /// 默认情况下，MAP 插件每个 Tick 直接读取 BVE 车门（CarDoor.State / IsOpen /
    /// TimeLeftToCompleteClosing）：车门开门后按 opendelay 开站台门，车门开始关闭
    /// （关门指令发出、TimeLeftToCompleteClosing&gt;0）后按 closedelay 关站台门。
    ///
    /// 外部插件只要调用本接口的任意控制方法，MAP 就改为使用这里提供的车门状态，
    /// 站台门仍按本站配置的开/关门延时（及随机波动）动作；也可以给单次请求指定
    /// 精确延时（毫秒，指定后不再叠加随机波动）。调用 <see cref="Release"/> 后，
    /// MAP 从下一次 Tick 起恢复读取 BVE 车门。
    ///
    /// 接口约定：
    ///   - <see cref="Open"/> / <see cref="Close"/> 只改变车门目标，边沿触发延时；
    ///     连续重复调用同一状态不会重新计时。
    ///   - 若希望“站台门通信”灯随外部车门关闭过程持续闪烁，请在关车门期间调用
    ///     <see cref="SetDoorClosing"/>(true)（或直接使用 <see cref="SetDoorState"/>），
    ///     并在外部车门完全关闭后调用 SetDoorClosing(false)。外部开门请求（Open）
    ///     会在站台门开门操作全过程（含开始动作延时与动作时长）内维持通信。
    ///   - 所有方法线程安全；状态在下一次 MAP Tick 生效。
    ///   - 外部控制同样受停准条件约束：车辆未停准（不在车站停准窗内或未停稳）时只记录车门目标，
    ///     不会驱动站台门动作；车辆停准后才按目标与延时执行联动。
    /// </summary>
    public static class PsdControlInterface
    {
        private static readonly object Sync = new object();

        private static bool active;
        private static bool doorOpen;
        private static bool doorClosing;
        private static double? openDelayOverrideMs;
        private static double? closeDelayOverrideMs;

        /// <summary>是否已由外部插件接管站台门联动（调用过任一控制方法且未 Release）。</summary>
        public static bool IsExternallyControlled
        {
            get { lock (Sync) return active; }
        }

        /// <summary>外部插件提供的车门目标：true=开门，false=关门。</summary>
        public static bool DoorOpen
        {
            get { lock (Sync) return doorOpen; }
        }

        /// <summary>外部插件提供的“车门关闭过程进行中”标志，用于通信灯窗口。</summary>
        public static bool DoorClosing
        {
            get { lock (Sync) return doorClosing; }
        }

        /// <summary>请求打开站台门。delayMs 为空时使用本站 opendelay（含随机波动）。</summary>
        public static void Open(double? delayMs = null) => SetDoorOpen(true, delayMs);

        /// <summary>
        /// 请求关闭站台门；从调用这一刻开始计算关门延时（不必等车门关好）。
        /// delayMs 为空时使用本站 closedelay（含随机波动）。
        /// </summary>
        public static void Close(double? delayMs = null) => SetDoorOpen(false, delayMs);

        /// <summary>
        /// 设置外部车门目标。目标发生变化的边沿会启动站台门开/关门延时：
        /// false→true 为开门延时；true→false 为关门延时。
        /// delayMs 不为空时覆盖本站配置并取消随机波动。
        /// 目标设为打开时自动清除 DoorClosing 标志。
        /// </summary>
        public static void SetDoorOpen(bool open, double? delayMs = null)
        {
            lock (Sync)
            {
                bool changed = !active || doorOpen != open;
                active = true;
                doorOpen = open;
                if (open) doorClosing = false;
                if (changed && delayMs.HasValue)
                {
                    double delay = Math.Max(0.0, delayMs.Value);
                    if (open) openDelayOverrideMs = delay;
                    else closeDelayOverrideMs = delay;
                }
            }
        }

        /// <summary>
        /// 设置“外部车门关闭过程进行中”标志。true 时会同时把车门目标置为关闭
        /// （若目标此前为打开则从本次调用开始计关门延时），false 表示车门已完全关闭。
        /// </summary>
        public static void SetDoorClosing(bool closing)
        {
            lock (Sync)
            {
                active = true;
                doorClosing = closing;
                if (closing) doorOpen = false;
            }
        }

        /// <summary>
        /// 一次性设置外部车门目标与关门进行标志，适合每个 Tick 同步外部车门状态：
        /// openTarget=true 表示车门目标打开；openTarget=false 且 closing=true 表示
        /// 车门正在关闭（关闭过程全程通信灯闪）；两者都 false 表示车门已完全关闭。
        /// </summary>
        public static void SetDoorState(bool openTarget, bool closing, double? delayMs = null)
        {
            lock (Sync)
            {
                bool changed = !active || doorOpen != openTarget;
                active = true;
                if (openTarget)
                {
                    doorOpen = true;
                    doorClosing = false;
                }
                else
                {
                    doorOpen = false;
                    doorClosing = closing;
                }
                if (changed && delayMs.HasValue)
                {
                    double delay = Math.Max(0.0, delayMs.Value);
                    if (openTarget) openDelayOverrideMs = delay;
                    else closeDelayOverrideMs = delay;
                }
            }
        }

        /// <summary>
        /// 放弃外部控制并清除待处理的延时覆盖；MAP 从下一次 Tick 起恢复读取 BVE 车门。
        /// 不会直接改写站台门当前开/关状态，后续边沿按 BVE 车门重新触发。
        /// </summary>
        public static void Release()
        {
            lock (Sync)
            {
                active = false;
                doorOpen = false;
                doorClosing = false;
                openDelayOverrideMs = null;
                closeDelayOverrideMs = null;
            }
        }

        /// <summary>与 <see cref="Release"/> 相同；同时用于场景切换时复位外部控制状态。</summary>
        public static void Reset() => Release();

        internal static PsdControlState ReadState()
        {
            lock (Sync)
            {
                return new PsdControlState
                {
                    Active = active,
                    DoorOpen = doorOpen,
                    DoorClosing = doorClosing,
                    OpenDelayOverrideMs = openDelayOverrideMs,
                    CloseDelayOverrideMs = closeDelayOverrideMs,
                };
            }
        }

        internal static void ConsumeDelayOverrides()
        {
            lock (Sync)
            {
                openDelayOverrideMs = null;
                closeDelayOverrideMs = null;
            }
        }
    }

    internal struct PsdControlState
    {
        public bool Active;
        public bool DoorOpen;
        public bool DoorClosing;
        public double? OpenDelayOverrideMs;
        public double? CloseDelayOverrideMs;
    }
}
