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
        public void Large_NoPacker_TwoAssemblers_CarryTogether_ThenPack()
        {
            var sim = NewSim();
            var a = SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            var b = SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed_headboard")[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () => it.State == ItemState.Carried, 600), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(HaulKind.PairCarry, a.Task.Kind);
            Assert.AreEqual(HaulKind.PairCarry, b.Task.Kind);

            bool everDropped = false, apart = false, bothPacked = false;
            var pack = sim.State.Station("st_pack");
            int n = SimTestKit.RunUntil(sim, () =>
            {
                if (it.State == ItemState.OnDropSpot) everDropped = true;
                if (it.State == ItemState.Carried && (a.X != b.X || a.Y != b.Y)) apart = true;
                if (pack.Current == it.Id && a.IsWorkingAt("st_pack") && b.IsWorkingAt("st_pack")) bothPacked = true;
                return it.State == ItemState.OnCart;
            }, 3000);
            Assert.Greater(n, 0, SimTestKit.Dump(sim));
            Assert.IsFalse(everDropped, "내려놓는 자리를 거치지 않는다");
            Assert.IsFalse(apart, "들고 가는 동안 두 직원 위치가 같다");
            Assert.IsTrue(bothPacked, "도착하면 둘이 함께 포장한다 (present = 2)");
            Assert.AreEqual("st_pack.out", sim.State.Cart(sim.State.CartAt("st_pack.out").Id).SpotId);
            Assert.Contains(it.Id, sim.State.CartAt("st_pack.out").Items);
        }

        [Test]
        public void PairSpeed_IsSlowerWorkerTimesMultiplier()
        {
            var sim = NewSim();
            var a = SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            var b = SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            a.Stamina = 90;
            b.Stamina = 10;
            SimTestKit.PutOnInput(sim, "st_asm", 1, "bed_headboard");
            Assert.Greater(SimTestKit.RunUntil(sim, () => a.State == WorkerState.PairCarrying, 600), 0, SimTestKit.Dump(sim));
            double x = a.X, y = a.Y;
            sim.Step(_data.Config.SimStep);
            double moved = System.Math.Abs(a.X - x) + System.Math.Abs(a.Y - y);
            double slow = System.Math.Min(WorkerOps.WalkSpeed(a, _data.Workers), WorkerOps.WalkSpeed(b, _data.Workers));
            Assert.AreEqual(slow * _data.Balance.Logistics.PairCarrySpeedMultiplier * _data.Config.SimStep, moved, 1e-6);
            Assert.AreEqual(a.X, b.X, 1e-9);
            Assert.AreEqual(a.Y, b.Y, 1e-9);
        }

        [Test]
        public void PackerExists_NoPairCarry()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            SimTestKit.PlaceWorker(sim, "st_pack");
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed_headboard")[0];
            bool pair = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { pair |= AnyPair(sim); return it.Location == "st_pack.out" || sim.State.CartAt("st_pack.out").Items.Contains(it.Id); }, 3000), 0, SimTestKit.Dump(sim));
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
            sim.State.Drop(busy.Location).ItemId = -1;
            busy.State = ItemState.InProcess;
            busy.Location = "st_pack";
            sim.State.Station("st_pack").Current = busy.Id;
            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed_headboard")[0];
            bool pair = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { pair |= AnyPair(sim); return it.State == ItemState.OnDropSpot; }, 600), 0, SimTestKit.Dump(sim));
            Assert.IsFalse(pair);
        }

        [Test]
        public void PartnerBusy_WaitsUpToTimeout_ThenDrops()
        {
            var sim = NewSim();
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            // 짝(조립 담당)은 끝나지 않는 다른 일을 하고 있다: 작업자가 없는 가공대의 아이템을 들고 온 뒤 기다리는 중
            var partner = SimTestKit.PlaceWorker(sim, "st_cut", 50, 0, "st_asm");
            var stuck = SimTestKit.PutOnInput(sim, "st_cut", 1)[0];
            var cutIn = sim.State.CartAt("st_cut.in");
            cutIn.Items.Remove(stuck.Id);
            stuck.State = ItemState.InProcess;
            stuck.Location = "st_cut";
            sim.State.Station("st_cut").Current = stuck.Id;
            partner.State = WorkerState.Handling;
            partner.TargetStation = null;
            partner.Task = new HaulTask { Id = sim.State.NextTaskId++, Kind = HaulKind.Carry, StationIndex = WorkerOps.StationIndex(sim.Factory, "st_cut"), ItemId = stuck.Id, Phase = HaulPhase.Process };

            var it = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed_headboard")[0];
            var asm = sim.State.Station("st_asm");
            Assert.Greater(SimTestKit.RunUntil(sim, () => asm.Blocked == StationBlock.PairWait, 2000), 0, SimTestKit.Dump(sim));
            int waited = SimTestKit.RunUntil(sim, () => it.State == ItemState.OnDropSpot, 400);
            Assert.AreEqual(_data.Balance.Logistics.PairWaitTimeout, waited * _data.Config.SimStep, 2 * _data.Config.SimStep);
            Assert.IsFalse(AnyPair(sim));
        }
    }
}
