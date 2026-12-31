namespace Lcf100Dt.Map
{
    /// <summary>司机台模式选择开关位置，顺序与面板刻字一致：EUM → 0 → RM → CM。</summary>
    public enum LcfMode
    {
        EUM = 0,
        Neutral = 1,
        RM = 2,
        CM = 3,
    }

    public static class LcfModeExtensions
    {
        public static string ToDisplayText(this LcfMode mode)
        {
            switch (mode)
            {
                case LcfMode.EUM: return "EUM";
                case LcfMode.Neutral: return "0";
                case LcfMode.RM: return "RM";
                case LcfMode.CM: return "CM";
                default: return "?";
            }
        }
    }
}
