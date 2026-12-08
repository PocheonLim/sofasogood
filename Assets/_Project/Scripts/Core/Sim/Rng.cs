using System;

namespace SofaSoGood.Core.Sim
{
    /// <summary>세이브 가능한 난수 상태 (xoshiro256**의 상태 4개).</summary>
    [Serializable]
    public sealed class RngState
    {
        public ulong S0;
        public ulong S1;
        public ulong S2;
        public ulong S3;

        /// <summary>같은 값을 가진 복사본을 만든다.</summary>
        public RngState Clone() => new RngState { S0 = S0, S1 = S1, S2 = S2, S3 = S3 };
    }

    /// <summary>결정론 난수 생성기. 시뮬레이션은 이 클래스만 쓴다 (xoshiro256**, SplitMix64 시드).</summary>
    public sealed class Rng
    {
        readonly RngState _s;

        /// <summary>상태 객체를 직접 감싼다. 상태는 GameState에 저장되어 세이브된다.</summary>
        public Rng(RngState state)
        {
            _s = state ?? throw new ArgumentNullException(nameof(state));
            if ((_s.S0 | _s.S1 | _s.S2 | _s.S3) == 0) Reseed(_s, 0);
        }

        /// <summary>현재 상태 (같은 인스턴스. 저장 시 Clone 할 것).</summary>
        public RngState State => _s;

        /// <summary>시드로 새 상태를 만든다.</summary>
        public static RngState CreateState(ulong seed)
        {
            var st = new RngState();
            Reseed(st, seed);
            return st;
        }

        static void Reseed(RngState st, ulong seed)
        {
            ulong x = seed;
            st.S0 = SplitMix(ref x);
            st.S1 = SplitMix(ref x);
            st.S2 = SplitMix(ref x);
            st.S3 = SplitMix(ref x);
        }

        static ulong SplitMix(ref ulong x)
        {
            ulong z = x += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        static ulong Rotl(ulong x, int k) => (x << k) | (x >> (64 - k));

        /// <summary>64비트 난수.</summary>
        public ulong NextULong()
        {
            ulong result = Rotl(_s.S1 * 5, 7) * 9;
            ulong t = _s.S1 << 17;
            _s.S2 ^= _s.S0;
            _s.S3 ^= _s.S1;
            _s.S1 ^= _s.S2;
            _s.S0 ^= _s.S3;
            _s.S2 ^= t;
            _s.S3 = Rotl(_s.S3, 45);
            return result;
        }

        /// <summary>[0, 1) 실수.</summary>
        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        /// <summary>[min, max] 정수 (양 끝 포함).</summary>
        public int Range(int min, int maxInclusive)
        {
            if (maxInclusive < min) throw new ArgumentException("max < min");
            ulong span = (ulong)((long)maxInclusive - min + 1);
            // 편향 제거: 거부 샘플링
            ulong limit = ulong.MaxValue - (ulong.MaxValue % span);
            ulong v;
            do { v = NextULong(); } while (v >= limit);
            return (int)((long)min + (long)(v % span));
        }

        /// <summary>[min, max) 실수.</summary>
        public double Range(double min, double max) => min + (max - min) * NextDouble();

        /// <summary>확률 p로 true.</summary>
        public bool Chance(double p) => NextDouble() < p;
    }
}
