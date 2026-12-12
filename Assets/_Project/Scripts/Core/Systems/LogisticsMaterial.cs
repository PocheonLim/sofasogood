using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 자재 싣기·미리 싣기·내려놓는 자리 쌓기 (M1 침대 공장, SPEC 7.3).
    /// 자재 → 대차 싣기는 정해진 대차 자리 없이, 직원이 파렛트와 끄는 대차 양쪽에 붙어 있으면(대각선 포함) 한다.
    /// 남는 빈 대차는 바닥에 그대로 두고 (옮기는 것은 플레이어 지시), 미리 실은 대차는 가공기 근처 대기 칸(stageCells)에 세운다.
    /// </summary>
    public static partial class Logistics
    {
        // ───────────── 내려놓는 자리 (조립 완료품 쌓기) ─────────────

        /// <summary>내려놓는 자리에 product를 하나 더 놓을 수 있는지: 같은 품목이고 쌓인 수 + 그 자리로 들고 오는 수 &lt; assembledStackCap.</summary>
        public static bool DropAccepts(GameState s, StepContext ctx, Spot sp, string product)
        {
            var slot = s.Drop(sp.Id);
            if (slot == null) return false;
            if (!slot.IsEmpty && product != null && s.Item(slot.Items[0]).ProductId != product) return false;
            int cap = product != null ? ctx.Data.Product(product).AssembledStackCap : 1;
            int coming = 0;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t == null) continue;
                if (t.Kind == HaulKind.CarryOut && t.TargetSpot == sp.Id && t.Phase != HaulPhase.PairFollow) coming++;
                else if (t.Kind == HaulKind.Lift && t.Leader && t.Phase == HaulPhase.LiftCarry && t.StackSpot == sp.Id) coming++;
            }
            return slot.Items.Count + coming < System.Math.Max(1, cap);
        }

        /// <summary>
        /// 조립 완료품을 내려놓을 자리 (자리 순서: 조립대에 가까운 칸부터). product가 null이면 그 스테이션의 처리 중 아이템 품목. 없으면 null.
        /// </summary>
        public static Spot FreeDropFor(GameState s, StepContext ctx, int index, string product = null)
        {
            if (product == null)
            {
                int cur = s.Stations[index].Current;
                if (cur >= 0) product = s.Item(cur).ProductId;
            }
            foreach (var sp in ctx.Spots.StationDrops[index])
                if (DropAccepts(s, ctx, sp, product)) return sp;
            return null;
        }

        /// <summary>내려놓는 자리들에 쌓인 아이템 중 픽업일이 가장 빠른 것(같으면 ID 작은 것). 그 자리를 spot으로. 없으면 null.</summary>
        public static Item EarliestOnDrops(GameState s, StepContext ctx, int index, out Spot spot)
        {
            spot = null;
            Item best = null;
            foreach (var sp in ctx.Spots.StationDrops[index])
            {
                var slot = s.Drop(sp.Id);
                foreach (int id in slot.Items)
                {
                    var it = s.Item(id);
                    if (OrderPriority.Before(s, it, best)) { best = it; spot = sp; }
                }
            }
            return best;
        }

        /// <summary>내려놓는 자리에서 아이템을 뺀다.</summary>
        public static void TakeFromDrop(GameState s, string spotId, int itemId) => s.Drop(spotId)?.Items.Remove(itemId);

        // ───────────── 자재 싣기 ─────────────

        /// <summary>두 칸이 8방향으로 붙어 있는지 (대각선 포함).</summary>
        public static bool Touching(GridPos a, GridPos b) => (a.X != b.X || a.Y != b.Y) && System.Math.Abs(a.X - b.X) <= 1 && System.Math.Abs(a.Y - b.Y) <= 1;

        /// <summary>
        /// 대차에 실을 파렛트 자재 (서 있는 칸 stand와 8방향으로 붙은 파렛트만): 대차에 실린 것과 같은 묶음, 비었으면 파렛트 전체에서 가장 먼저 처리할 묶음 중 가장 먼저 할 것. 없으면 -1.
        /// </summary>
        static int PickPalletItem(GameState s, StepContext ctx, Cart c, GridPos stand, out Pallet pallet, out int index)
        {
            pallet = null;
            index = -1;
            Item best = null;
            var lead = LoadLead(s, c);
            if (lead == null) return -1;
            foreach (var p in s.Pallets)
            {
                if (p.ProductId != lead.ProductId) continue;
                var sp = ctx.Spots.Get(p.SpotId);
                if (sp == null || !Touching(stand, sp.Pos)) continue;
                for (int k = 0; k < p.Items.Count; k++)
                {
                    var it = s.Item(p.Items[k]);
                    if (ProductionOps.SameLot(s, it, lead) && OrderPriority.Before(s, it, best)) { best = it; pallet = p; index = k; }
                }
            }
            return best == null ? -1 : best.Id;
        }

        /// <summary>파렛트 자재 중 픽업일이 가장 빠른 것의 품목 (같으면 ID 작은 것). 없으면 null. 빈 대차는 이 품목부터 싣는다.</summary>
        public static string EarliestPalletProduct(GameState s) => EarliestPalletItem(s)?.ProductId;

        /// <summary>대차 c에 실을 자재의 묶음을 나타내는 아이템: 실린 것이 있으면 그것, 비었으면 파렛트에서 가장 먼저 처리할 것. 없으면 null.</summary>
        public static Item LoadLead(GameState s, Cart c) => c != null && !c.IsEmpty ? s.Item(c.Items[0]) : EarliestPalletItem(s);

        /// <summary>파렛트 자재 중 가장 먼저 처리할 것. 없으면 null.</summary>
        public static Item EarliestPalletItem(GameState s)
        {
            Item best = null;
            foreach (var p in s.Pallets)
                foreach (int id in p.Items)
                {
                    var it = s.Item(id);
                    if (OrderPriority.Before(s, it, best)) best = it;
                }
            return best;
        }

        static bool HoldsLot(GameState s, Pallet p, Item lead)
        {
            for (int i = 0; i < p.Items.Count; i++) if (ProductionOps.SameLot(s, s.Item(p.Items[i]), lead)) return true;
            return false;
        }

        /// <summary>파렛트에 product(null이면 아무 품목) 자재가 남아 있는지.</summary>
        public static bool AnyPalletItems(GameState s, string product)
        {
            foreach (var p in s.Pallets) if (p.Items.Count > 0 && (product == null || p.ProductId == product)) return true;
            return false;
        }

        /// <summary>
        /// 대차를 끌고 가서 설 칸 (자재 싣기): 걸을 수 있고, product(null이면 아무 품목) 자재가 있는 파렛트와 8방향으로 붙은 칸.
        /// (지금 → 칸) + (칸 → next)가 가장 짧은 칸. 작업자 자리·물건 자리는 덜 고른다. 없으면 null.
        /// </summary>
        public static GridPos? LoadStandTile(GameState s, StepContext ctx, GridPos from, string product, GridPos next, Item lead = null)
        {
            var map = ctx.Map;
            int n = map.Width * map.Height;
            if (_distA.Length < n) { _distA = new int[n]; _distB = new int[n]; }
            DistanceMap(map, from, _distA);
            DistanceMap(map, next, _distB);
            GridPos? best = null;
            long bestCost = long.MaxValue;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var p = new GridPos(x, y);
                    if (!map.IsWalkable(p) && !p.Equals(from)) continue;
                    bool touch = false;
                    foreach (var pl in s.Pallets)
                    {
                        if (pl.Items.Count == 0 || (product != null && pl.ProductId != product) || (lead != null && !HoldsLot(s, pl, lead))) continue;
                        var sp = ctx.Spots.Get(pl.SpotId);
                        if (sp != null && Touching(p, sp.Pos)) { touch = true; break; }
                    }
                    if (!touch) continue;
                    int i = y * map.Width + x;
                    int a = _distA[i], b = _distB[i];
                    if (a == int.MaxValue || b == int.MaxValue) continue;
                    long cost = (long)(a + b) * 1000 + a * 10 + (IsOperatorTile(ctx, p) ? 5 : 0) + (ctx.Spots.At(p) != null ? 3 : 0);
                    // 다른 직원이 이미 가서 싣고 있는 칸은 피한다 (두 사람과 두 대차가 한 칸에 겹치지 않게). 다른 칸이 없으면 쓴다
                    if (ClaimedByOther(s, p, from) || OtherWorkerNear(s, p, from)) cost += 1L << 40;
                    if (IsWorkSpot(ctx.Factory.MaterialIn.WorkSpots, p) && UnloadingMore(s, product)) cost += 1L << 39; // 하역할 사람이 설 칸은 비워 둔다
                    if (cost < bestCost) { bestCost = cost; best = p; }
                }
            return best;
        }

        /// <summary>
        /// 끄는 대차(직원 w 바로 뒤)에 파렛트 자재 하나를 싣는다. 직원 칸과 8방향으로 붙은 파렛트에서만, 대차는 직원과 붙어 있어야 한다.
        /// 실을 수 없으면(가득·자재 없음·품목 다름) false.
        /// </summary>
        public static bool LoadMaterialUnit(GameState s, StepContext ctx, Cart c, Worker w)
        {
            if (c == null || c.Closed || c.HaulerId != w.Id) return false;
            var stand = w.Tile;
            if (!Touching(stand, w.TrailFrom) && !stand.Equals(w.TrailFrom)) return false;
            int id = PickPalletItem(s, ctx, c, stand, out var pallet, out int k);
            if (id < 0) return false;
            var it = s.Item(id);
            if (ProductionOps.CanLoad(s, ctx.Data, c, it) != null) return false;
            pallet.Items.RemoveAt(k);
            if (pallet.Items.Count == 0) s.Pallets.Remove(pallet);
            ProductionOps.LoadOnto(s, ctx.Data, c, it);
            c.FilledBy = w.Id;
            ProductionOps.NoteProgress(s);
            ctx.Events.Emit(new ItemPlaced(it.Id, it.Location));
            return true;
        }

        /// <summary>끄는 대차가 더 실을 수 있는지 (닫히지 않았고, 비었거나 한도 미만).</summary>
        public static bool CartHasRoom(GameState s, StepContext ctx, Cart c) => c != null && !c.Closed && (c.IsEmpty || c.Items.Count < ProductionOps.Capacity(s, ctx.Data, c));

        /// <summary>지금 서 있는 칸에서 이 대차에 더 실을 자재가 있는지.</summary>
        public static bool CanLoadHere(GameState s, StepContext ctx, Cart c, Worker w) => CartHasRoom(s, ctx, c) && PickPalletItem(s, ctx, c, w.Tile, out _, out _) >= 0;

        // ───────────── 가공 투입 공급 ─────────────

        /// <summary>
        /// 가공(첫 공정)의 자재 싣기: 투입 대차가 비어 있고 그 공정으로 갈 파렛트 자재가 있으면, 빈 투입 대차를 끌고 파렛트 옆으로 가서
        /// 싣고 돌아오는 일. 없으면 null.
        /// </summary>
        public static HaulTask FindRestock(GameState s, StepContext ctx, int index)
        {
            var inSpot = ctx.Spots.StationIn[index];
            if (inSpot == null || Upstream(ctx, index) >= 0 || SpotTargeted(s, inSpot.Id)) return null;
            var c = s.CartAt(inSpot.Id);
            if (c == null || !c.IsEmpty || c.ReservedBy >= 0) return null;
            if (!PalletItemsFor(s, ctx, s.Stations[index].Process)) return null;
            return new HaulTask { Kind = HaulKind.Restock, StationIndex = index, CartId = c.Id, SourceSpot = inSpot.Id, TargetSpot = inSpot.Id };
        }

        /// <summary>
        /// 미리 실은 대차를 가공 투입으로 가져오는 일: 대기 칸에 그 공정으로 갈 자재를 실은 대차가 있고 투입 대차가 비었으면,
        /// 교체 순서(찬 대차를 투입 옆에 세움 → 빈 대차를 치움 → 찬 대차를 넣음). 투입 대차가 없으면 찬 대차만 넣는다. 없으면 null.
        /// </summary>
        public static HaulTask FindStagedSwap(GameState s, StepContext ctx, int index)
        {
            var inSpot = ctx.Spots.StationIn[index];
            if (inSpot == null || Upstream(ctx, index) >= 0 || SpotTargeted(s, inSpot.Id)) return null;
            var inCart = s.CartAt(inSpot.Id);
            if (inCart != null && (!inCart.IsEmpty || inCart.ReservedBy >= 0)) return null;
            Cart best = null;
            Spot bestSpot = null;
            Item bestItem = null;
            foreach (var sp in ctx.Spots.Stage)
            {
                var c = s.CartAt(sp.Id);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                var first = s.Item(c.Items[ProductionOps.PickEarliest(s, c.Items)]);
                if (ProductionOps.NextProcess(ctx.Data, first) != s.Stations[index].Process) continue;
                if (best == null || OrderPriority.Before(s, first, bestItem)) { best = c; bestSpot = sp; bestItem = first; }
            }
            if (best == null) return null;
            return new HaulTask { Kind = HaulKind.Pull, StationIndex = index, CartId = best.Id, SwapCartId = inCart?.Id ?? -1, SourceSpot = bestSpot.Id, TargetSpot = inSpot.Id };
        }

        /// <summary>
        /// 바닥에 세워 둔 채 남은 실은 대차(트럭이 와서 내려놓고 간 것 등)를 스테이션 index의 투입 자리로, 완성품이면(마지막 공정) 출고로 가져가는 일. 없으면 null.
        /// </summary>
        public static HaulTask FindParkedFull(GameState s, StepContext ctx, int index)
        {
            var inSpot = ctx.Spots.StationIn[index];
            bool final = IsFinalStation(ctx, index);
            for (int i = 0; i < s.Carts.Count; i++)
            {
                var c = s.Carts[i];
                if (!c.Parked || c.IsEmpty || c.ReservedBy >= 0 || c.HaulerId >= 0 || s.CartOrderFor(c.Id) != null) continue;
                string next = ProductionOps.NextProcess(ctx.Data, s.Item(c.Items[0]));
                if (next == null && final)
                {
                    var o = FreeOutbound(s, ctx, s.Item(c.Items[0]).ProductId);
                    if (o != null) return new HaulTask { Kind = HaulKind.MoveToOutbound, StationIndex = index, CartId = c.Id, TargetSpot = o.Id };
                }
                else if (next == s.Stations[index].Process && inSpot != null && !SpotTargeted(s, inSpot.Id))
                {
                    var here = s.CartAt(inSpot.Id);
                    if (here != null && (!here.IsEmpty || here.ReservedBy >= 0)) continue;
                    return new HaulTask { Kind = HaulKind.Pull, StationIndex = index, CartId = c.Id, SwapCartId = here?.Id ?? -1, TargetSpot = inSpot.Id };
                }
            }
            return null;
        }

        // ───────────── 미리 싣기 ─────────────

        /// <summary>대기 칸에 자재를 실어 세워 둔 대차 수 + 미리 싣는 중인 일 수.</summary>
        public static int StagedCount(GameState s, StepContext ctx)
        {
            int n = 0;
            foreach (var sp in ctx.Spots.Stage)
            {
                var c = s.CartAt(sp.Id);
                if (c != null && !c.IsEmpty) n++;
            }
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t != null && t.Kind == HaulKind.Prestage) n++;
            }
            return n;
        }

        /// <summary>
        /// 자재 싣기 (M2R): 미리 실은 대차가 prestageMaxCarts 미만이고 파렛트에 가공으로 갈 자재가 있으면,
        /// 직원에게 가장 가까운 빈 대차(대기 칸·바닥에 세운 것·완성품 구역, 작업대 투입·완료 자리의 대차는 빼고)를 끌고 가서 싣고 빈 대기 칸에 세우는 일.
        /// 가공기 가운데 칸(투입 자리)의 대차는 일부러 끌고 오지 않는다. 없으면 null.
        /// </summary>
        public static HaulTask FindPrestage(GameState s, StepContext ctx, Worker w)
        {
            if (ctx.Spots.Stage.Count == 0 || StagedCount(s, ctx) >= ctx.Data.Balance.Logistics.PrestageMaxCarts) return null;
            int first = -1;
            for (int i = 0; i < ctx.Factory.Stations.Length && first < 0; i++)
                if (ctx.Spots.StationIn[i] != null && Upstream(ctx, i) < 0) first = i;
            if (first < 0 || !PalletItemsFor(s, ctx, s.Stations[first].Process)) return null;
            // 손으로 나르는 중이거나 손으로 나를 만큼만 남았으면 대차에 미리 싣지 않는다
            for (int i = 0; i < s.Workers.Count; i++)
                if (s.Workers[i].Task != null && s.Workers[i].Task.Kind == HaulKind.HandCarry && s.Workers[i].Task.StationIndex == first) return null;
            if (PalletCount(s, ctx, s.Stations[first].Process) <= ctx.Data.Product(EarliestPalletProduct(s)).HandCarryMaxFor("raw")) return null;
            // 실을 자재가 이미 다른 대차(가공 투입·싣는 중)로 다 갈 예정이면 하지 않는다
            if (PalletCount(s, ctx, s.Stations[first].Process) <= LoadingCapacityPending(s, ctx)) return null;
            Spot freeStage = null;
            foreach (var sp in ctx.Spots.Stage)
                if (SpotFree(s, sp.Id)) { freeStage = sp; break; }
            Cart pick = null;
            Spot pickSpot = null;
            int bestD = int.MaxValue;
            foreach (var c in s.Carts)
            {
                if (!c.IsEmpty || c.ReservedBy >= 0 || c.HaulerId >= 0 || s.CartOrderFor(c.Id) != null) continue;
                Spot sp = c.Parked ? null : ctx.Spots.Get(c.SpotId);
                if (!c.Parked && (sp == null || (sp.Kind != SpotKind.Stage && sp.Kind != SpotKind.Outbound))) continue;
                if (freeStage == null && (sp == null || sp.Kind != SpotKind.Stage)) continue; // 세울 대기 칸이 없으면 대기 칸의 대차만
                int d = Dist(w, c.Parked ? c.ParkPos : sp.Pos);
                if (d < bestD) { pick = c; pickSpot = sp; bestD = d; }
            }
            if (pick == null) return null;
            Spot target = pickSpot != null && pickSpot.Kind == SpotKind.Stage ? pickSpot : freeStage;
            if (target == null) return null;
            return new HaulTask { Kind = HaulKind.Prestage, StationIndex = first, CartId = pick.Id, SourceSpot = pickSpot?.Id, TargetSpot = target.Id };
        }

        /// <summary>자재를 실을 수 있는 빈 대차(대기 칸·바닥에 세운 것·완성품 구역)가 있는지. 없을 때만 가공 투입 대차를 끌고 가서 싣는다 (M2R).</summary>
        public static bool HasSpareEmptyCart(GameState s, StepContext ctx)
        {
            foreach (var c in s.Carts)
            {
                if (!c.IsEmpty || c.ReservedBy >= 0 || c.HaulerId >= 0 || s.CartOrderFor(c.Id) != null) continue;
                if (c.Parked) return true;
                var sp = ctx.Spots.Get(c.SpotId);
                if (sp != null && (sp.Kind == SpotKind.Stage || sp.Kind == SpotKind.Outbound)) return true;
            }
            return false;
        }

        static int PalletCount(GameState s, StepContext ctx, string process)
        {
            int n = 0;
            foreach (var p in s.Pallets)
                if (p.Items.Count > 0 && ProductionOps.NextProcess(ctx.Data, s.Item(p.Items[0])) == process) n += p.Items.Count;
            return n;
        }

        /// <summary>지금 자재를 실으러 가는 중인 대차(자재 싣기·미리 싣기)가 더 실을 수 있는 수.</summary>
        static int LoadingCapacityPending(GameState s, StepContext ctx)
        {
            int n = 0;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var t = s.Workers[i].Task;
                if (t == null || (t.Kind != HaulKind.Restock && t.Kind != HaulKind.Prestage)) continue;
                var c = s.Cart(t.CartId);
                if (c == null) continue;
                int cap = c.IsEmpty ? RawCapOfNextPallet(s, ctx) : ProductionOps.Capacity(s, ctx.Data, c);
                n += System.Math.Max(0, cap - c.Items.Count);
            }
            return n;
        }

        /// <summary>from에 있지 않은 다른 직원이 p 칸 또는 바로 옆 칸에 서 있는지 (끄는 대차가 겹치지 않게).</summary>
        static bool OtherWorkerNear(GameState s, GridPos p, GridPos from)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o.Tile.Equals(from) || o.Task == null || o.Task.Attached < 0) continue;
                if (System.Math.Abs(o.Tile.X - p.X) + System.Math.Abs(o.Tile.Y - p.Y) <= 1) return true;
            }
            return false;
        }

        static int RawCapOfNextPallet(GameState s, StepContext ctx)
        {
            foreach (var p in s.Pallets) if (p.Items.Count > 0) return ctx.Data.Product(p.ProductId).CartCapFor("raw");
            return 0;
        }
    }
}
