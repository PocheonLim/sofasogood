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
        }

        /// <summary>가구점이 새 주문을 내지 않고 기본 보유량도 채우지 않게 한다 (시나리오가 주문을 직접 넣는다).</summary>
        static void Quiet(Simulation sim)
        {
            foreach (var r in sim.State.Retailers) r.NextOrderWeek = int.MaxValue;
            foreach (var m in sim.State.Models) m.BaseStock = 0;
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
