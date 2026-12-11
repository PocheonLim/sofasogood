using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 2인 팀 (SPEC 7.3 "2인 팀"): 둘이 하는 품목(침대)의 조립 → 내려놓기 → 포장대 올리기 → 포장 → 내려놓기는 팀(서로 MateId인 두 직원)만 한다.
    /// 팀은 같은 판단으로 함께 움직이고, 들던·포장하던 침대를 끝내기 전에는 흩어지지 않는다.
    /// 팀이 될 수 있는 사람은 자기 담당에 할 일이 없는 직원뿐이다 (조립·포장 담당은 팀 일이 곧 담당 일).
    /// 새 침대 조립은 앞 공정(가공·엣지)에 할 일이 없거나, 빈 대차가 모자라 앞 공정이 막히기 직전이거나, 조립·포장 담당이 둘 이상일 때 시작한다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        enum TeamJobKind { None, Work, Lift, Clear }

        struct TeamJob
        {
            public TeamJobKind Kind;
            public int Station;
            public HandlingStep Step;
            public int Item;
            public string Source;

            /// <summary>하던 침대를 마저 하는 일인지 (아니면 여기서 트럭 일·출고 이동을 먼저 하거나 흩어져도 된다).</summary>
            public bool Urgent;
        }

        /// <summary>새 침대 시작을 판단하는 방식: 규칙대로 / 앞 공정에 할 일이 없어 쉬는 사람들이 시작.</summary>
        enum TeamStart { Rule, Idle }

        /// <summary>해고되지 않은 직원이 둘 이상인지 (혼자면 2인 규칙 대신 느린 1인 작업).</summary>
        public static bool HasPair(GameState s)
        {
            int n = 0;
            for (int i = 0; i < s.Workers.Count; i++) if (!s.Workers[i].Fired) n++;
            return n >= 2;
        }

        /// <summary>조립(내려놓는 자리가 있음)·포장(내려놓는 자리에서 받음) 스테이션인지.</summary>
        public static bool IsPairStation(StepContext ctx, int i) => i >= 0 && (ctx.Spots.StationDrops[i].Count > 0 || Logistics.IsCarryFed(ctx, i));

        /// <summary>아이템의 지금 공정을 둘이 해야 하는지 (품목의 필요 인원 2명, 짝이 될 직원이 있음).</summary>
        public static bool PairProcess(GameState s, StepContext ctx, Item it)
        {
            if (it == null || !HasPair(s)) return false;
            var route = ctx.Data.Product(it.ProductId).Route;
            return it.StepIndex < route.Length && route[it.StepIndex].RequiredWorkers >= 2;
        }

        /// <summary>스테이션 i에서 지금(또는 다음에) 다룰 것이 팀 일인지: 처리 중이거나 다 만든 침대, 투입에 있는 침대.</summary>
        static bool TeamWorkAt(GameState s, StepContext ctx, int i)
        {
            if (!IsPairStation(ctx, i)) return false;
            var st = s.Stations[i];
            if (st.Current >= 0 && st.Progress >= 1) return PairOutStep(s, ctx, i) != null;
            int id = st.Current >= 0 ? st.Current : NextInputItem(s, ctx.Spots, i);
            return id >= 0 && PairProcess(s, ctx, s.Item(id));
        }

        /// <summary>짝이 되어 있는 직원. 없거나 떠났으면 null.</summary>
        static Worker MateOf(GameState s, Worker w)
        {
            if (w.MateId < 0) return null;
            var m = s.Worker(w.MateId);
            return m != null && m.MateId == w.Id ? m : null;
        }

        static void BreakTeam(GameState s, Worker w)
        {
            var m = MateOf(s, w);
            w.MateId = -1;
            if (m == null) return;
            m.MateId = -1;
            m.DecisionTimer = 0;
        }

        /// <summary>조립·포장 담당이 둘 이상인지 (앞 공정을 기다리지 않고 바로 둘이 조립한다).</summary>
        static bool DedicatedPair(GameState s, StepContext ctx)
        {
            int n = 0;
            for (int i = 0; i < s.Workers.Count; i++)
                if (!s.Workers[i].Fired && IsPairStation(ctx, WorkerOps.StationIndex(ctx.Factory, s.Workers[i].Assignment))) n++;
            return n >= 2;
        }

        /// <summary>조립을 나중에 둘이 할 물건이라 앞 공정 완료품을 모으는 중인지: 조립할 물건이 2인 품목이고 조립·포장 담당이 둘이 아니다.</summary>
        internal static bool Batching(GameState s, StepContext ctx, int asm, Item it)
            => asm >= 0 && ctx.Spots.StationDrops[asm].Count > 0 && it != null && HasPair(s) && !DedicatedPair(s, ctx)
               && ctx.Data.Product(it.ProductId).Need(HandlingStep.DropAssembled) == 2;

        /// <summary>빈 대차가 모자라 앞 공정이 막히기 직전인지: 마지막 앞 공정의 완료 대차가 한 개 빼고 찼는데 투입 대차도 차 있고 바꿔 줄 빈 대차가 없다.</summary>
        static bool CartShort(GameState s, StepContext ctx, int asm)
        {
            int up = Logistics.Upstream(ctx, asm);
            if (up < 0) return false;
            var o = OutCart(s, ctx, up);
            var c = s.CartAt(ctx.Spots.StationIn[asm].Id);
            if (o == null || o.IsEmpty || c == null || c.IsEmpty) return false;
            if (!o.Closed && o.Items.Count < ProductionOps.Capacity(s, ctx.Data, o) - 1) return false;
            return Logistics.SpareEmpties(s, ctx) == 0;
        }

        /// <summary>팀이 조립하는 스테이션 (내려놓는 자리가 있는 첫 스테이션). 없으면 -1.</summary>
        static int AssembleStation(StepContext ctx)
        {
            for (int i = 0; i < ctx.Spots.StationDrops.Length; i++) if (ctx.Spots.StationDrops[i].Count > 0) return i;
            return -1;
        }

        /// <summary>스테이션 i에서 다른 팀이 일하고 있거나 그 물건을 들러 오는지.</summary>
        static bool TakenByOthers(GameState s, int i, int itemId, Worker a, Worker b)
        {
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var o = s.Workers[k];
                if (o == a || o == b) continue;
                if (o.MateId >= 0 && o.TargetStation == s.Stations[i].Id) return true;
                // 그 물건을 만들던 사람이 있으면 그 사람이 끝낸다 (포장하던 둘 중 한 명을 다른 직원이 짝으로 데려가지 않게)
                if (itemId >= 0 && o.CommitItem == itemId && o.Task == null && !o.Fired) return true;
                if (itemId >= 0 && o.Task != null && o.Task.Kind == HaulKind.Lift && o.Task.ItemId == itemId) return true;
            }
            return false;
        }

        /// <summary>포장 완료품을 둘이 내려놓을 곳이 있는지: 받을 수 있는 완료 대차, 또는 대차가 없을 때 가까운 출고 칸.</summary>
        bool PackedPlace(GameState s, StepContext ctx, int pack, Item it)
        {
            var o = ctx.Spots.StationOut[pack];
            var c = o == null ? null : s.CartAt(o.Id);
            if (c != null) return !c.Closed && (c.IsEmpty || c.ProductId == it.ProductId) && c.Items.Count < ctx.Data.Product(it.ProductId).CartCapFor(ctx.Data.Process(s.Stations[pack].Process).DoneStage);
            return DirectOutbound(s, ctx, pack, it, null) != null;
        }

        /// <summary>a와 b가 팀이면 할 일. mine은 이미 팀인지 (내려놓은 침대를 이어서 포장한다).</summary>
        TeamJob FindTeamJob(GameState s, StepContext ctx, Worker a, Worker b, TeamStart start, bool mine)
        {
            var none = new TeamJob { Kind = TeamJobKind.None };
            int asm = AssembleStation(ctx);
            if (asm < 0) return none;
            int pack = Logistics.CarryTarget(ctx, asm);
            var clear = none;
            if (pack >= 0)
            {
                var st = s.Stations[pack];
                if (st.Current >= 0)
                {
                    var it = s.Item(st.Current);
                    if (!TakenByOthers(s, pack, it.Id, a, b))
                    {
                        if (st.Progress < 1) { if (PairProcess(s, ctx, it)) return new TeamJob { Kind = TeamJobKind.Work, Station = pack, Item = it.Id, Urgent = true }; }
                        else if (NeedsPair(s, ctx, it.ProductId, HandlingStep.DropPacked) && LiftFor(s, it.Id) == null)
                        {
                            if (PackedPlace(s, ctx, pack, it)) return new TeamJob { Kind = TeamJobKind.Lift, Station = pack, Step = HandlingStep.DropPacked, Item = it.Id, Urgent = true };
                            clear = new TeamJob { Kind = TeamJobKind.Clear, Station = pack };
                        }
                    }
                }
                else if (!LoadPackLiftActive(s))
                {
                    var next = Logistics.EarliestOnDrops(s, ctx, asm, out var sp);
                    if (next != null && NeedsPair(s, ctx, next.ProductId, HandlingStep.LoadPack))
                    {
                        if (!PackedPlace(s, ctx, pack, next)) clear = new TeamJob { Kind = TeamJobKind.Clear, Station = pack };
                        else if (mine || StartOk(s, ctx, a, b, asm, start))
                            return new TeamJob { Kind = TeamJobKind.Lift, Station = asm, Step = HandlingStep.LoadPack, Item = next.Id, Source = sp.Id };
                    }
                }
            }
            var q = s.Stations[asm];
            if (q.Current >= 0)
            {
                var it = s.Item(q.Current);
                if (!TakenByOthers(s, asm, it.Id, a, b))
                {
                    if (q.Progress < 1) { if (PairProcess(s, ctx, it)) return new TeamJob { Kind = TeamJobKind.Work, Station = asm, Item = it.Id, Urgent = true }; }
                    else if (NeedsPair(s, ctx, it.ProductId, HandlingStep.DropAssembled) && LiftFor(s, it.Id) == null && Logistics.FreeDropFor(s, ctx, asm) != null)
                        return new TeamJob { Kind = TeamJobKind.Lift, Station = asm, Step = HandlingStep.DropAssembled, Item = it.Id, Urgent = true };
                }
            }
            else if (clear.Kind == TeamJobKind.None)
            {
                int id = NextInputItem(s, ctx.Spots, asm);
                if (id >= 0 && PairProcess(s, ctx, s.Item(id)) && Logistics.FreeDropFor(s, ctx, asm, s.Item(id).ProductId) != null
                    && !TakenByOthers(s, asm, -1, a, b) && StartOk(s, ctx, a, b, asm, start))
                    return new TeamJob { Kind = TeamJobKind.Work, Station = asm, Item = -1 };
            }
            return mine ? clear : none;
        }

        bool StartOk(GameState s, StepContext ctx, Worker a, Worker b, int asm, TeamStart start)
        {
            if (CartShort(s, ctx, asm)) return true;
            // 쉬는 사람이 시작할 때: 상대에게도 앞 공정에 할 일이 없어야 한다 (한참 쉬고 있었으면 할 수 없는 일로 본다)
            if (start == TeamStart.Idle) return b.RestSeconds > ctx.Data.Balance.Logistics.TeamRestSeconds || (!OwnWork(s, ctx, b) && !UpstreamWork(s, ctx, b));
            // 시작하러 같이 걸어가는 중이면 마음을 바꾸지 않는다
            string id = ctx.Factory.Stations[asm].Id;
            if (a.MateId == b.Id && a.TargetStation == id && b.TargetStation == id) return true;
            if (OwnWork(s, ctx, a) || OwnWork(s, ctx, b)) return false;
            return DedicatedPair(s, ctx) || (!UpstreamWork(s, ctx, a) && !UpstreamWork(s, ctx, b));
        }

        /// <summary>자기 담당(팀 일 말고)에 지금 할 일이 있는지.</summary>
        bool OwnWork(GameState s, StepContext ctx, Worker w)
        {
            int own = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
            if (own < 0 || IsPairStation(ctx, own)) return false;
            return CanServe(s, ctx, w, own);
        }

        /// <summary>w가 앞 공정(가공·엣지)에서 지금 할 수 있는 일이 있는지.</summary>
        bool UpstreamWork(GameState s, StepContext ctx, Worker w)
        {
            if (!s.Multitask) return false;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                if (ctx.Spots.MainOf[i] != i || IsPairStation(ctx, i)) continue;
                if (s.Stations[i].Id != w.Assignment && OwnerFree(s, ctx, i, w)) continue;
                if (CanServe(s, ctx, w, i)) return true;
            }
            return false;
        }

        /// <summary>w가 스테이션 i에서 작업하거나 공급할 수 있는지 (시작하지는 않는다).</summary>
        bool CanServe(GameState s, StepContext ctx, Worker w, int i)
        {
            foreach (int k in ctx.Spots.Lanes[i])
            {
                if (MachineDown(s, ctx, k) || WorkCount(s, ctx.Spots, k) == 0) continue;
                foreach (var p in ctx.Factory.Stations[k].OperatorSpots) if (Occupant(s, p, w) == null) return true;
            }
            return LaneIdle(s, ctx, i) && Supply(s, ctx, w, i) != null;
        }

        /// <summary>팀 일에 부를 수 있는 직원인지: 팀이 아니고, 하던 물건이 없고, 자기 담당에 할 일이 없다 (force면 담당 일이 있어도).</summary>
        bool MateReady(GameState s, StepContext ctx, Worker o, bool force)
        {
            if (o.Fired || o.MateId >= 0 || o.Clear != null) return false;
            if (o.Task != null && o.Task.Phase != HaulPhase.FetchWait) return false;
            int at = o.State == WorkerState.Working ? WorkerOps.StationIndex(ctx.Factory, o.TargetStation) : -1;
            if (at >= 0 && s.Stations[at].Current >= 0 && s.Stations[at].Progress < 1 && !TeamWorkAt(s, ctx, at)) return false;
            return force || o.RestSeconds > ctx.Data.Balance.Logistics.TeamRestSeconds || !OwnWork(s, ctx, o);
        }

        /// <summary>w가 지금 짝을 찾아도 되는지: 자기 담당에 할 일이 없거나, 빈 대차가 모자라 앞 공정이 막히기 직전이다.</summary>
        bool TeamWanted(GameState s, StepContext ctx, Worker w)
        {
            int asm = AssembleStation(ctx);
            return asm >= 0 && (!OwnWork(s, ctx, w) || CartShort(s, ctx, asm));
        }

        /// <summary>w가 짝을 찾아 팀을 만들고 첫 일을 시작한다. 못 만들었으면 false.</summary>
        bool TryFormTeam(GameState s, StepContext ctx, Worker w, TeamStart start)
        {
            int asm = AssembleStation(ctx);
            if (asm < 0 || w.MateId >= 0 || w.Fired || !HasPair(s)) return false;
            bool force = CartShort(s, ctx, asm);
            string asmId = ctx.Factory.Stations[asm].Id;
            if (w.Assignment != asmId)
            {
                // 조립 담당 둘이 손이 비면 그 둘이 팀이다
                int ready = 0;
                for (int i = 0; i < s.Workers.Count; i++) if (s.Workers[i] != w && s.Workers[i].Assignment == asmId && MateReady(s, ctx, s.Workers[i], false)) ready++;
                if (ready >= 2) return false;
            }
            Worker best = null;
            int bestRank = int.MaxValue;
            var bestJob = new TeamJob();
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == w || !MateReady(s, ctx, o, force)) continue;
                // 쉬는 김에 시작하는 것이면 짝도 쉬고 있어야 한다
                if (start == TeamStart.Idle && !force && o.Task == null && o.State == WorkerState.Working) continue;
                var job = FindTeamJob(s, ctx, w, o, start, false);
                if (job.Kind == TeamJobKind.None) continue;
                // 지금 만들고 있는 침대가 있는 사람은 그 침대 일에만 부른다
                bool same = o.CommitItem >= 0 && o.CommitItem == job.Item;
                if (o.CommitItem >= 0 && !same && MidItem(s, ctx, o)) continue;
                int own = WorkerOps.StationIndex(ctx.Factory, o.Assignment);
                int rank = same ? -1000 : (own == asm ? 0 : IsPairStation(ctx, own) ? 500 : 1000) + Far(o.Tile, ctx.Factory.Stations[asm].Pos);
                if (rank >= bestRank) continue;
                bestRank = rank;
                best = o;
                bestJob = job;
            }
            if (best == null) return false;
            if (best.Task != null) CancelTask(s, best);
            w.MateId = best.Id;
            best.MateId = w.Id;
            EndHelp(w);
            EndHelp(best);
            w.CommitItem = best.CommitItem = -1;
            if (RunTeamJob(s, ctx, w, best, bestJob)) return true;
            BreakTeam(s, w);
            return false;
        }

        /// <summary>w가 맡은 물건이 아직 작업대에 있는지 (만드는 중이거나 다 만들어 내려놓기 전).</summary>
        static bool MidItem(GameState s, StepContext ctx, Worker w)
        {
            for (int i = 0; i < s.Stations.Count; i++) if (s.Stations[i].Current == w.CommitItem) return true;
            return false;
        }

        /// <summary>팀의 판단: 한 명이 판단할 때 두 사람의 일을 함께 정한다. 팀이 아니거나 할 일이 없어 흩어졌으면 false.</summary>
        bool DecideTeam(GameState s, StepContext ctx, Worker w)
        {
            if (w.MateId < 0) return false;
            var m = MateOf(s, w);
            if (m == null || m.Fired || w.Fired) { BreakTeam(s, w); return false; }
            if (m.Task != null || m.Clear != null)
            {
                // 짝이 완료 대차를 비우는 중 등: 그 자리에서 기다린다
                if (w.Path.Count == 0 && w.State != WorkerState.Working) w.State = WorkerState.Idle;
                return true;
            }
            int asm = AssembleStation(ctx);
            var job = FindTeamJob(s, ctx, w, m, TeamStart.Rule, true);
            if (!job.Urgent)
            {
                // 침대 하나를 내려놓은 사이: 트럭 → 다 모인 포장품 출고 → 다음 침대
                if (TeamTruck(s, ctx, w, m)) return true;
                if (w.MateId < 0) return false;
                int pack = asm < 0 ? -1 : Logistics.CarryTarget(ctx, asm);
                if (pack >= 0 && (job.Kind == TeamJobKind.Clear || (job.Kind != TeamJobKind.None && !OthersFree(s, w, m))))
                {
                    var mv = job.Kind == TeamJobKind.Clear ? Supply(s, ctx, w, pack) : Logistics.FindOutboundFixed(s, ctx, ctx.Spots.StationOut[pack].Id);
                    if (mv != null)
                    {
                        StartTask(s, ctx, w, mv);
                        if (w.Task != null) return true;
                    }
                }
            }
            if (job.Kind == TeamJobKind.None || job.Kind == TeamJobKind.Clear || !RunTeamJob(s, ctx, w, m, job))
            {
                BreakTeam(s, w);
                return false;
            }
            return true;
        }

        /// <summary>팀이 아닌 직원 중 지금 손이 빈 사람이 있는지 (출고 이동을 맡길 수 있다).</summary>
        static bool OthersFree(GameState s, Worker a, Worker b)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != a && o != b && o.Task == null && o.MateId < 0 && !o.Fired && o.State != WorkerState.Working) return true;
            }
            return false;
        }

        /// <summary>와 있는 트럭에 일손이 모자라면 팀이 간다: 2인 상차는 팀 그대로, 하역·1인 상차는 흩어져 한 명이. 트럭 일을 시작했으면 true.</summary>
        bool TeamTruck(GameState s, StepContext ctx, Worker w, Worker m)
        {
            if (s.Trucks.Count == 0) return false;
            var truck = TruckSystem.DockedTruck(s, TruckKind.Pickup);
            var order = truck == null ? null : s.Order(truck.OrderId);
            bool load = order != null && order.Delivered < order.Qty;
            bool pair = load && NeedsPair(s, ctx, order.ProductId, HandlingStep.LoadTruck);
            if (pair && !TruckSystem.LoaderActive(s, truck.Id) && PairLoadSource(s, ctx, order, out var from, out int item))
            {
                w.TargetStation = null;
                m.TargetStation = null;
                return TryStartLift(s, ctx, w, -1, HandlingStep.LoadTruck, item, from.Id, truck.Id, m);
            }
            var unload = TruckSystem.DockedTruck(s, TruckKind.Material);
            bool needUnload = unload != null && unload.Remaining > 0 && !TruckSystem.LoaderActive(s, unload.Id)
                && s.Order(unload.OrderId) != null && PalletFor(s, ctx, s.Order(unload.OrderId), false) != null;
            bool needLoad = load && (OpenLift(s, w) != null || (!pair && !TruckSystem.LoaderActive(s, truck.Id) && FindLoadSource(s, ctx, order, DockSpot(ctx), out _, out _, out _)));
            if (!needUnload && !needLoad) return false;
            BreakTeam(s, w);
            CallForTrucks(s, ctx, w);
            return w.Task != null;
        }

        /// <summary>팀 일을 두 사람에게 나눠 시작한다.</summary>
        bool RunTeamJob(GameState s, StepContext ctx, Worker w, Worker m, TeamJob job)
        {
            if (job.Kind == TeamJobKind.Lift) return TryStartLift(s, ctx, w, job.Station, job.Step, job.Item, job.Source, -1, m);
            // 작업: 걸음 합이 짧게 두 자리를 나눠 선다
            var def = ctx.Factory.Stations[job.Station];
            var p = def.OperatorSpots;
            if (p.Length < 2) return false;
            bool atW = w.TargetStation == def.Id && w.HasTargetSpot && IsOperatorSpot(def, w.TargetSpot);
            bool atM = m.TargetStation == def.Id && m.HasTargetSpot && IsOperatorSpot(def, m.TargetSpot);
            int a;
            if (atW && !(atM && m.TargetSpot.Equals(w.TargetSpot))) a = p[0].Equals(w.TargetSpot) ? 0 : 1;
            else if (atM) a = p[0].Equals(m.TargetSpot) ? 1 : 0;
            else
            {
                var map = ctx.Map;
                EnsurePlanDist(map);
                Logistics.DistanceMap(map, w.Tile, _planDist);
                long w0 = _planDist[p[0].Y * map.Width + p[0].X], w1 = _planDist[p[1].Y * map.Width + p[1].X];
                Logistics.DistanceMap(map, m.Tile, _planDist);
                long m0 = _planDist[p[0].Y * map.Width + p[0].X], m1 = _planDist[p[1].Y * map.Width + p[1].X];
                a = w0 + m1 <= w1 + m0 ? 0 : 1;
            }
            GoTo(s, ctx, w, def.Id, p[a], w.Assignment != def.Id);
            GoTo(s, ctx, m, def.Id, p[1 - a], m.Assignment != def.Id);
            var st = s.Stations[job.Station];
            w.CommitItem = m.CommitItem = st.Current >= 0 && st.Progress < 1 ? st.Current : -1;
            return true;
        }

        /// <summary>조립·포장 담당이 둘 이상인데 짝이 아직 다른 일을 마치는 중이면, 앞 공정을 도우러 가지 않고 자리에서 기다릴지.</summary>
        bool WaitForMate(GameState s, StepContext ctx, Worker w)
        {
            int own = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
            if (!IsPairStation(ctx, own) || !DedicatedPair(s, ctx)) return false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o == w || o.Fired || o.MateId >= 0 || !IsPairStation(ctx, WorkerOps.StationIndex(ctx.Factory, o.Assignment))) continue;
                // 둘 다 쉬고 있는데 못 만든 팀을 기다리지는 않는다
                if (o.Task == null && o.RestSeconds > 1) continue;
                if (FindTeamJob(s, ctx, w, o, TeamStart.Rule, false).Kind != TeamJobKind.None) return true;
            }
            return false;
        }
    }
}
