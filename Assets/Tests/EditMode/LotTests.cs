using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>이송 묶음(주문 크기에 맞춰 옮기기)과 도착 예측(미리 가서 기다리기) (침대 공장 6차 뒤 작은 수정, SPEC 7.3).</summary>
    public class LotTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        double Dt => _data.Config.SimStep;

        static void CheckSpace(Simulation sim)
        {
            string e = WorkerSystem.SpaceIssue(sim.State, sim.Context);
            if (e != null) Assert.Fail(e + "\n" + SimTestKit.Dump(sim));
        }

        static Worker Stand(Simulation sim, string assignment, GridPos p)
        {
            var w = SimTestKit.PlaceWorker(sim, "st_cut", assignment: assignment);
            w.Assignment = assignment;
            w.X = w.PrevX = p.X;
            w.Y = w.PrevY = p.Y;
            w.State = WorkerState.Idle;
            w.TargetStation = null;
            w.HasTargetSpot = false;
            return w;
        }

        Simulation Crew(params string[] assignments)
        {
            var sim = SimTestKit.NewSim(_data);
            sim.State.FirstOfferDone = true;
            sim.State.Multitask = true;
            foreach (var a in assignments) LogisticsSoakTests.AddWorker(sim, _data, a);
            return sim;
        }

        /// <summary>공정 사이를 넘어간 묶음들의 크기: 물건을 싣고 온 대차가 투입 자리에 놓일 때마다 그 자리에 쌓인 수 (손으로 나른 것은 일을 마칠 때까지 모아 센다).</summary>
        sealed class Moves
        {
            readonly Dictionary<string, HashSet<int>> _arrived = new Dictionary<string, HashSet<int>>();
            readonly Dictionary<string, List<int>> _sizes = new Dictionary<string, List<int>>();
            readonly Dictionary<string, int> _open = new Dictionary<string, int>();

            public void Watch(Simulation sim, string station, string next)
            {
                var s = sim.State;
                if (!_arrived.TryGetValue(station, out var seen)) { _arrived[station] = seen = new HashSet<int>(); _sizes[station] = new List<int>(); _open[station] = 0; }
                string inSpot = station + ".in";
                bool hand = s.Workers.Any(w => w.Task != null && w.Task.Kind == HaulKind.HandCarry && w.Task.TargetSpot == inSpot);
                var c = s.CartAt(inSpot);
                if (c != null && c.HaulerId < 0) foreach (int id in c.Items) if (seen.Add(id)) _open[station]++;
                foreach (var st in s.Stations)
                    if (st.Id.StartsWith(station) && st.Current >= 0 && seen.Add(st.Current)) _open[station]++;
                if (hand || _open[station] == 0) return;
                _sizes[station].Add(_open[station]);
                _open[station] = 0;
            }

            public string Of(string station) => string.Join(",", _sizes[station]);
        }

        /// <summary>단계가 k 이상인 (k번째 공정을 마친) 침대 수.</summary>
        static int Done(Simulation sim, int k) => sim.State.Items.Count(i => i.StepIndex >= k);

        /// <summary>침대 qty개 주문을 crew가 만들며 묶음 이동을 기록한다.</summary>
        Moves Make(Simulation sim, int qty, Action step)
        {
            sim.Enqueue(new DebugAddMaterialCommand("bed", qty, 30, -1));
            sim.ApplyCommands();
            var m = new Moves();
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                CheckSpace(sim);
                m.Watch(sim, "st_edge", "edge");
                m.Watch(sim, "st_asm", "assemble");
                step?.Invoke();
                return sim.State.Items.Count == qty && Done(sim, 4) == qty;
            }, 20000), 0, SimTestKit.Dump(sim));
            return m;
        }

        // ---- 1. 이송 묶음 ----

        /// <summary>4개 주문: 가공 4개가 끝나야 엣지로, 엣지 4개가 끝나야 조립으로 간다. 2개만 가져가지 않는다.</summary>
        [TestCase("st_cut", "st_edge", "st_asm", "st_pack")]
        [TestCase("st_cut", "st_asm", null, null)]
        [TestCase(null, null, null, null)]
        public void FourBeds_MoveAsOneLot(string a, string b, string c, string d)
        {
            var sim = Crew(new[] { a, b, c, d });
            var s = sim.State;
            var m = Make(sim, 4, () =>
            {
                if (s.Station("st_edge").Current >= 0 || s.CartAt("st_edge.in")?.IsEmpty == false) Assert.AreEqual(4, Done(sim, 1), "가공 4개가 끝나기 전에 엣지로 갔다\n" + SimTestKit.Dump(sim));
                if (s.Station("st_asm").Current >= 0 || s.CartAt("st_asm.in")?.IsEmpty == false) Assert.AreEqual(4, Done(sim, 2), "엣지 4개가 끝나기 전에 조립으로 갔다\n" + SimTestKit.Dump(sim));
            });
            Assert.AreEqual("4", m.Of("st_edge"));
            Assert.AreEqual("4", m.Of("st_asm"));
        }

        /// <summary>20개 주문: 8·8·4 묶음으로 옮기고, 앞 묶음을 옮긴 뒤에도 공정이 동시에 돈다.</summary>
        [Test]
        public void TwentyBeds_MoveInEights_StagesRunTogether()
        {
            var sim = Crew("st_cut", "st_edge", "st_asm", "st_pack");
            var s = sim.State;
            int together = 0;
            var m = Make(sim, 20, () =>
            {
                int n = new[] { "st_cut", "st_edge", "st_asm", "st_pack" }.Count(id => s.Workers.Any(w => w.IsWorkingAt(id) && s.Station(id).Current >= 0));
                if (n >= 2) together++;
            });
            Assert.AreEqual("8,8,4", m.Of("st_edge"));
            Assert.AreEqual("8,8,4", m.Of("st_asm"));
            Assert.Greater(together * Dt, 60, "두 공정 이상이 동시에 도는 시간(초)");
        }

        /// <summary>앞 공정에 남은 것이 없거나(자재 없음) 고장이면 모인 만큼 가져간다. 더 만들 수 있으면 기다린다.</summary>
        [TestCase(0, false, true)]
        [TestCase(3, true, true)]
        [TestCase(3, false, false)]
        public void CannotMakeMore_TakesWhatIsThere(int left, bool broken, bool ready)
        {
            var sim = Crew("st_edge", "st_cut");
            var s = sim.State;
            var c = SimTestKit.PutCart(sim, "st_cut.out", 3, "edge", "bed");
            SimTestKit.PutOnInput(sim, "st_cut", left, "bed", orderId: 0);
            s.Station("st_cut").Broken = broken;
            Assert.AreEqual(ready, Logistics.LotReady(s, sim.Context, c));
            if (left > 0) return;
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.CartAt("st_edge.in") is Cart x && x.Items.Count == 3 || s.Station("st_edge").Current >= 0, 1200), 0, SimTestKit.Dump(sim));
        }

        /// <summary>자재가 10개뿐이면 (주문은 더 많아도) 8개와 2개로 간다.</summary>
        [Test]
        public void MaterialShort_RemainderMoves()
        {
            var m = Make(Crew("st_cut", "st_edge", "st_asm", "st_pack"), 10, null);
            Assert.AreEqual("8,2", m.Of("st_edge"));
        }

        Simulation TwoOrders(bool grouped, out Item a, out Item b)
        {
            var sim = Crew();
            var s = sim.State;
            var ids = new int[2];
            for (int i = 0; i < 2; i++)
            {
                var offer = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = "bed", Qty = 4, UnitFee = 100, LeadDays = 20, ExpireDay = 10 };
                s.Offers.Add(offer);
                sim.Enqueue(new AcceptOfferCommand(offer.Id));
                sim.ApplyCommands();
                ids[i] = s.Orders.Last().Id;
            }
            OrderPriority.Refresh(s);
            if (grouped)
            {
                sim.Enqueue(new GroupOrdersCommand(ids[0], ids[1]));
                sim.ApplyCommands();
            }
            var list = SimTestKit.PutOnInput(sim, "st_cut", 1, "bed", orderId: ids[0]);
            a = list[0];
            b = SimTestKit.PutOnInput(sim, "st_cut", 1, "bed", orderId: ids[1])[0];
            return sim;
        }

        /// <summary>순위가 다른 주문은 한 대차에 섞이지 않고, 함께 진행하는 주문은 한 묶음이다.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void OrdersDoNotMixOnCart_UnlessGrouped(bool grouped)
        {
            var sim = TwoOrders(grouped, out var a, out var b);
            var s = sim.State;
            var c = s.CartAt("st_cut.out");
            a.StepIndex = b.StepIndex = 1;
            s.CartAt("st_cut.in").Items.Clear();
            ProductionOps.LoadOnto(s, _data, c, a);
            Assert.AreEqual(grouped, ProductionOps.CanLoad(s, _data, c, b) == null);
            Assert.AreEqual(!grouped, c.Closed, "다른 주문이 오면 앞 주문의 대차를 닫는다 (바로 가져갈 수 있다)");
        }

        /// <summary>M2R2: 자재는 주문을 가리지 않고 모델별로 한 대차에 싣는다 (묶었든 아니든 4 + 3 = 7개).</summary>
        [TestCase(false, 7)]
        [TestCase(true, 7)]
        public void Material_PooledByModel_RegardlessOfOrder(bool grouped, int expected)
        {
            var sim = TwoOrders(grouped, out var a, out var b);
            var s = sim.State;
            s.CartAt("st_cut.in").Items.Clear();
            s.Items.Clear();
            s.Trucks.Clear();
            LogisticsSoakTests.AddWorker(sim, _data, "st_cut");
            ProductionOps.AddMaterial(s, _data, sim.Spots, b.OrderId, "bed", 3, 30);
            ProductionOps.AddMaterial(s, _data, sim.Spots, a.OrderId, "bed", 4, 30);
            int most = 0;
            SimTestKit.RunUntil(sim, () => { most = Math.Max(most, Math.Max(SimTestKit.LoadingCart(sim)?.Items.Count ?? 0, s.CartAt("st_cut.in")?.Items.Count ?? 0)); return s.Station("st_cut").Current >= 0; }, 1000);
            Assert.AreEqual(expected, most, SimTestKit.Dump(sim));
        }

        // ---- 2. 도착 예측 ----

        /// <summary>자재를 가공으로 옮기는 동안 쉬던 직원이 미리 가공 자리로 가서, 도착하자마자 시작한다.</summary>
        [Test]
        public void MaterialComing_IdleWorkerWaitsAtCut_StartsAtOnce()
        {
            var sim = Crew();
            var s = sim.State;
            var carrier = Stand(sim, null, new GridPos(4, 3));
            var idle = Stand(sim, null, new GridPos(8, 4));
            sim.Enqueue(new DebugAddMaterialCommand("bed", 4, 30, -1));
            sim.ApplyCommands();
            double stood = 0, gap = -1;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                CheckSpace(sim);
                var mover = s.Workers.FirstOrDefault(w => SimTestKit.IsMaterialLoad(w.Task) || (w.Task != null && w.Task.TargetSpot == "st_cut.in"));
                var other = s.Workers.FirstOrDefault(w => w != mover && w.TargetStation != null && w.TargetStation.StartsWith("st_cut") && w.Path.Count == 0);
                if (mover != null && other != null) stood += Dt;
                bool here = WorkerSystem.InputCount(s, sim.Spots, 0) > 0 || s.Stations.Any(x => x.Current >= 0);
                if (here && gap < 0) gap = 0;
                else if (here && s.Stations.All(x => x.Current < 0)) gap += Dt;
                return s.Stations.Any(x => x.Current >= 0);
            }, 1200), 0, SimTestKit.Dump(sim));
            Assert.Greater(stood, 1.0, "물건이 오는 동안 미리 서 있던 시간(초)");
            Assert.LessOrEqual(gap, 0.11, "도착 뒤 시작까지(초)");
        }

        /// <summary>담당이 있으면 담당이 가고, 옮기는 사람이 담당이면 따로 부르지 않는다.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void MaterialComing_OwnerGoes_NotCalledIfOwnerCarries(bool ownerCarries)
        {
            var sim = Crew();
            var s = sim.State;
            var owner = Stand(sim, "st_cut", ownerCarries ? new GridPos(4, 3) : new GridPos(9, 4));
            var helper = Stand(sim, null, ownerCarries ? new GridPos(7, 4) : new GridPos(4, 3));
            sim.Enqueue(new DebugAddMaterialCommand("bed", 4, 30, -1));
            sim.ApplyCommands();
            // carrier가 자재 싣기를 잡게 한다
            var carrier = ownerCarries ? owner : helper;
            var t = Logistics.FindRestock(s, sim.Context, 0);
            Logistics.Claim(s, carrier, t);
            carrier.Path.Add(new GridPos(5, 3));
            carrier.TargetSpot = new GridPos(5, 3);
            carrier.HasTargetSpot = true;
            bool other = false;
            var waiter = ownerCarries ? helper : owner;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                other |= waiter.TargetStation != null && waiter.TargetStation.StartsWith("st_cut") && carrier.Task != null;
                return WorkerSystem.InputCount(s, sim.Spots, 0) > 0 || s.Stations.Any(x => x.Current >= 0);
            }, 1200), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(!ownerCarries, other, SimTestKit.Dump(sim));
        }

        /// <summary>엣지 대차를 조립으로 옮기는 동안 조립할 두 사람이 미리 와 있다가, 도착하자마자 둘이 시작한다.</summary>
        [Test]
        public void EdgeCartComing_AssemblersWaitAtTable()
        {
            var sim = Crew();
            var s = sim.State;
            var a1 = Stand(sim, "st_asm", new GridPos(8, 4));
            var a2 = Stand(sim, "st_asm", new GridPos(8, 8));
            var edge = Stand(sim, "st_edge", new GridPos(13, 3));
            SimTestKit.PutCart(sim, "st_edge.out", 4, "assemble", "bed", true);
            var t = Logistics.FindFetchNow(s, sim.Context, WorkerOps.StationIndex(sim.Factory, "st_asm"));
            Assert.IsNotNull(t);
            Logistics.Claim(s, edge, t);
            edge.TargetSpot = new GridPos(13, 6);
            edge.HasTargetSpot = true;
            for (int y = 4; y <= 6; y++) edge.Path.Add(new GridPos(13, y));
            double stood = 0;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                CheckSpace(sim);
                if (edge.Task != null && a1.IsWorkingAt("st_asm") && a2.IsWorkingAt("st_asm")) stood += Dt;
                return s.Station("st_asm").Current >= 0;
            }, 1200), 0, SimTestKit.Dump(sim));
            Assert.Greater(stood, 1.0, "물건이 오는 동안 둘이 미리 서 있던 시간(초)");
            Assert.AreEqual(2, s.Workers.Count(w => w.IsWorkingAt("st_asm")), "둘이 바로 시작한다");
        }
    }
}
