namespace Lcf100Dt.Map
{
    /// <summary>
    /// 输出屏蔽接口（为“新旧信号系统转换”功能预留）。
    ///
    /// 默认不屏蔽，LCF100-DT 按原有逻辑写入 ATS 手柄（AtsHandles）。其他插件可调用
    /// <see cref="Enable"/> 临时屏蔽 LCF100-DT 对 AtsHandles 的写入，由新系统自行控制手柄；
    /// 调用 <see cref="Disable"/> 恢复。
    ///
    /// 屏蔽期间的行为：
    ///   - 仅抑制 LCF100-DT 对 AtsHandles 的写入（牵引切除、常用/紧急制动等手柄干预不再施加）；
    ///   - 进入屏蔽时不清零面板、不停蜂鸣、不改写手柄；
    ///   - 面板 300–312、蜂鸣声音，以及内部模式/自检/防护状态照常运行与输出；
    ///   - 解除屏蔽后立即恢复 AtsHandles 写入。
    ///
    /// 约定由“新旧信号系统转换”控制插件统一开关；本接口为静态全局状态、线程安全。
    /// </summary>
    public static class LcfOutputMaskInterface
    {
        private static volatile bool outputMasked;

        /// <summary>当前是否启用了输出屏蔽。</summary>
        public static bool IsOutputMasked => outputMasked;

        /// <summary>启用输出屏蔽：停止 LCF100-DT 对 ATS 手柄（AtsHandles）的写入。</summary>
        public static void Enable()
        {
            outputMasked = true;
        }

        /// <summary>关闭输出屏蔽：恢复 LCF100-DT 对 ATS 手柄的写入。</summary>
        public static void Disable()
        {
            outputMasked = false;
        }

        /// <summary>设置输出屏蔽状态。</summary>
        public static void SetOutputMasked(bool masked)
        {
            outputMasked = masked;
        }

        /// <summary>清除输出屏蔽（场景关闭时调用）。</summary>
        public static void Reset()
        {
            outputMasked = false;
        }
    }
}
