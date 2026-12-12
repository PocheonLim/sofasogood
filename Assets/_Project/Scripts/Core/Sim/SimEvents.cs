using System.Collections.Generic;
using SofaSoGood.Core.Model;

namespace SofaSoGood.Core.Sim
{
    /// <summary>View·UI 알림용 이벤트의 기반 클래스.</summary>
    public abstract class SimEvent
    {
    }

    /// <summary>배속이 바뀌었음.</summary>
    public sealed class SpeedChanged : SimEvent
    {
        /// <summary>새 배속 인덱스.</summary>
        public readonly int SpeedIndex;

        /// <summary>새 배속 인덱스로 만든다.</summary>
        public SpeedChanged(int speedIndex) { SpeedIndex = speedIndex; }
    }

    /// <summary>새 날이 시작됨.</summary>
    public sealed class DayStarted : SimEvent
    {
        /// <summary>시작된 날.</summary>
        public readonly CalendarDate Date;

        /// <summary>날짜로 만든다.</summary>
        public DayStarted(CalendarDate date) { Date = date; }
    }

    /// <summary>스테이션이 아이템 하나의 공정을 마쳤음 (머리 위 "+1" 연출).</summary>
    public sealed class ItemProcessed : SimEvent
    {
        /// <summary>스테이션 ID.</summary>
        public readonly string StationId;

        /// <summary>아이템 ID.</summary>
        public readonly int ItemId;

        /// <summary>스테이션과 아이템으로 만든다.</summary>
        public ItemProcessed(string stationId, int itemId) { StationId = stationId; ItemId = itemId; }
    }

    /// <summary>직원이 대차에 붙었음.</summary>
    public sealed class CartAttached : SimEvent
    {
        /// <summary>대차 ID.</summary>
        public readonly int CartId;

        /// <summary>직원 ID.</summary>
        public readonly int WorkerId;

        /// <summary>대차와 직원으로 만든다.</summary>
        public CartAttached(int cartId, int workerId) { CartId = cartId; WorkerId = workerId; }
    }

    /// <summary>대차를 자리에 놓았음.</summary>
    public sealed class CartDetached : SimEvent
    {
        /// <summary>대차 ID.</summary>
        public readonly int CartId;

        /// <summary>놓은 자리 ID.</summary>
        public readonly string SpotId;

        /// <summary>대차와 자리로 만든다.</summary>
        public CartDetached(int cartId, string spotId) { CartId = cartId; SpotId = spotId; }
    }

    /// <summary>아이템을 대차·자리에 놓았음 (자재 싣기 등).</summary>
    public sealed class ItemPlaced : SimEvent
    {
        /// <summary>아이템 ID.</summary>
        public readonly int ItemId;

        /// <summary>놓은 곳 (cart.{id} 또는 자리 ID).</summary>
        public readonly string Location;

        /// <summary>아이템과 위치로 만든다.</summary>
        public ItemPlaced(int itemId, string location) { ItemId = itemId; Location = location; }
    }

    /// <summary>stallWarnSeconds 동안 진행이 없었음 (한 번만, 진행이 생기면 초기화).</summary>
    public sealed class StallWarning : SimEvent
    {
        /// <summary>사유 (StallReasons).</summary>
        public readonly string Reason;

        /// <summary>진행 없이 지난 시간(초).</summary>
        public readonly double Seconds;

        /// <summary>사유와 시간으로 만든다.</summary>
        public StallWarning(string reason, double seconds) { Reason = reason; Seconds = seconds; }
    }

    /// <summary>파렛트 자리가 모자라 자재 일부를 버렸음 (디버그 자재 투입, M1.6에서는 트럭이 기다린다).</summary>
    public sealed class MaterialOverflow : SimEvent
    {
        /// <summary>품목.</summary>
        public readonly string ProductId;

        /// <summary>버린 수량.</summary>
        public readonly int Dropped;

        /// <summary>품목과 수량으로 만든다.</summary>
        public MaterialOverflow(string productId, int dropped) { ProductId = productId; Dropped = dropped; }
    }

    /// <summary>알림 Loc 키 (M1.10R: 물류 담당 권유 알림을 없애 지금은 비어 있다).</summary>
    public static class NoticeKeys
    {
    }

    /// <summary>플레이어에게 보여 줄 알림 (Loc 키).</summary>
    public sealed class Notice : SimEvent
    {
        /// <summary>문구 Loc 키.</summary>
        public readonly string Key;

        /// <summary>키로 만든다.</summary>
        public Notice(string key) { Key = key; }
    }

    /// <summary>새 하청 제안이 생겼음 (M1.6).</summary>
    public sealed class OfferCreated : SimEvent
    {
        /// <summary>제안 ID.</summary>
        public readonly int OfferId;

        /// <summary>제안 ID로 만든다.</summary>
        public OfferCreated(int offerId) { OfferId = offerId; }
    }

    /// <summary>제안을 수락해 주문이 되었음 (M1.6).</summary>
    public sealed class OrderAccepted : SimEvent
    {
        /// <summary>주문 ID.</summary>
        public readonly int OrderId;

        /// <summary>주문 ID로 만든다.</summary>
        public OrderAccepted(int orderId) { OrderId = orderId; }
    }

    /// <summary>트럭이 도크에 섰음 (M1.6).</summary>
    public sealed class TruckArrived : SimEvent
    {
        /// <summary>트럭 ID.</summary>
        public readonly int TruckId;

        /// <summary>종류.</summary>
        public readonly TruckKind Kind;

        /// <summary>주문 ID.</summary>
        public readonly int OrderId;

        /// <summary>자재 트럭: 이번에 함께 도착한 자재의 모델별 총량 (모델 ID, 수량). 픽업 트럭은 비어 있다.</summary>
        public readonly List<ModelQty> Loads = new List<ModelQty>();

        /// <summary>값으로 만든다.</summary>
        public TruckArrived(int truckId, TruckKind kind, int orderId) { TruckId = truckId; Kind = kind; OrderId = orderId; }
    }

    /// <summary>모델 하나의 수량.</summary>
    public readonly struct ModelQty
    {
        /// <summary>모델(제품) ID.</summary>
        public readonly string ModelId;

        /// <summary>수량.</summary>
        public readonly int Qty;

        /// <summary>값으로 만든다.</summary>
        public ModelQty(string modelId, int qty) { ModelId = modelId; Qty = qty; }
    }

    /// <summary>트럭이 떠났음 (M1.6).</summary>
    public sealed class TruckLeft : SimEvent
    {
        /// <summary>트럭 ID.</summary>
        public readonly int TruckId;

        /// <summary>종류.</summary>
        public readonly TruckKind Kind;

        /// <summary>주문 ID.</summary>
        public readonly int OrderId;

        /// <summary>값으로 만든다.</summary>
        public TruckLeft(int truckId, TruckKind kind, int orderId) { TruckId = truckId; Kind = kind; OrderId = orderId; }
    }

    /// <summary>주문이 끝나 대금이 들어왔음 (M1.6).</summary>
    public sealed class OrderCompleted : SimEvent
    {
        /// <summary>주문 ID.</summary>
        public readonly int OrderId;

        /// <summary>받은 대금.</summary>
        public readonly long Paid;

        /// <summary>늦은 일수.</summary>
        public readonly int LateDays;

        /// <summary>값으로 만든다.</summary>
        public OrderCompleted(int orderId, long paid, int lateDays) { OrderId = orderId; Paid = paid; LateDays = lateDays; }
    }

    /// <summary>직원 고용 (M1.9).</summary>
    public sealed class WorkerHired : SimEvent
    {
        /// <summary>새 직원 ID.</summary>
        public readonly int WorkerId;

        /// <summary>직원 ID로 만든다.</summary>
        public WorkerHired(int workerId) { WorkerId = workerId; }
    }

    /// <summary>직원 해고 (M1.9). 퇴직금은 이미 빠졌다.</summary>
    public sealed class WorkerFired : SimEvent
    {
        /// <summary>직원 ID.</summary>
        public readonly int WorkerId;

        /// <summary>이름.</summary>
        public readonly string Name;

        /// <summary>퇴직금.</summary>
        public readonly long Severance;

        /// <summary>값으로 만든다.</summary>
        public WorkerFired(int workerId, string name, long severance) { WorkerId = workerId; Name = name; Severance = severance; }
    }

    /// <summary>이번 달 지원자가 새로 왔다 (M1.9, 매월 1일).</summary>
    public sealed class CandidatesArrived : SimEvent
    {
        /// <summary>지원자 수.</summary>
        public readonly int Count;

        /// <summary>수로 만든다.</summary>
        public CandidatesArrived(int count) { Count = count; }
    }

    /// <summary>기계 고장 (M1.8).</summary>
    public sealed class StationBroken : SimEvent
    {
        /// <summary>스테이션 ID.</summary>
        public readonly string StationId;

        /// <summary>스테이션 ID로 만든다.</summary>
        public StationBroken(string stationId) { StationId = stationId; }
    }

    /// <summary>수리 기사를 부름 (M1.8). 비용은 이미 빠졌다.</summary>
    public sealed class RepairCalled : SimEvent
    {
        /// <summary>스테이션 ID.</summary>
        public readonly string StationId;

        /// <summary>낸 비용.</summary>
        public readonly int Cost;

        /// <summary>스테이션 ID와 비용으로 만든다.</summary>
        public RepairCalled(string stationId, int cost) { StationId = stationId; Cost = cost; }
    }

    /// <summary>수리 끝 (M1.8).</summary>
    public sealed class StationRepaired : SimEvent
    {
        /// <summary>스테이션 ID.</summary>
        public readonly string StationId;

        /// <summary>스테이션 ID로 만든다.</summary>
        public StationRepaired(string stationId) { StationId = stationId; }
    }

    /// <summary>주문 수량이 모두 출고 영역에 모여 납품 준비 완료가 됨. 픽업일 전이면 다음 날 시작에 픽업 트럭이 온다 (M1.7R).</summary>
    public sealed class OrderReady : SimEvent
    {
        /// <summary>주문 ID.</summary>
        public readonly int OrderId;

        /// <summary>트럭이 오는 날 (누적 일수).</summary>
        public readonly int TruckDay;

        /// <summary>주문 ID와 트럭이 오는 날로 만든다.</summary>
        public OrderReady(int orderId, int truckDay) { OrderId = orderId; TruckDay = truckDay; }
    }

    /// <summary>픽업 트럭이 다 싣지 못하고 떠나 주문이 늦어졌음 (M1.6).</summary>
    public sealed class OrderLate : SimEvent
    {
        /// <summary>주문 ID.</summary>
        public readonly int OrderId;

        /// <summary>주문 ID로 만든다.</summary>
        public OrderLate(int orderId) { OrderId = orderId; }
    }

    /// <summary>월말 정산 (M1.7).</summary>
    public sealed class MonthSettled : SimEvent
    {
        /// <summary>정산 결과.</summary>
        public readonly MonthReport Report;

        /// <summary>정산 결과로 만든다.</summary>
        public MonthSettled(MonthReport report) { Report = report; }
    }

    /// <summary>현금이 음수로 월말을 맞은 달이 bankruptcyMonths 연속 (M1에서는 경고만).</summary>
    public sealed class GameOverWarning : SimEvent
    {
        /// <summary>연속 달 수.</summary>
        public readonly int Months;

        /// <summary>달 수로 만든다.</summary>
        public GameOverWarning(int months) { Months = months; }
    }

    /// <summary>새 자사 모델을 출시할 수 있다 (M2).</summary>
    public sealed class ModelUnlocked : SimEvent
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>값으로 만든다.</summary>
        public ModelUnlocked(string modelId) { ModelId = modelId; }
    }

    /// <summary>단종한 모델이 라인업에서 빠졌다 (M2).</summary>
    public sealed class ModelRetired : SimEvent
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>값으로 만든다.</summary>
        public ModelRetired(string modelId) { ModelId = modelId; }
    }

    /// <summary>매장과 거래를 시작했다 (M2).</summary>
    public sealed class RetailerOpened : SimEvent
    {
        /// <summary>매장 ID.</summary>
        public readonly string RetailerId;

        /// <summary>값으로 만든다.</summary>
        public RetailerOpened(string retailerId) { RetailerId = retailerId; }
    }

    /// <summary>가구점 관계 단계가 올랐다 (M4). 경리 실장 코멘트.</summary>
    public sealed class RetailerStageUp : SimEvent
    {
        /// <summary>가구점 ID.</summary>
        public readonly string RetailerId;

        /// <summary>새 단계 번호.</summary>
        public readonly int Stage;

        /// <summary>값으로 만든다.</summary>
        public RetailerStageUp(string retailerId, int stage) { RetailerId = retailerId; Stage = stage; }
    }

    /// <summary>가구점 주문의 납기를 놓쳤다 (M4). 경리 실장 코멘트.</summary>
    public sealed class RetailerMissedDue : SimEvent
    {
        /// <summary>가구점 ID.</summary>
        public readonly string RetailerId;

        /// <summary>값으로 만든다.</summary>
        public RetailerMissedDue(string retailerId) { RetailerId = retailerId; }
    }

    /// <summary>경리 실장이 고용을 권한다 (M4, 게임에서 한 번).</summary>
    public sealed class HireAdvised : SimEvent
    {
    }

    /// <summary>매장이 거래를 쉰다 (관계도 낮음) (M2).</summary>
    public sealed class RetailerPaused : SimEvent
    {
        /// <summary>매장 ID.</summary>
        public readonly string RetailerId;

        /// <summary>값으로 만든다.</summary>
        public RetailerPaused(string retailerId) { RetailerId = retailerId; }
    }

    /// <summary>자재를 자동으로 샀다 (M2R).</summary>
    public sealed class MaterialsBought : SimEvent
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>수량.</summary>
        public readonly int Qty;

        /// <summary>낸 자재비.</summary>
        public readonly long Cost;

        /// <summary>값으로 만든다.</summary>
        public MaterialsBought(string modelId, int qty, long cost) { ModelId = modelId; Qty = qty; Cost = cost; }
    }

    /// <summary>현금이 모자라 자재를 못 샀다 (M2).</summary>
    public sealed class MaterialsNoCash : SimEvent
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>값으로 만든다.</summary>
        public MaterialsNoCash(string modelId) { ModelId = modelId; }
    }

    /// <summary>매장이 주문했다 (M2).</summary>
    public sealed class RetailOrderCreated : SimEvent
    {
        /// <summary>주문 ID.</summary>
        public readonly int OrderId;

        /// <summary>값으로 만든다.</summary>
        public RetailOrderCreated(int orderId) { OrderId = orderId; }
    }

    /// <summary>너무 늦어 매장이 주문을 취소했다 (M2).</summary>
    public sealed class RetailOrderCancelled : SimEvent
    {
        /// <summary>매장 ID.</summary>
        public readonly string RetailerId;

        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>수량.</summary>
        public readonly int Qty;

        /// <summary>값으로 만든다.</summary>
        public RetailOrderCancelled(string retailerId, string modelId, int qty) { RetailerId = retailerId; ModelId = modelId; Qty = qty; }
    }

    /// <summary>정체 경고 사유 (Loc 키 ui.debug.stall.{reason}).</summary>
    public static class StallReasons
    {
        /// <summary>출고 영역이 가득 차서 완성품 대차를 둘 곳이 없다 (트럭이 와야 풀림).</summary>
        public const string OutboundFull = "outbound_full";

        /// <summary>대차가 필요한 자리가 있는데 빈 대차가 하나도 없다.</summary>
        public const string NoEmptyCart = "no_empty_cart";

        /// <summary>대차를 끈 직원이 놓을 자리를 찾지 못하고 기다린다.</summary>
        public const string NoFreeSpot = "no_free_spot";

        /// <summary>그 밖.</summary>
        public const string Unknown = "unknown";
    }

    /// <summary>시스템이 이벤트를 내보내는 곳.</summary>
    public interface IEventSink
    {
        /// <summary>이벤트를 하나 내보낸다.</summary>
        void Emit(SimEvent e);
    }

    /// <summary>스텝 동안 쌓인 이벤트를 모아 두었다가 View가 꺼내 간다.</summary>
    public sealed class EventQueue : IEventSink
    {
        readonly List<SimEvent> _events = new List<SimEvent>(64);

        /// <summary>쌓인 이벤트 수.</summary>
        public int Count => _events.Count;

        /// <inheritdoc />
        public void Emit(SimEvent e) => _events.Add(e);

        /// <summary>쌓인 이벤트를 into에 옮기고 비운다.</summary>
        public void DrainTo(List<SimEvent> into)
        {
            into.AddRange(_events);
            _events.Clear();
        }
    }
}
