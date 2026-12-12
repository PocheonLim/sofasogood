using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 담당 우선순위 판단 (M1.10R, SPEC 7.3, docs/specs/M1R-logistics.md 15장, M2R: docs/specs/M2.md 9장).
    /// 일을 고르는 기준: 주문 순위 → 같은 순위 안에서는 완성에 가까운 공정(포장 → 조립 → 엣지 → 가공) → 담당 → 거리.
    /// a. 자기 담당 공정이 그 기준으로 가장 앞이면(더 앞선 공정에 할 일이 없으면) 담당 일을 한다.
    /// b. 없으면 공정 순서(가공 → 엣지 → 조립 → 포장)로 일이 있는 곳을 찾아 돕는다 (State.Multitask가 false면 돕지 않는다).
    /// c. 도우러 간 곳에서는 맡은 대차 한 묶음(조립·포장은 1건)을 끝낼 때까지 머문다. 그 뒤 a부터 다시.
    /// d. 담당이 없는 직원은 b만 한다. 할 일이 없으면 담당 공정을 미리 준비(앞 공정 옆에서 빈 대차로 대기)하거나 자기 자리에서 쉰다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        int[] _order;

        void DecidePriority(GameState s, StepContext ctx, Worker w)
        {
            // 와 있는 트럭이 최우선 (SPEC 7.3 "트럭")
            CallForTrucks(s, ctx, w);
            if (w.Task != null) return;
            // 서 있는 작업대에서 다 만든 2인 물건은 만든 사람이 옮긴다
            int here = w.TargetStation == null ? -1 : WorkerOps.StationIndex(ctx.Factory, w.TargetStation);
            if (here >= 0 && StandsAt(s, w, here) && TryMoveFinished(s, ctx, w, here)) return;
            var order = s.Multitask ? HelpOrder(s, ctx, w) : null;
            // c. 도우러 간 곳의 한 묶음 (팀 공정이면, 또는 대차 한 묶음 중에 더 앞선 일이 생겼으면 그만둔다. 조립·포장 1건은 끝까지 한다)
            if (w.HelpIndex >= 0 && (Reserved(s, ctx, w.HelpIndex, w) || (order != null && !OneItemBundle(ctx, w.HelpIndex) && BetterWork(s, ctx, w, order, w.HelpIndex)))) EndHelp(w);
            if (w.HelpIndex >= 0)
            {
                // 담당 공정에 물건이 오고 있으면 그 전에 돌아올 수 있을 때만 이어서 돕는다
                int mine = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
                bool back = mine < 0 || mine == w.HelpIndex || BackInTime(s, ctx, w, w.HelpIndex, mine, AwaitSeconds(s, ctx, w, mine));
                if (back && s.Multitask && ContinueHelp(s, ctx, w)) return;
                EndHelp(w);
            }
            int own = WorkerOps.StationIndex(ctx.Factory, w.Assignment);
            // 팀이 들 물건에 짝이 필요하면 먼저
            if (s.Multitask && TryJoinTeamLift(s, ctx, w)) return;
            // 담당보다 앞선 일 (높은 순위 주문, 같은 순위면 완성에 가까운 공정): 담당 일보다 먼저 한다
            if (order != null && own >= 0)
                for (int k = 0; k < order.Length && _helpRank[k] < _helpRank[_helpPos[own]]; k++)
                {
                    int i = order[k];
                    if (i == own || ctx.Spots.MainOf[i] != i || _stRank[i] == int.MaxValue || OwnerFree(s, ctx, i, w, true)) continue;
                    if (TeamHolds(s, ctx, i, w) || Reserved(s, ctx, i, w)) { if (ServeSupply(s, ctx, w, i, false)) return; continue; }
                    if (Serve(s, ctx, w, i, true)) return;
                }
            // a. 자기 담당
            if (own >= 0 && Serve(s, ctx, w, own, false)) return;
            // 둘이 내 포장대로 물건을 들고 오는 중이고 다음 조립이 남았으면, 곧 한 명과 교대해 포장을 돕는다 (조립대까지 갔다 오지 않는다)
            if (own >= 0 && PackComing(s, ctx, own)) { GoIdle(s, ctx, w); return; }
            // 담당 작업대로 물건이 곧 온다: 미리 가서 기다린다
            double soon = ctx.Data.Balance.Logistics.WaitForNextSeconds;
            if (own >= 0 && TryAwait(s, ctx, w, own, soon)) return;
            double eta = AwaitSeconds(s, ctx, w, own);
            bool near = false;
            if (s.Multitask)
            {
                // 이어서 하던 2인 공정
                int role = Role(ctx, w);
                if (role >= 0 && role != own && !Reserved(s, ctx, role, w) && Serve(s, ctx, w, role, true)) return;
                // 팀에 다음 물건이 예정돼 있으면 흩어지지 않고 그 자리에서 기다린다
                if (TeamWaits(s, ctx, w))
                {
                    if (!TryCartOrder(s, ctx, w)) GoIdle(s, ctx, w);
                    return;
                }
                // 담당이나 방금 하던 공정에 곧 물건이 넘어온다: 가까운 일만 한다
                near = WaitsForNext(s, ctx, w, own);
            }
            // b. 높은 순위 주문의 물건이 기다리는 공정부터, 같으면 공정 순서로. 곧 할 담당이 있으면 양보하고 다른 일을 먼저 찾지만, 없으면 그 일이라도 한다
            if (s.Multitask)
            {
                for (int pass = 0; pass < 2; pass++)
                    for (int k = 0; k < order.Length; k++)
                    {
                        int i = order[k];
                        if (i == own || ctx.Spots.MainOf[i] != i || OwnerFree(s, ctx, i, w, pass == 0)) continue;
                        if (near && _helpDist[i] > ctx.Data.Balance.Logistics.NearWorkTiles) continue;
                        if (!BackInTime(s, ctx, w, i, own, eta)) continue; // 담당 공정에 물건이 오기 전에 돌아올 수 있는 일만
                        if (TeamHolds(s, ctx, i, w) || Reserved(s, ctx, i, w))
                        {
                            // 팀이 하는 공정: 작업은 팀에 맡기고 대차(당겨 오기·출고 이동)만 돕는다
                            if (ServeSupply(s, ctx, w, i, false)) return;
                            continue;
                        }
                        if (Serve(s, ctx, w, i, true)) return;
                    }
            }
            // 일 없는 직원: 가까운 혼자 들기에 짝이 된다
            if (eta == double.MaxValue && TryJoinLift(s, ctx, w)) return;
            // 일 없는 직원: 대차 옮기기 지시
            if (TryCartOrder(s, ctx, w)) return;
            // 작업대로 물건이 오는 중이다: 담당은 먼저 가 있고, 담당이 없는 곳은 가장 가까운 사람이 간다
            if (own >= 0 && TryAwait(s, ctx, w, own, AnyTime)) return;
            if (s.Multitask && TryAwaitAny(s, ctx, w, own, near, soon)) return;
            if (near)
            {
                var wait = own >= 0 ? Logistics.FindFetchWait(s, ctx, own) : null;
                if (wait != null) StartTask(s, ctx, w, wait);
                if (w.Task == null) GoIdle(s, ctx, w);
                return;
            }
            // 일 없는 직원: 엣지가 끝났으면 남은 완료 대차를 조립대 옆으로
            if (s.Multitask)
            {
                var last = Logistics.FindBringLast(s, ctx);
                if (last != null)
                {
                    StartTask(s, ctx, w, last);
                    if (w.Task != null) return;
                }
            }
            // 일 없는 직원: 합치기 (조금 남은 대차의 물건을 작업 중인 대차로)
            if (s.Multitask)
            {
                var merge = FindMerge(s, ctx);
                if (merge != null)
                {
                    StartTask(s, ctx, w, merge);
                    if (w.Task != null) return;
                }
            }
            // 일 없는 직원: 합친 뒤 치울 자리가 없어 남은 빈 대차를 치운다 (M2R)
            if (s.Multitask)
            {
                var stray = FindStrayEmpty(s, ctx);
                if (stray != null)
                {
                    StartTask(s, ctx, w, stray);
                    if (w.Task != null) return;
                }
            }
            // 일 없는 직원: 미리 싣기 (빈 대차에 자재를 실어 가공기 근처 대기 칸에, M1 침대 공장)
            if (s.Multitask)
            {
                var pre = Logistics.FindPrestage(s, ctx, w);
                if (pre != null)
                {
                    StartTask(s, ctx, w, pre);
                    if (w.Task != null) return;
                }
            }
            // 담당 공정 미리 준비: 앞 공정이 일하는 중이면 빈 투입 대차를 앞 공정 완료 자리 옆에 세우고 기다린다
            if (own >= 0)
            {
                var t = Logistics.FindFetchWait(s, ctx, own);
                if (t != null)
                {
                    StartTask(s, ctx, w, t);
                    if (w.Task != null) return;
                }
            }
            if (s.Multitask && TryAwaitAny(s, ctx, w, own, false, AnyTime)) return;
            GoIdle(s, ctx, w);
        }

        /// <summary>대차 옮기기 지시를 시작한다. 시작했으면 true.</summary>
        bool TryCartOrder(GameState s, StepContext ctx, Worker w)
        {
            if (s.CartOrders.Count == 0) return false;
            var t = Logistics.FindCartOrder(s, ctx);
            if (t == null) return false;
            StartTask(s, ctx, w, t);
            return w.Task != null;
        }

        /// <summary>이 단계를 둘이 해야 하는지: 품목 규칙이 2인이고 짝이 될 다른 직원이 있다. 짝이 될 직원이 아예 없으면 혼자 느리게 든다.</summary>
        public static bool NeedsPair(GameState s, StepContext ctx, string productId, HandlingStep step)
        {
            if (ctx.Data.Product(productId).Need(step) != 2) return false;
            int n = 0;
            for (int i = 0; i < s.Workers.Count; i++) if (!s.Workers[i].Fired) n++;
            return n >= 2;
        }

        /// <summary>
        /// 스테이션 i의 끝낸 물건(진행 1)을 내보내는 단계가 2인 단계면 그 단계 (조립 → 내려놓는 자리 = DropAssembled, 포장 → 완료 대차 = DropPacked).
        /// 아니면 null.
        /// </summary>
        static HandlingStep? PairOutStep(GameState s, StepContext ctx, int i)
        {
            var st = s.Stations[i];
            if (st.Current < 0 || st.Progress < 1) return null;
            var p = ctx.Data.Product(s.Item(st.Current).ProductId);
            if (ctx.Spots.StationDrops[i].Count > 0) return NeedsPair(s, ctx, p.Id, HandlingStep.DropAssembled) ? HandlingStep.DropAssembled : (HandlingStep?)null;
            if (Logistics.IsCarryFed(ctx, i) && ctx.Spots.StationOut[i] != null) return NeedsPair(s, ctx, p.Id, HandlingStep.DropPacked) ? HandlingStep.DropPacked : (HandlingStep?)null;
            return null;
        }

        /// <summary>포장대에 올리는 2인 들기가 진행 중인지 (포장대 하나에 한 건).</summary>
        static bool LoadPackLiftActive(GameState s)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Kind == HaulKind.Lift && t.LiftStep == HandlingStep.LoadPack) return true;
            }
            return false;
        }

        /// <summary>스테이션 index를 공정 순서(processes.json 순서)로 늘어놓은 것.</summary>
        int[] ProcessOrder(StepContext ctx)
        {
            if (_order != null && _order.Length == ctx.Factory.Stations.Length) return _order;
            var st = ctx.Factory.Stations;
            var ps = ctx.Data.Processes;
            var list = new System.Collections.Generic.List<int>();
            for (int r = 0; r < ps.Count; r++)
                for (int i = 0; i < st.Length; i++) if (st[i].Process == ps[r].Id) list.Add(i);
            for (int i = 0; i < st.Length; i++) if (!list.Contains(i)) list.Add(i);
            _order = list.ToArray();
            return _order;
        }

        int[] _helpOrder = new int[0];
        long[] _helpRank = new long[0];
        int[] _helpDist = new int[0];
        int[] _stRank = new int[0];
        int[] _helpPos = new int[0];

        /// <summary>
        /// 팀 공정인지: 담당이 2명 이상인 2인 작업대는 그 팀만 작업하고 짝이 된다 (M2R). w가 그 팀이 아니면 true.
        /// 대차 공급(당겨 오기·출고 이동)은 누구나 돕는다.
        /// </summary>
        static bool Reserved(GameState s, StepContext ctx, int i, Worker w)
        {
            if (i < 0) return false;
            i = ctx.Spots.MainOf[i];
            if (!IsPairStation(ctx, i)) return false;
            string id = s.Stations[i].Id;
            if (w.Assignment == id) return false;
            int n = 0;
            for (int k = 0; k < s.Workers.Count; k++) if (!s.Workers[k].Fired && s.Workers[k].Assignment == id) n++;
            return n >= 2;
        }

        static bool OneItemBundle(StepContext ctx, int i) => ctx.Spots.StationDrops[i].Count > 0 || Logistics.IsCarryFed(ctx, i);

        /// <summary>도우러 간 공정 cur보다 앞선(순위·공정 순서) 공정에 지금 바로 할 작업이 있는지. HelpOrder를 먼저 불러야 한다.</summary>
        bool BetterWork(GameState s, StepContext ctx, Worker w, int[] order, int cur)
        {
            cur = ctx.Spots.MainOf[cur];
            if (_stRank[cur] == int.MaxValue) return false;
            for (int k = 0; k < order.Length && _helpRank[k] < _helpRank[_helpPos[cur]]; k++)
            {
                int i = order[k];
                if (i == cur || ctx.Spots.MainOf[i] != i || _stRank[i] >= _stRank[cur] && _stRank[i] == int.MaxValue || Reserved(s, ctx, i, w) || TeamHolds(s, ctx, i, w)) continue;
                if (_stRank[i] > _stRank[cur]) continue;
                foreach (int lane in ctx.Spots.Lanes[i])
                {
                    if (!CanWork(s, ctx, lane) || s.Stations[lane].Current < 0 && InputCount(s, ctx.Spots, lane) == 0) continue;
                    foreach (var p in ctx.Factory.Stations[lane].OperatorSpots) if (Occupant(s, p, w) == null) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 도울 공정을 보는 순서 (M2R): 그 공정을 기다리는 물건의 주문 순위(묶음은 하나) → 같으면 완성에 가까운 공정(포장 → 조립 → 엣지 → 가공) → 담당 → 가까운 곳.
        /// 기다리는 물건이 없는 공정은 맨 뒤. 공정별 순위는 _stRank, 정렬 위치는 _helpPos에 남긴다.
        /// </summary>
        int[] HelpOrder(GameState s, StepContext ctx, Worker w)
        {
            var order = ProcessOrder(ctx);
            int n = order.Length;
            if (_helpOrder.Length != n) { _helpOrder = new int[n]; _helpRank = new long[n]; _helpDist = new int[n]; _stRank = new int[n]; _helpPos = new int[n]; }
            EnsurePlanDist(ctx.Map);
            Logistics.DistanceMap(ctx.Map, w.Tile, _planDist);
            for (int k = 0; k < n; k++)
            {
                int rank = int.MaxValue;
                string process = s.Stations[order[k]].Process;
                bool final = Logistics.IsFinalStation(ctx, order[k]);
                for (int j = 0; j < s.Items.Count; j++)
                {
                    var it = s.Items[j];
                    if (it.State == ItemState.Loaded) continue;
                    string next = ProductionOps.NextProcess(ctx.Data, it);
                    if (next == null ? !final || it.Landed : next != process) continue; // 마지막 공정: 완성품 구역에 아직 안 놓인 완성품도 그 공정의 일 (출고 이동)
                    int r = OrderPriority.Rank(s, it.OrderId);
                    if (r == int.MaxValue) r = int.MaxValue - 1; // 순위 목록 밖의 물건 (디버그 자재)
                    if (r < rank) rank = r;
                }
                _stRank[order[k]] = rank;
                _helpDist[order[k]] = WalkTo(ctx, order[k]);
                long rk = rank == int.MaxValue ? 1L << 20 : System.Math.Min(rank, (1 << 20) - 1);
                bool mine = w.Assignment == s.Stations[order[k]].Id;
                long key = ((rk * 16 + (15 - System.Math.Min(k, 15))) * 2 + (mine ? 0 : 1)) * 1000L + System.Math.Min(_helpDist[order[k]], 999);
                int at = k;
                for (; at > 0 && _helpRank[at - 1] > key; at--) { _helpRank[at] = _helpRank[at - 1]; _helpOrder[at] = _helpOrder[at - 1]; }
                _helpRank[at] = key;
                _helpOrder[at] = order[k];
            }
            for (int k = 0; k < n; k++) _helpPos[_helpOrder[k]] = k;
            return _helpOrder;
        }

        /// <summary>
        /// 스테이션 i에서 할 일이 있으면 시작하고 true. 순서: 조립 완료품 옮기기 → 포장 들어 오기 → 공급(자재 싣기·당겨 오기·빈 대차·출고 이동) → 작업.
        /// helping이면 시작한 일을 한 묶음으로 기억한다.
        /// </summary>
        bool Serve(GameState s, StepContext ctx, Worker w, int i, bool helping)
        {
            var st = s.Stations[i];
            var def = ctx.Factory.Stations[i];
            // 2인 물건: 다 만든 것 옮기기, 바닥에 있는 것을 포장대에 올리기
            bool pairOut = PairOutStep(s, ctx, i) != null;
            if (pairOut && TryMoveFinished(s, ctx, w, i)) return true;
            if (TryLoadPack(s, ctx, w, i)) return true;

            // 조립 완료품: 작업대에 있는 사람이 들어 내려놓는 자리로 (자리가 다 차면 들지 않는다)
            if (!pairOut && ctx.Spots.StationDrops[i].Count > 0 && st.Current >= 0 && st.Progress >= 1 && Logistics.FreeDropFor(s, ctx, i) != null)
            {
                if (w.IsWorkingAt(st.Id) && AtSpot(w))
                {
                    TryCarryOut(s, ctx, w, i); // 짝을 기다리면 자리에서 기다린다
                    return true;
                }
                if (FreeSpot(s, ctx, def, w, out var cs))
                {
                    GoTo(s, ctx, w, def.Id, cs, helping);
                    if (helping) BeginHelp(w, i, -1, st.Current);
                    return true;
                }
            }

            // 포장: 내려놓는 자리에서 하나씩 들어 와서 포장 (그 1건이 한 묶음)
            if (Logistics.IsCarryFed(ctx, i) && TryStartCarry(s, ctx, w, i))
            {
                w.Helping = helping;
                return true;
            }

            // 공급 (처리 중인 아이템이 없을 때만)
            if (ServeSupply(s, ctx, w, i, helping)) return true;

            // 작업 (가공 라인은 작업 자리가 둘: 지금 자리 → 첫 자리 → 남은 자리)
            var lanes = ctx.Spots.Lanes[i];
            int at = w.TargetStation == null ? -1 : WorkerOps.StationIndex(ctx.Factory, w.TargetStation);
            if (at >= 0 && at != i && lanes.Contains(at) && WorkAt(s, ctx, w, at, helping)) return true;
            for (int k = 0; k < lanes.Count; k++) if (WorkAt(s, ctx, w, lanes[k], helping)) return true;
            return false;
        }

        /// <summary>스테이션 i가 처리 중인 아이템 없이 비어 있으면 공급 일(자재 싣기·당겨 오기·빈 대차·출고 이동)을 찾아 시작한다.</summary>
        bool ServeSupply(GameState s, StepContext ctx, Worker w, int i, bool helping)
        {
            if (!LaneIdle(s, ctx, i) || LaneUnattended(s, ctx, i, w)) return false;
            var t = Supply(s, ctx, w, i);
            if (t == null) return false;
            int bundleCart = t.Kind == HaulKind.Restock || t.Kind == HaulKind.Gather ? t.CartId : t.Kind == HaulKind.HandCarry ? InputCartId(s, ctx, i) : t.Kind == HaulKind.Fetch ? FetchSourceCart(s, t) : -1;
            StartTask(s, ctx, w, t);
            if (w.Task == null) return false;
            if (helping && bundleCart >= 0) BeginHelp(w, i, bundleCart, -1);
            return true;
        }

        /// <summary>작업 자리 i에서 일할 것이 있고 빈자리가 있으면 가서 일한다.</summary>
        bool WorkAt(GameState s, StepContext ctx, Worker w, int i, bool helping)
        {
            var st = s.Stations[i];
            var def = ctx.Factory.Stations[i];
            bool processing = st.Current >= 0 && st.Progress < 1;
            if (!CanWork(s, ctx, i) || (!processing && helping && InputCount(s, ctx.Spots, i) == 0)) return false;
            if (!FreeSpot(s, ctx, def, w, out var spot)) return false;
            GoTo(s, ctx, w, def.Id, spot, helping);
            if (helping) BeginHelp(w, i, InputCartId(s, ctx, i), -1);
            return true;
        }

        /// <summary>처리 중인데 w 말고는 일하는 사람이 없는 작업 자리가 있는지 (그 물건부터 끝낸다).</summary>
        static bool LaneUnattended(GameState s, StepContext ctx, int i, Worker w)
        {
            foreach (int k in ctx.Spots.Lanes[i])
            {
                var st = s.Stations[k];
                if (st.Current < 0 || st.Progress >= 1 || MachineDown(s, ctx, k)) continue;
                bool manned = false;
                for (int n = 0; n < s.Workers.Count; n++) if (s.Workers[n] != w && s.Workers[n].TargetStation == st.Id && s.Workers[n].Task == null) manned = true;
                if (!manned) return true;
            }
            return false;
        }

        /// <summary>스테이션(가공 라인이면 작업 자리 중 하나라도)이 처리 중인 아이템 없이 비어 있는지.</summary>
        static bool LaneIdle(GameState s, StepContext ctx, int i)
        {
            foreach (int k in ctx.Spots.Lanes[i]) if (s.Stations[k].Current < 0 || s.Stations[k].Progress >= 1) return true;
            return false;
        }

        /// <summary>스테이션 i의 담당 중 지금 쉬고 있거나 도크 일 중이라 곧 직접 할 직원이 있는지 (돕는 사람이 양보한다). dockToo가 false면 도크 일 중인 담당은 빼고 본다.</summary>
        static bool OwnerFree(GameState s, StepContext ctx, int i, Worker except, bool dockToo)
        {
            string id = s.Stations[ctx.Spots.MainOf[i]].Id;
            for (int k = 0; k < s.Workers.Count; k++)
            {
                var o = s.Workers[k];
                if (o == except || o.Assignment != id) continue;
                if (o.Task == null && o.RestSeconds < ctx.Data.Balance.Logistics.OwnerYieldSeconds && o.HelpIndex < 0 && o.State != WorkerState.Working && o.TargetStation == null) return true;
                // 도크 일(하역·상차) 중인 담당은 곧 돌아온다: 멀리서 와서 대신하지 않는다 (M1.7R2, 하역 직후 가공 담당이 노는 문제)
                if (dockToo && o.Task != null && (o.Task.Kind == HaulKind.Unload || o.Task.Kind == HaulKind.TruckLoad || o.Task.TruckId >= 0)) return true;
            }
            return false;
        }

        static int InputCartId(GameState s, StepContext ctx, int i)
        {
            var inSpot = ctx.Spots.StationIn[i];
            var c = inSpot == null ? null : s.CartAt(inSpot.Id);
            return c == null ? -1 : c.Id;
        }

        /// <summary>당겨 오기가 가져올 찬 대차 ID (앞 공정 완료 자리의 대차).</summary>
        static int FetchSourceCart(GameState s, HaulTask t)
        {
            if (t.CartId >= 0) return t.CartId;
            var c = t.SourceSpot == null ? null : s.CartAt(t.SourceSpot);
            return c == null ? -1 : c.Id;
        }

        /// <summary>도우러 간 곳과 한 묶음(대차 또는 아이템)을 기억한다.</summary>
        static void BeginHelp(Worker w, int i, int cartId, int itemId)
        {
            w.HelpIndex = i;
            w.HelpCartId = cartId;
            w.HelpItem = itemId;
            w.Helping = true;
        }

        static void EndHelp(Worker w)
        {
            w.HelpIndex = -1;
            w.HelpCartId = -1;
            w.HelpItem = -1;
            w.Helping = false;
        }

        /// <summary>
        /// 도우러 간 곳의 한 묶음을 이어 간다. 조립·포장은 처리하기 시작한 1건이 끝날 때까지(조립은 완료품을 내려놓을 때까지),
        /// 그 밖에는 맡은 투입 대차가 빌 때까지. 스테이션이 막혀 할 수 있는 일이 없거나 자리가 없으면 끝낸다.
        /// </summary>
        bool ContinueHelp(GameState s, StepContext ctx, Worker w)
        {
            int i = w.HelpIndex;
            var st = s.Stations[i];
            var def = ctx.Factory.Stations[i];
            if (PairOutStep(s, ctx, i) != null) return false;
            if (w.HelpItem < 0 && st.Current >= 0 && w.IsWorkingAt(st.Id)) w.HelpItem = st.Current;
            bool oneItem = ctx.Spots.StationDrops[i].Count > 0 || Logistics.IsCarryFed(ctx, i);
            if (oneItem && w.HelpItem >= 0)
            {
                if (st.Current != w.HelpItem) return false; // 그 1건을 끝냈다
                if (st.Progress >= 1)
                {
                    if (ctx.Spots.StationDrops[i].Count == 0 || Logistics.FreeDropFor(s, ctx, i) == null) return false;
                    if (w.IsWorkingAt(st.Id) && AtSpot(w)) { TryCarryOut(s, ctx, w, i); return true; }
                }
                if (FreeSpot(s, ctx, def, w, out var sp1)) { GoTo(s, ctx, w, def.Id, sp1, true); return true; }
                return false;
            }
            if (st.Current >= 0 && st.Progress < 1 && w.IsWorkingAt(st.Id)) return true;
            bool cartLeft;
            if (oneItem) cartLeft = true; // 아직 1건을 시작하지 않았다
            else
            {
                var inSpot = ctx.Spots.StationIn[i];
                var c = inSpot == null ? null : s.CartAt(inSpot.Id);
                cartLeft = c != null && c.Id == w.HelpCartId && !c.IsEmpty;
            }
            if (!cartLeft || !CanWork(s, ctx, i)) return false;
            if (!FreeSpot(s, ctx, def, w, out var spot)) return false;
            GoTo(s, ctx, w, def.Id, spot, true);
            return true;
        }

        /// <summary>
        /// 스테이션 i의 공급 일: 투입 대차가 비면 가공은 자재 싣기, 엣지·조립은 당겨 올 것이 있을 때 당겨 오기.
        /// 앞 공정 완료 자리에 대차가 없으면 남는 빈 대차를 가져다 놓는다. 포장은 완료 대차가 차거나 쉴 때 출고 이동.
        /// </summary>
        HaulTask Supply(GameState s, StepContext ctx, Worker w, int i)
        {
            var inSpot = ctx.Spots.StationIn[i];
            int up = Logistics.Upstream(ctx, i);
            if (inSpot != null)
            {
                var c = s.CartAt(inSpot.Id);
                if (c == null && up < 0 && Logistics.FindParkedFull(s, ctx, i) == null)
                {
                    // 첫 공정 투입 대차가 없다 (플레이어가 옮김 등): 미리 실은 대차, 없으면 남는 빈 대차를 가져다 놓는다
                    var fill = Logistics.FindStagedSwap(s, ctx, i) ?? Logistics.FindSpareEmptyFor(s, ctx, w, inSpot);
                    if (fill != null) { fill.StationIndex = i; return fill; }
                }
                if (c == null || c.IsEmpty)
                {
                    var left = Logistics.FindParkedFull(s, ctx, i);
                    if (left != null) return left;
                    // 다음 공정에 일할 사람이 없으면, 완료 대차를 다 채운 뒤에는 자재를 더 싣기 전에 한 번에 옮긴다
                    int down = Logistics.Downstream(ctx, i);
                    if (down >= 0 && OutCart(s, ctx, i) is Cart oc && oc.Closed && !Logistics.Staffed(s, down, w) && s.Multitask && !MachineDown(s, ctx, down) && c != null)
                    {
                        var move = FindHandCarry(s, ctx, w, down) ?? Logistics.FindFetchNow(s, ctx, down, w);
                        if (move != null) return move;
                    }
                    // 첫 공정: 미리 실은 대차 → 손으로 → 가장 가까운 빈 대차에 실어 대기 칸에 (M2R) → 그런 대차가 없을 때만 투입 대차를 끌고 가서 싣기
                    var t = up < 0 ? (Logistics.FindStagedSwap(s, ctx, i) ?? FindHandCarry(s, ctx, w, i) ?? Logistics.FindPrestage(s, ctx, w) ?? (Logistics.HasSpareEmptyCart(s, ctx) ? null : Logistics.FindRestock(s, ctx, i))) : FindHandCarry(s, ctx, w, i) ?? Logistics.FindFetchNow(s, ctx, i, w);
                    if (t != null) return t;
                }
            }
            if (up >= 0)
                foreach (int lane in ctx.Spots.Lanes[up])
                {
                    var t = Logistics.FindSpareEmptyFor(s, ctx, w, ctx.Spots.StationOut[lane]);
                    if (t != null) { t.StationIndex = i; return t; } // 앞 공정 완료 자리를 채우는 것도 이 공정을 위한 공급
                }
            var stock = Logistics.FindStock(s, ctx, i);
            if (stock != null) return stock;
            var outSpot = ctx.Spots.StationOut[i];
            if (outSpot != null && Logistics.IsFinalStation(ctx, i))
            {
                var t = Logistics.FindParkedFull(s, ctx, i) ?? Logistics.FindOutboundFixed(s, ctx, outSpot.Id) ?? Logistics.FindTidy(s, ctx);
                if (t != null) return t;
                // 완료 대차가 비었으면 남는 빈 대차를 가져다 놓는다 (자기 대차가 출고에서 돌아오는 중이면 기다린다)
                if (s.CartAt(outSpot.Id) == null && !OwnCartOut(s, outSpot.Id)) return Logistics.FindSpareEmptyFor(s, ctx, w, outSpot);
            }
            else if (outSpot != null && Logistics.NeedsOutputCart(s, ctx, i) && !Logistics.AwaitingSwapReturn(s, outSpot.Id)) return Logistics.FindSpareEmptyFor(s, ctx, w, outSpot);
            return null;
        }

        static Cart OutCart(GameState s, StepContext ctx, int i) => ctx.Spots.StationOut[i] == null ? null : s.CartAt(ctx.Spots.StationOut[i].Id);

        /// <summary>완료 자리 spotId의 대차를 출고로 옮기는(또는 비우고 돌아오는) 일이 진행 중인지.</summary>
        static bool OwnCartOut(GameState s, string spotId)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.SourceSpot == spotId && (t.Kind == HaulKind.MoveToOutbound || t.Kind == HaulKind.ReturnEmpty)) return true;
            }
            return false;
        }

        /// <summary>
        /// 조립 완료품 들어 옮기기를 시작한다: 빈 내려놓는 자리가 있어야 한다. 큰 가구는 작업대에 함께 있는 사람과 둘이 든다.
        /// 혼자면 pairWaitTimeout까지 짝을 기다리고(공장에 다른 직원이 있을 때), 그 뒤에는 혼자 든다.
        /// 둘이 들 때는 두 사람 가운데(작업대)에서 물건 칸 하나 기준으로 내려놓는 자리 칸까지 간다 (그림은 양옆 반 칸).
        /// </summary>
        bool TryCarryOut(GameState s, StepContext ctx, Worker w, int own)
        {
            var st = s.Stations[own];
            var drop = Logistics.FreeDropFor(s, ctx, own);
            if (drop == null || !w.IsWorkingAt(st.Id) || !AtSpot(w)) return false;
            var item = s.Item(st.Current);
            if (NeedsPair(s, ctx, item.ProductId, HandlingStep.DropAssembled)) return false; // 2인 단계는 TryMoveFinished
            Worker partner = null;
            st.PairWait = 0;
            st.Current = -1;
            st.Progress = 0;
            st.Blocked = null;
            item.State = ItemState.Carried;
            item.Location = "worker." + w.Id;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemProcessed(st.Id, item.Id));
            var home = w.TargetSpot;
            w.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.CarryOut, StationIndex = own, ItemId = item.Id, TargetSpot = drop.Id, Phase = HaulPhase.CarryOutWalk, PartnerId = partner?.Id ?? -1 };
            w.TargetStation = null;
            w.CommitItem = -1;
            if (partner != null)
            {
                partner.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.CarryOut, StationIndex = own, ItemId = item.Id, TargetSpot = drop.Id, Phase = HaulPhase.PairFollow, PartnerId = w.Id };
                partner.TargetStation = null;
                partner.CommitItem = -1;
                partner.HasTargetSpot = false;
                partner.ClearPath();
                // 물건 칸: 두 사람 사이 (작업대를 사이에 두고 마주 보면 그 가운데 칸)
                var a = w.Tile;
                var b = partner.Tile;
                var mid = (a.X + b.X) % 2 == 0 && (a.Y + b.Y) % 2 == 0 ? new GridPos((a.X + b.X) / 2, (a.Y + b.Y) / 2) : a;
                w.X = mid.X;
                w.Y = mid.Y;
                PathTo(ctx, w, drop.Pos);
                SyncFollower(s, partner);
            }
            else CarryTo(s, ctx, w, drop.Pos, home);
            return true;
        }

        /// <summary>혼자 들고 내려놓는 자리(또는 집을 칸) 옆으로 간다: (지금 → 옆 칸) + (옆 칸 → 다음 목적지)가 가장 짧은 칸.</summary>
        void CarryTo(GameState s, StepContext ctx, Worker w, GridPos target, GridPos next)
        {
            PathTo(ctx, w, Logistics.GrabTile(s, ctx, w.Tile, target, next));
        }

        /// <summary>들고 온 조립 완료품을 내려놓는다. 자리가 그새 찼으면 다른 빈 자리로, 없으면 들고 기다린다.</summary>
        void RunCarryOut(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            if (!Arrived(w)) return;
            var sp = ctx.Spots.Get(t.TargetSpot);
            bool pair = t.PartnerId >= 0;
            Face(w, sp.Pos);
            var slot = s.Drop(sp.Id);
            var it0 = s.Item(t.ItemId);
            if (slot.Items.Count >= System.Math.Max(1, ctx.Data.Product(it0.ProductId).AssembledStackCap) || (!slot.IsEmpty && s.Item(slot.Items[0]).ProductId != it0.ProductId))
            {
                t.TargetSpot = null;
                var alt = Logistics.FreeDropFor(s, ctx, t.StationIndex, it0.ProductId);
                if (alt == null) { t.TargetSpot = sp.Id; w.State = WorkerState.Handling; return; }
                t.TargetSpot = alt.Id;
                if (pair) PathTo(ctx, w, alt.Pos);
                else CarryTo(s, ctx, w, alt.Pos, alt.Pos);
                return;
            }
            if (OtherWorkerOn(s, w, sp.Pos)) { w.State = WorkerState.Handling; return; } // 지나가는 사람이 비킬 때까지 든 채 기다린다
            var it = s.Item(t.ItemId);
            slot.Items.Add(it.Id);
            it.State = ItemState.OnDropSpot;
            it.Location = sp.Id;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemPlaced(it.Id, sp.Id));
            FinishTask(s, w);
        }

        /// <summary>
        /// 당겨 오기 대기 (FetchWait): 대기 칸에 세운 빈 대차 옆에서 앞 공정 완료 대차를 지켜본다. 맞바꿀 때가 되면 찬 대차를 예약하고 맞바꾸러 간다.
        /// 앞 공정이 더 만들 것이 없고 완료 대차도 비었으면 빈 대차를 끌고 자기 투입 자리로 돌아간다.
        /// </summary>
        void RunFetchWait(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            // 가공 라인: 기다리던 자리보다 다른 자리의 대차가 먼저 맞바꿀 때가 되면 그쪽으로
            int wait = ctx.Spots.Get(t.SourceSpot).StationIndex;
            if (wait >= 0 && Logistics.FetchReady(s, ctx, t) == null)
            {
                string other = ctx.Spots.StationOut[Logistics.SourceLane(s, ctx, ctx.Spots.MainOf[wait])].Id;
                if (other != t.SourceSpot && Logistics.FetchReady(s, ctx, new HaulTask { SourceSpot = other }) != null) t.SourceSpot = other;
            }
            var srcPos = ctx.Spots.Get(t.SourceSpot).Pos;
            var e = s.Cart(t.SwapCartId);
            if (e == null || !e.Parked || !e.ParkPos.Equals(t.ReturnPark) || e.HaulerId >= 0) { CancelTask(s, w); return; }
            // 할 수 있는 일이 생겼으면 기다림을 그만둔다 (세운 빈 대차는 남는 빈 대차로 나중에 가져간다)
            t.Remaining -= ctx.Dt;
            if (t.Remaining <= 0)
            {
                t.Remaining = ctx.Data.Workers.DecisionInterval;
                if (Logistics.FetchReady(s, ctx, t) == null && HasWork(s, ctx, w)) { CancelTask(s, w); return; }
            }
            if (Arrived(w))
            {
                // 기다리는 칸에 다른 대차가 들어오려 하거나 남이 일할 자리면 비켜 준다
                if (CartWants(s, w, w.Tile) || Logistics.IsOperatorTile(ctx, w.Tile)) { w.State = WorkerState.Walking; StepAside(s, ctx, w, true); }
                if (Arrived(w)) { Face(w, srcPos); w.State = WorkerState.Idle; }
            }
            var c = Logistics.FetchReady(s, ctx, t);
            // 기다리는 동안 대차 옮기기 지시가 있으면 기다림을 그만두고 간다
            if (c == null && s.CartOrders.Count > 0 && Logistics.FindCartOrder(s, ctx) != null) { CancelTask(s, w); TryCartOrder(s, ctx, w); return; }
            if (c != null)
            {
                t.Wait = false;
                if (Logistics.LotSplit(s, ctx, c))
                {
                    // 묶음이 두 완료 대차에 나뉘어 있다: 세워 둔 빈 대차를 끌고 다니며 모아 싣는다
                    t.Kind = HaulKind.Gather;
                    t.CartId = t.SwapCartId;
                    t.SwapCartId = -1;
                    t.SourceSpot = null;
                    t.HasReturnPark = false;
                    t.Phase = HaulPhase.GoToFirst;
                    GrabWalk(s, ctx, w, e.ParkPos, srcPos);
                    return;
                }
                t.CartId = c.Id;
                c.ReservedBy = t.Id;
                if (BeginSwapPlan(s, ctx, w, t)) return;
                t.Phase = HaulPhase.FetchGoToFull;
                GrabWalk(s, ctx, w, srcPos, ctx.Spots.Get(t.TargetSpot).Pos);
                return;
            }
            int up = ctx.Spots.Get(t.SourceSpot).StationIndex;
            if (up >= 0 && Logistics.OutCount(s, ctx, up) == 0 && !Logistics.HasMore(s, ctx, up))
            {
                // 더 올 것이 없다: 세운 빈 대차를 다시 끌고 투입 자리로 돌아간다
                t.Wait = false;
                t.CartId = t.SwapCartId;
                t.SwapCartId = -1;
                t.ParkPos = t.ReturnPark;
                t.HasPark = true;
                t.HasReturnPark = false;
                t.Phase = HaulPhase.GoToParked;
                GrabWalk(s, ctx, w, t.ParkPos, ctx.Spots.Get(t.TargetSpot).Pos);
            }
        }
    }
}
