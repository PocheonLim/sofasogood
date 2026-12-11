using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>침대 공장 5차 (자동화 원칙·주문 순위·가공 라인) 캡처 장면의 시작 상태.</summary>
    public static class PairScenarios
    {
        /// <summary>assignments 담당의 직원만 둔다.</summary>
        static void Crew(Simulation sim, params string[] assignments)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            s.Workers.Clear();
            foreach (var a in assignments)
            {
                var rng = new Rng(s.Rng);
                var w = WorkerOps.CreateRandom(s, sim.Data, rng, a, WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(sim.Factory, a)));
                w.Craft = w.Stamina = 50;
                s.Workers.Add(w);
                s.Rng = rng.State;
            }
        }

        /// <summary>자리의 대차에 침대 n개를 step번째 공정 앞 상태로 싣는다.</summary>
        static void Load(Simulation sim, string spot, int step, int n, bool closed = false)
        {
            var s = sim.State;
            var c = s.CartAt(spot);
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = step, PickupDay = s.TotalDays + 20, State = ItemState.OnCart, Location = "cart." + c.Id };
                s.Items.Add(it);
                c.Items.Add(it.Id);
            }
            c.ProductId = "bed";
            c.Closed = closed;
        }

        static void OnTable(Simulation sim, string station, int step, double progress)
        {
            var s = sim.State;
            var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = step, PickupDay = s.TotalDays + 20, State = ItemState.InProcess, Location = station };
            s.Items.Add(it);
            s.Station(station).Current = it.Id;
            s.Station(station).Progress = progress;
        }

        static void StandAtTable(Simulation sim, Worker w, string station, int spot)
        {
            var p = sim.Factory.Stations[WorkerOps.StationIndex(sim.Factory, station)].OperatorSpots[spot];
            w.X = w.PrevX = p.X;
            w.Y = w.PrevY = p.Y;
            w.TargetStation = station;
            w.TargetSpot = p;
            w.HasTargetSpot = true;
            w.State = WorkerState.Working;
        }

        /// <summary>three_worker_flow: 조립 담당·담당 없는 직원·포장 담당가 침대를 이어서 만든다.</summary>
        public static void ThreeFlow(Simulation sim)
        {
            Crew(sim, "st_asm", null, "st_pack");
            Load(sim, "st_asm.in", 2, 4);
        }

        /// <summary>solo_then_pair_assemble: 조립 담당이 혼자 조립을 시작하고, 가공을 마친 직원이 합류한다.</summary>
        public static void SoloThenPair(Simulation sim)
        {
            Crew(sim, "st_cut", "st_asm");
            Load(sim, "st_asm.in", 2, 1);
            Load(sim, "st_cut.in", 0, 1);
        }

        /// <summary>merge_cart: 한 명이 엣지를 하는 동안, 일 없는 직원이 물건 1개만 남은 대차에서 들어 작업 중인 대차로 옮긴다.</summary>
        public static void Merge(Simulation sim)
        {
            Crew(sim, "st_edge", "st_cut");
            Load(sim, "st_edge.in", 1, 4);
            Load(sim, "st_cut2.out", 1, 1);
        }

        /// <summary>cut_line_layout: 가공 담당 2명, 가운데 원자재 대차에 침대 6개.</summary>
        public static void CutLine(Simulation sim)
        {
            Crew(sim, "st_cut", "st_cut");
            sim.State.Multitask = false;
            Load(sim, "st_cut.in", 0, 6);
        }

        /// <summary>packed_to_truck_side: 다 찬 포장품 대차를 픽업 트럭에 가장 가까운 출고 칸으로 옮긴다.</summary>
        public static void PackedToTruck(Simulation sim)
        {
            Crew(sim, "st_asm", "st_pack");
            Load(sim, "st_pack.out", 4, 8, true);
        }

        /// <summary>침대 주문 두 개 (4개·8개, 픽업일 같음)를 자재까지 내려놓은 상태로 만든다.</summary>
        static void TwoOrders(Simulation sim)
        {
            Crew(sim, "st_cut", "st_edge", "st_asm", "st_pack");
            var s = sim.State;
            foreach (int qty in new[] { 8, 4 })
            {
                var o = new Order { Id = s.NextOrderId++, ClientId = qty == 8 ? "client_a" : "client_b", ProductId = "bed", Qty = qty, UnitFee = 440, AcceptedDay = 0, PickupDay = 25, State = OrderState.Active };
                s.Orders.Add(o);
                ProductionOps.AddMaterial(s, sim.Data, sim.Spots, o.Id, "bed", qty, o.PickupDay);
                s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = o.Id, ArriveDay = o.PickupDay });
            }
            OrderPriority.Refresh(s);
        }

        /// <summary>order_priority: 나중에 받은 4개짜리 주문을 1순위로 올린다.</summary>
        public static void Priority(Simulation sim)
        {
            TwoOrders(sim);
            sim.Enqueue(new MoveOrderCommand(2, -1));
            sim.ApplyCommands();
        }

        /// <summary>order_group: 같은 품목 두 주문을 함께 진행으로 묶는다.</summary>
        public static void Group(Simulation sim)
        {
            TwoOrders(sim);
            sim.Enqueue(new GroupOrdersCommand(1, 2));
            sim.ApplyCommands();
        }

        /// <summary>no_overlap: 한 칸 폭 통로(x 17~19, y 4)를 두 직원이 양쪽에서 걸어 들어와 마주친다.</summary>
        public static void NoOverlap(Simulation sim)
        {
            DebugScenarios.Corridor(sim, new GridPos[0], new[] { new GridPos(16, 4), new GridPos(20, 4) });
            var s = sim.State;
            for (int i = 0; i < 2; i++)
            {
                var w = s.Workers[i];
                w.TargetSpot = i == 0 ? new GridPos(21, 4) : new GridPos(15, 4);
                w.HasTargetSpot = true;
                w.State = WorkerState.Walking;
                w.DecisionTimer = 1e9; // 걷기만 한다
            }
        }

        /// <summary>이름으로 장면을 찾는다.</summary>
        public static System.Action<Simulation> Get(string id)
        {
            switch (id)
            {
                case "three_worker_flow": return ThreeFlow;
                case "solo_then_pair_assemble": return SoloThenPair;
                case "merge_cart": return Merge;
                case "cut_line_layout": return CutLine;
                case "packed_to_truck_side": return PackedToTruck;
                case "order_priority": return Priority;
                default: return Group;
            }
        }
    }
}
