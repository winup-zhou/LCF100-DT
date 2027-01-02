namespace Lcf100Dt.Map
{
    /// <summary>
    /// 新旧信号系统转换时的车载输入屏蔽规则。
    ///
    /// 车载输出屏蔽启用期间（<see cref="LcfOutputMaskInterface.IsOutputMasked"/>），
    /// LCF100-DT 将车辆侧输入按“驾驶室未激活、手柄 N+EB”处理：
    ///   - 驾驶室激活 = false（ATP 未就绪，自检复位/等待，防护不生效）；
    ///   - 牵引手柄 = N（0 级）；
    ///   - 换向手柄 = N（既非向前也非向后）；
    ///   - 制动手柄 = EB（制动已施加）；
    ///   - 定速模式不由旧 ATP 干预（屏蔽期间跳过 AtsHandles 写入）。
    /// 未屏蔽时所有输入原样返回。本策略与 BVE 类型解耦，便于独立测试。
    ///
    /// 说明：屏蔽的是 LCF100-DT 对输入的“感知”，不会改写实际 BVE 钥匙/手柄；
    /// 模式开关与速度表实际速度不在此策略内；PSD/门使能由 MAP 在屏蔽期间停止发布（通信无效化）。
    /// </summary>
    public static class LcfOnboardInputPolicy
    {
        /// <summary>屏蔽时牵引手柄的等效级位（N 位 = 0）。</summary>
        public const int NeutralPowerNotch = 0;

        /// <summary>屏蔽时驾驶室按未激活处理。</summary>
        public static bool EffectiveCabActive(bool cabActive, bool masked) => !masked && cabActive;

        /// <summary>屏蔽时换向手柄按 N 位处理（不向前）。</summary>
        public static bool EffectiveReverserForward(bool reverserForward, bool masked) => !masked && reverserForward;

        /// <summary>屏蔽时换向手柄按 N 位处理（不向后）。</summary>
        public static bool EffectiveReverse(bool reverse, bool masked) => !masked && reverse;

        /// <summary>屏蔽时制动手柄按 EB 处理（制动已施加）。</summary>
        public static bool EffectiveBrakeApplied(bool brakeApplied, bool masked) => masked || brakeApplied;

        /// <summary>屏蔽时牵引手柄按 N 位（0 级）处理。</summary>
        public static int EffectivePowerNotch(int powerNotch, bool masked) =>
            masked ? NeutralPowerNotch : powerNotch;
    }
}
