using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    /// <summary>시뮬레이션 테스트 공통 도우미.</summary>
    public static class SimTestKit
    {
        /// <summary>
        /// 새 게임 상태를 만들되 가구점 주문과 기본 보유량 채우기를 끈다 (M2R: 처음부터 도매 주문이 들어오므로,
        /// 공장·물류 규칙만 보는 테스트가 주문에 섞이지 않게). 사업 규칙 테스트는 Simulation.NewGame을 그대로 쓴다.
        /// </summary>
        public static GameState NewGame(DataSet data, ulong seed = 1)
        {
            var s = Simulation.NewGame(data, seed);
            foreach (var r in s.Retailers) { r.Open = false; r.NextOrderWeek = int.MaxValue; }
            foreach (var m in s.Models) m.BaseStock = 0;
            return s;
        }

        /// <summary>직원 없이 새 게임을 만든다 (디버그 커맨드 허용, 가구점 주문 없음).</summary>
        public static Simulation NewSim(DataSet data, ulong seed = 1)
        {
            var s = NewGame(data, seed);
            s.Workers.Clear();
            return new Simulation(data, s) { AllowDebug = true };
        }

        /// <summary>스테이션 workSpot에 서서 작업 중인 직원을 하나 놓는다 (WorkerSystem 없이 테스트할 때).</summary>
        public static Worker PlaceWorker(Simulation sim, string stationId, int craft = 50, int spotIndex = 0, string assignment = null)
        {
            var def = FindStation(sim.Factory, stationId);
            var spot = def.OperatorSpots[spotIndex];
            var w = new Worker
            {
                Id = sim.State.NextWorkerId++,
                Name = "test",
                Craft = craft,
                Stamina = 50,
                Assignment = assignment ?? stationId,
                State = WorkerState.Working,
                TargetStation = stationId,
                TargetSpot = spot,
                HasTargetSpot = true,
                X = spot.X, Y = spot.Y, PrevX = spot.X, PrevY = spot.Y,
            };
            sim.State.Workers.Add(w);
            return w;
        }

        /// <summary>
        /// 스테이션 투입(대차, 또는 inputFrom이면 내려놓는 자리)에 아이템을 바로 놓는다. 한도 검사 없이 테스트 준비용.
        /// stepIndex는 그 스테이션 공정의 route 인덱스로 맞춘다. 놓은 아이템을 돌려준다.
        /// </summary>
        public static System.Collections.Generic.List<Item> PutOnInput(Simulation sim, string stationId, int n, string product = "nightstand", double pickupDay = 10, int orderId = -1)
        {
            var s = sim.State;
            int idx = SofaSoGood.Core.Systems.WorkerOps.StationIndex(sim.Factory, stationId);
            var st = s.Stations[idx];
            var route = sim.Data.Product(product).Route;
            int stepIndex = 0;
            for (int i = 0; i < route.Length; i++) if (route[i].Process == st.Process) stepIndex = i;
            var list = new System.Collections.Generic.List<Item>();
            var inSpot = sim.Spots.StationIn[idx];
            Cart cart = null;
            if (inSpot != null)
            {
                cart = s.CartAt(inSpot.Id);
                if (cart == null)
                {
                    cart = new Cart { Id = NextCartId(s), SpotId = inSpot.Id };
                    s.Carts.Add(cart);
                }
            }
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = orderId, ProductId = product, StepIndex = stepIndex, PickupDay = pickupDay };
                s.Items.Add(it);
                list.Add(it);
                if (cart != null)
                {
                    cart.Items.Add(it.Id);
                    cart.ProductId = product;
                    it.State = ItemState.OnCart;
                    it.Location = "cart." + cart.Id;
                    continue;
                }
                foreach (var sp in sim.Spots.StationDrops[sim.Spots.InputFrom[idx]])
                {
                    var slot = s.Drop(sp.Id);
                    if (!slot.IsEmpty) continue;
                    slot.Items.Add(it.Id);
                    it.State = ItemState.OnDropSpot;
                    it.Location = sp.Id;
                    break;
                }
            }
            return list;
        }

        /// <summary>
        /// 대차를 자리에 놓는다 (없으면 새로 만든다). n개의 아이템을 공정 process 앞 단계로 만들어 싣는다.
        /// process가 null이면 완성품(route를 다 마친 것). 만든 대차를 돌려준다.
        /// </summary>
        public static Cart PutCart(Simulation sim, string spotId, int n, string nextProcess, string product = "nightstand", bool closed = false, double pickupDay = 10)
        {
            var s = sim.State;
            var cart = s.CartAt(spotId);
            if (cart == null)
            {
                cart = new Cart { Id = NextCartId(s), SpotId = spotId };
                s.Carts.Add(cart);
            }
            var route = sim.Data.Product(product).Route;
            int stepIndex = route.Length;
            for (int i = 0; i < route.Length; i++) if (route[i].Process == nextProcess) { stepIndex = i; break; }
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, ProductId = product, StepIndex = stepIndex, PickupDay = pickupDay, State = ItemState.OnCart, Location = "cart." + cart.Id };
                s.Items.Add(it);
                cart.Items.Add(it.Id);
            }
            if (n > 0) cart.ProductId = product;
            cart.Closed = closed;
            return cart;
        }

        /// <summary>자리의 대차를 게임에서 없앤다 (실린 아이템도).</summary>
        public static void RemoveCart(Simulation sim, string spotId)
        {
            var c = sim.State.CartAt(spotId);
            if (c == null) return;
            foreach (int id in c.Items) sim.State.Items.Remove(sim.State.Item(id));
            sim.State.Carts.Remove(c);
        }

        /// <summary>조건이 참이 될 때까지 스텝을 돌린다. 걸린 스텝 수, 못 맞추면 -1.</summary>
        /// <summary>파렛트 자재를 싣는 일(자재 싣기·미리 싣기)인지.</summary>
        public static bool IsMaterialLoad(HaulTask t) => t != null && (t.Kind == HaulKind.Restock || t.Kind == HaulKind.Prestage);

        /// <summary>지금 파렛트 자재를 실으러 가거나 싣고 있는 대차 (M2R: 가장 가까운 빈 대차). 없으면 null.</summary>
        public static Cart LoadingCart(Simulation sim)
        {
            foreach (var w in sim.State.Workers)
                if (IsMaterialLoad(w.Task) && w.Task.CartId >= 0) return sim.State.Cart(w.Task.CartId);
            return null;
        }

        public static int RunUntil(Simulation sim, System.Func<bool> cond, int maxSteps)
        {
            for (int n = 0; n <= maxSteps; n++)
            {
                if (cond()) return n;
                sim.Step(sim.Data.Config.SimStep);
            }
            return -1;
        }

        /// <summary>진단용 상태 요약 (실패 메시지에 붙인다).</summary>
        public static string Dump(Simulation sim)
        {
            var s = sim.State;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"t={s.SimTime:F1} since={s.SinceProgress:F1}");
            foreach (var st in s.Stations) sb.AppendLine($"  {st.Id} cur={st.Current} p={st.Progress:F2} blk={st.Blocked}");
            foreach (var c in s.Carts) sb.AppendLine($"  cart{c.Id} @{c.SpotId ?? (c.Parked ? "park" + c.ParkPos : "w" + c.HaulerId)} n={c.Items.Count} {c.ProductId} closed={c.Closed} res={c.ReservedBy} by={c.FilledBy}");
            foreach (var w in s.Workers) sb.AppendLine($"  w{w.Id} {w.Assignment} {w.State} ({w.X:F1},{w.Y:F1}) st={w.TargetStation} task={(w.Task == null ? "-" : w.Task.Kind + "/" + w.Task.Phase + " " + w.Task.SourceSpot + "->" + w.Task.TargetSpot + " stack=" + w.Task.StackSpot + " item=" + w.Task.ItemId + " step=" + w.Task.LiftStep + " mate=" + w.Task.PartnerId)} path={w.Path.Count}{(w.Path.Count > 0 ? "→" + w.Path[w.Path.Count - 1] : "")} tow={w.TowCart}");
            foreach (var d in s.DropSlots) sb.AppendLine($"  {d.SpotId}=[{string.Join(",", d.Items)}]");
            foreach (var f in s.FloorStacks) sb.AppendLine($"  floor {f.SpotId} {f.ProductId} n={f.Items.Count}");
            foreach (var t in s.Trucks) if (t.Docked) sb.AppendLine($"  truck{t.Id} {t.Kind} order={t.OrderId} rem={t.Remaining}");
            return sb.ToString();
        }

        /// <summary>바닥 칸에 빈 대차를 세워 둔다 (옆 칸 막기 테스트용).</summary>
        public static Cart ParkDummy(Simulation sim, GridPos p)
        {
            var c = new Cart { Id = NextCartId(sim.State), Parked = true, ParkPos = p };
            sim.State.Carts.Add(c);
            return c;
        }

        /// <summary>새 대차 ID.</summary>
        public static int NextCartId(GameState s)
        {
            int max = 0;
            foreach (var c in s.Carts) if (c.Id > max) max = c.Id;
            return max + 1;
        }

        /// <summary>공장 정의에서 스테이션을 찾는다.</summary>
        public static StationDef FindStation(FactoryDef f, string id)
        {
            foreach (var st in f.Stations) if (st.Id == id) return st;
            return null;
        }

        /// <summary>대차 두 대가 같은 칸에 있지 않고, 기계·물건 칸에도 있지 않다 (세워 둔 대차 + 끌려가는 대차가 차지한 두 칸). 어기면 설명, 아니면 null.</summary>
        public static string CartOverlap(Simulation sim)
        {
            var s = sim.State;
            var ctx = sim.Context;
            SofaSoGood.Core.Systems.Logistics.RefreshObjectBlocks(s, ctx);
            var used = new System.Collections.Generic.Dictionary<GridPos, int>();
            string Add(GridPos p, int cartId)
            {
                if (!ctx.Map.IsStaticWalkable(p) || ctx.Map.IsObjectBlocked(p)) return $"대차 {cartId}가 기계·물건 칸 {p}에 있다";
                if (used.TryGetValue(p, out int other) && other != cartId) return $"대차 {cartId}와 {other}가 같은 칸 {p}에 있다";
                used[p] = cartId;
                return null;
            }
            foreach (var c in s.Carts)
            {
                string e;
                if (c.HaulerId >= 0)
                {
                    var w = s.Worker(c.HaulerId);
                    if (w.TowCart != c.Id) return $"대차 {c.Id}를 끈다는 직원 {w.Id}는 {w.TowCart}를 끈다";
                    e = Add(w.TrailFrom, c.Id) ?? Add(w.TrailTo, c.Id);
                }
                else
                {
                    var p = SofaSoGood.Core.Systems.Logistics.CartPos(ctx, c);
                    e = p.HasValue ? Add(p.Value, c.Id) : null;
                }
                if (e != null) return e;
            }
            return null;
        }

        /// <summary>겹침 불변식 확인: 대차끼리, 그리고 "한 칸에 하나만" (직원·대차·물건·기계).</summary>
        public static void AssertNoCartOverlap(Simulation sim)
        {
            string e = CartOverlap(sim) ?? SofaSoGood.Core.Systems.WorkerSystem.SpaceIssue(sim.State, sim.Context);
            if (e != null) NUnit.Framework.Assert.Fail(e + "\n" + Dump(sim));
        }

        /// <summary>n스텝 진행.</summary>
        public static void Run(Simulation sim, int steps)
        {
            for (int i = 0; i < steps; i++) sim.Step(sim.Data.Config.SimStep);
        }
    }
}
