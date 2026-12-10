using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>조립 → 내려놓는 자리 → 포장 작업자가 들어 와서 포장 (M1.5R.5).</summary>
    public class AssemblyDropTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation NewSim()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            return sim;
        }

        [Test]
        public void DropSpot_StacksUpToCap_ThenNextSpot()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm", craft: 100);
            int cap = _data.Product("nightstand").AssembledStackCap;
            var items = SimTestKit.PutOnInput(sim, "st_asm", cap + 1);
            Assert.Greater(SimTestKit.RunUntil(sim, () => items.All(i => i.State == ItemState.OnDropSpot), 12000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(cap, sim.State.Drop("st_asm.drop.0").Items.Count, "조립대에 가까운 칸부터 한도까지 쌓는다");
            Assert.AreEqual(1, sim.State.Drop("st_asm.drop.1").Items.Count);
        }

        [Test]
        public void AssemblyDone_GoesToFirstFreeDropSpot()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm");
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1)[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () => it.State == ItemState.OnDropSpot, 400), 0, SimTestKit.Dump(sim));
            Assert.AreEqual("st_asm.drop.0", it.Location);
            CollectionAssert.Contains(sim.State.Drop("st_asm.drop.0").Items, it.Id);
        }

        [Test]
        public void DropSpotsFull_AssemblyWaitsAtProgressOne()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm");
            // 칸마다 assembledStackCap개까지 쌓는다 (M1 침대 공장)
            int drops = sim.Spots.StationDrops[WorkerOps.StationIndex(sim.Factory, "st_asm")].Count * _data.Product("nightstand").AssembledStackCap;
            SimTestKit.PutOnInput(sim, "st_asm", drops + 1);
            var st = sim.State.Station("st_asm");
            Assert.Greater(SimTestKit.RunUntil(sim, () => st.Blocked == StationBlock.DropFull, 12000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(1.0, st.Progress);
            Assert.AreEqual(drops, sim.State.Items.Count(i => i.State == ItemState.OnDropSpot));
            Assert.AreEqual(0, WorkerSystem.WorkCount(sim.State, sim.Spots, WorkerOps.StationIndex(sim.Factory, "st_asm")), "막힌 스테이션은 일감 0");
        }

        [Test]
        public void PackWorker_CarriesOne_PlacesOnTable_ThenPacksIntoOutputCart()
        {
            var sim = NewSim();
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            var items = SimTestKit.PutOnInput(sim, "st_pack", 2);
            var st = sim.State.Station("st_pack");
            bool sawCarrying = false, twoOnTable = false;
            int done = SimTestKit.RunUntil(sim, () =>
            {
                if (packer.State == WorkerState.Carrying) sawCarrying = true;
                if (items.Count(i => i.State == ItemState.Carried || i.State == ItemState.InProcess) > 1) twoOnTable = true;
                return items.All(i => i.State == ItemState.OnCart);
            }, 2000);
            Assert.Greater(done, 0, SimTestKit.Dump(sim));
            Assert.IsTrue(sawCarrying, "들고 걷는 상태가 보여야 한다");
            Assert.IsFalse(twoOnTable, "한 번에 하나씩");
            var cart = sim.State.CartAt("st_pack.out");
            CollectionAssert.AreEquivalent(items.Select(i => i.Id), cart.Items);
            int last = _data.Product("nightstand").Route.Length;
            Assert.IsTrue(items.All(i => i.StepIndex == last));
        }

        [Test]
        public void Carry_EarliestPickupFirst()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_pack");
            var late = SimTestKit.PutOnInput(sim, "st_pack", 1, pickupDay: 20)[0];
            var early = SimTestKit.PutOnInput(sim, "st_pack", 1, pickupDay: 12)[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () => early.State == ItemState.Carried || late.State == ItemState.Carried, 400), 0);
            Assert.AreEqual(ItemState.Carried, early.State);
            Assert.AreEqual(ItemState.OnDropSpot, late.State);
        }

        [Test]
        public void Carry_SpeedUsesSizeMultiplier()
        {
            // 큰 물건을 혼자 들어 포장대에 올리는 품목으로 바꿔 (침대 기본값은 2인) 혼자 들고 걷는 속도를 본다
            _data.Product("bed").Handling.LoadPack = 1;
            var sim = NewSim();
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            SimTestKit.PutOnInput(sim, "st_pack", 1, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () => packer.State == WorkerState.Carrying, 400), 0);
            double x = packer.X, y = packer.Y;
            sim.Step(_data.Config.SimStep);
            double moved = System.Math.Abs(packer.X - x) + System.Math.Abs(packer.Y - y);
            double expect = WorkerOps.WalkSpeed(packer, _data.Workers) * _data.Balance.Logistics.CarrySpeedMultiplier["large"] * _data.Config.SimStep;
            Assert.AreEqual(expect, moved, 1e-6);
        }

    }
}
