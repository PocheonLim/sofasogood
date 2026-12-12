using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>M3 0부: 자재 트럭 도착 알림은 함께 온 자재를 모델별 총량으로 한 번에 알린다.</summary>
    public class M3SmallFixTests
    {
        [Test]
        public void MaterialTrucks_SameDay_OneNotice_TotalsPerModel()
        {
            var sim = OwnKit.Quiet(TestData.LoadReal(), workers: true);
            var s = sim.State;
            var storage = Stock.Model(s, "bed_storage");
            storage.Unlocked = true;
            RetailSystem.Launch(s, sim.Data, storage);
            double at = s.TotalDays + 0.05;
            foreach (var (model, qty) in new[] { ("bed_basic", 1), ("bed_basic", 2), ("bed_basic", 7), ("bed_storage", 4) })
            {
                var o = OwnKit.Retail(sim, model, qty, 5);
                s.Trucks.Add(new Truck { Id = s.NextTruckId++, Kind = TruckKind.Material, OrderId = o.Id, ArriveDay = at, Remaining = qty });
            }
            var arrivals = new List<TruckArrived>();
            var events = new List<SimEvent>();
            for (int i = 0; i < 4000 && s.Trucks.Any(t => t.Kind == TruckKind.Material); i++)
            {
                sim.Step(sim.Data.Config.SimStep);
                sim.DrainEvents(events);
                arrivals.AddRange(events.OfType<TruckArrived>().Where(e => e.Kind == TruckKind.Material));
                events.Clear();
            }
            Assert.IsFalse(s.Trucks.Any(t => t.Kind == TruckKind.Material), "두 모델 자재를 다 내렸다");
            Assert.AreEqual(1, arrivals.Count, "같은 날 온 자재는 알림 한 번 (뒤에 도크에 선 트럭은 다시 알리지 않는다)");
            var loads = arrivals[0].Loads.ToDictionary(l => l.ModelId, l => l.Qty);
            Assert.AreEqual(10, loads["bed_basic"]);
            Assert.AreEqual(4, loads["bed_storage"]);
        }
    }
}
