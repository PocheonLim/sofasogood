using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Core.Sim
{
    /// <summary>GameState를 바꾸는 유일한 경로. 다음 스텝 시작에 처리된다.</summary>
    public interface ICommand
    {
        /// <summary>커맨드를 적용한다. 조건이 맞지 않으면 아무것도 하지 않는다.</summary>
        void Execute(GameState s, StepContext ctx);
    }

    /// <summary>배속 변경. 인덱스는 config.speeds 기준, 디버그 허용 시 speeds.Count = debugSpeed.</summary>
    public sealed class SetSpeedCommand : ICommand
    {
        /// <summary>바꿀 배속 인덱스.</summary>
        public readonly int SpeedIndex;

        /// <summary>배속 인덱스로 만든다.</summary>
        public SetSpeedCommand(int speedIndex) { SpeedIndex = speedIndex; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (!SpeedTable.IsValidIndex(ctx.Data.Config, SpeedIndex, ctx.AllowDebug)) return;
            if (s.SpeedIndex == SpeedIndex) return;
            s.SpeedIndex = SpeedIndex;
            ctx.Events.Emit(new SpeedChanged(SpeedIndex));
        }
    }

    /// <summary>직원 담당 지정: 스테이션 ID, "warehouse", 또는 null(담당 없음). 잘못된 값은 무시.</summary>
    public sealed class AssignWorkerCommand : ICommand
    {
        /// <summary>직원 ID.</summary>
        public readonly int WorkerId;

        /// <summary>새 담당.</summary>
        public readonly string Assignment;

        /// <summary>직원과 담당으로 만든다.</summary>
        public AssignWorkerCommand(int workerId, string assignment) { WorkerId = workerId; Assignment = assignment; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            var w = s.Worker(WorkerId);
            if (w == null) return;
            if (Assignment != null && WorkerOps.StationIndex(ctx.Factory, Assignment) < 0) return;
            w.Assignment = Assignment;
            // 아직 아무것도 옮기지 않았으면 운반 일을 놓는다. 옮기기 시작했으면 그 운반은 끝까지 한다 (M1.5R 4장 0번, 단순화).
            if (w.Task != null && w.Task.CanAbandon)
            {
                Systems.Logistics.Release(s, w);
                w.HasTargetSpot = false;
            }
            // 담당이 바뀌면 채우던 대차는 다른 직원도 배달할 수 있다 (새 담당 일 때문에 대차가 묶이지 않게)
            foreach (var c in s.Carts) if (c.FilledBy == w.Id) c.FilledBy = -1;
            w.CommitItem = -1;
            w.DecisionTimer = 0; // 이번 스텝에 바로 다시 판단
        }
    }

    /// <summary>전체 겸업 허용 토글.</summary>
    public sealed class SetMultitaskCommand : ICommand
    {
        /// <summary>허용 여부.</summary>
        public readonly bool Enabled;

        /// <summary>값으로 만든다.</summary>
        public SetMultitaskCommand(bool enabled) { Enabled = enabled; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (s.Multitask == Enabled) return;
            s.Multitask = Enabled;
            foreach (var w in s.Workers) w.DecisionTimer = 0;
        }
    }

    /// <summary>디버그: 자재를 파렛트로 자재 구역에 바로 내린다 (주문·트럭 없이 흐름 확인용). 디버그 허용 시에만.</summary>
    public sealed class DebugAddMaterialCommand : ICommand
    {
        /// <summary>제품 ID.</summary>
        public readonly string ProductId;

        /// <summary>수량.</summary>
        public readonly int Qty;

        /// <summary>픽업일 (누적 일수).</summary>
        public readonly double PickupDay;

        /// <summary>주문 ID (가짜 주문이면 음수).</summary>
        public readonly int OrderId;

        /// <summary>자재 정보로 만든다.</summary>
        public DebugAddMaterialCommand(string productId, int qty, double pickupDay, int orderId = -1)
        {
            ProductId = productId;
            Qty = qty;
            PickupDay = pickupDay;
            OrderId = orderId;
        }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (!ctx.AllowDebug || ctx.Data.Product(ProductId) == null || Qty <= 0) return;
            int placed = ProductionOps.AddMaterial(s, ctx.Data, ctx.Spots, OrderId, ProductId, Qty, PickupDay);
            if (placed < Qty) ctx.Events.Emit(new MaterialOverflow(ProductId, Qty - placed));
        }
    }

    /// <summary>지원자 고용 (M1.9, SPEC 7.8): 목록 index의 지원자(이름이 맞을 때만)를 바로 합류시킨다. 직원 수가 workerCap이면 무시.</summary>
    public sealed class HireCandidateCommand : ICommand
    {
        /// <summary>지원자 목록 index.</summary>
        public readonly int Index;

        /// <summary>지원자 이름 (목록이 바뀐 뒤 늦게 온 클릭을 거른다).</summary>
        public readonly string Name;

        /// <summary>index와 이름으로 만든다.</summary>
        public HireCandidateCommand(int index, string name) { Index = index; Name = name; }

        /// <summary>지금 고용할 수 있는지 (직원 수 &lt; workerCap).</summary>
        public static bool CanHire(GameState s, FactoryDef f) => s.Workers.Count < f.WorkerCap;

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (Index < 0 || Index >= s.Candidates.Count || s.Candidates[Index].Name != Name || !CanHire(s, ctx.Factory)) return;
            var w = s.Candidates[Index];
            s.Candidates.RemoveAt(Index);
            w.Id = s.NextWorkerId++;
            w.Assignment = null;
            w.State = WorkerState.Idle;
            var pos = WorkerOps.HomeSpot(ctx.Factory, null);
            w.X = w.PrevX = pos.X;
            w.Y = w.PrevY = pos.Y;
            w.DecisionTimer = 0;
            s.Workers.Add(w);
            ctx.Events.Emit(new WorkerHired(w.Id));
        }
    }

    /// <summary>직원 해고 (M1.9, SPEC 7.8): 퇴직금(월급 × severanceMonths)을 바로 내고, 하던 운반을 마치면 떠난다. 마지막 1명은 해고할 수 없다.</summary>
    public sealed class FireWorkerCommand : ICommand
    {
        /// <summary>직원 ID.</summary>
        public readonly int WorkerId;

        /// <summary>직원 ID로 만든다.</summary>
        public FireWorkerCommand(int workerId) { WorkerId = workerId; }

        /// <summary>남는 직원(해고 안 된) 수.</summary>
        public static int Remaining(GameState s)
        {
            int n = 0;
            foreach (var w in s.Workers) if (!w.Fired) n++;
            return n;
        }

        /// <summary>퇴직금.</summary>
        public static long Severance(Worker w, WorkersDef d) => (long)Math.Round(WorkerOps.Salary(w, d) * d.SeveranceMonths);

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            var w = s.Worker(WorkerId);
            if (w == null || w.Fired || Remaining(s) <= 1) return;
            long pay = Severance(w, ctx.Data.Workers);
            w.Fired = true;
            w.Assignment = null;
            s.Cash -= pay;
            s.MonthSeverance += pay;
            foreach (var c in s.Carts) if (c.FilledBy == w.Id) c.FilledBy = -1;
            w.DecisionTimer = 0;
            ctx.Events.Emit(new WorkerFired(w.Id, w.Name, pay));
        }
    }

    /// <summary>디버그: 현금을 더한다 (개발 빌드, F2, M1.11). 금액은 config.debugCashAmount.</summary>
    public sealed class DebugAddCashCommand : ICommand
    {
        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (ctx.AllowDebug) s.Cash += ctx.Data.Config.DebugCashAmount;
        }
    }

    /// <summary>디버그: 하청 제안을 바로 하나 만든다 (개발 빌드, F3, M1.11). 열린 제안이 maxOpenOffers면 무시.</summary>
    public sealed class DebugSpawnOfferCommand : ICommand
    {
        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (!ctx.AllowDebug || s.Offers.Count >= ctx.Data.Offers.MaxOpenOffers) return;
            OfferSystem.Create(s, ctx);
        }
    }

    /// <summary>수리 기사 호출 (M1.8, SPEC 7.7): 고장 난 스테이션이고 아직 안 불렀으면 repairCost를 내고 techArrivalDays 뒤 기사가 온다.</summary>
    public sealed class CallRepairCommand : ICommand
    {
        /// <summary>스테이션 ID.</summary>
        public readonly string StationId;

        /// <summary>스테이션 ID로 만든다.</summary>
        public CallRepairCommand(string stationId) { StationId = stationId; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            var st = s.Station(StationId);
            if (st == null || !st.Broken || st.RepairCalled) return;
            var b = ctx.Data.Events.Breakdown;
            st.RepairCalled = true;
            st.TechArriveDay = s.TotalDays + b.TechArrivalDays;
            st.RepairDoneDay = -1;
            s.Cash -= b.RepairCost;
            s.MonthRepairs += b.RepairCost;
            ctx.Events.Emit(new RepairCalled(StationId, b.RepairCost));
        }
    }

    /// <summary>디버그: 기계 스테이션을 바로 고장 낸다 (개발 빌드·캡처·테스트).</summary>
    public sealed class DebugBreakStationCommand : ICommand
    {
        /// <summary>스테이션 ID.</summary>
        public readonly string StationId;

        /// <summary>스테이션 ID로 만든다.</summary>
        public DebugBreakStationCommand(string stationId) { StationId = stationId; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            if (!ctx.AllowDebug) return;
            var st = s.Station(StationId);
            if (st != null) Systems.BreakdownSystem.Break(s, ctx, st);
        }
    }

    /// <summary>하청 제안 수락 (M1.6): 주문을 만들고 자재 트럭(다음 날 시작)·픽업 트럭(픽업일 시작)을 예약한다. 진행 주문이 maxActiveOrders면 무시.</summary>
    public sealed class AcceptOfferCommand : ICommand
    {
        /// <summary>제안 ID.</summary>
        public readonly int OfferId;

        /// <summary>제안 ID로 만든다.</summary>
        public AcceptOfferCommand(int offerId) { OfferId = offerId; }

        /// <summary>지금 수락할 수 있는지 (UI 버튼 비활성 판단용).</summary>
        public static bool CanAccept(GameState s, Data.FactoryDef f) => s.OpenOrderCount() < f.MaxActiveOrders;

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            int i = s.Offers.FindIndex(o => o.Id == OfferId);
            if (i < 0 || !CanAccept(s, ctx.Factory)) return;
            var offer = s.Offers[i];
            s.Offers.RemoveAt(i);
            int today = (int)System.Math.Floor(s.TotalDays + 1e-9);
            var order = new Model.Order
            {
                Id = s.NextOrderId++, ClientId = offer.ClientId, ProductId = offer.ProductId, Qty = offer.Qty, UnitFee = offer.UnitFee,
                AcceptedDay = s.TotalDays, PickupDay = today + offer.LeadDays, State = Model.OrderState.Active,
            };
            s.Orders.Add(order);
            s.Trucks.Add(new Model.Truck { Id = s.NextTruckId++, Kind = Model.TruckKind.Material, OrderId = order.Id, ArriveDay = today + ctx.Data.Offers.MaterialTruckDelayDays, Remaining = order.Qty });
            s.Trucks.Add(new Model.Truck { Id = s.NextTruckId++, Kind = Model.TruckKind.Pickup, OrderId = order.Id, ArriveDay = order.PickupDay });
            ctx.Events.Emit(new OrderAccepted(order.Id));
        }
    }

    /// <summary>하청 제안 거절 (M1.6).</summary>
    public sealed class RejectOfferCommand : ICommand
    {
        /// <summary>제안 ID.</summary>
        public readonly int OfferId;

        /// <summary>제안 ID로 만든다.</summary>
        public RejectOfferCommand(int offerId) { OfferId = offerId; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx) => s.Offers.RemoveAll(o => o.Id == OfferId);
    }
}
