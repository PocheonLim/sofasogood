using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Path;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 대차 이동 계획 (SPEC 7.3 "대차 이동 계획"): 밀기·당기기를 섞은 가장 짧은 길(CartPlanner)로 대차를 옮기고,
    /// 빈 대차와 찬 대차를 맞바꾸는 일은 후보 계획을 몇 개 만들어 총비용이 가장 작은 것을 고른다.
    /// 비용 단위: 대차를 잡고 한 칸 걷는 시간 = CartPlanner.StepCost.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        /// <summary>맞바꾸기 후보에서 살펴볼 세울 칸 수 (가까운 순).</summary>
        const int MaxPlanCells = 6;

        readonly List<GridPos> _planW = new List<GridPos>();
        readonly List<GridPos> _planC = new List<GridPos>();
        int[] _planDist = new int[0];

        // ───────────── 비용 ─────────────

        static double HaulSpeed(StepContext ctx, Worker w) => WorkerOps.WalkSpeed(w, ctx.Data.Workers) * ctx.Data.Balance.Logistics.HaulSpeedMultiplier;

        /// <summary>초를 비용으로 바꾼다.</summary>
        static int SecondsCost(StepContext ctx, Worker w, double seconds) => (int)Math.Round(seconds * HaulSpeed(ctx, w) * CartPlanner.StepCost);

        /// <summary>빈손으로 한 칸 걷는 비용 (대차를 잡았을 때보다 빠르다).</summary>
        static int WalkCost(StepContext ctx) => (int)Math.Round(CartPlanner.StepCost * ctx.Data.Balance.Logistics.HaulSpeedMultiplier);

        static int RegripCost(StepContext ctx, Worker w) => SecondsCost(ctx, w, ctx.Data.Balance.Logistics.RegripSeconds);

        // ───────────── 대차 한 대 옮기기 ─────────────

        /// <summary>
        /// 잡은 대차를 목표까지 옮기는 길을 찾아 직원 경로(Path)와 대차 경로(CartPath)에 넣는다. 칸 사이에 있으면 하던 걸음은 마친다. 길이 없으면 false.
        /// </summary>
        bool PlanHaul(StepContext ctx, Worker w, CartGoal goal, GridPos target, Func<GridPos, bool> endOk = null)
        {
            GridPos at = w.TrailTo, cart = w.TrailFrom;
            bool mid = !Centered(w);
            if (mid)
            {
                if (!w.HasTowNext) return false;
                at = w.TowNext;
                cart = w.CartNext;
            }
            var plan = ctx.CartPlanner;
            plan.Begin();
            plan.AddStart(at, cart, w.Grip, 0);
            bool ok = false;
            if (_state != null && _marks.Count == 0)
            {
                // 서 있는 사람을 피해 가는 길을 먼저 찾는다
                MarkOthers(_state, ctx, w, true, target);
                ok = plan.Run(goal, target, cart, RegripCost(ctx, w), int.MaxValue, _planW, _planC, endOk);
                Unmark(ctx);
                if (!ok) { plan.Begin(); plan.AddStart(at, cart, w.Grip, 0); }
            }
            if (!ok && !plan.Run(goal, target, cart, RegripCost(ctx, w), int.MaxValue, _planW, _planC, endOk)) return false;
            w.ClearPath();
            if (mid)
            {
                w.Path.Add(at);
                w.CartPath.Add(cart);
            }
            w.Path.AddRange(_planW);
            w.CartPath.AddRange(_planC);
            w.TargetSpot = w.Path.Count > 0 ? w.Path[w.Path.Count - 1] : at;
            w.HasTargetSpot = true;
            return true;
        }

        /// <summary>
        /// 잡은 대차를 dest 칸에 넣으러 간다: 밀기·당기기를 섞은 가장 짧은 길. dest가 막혔으면 그 옆까지만 간다 (부른 쪽이 대체 자리를 찾는다).
        /// 길이 없으면 막는 대차를 치우러 간다. 그것도 안 되면 false.
        /// </summary>
        bool HaulTo(GameState s, StepContext ctx, Worker w, GridPos dest)
        {
            if (!ctx.Map.IsWalkable(dest))
            {
                bool ok = PathTo(ctx, w, Logistics.Approach(s, ctx, w.Tile, dest));
                w.HaulDest = dest;
                w.HasHaulDest = true;
                return ok;
            }
            if (PlanHaul(ctx, w, CartGoal.CartAt, dest))
            {
                w.HaulDest = dest;
                w.HasHaulDest = true;
                UpdateArrivedState(w);
                return true;
            }
            // 길이 없다: 목표만 기억하고(다음 스텝에 다시 찾는다), 세워진 대차가 막고 있으면 치운다
            w.HaulDest = dest;
            w.HasHaulDest = true;
            return TryStartClear(s, ctx, w, dest);
        }

        /// <summary>대차를 잡은 채 직원이 dest 칸에 서도록 간다 (대차는 옆 칸). 길이 없으면 false.</summary>
        bool HaulStand(GameState s, StepContext ctx, Worker w, GridPos dest)
        {
            w.HasHaulDest = false;
            if (!PlanHaul(ctx, w, CartGoal.WorkerAt, dest)) return false;
            UpdateArrivedState(w);
            return true;
        }

        /// <summary>대차를 잡은 채 내릴 칸 cell 옆으로 간다. 직원도 대차도 cell 위에 서지 않는다.</summary>
        void HaulBeside(GameState s, StepContext ctx, Worker w, GridPos cell)
        {
            w.HasHaulDest = false;
            if (!PlanHaul(ctx, w, CartGoal.Beside, cell)) { WalkTo(s, ctx, w, cell); return; }
            UpdateArrivedState(w);
        }

        /// <summary>
        /// 막는 대차 치우기에서 잡은 대차를 dest 칸에 넣는 길을 만든다. end가 있으면 직원은 그 칸에 서서 끝나고,
        /// 없으면 대차를 내려놓은 뒤 출발한 쪽으로 돌아갈 수 있는 칸에 선다.
        /// </summary>
        bool ClearHaul(StepContext ctx, Worker w, GridPos dest, GridPos? end)
        {
            var map = ctx.Map;
            if (!map.IsWalkable(dest)) return false;
            w.HasHaulDest = false;
            bool ok;
            if (end.HasValue) ok = PlanHaul(ctx, w, CartGoal.CartAt, dest, p => p.Equals(end.Value));
            else
            {
                var back = w.Clear != null ? w.Clear.Near : w.Tile;
                EnsurePlanDist(map);
                map.SetCart(dest, true);
                Logistics.DistanceMap(map, back, _planDist);
                map.SetCart(dest, false);
                ok = PlanHaul(ctx, w, CartGoal.CartAt, dest, p => _planDist[p.Y * map.Width + p.X] != int.MaxValue);
            }
            if (!ok && !PlanHaul(ctx, w, CartGoal.CartAt, dest)) return false;
            w.State = WorkerState.Hauling;
            return true;
        }

        void EnsurePlanDist(GridMap map)
        {
            int n = map.Width * map.Height;
            if (_planDist.Length < n) _planDist = new int[n];
        }

        // ───────────── 대차 잡으러 가기 ─────────────

        /// <summary>
        /// cart 칸의 대차를 잡아 목표까지 옮길 때 (걷기 + 옮기기) 비용이 가장 작은, 대차를 잡을 이웃 칸. 길이 없으면 false.
        /// </summary>
        bool GrabCart(GameState s, StepContext ctx, Worker w, GridPos cart, CartGoal goal, GridPos dest, out GridPos stand)
        {
            stand = default;
            var plan = ctx.CartPlanner;
            AddGrabStarts(s, ctx, w, w.Tile, cart);
            if (!plan.Run(goal, dest, cart, RegripCost(ctx, w), int.MaxValue, null, null)) return false;
            stand = plan.StartWorker;
            return true;
        }

        /// <summary>from에 있는 직원이 cart의 네 이웃 칸으로 걸어가 잡는 출발 상태들을 넣는다.</summary>
        void AddGrabStarts(GameState s, StepContext ctx, Worker w, GridPos from, GridPos cart)
        {
            var map = ctx.Map;
            EnsurePlanDist(map);
            Logistics.DistanceMap(map, from, _planDist);
            int walk = WalkCost(ctx);
            ctx.CartPlanner.Begin();
            for (int d = 0; d < 4; d++)
            {
                var p = new GridPos(cart.X + CX[d], cart.Y + CY[d]);
                if (!map.IsWalkable(p) && !p.Equals(from)) continue;
                int a = _planDist[p.Y * map.Width + p.X];
                if (a == int.MaxValue) continue;
                ctx.CartPlanner.AddStart(p, cart, 0, a * walk + (s != null && Occupant(s, p, w) != null ? CartPlanner.StepCost * 3 : 0));
            }
        }

        // ───────────── 맞바꾸기 계획 ─────────────

        /// <summary>맞바꾸기 후보 하나.</summary>
        public sealed class SwapPlan
        {
            /// <summary>총비용 (대차를 잡고 한 칸 = 100).</summary>
            public int Cost = int.MaxValue;
            /// <summary>후보 이름 (기록용): "slide" 찬 대차를 잡은 채 빈 대차를 밀어 넣기, "temp" 찬 대차를 잠깐 세우기, "direct" 찬 대차를 먼저 가져다 놓기.</summary>
            public string Name;
            /// <summary>빈 대차를 먼저 옆 칸으로 치우는지.</summary>
            public bool Aside;
            /// <summary>옮기는 순서.</summary>
            public List<CartStep> Steps = new List<CartStep>();
        }

        /// <summary>
        /// 빈 대차(empty, 지금 emptyAt)와 찬 대차(full, 지금 fullAt)를 맞바꾸는 가장 싼 계획: 찬 대차는 target으로, 빈 대차는 fullAt으로.
        /// 당겨 오기(slide)는 앞 공정 완료 자리에 대차가 없는 동안 앞 공정이 놀므로 그 시간도 비용에 더한다.
        /// 후보: (빈 대차를 잠깐 옆 칸으로 치우거나 그대로 두고) × (찬 대차를 잠깐 옆에 세움 | 바로 목표로 | 잡은 채 빈 대차를 밀어 넣음). 없으면 null.
        /// </summary>
        public SwapPlan PlanSwap(GameState s, StepContext ctx, Worker w, Cart empty, GridPos emptyAt, Cart full, GridPos fullAt, GridPos target, string fullSpot, string targetSpot, bool slide)
        {
            var map = ctx.Map;
            var cells = PlanCells(s, ctx, fullAt, target);
            var best = new SwapPlan();
            int hand = SecondsCost(ctx, w, ctx.Data.Balance.Logistics.CartAttachSeconds);
            bool wasE = map.IsCartBlocked(emptyAt), wasF = map.IsCartBlocked(fullAt);
            map.SetCart(emptyAt, true);
            map.SetCart(fullAt, true);
            for (int a = -1; a < cells.Count; a++)
            {
                var at = emptyAt;
                var from = w.Tile;
                int c0 = 0;
                if (a >= 0)
                {
                    // 빈 대차를 잠깐 옆 칸으로
                    at = cells[a];
                    c0 = Segment(ctx, w, from, emptyAt, at, best.Cost, out from);
                    if (c0 == int.MaxValue) continue;
                    c0 += hand * 2;
                    map.SetCart(emptyAt, false);
                    map.SetCart(at, true);
                }
                TryEnds(s, ctx, w, best, cells, a, c0, from, at, fullAt, target, hand, slide, empty, full, fullSpot, targetSpot);
                if (a >= 0)
                {
                    map.SetCart(at, false);
                    map.SetCart(emptyAt, true);
                }
            }
            map.SetCart(emptyAt, wasE);
            map.SetCart(fullAt, wasF);
            return best.Cost == int.MaxValue ? null : best;
        }

        void TryEnds(GameState s, StepContext ctx, Worker w, SwapPlan best, List<GridPos> cells, int aside, int c0, GridPos from, GridPos at, GridPos fullAt, GridPos target, int hand, bool slide,
            Cart empty, Cart full, string fullSpot, string targetSpot)
        {
            var map = ctx.Map;
            // 찬 대차를 잡은 채 빈 대차 옆으로 가서 밀어 넣고 목표로
            if (slide && Logistics.Adjacent(at, fullAt))
            {
                int c = SlideSegment(ctx, w, from, fullAt, at, best.Cost - c0, out var sw, out var sc);
                if (c != int.MaxValue)
                {
                    // 빈 대차가 fullAt으로 들어간 뒤 찬 대차를 목표로
                    map.SetCart(at, false);
                    ctx.CartPlanner.Begin();
                    ctx.CartPlanner.AddStart(sw, sc, 0, 0);
                    bool ok = ctx.CartPlanner.Run(CartGoal.CartAt, target, sc, RegripCost(ctx, w), int.MaxValue, null, null);
                    map.SetCart(at, true);
                    if (ok) Keep(best, c0 + c + hand * 2 + ctx.CartPlanner.Cost, "slide", aside, at, default, empty, full, fullAt, target, fullSpot, targetSpot);
                }
            }
            // 찬 대차를 바로 목표로, 돌아와서 빈 대차를 넣기
            {
                int c = Segment(ctx, w, from, fullAt, target, best.Cost - c0, out var w1);
                if (c != int.MaxValue)
                {
                    map.SetCart(fullAt, false);
                    map.SetCart(target, true);
                    int c2 = Segment(ctx, w, w1, at, fullAt, int.MaxValue, out _);
                    map.SetCart(target, false);
                    map.SetCart(fullAt, true);
                    if (c2 != int.MaxValue) Keep(best, c0 + c + c2 + hand * 2 + (slide ? c + c2 : 0), "direct", aside, at, default, empty, full, fullAt, target, fullSpot, targetSpot);
                }
            }
            // 찬 대차를 잠깐 옆에 세우고, 빈 대차를 넣고, 찬 대차를 가져가기
            for (int g = 0; g < cells.Count; g++)
            {
                var temp = cells[g];
                if (temp.Equals(at)) continue;
                int c = Segment(ctx, w, from, fullAt, temp, best.Cost - c0, out var w1);
                if (c == int.MaxValue) continue;
                map.SetCart(fullAt, false);
                map.SetCart(temp, true);
                int c2 = Segment(ctx, w, w1, at, fullAt, best.Cost - c0 - c, out var w2);
                map.SetCart(fullAt, true);
                int c3 = int.MaxValue;
                if (c2 != int.MaxValue)
                {
                    map.SetCart(at, false);
                    c3 = Segment(ctx, w, w2, temp, target, best.Cost - c0 - c - c2, out _);
                    map.SetCart(at, true);
                }
                map.SetCart(temp, false);
                if (c3 != int.MaxValue) Keep(best, c0 + c + c2 + c3 + hand * 3 + (slide ? c2 : 0), "temp", aside, at, temp, empty, full, fullAt, target, fullSpot, targetSpot);
            }
        }

        static void Keep(SwapPlan best, int cost, string name, int aside, GridPos at, GridPos temp, Cart empty, Cart full, GridPos fullAt, GridPos target, string fullSpot, string targetSpot)
        {
            if (cost >= best.Cost) return;
            best.Cost = cost;
            best.Name = name;
            best.Aside = aside >= 0;
            best.Steps.Clear();
            if (aside >= 0) best.Steps.Add(new CartStep { CartId = empty.Id, To = at });
            if (name == "slide") return; // 나머지는 맞바꿈 단계(FetchGoToFull)가 한다
            if (name == "temp") best.Steps.Add(new CartStep { CartId = full.Id, To = temp });
            if (name == "direct") best.Steps.Add(new CartStep { CartId = full.Id, To = target, Spot = targetSpot });
            best.Steps.Add(new CartStep { CartId = empty.Id, To = fullAt, Spot = fullSpot });
            if (name == "temp") best.Steps.Add(new CartStep { CartId = full.Id, To = target, Spot = targetSpot });
        }

        /// <summary>직원이 from에서 걸어가 cart 칸의 대차를 잡고 dest 칸에 넣는 비용 (잡는 시간 제외). 못 하면 int.MaxValue. end는 끝난 뒤 직원 칸.</summary>
        int Segment(StepContext ctx, Worker w, GridPos from, GridPos cart, GridPos dest, int max, out GridPos end)
        {
            end = from;
            if (max <= 0 || !ctx.Map.IsWalkable(dest)) return int.MaxValue;
            AddGrabStarts(null, ctx, w, from, cart);
            if (!ctx.CartPlanner.Run(CartGoal.CartAt, dest, cart, RegripCost(ctx, w), max, null, null)) return int.MaxValue;
            end = ctx.CartPlanner.EndWorker;
            return ctx.CartPlanner.Cost;
        }

        int SlideSegment(StepContext ctx, Worker w, GridPos from, GridPos full, GridPos empty, int max, out GridPos worker, out GridPos cart)
        {
            worker = from;
            cart = full;
            if (max <= 0) return int.MaxValue;
            AddGrabStarts(null, ctx, w, from, full);
            if (!ctx.CartPlanner.Run(CartGoal.Beside, empty, full, RegripCost(ctx, w), max, null, null, null, full)) return int.MaxValue;
            worker = ctx.CartPlanner.EndWorker;
            cart = ctx.CartPlanner.EndCart;
            return ctx.CartPlanner.Cost;
        }

        /// <summary>맞바꾸는 동안 대차를 잠깐 세울 수 있는, p에서 가까운 바닥 칸들 (가까운 순, 같으면 target 쪽).</summary>
        List<GridPos> PlanCells(GameState s, StepContext ctx, GridPos p, GridPos target)
        {
            var list = new List<GridPos>();
            for (int r = 1; r <= 3 && list.Count < MaxPlanCells; r++)
            {
                int start = list.Count;
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Abs(dx) + Math.Abs(dy) != r) continue;
                        var q = new GridPos(p.X + dx, p.Y + dy);
                        if (!q.Equals(target) && Logistics.IsFreeFloor(s, ctx, q)) list.Add(q);
                    }
                list.Sort(start, list.Count - start, Comparer<GridPos>.Create((x, y) =>
                {
                    int c = Far(x, target).CompareTo(Far(y, target));
                    return c != 0 ? c : x.Y != y.Y ? x.Y.CompareTo(y.Y) : x.X.CompareTo(y.X);
                }));
            }
            if (list.Count > MaxPlanCells) list.RemoveRange(MaxPlanCells, list.Count - MaxPlanCells);
            return list;
        }

        static int Far(GridPos a, GridPos b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        /// <summary>
        /// 당겨 오기: 끌고 온 빈 대차를 앞 공정 완료 자리(fullAt) 근처 어디에 세워 두고 기다릴지 고른다.
        /// (거기까지 끌고 가는 비용) + (거기서 맞바꿔 target까지 가져가는 비용)이 가장 작은 칸. 고를 수 없으면 null.
        /// </summary>
        GridPos? BestWaitCell(GameState s, StepContext ctx, Worker w, Cart empty, GridPos fullAt, GridPos target)
        {
            var full = s.Carts.Find(c => { var p = Logistics.CartPos(ctx, c); return p.HasValue && p.Value.Equals(fullAt); });
            if (full == null || !Centered(w)) return null;
            var map = ctx.Map;
            var cells = PlanCells(s, ctx, fullAt, target);
            int hand = SecondsCost(ctx, w, ctx.Data.Balance.Logistics.CartAttachSeconds);
            GridPos? best = null;
            long bestCost = long.MaxValue;
            for (int i = 0; i < cells.Count; i++)
            {
                var plan = ctx.CartPlanner;
                plan.Begin();
                plan.AddStart(w.TrailTo, w.TrailFrom, w.Grip, 0);
                if (!plan.Run(CartGoal.CartAt, cells[i], w.TrailFrom, RegripCost(ctx, w), int.MaxValue, null, null)) continue;
                long cost = plan.Cost;
                var end = plan.EndWorker;
                map.SetCart(cells[i], true);
                var swap = new SwapPlan();
                TryEnds(s, ctx, w, swap, cells, -1, 0, end, cells[i], fullAt, target, hand, true, empty, full, null, null);
                map.SetCart(cells[i], false);
                if (swap.Cost == int.MaxValue) continue;
                cost += swap.Cost;
                if (cost >= bestCost) continue;
                bestCost = cost;
                best = cells[i];
            }
            return best;
        }

        /// <summary>
        /// 맞바꿀 때가 된 당겨 오기·미리 실은 대차 가져오기를 계획한다. 빈 대차와 찬 대차가 둘 다 제자리에 있고 아무것도 잡지 않았을 때 부른다.
        /// 계획을 시작했으면 true (밀어 넣기가 가장 싸고 치울 것도 없으면 false: 부른 쪽이 그 단계를 한다).
        /// </summary>
        bool BeginSwapPlan(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var empty = s.Cart(t.SwapCartId);
            var full = s.Cart(t.CartId);
            if (empty == null || full == null || t.SourceSpot == null || t.TargetSpot == null) return false;
            var e = Logistics.CartPos(ctx, empty);
            var f = Logistics.CartPos(ctx, full);
            if (!e.HasValue || !f.HasValue) return false;
            var target = ctx.Spots.Get(t.TargetSpot).Pos;
            var plan = PlanSwap(s, ctx, w, empty, e.Value, full, f.Value, target, t.SourceSpot, t.TargetSpot, t.Kind == HaulKind.Fetch);
            if (plan == null || plan.Steps.Count == 0) return false;
            t.Plan.Clear();
            t.Plan.AddRange(plan.Steps);
            t.PlanSlide = plan.Name == "slide";
            t.HasReturnPark = false;
            t.HasPark = false;
            t.ReturnSpot = t.SourceSpot; // 빈 대차를 넣을 때까지 다른 일이 그 자리를 노리지 않게
            NextPlanStep(s, ctx, w, t);
            return true;
        }

        /// <summary>계획의 다음 대차를 잡으러 간다. 다 했으면 일을 마친다.</summary>
        void NextPlanStep(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            if (t.Plan.Count == 0)
            {
                if (!t.PlanSlide) { FinishTask(s, w); return; }
                // 빈 대차를 옆으로 치웠으니 찬 대차를 빼고 빈 대차를 밀어 넣는다
                t.PlanSlide = false;
                var e = s.Cart(t.SwapCartId);
                if (e != null && e.Parked) { t.ReturnPark = e.ParkPos; t.HasReturnPark = true; }
                t.Phase = HaulPhase.FetchGoToFull;
                WalkTo(s, ctx, w, ctx.Spots.Get(t.SourceSpot).Pos, ctx.Spots.Get(t.TargetSpot).Pos);
                return;
            }
            var step = t.Plan[0];
            var c = s.Cart(step.CartId);
            var at = c == null ? null : Logistics.CartPos(ctx, c);
            if (at == null) { FinishTask(s, w); return; }
            t.Phase = HaulPhase.PlanGo;
            WalkTo(s, ctx, w, at.Value, step.To);
        }

        void RunPlan(GameState s, StepContext ctx, Worker w, HaulTask t)
        {
            var step = t.Plan[0];
            var c = s.Cart(step.CartId);
            if (c == null) { FinishTask(s, w); return; }
            switch (t.Phase)
            {
                case HaulPhase.PlanGo:
                case HaulPhase.PlanAttach:
                {
                    var at = Logistics.CartPos(ctx, c);
                    if (!at.HasValue) { FinishTask(s, w); return; }
                    if (t.Phase == HaulPhase.PlanGo)
                    {
                        if (!Arrived(w)) return;
                        if (!Logistics.Adjacent(w.Tile, at.Value)) { WalkTo(s, ctx, w, at.Value, step.To); return; }
                        Face(w, at.Value);
                        t.Phase = HaulPhase.PlanAttach;
                        t.Remaining = ctx.Data.Balance.Logistics.CartAttachSeconds;
                        w.State = WorkerState.Handling;
                        return;
                    }
                    t.Remaining -= ctx.Dt;
                    if (t.Remaining > 1e-9) return;
                    Logistics.Attach(s, ctx, c, w);
                    t.Attached = c.Id;
                    t.Phase = HaulPhase.PlanHaul;
                    HaulTo(s, ctx, w, step.To);
                    return;
                }
                case HaulPhase.PlanHaul:
                {
                    if (!HaulArrived(s, ctx, w, step.To)) return;
                    bool spotTaken = step.Spot != null && (s.CartAt(step.Spot) != null || s.FloorAt(step.Spot) != null);
                    if (spotTaken || !w.TrailFrom.Equals(step.To) || !CanSetCart(s, ctx, w, step.To))
                    {
                        // 놓을 칸이 막혔다: 잠깐 세울 칸이면 다른 칸으로, 정해진 자리면 계획을 버리고 대체 자리로
                        if (step.Spot == null)
                        {
                            var p = Logistics.ParkTileNear(s, ctx, step.To, w.Tile);
                            if (p.HasValue) { step.To = p.Value; HaulTo(s, ctx, w, step.To); return; }
                        }
                        t.Plan.Clear();
                        t.PlanSlide = false;
                        t.ReturnSpot = null;
                        t.TargetSpot = step.Spot ?? t.TargetSpot;
                        Relocate(s, ctx, w, t);
                        return;
                    }
                    Face(w, step.To);
                    if (step.Spot != null) Logistics.Detach(s, ctx, c, step.Spot);
                    else Logistics.ParkCart(s, ctx, c, step.To);
                    t.Attached = -1;
                    if (step.Spot == t.ReturnSpot) t.ReturnSpot = null;
                    t.Plan.RemoveAt(0);
                    NextPlanStep(s, ctx, w, t);
                    return;
                }
            }
        }
    }
}
