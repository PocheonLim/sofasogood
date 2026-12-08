using System;

namespace SofaSoGood.Core.Sim
{
    /// <summary>시뮬레이션의 전체 상태. 세이브 대상이며 View는 읽기만 한다.</summary>
    [Serializable]
    public sealed class GameState
    {
        /// <summary>지금까지 처리한 스텝 수.</summary>
        public long Tick;

        /// <summary>누적 시뮬레이션 시간(1배속 기준 초).</summary>
        public double SimTime;

        /// <summary>현재 배속 인덱스 (config.speeds, 디버그면 그 뒤에 debugSpeed).</summary>
        public int SpeedIndex;

        /// <summary>새 게임에 쓴 시드.</summary>
        public ulong Seed;

        /// <summary>난수 상태.</summary>
        public RngState Rng = new RngState();

        /// <summary>시작 공장 ID.</summary>
        public string FactoryId;
    }
}
