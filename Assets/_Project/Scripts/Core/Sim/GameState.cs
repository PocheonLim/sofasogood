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

        /// <summary>대차 (factories.json carts 순서로 만든다).</summary>
        public List<Cart> Carts = new List<Cart>();

        /// <summary>자재 파렛트.</summary>
        public List<Pallet> Pallets = new List<Pallet>();

        /// <summary>출고 영역 바닥 더미 (M1.5R.6).</summary>
        public List<FloorStack> FloorStacks = new List<FloorStack>();

        /// <summary>다음 파렛트 ID.</summary>
        public int NextPalletId = 1;

        /// <summary>조립 완료 내려놓는 자리 상태 (정의 순서).</summary>
        public List<DropSlot> DropSlots = new List<DropSlot>();

        /// <summary>다음 운반 일 ID.</summary>
        public int NextTaskId = 1;

        /// <summary>마지막 진행 뒤 지난 게임 시간(초). 정체 경고용.</summary>
        public double SinceProgress;

        /// <summary>정체 경고를 이미 냈는지 (진행이 생기면 false).</summary>
        public bool StallWarned;

        /// <summary>마지막 정체 경고 사유 (StallReasons). 진행이 다시 생기면 null.</summary>
        public string StallReason;

        /// <summary>포장 운반 알림을 마지막으로 낸 날 (누적 일수). 없으면 큰 음수.</summary>
        public double LastPackHaulNoticeDay = -1e9;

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

        /// <summary>ID로 대차를 찾는다. 없으면 null.</summary>
        public Cart Cart(int id)
        {
            for (int i = 0; i < Carts.Count; i++) if (Carts[i].Id == id) return Carts[i];
            return null;
        }

        /// <summary>자리에 놓인 대차. 없으면 null.</summary>
        public Cart CartAt(string spotId)
        {
            if (spotId == null) return null;
            for (int i = 0; i < Carts.Count; i++) if (Carts[i].SpotId == spotId) return Carts[i];
            return null;
        }

        /// <summary>그 바닥 칸에 세워 둔 대차. 없으면 null.</summary>
        public Cart CartParkedAt(Data.GridPos p)
        {
            for (int i = 0; i < Carts.Count; i++) if (Carts[i].Parked && Carts[i].ParkPos.Equals(p)) return Carts[i];
            return null;
        }

        /// <summary>출고 칸의 바닥 더미. 없으면 null.</summary>
        public FloorStack FloorAt(string spotId)
        {
            for (int i = 0; i < FloorStacks.Count; i++) if (FloorStacks[i].SpotId == spotId) return FloorStacks[i];
            return null;
        }

        /// <summary>자리에 놓인 파렛트. 없으면 null.</summary>
        public Pallet PalletAt(string spotId)
        {
            for (int i = 0; i < Pallets.Count; i++) if (Pallets[i].SpotId == spotId) return Pallets[i];
            return null;
        }

        /// <summary>내려놓는 자리 상태. 없으면 null.</summary>
        public DropSlot Drop(string spotId)
        {
            for (int i = 0; i < DropSlots.Count; i++) if (DropSlots[i].SpotId == spotId) return DropSlots[i];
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
