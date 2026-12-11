using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>캡처 시나리오와 디버그 키(F10)가 함께 쓰는 시작 상태 묶음.</summary>
    public static class DebugScenarios
    {
        /// <summary>테스트·캡처 시나리오용 4명 시작 배치 (M1.7R: 실제 새 게임은 config의 2명). 공정 순서대로 한 명씩.</summary>
        public static readonly string[] FourCrewAssignments = { "st_cut", "st_edge", "st_asm", "st_pack" };

        /// <summary>데이터의 시작 인원을 시나리오용 4명(가공·엣지·조립·포장)으로 바꾼다. 실제 데이터 파일은 그대로다.</summary>
        public static void UseFourCrew(DataSet d)
        {
            d.Config.StartWorkers = FourCrewAssignments.Length;
            d.Config.StartAssignments = (string[])FourCrewAssignments.Clone();
        }

        /// <summary>
        /// 주문 3개 분량의 자재를 내린다 (M1.6 주문·트럭이 생기기 전 임시: 가짜 주문 ID는 음수).
        /// 픽업일은 지금으로부터 12·14·16일 뒤.
        /// </summary>
        public static void AddSampleOrders(Simulation sim)
        {
            double today = sim.State.TotalDays;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 10, today + 12, -1));
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 8, today + 14, -2));
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, today + 16, -3));
        }

        /// <summary>
        /// 엣지 병목: 가공·엣지·조립·포장에 1명씩, 겸업 끔, 2인 작업인 침대 자재 20개.
        /// 엣지는 1명이라 3배 느려져 엣지 투입 대차와 가공 완료 대차가 가득 찬다 (파렛트 2개).
        /// </summary>
        public static void BottleneckEdge(Simulation sim)
        {
            var s = sim.State;
            var f = sim.Factory;
            foreach (var st in new[] { "st_asm" })
            {
                var rng = new Rng(s.Rng);
                s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, st, WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(f, st))));
                s.Rng = rng.State;
            }
            sim.Enqueue(new SetMultitaskCommand(false));
            sim.Enqueue(new DebugAddMaterialCommand("bed", 20, s.TotalDays + 14, -1));
        }

        /// <summary>
        /// 물류 흐름 (M1.5R): 시작 직원 3명 + 조립 1명, 주문 3개 분량 자재 파렛트 3개.
        /// 출고 바닥 쌓기(R.6) 전이라 출고 영역 4칸이 대차로 차면 막힌다 (막힘 장면).
        /// </summary>
        public static void LogisticsFlow(Simulation sim)
        {
            var s = sim.State;
            var rng = new Rng(s.Rng);
            s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, "st_asm", WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(sim.Factory, "st_asm"))));
            s.Rng = rng.State;
            AddSampleOrders(sim);
        }

        /// <summary>
        /// 2인 운반 (assembly_pair): 포장 담당을 조립으로 바꾸고 조립 담당 1명을 더해 조립 2명·포장 담당 없음.
        /// 엣지까지 끝난 침대 4개를 조립 투입 대차에 싣고 시작한다.
        /// </summary>
        public static void AssemblyPair(Simulation sim)
        {
            var s = sim.State;
            foreach (var w in s.Workers) if (w.Assignment == "st_pack") w.Assignment = "st_asm";
            var rng = new Rng(s.Rng);
            s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, "st_asm", WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(sim.Factory, "st_asm"))));
            s.Rng = rng.State;
            var cart = s.CartAt("st_asm.in");
            var route = sim.Data.Product("bed").Route;
            int step = 0;
            while (step < route.Length && route[step].Process != "assemble") step++;
            for (int i = 0; i < 4; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = step, PickupDay = 10 + i };
                s.Items.Add(it);
                ProductionOps.LoadOnto(s, sim.Data, cart, it);
            }
        }

        /// <summary>
        /// 출고 영역 거의 가득 (outbound_full): 협탁 바닥 더미 두 칸은 가득, 한 칸은 3개 모자람, 세워 둔 빈 대차는 치움.
        /// 포장 완료 대차는 가득 닫힘. 포장 담당이 끌고 가서 3개만 바닥에 내리고 나머지는 대차째 둔 뒤 포장이 막힌다.
        /// </summary>
        public static void OutboundFull(Simulation sim)
        {
            var s = sim.State;
            var d = sim.Data;
            var nightstand = d.Product("nightstand");
            int last = nightstand.Route.Length;
            int cap = nightstand.FloorStackCap;
            var spots = sim.Spots.Outbound;
            // 출고 칸에 세워 둔 빈 대차는 치운다 (뷰를 만들기 전에 부른다)
            foreach (var sp in spots)
            {
                var c = s.CartAt(sp.Id);
                if (c != null && c.IsEmpty) s.Carts.Remove(c);
            }
            int[] fill = { cap, cap, cap - 3 };
            for (int k = 0; k < fill.Length && k < spots.Count; k++)
            {
                var f = new FloorStack { SpotId = spots[k].Id, ProductId = "nightstand" };
                for (int i = 0; i < fill[k]; i++)
                {
                    var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "nightstand", StepIndex = last, PickupDay = 10, State = ItemState.OnFloor, Location = spots[k].Id };
                    s.Items.Add(it);
                    f.Items.Add(it.Id);
                }
                s.FloorStacks.Add(f);
            }
            var cart = s.CartAt("st_pack.out");
            int packed = nightstand.CartCapFor("packed");
            for (int i = 0; i < packed; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "nightstand", StepIndex = last, PickupDay = 10 };
                s.Items.Add(it);
                ProductionOps.LoadOnto(s, d, cart, it);
            }
            AddSampleOrders(sim);
        }

        /// <summary>역할 고정 S1 (role_s1): 시작 4명, 협탁 자재 8개만. 가공이 싣고 와서 가공 → 엣지가 가공 완료 자리 옆에서 기다렸다 맞바꿈 → 조립은 쉼.</summary>
        public static void RoleS1(Simulation sim)
        {
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, sim.State.TotalDays + 20, -1));
        }

        /// <summary>역할 고정 S2 (role_s2): 시작 4명, 엣지 완료 대차에 끝난 협탁 2개, 엣지 투입에 2개 남음. 조립이 2개를 가져가고 엣지는 계속 작업.</summary>
        public static void RoleS2(Simulation sim)
        {
            var s = sim.State;
            LoadItems(sim, s.CartAt("st_edge.out"), "nightstand", "assemble", 2);
            LoadItems(sim, s.CartAt("st_edge.in"), "nightstand", "edge", 2);
        }

        /// <summary>역할 고정 S3 (role_s3): 시작 4명 + 조립 1명. 조립 투입에 침대 1개. 조립 2명이 함께 들어 내려놓는 자리로, 포장이 가져간다.</summary>
        public static void RoleS3(Simulation sim)
        {
            var s = sim.State;
            var rng = new Rng(s.Rng);
            s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, "st_asm", WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(sim.Factory, "st_asm"))));
            s.Rng = rng.State;
            LoadItems(sim, s.CartAt("st_asm.in"), "bed", "assemble", 1);
        }

        /// <summary>정해 둔 제안을 바로 넣는다 (캡처용).</summary>
        internal static Offer AddOffer(Simulation sim, string client, string product, int qty, int fee, int lead)
        {
            var s = sim.State;
            var o = new Offer { Id = s.NextOfferId++, ClientId = client, ProductId = product, Qty = qty, UnitFee = fee, LeadDays = lead, CreatedDay = s.TotalDays, ExpireDay = s.TotalDays + sim.Data.Offers.OfferExpireDays };
            s.Offers.Add(o);
            return o;
        }

        /// <summary>수락한 것처럼 주문과 트럭을 만든다 (캡처용).</summary>
        internal static Order Accept(Simulation sim, Offer o)
        {
            sim.Enqueue(new AcceptOfferCommand(o.Id));
            sim.ApplyCommands();
            return sim.State.Orders[sim.State.Orders.Count - 1];
        }

        /// <summary>truck_unload: 첫 제안 대신 협탁 10개 주문을 수락. 다음 날 자재 트럭이 와서 가공 담당이 하역한다.</summary>
        public static void TruckUnload(Simulation sim)
        {
            sim.State.FirstOfferDone = true;
            Accept(sim, AddOffer(sim, "client_a", "nightstand", 10, 100, 24));
        }

        /// <summary>truck_load: 픽업일이 내일인 협탁 8개 주문, 완성품 8개가 출고 바닥 더미에 있다. 다음 날 픽업 트럭이 오고 포장 담당이 손으로 싣는다.</summary>
        public static void TruckLoad(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            var order = Accept(sim, AddOffer(sim, "client_a", "nightstand", 8, 100, 1));
            s.Trucks.RemoveAll(t => t.OrderId == order.Id && t.Kind == TruckKind.Material);
            int last = sim.Data.Product("nightstand").Route.Length;
            var spot = sim.Spots.Outbound[0];
            var f = new FloorStack { SpotId = spot.Id, ProductId = "nightstand" };
            for (int i = 0; i < 8; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = order.Id, ProductId = "nightstand", StepIndex = last, PickupDay = order.PickupDay, State = ItemState.OnFloor, Location = spot.Id };
                s.Items.Add(it);
                f.Items.Add(it.Id);
            }
            s.FloorStacks.Add(f);
        }

        /// <summary>truck_load_pair: 픽업일이 내일인 침대 3개 주문, 완성품 3개가 출고 바닥에 있다. 다음 날 트럭이 오고 둘이 하나씩 든다.</summary>
        public static void TruckLoadPair(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            var order = Accept(sim, AddOffer(sim, "client_a", "bed", 3, 380, 1));
            s.Trucks.RemoveAll(t => t.OrderId == order.Id && t.Kind == TruckKind.Material);
            int last = sim.Data.Product("bed").Route.Length, cap = sim.Data.Product("bed").FloorStackCap;
            FloorStack f = null;
            for (int i = 0; i < 3; i++)
            {
                if (f == null || f.Items.Count >= cap)
                {
                    f = new FloorStack { SpotId = sim.Spots.Outbound[s.FloorStacks.Count].Id, ProductId = "bed" };
                    s.FloorStacks.Add(f);
                }
                var it = new Item { Id = s.NextItemId++, OrderId = order.Id, ProductId = "bed", StepIndex = last, PickupDay = order.PickupDay, State = ItemState.OnFloor, Location = f.SpotId };
                s.Items.Add(it);
                f.Items.Add(it.Id);
            }
        }

        /// <summary>좁은 통로 시험장 (cart_block_clear, cart_cross): 공장 오른쪽에 벽으로 막은 방 둘과 한 칸 폭 통로 (x 17~19, y 4).</summary>
        public static void CorridorData(DataSet d)
        {
            var f = d.Factory("tier1");
            f.GridW = 22;
            var walls = new System.Collections.Generic.List<GridPos>();
            for (int y = 0; y < f.GridH; y++)
                for (int x = 14; x < f.GridW; x++)
                    if (x == 14 || (x >= 17 && x <= 19 && y != 4)) walls.Add(new GridPos(x, y));
            f.Walls = walls.ToArray();
        }

        /// <summary>push_pull: 양 끝이 막힌 한 칸 폭 길(x 16~20, y 4)에 옆 칸(18, 5) 하나.</summary>
        public static void PocketData(DataSet d)
        {
            var f = d.Factory("tier1");
            f.GridW = 22;
            var walls = new System.Collections.Generic.List<GridPos>();
            for (int y = 0; y < f.GridH; y++)
                for (int x = 14; x < f.GridW; x++)
                    if (!(y == 4 && x >= 16 && x <= 20) && !(x == 18 && y == 5)) walls.Add(new GridPos(x, y));
            f.Walls = walls.ToArray();
        }

        static Worker Only(Simulation sim, string stationId)
        {
            sim.State.FirstOfferDone = true;
            sim.State.Workers.RemoveAll(w => w.Assignment != stationId);
            return sim.State.Workers[0];
        }

        static void StandAt(Worker w, int x, int y)
        {
            w.X = w.PrevX = x;
            w.Y = w.PrevY = y;
        }

        /// <summary>swap_plan_a: 엣지 기계 5, 완료 대차 6(찬), 빈 대차 3, 조립 담당은 2 (키패드).</summary>
        public static void SwapPlanA(Simulation sim)
        {
            var s = sim.State;
            var w = Only(sim, "st_asm");
            var full = s.CartAt("st_edge.out");
            var empty = s.CartAt("st_asm.in");
            LoadItems(sim, full, "bed", "assemble", 3);
            full.Closed = true;
            var park = new GridPos(13, 2);
            Logistics.ParkCart(s, sim.Context, empty, park);
            StandAt(w, 12, 2);
            w.Task = new HaulTask { Id = s.NextTaskId++, Kind = HaulKind.Fetch, Wait = true, StationIndex = 2, SwapCartId = empty.Id, SourceSpot = "st_edge.out", TargetSpot = "st_asm.in", Phase = HaulPhase.FetchWait, ReturnPark = park, HasReturnPark = true };
            empty.ReservedBy = w.Task.Id;
        }

        /// <summary>batch_no_edge_worker: 가공 담당 1명만, 침대 자재 4개.</summary>
        public static void BatchNoEdge(Simulation sim)
        {
            Only(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("bed", 4, sim.State.TotalDays + 20));
            sim.ApplyCommands();
        }

        /// <summary>hand_carry_one: 가공 담당 1명만, 침대 자재 1개.</summary>
        public static void HandCarryOne(Simulation sim)
        {
            Only(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("bed", 1, sim.State.TotalDays + 20));
            sim.ApplyCommands();
        }

        /// <summary>hand_carry_few: 엣지 담당 1명만, 가공 완료 대차에 침대 부품 2개.</summary>
        public static void HandCarryFew(Simulation sim)
        {
            Only(sim, "st_edge");
            LoadItems(sim, sim.State.CartAt("st_cut.out"), "bed", "edge", 2);
        }

        /// <summary>pack_to_outbound: 포장 담당 2명, 포장이 막 끝나는 침대 1개.</summary>
        public static void PackToOutbound(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            s.Multitask = false;
            s.Workers.RemoveAll(x => x.Assignment != "st_pack" && x.Assignment != "st_asm");
            var ops = sim.Factory.Stations[3].OperatorSpots;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                s.Workers[i].Assignment = "st_pack";
                StandAt(s.Workers[i], ops[i].X, ops[i].Y);
            }
            var st = s.Stations[3];
            var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = 3, PickupDay = s.TotalDays + 10, State = ItemState.InProcess, Location = st.Id };
            s.Items.Add(it);
            st.Current = it.Id;
            st.Progress = 0.9;
        }

        /// <summary>truck_priority: 4명이 침대를 만들며 나르는 중에 (자재 6개) 다음 날 픽업 트럭이 온다.</summary>
        public static void TruckPriority(Simulation sim)
        {
            TruckLoadPair(sim);
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, sim.State.TotalDays + 20));
            sim.ApplyCommands();
        }

        /// <summary>detour_fix: 포장대에 협탁이 있고 포장 담당은 포장대 오른쪽 아래에 서 있다.</summary>
        public static void Detour(Simulation sim)
        {
            var s = sim.State;
            var w = Only(sim, "st_pack");
            s.Multitask = false;
            StandAt(w, 9, 7);
            var st = s.Stations[3];
            var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "nightstand", StepIndex = 3, PickupDay = s.TotalDays + 10, State = ItemState.InProcess, Location = st.Id };
            s.Items.Add(it);
            st.Current = it.Id;
            foreach (var drop in sim.Spots.StationDrops[2])
            {
                // 내려놓는 자리에 완성품이 놓여 있어 가운데로는 못 지나간다
                var d = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "nightstand", StepIndex = 3, PickupDay = s.TotalDays + 10, State = ItemState.OnDropSpot, Location = drop.Id };
                s.Items.Add(d);
                s.Drop(drop.Id).Items.Add(d.Id);
            }
        }

        /// <summary>시험장에 대차(ID 100부터)와 직원만 둔다.</summary>
        public static void Corridor(Simulation sim, GridPos[] carts, GridPos[] workers)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            s.Workers.Clear();
            for (int i = 0; i < carts.Length; i++) s.Carts.Add(new Cart { Id = 100 + i, Parked = true, ParkPos = carts[i] });
            var rng = new Rng(s.Rng);
            foreach (var p in workers)
            {
                var w = WorkerOps.CreateRandom(s, sim.Data, rng, null, p);
                w.Stamina = 50;
                s.Workers.Add(w);
            }
            s.Rng = rng.State;
        }

        /// <summary>시험장을 화면 가운데에 둔다.</summary>
        public static void CorridorCamera(Boot b)
        {
            b.CameraController.SetZoom(0);
            b.CameraController.CenterOn(SofaSoGood.Unity.View.IsoMapper.GridToWorld(18, 4));
        }

        /// <summary>early_pickup (M1.7R): 픽업일이 20일 뒤인 협탁 6개 주문의 완성품이 이미 출고 바닥에 모여 있다 → 납품 준비 완료, 다음 날 픽업 트럭이 와서 싣고 바로 입금.</summary>
        public static void EarlyPickup(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            var order = Accept(sim, AddOffer(sim, "client_a", "nightstand", 6, 100, 20));
            s.Trucks.RemoveAll(t => t.OrderId == order.Id && t.Kind == TruckKind.Material);
            int last = sim.Data.Product("nightstand").Route.Length;
            var spot = sim.Spots.Outbound[0];
            var f = new FloorStack { SpotId = spot.Id, ProductId = "nightstand" };
            for (int i = 0; i < 6; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = order.Id, ProductId = "nightstand", StepIndex = last, PickupDay = order.PickupDay, State = ItemState.OnFloor, Location = spot.Id };
                s.Items.Add(it);
                f.Items.Add(it.Id);
            }
            s.FloorStacks.Add(f);
        }

        /// <summary>ui_save (M1.10): 2월 1주까지 진행한 것처럼 날짜·현금·주문을 채운다 (저장 창에 보일 정보).</summary>
        public static void UiSave(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            var cfg = sim.Data.Config;
            s.TotalDays = cfg.DaysPerWeek * cfg.WeeksPerMonth + 2.4;
            s.SimTime = s.TotalDays * cfg.SecondsPerDay;
            s.Cash = 7240;
        }

        /// <summary>
        /// 침대 공장 장면 (bed_*): 시작 4명(가공·엣지·조립·포장), 침대 자재 6개. 시드 1로 정해진 흐름이라 캡처 시각으로 장면을 고른다
        /// (자재 싣기 → 엣지 담당이 미리 싣기 → 둘이 조립 → 둘이 내려놓기 → 둘이 포장대에 올리기 → 둘이 포장 완료품 내려놓기).
        /// </summary>
        public static void BedFlow(Simulation sim)
        {
            sim.State.FirstOfferDone = true;
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, 10));
            sim.ApplyCommands();
        }

        /// <summary>layout_overview: 침대 공장 배치 전체 (자재 파렛트·대차·내려놓는 자리·출고 더미가 다 보이게 조금 채운다).</summary>
        public static void LayoutOverview(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            sim.Enqueue(new DebugAddMaterialCommand("bed", 9, 10));
            sim.ApplyCommands();
            var drop = sim.Spots.StationDrops[2][0];
            for (int k = 0; k < 2; k++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = 3, PickupDay = s.TotalDays + 10, State = ItemState.OnDropSpot, Location = drop.Id };
                s.Items.Add(it);
                s.Drop(drop.Id).Items.Add(it.Id);
            }
            var cell = sim.Spots.Outbound[0];
            var stack = new FloorStack { SpotId = cell.Id, ProductId = "bed" };
            for (int k = 0; k < 2; k++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = sim.Data.Product("bed").Route.Length, PickupDay = s.TotalDays + 10, State = ItemState.OnFloor, Location = cell.Id };
                s.Items.Add(it);
                stack.Items.Add(it.Id);
            }
            s.FloorStacks.Add(stack);
        }

        /// <summary>breakdown_auto: 침대 자재를 넣고 가공 기계를 고장 낸다 (수리 기사는 자동으로 온다).</summary>
        public static void Breakdown(Simulation sim)
        {
            sim.State.FirstOfferDone = true;
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, 20));
            sim.Enqueue(new DebugBreakStationCommand("st_cut"));
            sim.ApplyCommands();
        }

        /// <summary>ui_orders: 제안 3개(수락 가능), 진행 주문 2개(하나는 늦음).</summary>
        public static void UiOrders(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            s.TotalDays = 6.2;
            AddOffer(sim, "client_a", "nightstand", 8, 100, 22);
            AddOffer(sim, "client_b", "bed", 4, 210, 28);
            AddOffer(sim, "client_a", "bookshelf", 6, 120, 20);
            var a = Accept(sim, AddOffer(sim, "client_b", "bookshelf", 6, 130, 25));
            a.Delivered = 0;
            var late = Accept(sim, AddOffer(sim, "client_a", "nightstand", 10, 90, 4));
            late.PickupDay = 4;
            late.Delivered = 6;
            late.State = OrderState.Late;
            s.Trucks.Clear();
        }

        /// <summary>settlement: 1월 마지막 날 끝 무렵, 이번 달 매출 3,200.</summary>
        public static void Settlement(Simulation sim)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            s.TotalDays = sim.Data.Config.DaysPerWeek * sim.Data.Config.WeeksPerMonth - 0.08;
            s.MonthRevenue = 3200;
            s.Cash += 3200;
        }

        /// <summary>S4 (role_s4): 가공 담당 1명만, 협탁 자재 8개. 혼자 가공 → 엣지 → 조립 → 포장 → 출고까지.</summary>
        public static void RoleS4(Simulation sim)
        {
            sim.State.Workers.RemoveAll(w => w.Assignment != "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, sim.State.TotalDays + 20, -1));
        }

        /// <summary>
        /// S5 (role_s5): 키패드 동선 두 장면을 한 화면에. 엣지 담당은 가공 완료 자리(7)의 찬 대차를 엣지 투입 자리(8) 쪽에서 잡아 9로 걸으며 놓고,
        /// 포장 담당은 내려놓는 자리(5)의 물건을 위 칸(8)에서 집어 포장대(4) 옆 7로 돌아온다. 엣지·포장 담당만 둔다.
        /// </summary>
        public static void RoleS5(Simulation sim)
        {
            var s = sim.State;
            s.Multitask = false;
            s.Workers.RemoveAll(w => w.Assignment != "st_edge" && w.Assignment != "st_pack");
            var edgeIn = s.CartAt("st_edge.in");
            if (edgeIn != null) { s.Carts.Remove(edgeIn); }
            LoadItems(sim, s.CartAt("st_cut.out"), "nightstand", "edge", 2);
            var table = sim.Factory.Stations[3].Pos;
            var drop = sim.Spots.At(new GridPos(table.X + 1, table.Y));
            var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "nightstand", StepIndex = 3, PickupDay = s.TotalDays + 10, State = ItemState.OnDropSpot, Location = drop.Id };
            s.Items.Add(it);
            s.Drop(drop.Id).Items.Add(it.Id);
        }

        /// <summary>대차에 nextProcess 공정을 기다리는 아이템 n개를 싣는다 (시작 상태 꾸미기용).</summary>
        static void LoadItems(Simulation sim, Cart cart, string product, string nextProcess, int n)
        {
            var s = sim.State;
            var route = sim.Data.Product(product).Route;
            int step = 0;
            while (step < route.Length && route[step].Process != nextProcess) step++;
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = product, StepIndex = step, PickupDay = s.TotalDays + 10 + i };
                s.Items.Add(it);
                ProductionOps.LoadOnto(s, sim.Data, cart, it);
            }
        }

        /// <summary>담당이 stationId인 첫 직원 ID. 없으면 -1.</summary>
        public static int FindWorkerAt(Simulation sim, string stationId)
        {
            foreach (var w in sim.State.Workers) if (w.Assignment == stationId) return w.Id;
            return -1;
        }
    }
}
