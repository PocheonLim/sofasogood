using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace SofaSoGood.Core.Data
{
    /// <summary>config.json — 시간, 시작 조건, 전역 설정.</summary>
    [Serializable]
    public sealed class ConfigDef
    {
        public double SecondsPerDay;
        public int DaysPerWeek;
        public int WeeksPerMonth;
        public int MonthsPerYear;
        public double SimStep;
        public int MaxStepsPerFrame;
        public double MaxFrameDelta;
        public double[] Speeds;
        public int DefaultSpeedIndex;
        public double DebugSpeed;
        public int DebugCashAmount;
        public int EndingYear;
        public int StartCash;
        public string StartFactory;
        public int StartWorkers;

        /// <summary>시작 직원의 담당 (스테이션 ID 또는 "warehouse"). 개수가 모자라면 나머지는 담당 없음.</summary>
        public string[] StartAssignments;
        public Dictionary<string, int> RentPerMonth;
        public int BankruptcyMonths;
        public string CurrencySymbolKey;
        /// <summary>HUD 알림 토스트가 떠 있는 시간(실제 초).</summary>
        public double NoticeSeconds;
        public ulong RngSeed;
    }

    /// <summary>processes.json의 공정 하나.</summary>
    [Serializable]
    public sealed class ProcessDef
    {
        public string Id;
        public string NameKey;
        public bool HasMachine;

        /// <summary>이 공정을 마친 아이템의 단계 이름 (스프라이트 ID item_{productId}_{doneStage}).</summary>
        public string DoneStage;
    }

    /// <summary>제품 경로의 한 단계.</summary>
    [Serializable]
    public sealed class RouteStepDef
    {
        public string Process;
        public double BaseTime;
        public int RequiredWorkers;
    }

    /// <summary>products.json의 제품 하나.</summary>
    [Serializable]
    public sealed class ProductDef
    {
        /// <summary>얕은 복사 (자사 모델 제품을 만들 때, M2).</summary>
        public ProductDef Clone() => (ProductDef)MemberwiseClone();

        public string Id;
        public string NameKey;
        public string Size;
        public RouteStepDef[] Route;
        public IntRange SubcontractFee;

        /// <summary>파렛트 하나에 실리는 자재 수.</summary>
        public int PalletCap;

        /// <summary>단계(raw 또는 doneStage)별 적재 한도: 대차 하나, 바닥 한 칸.</summary>
        public Dictionary<string, LoadCapDef> LoadCap;

        /// <summary>출고 영역 바닥 더미 하나의 한도 (포장품, loadCap.packed.floor).</summary>
        [JsonIgnore]
        public int FloorStackCap { get => FloorCapFor("packed"); set => SetFloorCap("packed", value); }

        /// <summary>조립 완료품을 내려놓는 자리 한 칸에 쌓는 최대 개수 (loadCap.assembled.floor).</summary>
        [JsonIgnore]
        public int AssembledStackCap { get => FloorCapFor("assembled"); set => SetFloorCap("assembled", value); }

        /// <summary>물건을 옮기는 인원 규칙 (1 = 혼자 가능, 2 = 반드시 둘이). 없으면 모두 1.</summary>
        public HandlingDef Handling;

        /// <summary>규칙의 인원 (없으면 1).</summary>
        public int Need(HandlingStep step)
        {
            if (Handling == null) return 1;
            switch (step)
            {
                case HandlingStep.LoadAssemble: return System.Math.Max(1, Handling.LoadAssemble);
                case HandlingStep.DropAssembled: return System.Math.Max(1, Handling.DropAssembled);
                case HandlingStep.LoadPack: return System.Math.Max(1, Handling.LoadPack);
                case HandlingStep.LoadTruck: return System.Math.Max(1, Handling.LoadTruck);
                default: return System.Math.Max(1, Handling.DropPacked);
            }
        }

        /// <summary>단계별 대차 적재 한도. 없으면 0.</summary>
        public int CartCapFor(string stage) => LoadCap != null && stage != null && LoadCap.TryGetValue(stage, out var v) && v != null ? v.Cart : 0;

        /// <summary>단계별 바닥 한 칸의 적재 한도. 없으면 0.</summary>
        public int FloorCapFor(string stage) => LoadCap != null && stage != null && LoadCap.TryGetValue(stage, out var v) && v != null ? v.Floor : 0;

        void SetFloorCap(string stage, int n)
        {
            if (LoadCap == null) LoadCap = new Dictionary<string, LoadCapDef>();
            if (!LoadCap.TryGetValue(stage, out var v) || v == null) LoadCap[stage] = v = new LoadCapDef();
            v.Floor = n;
        }

        /// <summary>한 사람이 한 번에 손으로 들 수 있는 수 (단계 ID → 개수). 없는 단계는 손으로 나르지 않는다.</summary>
        public Dictionary<string, int> HandCarryMax;

        /// <summary>단계의 handCarryMax. 정해지지 않았으면 0.</summary>
        public int HandCarryMaxFor(string stage) => HandCarryMax != null && stage != null && HandCarryMax.TryGetValue(stage, out var v) ? v : 0;
    }

    /// <summary>products.json loadCap: 한 단계의 적재 한도 (0 = 쓰지 않음).</summary>
    [Serializable]
    public sealed class LoadCapDef
    {
        /// <summary>대차 하나에 싣는 수.</summary>
        public int Cart;

        /// <summary>바닥 한 칸에 쌓는 수.</summary>
        public int Floor;
    }

    /// <summary>운반 단계 (products.json handling의 키).</summary>
    public enum HandlingStep
    {
        /// <summary>엣지 완료 자재를 조립대에 올리기.</summary>
        LoadAssemble,
        /// <summary>조립 완료품을 내려놓는 자리에 내려놓기.</summary>
        DropAssembled,
        /// <summary>내려놓는 자리의 조립품을 포장대에 올리기.</summary>
        LoadPack,
        /// <summary>포장 완료품을 포장 완료 대차에 내려놓기.</summary>
        DropPacked,
        /// <summary>완성품을 픽업 트럭에 싣기.</summary>
        LoadTruck,
    }

    /// <summary>products.json handling: 단계별로 옮기는 데 필요한 인원 (1 또는 2).</summary>
    [Serializable]
    public sealed class HandlingDef
    {
        public int LoadAssemble = 1;
        public int DropAssembled = 1;
        public int LoadPack = 1;
        public int DropPacked = 1;
        public int LoadTruck = 1;
    }

    /// <summary>
    /// 자재 구역: 트럭 자리, 하역 자리, 파렛트 자리, 미리 실은 자재 대차를 세워 두는 대기 칸 (M1 침대 공장: 정해진 자재 적재 대차 자리 없음).
    /// </summary>
    [Serializable]
    public sealed class MaterialInDef
    {
        public GridPos TruckPos;
        public GridPos[] WorkSpots;
        public GridPos[] PalletSpots;

        /// <summary>미리 실은 대차를 세워 두는 가공기 근처 대기 칸.</summary>
        public GridPos[] StageCells;
    }

    /// <summary>완성품 구역 (출고 대기 영역, M2R에서 재고도 여기 둔다): 바닥 칸과 물류 담당 대기 자리.</summary>
    [Serializable]
    public sealed class OutboundDef
    {
        public GridPos[] Cells;
        public GridPos[] WorkSpots;
    }

    /// <summary>출하 도크.</summary>
    [Serializable]
    public sealed class DockOutDef
    {
        public GridPos TruckPos;
        public GridPos[] WorkSpots;
    }

    /// <summary>공장 안의 스테이션 배치.</summary>
    [Serializable]
    public sealed class StationDef
    {
        public string Id;
        public string Process;
        public GridPos Pos;
        public GridPos Footprint;

        /// <summary>작업자가 설 수 있는 변: 키패드 8(위, y−)과 2(아래, y+) 중에서. 4·6과 대각선은 작업 자리가 아니다.</summary>
        public int[] OperatorSides;

        /// <summary>작업자 자리 (기계를 마주 본다). 개수 = 인원 한도.</summary>
        public GridPos[] OperatorSpots;

        /// <summary>투입 대차 자리 (작업자 왼쪽). inputFrom을 쓰면 없음.</summary>
        [JsonConverter(typeof(NullableGridPosConverter))]
        public GridPos? InputCart;

        /// <summary>완료 대차 자리 (작업자 오른쪽, 엣지는 기계 끝). dropSpots를 쓰면 없음.</summary>
        [JsonConverter(typeof(NullableGridPosConverter))]
        public GridPos? OutputCart;
        /// <summary>두 번째 완료 대차 자리 (선택, M1.8R): 한 대차를 당겨 가는 동안 다른 대차에 계속 쌓는다.</summary>
        public GridPos? OutputCart2;

        /// <summary>완료품이 기계 끝 대차에 자동으로 쌓이는지 (표시용).</summary>
        public bool AutoOutput;

        /// <summary>대차 대신 완료품을 하나씩 내려놓는 바닥 칸 (조립).</summary>
        public GridPos[] DropSpots;

        /// <summary>투입을 이 스테이션의 dropSpots에서 받는다 (포장).</summary>
        public string InputFrom;

        /// <summary>이 자리가 딸린 본 스테이션 ID (가공 라인의 두 번째 작업 자리): 투입 대차와 담당을 본 스테이션과 함께 쓴다. 본 스테이션이면 없음.</summary>
        public string LaneOf;

        /// <summary>인원 한도 = 작업자 자리 수.</summary>
        [JsonIgnore]
        public int Slots => OperatorSpots?.Length ?? 0;
    }

    /// <summary>factories.json의 공장 하나.</summary>
    [Serializable]
    public sealed class FactoryDef
    {
        public string Id;
        public string NameKey;
        public int GridW;
        public int GridH;
        public int WorkerCap;
        public int MaxActiveOrders;
        public MaterialInDef MaterialIn;
        public OutboundDef Outbound;
        public DockOutDef DockOut;
        public StationDef[] Stations;

        /// <summary>대차 시작 자리 (대차 자리 또는 빈 바닥 칸). 길이 = 공장의 대차 수.</summary>
        public GridPos[] Carts;
        public GridPos[] Walls;
    }

    /// <summary>workers.json — 직원 생성·급여·이동 계수.</summary>
    [Serializable]
    public sealed class WorkersDef
    {
        public int StatMin;
        public int StatMax;
        public int SalaryBase;
        public int SalaryPerStatPoint;
        public double SeveranceMonths;
        public int CandidatesPerMonth;
        public double WalkSpeedBase;
        public double WalkSpeedPerStamina;
        public double SkillFactorMin;
        public double SkillFactorRange;
        public int ReturnThreshold;

        /// <summary>직원 판단 주기(초).</summary>
        public double DecisionInterval;

        public string NamePoolKey;

        /// <summary>첫 달 지원자 중 한 명에게 보장하는 최소 체력 (M1.6R).</summary>
        public int FirstMonthStaminaMin;
    }

    /// <summary>clients.json의 거래처 하나.</summary>
    [Serializable]
    public sealed class ClientDef
    {
        public string Id;
        public string NameKey;
        public Dictionary<string, int> Products;
        public IntRange Qty;
        public IntRange LeadDays;
        public double FeeMultiplier;

        /// <summary>거래 성격 (GDD "사업 단계"): subcontract 하청(적은 마진·대량), store 매장(적은 수량·높은 마진), direct 대기업 직거래(대량·더 좋은 마진).</summary>
        public string DealType;
    }

    /// <summary>offers.json — 주문 제안 규칙.</summary>
    [Serializable]
    public sealed class OffersDef
    {
        /// <summary>하청 제안을 만드는지 (M2R: 꺼 둠. 대기업 하청으로 M4 이후 다시).</summary>
        public bool Enabled;
        public double MeanDaysBetweenOffers;
        public double OfferExpireDays;
        public int MaxOpenOffers;
        public double MaterialTruckDelayDays;

        /// <summary>새 게임의 첫 제안을 만드는 날 (누적 일수, 0 = 첫날 바로, M1.6).</summary>
        public double FirstOfferOnDay;

        /// <summary>새 게임 첫 제안을 "작고 쉬운 주문"으로 고정 (M1.7R2). null이면 일반 제안.</summary>
        public FirstOfferDef FirstOffer;
    }

    /// <summary>offers.json의 첫 제안 고정값: 거래처·품목, 수량·납기 범위 (단가는 일반 규칙).</summary>
    [Serializable]
    public sealed class FirstOfferDef
    {
        public string Client;
        public string Product;
        public IntRange Qty;
        public IntRange LeadDays;

        /// <summary>첫 제안을 수락하면 자재 트럭이 오는 데 걸리는 날 (0 = 바로).</summary>
        public double MaterialDelayDays;
    }

    /// <summary>events.json의 고장 규칙.</summary>
    [Serializable]
    public sealed class BreakdownDef
    {
        public double DailyChancePerMachine;
        public int RepairCost;
        public double TechArrivalDays;
        public double RepairDays;
    }

    /// <summary>events.json의 지연 규칙.</summary>
    [Serializable]
    public sealed class LateDef
    {
        public double PenaltyPerDay;
        public double MaxPenalty;
        public double RetryTruckEveryDays;
    }

    /// <summary>events.json의 트럭 규칙.</summary>
    [Serializable]
    public sealed class TruckDef
    {
        /// <summary>픽업일에서 이 날 수가 지나도 다 못 실었으면 늦은 주문.</summary>
        public double PickupWaitDays;
        public double LoadSecondsPerUnit;
        public double UnloadSecondsPerUnit;

        /// <summary>상차할 때 한 번에 손으로 드는 최대 수 (M1.6).</summary>
        public int LoadCarryMax;
    }

    /// <summary>events.json.</summary>
    [Serializable]
    public sealed class EventsDef
    {
        public BreakdownDef Breakdown;
        public LateDef Late;
        public TruckDef Truck;
    }

    /// <summary>balance.json — 비율·공식 계수.</summary>
    [Serializable]
    public sealed class BalanceDef
    {
        public double UnderstaffMultiplier;
        public double OverstaffBonusPerWorker;

        /// <summary>물류(대차 운반) 계수.</summary>
        public LogisticsDef Logistics;

        /// <summary>정산 (M1.7).</summary>
        public MoneyDef Money;
    }

    /// <summary>balance.json money (M1.7): 경리 실장 코멘트 구간.</summary>
    [Serializable]
    public sealed class MoneyDef
    {
        /// <summary>이익률(이익 / 매출) 구간 경계 3개, 오름차순: 그 아래 loss, 그다음 thin, ok, 마지막 이상 great.</summary>
        public double[] ClerkMarginBands;

        /// <summary>구간마다 문구 수 (clerk.month.{band}.1 ~ n).</summary>
        public int ClerkVariants;
    }

    /// <summary>balance.json logistics — 대차·운반 계수 (M1.5R).</summary>
    [Serializable]
    public sealed class LogisticsDef
    {
        /// <summary>이 적재율 이상이면 당겨 갈 수 있다.</summary>
        public double PullMinLoad;

        /// <summary>대차에 붙거나 떼는 시간(초).</summary>
        public double CartAttachSeconds;

        /// <summary>파렛트 → 대차 한 개 싣는 시간(초).</summary>
        public double CartLoadSecondsPerUnit;

        /// <summary>대차 → 바닥 더미 한 개 내리는 시간(초).</summary>
        public double FloorStackSecondsPerUnit;

        /// <summary>트럭 → 파렛트 자리 한 파렛트 하역 시간(초).</summary>
        public double PalletUnloadSeconds;

        /// <summary>대차를 끄는 동안 걷기 속도 배율.</summary>
        public double HaulSpeedMultiplier;

        /// <summary>손으로 들고 걷는 속도 배율 (small/large).</summary>
        public Dictionary<string, double> CarrySpeedMultiplier;

        /// <summary>2인 운반 속도 배율 (느린 쪽 기준).</summary>
        public double PairCarrySpeedMultiplier;

        /// <summary>큰 가구를 짝 없이 혼자 들고 걸을 때 걷기 속도 배율 (M1.10R 후속, 2인 운반보다 느림).</summary>
        public double SoloLargeCarrySpeedMultiplier;

        /// <summary>돕는 직원이 쉬는 담당에게 양보하는 시간(초): 담당이 이보다 오래 쉬고 있으면 할 수 없는 일로 보고 대신한다.</summary>
        public double OwnerYieldSeconds;

        /// <summary>담당이나 방금 하던 공정에 이 시간(초) 안에 물건이 넘어올 예정이면 멀리 있는 다른 일을 잡지 않고 그 자리에서 기다린다.</summary>
        public double WaitForNextSeconds;

        /// <summary>기다리는 동안에도 하는 가까운 일의 거리(걸음).</summary>
        public int NearWorkTiles;

        /// <summary>합치기: 앞 공정 완료 대차(또는 파렛트)에 남은 물건이 이 수 이하면, 일 없는 직원이 하나씩 들어 작업 중인 투입 대차로 옮긴다.</summary>
        public int MergeMaxItems;

        /// <summary>이 시간(게임 초) 동안 진행이 없으면 정체 경고.</summary>
        public double StallWarnSeconds;
        /// <summary>물류 담당이 찬 자재 대차를 투입 옆에 미리 세워 두는 기준: 투입 대차에 남은 아이템 수가 이 값 이하 (M1.7R).</summary>
        public int PrestageMaxItems;

        /// <summary>미리 싣기 (M1 침대 공장): 일 없는 직원이 자재를 실어 대기 칸에 세워 두는 대차 수 한도.</summary>
        public int PrestageMaxCarts;

        /// <summary>끌고 가는 대차가 다른 끌려가는 대차에 막혀 기다리다가 길을 다시 찾기까지(초).</summary>
        public double TowWaitSeconds;

        /// <summary>비켜선 대차가 다시 가려고 하기까지 최대 시간(초).</summary>
        public double TowYieldSeconds;

        /// <summary>막는 대차를 치울 수 없을 때 다시 시도하는 간격(초).</summary>
        public double ClearRetrySeconds;

        /// <summary>막는 대차 치우기가 이 시간(초) 동안 나아가지 못하면 그만둔다.</summary>
        public double ClearStuckSeconds;

        /// <summary>공장이 이만큼(초) 멈춰 있으면 서로 기다리는 일들을 놓게 한다 (M2).</summary>
        public double RescueSeconds;

        /// <summary>대차를 잡은 방향(밀기·당기기)을 바꾸는 시간(초).</summary>
        public double RegripSeconds;

        /// <summary>포장 완료품을 작업대에서 출고 칸까지 손으로 바로 나를 수 있는 최대 거리(칸). 0이면 늘 완료 대차에 쌓는다.</summary>
        public int DirectCarryMaxTiles;

        /// <summary>자재·부품을 손으로 나르는 최대 왕복 횟수 (handCarryMax × 이 값보다 많으면 대차로).</summary>
        public int HandCarryTrips;

        /// <summary>남는 빈 대차가 이만큼 있으면 포장품을 대차째 출고에 둔다 (모자라면 바닥에 내리고 빈 대차를 가져온다).</summary>
        public int KeepSpareCarts = 2;

        /// <summary>엣지를 마친 찬 대차를 조립대 쪽 바닥에 모아 둘 수 있는 대수.</summary>
        public int StockMaxCarts = 3;
    }
}
