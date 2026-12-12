using System;
using System.Collections.Generic;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>자사 모델 도매·완성품 구역·일 고르기 캡처 시나리오 (M2R, docs/specs/M2.md 14장).</summary>
    public static class OwnModelScenarios
    {
        /// <summary>시나리오를 등록한다.</summary>
        public static void Register(Action<CaptureScenario> add)
        {
            add(new CaptureScenario { Id = "orders_simple", RealStart = true, Setup = OrdersSimple, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 1f, 6f } });
            add(new CaptureScenario { Id = "model_panel_simple", RealStart = true, Setup = ModelPanel, ViewSetup = b => b.Models.SetVisible(true), ShotSeconds = new[] { 1f } });
            add(new CaptureScenario
            {
                Id = "finished_zone", RealStart = true, Setup = FinishedZone, ViewSetup = b => b.Orders.SetVisible(true),
                Script = new[] { new ScriptStep(3f, b => b.Models.SetVisible(true)) },
                ShotSeconds = new[] { 1f, 4f },
            });
            add(new CaptureScenario { Id = "nearest_cart_unload", RealStart = true, Setup = NearestCartUnload, ShotSeconds = new[] { 4f, 9f, 13f, 18f } });
            add(new CaptureScenario { Id = "priority_finish_first", RealStart = true, Setup = PriorityFinishFirst, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 2f, 12f, 25f, 40f } });
            add(new CaptureScenario { Id = "group_together", Setup = GroupTogether, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 2f, 20f, 40f, 60f } });
            add(new CaptureScenario { Id = "team_cycle_real", RealStart = true, SpeedIndex = 2, Setup = TeamCycleReal, ShotSeconds = new[] { 40f, 55f, 70f, 85f } });
            // M2R2
            add(new CaptureScenario { Id = "stack_same_model", RealStart = true, SpeedIndex = 1, Setup = StackSameModel, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 1f, 8f, 16f, 24f } });
            add(new CaptureScenario { Id = "material_pool_unload", RealStart = true, SpeedIndex = 1, Setup = MaterialPoolUnload, ShotSeconds = new[] { 3f, 10f, 18f, 26f } });
            add(new CaptureScenario { Id = "model_colors", RealStart = true, Setup = ModelColors, ViewSetup = b => b.Models.SetVisible(true), ShotSeconds = new[] { 1f } });
            add(new CaptureScenario { Id = "orders_by_retailer", RealStart = true, Setup = OrdersByRetailer, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 1f } });
            // M4
            add(new CaptureScenario { Id = "retailer_tab", RealStart = true, Setup = RetailerTab, ViewSetup = b => b.Retailers.SetVisible(true), ShotSeconds = new[] { 1f } });
            add(new CaptureScenario
            {
                Id = "demand_growth_month4", RealStart = true, Setup = DemandGrowthMonth4, ViewSetup = b => b.Orders.SetVisible(true),
                Script = new[] { new ScriptStep(3f, b => b.Retailers.SetVisible(true)) },
                ShotSeconds = new[] { 1f, 4f },
            });
            add(new CaptureScenario { Id = "hire_comment", RealStart = true, SpeedIndex = 2, Setup = HireComment, ShotSeconds = new[] { 2f, 4f } });
            // M3 0부
            add(new CaptureScenario { Id = "truck_toast_total", RealStart = true, SpeedIndex = 1, Setup = TruckToastTotal, ShotSeconds = new[] { 1.5f, 3f } });
            add(new CaptureScenario { Id = "orders_two_models", RealStart = true, Setup = OrdersByRetailer, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 1f } });
            add(new CaptureScenario { Id = "retailer_tab_scroll", RealStart = true, Setup = RetailerTab, ViewSetup = b => b.Retailers.SetVisible(true), ShotSeconds = new[] { 1f } });
        }

        /// <summary>같은 날 자재 트럭: 기본형 1+2+7개와 수납형 4개 → 알림 "기본형 침대 10개 · 수납형 침대 4개", 트럭 위 "자재 10".</summary>
        static void TruckToastTotal(Simulation sim)
        {
            Quiet(sim);
            Open(sim, "bed_storage");
            var s = sim.State;
            double at = s.TotalDays + 0.05;
            foreach (var (shop, model, qty) in new[] { ("shop_sunny", "bed_basic", 1), ("shop_maru", "bed_basic", 2), ("shop_sunny", "bed_basic", 7), ("shop_maru", "bed_storage", 4) })
            {
                var o = AddRetail(sim, shop, model, qty, 5);
                s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = o.Id, ArriveDay = at, Remaining = qty });
            }
        }

        /// <summary>거래처 탭: 관계 단계가 다른 가구점들, 실적, 경리 실장 코멘트, 잠긴 가구점.</summary>
        static void RetailerTab(Simulation sim)
        {
            Quiet(sim);
            Open(sim, "bed_storage");
            var s = sim.State;
            s.OrdersDone = 14;
            void Set(string id, double rel, long revenue, int done, int onTime, string model, int qty, string comment)
            {
                var r = Stock.Retailer(s, id);
                r.Open = true;
                r.Relation = rel;
                r.Revenue = revenue;
                r.Done = done;
                r.OnTime = onTime;
                r.LastOrderDay = Stock.Today(s);
                r.LastOrderModel = model;
                r.LastOrderQty = qty;
                r.CommentKey = comment;
            }
            Set("shop_sunny", 88, 12400, 8, 8, "bed_basic", 2, "clerk.retailer.stage_up.3");
            Set("shop_maru", 62, 7900, 5, 4, "bed_storage", 2, "clerk.retailer.stage_up.2");
            Set("shop_dalbit", 24, 2100, 2, 0, "bed_basic", 1, "clerk.retailer.late");
        }

        /// <summary>실제 새 게임을 2명으로 4월 중순까지 돌린다: 가구점이 늘어 주문이 빠듯해진 모습.</summary>
        static void DemandGrowthMonth4(Simulation sim)
        {
            var d = sim.Data;
            int steps = (int)Math.Round((Core.Model.Calendar.DaysPerMonth(d.Config) * 3 + 14) * d.Config.SecondsPerDay / d.Config.SimStep);
            for (int i = 0; i < steps; i++) sim.Step(d.Config.SimStep);
            sim.DrainEvents(new List<SimEvent>());
        }

        /// <summary>주문이 밀려 경리 실장이 고용을 권하는 팝업 (다음 날 시작에 뜬다).</summary>
        static void HireComment(Simulation sim)
        {
            Quiet(sim);
            sim.State.HireAdvised = false;
            AddRetail(sim, "shop_sunny", "bed_basic", 2, 4);
            AddRetail(sim, "shop_sunny", "bed_basic", 2, 5);
            AddRetail(sim, "shop_maru", "bed_basic", 2, 4);
            AddRetail(sim, "shop_maru", "bed_basic", 2, 5);
        }

        /// <summary>모델을 열고 라인업에 올린다 (캡처용).</summary>
        static void Open(Simulation sim, string model)
        {
            var m = Stock.Model(sim.State, model);
            m.Unlocked = true;
            RetailSystem.Launch(sim.State, sim.Data, m);
        }

        /// <summary>1개·2개 주문의 포장품 3개가 포장 완료 대차에 있다 → 완성품 구역 앞 칸에 한 더미 3개 (트럭은 1·2개씩).</summary>
        static void StackSameModel(Simulation sim)
        {
            Quiet(sim);
            var a = AddRetail(sim, "shop_sunny", "bed_basic", 1, 3);
            var b = AddRetail(sim, "shop_maru", "bed_basic", 2, 4);
            int steps = sim.Data.Product("bed_basic").Route.Length;
            Load(sim, "st_pack.out", a, "bed_basic", steps, 1);
            Load(sim, "st_pack.out", b, "bed_basic", steps, 2);
        }

        /// <summary>같은 자재 주문 1+2+7개가 함께 도착 → 대차 8+2. 다른 모델 4개 → 대차 하나.</summary>
        static void MaterialPoolUnload(Simulation sim)
        {
            Quiet(sim);
            Open(sim, "bed_storage");
            var s = sim.State;
            double at = s.TotalDays + 0.1;
            foreach (var (shop, qty) in new[] { ("shop_sunny", 1), ("shop_maru", 2), ("shop_sunny", 7) })
            {
                var o = AddRetail(sim, shop, "bed_basic", qty, 5);
                s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = o.Id, ArriveDay = at, Remaining = qty });
            }
            var st = AddRetail(sim, "shop_maru", "bed_storage", 4, 6);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = st.Id, ArriveDay = at + 0.3, Remaining = 4 });
        }

        /// <summary>세 모델의 자재·반제품·완성품을 늘어놓고 모델 패널의 색 칩을 본다.</summary>
        static void ModelColors(Simulation sim)
        {
            Quiet(sim);
            Open(sim, "bed_storage");
            Open(sim, "bed_drawer");
            sim.State.Workers.Clear(); // 그대로 멈춘 모습을 찍는다
            var models = new[] { "bed_basic", "bed_storage", "bed_drawer" };
            var s = sim.State;
            int steps = sim.Data.Product("bed_basic").Route.Length;
            var basic = AddRetail(sim, "shop_sunny", "bed_basic", 3, 4);
            var storage = AddRetail(sim, "shop_maru", "bed_storage", 3, 4);
            var drawer = AddRetail(sim, "shop_maru", "bed_drawer", 3, 5);
            var orders = new[] { basic, storage, drawer };
            Load(sim, "st_cut.in", basic, "bed_basic", 0, 2);
            Load(sim, "st_cut.out", storage, "bed_storage", 1, 2);
            Load(sim, "st_edge.out", drawer, "bed_drawer", 2, 2);
            for (int k = 0; k < models.Length; k++)
            {
                var spot = sim.Spots.Outbound[k];
                for (int i = 0; i < 2 + k; i++) Logistics.PutOnFloor(s, spot, NewItem(sim, orders[k], models[k], steps));
            }
        }

        /// <summary>가구점별 한 줄: 해바라기(두 모델 주문 2건 합침), 마루(1건, 늦음), 진행 주문 없는 가구점.</summary>
        static void OrdersByRetailer(Simulation sim)
        {
            Quiet(sim);
            Open(sim, "bed_storage");
            var s = sim.State;
            AddRetail(sim, "shop_sunny", "bed_basic", 2, 3);
            AddRetail(sim, "shop_sunny", "bed_storage", 1, 5);
            AddRetail(sim, "shop_maru", "bed_storage", 2, 2);
            PutFinished(sim, "bed_basic", 1);
            var dalbit = Stock.Retailer(s, "shop_dalbit");
            dalbit.Open = true;
            dalbit.LastDoneDay = Stock.Today(s);
        }

        /// <summary>가구점이 새 주문을 내지 않고 기본 보유량도 채우지 않게 한다 (시나리오가 주문을 직접 넣는다).</summary>
        static void Quiet(Simulation sim)
        {
            foreach (var r in sim.State.Retailers) r.NextOrderWeek = int.MaxValue;
            foreach (var m in sim.State.Models) m.BaseStock = 0;
            sim.State.HireAdvised = true; // 시나리오가 넣은 주문으로 고용 권유 팝업이 떠 화면을 가리지 않게 (hire_comment만 켠다)
            sim.DrainEvents(new List<SimEvent>());
        }

        static Order AddRetail(Simulation sim, string client, string model, int qty, int weeks)
        {
            var s = sim.State;
            var d = sim.Data;
            var def = d.Retail.Retailer(client);
            var o = new Order
            {
                Id = s.NextOrderId++, Kind = OrderKind.Retail, ClientId = client, ProductId = model, Qty = qty,
                UnitFee = Stock.Price(d, Stock.Model(s, model), def.PriceMultiplier), AcceptedDay = s.TotalDays,
                PickupDay = (Stock.Week(s, d) + weeks) * d.Config.DaysPerWeek, State = OrderState.Active,
            };
            s.Orders.Add(o);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = o.Id, ArriveDay = o.PickupDay });
            return o;
        }

        static Item NewItem(Simulation sim, Order o, string model, int step)
        {
            var s = sim.State;
            var it = new Item { Id = s.NextItemId++, OrderId = o?.Id ?? 0, ProductId = model, StepIndex = step, PickupDay = o?.PickupDay ?? Stock.NoDue };
            s.Items.Add(it);
            return it;
        }

        /// <summary>자리의 대차에 단계 step의 물건을 n개까지 싣는다. 실은 수.</summary>
        static int Load(Simulation sim, string spotId, Order o, string model, int step, int n)
        {
            var s = sim.State;
            var c = s.CartAt(spotId);
            int put = 0;
            while (c != null && put < n)
            {
                var it = NewItem(sim, o, model, step);
                if (ProductionOps.CanLoad(s, sim.Data, c, it) != null) { s.Items.Remove(it); s.NextItemId--; break; }
                ProductionOps.LoadOnto(s, sim.Data, c, it);
                put++;
            }
            return put;
        }

        /// <summary>완성품 구역 바닥에 완성품을 놓는다 (다음 스텝에 주문에 배정되거나 재고가 된다).</summary>
        static void PutFinished(Simulation sim, string model, int n)
        {
            var s = sim.State;
            int steps = sim.Data.Product(model).Route.Length;
            var spot = sim.Spots.Outbound[0];
            for (int i = 0; i < n; i++) Logistics.PutOnFloor(s, spot, NewItem(sim, null, model, steps));
        }

        static void OrdersSimple(Simulation sim)
        {
            Quiet(sim);
            var a = AddRetail(sim, "shop_sunny", "bed_basic", 2, 4);
            AddRetail(sim, "shop_maru", "bed_basic", 1, 5);
            AddRetail(sim, "shop_sunny", "bed_basic", 2, 5);
            PutFinished(sim, "bed_basic", 1);
            sim.Enqueue(new GroupOrdersCommand(a.Id + 1, a.Id + 2));
        }

        static void ModelPanel(Simulation sim)
        {
            Quiet(sim);
            var s = sim.State;
            s.OrdersDone = 6;
            var basic = Stock.Model(s, "bed_basic");
            basic.BaseStock = sim.Data.Business.Stock.BaseStockDefault;
            basic.Sold = 9;
            var sunny = Stock.Retailer(s, "shop_sunny");
            sunny.Relation = 64;
            sunny.Sold = 6;
            Stock.Retailer(s, "shop_maru").Sold = 3;
            PutFinished(sim, "bed_basic", 2);
            AddRetail(sim, "shop_sunny", "bed_basic", 2, 4);
        }

        static void FinishedZone(Simulation sim)
        {
            Quiet(sim);
            AddRetail(sim, "shop_sunny", "bed_basic", 2, 3);
            AddRetail(sim, "shop_maru", "bed_basic", 1, 4);
            PutFinished(sim, "bed_basic", 5); // 1순위 2개 + 2순위 1개 배정, 남는 2개는 재고
        }

        static void NearestCartUnload(Simulation sim)
        {
            Quiet(sim);
            var s = sim.State;
            var o = AddRetail(sim, "shop_sunny", "bed_basic", 3, 4);
            s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = o.Id, ArriveDay = s.TotalDays + 0.2, Remaining = 3 });
        }

        static void PriorityFinishFirst(Simulation sim)
        {
            Quiet(sim);
            var first = AddRetail(sim, "shop_sunny", "bed_basic", 7, 3);
            var second = AddRetail(sim, "shop_maru", "bed_basic", 3, 4);
            // 1순위 침대 7개: 엣지까지 끝나 조립을 기다린다 (조립 투입 대차 → 엣지 완료 대차)
            int left = 7 - Load(sim, "st_asm.in", first, "bed_basic", 2, 7);
            left -= Load(sim, "st_edge.out", first, "bed_basic", 2, left);
            if (left > 0) Load(sim, "st_cut.out", first, "bed_basic", 1, left);
            // 2순위 자재는 파렛트에 (가공이 기다린다)
            sim.Enqueue(new DebugAddMaterialCommand("bed_basic", 3, second.PickupDay, second.Id));
        }

        static void GroupTogether(Simulation sim)
        {
            Quiet(sim);
            var a = AddRetail(sim, "shop_sunny", "bed_basic", 2, 4);
            var b = AddRetail(sim, "shop_maru", "bed_basic", 2, 5);
            sim.Enqueue(new DebugAddMaterialCommand("bed_basic", 2, a.PickupDay, a.Id));
            sim.Enqueue(new DebugAddMaterialCommand("bed_basic", 2, b.PickupDay, b.Id));
            sim.Enqueue(new GroupOrdersCommand(a.Id, b.Id));
        }

        static void TeamCycleReal(Simulation sim)
        {
            // 실제 게임 조건 (가구점 주문·자재 트럭·순위 그대로) + 조립 2명·포장 2명 담당
            var s = sim.State;
            var rng = new Rng(s.Rng);
            s.Workers.Clear();
            foreach (var st in new[] { "st_asm", "st_asm", "st_pack", "st_pack" })
                s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, st, WorkerSystem.FreeTileNear(s, sim.Context.Map, WorkerOps.HomeSpot(sim.Factory, st))));
            s.Rng = rng.State;
            var extra = AddRetail(sim, "shop_maru", "bed_basic", 3, 4);
            sim.Enqueue(new DebugAddMaterialCommand("bed_basic", 3, extra.PickupDay, extra.Id));
        }
    }
}
