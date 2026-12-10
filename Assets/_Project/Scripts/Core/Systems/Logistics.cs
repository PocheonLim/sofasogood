using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 운반 일 후보 계산·예약·교착 방지 (docs/specs/M1R-logistics.md 2.3·2.6·2.8·5장).
    /// 후보는 직원이 판단할 때 그 자리에서 계산하고, 잡힌 일만 Worker.Task에 저장한다.
    /// </summary>
    public static partial class Logistics
    {
        /// <summary>겸업 운반 점수: 출고 이동 (포장이 완료 대차 때문에 막힘).</summary>
        public const int ScoreOutboundBlocked = 40;
        /// <summary>겸업 운반 점수: 빈 대차 반납.</summary>
        public const int ScoreReturnEmpty = 35;
        /// <summary>겸업 운반 점수: 당겨 오기 (투입이 비어 놀고 있음). 서 있는 작업자 한 명마다 ScorePullPerWorker를 더한다.</summary>
        public const int ScorePullIdle = 30;
        /// <summary>당겨 오기 점수에 더하는 작업자 한 명당 값.</summary>
        public const int ScorePullPerWorker = 5;
        /// <summary>겸업 운반 점수: 출고 이동 (막히지는 않았지만 옮길 만큼 쌓임).</summary>
        public const int ScoreOutbound = 25;
        /// <summary>겸업 운반 점수: 미리 당겨 오기 (마지막 아이템 처리 중).</summary>
        public const int ScorePullPrefetch = 20;
        /// <summary>겸업 운반 점수: 포장대로 조립품 들어 옮기기 (포장 작업자가 와 있음).</summary>
        public const int ScoreCarry = 15;
        /// <summary>겸업 운반 점수: 대차째 둔 것 정리.</summary>
        public const int ScoreTidy = 5;
        /// <summary>겸업 운반 점수: 자재 싣기.</summary>
        public const int ScoreLoadMaterial = 10;
        /// <summary>물류 담당: 자재 적재 자리에 빈 대차 놓기.</summary>
        public const int ScorePlaceMaterialCart = 18;
        /// <summary>물류 담당: 자재 싣기 (물류 담당에게는 주된 일이라 생산 직원보다 높다).</summary>
        public const int ScoreLogisticsLoad = 15;

        // ───────────── 자리·예약 ─────────────

        /// <summary>어떤 직원의 운반 일이 spotId를 목표로 예약했는지.</summary>
        public static bool SpotTargeted(GameState s, string spotId)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && (t.TargetSpot == spotId || t.ReturnSpot == spotId)) return true;
            }
            return false;
        }

        // ───────────── 바닥 칸·옆 칸 (M1.6R: 인접 칸 상호작용, 교체 순서) ─────────────

        static readonly int[] DX = { 1, -1, 0, 0 };
        static readonly int[] DY = { 0, 0, 1, -1 };

        /// <summary>두 칸이 상하좌우로 붙어 있는지.</summary>
        public static bool Adjacent(GridPos a, GridPos b) => System.Math.Abs(a.X - b.X) + System.Math.Abs(a.Y - b.Y) == 1;

        /// <summary>어느 스테이션의 작업자 자리인지.</summary>
        public static bool IsOperatorTile(StepContext ctx, GridPos p)
        {
            foreach (var st in ctx.Factory.Stations)
                foreach (var op in st.OperatorSpots) if (op.Equals(p)) return true;
            return false;
        }

        static bool IsWorkSpot(GridPos[] spots, GridPos p)
        {
            if (spots == null) return false;
            foreach (var q in spots) if (q.Equals(p)) return true;
            return false;
        }

        /// <summary>물건이 놓여 있거나 사람이 일하는 칸인지 (옆 칸을 고를 때 피한다).</summary>
        static bool TileBusy(GameState s, StepContext ctx, GridPos p)
        {
            if (s.CartParkedAt(p) != null || IsOperatorTile(ctx, p)) return true;
            var sp = ctx.Spots.At(p);
            if (sp == null) return false;
            switch (sp.Kind)
            {
                case SpotKind.Pallet: return s.PalletAt(sp.Id) != null;
                case SpotKind.Drop: return s.Drop(sp.Id).ItemId >= 0;
                default: return s.CartAt(sp.Id) != null || s.FloorAt(sp.Id) != null;
            }
        }

        /// <summary>
        /// target과 상하좌우로 붙은, 걸을 수 있는 칸 중 직원이 서서 일할 칸. 물건·작업자 자리가 아닌 칸을 먼저, 그다음 from에서 가까운 칸.
        /// 붙은 칸이 모두 막혔으면 target.
        /// </summary>
        public static GridPos Approach(GameState s, StepContext ctx, GridPos from, GridPos target)
        {
            var best = target;
            int bestCost = int.MaxValue;
            for (int d = 0; d < 4; d++)
            {
                var n = new GridPos(target.X + DX[d], target.Y + DY[d]);
                if (!ctx.Map.IsWalkable(n)) continue;
                // 빈 대차 자리·출고 칸 같은 물건 자리는 서는 칸으로 덜 고른다 (곧 대차가 놓이면 길을 막는다)
                int cost = System.Math.Abs(from.X - n.X) + System.Math.Abs(from.Y - n.Y) + (TileBusy(s, ctx, n) ? 100 : 0) + (ctx.Spots.At(n) != null ? 50 : 0);
                if (cost < bestCost) { bestCost = cost; best = n; }
            }
            return best;
        }

        /// <summary>대차를 잠시 세울 수 있는 바닥 칸인지: 걸을 수 있고, 자리·작업자 자리·하역/출고 작업 칸이 아니고, 세운 대차·예약이 없다.</summary>
        public static bool IsFreeFloor(GameState s, StepContext ctx, GridPos p)
        {
            if (!ctx.Map.IsWalkable(p) || ctx.Spots.At(p) != null || IsOperatorTile(ctx, p)) return false;
            var f = ctx.Factory;
            if (IsWorkSpot(f.MaterialIn.WorkSpots, p) || IsWorkSpot(f.Outbound.WorkSpots, p) || (f.DockOut != null && IsWorkSpot(f.DockOut.WorkSpots, p))) return false;
            if (s.CartParkedAt(p) != null) return false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                var t = o.Task;
                if (t != null && ((t.HasPark && t.ParkPos.Equals(p)) || (t.HasReturnPark && t.ReturnPark.Equals(p)))) return false;
                // 사람이 서 있거나 가려는 칸에는 세우지 않는다 (M1.9R: 세운 대차는 걷기 불가 칸)
                if (o.Tile.Equals(p) || (o.HasTargetSpot && o.TargetSpot.Equals(p))) return false;
            }
            // 세워도 모든 작업 자리 사이 길이 남아야 한다
            return KeyTilesConnected(s, ctx, p);
        }

        /// <summary>
        /// 교체 때 찬 대차를 세울 칸 (M1R 2.3): 투입 자리의 상하좌우 → 대각선 → (대체) 투입 자리에서 가장 가까운 빈 바닥 칸.
        /// 빈 바닥 칸이 하나도 없으면 null (끈 채 기다린다).
        /// </summary>
        public static GridPos? ParkTileNear(GameState s, StepContext ctx, GridPos target)
        {
            for (int d = 0; d < 4; d++)
            {
                var n = new GridPos(target.X + DX[d], target.Y + DY[d]);
                if (IsFreeFloor(s, ctx, n)) return n;
            }
            for (int dx = -1; dx <= 1; dx += 2)
                for (int dy = -1; dy <= 1; dy += 2)
                {
                    var n = new GridPos(target.X + dx, target.Y + dy);
                    if (IsFreeFloor(s, ctx, n)) return n;
                }
            var map = ctx.Map;
            for (int r = 2; r <= map.Width + map.Height; r++)
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                    {
                        if (System.Math.Abs(x - target.X) + System.Math.Abs(y - target.Y) != r) continue;
                        var n = new GridPos(x, y);
                        if (IsFreeFloor(s, ctx, n)) return n;
                    }
            return null;
        }

        /// <summary>대차가 지금 서 있는 칸 (자리 또는 세운 칸). 끌려가는 중이면 null.</summary>
        public static GridPos? CartPos(StepContext ctx, Cart c)
        {
            if (c.HaulerId >= 0) return null;
            if (c.Parked) return c.ParkPos;
            var sp = ctx.Spots.Get(c.SpotId);
            return sp?.Pos;
        }

        /// <summary>대차가 운반 일이 기대한 곳에 그대로 있는지 (spotId가 null이면 세워 둔 대차).</summary>
        public static bool CartIsAt(Cart c, string spotId) => c != null && c.HaulerId < 0 && (spotId != null ? c.SpotId == spotId : c.Parked);

        /// <summary>대차를 바닥 칸에 세운다.</summary>
        public static void ParkCart(GameState s, StepContext ctx, Cart c, GridPos p)
        {
            SetCartTile(ctx, c, false);
            c.SpotId = null;
            c.HaulerId = -1;
            c.Parked = true;
            c.ParkPos = p;
            SetCartTile(ctx, c, true);
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new CartDetached(c.Id, null));
        }

        /// <summary>
        /// w가 스테이션 index로 당겨 오기(공정 사이)를 해도 되는지 (M1.8R): 그 스테이션 담당은 언제나.
        /// 물류 담당은 보조로, 그 스테이션 담당이 지금 당겨 올 수 없을 때(없음, 다른 운반 중, 다른 곳을 돕는 중, 아이템 처리 중).
        /// 다른 생산 직원은 그 스테이션에 담당이 없을 때만 (겸업으로 그 공정을 맡은 경우).
        /// </summary>
        public static bool MayFetch(GameState s, Worker w, int index)
        {
            string id = s.Stations[index].Id;
            if (w.Assignment == id) return true;
            bool assigned = false, assignedFree = false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o.Assignment != id) continue;
                assigned = true;
                // 지금 바로 당겨 올 수 있는 담당: 운반 일이 없고, 자기 스테이션에서 아이템을 처리하는 중이 아님 (처리 중이면 끝낼 때까지 못 떠난다)
                bool processing = o.IsWorkingAt(id) && s.Stations[index].Current >= 0;
                if (o.Task == null && !processing && (o.TargetStation == null || o.TargetStation == id)) assignedFree = true;
            }
            if (w.Assignment == Worker.LogisticsAssignment) return !assignedFree;
            return !assigned;
        }

        /// <summary>물류 담당이 한 명이라도 있는지.</summary>
        public static bool HasLogisticsWorker(GameState s)
        {
            for (int i = 0; i < s.Workers.Count; i++) if (s.Workers[i].Assignment == Worker.LogisticsAssignment) return true;
            return false;
        }

        /// <summary>
        /// w가 물류 일(자재 싣기, 자재 대차 배달)을 해도 되는지 (M1.7R 물류 담당):
        /// 물류 담당 본인이거나, 물류 담당이 없거나, 물류 담당이 모두 바쁘고(운반 일을 잡고 있음) 자재를 받는 공정이 굶고 있을 때.
        /// </summary>
        public static bool MayDoMaterial(GameState s, StepContext ctx, Worker w)
        {
            if (w == null || w.Assignment == Worker.LogisticsAssignment || !HasLogisticsWorker(s)) return true;
            if (FreeLogisticsWorker(s)) return false;
            return MaterialStationStarved(s, ctx);
        }

        /// <summary>자재를 처음 받는 공정(경로 첫 공정)의 스테이션이 일감 없이 서 있고 투입으로 오는 운반도 없는지.</summary>
        public static bool MaterialStationStarved(GameState s, StepContext ctx)
        {
            string first = ctx.Data.Processes.Count > 0 ? ctx.Data.Processes[0].Id : null;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var st = s.Stations[i];
                if (st.Process != first) continue;
                var inSpot = ctx.Spots.StationIn[i];
                if (inSpot == null) continue;
                if (st.Current >= 0 || SpotTargeted(s, inSpot.Id)) continue;
                var c = s.CartAt(inSpot.Id);
                if (c == null || c.IsEmpty) return true;
            }
            return false;
        }

        /// <summary>일이 없는 물류 담당이 있는지.</summary>
        public static bool FreeLogisticsWorker(GameState s)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o.Assignment == Worker.LogisticsAssignment && o.Task == null) return true;
            }
            return false;
        }

        /// <summary>
        /// w가 이 대차를 배달할 수 있는지 (M1R 2.3 운반 연속성): 채운 직원이 있으면 그 직원만. 채운 직원이 없으면(-1·없는 직원) mineOnly가 아닐 때 누구나.
        /// </summary>
        public static bool CanDeliver(GameState s, Worker w, Cart c, bool mineOnly)
        {
            if (w == null) return !mineOnly;
            bool claimed = c.FilledBy >= 0 && s.Worker(c.FilledBy) != null;
            if (claimed) return c.FilledBy == w.Id;
            return !mineOnly;
        }

        /// <summary>대차를 놓을 수 있는 빈 자리인지 (대차 없음, 예약 없음).</summary>
        public static bool SpotFree(GameState s, string spotId) => s.CartAt(spotId) == null && s.FloorAt(spotId) == null && !SpotTargeted(s, spotId);

        /// <summary>운반 일을 잡는다: ID를 매기고 대차를 예약하고 직원의 스테이션 자리를 비운다.</summary>
        public static void Claim(GameState s, Worker w, HaulTask t)
        {
            t.Id = s.NextTaskId++;
            t.Phase = t.Kind == HaulKind.LoadMaterial ? HaulPhase.GoToLoad : t.Kind == HaulKind.Carry ? HaulPhase.GoToPick
                : t.Kind == HaulKind.Fetch && t.SwapCartId >= 0 ? HaulPhase.FetchGoToEmpty : HaulPhase.GoToFirst;
            if (t.Kind != HaulKind.LoadMaterial) Reserve(s, t.CartId, t.Id);
            Reserve(s, t.SwapCartId, t.Id);
            w.Task = t;
            w.TargetStation = null;
            w.Helping = false;
        }

        static void Reserve(GameState s, int cartId, int taskId)
        {
            var c = cartId >= 0 ? s.Cart(cartId) : null;
            if (c != null) c.ReservedBy = taskId;
        }

        /// <summary>운반 일을 놓는다 (예약 해제). 대차를 끄는 중이면 부르지 않는다.</summary>
        public static void Release(GameState s, Worker w)
        {
            var t = w.Task;
            if (t == null) return;
            Unreserve(s, t.CartId, t.Id);
            Unreserve(s, t.SwapCartId, t.Id);
            w.Task = null;
        }

        /// <summary>교체용 대차 예약을 풀고 교체 없이 진행하게 한다.</summary>
        public static void DropSwap(GameState s, HaulTask t)
        {
            Unreserve(s, t.SwapCartId, t.Id);
            t.SwapCartId = -1;
        }

        static void Unreserve(GameState s, int cartId, int taskId)
        {
            var c = cartId >= 0 ? s.Cart(cartId) : null;
            if (c != null && c.ReservedBy == taskId) c.ReservedBy = -1;
        }

        /// <summary>대차를 자리에서 떼어 직원에게 붙인다.</summary>
        public static void Attach(GameState s, StepContext ctx, Cart c, Worker w)
        {
            SetCartTile(ctx, c, false);
            c.SpotId = null;
            c.Parked = false;
            c.HaulerId = w.Id;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new CartAttached(c.Id, w.Id));
        }

        /// <summary>끌던 대차를 자리에 놓는다.</summary>
        public static void Detach(GameState s, StepContext ctx, Cart c, string spotId)
        {
            SetCartTile(ctx, c, false);
            c.SpotId = spotId;
            c.Parked = false;
            c.HaulerId = -1;
            SetCartTile(ctx, c, true);
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new CartDetached(c.Id, spotId));
        }

        /// <summary>운반 일이 처음 다룰 물건의 칸 (자재 싣기는 서는 칸). 직원은 그 옆 칸에 선다.</summary>
        public static GridPos FirstPos(GameState s, StepContext ctx, HaulTask t)
        {
            if (t.Kind == HaulKind.LoadMaterial) return LoadPos(ctx);
            if (t.Kind == HaulKind.Fetch && t.SwapCartId >= 0) return ctx.Spots.Get(t.TargetSpot).Pos; // 자기 빈 투입 대차부터
            if (t.SourceSpot != null) return ctx.Spots.Get(t.SourceSpot).Pos;
            var c = s.Cart(t.CartId);
            return c != null && c.Parked ? c.ParkPos : default;
        }

        /// <summary>운반 일을 시작할 때 걸어갈 칸: 자재 싣기는 싣는 자리, 그 밖에는 첫 물건의 옆 칸.</summary>
        public static GridPos StartPos(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var p = FirstPos(s, ctx, t);
            return t.Kind == HaulKind.LoadMaterial ? p : Approach(s, ctx, w.Tile, p);
        }

        /// <summary>자재 싣기 자리.</summary>
        public static GridPos LoadPos(StepContext ctx)
        {
            var ws = ctx.Factory.MaterialIn.WorkSpots;
            return ws != null && ws.Length > 0 ? ws[0] : ctx.Spots.MaterialCart.Pos;
        }

        // ───────────── 들고 옮기기 (M1.5R.5) ─────────────

        /// <summary>2인 운반 판단 결과.</summary>
        public enum PairResult { No, Wait, Started }

        /// <summary>투입이 내려놓는 자리(손으로 들어 옴)인 스테이션인지 (포장).</summary>
        public static bool IsCarryFed(StepContext ctx, int index) => ctx.Spots.InputFrom[index] >= 0;

        /// <summary>index 스테이션의 내려놓는 자리에서 받아 가는 스테이션. 없으면 -1.</summary>
        public static int CarryTarget(StepContext ctx, int index)
        {
            var from = ctx.Spots.InputFrom;
            for (int k = 0; k < from.Length; k++) if (from[k] == index) return k;
            return -1;
        }

        /// <summary>그 스테이션으로 들고 가는(올려서 포장 중인 것 포함) 일이 있는지. 포장대 하나에 한 건만 잡는다.</summary>
        public static bool CarryHeadingTo(GameState s, int index)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.IsCarry && t.StationIndex == index) return true;
            }
            return false;
        }

        /// <summary>
        /// 들어 오기 일: 포장대가 비어 있고 들고 오는 사람이 없으면 내려놓는 자리에서 픽업일이 빠른 조립품 하나를 들어 온다.
        /// </summary>
        public static HaulTask FindCarry(GameState s, StepContext ctx, int index)
        {
            int from = ctx.Spots.InputFrom[index];
            if (from < 0 || s.Stations[index].Current >= 0 || CarryHeadingTo(s, index)) return null;
            Spot best = null;
            Item bi = null;
            foreach (var sp in ctx.Spots.StationDrops[from])
            {
                int id = s.Drop(sp.Id).ItemId;
                if (id < 0) continue;
                var it = s.Item(id);
                if (bi == null || it.PickupDay < bi.PickupDay || (it.PickupDay == bi.PickupDay && it.Id < bi.Id)) { best = sp; bi = it; }
            }
            if (best == null) return null;
            if (ProductionOps.OutputBlock(s, ctx.Spots, index, bi) != null) return null; // 포장 완료 대차가 받을 수 없으면 먼저 배달한다
            return new HaulTask { Kind = HaulKind.Carry, StationIndex = index, ItemId = bi.Id, SourceSpot = best.Id };
        }

        /// <summary>
        /// 조립 완료 직후 2인 운반 판단 (M1R 2.5): 큰 가구, 받는 스테이션 담당 없음, 그 작업대가 비었고 들고 오는 사람 없음,
        /// 조립 자리에 작업 중인 직원 2명 → 둘이 들고 출발. 한 명뿐이고 짝(그 공정 담당)이 다른 일 중이면 pairWaitTimeout까지 기다린다.
        /// </summary>
        public static PairResult TryPairCarry(GameState s, StepContext ctx, int index, Item item)
        {
            int to = CarryTarget(ctx, index);
            if (to < 0 || ctx.Data.Product(item.ProductId).Size != "large") return PairResult.No;
            var toDef = ctx.Factory.Stations[to];
            for (int i = 0; i < s.Workers.Count; i++) if (s.Workers[i].Assignment == toDef.Id) return PairResult.No;
            if (s.Stations[to].Current >= 0 || CarryHeadingTo(s, to)) return PairResult.No;
            var st = s.Stations[index];
            Worker a = null, b = null;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                if (!w.IsWorkingAt(st.Id)) continue;
                if (a == null) a = w;
                else if (b == null) b = w;
            }
            if (b != null)
            {
                StartPair(s, ctx, to, item, a, b);
                return PairResult.Started;
            }
            if (a != null && st.PairWait < ctx.Data.Balance.Logistics.PairWaitTimeout - 1e-9)
            {
                for (int i = 0; i < s.Workers.Count; i++)
                {
                    var o = s.Workers[i];
                    if (o != a && o.Assignment == st.Id && !o.IsWorkingAt(st.Id))
                    {
                        st.PairWait += ctx.Dt;
                        return PairResult.Wait;
                    }
                }
            }
            return PairResult.No;
        }

        static void StartPair(GameState s, StepContext ctx, int to, Item item, Worker leader, Worker follower)
        {
            var ops = ctx.Factory.Stations[to].OperatorSpots;
            item.State = ItemState.Carried;
            item.Location = "worker." + leader.Id;
            leader.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.PairCarry, StationIndex = to, ItemId = item.Id, PartnerId = follower.Id, Phase = HaulPhase.CarryToTable };
            follower.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.PairCarry, StationIndex = to, ItemId = item.Id, PartnerId = leader.Id, Phase = HaulPhase.PairFollow };
            ClearForTask(leader);
            ClearForTask(follower);
            leader.TargetSpot = ops[0];
            leader.HasTargetSpot = true; // 경로는 다음 스텝 WorkerSystem이 만든다
            follower.HasTargetSpot = false;
            follower.X = leader.X; // 시뮬레이션 위치는 리더와 같다 (Prev는 그대로 두어 화면에서 붙어 오게)
            follower.Y = leader.Y;
            ProductionOps.NoteProgress(s);
        }

        static void ClearForTask(Worker w)
        {
            w.TargetStation = null;
            w.Helping = false;
            w.Path.Clear();
        }

        // ───────────── 당겨 오기 ─────────────

        /// <summary>
        /// 앞 공정이 쉬는 중인지 = 당분간 이 대차에 더 쌓이지 않는다: 그 공정을 아직 거쳐야 하는 같은 품목 아이템이
        /// 공장 어디에도 없다 (처리 중·투입·더 앞 공정·파렛트 포함). 자재 적재 자리는 그 품목의 파렛트 자재가 없을 때.
        /// </summary>
        public static bool IsResting(GameState s, StepContext ctx, Spot source, Cart c)
        {
            if (source.Kind == SpotKind.MaterialCart)
            {
                foreach (var p in s.Pallets) if (p.ProductId == c.ProductId && p.Items.Count > 0) return false;
                return true;
            }
            if (source.StationIndex < 0) return true;
            return CountHeadingTo(s, ctx, s.Stations[source.StationIndex].Process, c.ProductId) == 0;
        }

        /// <summary>
        /// 아직 process 공정을 거쳐야 하는 아이템 수 (productId가 null이면 모든 품목). 처리 중인 것은 진행이 1 미만일 때만 센다.
        /// </summary>
        public static int CountHeadingTo(GameState s, StepContext ctx, string process, string productId)
        {
            int n = 0;
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (productId != null && it.ProductId != productId) continue;
                if (it.State == ItemState.Loaded) continue;
                var route = ctx.Data.Product(it.ProductId).Route;
                for (int k = it.StepIndex; k < route.Length; k++)
                    if (route[k].Process == process) { n++; break; }
            }
            return n;
        }

        /// <summary>스테이션 index로 앞으로 더 올 아이템이 있는지 (투입·처리 중인 것은 빼고).</summary>
        public static bool MoreComing(GameState s, StepContext ctx, int index)
        {
            var st = s.Stations[index];
            int here = WorkerSystem.InputCount(s, ctx.Spots, index) + (st.Current >= 0 && st.Progress < 1 ? 1 : 0);
            return CountHeadingTo(s, ctx, st.Process, null) > here;
        }

        /// <summary>앞 공정 완료 자리에서 이 스테이션이 당겨 올 대차의 아이템 수 (투입 대차를 비워야 올 수 있는 것).</summary>
        public static int WaitingUpstream(GameState s, StepContext ctx, int index)
        {
            if (ctx.Spots.StationIn[index] == null) return 0;
            var c = FindPullSource(s, ctx, s.Stations[index].Process, out _);
            return c == null ? 0 : c.Items.Count;
        }

        /// <summary>당겨 갈 수 있는 대차인지: 닫힘, 적재율 ≥ pullMinLoad, 또는 비어 있지 않고 앞 공정이 쉬는 중.</summary>
        public static bool IsPullable(GameState s, StepContext ctx, Spot source, Cart c)
        {
            if (c.IsEmpty) return false;
            if (c.Closed) return true;
            if (ProductionOps.Load(s, ctx.Data, c) >= ctx.Data.Balance.Logistics.PullMinLoad - 1e-9) return true;
            return IsResting(s, ctx, source, c);
        }

        /// <summary>
        /// process 공정으로 당겨 올 대차를 찾는다: 완료 자리·자재 적재 자리에서, 다음 공정이 process이고 예약되지 않았고 당길 수 있는 것.
        /// 여럿이면 가장 빠른 픽업일, 같으면 자리 순서. 없으면 null.
        /// </summary>
        public static Cart FindPullSource(GameState s, StepContext ctx, string process, out Spot spot, Worker w = null, bool mineOnly = false)
        {
            spot = null;
            Cart best = null;
            double bestDay = 0;
            var all = ctx.Spots.All;
            for (int i = 0; i < all.Count; i++)
            {
                var sp = all[i];
                if (sp.Kind != SpotKind.StationOut && sp.Kind != SpotKind.MaterialCart) continue;
                var c = s.CartAt(sp.Id);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                if (w != null && !CanDeliver(s, w, c, mineOnly)) continue;
                var first = s.Item(c.Items[ProductionOps.PickEarliest(s, c.Items)]);
                if (ProductionOps.NextProcess(ctx.Data, first) != process) continue;
                if (!IsPullable(s, ctx, sp, c)) continue;
                if (best == null || first.PickupDay < bestDay)
                {
                    best = c;
                    bestDay = first.PickupDay;
                    spot = sp;
                }
            }
            return best;
        }

        /// <summary>
        /// 스테이션 index로 배달하는 일. 투입 대차가 비었거나 없고(예약 없음) 배달할 대차가 있어야 한다.
        /// w가 주어지면 w가 배달할 수 있는 대차만 (CanDeliver). 빈 투입 대차가 있으면 교체 순서. 없으면 null.
        /// </summary>
        public static HaulTask FindPull(GameState s, StepContext ctx, int index, Worker w = null, bool mineOnly = false)
        {
            var inSpot = ctx.Spots.StationIn[index];
            if (inSpot == null || SpotTargeted(s, inSpot.Id)) return null;
            var inCart = s.CartAt(inSpot.Id);
            if (inCart != null && (!inCart.IsEmpty || inCart.ReservedBy >= 0)) return null;
            var src = FindPullSource(s, ctx, s.Stations[index].Process, out var srcSpot, w, mineOnly);
            if (src == null) return null;
            // 공정 사이는 다음 공정이 당겨 온다 (M1.8R): 자기 빈 투입 대차를 끌고 가서 앞 공정 완료 자리에서 맞바꾼다
            if (srcSpot.Kind == SpotKind.StationOut)
            {
                if (mineOnly || (w != null && !MayFetch(s, w, index))) return null;
                return new HaulTask { Kind = HaulKind.Fetch, StationIndex = index, CartId = src.Id, SwapCartId = inCart != null ? inCart.Id : -1, SourceSpot = srcSpot.Id, TargetSpot = inSpot.Id };
            }
            // 자재 대차 배달은 물류 일: 남이 채운(또는 채운 사람 없는) 자재 대차는 물류 담당 우선 (자기가 채운 것은 자기가 배달)
            if (ctx.Spots.MaterialCart != null && srcSpot.Id == ctx.Spots.MaterialCart.Id && w != null && src.FilledBy != w.Id && !MayDoMaterial(s, ctx, w)) return null;
            return new HaulTask
            {
                Kind = HaulKind.Pull,
                StationIndex = index,
                CartId = src.Id,
                SwapCartId = inCart != null ? inCart.Id : -1,
                SourceSpot = srcSpot.Id,
                TargetSpot = inSpot.Id,
            };
        }

        /// <summary>
        /// 미리 세워 두기 (물류 담당, 자재 대차): 투입 대차에 남은 아이템이 prestageMaxItems 이하이고 그 공정으로 갈 찬 자재 대차가 있으면,
        /// 찬 대차를 투입 옆 칸에 세우고 투입 대차가 비는 즉시 교체하는 일. 없으면 null.
        /// </summary>
        public static HaulTask FindPrestage(GameState s, StepContext ctx, int index, Worker w)
        {
            var inSpot = ctx.Spots.StationIn[index];
            var m = ctx.Spots.MaterialCart;
            if (inSpot == null || m == null || SpotTargeted(s, inSpot.Id)) return null;
            var inCart = s.CartAt(inSpot.Id);
            if (inCart == null || inCart.IsEmpty || inCart.ReservedBy >= 0) return null;
            if (inCart.Items.Count > ctx.Data.Balance.Logistics.PrestageMaxItems) return null;
            var src = FindPullSource(s, ctx, s.Stations[index].Process, out var srcSpot, w, false);
            if (src == null || srcSpot.Id != m.Id) return null;
            return new HaulTask
            {
                Kind = HaulKind.Pull,
                StationIndex = index,
                CartId = src.Id,
                SwapCartId = inCart.Id,
                SourceSpot = srcSpot.Id,
                TargetSpot = inSpot.Id,
                Prestage = true,
            };
        }

        /// <summary>w가 채운 대차(mineOnly) 또는 배달할 수 있는 대차 중 픽업일이 가장 빠른 배달 일. 없으면 null.</summary>
        public static HaulTask FindDeliver(GameState s, StepContext ctx, Worker w, bool mineOnly)
        {
            HaulTask best = null;
            double bestDay = 0;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var t = FindPull(s, ctx, i, w, mineOnly);
                if (t == null) continue;
                var c = s.Cart(t.CartId);
                double day = s.Item(c.Items[ProductionOps.PickEarliest(s, c.Items)]).PickupDay;
                if (best == null || day < bestDay) { best = t; bestDay = day; }
            }
            return best;
        }

        // ───────────── 자재 싣기 ─────────────

        /// <summary>
        /// 자재 싣기 일: 자재 적재 자리에 대차가 있고(당기러 오는 사람 없음), 닫히지 않았고, 실을 수 있는 파렛트 자재가 있고,
        /// 다른 사람이 싣고 있지 않을 때. 없으면 null.
        /// </summary>
        public static HaulTask FindLoadMaterial(GameState s, StepContext ctx)
        {
            var spot = ctx.Spots.MaterialCart;
            if (spot == null) return null;
            var c = s.CartAt(spot.Id);
            if (c == null || c.Closed || c.ReservedBy >= 0) return null;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Kind == HaulKind.LoadMaterial) return null;
            }
            if (PickPalletItem(s, c, out _, out _) < 0) return null;
            if (!c.IsEmpty && c.Items.Count >= ProductionOps.Capacity(s, ctx.Data, c)) return null;
            return new HaulTask { Kind = HaulKind.LoadMaterial, CartId = c.Id, SourceSpot = spot.Id };
        }

        /// <summary>
        /// 대차에 실을 파렛트 자재: 대차 품목이 있으면 그 품목 파렛트, 비었으면 모든 파렛트에서 픽업일이 가장 빠른 것(같으면 ID 작은 것).
        /// 없으면 -1.
        /// </summary>
        static int PickPalletItem(GameState s, Cart c, out Pallet pallet, out int index)
        {
            pallet = null;
            index = -1;
            Item best = null;
            foreach (var p in s.Pallets)
            {
                if (c.ProductId != null && p.ProductId != c.ProductId) continue;
                for (int k = 0; k < p.Items.Count; k++)
                {
                    var it = s.Item(p.Items[k]);
                    if (best == null || it.PickupDay < best.PickupDay || (it.PickupDay == best.PickupDay && it.Id < best.Id))
                    {
                        best = it;
                        pallet = p;
                        index = k;
                    }
                }
            }
            return best == null ? -1 : best.Id;
        }

        /// <summary>싣기를 계속할 수 있는지: 대차가 자리에 있고 닫히지 않았고 실을 파렛트 자재가 있다.</summary>
        public static bool FindLoadMaterialContinues(GameState s, StepContext ctx, Cart c)
        {
            var spot = ctx.Spots.MaterialCart;
            if (c == null || spot == null || c.SpotId != spot.Id || c.Closed) return false;
            if (PickPalletItem(s, c, out _, out _) < 0) { CloseMaterialCartIfDone(s, ctx); return false; }
            return true;
        }

        /// <summary>파렛트 자재 하나를 자재 적재 대차에 싣는다. 실을 수 없으면(대차가 없거나 닫힘·가득·자재 없음) false.</summary>
        public static bool LoadMaterialUnit(GameState s, StepContext ctx, int cartId, int workerId = -1)
        {
            var c = s.Cart(cartId);
            var spot = ctx.Spots.MaterialCart;
            if (c == null || spot == null || c.SpotId != spot.Id || c.Closed) return false;
            int id = PickPalletItem(s, c, out var pallet, out int k);
            if (id < 0)
            {
                CloseMaterialCartIfDone(s, ctx);
                return false;
            }
            var it = s.Item(id);
            if (ProductionOps.CanLoad(s, ctx.Data, c, it) != null) return false;
            pallet.Items.RemoveAt(k);
            if (pallet.Items.Count == 0) s.Pallets.Remove(pallet);
            ProductionOps.LoadOnto(s, ctx.Data, c, it);
            c.FilledBy = workerId;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemPlaced(it.Id, it.Location));
            return true;
        }

        /// <summary>자재 적재 대차 품목의 파렛트가 다 떨어졌는데 다른 품목 파렛트가 남아 있으면 대차를 닫는다.</summary>
        public static void CloseMaterialCartIfDone(GameState s, StepContext ctx)
        {
            var spot = ctx.Spots.MaterialCart;
            var c = spot == null ? null : s.CartAt(spot.Id);
            if (c == null || c.IsEmpty || c.Closed) return;
            bool same = false, other = false;
            foreach (var p in s.Pallets)
            {
                if (p.Items.Count == 0) continue;
                if (p.ProductId == c.ProductId) same = true;
                else other = true;
            }
            if (!same && other) c.Closed = true;
        }

        // ───────────── 출고 이동 ─────────────

        /// <summary>
        /// 출고 이동 일: 완성품을 실은 완료 대차가 당길 만하고(닫힘·적재율·쉬는 중) 출고 영역에 빈 칸이 있을 때.
        /// blocked는 그 스테이션이 완료 대차 때문에 막혔는지 (겸업 점수용). 없으면 null.
        /// </summary>
        public static HaulTask FindMoveToOutbound(GameState s, StepContext ctx, out bool blocked, Worker w = null, bool mineOnly = false)
        {
            blocked = false;
            var spots = ctx.Spots;
            for (int i = 0; i < spots.StationOut.Length; i++)
            {
                var sp = spots.StationOut[i];
                if (sp == null) continue;
                var c = s.CartAt(sp.Id);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                if (w != null && !CanMoveOut(s, w, c, mineOnly, s.Stations[i].Blocked)) continue;
                if (!ProductionOps.IsFinished(ctx.Data, s.Item(c.Items[0]))) continue;
                if (!IsPullable(s, ctx, sp, c)) continue;
                var target = FreeOutbound(s, ctx);
                Cart swap = null;
                if (target == null)
                {
                    // 빈 칸이 없어도 출고 칸에 세워 둔 빈 대차가 있으면 맞바꾼다: 빈 대차를 끌고 와 완료 자리에 두고 찬 대차를 그 칸으로
                    target = OutboundWithEmptyCart(s, ctx, out swap);
                    if (target == null) return null;
                }
                string b = s.Stations[i].Blocked;
                blocked = b == StationBlock.OutputFull || b == StationBlock.OutputClosed;
                return new HaulTask { Kind = HaulKind.MoveToOutbound, StationIndex = i, CartId = c.Id, SwapCartId = swap?.Id ?? -1, SourceSpot = sp.Id, TargetSpot = target.Id };
            }
            return null;
        }

        /// <summary>
        /// 완성품 대차를 출고로 옮길 수 있는 직원: 채운 직원(일 없는 물류 담당이 없을 때), 물류 담당, 채운 직원이 없으면 누구나.
        /// 물류 담당은 포장 담당의 운반을 덜어 주는 역할이라 운반 연속성의 예외다.
        /// </summary>
        static bool CanMoveOut(GameState s, Worker w, Cart c, bool mineOnly, string blocked)
        {
            if (w.Assignment == Worker.LogisticsAssignment) return !mineOnly;
            if (HasLogisticsWorker(s))
            {
                // 물류 담당이 있으면 출고 이동은 물류 담당 일. 생산 직원은 물류 담당이 모두 바쁘고 이 대차 때문에 공정이 막혔을 때만 대신한다.
                if (FreeLogisticsWorker(s)) return false;
                if (blocked != StationBlock.OutputFull && blocked != StationBlock.OutputClosed) return false;
            }
            bool claimed = c.FilledBy >= 0 && s.Worker(c.FilledBy) != null;
            if (mineOnly) return claimed && c.FilledBy == w.Id;
            return !claimed || c.FilledBy == w.Id;
        }

        /// <summary>예약되지 않은 빈 대차가 서 있는 출고 칸 (맞바꾸기용). 없으면 null.</summary>
        public static Spot OutboundWithEmptyCart(GameState s, StepContext ctx, out Cart cart)
        {
            foreach (var sp in ctx.Spots.Outbound)
            {
                var c = s.CartAt(sp.Id);
                if (c != null && c.IsEmpty && c.ReservedBy < 0 && !SpotTargeted(s, sp.Id)) { cart = c; return sp; }
            }
            cart = null;
            return null;
        }

        /// <summary>출고 영역의 첫 빈 칸. 없으면 null.</summary>
        public static Spot FreeOutbound(GameState s, StepContext ctx)
        {
            foreach (var sp in ctx.Spots.Outbound) if (SpotFree(s, sp.Id)) return sp;
            return null;
        }

        // ───────────── 바닥 더미 (M1.5R.6) ─────────────

        /// <summary>
        /// 포장품 하나를 내릴 출고 칸: 같은 품목의 덜 찬 더미(그 칸에 대차 없음) → 빈 칸(대차·더미·예약 없음). 없으면 null.
        /// </summary>
        public static Spot StackSpotFor(GameState s, StepContext ctx, string productId)
        {
            int cap = ctx.Data.Product(productId).FloorStackCap;
            foreach (var sp in ctx.Spots.Outbound)
            {
                var f = s.FloorAt(sp.Id);
                if (f != null && f.ProductId == productId && f.Items.Count < cap && s.CartAt(sp.Id) == null) return sp;
            }
            foreach (var sp in ctx.Spots.Outbound) if (SpotFree(s, sp.Id)) return sp;
            return null;
        }

        /// <summary>대차에서 픽업일이 빠른 포장품 하나를 그 칸의 바닥 더미에 내린다 (없으면 더미를 만든다).</summary>
        public static void StackOne(GameState s, Cart c, Spot sp)
        {
            int k = ProductionOps.PickEarliest(s, c.Items);
            int id = c.Items[k];
            c.Items.RemoveAt(k);
            var it = s.Item(id);
            var f = s.FloorAt(sp.Id);
            if (f == null)
            {
                f = new FloorStack { SpotId = sp.Id, ProductId = it.ProductId };
                s.FloorStacks.Add(f);
            }
            f.Items.Add(id);
            it.State = ItemState.OnFloor;
            it.Location = sp.Id;
            c.ResetIfEmpty();
            ProductionOps.NoteProgress(s);
        }

        /// <summary>대차째 둔 것 정리: 출고 칸에 세워 둔 포장품 대차가 있고 바닥에 내릴 자리가 생겼으면 그 대차로 가서 내린다.</summary>
        public static HaulTask FindTidy(GameState s, StepContext ctx)
        {
            foreach (var sp in ctx.Spots.Outbound)
            {
                var c = s.CartAt(sp.Id);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                var first = s.Item(c.Items[0]);
                if (!ProductionOps.IsFinished(ctx.Data, first)) continue;
                if (StackSpotFor(s, ctx, first.ProductId) == null) continue;
                return new HaulTask { Kind = HaulKind.Tidy, CartId = c.Id, SourceSpot = sp.Id, TargetSpot = sp.Id };
            }
            return null;
        }

        // ───────────── 빈 대차 반납 ─────────────

        /// <summary>
        /// 그 자리에서 찬 대차를 가져간 교체 운반이 아직 빈 대차를 치우기 전인지 (곧 그 빈 대차를 이 자리로 가져온다).
        /// 다른 직원이 같은 자리로 빈 대차를 멀리서 끌고 오지 않게 한다.
        /// </summary>
        public static bool AwaitingSwapReturn(GameState s, string spotId)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t == null || t.SwapCartId < 0 || t.SourceSpot != spotId) continue;
                switch (t.Phase)
                {
                    case HaulPhase.AttachFirst:
                    case HaulPhase.WaitPark:
                    case HaulPhase.HaulToPark:
                    case HaulPhase.Park:
                    case HaulPhase.GoToEmpty:
                    case HaulPhase.AttachEmpty:
                        return true;
                }
            }
            return false;
        }

        /// <summary>완료 대차가 없어 지금 일을 못 하는(또는 곧 못 할) 스테이션인지: 대차 없음으로 막혔거나 투입·처리 중 아이템이 있다.</summary>
        public static bool NeedsOutputCart(GameState s, StepContext ctx, int index)
        {
            var o = ctx.Spots.StationOut[index];
            if (o == null) return false;
            var o2 = ctx.Spots.StationOut2[index];
            // 완료 자리 2칸이면 받을 수 있는(닫히지 않은) 대차가 하나라도 있으면 필요 없다
            if (o2 != null)
            {
                if (ProductionOps.OutputCart(s, ctx.Spots, index, null) != null) return false;
                if (s.CartAt(o.Id) != null && s.CartAt(o2.Id) != null) return false;
            }
            else if (s.CartAt(o.Id) != null) return false;
            var st = s.Stations[index];
            return st.Blocked == StationBlock.NoOutputCart || st.Current >= 0 || WorkerSystem.InputCount(s, ctx.Spots, index) > 0;
        }

        /// <summary>
        /// 대차가 필요한 자리: 대차가 없어 일을 못 하는 스테이션의 완료 자리 → 그 밖의 대차 없는 완료 자리 (각각 아래 공정부터).
        /// 모든 완료 자리에 대차가 있거나 오는 중이면 자재 적재 자리. 없으면 null.
        /// </summary>
        public static Spot ReturnTarget(GameState s, StepContext ctx)
        {
            var outs = ctx.Spots.StationOut;
            var outs2 = ctx.Spots.StationOut2;
            for (int i = outs.Length - 1; i >= 0; i--)
                if (outs[i] != null && NeedsOutputCart(s, ctx, i))
                {
                    if (SpotFree(s, outs[i].Id) && !AwaitingSwapReturn(s, outs[i].Id)) return outs[i];
                    if (outs2[i] != null && SpotFree(s, outs2[i].Id) && !AwaitingSwapReturn(s, outs2[i].Id)) return outs2[i];
                }
            for (int i = outs.Length - 1; i >= 0; i--)
            {
                if (outs[i] != null && SpotFree(s, outs[i].Id) && !AwaitingSwapReturn(s, outs[i].Id)) return outs[i];
                if (outs2[i] != null && SpotFree(s, outs2[i].Id) && !AwaitingSwapReturn(s, outs2[i].Id)) return outs2[i];
            }
            var m = ctx.Spots.MaterialCart;
            return m != null && SpotFree(s, m.Id) ? m : null;
        }

        /// <summary>
        /// 교체 때 치운 빈 대차를 둘 반납 자리 (from = 직원 칸): 대차가 없어 일을 못 하는 완료 자리(가까운 곳) → 그 찬 대차를 가져온 자리
        /// (채우던 완료 자리·자재 적재 자리, 곧 다시 쓴다) → 대차 없는 다른 완료 자리(가까운 곳) → ReturnTarget. 없으면 null.
        /// </summary>
        public static Spot SwapReturnTarget(GameState s, StepContext ctx, GridPos from, string sourceSpot)
        {
            var outs = ctx.Spots.StationOut;
            var src = sourceSpot != null ? ctx.Spots.Get(sourceSpot) : null;
            // 가져온 자리가 대차를 기다리면 그곳이 먼저 (다른 직원은 이 자리에 빈 대차를 가져오지 않는다: AwaitingSwapReturn)
            if (src != null && SpotFree(s, src.Id) && src.Kind == SpotKind.StationOut && NeedsOutputCart(s, ctx, src.StationIndex)) return src;
            Spot best = null;
            int bestD = int.MaxValue;
            for (int pass = 0; pass < 2 && best == null; pass++)
            {
                if (pass == 1 && src != null && SpotFree(s, src.Id)) return src;
                for (int i = 0; i < outs.Length; i++)
                {
                    var o = outs[i];
                    if (o == null || !SpotFree(s, o.Id) || (pass == 0 && !NeedsOutputCart(s, ctx, i))) continue;
                    int d = System.Math.Abs(o.Pos.X - from.X) + System.Math.Abs(o.Pos.Y - from.Y);
                    if (d < bestD) { bestD = d; best = o; }
                }
            }
            return best ?? ReturnTarget(s, ctx);
        }

        /// <summary>
        /// 빈 대차 반납 일. 빈 대차 고르는 순서: 출고 영역 → 당분간 당길 게 없는 투입 자리 → 파렛트가 없을 때 자재 적재 자리.
        /// 같은 순서 안에서는 직원에게 가까운 것. 없으면 null.
        /// </summary>
        public static HaulTask FindReturnEmpty(GameState s, StepContext ctx, Worker w, string forceTarget = null)
        {
            var target = forceTarget != null ? (SpotFree(s, forceTarget) ? ctx.Spots.Get(forceTarget) : null) : ReturnTarget(s, ctx);
            if (target == null) return null;
            Cart pick = null;
            Spot pickSpot = null;
            for (int pass = 0; pass < 3 && pick == null; pass++)
            {
                int bestDist = int.MaxValue;
                var all = ctx.Spots.All;
                for (int i = 0; i < all.Count; i++)
                {
                    var sp = all[i];
                    if (sp == target || !EmptySourceOk(s, ctx, sp, pass)) continue;
                    var c = s.CartAt(sp.Id);
                    if (c == null || !c.IsEmpty || c.ReservedBy >= 0) continue;
                    int d = Dist(w, sp.Pos);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        pick = c;
                        pickSpot = sp;
                    }
                }
                if (pass == 0)
                    foreach (var c in s.Carts)
                    {
                        // 바닥 칸에 세워 둔 빈 대차 (놓을 자리가 없어 세웠던 것)
                        if (!c.Parked || !c.IsEmpty || c.ReservedBy >= 0 || c.HaulerId >= 0) continue;
                        int d = Dist(w, c.ParkPos);
                        if (d < bestDist) { bestDist = d; pick = c; pickSpot = null; }
                    }
            }
            if (pick == null) return null;
            return new HaulTask { Kind = HaulKind.ReturnEmpty, StationIndex = target.StationIndex, CartId = pick.Id, SourceSpot = pickSpot?.Id, TargetSpot = target.Id };
        }

        static bool EmptySourceOk(GameState s, StepContext ctx, Spot sp, int pass)
        {
            switch (pass)
            {
                case 0: return sp.Kind == SpotKind.Outbound;
                case 1:
                    if (sp.Kind != SpotKind.StationIn) return false;
                    return FindPullSource(s, ctx, s.Stations[sp.StationIndex].Process, out _) == null && !SpotTargeted(s, sp.Id);
                default:
                    return sp.Kind == SpotKind.MaterialCart && s.Pallets.Count == 0;
            }
        }

        // ───────────── 교착 방지 (2) ─────────────

        /// <summary>
        /// 끌고 온 대차를 놓을 대체 자리 (목표가 막혔을 때).
        /// 빈 대차: 대차 없는 완료 자리(아래 공정부터) → 출고 영역 빈 칸 → 대차 없는 투입 자리.
        /// 찬 대차: 그 품목 다음 공정의 대차 없는 투입 자리 → 출고 영역 빈 칸 → 원래 있던 자리. 없으면 null.
        /// </summary>
        public static Spot FindAlternative(GameState s, StepContext ctx, Cart c, HaulTask t)
        {
            var spots = ctx.Spots;
            if (c.IsEmpty)
            {
                for (int i = spots.StationOut.Length - 1; i >= 0; i--)
                    if (spots.StationOut[i] != null && SpotFree(s, spots.StationOut[i].Id)) return spots.StationOut[i];
                var ob = FreeOutbound(s, ctx);
                if (ob != null) return ob;
                for (int i = 0; i < spots.StationIn.Length; i++)
                    if (spots.StationIn[i] != null && SpotFree(s, spots.StationIn[i].Id)) return spots.StationIn[i];
                return null;
            }
            string next = ProductionOps.NextProcess(ctx.Data, s.Item(c.Items[0]));
            if (next != null)
                for (int i = 0; i < spots.StationIn.Length; i++)
                    if (spots.StationIn[i] != null && s.Stations[i].Process == next && SpotFree(s, spots.StationIn[i].Id)) return spots.StationIn[i];
            var o = FreeOutbound(s, ctx);
            if (o != null) return o;
            if (t.SourceSpot != null && SpotFree(s, t.SourceSpot)) return spots.Get(t.SourceSpot);
            return null;
        }

        // ───────────── 정체 경고 ─────────────

        /// <summary>
        /// 아직 끝나지 않은 아이템이 있는지. 끝난 것 = 상차됨, 또는 출고 영역 칸에 놓인 대차의 완성품.
        /// </summary>
        public static bool HasUnfinished(GameState s, StepContext ctx)
        {
            int done = 0;
            for (int i = 0; i < s.Items.Count; i++) if (s.Items[i].State == ItemState.Loaded || s.Items[i].State == ItemState.OnFloor) done++;
            foreach (var sp in ctx.Spots.Outbound)
            {
                var c = s.CartAt(sp.Id);
                if (c == null) continue;
                foreach (int id in c.Items) if (ProductionOps.IsFinished(ctx.Data, s.Item(id))) done++;
            }
            return s.Items.Count > done;
        }

        /// <summary>정체 사유를 고른다 (StallReasons).</summary>
        public static string StallReason(GameState s, StepContext ctx)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && (t.Phase == HaulPhase.WaitPlace || t.Phase == HaulPhase.WaitPark)) return StallReasons.NoFreeSpot;
            }
            var spots = ctx.Spots;
            for (int i = 0; i < spots.StationOut.Length; i++)
            {
                var sp = spots.StationOut[i];
                var c = sp == null ? null : s.CartAt(sp.Id);
                if (c == null || c.IsEmpty || !ProductionOps.IsFinished(ctx.Data, s.Item(c.Items[0]))) continue;
                if (FreeOutbound(s, ctx) == null && OutboundWithEmptyCart(s, ctx, out _) == null) return StallReasons.OutboundFull;
            }
            bool needCart = false;
            for (int i = 0; i < spots.StationOut.Length; i++)
                if (spots.StationOut[i] != null && s.CartAt(spots.StationOut[i].Id) == null) needCart = true;
            if (needCart)
            {
                bool anyEmpty = false;
                foreach (var c in s.Carts) if (c.IsEmpty) anyEmpty = true;
                if (!anyEmpty) return StallReasons.NoEmptyCart;
            }
            return StallReasons.Unknown;
        }

        static int Dist(Worker w, GridPos p)
        {
            var t = w.Tile;
            return System.Math.Abs(t.X - p.X) + System.Math.Abs(t.Y - p.Y);
        }

        /// <summary>직원 칸에서 일의 첫 칸까지 맨해튼 거리 (같은 점수 동점 처리).</summary>
        public static int Distance(GameState s, StepContext ctx, Worker w, HaulTask t) => Dist(w, FirstPos(s, ctx, t));
    }
}
