using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 트럭 최우선 (SPEC 7.3 "트럭"): 자재·픽업 트럭이 와 있고 일손이 모자라면 매 스텝 필요한 최소 인원을 부른다
    /// (하역 1명, 상차 1명, 둘이 드는 품목의 상차 2명). 부르는 순서: 손이 빈 직원 → 대기·걸어가는 중인 직원(하던 일을 놓는다)
    /// → 대차를 옮기는 중인 직원(안전한 칸에 대차를 세우고 온다). 각각 가까운 사람부터. 처리 중인 직원은 그 물건을 끝낸 뒤에 온다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        /// <summary>와 있는 트럭에 모자라는 일손을 부른다. only가 있으면 그 직원만 본다 (일을 막 마친 직원이 다른 일을 잡기 전에).</summary>
        void CallForTrucks(GameState s, StepContext ctx, Worker only = null)
        {
            if (s.Trucks.Count == 0) return;
            CallUnload(s, ctx, only);
            CallLoad(s, ctx, only);
        }

        void CallUnload(GameState s, StepContext ctx, Worker only)
        {
            var truck = TruckSystem.DockedTruck(s, TruckKind.Material);
            if (truck == null || truck.Remaining <= 0 || TruckSystem.LoaderActive(s, truck.Id)) return;
            var order = s.Order(truck.OrderId);
            var spots = ctx.Factory.MaterialIn.WorkSpots;
            if (order == null || spots == null || spots.Length == 0 || PalletFor(s, ctx, order, false) == null) return;
            var w = PickCalled(s, ctx, spots[0], only);
            if (w != null && LetGo(s, ctx, w)) StartUnload(s, ctx, w, truck);
        }

        void CallLoad(GameState s, StepContext ctx, Worker only)
        {
            var truck = TruckSystem.DockedTruck(s, TruckKind.Pickup);
            var order = truck == null ? null : s.Order(truck.OrderId);
            if (order == null || order.Delivered >= order.Qty) return;
            if (!NeedsPair(s, ctx, order.ProductId, HandlingStep.LoadTruck))
            {
                if (TruckSystem.LoaderActive(s, truck.Id) || !FindLoadSource(s, ctx, order, DockSpot(ctx), out _, out _, out var pos)) return;
                var w = PickCalled(s, ctx, pos, only);
                if (w != null && LetGo(s, ctx, w)) StartTruckLoad(s, ctx, w);
                return;
            }
            // 둘이 싣는 품목: 첫 사람이 들기를 시작하고 둘째 사람이 짝이 된다
            var job = TruckLift(s, truck.Id, out bool paired);
            if (job == null)
            {
                int solo = 0; // 팀이 아닌 사람이 둘은 있어야 먼저 나선다 (아니면 팀이 간다)
                for (int i = 0; i < s.Workers.Count; i++) if (!s.Workers[i].Fired && s.Workers[i].MateId < 0) solo++;
                if (solo < 2 || !PairLoadSource(s, ctx, order, out var from, out _)) return;
                var w = PickCalled(s, ctx, from.Pos, only);
                if (w != null && LetGo(s, ctx, w)) StartPairLoad(s, ctx, w);
                job = TruckLift(s, truck.Id, out paired);
            }
            if (job == null || paired) return;
            var mate = PickCalled(s, ctx, job.ParkPos, only);
            if (mate != null && LetGo(s, ctx, mate)) JoinLift(s, ctx, mate, job);
        }

        /// <summary>이 트럭에 싣는 2인 들기 (첫 사람의 일). paired는 짝이 정해졌는지. 없으면 null.</summary>
        static HaulTask TruckLift(GameState s, int truckId, out bool paired)
        {
            paired = false;
            HaulTask job = null;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t == null || t.Kind != HaulKind.Lift || t.TruckId != truckId) continue;
                if (t.PartnerId >= 0 || job != null) { paired = true; return t; }
                job = t;
            }
            return job;
        }

        /// <summary>트럭 일에 부를 직원: 손이 빈 정도 → target까지 가까운 순 → ID 순. 없으면 null.</summary>
        Worker PickCalled(GameState s, StepContext ctx, GridPos target, Worker only)
        {
            Worker best = null;
            int bestRank = int.MaxValue;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                if (only != null && w != only) continue;
                int tier = CallTier(s, ctx, w);
                if (tier < 0) continue;
                int rank = tier * 1000 + Far(w.Tile, target);
                if (rank >= bestRank) continue;
                bestRank = rank;
                best = w;
            }
            return best;
        }

        /// <summary>0 손이 비고 할 일도 없음, 1 담당 일을 막 하려던 중·대기·걸어가는 중 (일을 놓으면 됨), 2 대차를 옮기는 중인데 지금 그 자리에 세울 수 있음, -1 지금은 부를 수 없음.</summary>
        int CallTier(GameState s, StepContext ctx, Worker w)
        {
            if (w.Fired || w.Clear != null || w.MateId >= 0) return -1; // 팀은 침대 하나를 끝낸 사이에 함께 간다 (TeamTruck)
            var t = w.Task;
            if (t == null)
            {
                int at = w.State == WorkerState.Working ? WorkerOps.StationIndex(ctx.Factory, w.TargetStation) : -1;
                if (at >= 0 && s.Stations[at].Current >= 0 && s.Stations[at].Progress < 1) return -1; // 처리 중인 물건 하나는 끝낸다
                // 담당 자리에 할 일이 있는 사람보다 정말 쉬는 사람을 먼저 부른다
                int own = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
                return own >= 0 && !MachineDown(s, ctx, own) && WorkCount(s, ctx.Spots, own) > 0 ? 1 : 0;
            }
            if (t.TruckId >= 0 || HandsFull(t) || t.Phase == HaulPhase.Process) return -1;
            if (t.Attached < 0) return t.CanAbandon || t.Phase == HaulPhase.FetchWait ? 1 : 2;
            if (!Centered(w)) return -1;
            return Logistics.IsFreeFloor(s, ctx, w.TrailFrom, w) && !OtherWorkerOn(s, w, w.TrailFrom) ? 2 : -1;
        }

        /// <summary>하던 일을 놓는다: 잡은 대차는 지금 칸에 세우고, 들기를 기다리던 것은 그만둔다.</summary>
        bool LetGo(GameState s, StepContext ctx, Worker w)
        {
            var t = w.Task;
            w.CommitItem = -1;
            EndHelp(w);
            if (t == null) { w.TargetStation = null; return true; }
            if (t.Attached >= 0)
            {
                Logistics.ParkCart(s, ctx, s.Cart(t.Attached), w.TrailFrom);
                t.Attached = -1;
                w.HasTowNext = false;
                w.TowWait = 0;
                w.TowHold = 0;
            }
            if (t.Kind == HaulKind.Lift) CancelLift(s, w);
            else CancelTask(s, w);
            w.TargetStation = null;
            return w.Task == null;
        }
    }
}
