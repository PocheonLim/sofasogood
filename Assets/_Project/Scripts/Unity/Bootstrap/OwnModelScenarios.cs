using System;
using System.Collections.Generic;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>자사 모델·재고 캡처 시나리오 (M2).</summary>
    public static class OwnModelScenarios
    {
        const double Never = 100000;

        /// <summary>시나리오를 등록한다.</summary>
        public static void Register(Action<CaptureScenario> add)
        {
            add(new CaptureScenario { Id = "model_list", Setup = ModelList, ViewSetup = b => b.Models.SetVisible(true), ShotSeconds = new[] { 1f } });
            add(new CaptureScenario { Id = "retailer_order", Setup = RetailerOrder, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 1f, 12f, 24f, 34f } });
            add(new CaptureScenario { Id = "restock_job", SpeedIndex = 2, Setup = RestockJob, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 1f, 8f, 45f, 110f } });
            add(new CaptureScenario { Id = "priority_mixed", Setup = PriorityMixed, ViewSetup = b => b.Orders.SetVisible(true), ShotSeconds = new[] { 1f } });
            add(new CaptureScenario { Id = "material_purchase", Setup = MaterialPurchase, ShotSeconds = new[] { 10.6f, 20.6f, 25f } });
            add(new CaptureScenario { Id = "unlock_notice", Setup = UnlockNotice, ShotSeconds = new[] { 10.6f } });
            add(new CaptureScenario
            {
                Id = "save_migration", RealStart = true, SavePath = "Assets/Tests/EditMode/Fixtures/save_v1.json",
                ViewSetup = b => b.Models.SetVisible(true),
                Script = new[] { new ScriptStep(14f, b => b.News.Close()) },
                ShotSeconds = new[] { 1f, 13f, 20f }, // 불러온 직후(아직 안 열림) · 하루 안에 해금 알림 · 닫은 뒤
            });
        }

        static void Open(Simulation sim, bool all)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            RetailSystem.Open(s, sim.Context);
            foreach (var m in s.Models)
                if (all) { m.Unlocked = true; RetailSystem.Launch(s, sim.Data, m); }
            foreach (var r in s.Retailers)
            {
                if (all) r.Open = true;
                r.NextOrderDay = Never;
            }
            sim.DrainEvents(new List<SimEvent>()); // 해금 팝업은 띄우지 않는다
        }

        static void PutStock(Simulation sim, string model, int n)
        {
            var s = sim.State;
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, ProductId = model, StepIndex = sim.Data.Product(model).Route.Length };
                s.Items.Add(it);
                Logistics.PutOnFloor(s, Stock.SpotFor(s, sim.Context, model), it);
            }
        }

        static void NoRestock(Simulation sim)
        {
            foreach (var m in sim.State.Models) sim.Enqueue(new SetTargetStockCommand(m.ModelId, 0));
        }

        static void AddOrder(Simulation sim, OrderKind kind, string client, string product, int qty, int due, int fee)
        {
            var s = sim.State;
            var o = new Order { Id = s.NextOrderId++, Kind = kind, ClientId = client, ProductId = product, Qty = qty, UnitFee = fee, PickupDay = due, State = OrderState.Active };
            s.Orders.Add(o);
            if (kind != OrderKind.Restock) s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Pickup, OrderId = o.Id, ArriveDay = due });
        }

        static void ModelList(Simulation sim)
        {
            Open(sim, false);
            var s = sim.State;
            var basic = Stock.Model(s, "bed_basic");
            var storage = Stock.Model(s, "bed_storage");
            storage.Unlocked = true;
            storage.Freshness = 0.96;
            basic.Freshness = 0.9;
            RetailSystem.Launch(s, sim.Data, storage);
            s.OwnSold = basic.Sold = 5;
            var sunny = Stock.Retailer(s, "shop_sunny");
            sunny.Relation = 64;
            sunny.Sold = 5;
            Stock.Retailer(s, "shop_maru").Open = true;
            PutStock(sim, "bed_basic", 3);
            PutStock(sim, "bed_storage", 1);
            AddOrder(sim, OrderKind.Retail, "shop_sunny", "bed_basic", 1, 7, 880);
            sim.Enqueue(new SetTargetStockCommand("bed_storage", 4));
        }

        static void RetailerOrder(Simulation sim)
        {
            Open(sim, true);
            NoRestock(sim);
            PutStock(sim, "bed_basic", 4);
            PutStock(sim, "bed_storage", 2);
            PutStock(sim, "bed_drawer", 1);
            AddOrder(sim, OrderKind.Retail, "shop_sunny", "bed_basic", 2, 8, 980);
            AddOrder(sim, OrderKind.Retail, "shop_maru", "bed_storage", 1, 10, 1160);
        }

        static void RestockJob(Simulation sim)
        {
            Open(sim, false);
            PutStock(sim, "bed_basic", 1);
            sim.Enqueue(new SetTargetStockCommand("bed_basic", 4));
            AddOrder(sim, OrderKind.Retail, "shop_sunny", "bed_basic", 2, 14, 980);
        }

        static void PriorityMixed(Simulation sim)
        {
            Open(sim, true);
            NoRestock(sim);
            PutStock(sim, "bed_basic", 1);
            AddOrder(sim, OrderKind.Subcontract, "client_a", "bed", 4, 9, 440);
            AddOrder(sim, OrderKind.Subcontract, "client_b", "bed", 6, 18, 430);
            AddOrder(sim, OrderKind.Retail, "shop_dalbit", "bed_drawer", 2, 13, 1420);
            AddOrder(sim, OrderKind.Restock, null, "bed_drawer", 4, Stock.NoDue, 0);
            AddOrder(sim, OrderKind.Restock, null, "bed_basic", 4, Stock.NoDue, 0);
        }

        static void MaterialPurchase(Simulation sim)
        {
            Open(sim, false);
            sim.Enqueue(new SetTargetStockCommand("bed_basic", 6));
        }

        static void UnlockNotice(Simulation sim)
        {
            sim.State.FirstOfferDone = true;
            sim.State.DeliveredSubcontract = sim.Data.Business.Unlock.DeliveredSubcontract;
        }
    }
}
