using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>큰 가구 2인 운반 (M1R 2.5).</summary>
    public class PairCarryTests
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

        static bool AnyPair(Simulation sim) => sim.State.Workers.Any(w => w.Task != null && w.Task.Kind == HaulKind.PairCarry);

        [Test]
        public void PairSpeed_IsSlowerWorkerTimesMultiplier()
        {
            var sim = NewSim();
            var a = SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            var b = SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            a.Stamina = 90;
            b.Stamina = 10;
            SimTestKit.PutOnInput(sim, "st_asm", 1, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () => a.State == WorkerState.PairCarrying, 600), 0, SimTestKit.Dump(sim));
            double x = a.X, y = a.Y;
            sim.Step(_data.Config.SimStep);
            double moved = System.Math.Abs(a.X - x) + System.Math.Abs(a.Y - y);
            double slow = System.Math.Min(WorkerOps.WalkSpeed(a, _data.Workers), WorkerOps.WalkSpeed(b, _data.Workers));
            Assert.AreEqual(slow * _data.Balance.Logistics.PairCarrySpeedMultiplier * _data.Config.SimStep, moved, 1e-6);
            // 2인 들기 (M1 침대 공장): 둘은 물건을 사이에 두고 위·아래 칸(키패드 8과 2)에서 같은 모양으로 움직인다
            Assert.AreEqual(a.X, b.X, 1e-9);
            Assert.AreEqual(2.0, System.Math.Abs(a.Y - b.Y), 1e-9);
        }

        [Test]
        public void PackerExists_NoPairCarry()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            SimTestKit.PlaceWorker(sim, "st_pack");
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed")[0];
            bool pair = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { pair |= AnyPair(sim); return it.State == ItemState.OnFloor || sim.State.CartAt("st_pack.out").Items.Contains(it.Id); }, 3000), 0, SimTestKit.Dump(sim));
            Assert.IsFalse(pair);
        }

        [Test]
        public void SmallProduct_NoPairCarry()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "nightstand")[0];
            bool pair = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { pair |= AnyPair(sim); return it.State == ItemState.OnDropSpot; }, 600), 0, SimTestKit.Dump(sim));
            Assert.IsFalse(pair);
        }

        [Test]
        public void PackTableBusy_GoesToDropSpot()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            // 포장대에 다른 조립품을 올려 둔다 (작업자가 없어 진행하지 않는다)
            var busy = SimTestKit.PutOnInput(sim, "st_pack", 1)[0];
            sim.State.Drop(busy.Location).Items.Remove(busy.Id);
            busy.State = ItemState.InProcess;
            busy.Location = "st_pack";
            sim.State.Station("st_pack").Current = busy.Id;
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed")[0];
            bool pair = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { pair |= AnyPair(sim); return it.State == ItemState.OnDropSpot; }, 600), 0, SimTestKit.Dump(sim));
            Assert.IsFalse(pair);
        }

    }
}
