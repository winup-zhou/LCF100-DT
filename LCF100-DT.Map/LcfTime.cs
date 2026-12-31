using System;

namespace Lcf100Dt.Map
{
    /// <summary>BVE 时刻是当天时刻，跨 0 点会回绕；这里统一做归一化与向前差值。</summary>
    public static class LcfTime
    {
        public const int DayMs = 24 * 60 * 60 * 1000;

        public static int NormalizeMs(double milliseconds)
        {
            long value = (long)Math.Round(milliseconds) % DayMs;
            if (value < 0) value += DayMs;
            return (int)value;
        }

        public static double ForwardDeltaMs(double fromMs, double toMs)
        {
            int from = NormalizeMs(fromMs);
            int to = NormalizeMs(toMs);
            int delta = to - from;
            if (delta < 0) delta += DayMs;
            return delta;
        }

        /// <summary>周期闪烁：从周期起点开始，前半周期点亮。</summary>
        public static bool IsBlinkOn(double elapsedMs, double periodMs)
        {
            if (periodMs <= 0) return true;
            double phase = elapsedMs % periodMs;
            if (phase < 0) phase += periodMs;
            return phase < periodMs / 2.0;
        }

        public static bool IsBlinkOnAt(double timeMs, double periodMs)
        {
            if (periodMs <= 0) return true;
            return IsBlinkOn(NormalizeMs(timeMs), periodMs);
        }
    }
}
