using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 스테이션 작업 (SPEC 7.1, 7.2, M1.5R). 작업자가 자리에 있으면 투입(대차 또는 내려놓는 자리)에서 픽업일이 빠른
    /// 아이템을 꺼내 처리하고, 끝나면 완료 대차(또는 내려놓는 자리)에 놓는다. 놓을 곳이 없으면 진행 1에서 기다린다.
    /// 공정 사이 운반은 직원이 한다 (WorkerSystem).
    /// </summary>
    public sealed class ProductionSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            if (ctx.Boundary.DayStarted)
            {
                // 하루 통계 넘기기 (M1.11 디버그 오버레이: 가동률·하루 처리량)
                double day = ctx.Data.Config.SecondsPerDay;
                foreach (var st in s.Stations)
                {
                    st.LastDayUtilization = day > 0 ? Math.Min(1, st.DayBusySeconds / day) : 0;
                    st.LastDayDone = st.DayDone;
                    st.DayBusySeconds = 0;
                    st.DayDone = 0;
                }
            }
            for (int i = 0; i < s.Stations.Count; i++) WorkStation(s, ctx, i);
        }

        static void WorkStation(GameState s, StepContext ctx, int index)
        {
            var st = s.Stations[index];
            if (st.Current < 0)
            {
                // 완료 대차가 받을 수 없으면 새 아이템을 꺼내지 않는다 (작업자가 대차를 배달하러 갈 수 있게).
                // 다른 품목이 기다리면 작업자가 없어도 완료 대차를 닫는다: 닫힌 대차는 바로 배달할 수 있다 (닫지 않으면 아무도 안 와서 교착)
                int peek = WorkerSystem.NextInputItem(s, ctx.Spots, index);
                // 꺼낼 것이 없거나 막힘이 풀렸으면 이전 막힘 표시를 지운다 (M1.8R: 지나간 막힘이 남아 반납 우선순위·통계를 흐리던 문제)
                if (peek < 0) { st.Blocked = null; return; }
                string why = ProductionOps.OutputBlock(s, ctx.Spots, index, s.Item(peek));
                if (why != null)
                {
                    if (why == StationBlock.OutputClosed) ProductionOps.CloseMismatchedOutputs(s, ctx.Spots, index, s.Item(peek));
                    st.Blocked = why;
                    return;
                }
                st.Blocked = null;
                int hands = CountWorking(s, st.Id);
                if (hands == 0) return;
                // 둘이 하는 공정은 둘이 다 자리에 왔을 때 시작한다
                if (hands < 2 && WorkerSystem.IsPairStation(ctx, index) && WorkerSystem.PairProcess(s, ctx, s.Item(peek))) return;
                int id = TakeInput(s, ctx, index);
                if (id < 0) return;
                st.Current = id;
                st.Progress = 0;
                var it = s.Item(id);
                it.State = ItemState.InProcess;
                it.Location = st.Id;
                ProductionOps.NoteProgress(s);
            }

            var item = s.Item(st.Current);
            if (st.Progress < 1)
            {
                var step = ctx.Data.Product(item.ProductId).Route[item.StepIndex];
                double inc = ProgressPerStep(s, ctx, st, step);
                if (inc > 0) { ProductionOps.NoteProgress(s); st.DayBusySeconds += ctx.Dt; }
                st.Progress = Math.Min(1, st.Progress + inc);
                if (st.Progress < 1) { st.Blocked = null; return; }
                item.StepIndex++;
            }
            st.Blocked = TryOutput(s, ctx, index, item);
            if (st.Blocked != null) return;
            st.Current = -1;
            st.Progress = 0;
            st.DayDone++;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemProcessed(st.Id, item.Id));
        }

        /// <summary>투입에서 다음 아이템을 꺼낸다. 없으면 -1.</summary>
        static int TakeInput(GameState s, StepContext ctx, int index)
        {
            var spots = ctx.Spots;
            var inSpot = spots.StationIn[index];
            if (inSpot != null)
            {
                var cart = s.CartAt(inSpot.Id);
                if (cart == null || cart.IsEmpty) return -1;
                int k = ProductionOps.PickEarliest(s, cart.Items);
                int id = cart.Items[k];
                cart.Items.RemoveAt(k);
                cart.ResetIfEmpty();
                return id;
            }
            // 내려놓는 자리에서 받는 스테이션(포장)은 직원이 들어 와서 올린다 (WorkerSystem 들어 오기 일)
            return -1;
        }

        /// <summary>완료품을 놓는다. 성공하면 null, 못 놓으면 막힘 사유.</summary>
        static string TryOutput(GameState s, StepContext ctx, int index, Item item)
        {
            var spots = ctx.Spots;
            var drops = spots.StationDrops[index];
            if (drops.Count > 0)
            {
                // M1.9R: 완료품은 작업대 위에 남고, 조립한 직원이 손으로 들어 내려놓는 자리로 옮긴다 (순간 이동 없음)
                return Logistics.FreeDropFor(s, ctx, index) == null ? StationBlock.DropFull : StationBlock.AwaitCarry;
            }
            if (spots.StationOut[index] == null) return null;
            var cart = ProductionOps.OutputCart(s, spots, index, item);
            // 포장 완료품을 둘이 내려놓는 품목 (M1 침대 공장): 완료품은 작업대에 남고 두 사람이 들어 완료 대차에 놓는다
            if (spots.InputFrom[index] >= 0 && WorkerSystem.NeedsPair(s, ctx, item.ProductId, HandlingStep.DropPacked))
            {
                if (cart == null) return ProductionOps.OutputBlock(s, spots, index, item) ?? StationBlock.NoOutputCart;
                bool fits = !cart.Closed && (cart.IsEmpty || (cart.ProductId == item.ProductId && cart.Items.Count < ctx.Data.Product(item.ProductId).CartCapFor(ProductionOps.Stage(ctx.Data, item))));
                return fits ? StationBlock.AwaitCarry : StationBlock.OutputFull;
            }
            if (cart == null) return ProductionOps.OutputBlock(s, spots, index, item) ?? StationBlock.NoOutputCart;
            string why = ProductionOps.CanLoad(s, ctx.Data, cart, item);
            if (why != null) return why;
            ProductionOps.LoadOnto(s, ctx.Data, cart, item);
            // M1.8R: 공정 사이는 다음 공정이 당겨 오므로 완료 대차에는 채운 사람을 적지 않는다 (채운 사람 배달은 자재 대차만)
            return null;
        }

        static int CountWorking(GameState s, string stationId)
        {
            int n = 0;
            for (int i = 0; i < s.Workers.Count; i++) if (s.Workers[i].IsWorkingAt(stationId)) n++;
            return n;
        }

        /// <summary>이번 스텝의 진행량 (SPEC 7.2). 작업 중인 직원이 없거나 기계 공정이 고장이면 0.</summary>
        public static double ProgressPerStep(GameState s, StepContext ctx, StationState st, RouteStepDef step)
        {
            if (WorkerSystem.MachineDown(s, ctx, WorkerOps.StationIndex(ctx.Factory, st.Id))) return 0;
            int present = 0, craftSum = 0;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                if (!w.IsWorkingAt(st.Id)) continue;
                present++;
                craftSum += w.Craft;
            }
            if (present == 0) return 0;
            double rate = SpeedFactor(present, step.RequiredWorkers, (double)craftSum / present, ctx.Data.Balance, ctx.Data.Workers);
            return ctx.Dt * rate / step.BaseTime;
        }

        /// <summary>
        /// 작업 속도 배율 = staffFactor × skill (SPEC 7.2).
        /// 인원 부족: 1 / understaffMultiplier^(required − present), 초과: 1 + overstaffBonusPerWorker × (present − required).
        /// skill = skillFactorMin + 평균 craft / 100 × skillFactorRange.
        /// </summary>
        public static double SpeedFactor(int present, int required, double avgCraft, BalanceDef b, WorkersDef w)
        {
            if (present <= 0) return 0;
            double staff = present < required
                ? 1.0 / Math.Pow(b.UnderstaffMultiplier, required - present)
                : 1.0 + b.OverstaffBonusPerWorker * (present - required);
            double skill = w.SkillFactorMin + avgCraft / 100.0 * w.SkillFactorRange;
            return staff * skill;
        }
    }
}
