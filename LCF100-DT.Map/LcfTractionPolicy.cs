namespace Lcf100Dt.Map
{
    /// <summary>
    /// LCF100-DT 牵引切除策略：
    ///   - 模式开关在 0 位（Neutral）：切除牵引，司机手柄有牵引输出车辆也不会移动；
    ///   - ATP 自检期间：无论模式开关在 EUM/0/RM/CM 哪一档，均切除牵引（设备尚未就绪）；
    ///   - 自检结束后的 EUM/RM/CM：不干预司机牵引手柄（EUM 为非限制人工驾驶）。
    /// 制动和换向手柄不受本策略影响。
    /// </summary>
    public static class LcfTractionPolicy
    {
        public static bool CutTraction(LcfMode mode, bool selfTestActive)
        {
            if (selfTestActive) return true;
            return mode == LcfMode.Neutral;
        }
    }
}
