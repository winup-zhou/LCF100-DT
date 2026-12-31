namespace Lcf100Dt.Map
{
    /// <summary>
    /// 轨旁插件读取到的车门状态（与 BVE 类型解耦，便于独立测试）。
    /// BVE 的 CarDoor 只有“关闭耗时” TimeLeftToCompleteClosing，没有单独的开门耗时；
    /// 关门动画进行期间 AreAllClosed 仍为 false，因此不能再用 !AreAllClosed 判断开门。
    /// </summary>
    public struct LcfDoorState
    {
        /// <summary>车门目标为打开（任意一侧处于打开状态或正在打开）。</summary>
        public bool OpenTarget;

        /// <summary>车门关闭过程进行中（任意一扇门 TimeLeftToCompleteClosing &gt; 0）。</summary>
        public bool Closing;

        /// <summary>任意一扇门仍处于打开或正在关闭。</summary>
        public bool AnyOpen;

        /// <summary>BVE 报告的 AreAllClosed。</summary>
        public bool AllClosed;

        /// <summary>是否成功读取到 BVE 车门对象。</summary>
        public bool Available;

        // 原始字段仅用于日志核对 BVE 语义。
        public bool RawStateOpen;
        public bool RawIsOpen;
        public int RawMaxTimeLeftMs;
    }

    public static class LcfDoorStateReader
    {
        /// <summary>
        /// 由 CarDoor 原始字段推导轨旁使用的两个独立状态：
        ///   OpenTarget：非关门过程中，任意一扇门 State==Open 或 IsOpen==true；
        ///   Closing：任意一扇门 TimeLeftToCompleteClosing&gt;0（或尚未全关且 State 已为 Close）。
        /// BVE 关门时 TimeLeftToCompleteClosing 从 CloseTime 递减到 0，全程大于 0；
        /// 因此关门指令一发出即可 StartClosing，而不是等 AreAllClosed 变 true。
        /// </summary>
        public static LcfDoorState FromRaw(
            bool anyDoorStateOpen,
            bool anyDoorIsOpen,
            int maxTimeLeftToCompleteClosingMs,
            bool allClosed,
            bool available = true)
        {
            bool closing = maxTimeLeftToCompleteClosingMs > 0
                           || (!allClosed && !anyDoorStateOpen && !anyDoorIsOpen);
            bool openTarget = !closing && (anyDoorStateOpen || anyDoorIsOpen);
            return new LcfDoorState
            {
                OpenTarget = openTarget,
                Closing = closing,
                AnyOpen = anyDoorIsOpen || anyDoorStateOpen || closing,
                AllClosed = allClosed,
                Available = available,
                RawStateOpen = anyDoorStateOpen,
                RawIsOpen = anyDoorIsOpen,
                RawMaxTimeLeftMs = maxTimeLeftToCompleteClosingMs,
            };
        }

        public static LcfDoorState FromExternal(bool doorOpen, bool doorClosing)
        {
            return new LcfDoorState
            {
                OpenTarget = doorOpen,
                Closing = doorClosing,
                AnyOpen = doorOpen || doorClosing,
                AllClosed = !doorOpen && !doorClosing,
                Available = true,
            };
        }
    }
}
