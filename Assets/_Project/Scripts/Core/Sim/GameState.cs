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

        /// <summary>직원 목록.</summary>
        public List<Worker> Workers = new List<Worker>();

        /// <summary>다음 직원 ID.</summary>
        public int NextWorkerId = 1;

        /// <summary>이번 달 지원자 (M1.9). ID는 -1, 고용할 때 매긴다. 매월 1일에 새로 뽑는다.</summary>
        public List<Worker> Candidates = new List<Worker>();

        /// <summary>전체 겸업 허용 (SetMultitask).</summary>
        public bool Multitask = true;

        /// <summary>열린 하청 제안 (M1.6).</summary>
        public List<Offer> Offers = new List<Offer>();

        /// <summary>주문 (끝난 것도 남긴다, M1.6).</summary>
        public List<Order> Orders = new List<Order>();

        /// <summary>오는 중이거나 서 있는 트럭 (떠나면 지운다, M1.6).</summary>
        public List<Truck> Trucks = new List<Truck>();

        /// <summary>진행 주문의 순위: 앞에서부터 먼저 처리하는 묶음(함께 진행하는 주문 ID들) 목록 (OrderPriority).</summary>
        public List<List<int>> OrderQueue = new List<List<int>>();

        /// <summary>유저가 순위를 바꿨는지 (아니면 픽업일 순으로 자동 정렬).</summary>
        public bool OrderQueueManual;

        /// <summary>다음 제안 ID.</summary>
        public int NextOfferId = 1;

        /// <summary>다음 주문 ID.</summary>
        public int NextOrderId = 1;

        /// <summary>다음 트럭 ID.</summary>
        public int NextTruckId = 1;

        /// <summary>첫 제안(offers.json firstOfferOnDay)을 이미 만들었는지.</summary>
        public bool FirstOfferDone;

        /// <summary>이번 달 입금 합계 (월말 정산에서 0으로, M1.7).</summary>
        public long MonthRevenue;

        /// <summary>이번 달 수리비 (M1.8).</summary>
        public long MonthRepairs;

        /// <summary>이번 달 퇴직금 (M1.9).</summary>
        public long MonthSeverance;

        /// <summary>이번 달 이미 낸 월급 (해고한 직원의 일할 월급). 정산 때 월급에 더하고 0으로.</summary>
        public long MonthSalaryPaid;

        /// <summary>이번 달 자사 모델 자재비 (살 때 바로 낸다, M2).</summary>
        public long MonthMaterials;

        /// <summary>이번 달 자사 모델 판매액 (MonthRevenue에 들어 있다, M2).</summary>
        public long MonthOwnRevenue;

        /// <summary>끝낸 가구점 주문 수 (모델·가구점 해금 기준, M2R).</summary>
        public int OrdersDone;

        /// <summary>경리 실장이 고용을 권했는지 (M4, 한 번만).</summary>
        public bool HireAdvised;

        /// <summary>자사 모델 누적 판매 수 (M2).</summary>
        public int OwnSold;

        /// <summary>자사 모델 상태 (models.json 순서, M2).</summary>
        public List<ModelState> Models = new List<ModelState>();

        /// <summary>매장 상태 (retailers.json 순서, M2).</summary>
        public List<RetailerState> Retailers = new List<RetailerState>();

        /// <summary>현금이 음수로 월말을 맞은 연속 달 수.</summary>
        public int NegativeMonths;

        /// <summary>정산 기록 (오래된 것부터).</summary>
        public List<MonthReport> Reports = new List<MonthReport>();

        /// <summary>대차 옮기기 지시 (들어온 순서).</summary>
        public List<CartOrder> CartOrders = new List<CartOrder>();

        /// <summary>손으로 합친 뒤 치울 자리가 없어 바닥에 남은 빈 대차 (일 없는 직원이 나중에 치운다, M2R).</summary>
        public List<int> StrayCarts = new List<int>();

        /// <summary>그 대차를 옮기라는 지시. 없으면 null.</summary>
        public CartOrder CartOrderFor(int cartId)
        {
            for (int i = 0; i < CartOrders.Count; i++) if (CartOrders[i].CartId == cartId) return CartOrders[i];
            return null;
        }

        /// <summary>ID로 주문을 찾는다. 없으면 null.</summary>
        public Order Order(int id)
        {
            for (int i = 0; i < Orders.Count; i++) if (Orders[i].Id == id) return Orders[i];
            return null;
        }

        /// <summary>끝나지 않은 하청 주문 수 (진행 한도는 하청만 센다).</summary>
        public int OpenOrderCount()
        {
            int n = 0;
            for (int i = 0; i < Orders.Count; i++) if (Orders[i].Kind == OrderKind.Subcontract && Orders[i].State != OrderState.Done) n++;
            return n;
        }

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
