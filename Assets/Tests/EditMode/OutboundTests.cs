using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>출고 대기 영역: 바닥 더미, 대차째 두기, 빈 대차 반납, 정리 (M1.5R.6).</summary>
    public class OutboundTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp()
        {
            _data = TestData.Load();
            _data.Balance.Logistics.KeepSpareCarts = 99; // 빈 대차가 모자라 바닥에 내리는 경우를 본다 (넉넉하면 대차째 둔다: PairTeamTests)
        }

        /// <summary>포장 담당 1명 (M1.10R: 물류 담당 없음), 겸업 끔, 출고 칸에 세워 둔 빈 대차는 치운다.</summary>
        Simulation NewSim(out Worker shipper)
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            SimTestKit.RemoveCart(sim, "outbound.3");
            shipper = SimTestKit.PlaceWorker(sim, "st_pack");
            shipper.Assignment = "st_pack";
            shipper.TargetStation = null;
            shipper.State = WorkerState.Idle;
            return sim;
        }

        static FloorStack PutStack(Simulation sim, string spotId, int n, string product = "nightstand")
        {
            var s = sim.State;
            var f = new FloorStack { SpotId = spotId, ProductId = product };
            int last = sim.Data.Product(product).Route.Length;
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = product, StepIndex = last, PickupDay = 10, State = ItemState.OnFloor, Location = spotId };
                s.Items.Add(it);
                f.Items.Add(it.Id);
            }
            s.FloorStacks.Add(f);
            return f;
        }

        int Cap(string product = "nightstand") => _data.Product(product).FloorStackCap;

        [Test]
        public void SameProductPartialStack_FilledFirst_ThenNewStack()
        {
            var sim = NewSim(out _);
            var partial = PutStack(sim, "outbound.2", Cap() - 4);
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.IsEmpty && full.SpotId == "st_pack.out", 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(Cap(), partial.Items.Count);
            Assert.AreEqual(2, sim.State.FloorStacks.Count);
            Assert.AreEqual(8, sim.State.FloorStacks.Single(f => f != partial).Items.Count);
        }

        [Test]
        public void Stacks_NeverExceedCap_DifferentProductsNeverMix()
        {
            var sim = NewSim(out _);
            PutStack(sim, "outbound.0", Cap("bed") - 1, "bed");
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            int n = SimTestKit.RunUntil(sim, () =>
            {
                foreach (var f in sim.State.FloorStacks)
                {
                    Assert.LessOrEqual(f.Items.Count, Cap(f.ProductId));
                    Assert.IsTrue(f.Items.All(id => sim.State.Item(id).ProductId == f.ProductId));
                }
                return full.IsEmpty;
            }, 3000);
            Assert.Greater(n, 0, SimTestKit.Dump(sim));
            Assert.AreEqual(Cap("bed") - 1, sim.State.FloorAt("outbound.0").Items.Count, "침대 더미에 협탁을 섞지 않는다");
        }

        [Test]
        public void Unstack_TakesFloorStackSecondsPerUnit()
        {
            var sim = NewSim(out var w);
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => w.Task != null && w.Task.Phase == HaulPhase.Unstack, 2000), 0);
            int steps = SimTestKit.RunUntil(sim, () => full.IsEmpty, 2000);
            Assert.AreEqual(12 * _data.Balance.Logistics.FloorStackSecondsPerUnit, steps * _data.Config.SimStep, 2 * _data.Config.SimStep);
        }

        [Test]
        public void FloorFull_LeavesCartInCell_ThenEmptyCartReturnedToPack()
        {
            var sim = NewSim(out _);
            PutStack(sim, "outbound.0", Cap());
            PutStack(sim, "outbound.1", Cap());
            PutStack(sim, "outbound.2", Cap() - 3);
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.SpotId == "outbound.3" && full.HaulerId < 0, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(9, full.Items.Count, "3개는 덜 찬 더미에, 나머지는 대차째");
            Assert.AreEqual(Cap(), sim.State.FloorAt("outbound.2").Items.Count);
            // 역할 고정: 다른 공정의 대차는 가져오지 않는다. 트럭이 바닥 더미를 실어 가면 남은 것을 바닥에 내리고 그 빈 대차를 포장 완료 자리로 가져간다
            SimTestKit.Run(sim, 100);
            Assert.IsNull(sim.State.CartAt("st_pack.out"));
            foreach (var id in new[] { "outbound.0", "outbound.1" })
            {
                var f = sim.State.FloorAt(id);
                foreach (int it in f.Items) { sim.State.Item(it).State = ItemState.Loaded; sim.State.Item(it).Location = null; }
                sim.State.FloorStacks.Remove(f);
            }
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.CartAt("st_pack.out") != null, 3000), 0, "포장 완료 자리에 빈 대차를 가져다 놓는다\n" + SimTestKit.Dump(sim));
            Assert.IsTrue(sim.State.CartAt("st_pack.out").IsEmpty);
        }

        [Test]
        public void NoFreeCell_SwapsWithParkedEmptyCart()
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.Multitask = false;
            var shipper = SimTestKit.PlaceWorker(sim, "st_pack");
            shipper.Assignment = "st_pack";
            shipper.TargetStation = null;
            shipper.State = WorkerState.Idle;
            // 세 칸은 다른 품목 더미, 네 번째 칸(outbound.3)에는 빈 대차가 서 있다
            PutStack(sim, "outbound.0", 4, "bookshelf");
            PutStack(sim, "outbound.1", 4, "bed");
            PutStack(sim, "outbound.2", Cap());
            var empty = SimTestKit.PutCart(sim, "outbound.3", 0, null);
            Assert.IsTrue(empty.IsEmpty);
            var full = SimTestKit.PutCart(sim, "st_pack.out", 12, null, closed: true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => empty.SpotId == "st_pack.out" && full.SpotId == "outbound.3" && full.HaulerId < 0, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(12, full.Items.Count, "내릴 더미 자리가 없어 대차째 둔다");
            Assert.IsTrue(sim.State.CartAt("st_pack.out").IsEmpty, "포장은 빈 대차로 다시 돈다");
        }

        [Test]
        public void FloorSpaceFreed_ParkedCartTidiedToFloor()
        {
            var sim = NewSim(out var w);
            PutStack(sim, "outbound.0", Cap());
            PutStack(sim, "outbound.1", Cap());
            PutStack(sim, "outbound.2", Cap());
            var parked = SimTestKit.PutCart(sim, "outbound.3", 5, null, closed: true);
            SimTestKit.Run(sim, 40);
            Assert.AreEqual(5, parked.Items.Count, "바닥 자리가 없으면 정리하지 않는다");
            // 트럭 상차(M1.6) 대신 더미 하나를 비운다
            var gone = sim.State.FloorAt("outbound.1");
            foreach (int id in gone.Items) sim.State.Item(id).State = ItemState.Loaded;
            sim.State.FloorStacks.Remove(gone);
            bool sawTidy = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => { sawTidy |= w.Task != null && w.Task.Kind == HaulKind.Tidy; return parked.IsEmpty; }, 2000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(sawTidy);
            Assert.AreEqual(5, sim.State.FloorAt("outbound.1").Items.Count);
        }
    }
}
