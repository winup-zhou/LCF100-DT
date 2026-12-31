namespace Lcf100Dt.Map
{
    /// <summary>
    /// 轨旁插件向其他插件提供的站台门（PSD）只读接口，风格与 CASCO 轨旁接口一致。
    /// 状态由当前玩家所在车站的轨旁模拟结果更新；未加载轨旁插件时为安全默认值。
    /// 需要控制站台门联动的插件请使用 <see cref="PsdControlInterface"/>。
    /// </summary>
    public static class PsdInterface
    {
        /// <summary>当前车站是否设置站台门。无站台门车站的停准/通信/故障灯均不显示。</summary>
        public static bool HasPlatformDoors { get; private set; }

        /// <summary>
        /// 站台门是否处于打开/未完全关闭状态。与 CASCO 轨旁最新接口一致：
        /// 站台门开始动作后直到完全关闭前保持 true（开门动作、开门到位、关门等待与关门动作）。
        /// </summary>
        public static bool IsOpen { get; private set; }

        /// <summary>站台门是否正在执行打开或关闭动作（开始动作延迟等待期间为 false）。</summary>
        public static bool IsMoving { get; private set; }

        /// <summary>轨旁模拟的站台门目标状态（最近一次调度的目标）。</summary>
        public static bool TargetOpen { get; private set; }

        /// <summary>站台门动作已调度或正在动作（开始动作延时等待 || IsMoving）。</summary>
        public static bool IsOperating { get; private set; }

        /// <summary>站台门开门操作进行中（目标为开且 IsOperating；等待延时或正在动作）。</summary>
        public static bool IsOpening { get; private set; }

        /// <summary>站台门关门操作进行中（目标为关且 IsOperating；自收到关门请求起，不等车门关好）。</summary>
        public static bool IsClosing { get; private set; }

        public static bool IsFault { get; private set; }
        public static bool StatusUnknown { get; private set; }

        /// <summary>轨旁停准窗条件（含无站台门车站）；显示灯时需再结合 HasPlatformDoors。</summary>
        public static bool StopAligned { get; private set; }

        /// <summary>本次联动采用的车门目标：true=开门，false=关门。</summary>
        public static bool DoorOpen { get; private set; }

        /// <summary>本次联动采用的车门“关门过程进行中”状态（BVE 关门动画或外部控制）。</summary>
        public static bool DoorClosing { get; private set; }

        /// <summary>
        /// 站台门通信原始条件（未做 500ms 闪烁）：有站台门 + 停准 + 无故障 +
        /// （站台门开门操作全过程 || 实际车门关闭全过程 || 站台门正在动作 IsMoving）。
        /// 画面上的“站台门通信”灯由车载 ATP 插件按 500ms 周期闪烁；
        /// 无站台门或未停准车站恒为 false。
        /// </summary>
        public static bool CommunicationActive { get; private set; }

        public static int StationId { get; private set; }
        public static double StopPosition { get; private set; }

        public static bool IsClosed => HasPlatformDoors && !IsOpen && !StatusUnknown;

        internal static void Update(PsdSnapshot snapshot)
        {
            HasPlatformDoors = snapshot.HasPlatformDoors;
            IsOpen = snapshot.IsOpen;
            IsMoving = snapshot.IsMoving;
            TargetOpen = snapshot.TargetOpen;
            IsOperating = snapshot.IsOperating;
            IsOpening = snapshot.IsOpening;
            IsClosing = snapshot.IsClosing;
            IsFault = snapshot.IsFault;
            StatusUnknown = snapshot.StatusUnknown;
            StopAligned = snapshot.StopAligned;
            DoorOpen = snapshot.DoorOpen;
            DoorClosing = snapshot.DoorClosing;
            CommunicationActive = snapshot.CommunicationActive;
            StationId = snapshot.StationId;
            StopPosition = snapshot.StopPosition;
        }

        internal static void Reset()
        {
            HasPlatformDoors = false;
            IsOpen = false;
            IsMoving = false;
            TargetOpen = false;
            IsOperating = false;
            IsOpening = false;
            IsClosing = false;
            IsFault = false;
            StatusUnknown = false;
            StopAligned = false;
            DoorOpen = false;
            DoorClosing = false;
            CommunicationActive = false;
            StationId = 0;
            StopPosition = 0.0;
        }
    }

    /// <summary>
    /// LCF100-DT 门使能接口。LCF100-DT 在零速时给出门使能：
    /// 不监督开门方向（左右门同时使能），没有自动开关门功能。
    /// </summary>
    public static class LcfDoorInterface
    {
        /// <summary>零速时为 true；左右门均使能，不区分开门方向。</summary>
        public static bool DoorEnable { get; private set; }

        /// <summary>零速门使能条件（与是否设置站台门无关）。</summary>
        public static bool StopAligned { get; private set; }

        public static bool SupervisesDirection => false;
        public static bool HasAutomaticDoorControl => false;

        internal static void Update(bool doorEnable)
        {
            StopAligned = doorEnable;
            DoorEnable = doorEnable;
        }

        internal static void Reset()
        {
            StopAligned = false;
            DoorEnable = false;
        }
    }
}
