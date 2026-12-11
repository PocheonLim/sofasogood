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

        /// <summary>four_worker_cycle: 조립 2·포장 2. 조립 팀이 내려놓고 포장 팀이 올리는 일을 되풀이한다.</summary>
        public static void FourCycle(Simulation sim)
        {
            Crew(sim, "st_asm", "st_asm", "st_pack", "st_pack");
            for (int i = 0; i < 4; i++) StandAtTable(sim, sim.State.Workers[i], i < 2 ? "st_asm" : "st_pack", i % 2);
            Load(sim, "st_asm.in", 2, 6);
        }

        /// <summary>idle_stay: 가공·엣지 담당이 침대 하나를 조립·포장하고 나서 그 자리에 있는다.</summary>
        public static void IdleStay(Simulation sim)
        {
            Crew(sim, "st_cut", "st_edge");
            Load(sim, "st_asm.in", 2, 1);
        }

        /// <summary>edge_cart_consolidate: 엣지가 끝나 남은 완료 대차(3개)를 조립대 옆으로 옮기고, 합쳐도 한도 안이면 손으로 옮겨 담는다.</summary>
        public static void EdgeConsolidate(Simulation sim)
        {
            Crew(sim, "st_asm", "st_asm", "st_edge");
            for (int i = 0; i < 2; i++) StandAtTable(sim, sim.State.Workers[i], "st_asm", i);
            StandAtTable(sim, sim.State.Workers[2], "st_edge", 0);
            Load(sim, "st_asm.in", 2, 6);
            Load(sim, "st_edge.out", 2, 3);
        }

        /// <summary>출고 칸(x)마다 침대를 n개씩 쌓고 곧 픽업 트럭이 온다. 포장 담당 둘이 싣는다.</summary>
        static void TruckBeds(Simulation sim, int n, params int[] cells)
        {
            Crew(sim, "st_pack", "st_pack");
            var s = sim.State;
            var order = DebugScenarios.Accept(sim, DebugScenarios.AddOffer(sim, "client_a", "bed", cells.Length * n, 380, 1));
            s.Trucks.RemoveAll(t => t.OrderId == order.Id && t.Kind == TruckKind.Material);
            foreach (int x in cells)
            {
                var sp = sim.Spots.At(new GridPos(x, 6));
                var f = new FloorStack { SpotId = sp.Id, ProductId = "bed" };
                for (int i = 0; i < n; i++)
                {
                    var it = new Item { Id = s.NextItemId++, OrderId = order.Id, ProductId = "bed", StepIndex = sim.Data.Product("bed").Route.Length, PickupDay = order.PickupDay, State = ItemState.OnFloor, Location = sp.Id };
                    s.Items.Add(it);
                    f.Items.Add(it.Id);
                }
                s.FloorStacks.Add(f);
            }
        }

        /// <summary>outbound_front_first: 네 출고 칸 중 트럭에 가까운 칸부터 싣는다.</summary>
        public static void FrontFirst(Simulation sim) => TruckBeds(sim, 1, 4, 3, 2, 1);

        /// <summary>pair_formation_diagonal: 물건 위 칸에 대차가 있어 아래쪽 두 모서리(1·3)에 나란히 서서 든다.</summary>
        public static void FormationDiagonal(Simulation sim)
        {
            TruckBeds(sim, 1, 2);
            sim.State.Carts.Add(new Cart { Id = 100, Parked = true, ParkPos = new GridPos(2, 5) });
        }

        /// <summary>pair_formation_inline: 벽을 낀 길이라 앞뒤로 서서 가고, 앞선 사람은 뒷걸음으로 걷는다.</summary>
        public static void FormationInline(Simulation sim) => TruckBeds(sim, 1, 4);

        /// <summary>pair_formation_inline의 공장: 출고 칸 위쪽에 벽.</summary>
        public static void InlineData(DataSet d) => d.Factory("tier1").Walls = new[] { new GridPos(2, 5), new GridPos(3, 5), new GridPos(4, 5) };

        /// <summary>침대 qty개 주문의 자재를 내려놓고 공정마다 한 명씩 둔다.</summary>
        static void Batch(Simulation sim, int qty)
        {
            Crew(sim, "st_cut", "st_edge", "st_asm", "st_pack");
            sim.Enqueue(new DebugAddMaterialCommand("bed", qty, 30, -1));
            sim.ApplyCommands();
        }

        /// <summary>predict_cut: 담당 없는 둘 중 한 명이 자재를 싣고 오는 동안 다른 사람이 가공 자리에 먼저 가서 기다린다.</summary>
        public static void PredictCut(Simulation sim)
        {
            Crew(sim, null, null);
            var w = sim.State.Workers[1];
            w.X = w.PrevX = 8;
            w.Y = w.PrevY = 4;
            sim.Enqueue(new DebugAddMaterialCommand("bed", 4, 30, -1));
            sim.ApplyCommands();
        }

        /// <summary>predict_assemble: 엣지 담당이 엣지 대차를 조립대로 옮기는 동안 조립 담당 둘이 조립대에 먼저 와 있다.</summary>
        public static void PredictAssemble(Simulation sim)
        {
            Crew(sim, "st_edge", "st_asm", "st_asm");
            var s = sim.State;
            int[] xs = { 13, 8, 8 }, ys = { 3, 4, 8 };
            for (int i = 0; i < 3; i++)
            {
                s.Workers[i].X = s.Workers[i].PrevX = xs[i];
                s.Workers[i].Y = s.Workers[i].PrevY = ys[i];
            }
            Load(sim, "st_edge.out", 2, 4, true);
            var t = Logistics.FindFetchNow(s, sim.Context, WorkerOps.StationIndex(sim.Factory, "st_asm"));
            var edge = s.Workers[0];
            Logistics.Claim(s, edge, t);
            for (int y = 4; y <= 6; y++) edge.Path.Add(new GridPos(13, y)); // 조립 투입의 빈 대차를 잡으러 간다
            edge.TargetSpot = new GridPos(13, 6);
            edge.HasTargetSpot = true;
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
                case "batch_order4": return sim => Batch(sim, 4);
                case "batch_order20": return sim => Batch(sim, 20);
                case "predict_cut": return PredictCut;
                case "predict_assemble": return PredictAssemble;
                case "four_worker_cycle": return FourCycle;
                case "idle_stay": return IdleStay;
                case "edge_cart_consolidate": return EdgeConsolidate;
                case "outbound_front_first": return FrontFirst;
                case "pair_formation_diagonal": return FormationDiagonal;
                case "pair_formation_inline": return FormationInline;
                default: return Group;
            }
        }
    }
}
