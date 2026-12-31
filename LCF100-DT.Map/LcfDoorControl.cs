using System;

namespace Lcf100Dt.Map
{
    /// <summary>
    /// LCF100-DT 门使能条件：列车零速即可开门，不要求位于站台停准窗内。
    /// 站台门的停准/通信灯另行按设站台门且停准判断。
    /// </summary>
    public static class LcfDoorEnablePolicy
    {
        public static bool IsDoorEnable(double speedKmh, double stoppedSpeedKmh)
        {
            return Math.Abs(speedKmh) <= Math.Max(0.0, stoppedSpeedKmh) + 1e-6;
        }
    }

    /// <summary>
    /// LCF100-DT 车辆侧门控判断。LCF100-DT 只在停准后给出门使能，
    /// 不监督开门方向，也没有自动开关门指令；车辆侧示例插件保留
    /// 钥匙激活、门控和门控旁路三项逻辑。
    /// </summary>
    public static class LcfDoorControlPolicy
    {
        /// <summary>
        /// 是否允许开门：驾驶室钥匙激活，车速不超过上限，并且门控有效或门控旁路打开。
        /// 门控不区分左右方向；旁路只旁路门控，不旁路钥匙和速度检查。
        /// </summary>
        public static bool CanOpen(bool keyActive, bool doorEnable, bool bypass, double speedKmh, double maxOpenSpeedKmh)
        {
            if (!keyActive) return false;
            if (speedKmh < 0.0 || speedKmh > Math.Max(0.0, maxOpenSpeedKmh) + 1e-6) return false;
            return doorEnable || bypass;
        }

        /// <summary>是否允许关门：驾驶室钥匙激活即可，不要求门控仍然有效。</summary>
        public static bool CanClose(bool keyActive) => keyActive;
    }
}
