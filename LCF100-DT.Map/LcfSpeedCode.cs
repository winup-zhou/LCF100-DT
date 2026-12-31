using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lcf100Dt.Map
{
    /// <summary>LCF100-DT ATP 速度码：本闭塞最高安全速度 / 下一闭塞目标速度。</summary>
    public struct LcfSpeedCode : IEquatable<LcfSpeedCode>
    {
        public int MaxSpeedKmh;
        public int TargetSpeedKmh;
        public int Index;
        public string Label;
        public bool IsValid;

        public LcfSpeedCode(int maxSpeedKmh, int targetSpeedKmh, bool isValid = true, int index = -1)
        {
            MaxSpeedKmh = maxSpeedKmh;
            TargetSpeedKmh = targetSpeedKmh;
            Index = index;
            Label = maxSpeedKmh.ToString(CultureInfo.InvariantCulture) + "/"
                    + targetSpeedKmh.ToString(CultureInfo.InvariantCulture);
            IsValid = isValid;
        }

        public static LcfSpeedCode None => new LcfSpeedCode(0, 0, false, -1) { Label = "无码" };

        public bool Equals(LcfSpeedCode other) =>
            IsValid == other.IsValid
            && MaxSpeedKmh == other.MaxSpeedKmh
            && TargetSpeedKmh == other.TargetSpeedKmh;

        public override bool Equals(object obj) => obj is LcfSpeedCode other && Equals(other);

        public override int GetHashCode() => (IsValid ? 1 : 0) * 397 ^ (MaxSpeedKmh * 31 + TargetSpeedKmh);

        public override string ToString() => IsValid ? Label : "无码";
    }

    /// <summary>
    /// 手册与 13 号线 ATP 课件中出现的固定速度码。
    /// 这里只用于把“速度/目标速度”与面板显示互相校验；实际速度码由轨旁 section 设置下发。
    /// </summary>
    public static class LcfSpeedCodes
    {
        /// <summary>速度码索引起始值；0..8 视为无有效 ATP 码。</summary>
        public const int FirstCodeIndex = 9;

        public static readonly LcfSpeedCode Stop = new LcfSpeedCode(0, 0, true, FirstCodeIndex);

        /// <summary>
        /// 地图 Section.Begin 使用的速度码索引表：
        /// 9=0/0、10=20/0、11=28/19、12=28/27、13=38/27、14=38/37、
        /// 15=59/37、16=59/58、17=74/58、18=74/73。
        /// 每个索引只对应一种速度码；0..8 及 19 以上为无有效码。
        /// </summary>
        public static readonly LcfSpeedCode[] ByIndex =
        {
            new LcfSpeedCode(0, 0, true, 9),
            new LcfSpeedCode(20, 0, true, 10),
            new LcfSpeedCode(28, 19, true, 11),
            new LcfSpeedCode(28, 27, true, 12),
            new LcfSpeedCode(38, 27, true, 13),
            new LcfSpeedCode(38, 37, true, 14),
            new LcfSpeedCode(59, 37, true, 15),
            new LcfSpeedCode(59, 58, true, 16),
            new LcfSpeedCode(74, 58, true, 17),
            new LcfSpeedCode(74, 73, true, 18),
        };

        public static IReadOnlyList<LcfSpeedCode> All => ByIndex;

        public static bool TryByIndex(int index, out LcfSpeedCode code)
        {
            int offset = index - FirstCodeIndex;
            if (offset >= 0 && offset < ByIndex.Length)
            {
                code = ByIndex[offset];
                return true;
            }
            code = LcfSpeedCode.None;
            return false;
        }

        public static bool TryParse(string text, out LcfSpeedCode code)
        {
            code = LcfSpeedCode.None;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text.Trim().Split('/');
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int max)
                || !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int target))
            {
                return false;
            }
            return TryCreate(max, target, out code);
        }

        /// <summary>
        /// 由 BVE 的当前 / 前方 section 速度限值构造速度码。
        /// 速度限值在 BVE 中为 m/s；本方法接收 km/h。
        /// </summary>
        public static bool TryCreate(double maxSpeedKmh, double targetSpeedKmh, out LcfSpeedCode code)
        {
            code = LcfSpeedCode.None;
            if (double.IsNaN(maxSpeedKmh) || double.IsInfinity(maxSpeedKmh)
                || double.IsNaN(targetSpeedKmh) || double.IsInfinity(targetSpeedKmh))
            {
                return false;
            }
            int max = (int)Math.Round(maxSpeedKmh);
            int target = (int)Math.Round(targetSpeedKmh);
            if (max < 0 || target < 0 || max > 200 || target > 200) return false;

            // 手册中的已知码直接匹配；地图作者也可以使用等价的手工速度码。
            foreach (LcfSpeedCode known in ByIndex)
            {
                if (known.MaxSpeedKmh == max && known.TargetSpeedKmh == target)
                {
                    code = known;
                    return true;
                }
            }

            code = new LcfSpeedCode(max, target);
            return true;
        }
    }
}
