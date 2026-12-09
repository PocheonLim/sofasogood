using System;
using System.Collections.Generic;
using SofaSoGood.Core.Model;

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

        /// <summary>누적 일수 (실수, 0 = 1년차 1월 1주 1일 시작).</summary>
        public double TotalDays;

        /// <summary>회사명 (플레이어 입력, 기본값은 UI가 Localization에서 넣는다).</summary>
        public string CompanyName;

        /// <summary>현금.</summary>
        public long Cash;

        /// <summary>스테이션 실행 상태 (factories.json의 순서와 같다).</summary>
        public List<StationState> Stations = new List<StationState>();

        /// <summary>모든 아이템 (트럭에 실려 나간 것은 지운다).</summary>
        public List<Item> Items = new List<Item>();

        /// <summary>다음 아이템 ID.</summary>
        public int NextItemId = 1;

        /// <summary>자재 더미의 아이템 ID (도착 순).</summary>
        public List<int> MaterialPile = new List<int>();

        /// <summary>창고의 아이템 ID.</summary>
        public List<int> Warehouse = new List<int>();

        /// <summary>창고로 이동 중인 아이템 수.</summary>
        public int WarehouseIncoming;

        /// <summary>직원 목록.</summary>
        public List<Worker> Workers = new List<Worker>();

        /// <summary>다음 직원 ID.</summary>
        public int NextWorkerId = 1;

        /// <summary>전체 겸업 허용 (SetMultitask).</summary>
        public bool Multitask = true;

        /// <summary>ID로 직원을 찾는다. 없으면 null.</summary>
        public Worker Worker(int id)
        {
            for (int i = 0; i < Workers.Count; i++) if (Workers[i].Id == id) return Workers[i];
            return null;
        }

        /// <summary>ID로 스테이션을 찾는다. 없으면 null.</summary>
        public StationState Station(string id)
        {
            for (int i = 0; i < Stations.Count; i++) if (Stations[i].Id == id) return Stations[i];
            return null;
        }

        /// <summary>ID로 아이템을 찾는다. 없으면 null.</summary>
        public Item Item(int id)
        {
            for (int i = 0; i < Items.Count; i++) if (Items[i].Id == id) return Items[i];
            return null;
        }
    }
}
