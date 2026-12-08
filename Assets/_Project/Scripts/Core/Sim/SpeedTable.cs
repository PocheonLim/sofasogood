using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Sim
{
    /// <summary>배속 인덱스 ↔ 배율 변환.</summary>
    public static class SpeedTable
    {
        /// <summary>디버그 배속의 인덱스 (= 일반 배속 개수).</summary>
        public static int DebugIndex(ConfigDef c) => c.Speeds.Length;

        /// <summary>인덱스가 유효한지.</summary>
        public static bool IsValidIndex(ConfigDef c, int index, bool allowDebug)
        {
            if (index >= 0 && index < c.Speeds.Length) return true;
            return allowDebug && index == DebugIndex(c);
        }

        /// <summary>인덱스의 배율. 잘못된 인덱스면 0.</summary>
        public static double Multiplier(ConfigDef c, int index)
        {
            if (index >= 0 && index < c.Speeds.Length) return c.Speeds[index];
            if (index == DebugIndex(c)) return c.DebugSpeed;
            return 0;
        }
    }
}
