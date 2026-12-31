using System;

namespace Lcf100Dt.Map
{
    /// <summary>
    /// 车辆侧插件向 ATP 提供的驾驶室激活状态（钥匙开关）。
    /// LCF100-DT.VehicleExample 在钥匙开关变化时写入；ATP 自检要求驾驶室激活。
    /// </summary>
    public static class LcfCabInterface
    {
        private static volatile bool keySwitchOn;

        /// <summary>驾驶室钥匙是否激活。</summary>
        public static bool KeySwitchOn => keySwitchOn;

        /// <summary>由车辆侧插件更新钥匙状态。</summary>
        public static void SetKeySwitch(bool on)
        {
            keySwitchOn = on;
        }

        /// <summary>复位为未激活（场景切换/插件卸载时调用）。</summary>
        public static void Reset()
        {
            keySwitchOn = false;
        }
    }

    /// <summary>
    /// CASCO 车辆侧示例的钥匙/手柄联锁规则（与 BVE 类型解耦，便于独立测试）：
    ///   - 钥匙开关只能在 牵引手柄 N、换向手柄 N、制动手柄位于 off_brake 指定位置（默认 EB）时操作；
    ///   - 换向器只能在制动手柄位于 reverser_brake 指定位置（默认 EB）时改变；
    ///   - 钥匙未激活时手柄被联锁为 N + off_brake（默认 N+EB）。
    /// </summary>
    public static class LcfCabInterlock
    {
        /// <summary>解析 off_brake / reverser_brake 配置：N/neutral/coast/release/0 → 0；其余（含 EB）→ 紧急制动位。</summary>
        public static int ResolveBrakeNotch(string setting, int emergencyBrakeNotch)
        {
            string text = (setting ?? string.Empty).Trim().ToLowerInvariant();
            if (text == "n" || text == "neutral" || text == "coast" || text == "release" || text == "0")
            {
                return 0;
            }
            if (text == "eb" || text == "emergency" || text == "emergencybrake")
            {
                return emergencyBrakeNotch;
            }
            return emergencyBrakeNotch;
        }

        /// <summary>
        /// 钥匙开关操作条件：牵引手柄 0 位、换向手柄 N、制动手柄处于 off_brake 位置。
        /// reverserPosition 使用 BVE 枚举值：B=-1、N=0、F=1。
        /// </summary>
        public static bool IsKeySwitchPositionAllowed(
            int powerNotch,
            int reverserPosition,
            int brakeNotch,
            int offBrakeNotch)
        {
            return powerNotch == 0
                   && reverserPosition == 0
                   && brakeNotch == offBrakeNotch;
        }

        /// <summary>换向器切换条件：制动手柄处于 reverser_brake 位置。</summary>
        public static bool IsReverserChangeAllowed(int brakeNotch, int reverserBrakeNotch)
        {
            return brakeNotch == reverserBrakeNotch;
        }
    }
}
