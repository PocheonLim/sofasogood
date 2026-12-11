using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 다음 일을 예상하기 (SPEC 7.3 "다음 일 예상"): 조립·포장 팀을 유지하고, 곧 넘어올 물건이 있으면 멀리 가지 않고 그 자리에서 기다리고,
    /// 비슷한 순위의 일이면 가까운 것부터 한다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        /// <summary>같은 공정을 이만큼 이어서 하면 그 공정의 팀으로 본다.</summary>
        const int TeamAfterItems = 2;

        /// <summary>일하기 시작한 물건을 센다 (같은 공정을 이어서 했는지).</summary>
        static void NoteWork(GameState s, Worker w)
        {
            if (w.State != WorkerState.Working || w.TargetStation == null) return;
            var st = s.Station(w.TargetStation);
            if (st == null || st.Current < 0 || st.Current == w.LastItem) return;
            w.LastItem = st.Current;
            w.LastCount = w.LastStation == st.Id ? w.LastCount + 1 : 1;
            w.LastStation = st.Id;
        }

        /// <summary>직원이 맡은 2인 공정 (조립·포장): 담당, 없으면 이어서 하고 있는 공정. 없으면 -1.</summary>
        static int Role(StepContext ctx, Worker w)
        {
            int own = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
            if (IsPairStation(ctx, own)) return own;
            if (w.LastCount < TeamAfterItems) return -1;
            int last = WorkerOps.StationIndex(ctx.Factory, w.LastStation);
            return IsPairStation(ctx, last) ? last : -1;
        }

        /// <summary>2인 들기가 어느 공정의 일인지 (포장대에 올리기 = 포장). 상차면 -1.</summary>
        static int LiftStation(StepContext ctx, HaulTask t)
            => t.LiftStep == HandlingStep.LoadTruck ? -1 : t.LiftStep == HandlingStep.LoadPack ? Logistics.CarryTarget(ctx, t.StationIndex) : t.StationIndex;

        /// <summary>지금 그 공정을 하고 있거나 바로 할 수 있는 그 공정 팀원 수 (다른 일을 하러 간 사람은 뺀다).</summary>
        static int TeamAt(GameState s, StepContext ctx, int i, Worker except = null)
        {
            if (!IsPairStation(ctx, i)) return 0;
            string id = s.Stations[i].Id;
            int n = 0;
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var o = s.Workers[k];
                if (o != except && !o.Fired && o.Clear == null && Role(ctx, o) == i && (o.Task == null ? o.TargetStation == null || o.TargetStation == id : TaskStation(ctx, o.Task) == i)) n++;
            }
            return n;
        }

        static int TaskStation(StepContext ctx, HaulTask t) => t.Kind == HaulKind.Lift ? LiftStation(ctx, t) : t.IsCarry ? t.StationIndex : -1;

        /// <summary>다른 공정 사람은 손대지 않는 공정인지: 팀 둘이 다 있다.</summary>
        static bool TeamHolds(GameState s, StepContext ctx, int i, Worker w) => Role(ctx, w) != i && TeamAt(s, ctx, i, w) >= 2;

        /// <summary>팀이 기다리는 다음 물건이 정해져 있는지 (포장: 조립 중이거나 내려놓은 물건, 조립: 투입에 남은 부품).</summary>
        bool TeamHasNext(GameState s, StepContext ctx, int i)
        {
            if (!Logistics.IsCarryFed(ctx, i)) return InputCount(s, ctx.Spots, i) > 0 || Soon(ctx, ExpectSeconds(s, ctx, i));
            if (InputCount(s, ctx.Spots, i) > 0 || LiftingFor(s, ctx, i)) return true;
            int asm = ctx.Spots.InputFrom[i];
            var st = s.Stations[asm];
            bool manned = Claimed(s, st.Id, null) > 0 || TeamAt(s, ctx, asm) > 0;
            if (!manned) return false;
            if (st.Current >= 0) return st.Progress < 1 || Logistics.FreeDropFor(s, ctx, asm) != null;
            return LiftOn(s, asm) || InputCount(s, ctx.Spots, asm) > 0;
        }

        /// <summary>조립을 마친 물건을 들어 내리는 중인지.</summary>
        static bool LiftOn(GameState s, int station)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && (t.Kind == HaulKind.Lift || t.Kind == HaulKind.CarryOut) && t.StationIndex == station) return true;
            }
            return false;
        }

        /// <summary>포장대로 물건을 올리는 중인지.</summary>
        static bool LiftingFor(GameState s, StepContext ctx, int pack)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Kind == HaulKind.Lift && t.LiftStep == HandlingStep.LoadPack && LiftStation(ctx, t) == pack) return true;
            }
            return false;
        }

        static bool Soon(StepContext ctx, double seconds) => seconds > 0 && seconds <= ctx.Data.Balance.Logistics.WaitForNextSeconds;

        /// <summary>스테이션 i에 다음 물건이 넘어오기까지 예상 시간(초). 지금 와 있으면 0, 예정이 없으면 아주 큰 값.</summary>
        double ExpectSeconds(GameState s, StepContext ctx, int i)
        {
            if (InputCount(s, ctx.Spots, i) > 0) return 0;
            if (Logistics.IsCarryFed(ctx, i))
            {
                int asm = ctx.Spots.InputFrom[i];
                return LiftingFor(s, ctx, i) || LiftOn(s, asm) ? 1 : RemainingSeconds(s, ctx, asm);
            }
            if (ctx.Spots.StationIn[i] == null) return double.MaxValue;
            if (Logistics.InboundLoaded(s, ctx, i)) return 1;
            int up = Logistics.Upstream(ctx, i);
            double best = double.MaxValue;
            if (up < 0)
            {
                // 첫 공정: 자재 트럭이 와 있거나 곧 온다
                for (int k = 0; k < s.Trucks.Count; k++)
                {
                    var t = s.Trucks[k];
                    if (t.Kind == TruckKind.Material) best = Math.Min(best, Math.Max(1, (t.ArriveDay - s.TotalDays) * ctx.Data.Config.SecondsPerDay));
                }
                return best;
            }
            // 앞 공정 대차에 당겨 올 만큼 쌓이는 때
            if (Logistics.OutCount(s, ctx, up) + 1 < ctx.Data.Balance.Logistics.PullMinItems) return double.MaxValue;
            foreach (int k in ctx.Spots.Lanes[up]) best = Math.Min(best, RemainingSeconds(s, ctx, k));
            return best;
        }

        /// <summary>스테이션 i에서 처리 중인 물건이 끝나기까지 남은 시간(초). 일하는 사람이 없거나 내보낼 곳이 없으면 아주 큰 값.</summary>
        static double RemainingSeconds(GameState s, StepContext ctx, int i)
        {
            var st = s.Stations[i];
            if (st.Current < 0) return double.MaxValue;
            if (st.Progress >= 1) return ctx.Spots.StationDrops[i].Count > 0 && Logistics.FreeDropFor(s, ctx, i) == null ? double.MaxValue : 1;
            var it = s.Item(st.Current);
            double perStep = ProductionSystem.ProgressPerStep(s, ctx, st, ctx.Data.Product(it.ProductId).Route[it.StepIndex]);
            return perStep <= 0 ? double.MaxValue : (1 - st.Progress) / perStep * ctx.Dt;
        }

        /// <summary>팀 둘이 이어서 하는 공정에 다음 물건이 예정돼 있어 흩어지지 않고 기다릴지.</summary>
        bool TeamWaits(GameState s, StepContext ctx, Worker w)
        {
            int role = Role(ctx, w);
            return role >= 0 && s.SinceProgress <= ctx.Data.Balance.Logistics.WaitForNextSeconds && TeamAt(s, ctx, role) >= 2 && TeamHasNext(s, ctx, role);
        }

        /// <summary>담당이나 방금 하던 공정에 곧 물건이 넘어와서 멀리 가지 않고 기다릴지.</summary>
        bool WaitsForNext(GameState s, StepContext ctx, Worker w, int own)
        {
            if (s.SinceProgress > ctx.Data.Balance.Logistics.WaitForNextSeconds) return false; // 공장이 멈춰 있으면 기다리지 않는다
            int last = WorkerOps.StationIndex(ctx.Factory, w.LastStation);
            if (last >= 0) last = ctx.Spots.MainOf[last];
            return WaitsAt(s, ctx, w, own) || (last != own && WaitsAt(s, ctx, w, last));
        }

        bool WaitsAt(GameState s, StepContext ctx, Worker w, int i)
        {
            if (i < 0 || MachineDown(s, ctx, i) || !Soon(ctx, ExpectSeconds(s, ctx, i))) return false;
            // 그 일을 먼저 할 사람들이 이미 있으면 기다리지 않는다
            int others = 0, seats = IsPairStation(ctx, i) ? 2 : ctx.Spots.Lanes[i].Count;
            string id = s.Stations[i].Id;
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var o = s.Workers[k];
                if (o == w || o.Fired) continue;
                if (o.TargetStation == id || o.Assignment == id || (w.Assignment != id && o.LastStation == id && o.Task == null && o.Id < w.Id)) others++;
            }
            if (others >= seats) return false;
            // 앞 공정이 혼자 하는 2인 작업이면 가서 돕는 편이 낫다
            return !Logistics.IsCarryFed(ctx, i) || HalfStaffed(s, ctx, i) < 0;
        }

        /// <summary>팀 공정의 들기에 짝이 필요하면 바로 짝이 된다.</summary>
        bool TryJoinTeamLift(GameState s, StepContext ctx, Worker w)
        {
            int role = Role(ctx, w);
            var job = role < 0 ? null : OpenLift(s, w);
            return job != null && LiftStation(ctx, job) == role && JoinLift(s, ctx, w, job);
        }

        /// <summary>station 일을 함께 들 짝: 손이 빈 같은 팀원 먼저, 없으면 쉬고 있는 직원 중 가까운 사람. 다른 공정의 팀이 기다리는 중이면 부르지 않는다.</summary>
        Worker LiftMate(GameState s, StepContext ctx, Worker w, int station)
        {
            Worker best = null;
            bool bestTeam = false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == w || o.Fired || o.Task != null || o.Clear != null || o.TowHold > 0) continue;
                bool team = Role(ctx, o) == station && Role(ctx, w) == station && (o.TargetStation == null || o.TargetStation == s.Stations[station].Id);
                if (!team && (!Resting(o) || TeamHolds(s, ctx, station, o) || TeamWaits(s, ctx, o))) continue;
                if (best != null && (bestTeam != team ? bestTeam : Far(o.Tile, w.Tile) >= Far(best.Tile, w.Tile))) continue;
                best = o;
                bestTeam = team;
            }
            return best;
        }

        // ───────────── 거리 ─────────────

        /// <summary>w가 걸어서 스테이션 i(가공 라인이면 가까운 작업 자리)까지 가는 거리. _planDist가 w 기준으로 채워져 있어야 한다.</summary>
        int WalkTo(StepContext ctx, int i)
        {
            int best = 999;
            foreach (int k in ctx.Spots.Lanes[i])
                foreach (var p in ctx.Factory.Stations[k].OperatorSpots) best = Math.Min(best, _planDist[p.Y * ctx.Map.Width + p.X]);
            return best;
        }
    }
}
