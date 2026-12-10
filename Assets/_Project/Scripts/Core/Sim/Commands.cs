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
            if (Assignment != null && Assignment != Model.Worker.LogisticsAssignment && WorkerOps.StationIndex(ctx.Factory, Assignment) < 0) return;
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
}
