using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>2인 팀 (침대 공장 4차 피드백): 둘이 시작한 침대는 내려놓을 때까지 둘이 끝낸다.</summary>
    public class PairTeamTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        static Item Bed(Simulation sim, string station, double progress)
        {
            var s = sim.State;
            var st = s.Station(station);
            var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = station == "st_pack" ? 3 : 2, PickupDay = 10, State = ItemState.InProcess, Location = station };
            s.Items.Add(it);
            st.Current = it.Id;
            st.Progress = progress;
            return it;
        }

        /// <summary>
        /// 멈춤 재현: 둘이 포장하는 동안 조립대에서도 침대 하나가 끝나 짝을 기다린다.
        /// 고치기 전에는 포장하던 한 명이 조립대 침대를 들러 가고, 남은 한 명은 포장대 앞에서 누가 올 때까지 멈췄다.
        /// </summary>
        [Test]
        public void PackPair_PutsItsOwnBedDownTogether_WhenAnotherBedWaitsForPair()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var a = SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            var b = SimTestKit.PlaceWorker(sim, "st_pack", 50, 1);
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            var x = Bed(sim, "st_pack", 0.5);
            a.CommitItem = b.CommitItem = x.Id;
            Bed(sim, "st_asm", 0.99);
            int alone = 0, done = -1;
            for (int n = 0; n < 600 && x.State != ItemState.OnCart && x.State != ItemState.OnFloor; n++)
            {
                sim.Step(_data.Config.SimStep);
                if (done < 0 && s.Station("st_pack").Progress >= 1) done = n;
                bool Other(Worker w) => w.Task != null && w.Task.ItemId != x.Id;
                if (s.Station("st_pack").Current == x.Id && Other(a) != Other(b)) alone++;
                Assert.IsTrue(a.MateId < 0 || a.MateId == b.Id, "포장하던 짝이 바뀌었다\n" + SimTestKit.Dump(sim));
                if (x.State != ItemState.Carried && x.State != ItemState.InProcess) break;
                if (x.State == ItemState.Carried) Assert.IsTrue(a.Task != null && b.Task != null && a.Task.ItemId == x.Id && b.Task.ItemId == x.Id, "포장한 둘이 들지 않는다\n" + SimTestKit.Dump(sim));
            }
            Assert.AreEqual(0, alone, "포장하던 둘 중 한 명만 다른 일을 하러 갔다\n" + SimTestKit.Dump(sim));
            Assert.IsTrue(x.State == ItemState.OnCart || x.State == ItemState.OnFloor, SimTestKit.Dump(sim));
            Assert.Greater(done, 0);
        }

        // ---- 팀 ----

        /// <summary>침대 3개: 한 침대의 조립 → 내려놓기 → 올리기 → 포장 → 내려놓기를 두 사람이 끝까지 같이 하고, 혼자 진행되는 순간이 없다.</summary>
        [Test]
        public void Team_AssemblesToPutDown_Together()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            var beds = SimTestKit.PutOnInput(sim, "st_asm", 3, "bed");
            var pair = new HashSet<int>();
            int n = SimTestKit.RunUntil(sim, () =>
            {
                foreach (var st in new[] { s.Station("st_asm"), s.Station("st_pack") })
                    if (st.Current >= 0 && st.Progress > 0 && st.Progress < 1)
                    {
                        Assert.AreEqual(2, s.Workers.Count(w => w.MateId >= 0), "팀이 아닌데 침대를 만들고 있다\n" + SimTestKit.Dump(sim));
                        foreach (var w in s.Workers) Assert.AreEqual(st.Id, w.TargetStation, "한 명만 다른 곳에 있다\n" + SimTestKit.Dump(sim));
                        pair.Add(st.Current);
                    }
                foreach (var b in beds.Where(b => b.State == ItemState.Carried))
                    Assert.AreEqual(2, s.Workers.Count(w => w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.ItemId == b.Id));
                return beds.All(b => b.StepIndex >= 4 && (b.State == ItemState.OnCart || b.State == ItemState.OnFloor));
            }, 4000);
            Assert.Greater(n, 0, SimTestKit.Dump(sim));
            Assert.AreEqual(3, pair.Count);
        }

        [Test]
        public void Pack_TwoWorkers_ExactlyTwiceAsFast()
        {
            int Steps(int crew)
            {
                var sim = SimTestKit.NewSim(_data);
                for (int i = 0; i < crew; i++) SimTestKit.PlaceWorker(sim, "st_pack", 50, i);
                var it = Bed(sim, "st_pack", 0);
                return SimTestKit.RunUntil(sim, () => sim.State.Station("st_pack").Progress >= 1 || it.StepIndex > 3, 2000);
            }
            Assert.AreEqual(2.0, Steps(1) / (double)Steps(2), 0.02);
        }

        // ---- 짝 부르기·시작 시점 ----

        /// <summary>가공 담당에게 자를 자재가 있으면 부르지 않는다. 다 자른 뒤에 둘이 조립을 시작한다.</summary>
        [Test]
        public void BusyCutter_IsNotCalled_UpstreamFirst_ThenAssembleTogether()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_asm");
            SimTestKit.PutOnInput(sim, "st_asm", 2, "bed");
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 4, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                if (s.CartAt("st_cut.in").Items.Count > 0) Assert.Less(cutter.MateId, 0, "투입 대차가 찬 가공 담당을 불렀다\n" + SimTestKit.Dump(sim));
                if (raw.Any(r => r.StepIndex < 2)) Assert.Less(s.Station("st_asm").Current, 0, "앞 공정에 할 일이 남았는데 조립을 시작했다\n" + SimTestKit.Dump(sim));
                return s.Station("st_asm").Current >= 0;
            }, 6000), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(s.Workers.All(w => w.MateId >= 0));
        }

        /// <summary>엣지에 할 일이 남아 있으면 쉬는 직원이 있어도 조립을 시작하지 않고, 한 번 시작하러 가면 왔다 갔다 하지 않는다.</summary>
        [Test]
        public void EdgeWorkLeft_IdleCutter_WaitsThenStartsTogether()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_asm");
            SimTestKit.PutOnInput(sim, "st_asm", 3, "bed");
            var edge = SimTestKit.PutOnInput(sim, "st_edge", 3, "bed");
            int formed = 0;
            bool was = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                bool team = s.Workers.All(w => w.MateId >= 0);
                if (team && !was) formed++;
                was = team;
                if (edge.Any(e => e.StepIndex < 2)) Assert.IsFalse(team, "엣지 일이 남았는데 조립하러 갔다\n" + SimTestKit.Dump(sim));
                return s.Station("st_asm").Current >= 0;
            }, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(1, formed);
        }

        /// <summary>조립·포장 담당이 둘이면 앞 공정을 기다리지 않고 바로 시작한다.</summary>
        [Test]
        public void DedicatedPair_StartsRightAway()
        {
            var sim = SimTestKit.NewSim(_data);
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            var a = SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            var b = SimTestKit.PlaceWorker(sim, "st_asm", 50, 1);
            SimTestKit.PutOnInput(sim, "st_asm", 2, "bed");
            SimTestKit.PutOnInput(sim, "st_cut", 4, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () => sim.State.Station("st_asm").Current >= 0, 100), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(b.Id, a.MateId);
            Assert.Less(cutter.MateId, 0);
        }

        /// <summary>빈 대차가 모자라 엣지가 막히기 직전이면 앞 공정 일이 남아 있어도 조립을 시작한다.</summary>
        [Test]
        public void CartsShort_StartsAssembly_EvenWithUpstreamWork()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_asm");
            s.Carts.RemoveAll(c => c.Parked);
            SimTestKit.PutOnInput(sim, "st_asm", 4, "bed");
            SimTestKit.PutCart(sim, "st_edge.out", 8, "assemble", "bed", true);
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 6, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Station("st_asm").Current >= 0, 600), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(raw.Any(r => r.StepIndex == 0), "앞 공정 일이 남아 있다");
        }

        /// <summary>엣지 완료 대차가 찼는데 조립 투입 대차가 차 있으면, 남는 빈 대차가 있는 한 조립대 쪽에 모아 둔다.</summary>
        [Test]
        public void FullEdgeCart_IsStockedNearAssembly()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PutOnInput(sim, "st_asm", 4, "bed");
            var full = SimTestKit.PutCart(sim, "st_edge.out", 8, "assemble", "bed", true);
            SimTestKit.PutOnInput(sim, "st_edge", 2, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () => full.Parked, 1500), 0, SimTestKit.Dump(sim));
            var asm = sim.Spots.Get("st_asm.in").Pos;
            Assert.LessOrEqual(System.Math.Abs(full.ParkPos.X - asm.X) + System.Math.Abs(full.ParkPos.Y - asm.Y), 6);
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.CartAt("st_edge.out") != null && s.CartAt("st_edge.out").Items.Count > 0, 1500), 0, "빈 대차가 놓이고 엣지가 이어진다\n" + SimTestKit.Dump(sim));
        }

        // ---- 대차 싣기·포장 완료품·가공 라인 ----

        /// <summary>자재 6개가 남았으면 6개를 한 번에 싣는다 (예전: 침대 대차 한도 4라 4개만).</summary>
        [Test]
        public void SixBedsLeft_AllLoadedAtOnce()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, 20));
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.CartAt("st_cut.in") != null && !s.CartAt("st_cut.in").IsEmpty, 1000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(6, s.CartAt("st_cut.in").Items.Count);
            Assert.AreEqual(0, s.Pallets.Count);
        }

        /// <summary>트럭에서 내리는 중에 실으러 가도 다 내릴 때까지 기다렸다가 6개를 싣는다.</summary>
        [Test]
        public void SixBeds_WhileTruckStillUnloading_AllLoadedAtOnce()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.FirstOfferDone = true;
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_edge");
            var offer = new Offer { Id = s.NextOfferId++, ClientId = "client_a", ProductId = "bed", Qty = 6, UnitFee = 100, LeadDays = 25, ExpireDay = 10 };
            s.Offers.Add(offer);
            sim.Enqueue(new AcceptOfferCommand(offer.Id));
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.CartAt("st_cut.in") != null && !s.CartAt("st_cut.in").IsEmpty, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(6, s.CartAt("st_cut.in").Items.Count, SimTestKit.Dump(sim));
        }

        /// <summary>포장 완료품은 포장대 옆 대차에 모으고, 주문 수량이 다 모이면 한 번에 대차째 출고로 간다 (빈 대차가 넉넉할 때).</summary>
        [Test]
        public void Packed_CollectedOnCart_MovedAtOnce_CartStaysAtOutbound()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            var beds = SimTestKit.PutOnInput(sim, "st_asm", 3, "bed");
            var cart = s.CartAt("st_pack.out");
            int max = 0;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                if (cart.SpotId == "st_pack.out") max = System.Math.Max(max, cart.Items.Count);
                else Assert.AreEqual(3, cart.Items.Count, "다 모이기 전에 옮겼다\n" + SimTestKit.Dump(sim));
                return cart.HaulerId < 0 && cart.SpotId != null && sim.Spots.Get(cart.SpotId).Kind == SpotKind.Outbound;
            }, 6000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(3, max);
            Assert.AreEqual(3, cart.Items.Count, "대차째 둔다");
        }

        /// <summary>빈 대차가 모자라면 출고에서 내려 쌓고 빈 대차를 가져온다.</summary>
        [Test]
        public void Packed_CartsShort_UnstackedAndCartReturned()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Carts.RemoveAll(c => c.Parked);
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            var cart = SimTestKit.PutCart(sim, "st_pack.out", 3, null, "bed", true);
            Assert.Greater(SimTestKit.RunUntil(sim, () => cart.IsEmpty && cart.SpotId == "st_pack.out", 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(3, s.FloorStacks.Sum(f => f.Items.Count));
        }

        /// <summary>가공 2명: 가운데 원자재 대차에서 꺼내 양 끝에서 각자 가공하고 각자 옆 대차에 쌓는다. 1명이면 한쪽만 쓴다.</summary>
        [TestCase(1)]
        [TestCase(2)]
        public void CutLine_TwoLanes_ShareInputCart(int crew)
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            s.Multitask = false;
            SimTestKit.PlaceWorker(sim, "st_cut", 50, 0);
            if (crew == 2) SimTestKit.PlaceWorker(sim, "st_cut2", 50, 0, "st_cut");
            var raw = SimTestKit.PutOnInput(sim, "st_cut", 6, "bed");
            bool both = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                both |= s.Station("st_cut").Current >= 0 && s.Station("st_cut2").Current >= 0;
                return raw.All(r => r.StepIndex == 1);
            }, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(crew == 2, both);
            Assert.AreEqual(crew == 2 ? 3 : 0, raw.Count(r => r.Location == "cart." + s.CartAt("st_cut2.out").Id), SimTestKit.Dump(sim));
        }

        // ---- 장시간 ----

        /// <summary>2~6명이 침대를 12주 동안 만들어도 막히지 않는다 (멈춤 경고 없음, 끌리는 대차가 겹치지 않음, 받은 것을 다 만든다).</summary>
        [TestCase("st_cut,st_asm")]
        [TestCase("st_asm,st_pack")]
        [TestCase("st_cut,st_edge,st_asm")]
        [TestCase("st_cut,st_edge,st_asm,st_pack")]
        [TestCase("st_cut,st_cut,st_edge,st_asm,st_asm")]
        [TestCase("st_cut,st_edge,st_asm,st_asm,st_pack,st_pack")]
        public void Soak_Beds_NeverStalls(string crew)
        {
            for (ulong seed = 1; seed <= 2; seed++)
            {
                var sim = SimTestKit.NewSim(_data, seed);
                var s = sim.State;
                s.FirstOfferDone = true;
                foreach (var a in crew.Split(',')) LogisticsSoakTests.AddWorker(sim, _data, a);
                int week = _data.Config.DaysPerWeek, perDay = (int)System.Math.Round(_data.Config.SecondsPerDay / _data.Config.SimStep);
                var ev = new List<SimEvent>();
                int made = 0, weeks = 12, next = 0;
                for (int day = 0; day < weeks * week * 3; day++)
                {
                    if (day >= weeks * week && s.Items.All(i => i.State == ItemState.Loaded)) break;
                    if (day < weeks * week && day % week == 0 && s.Pallets.Count < sim.Spots.Pallets.Count)
                    {
                        sim.Enqueue(new DebugAddMaterialCommand("bed", 5, s.TotalDays + 10, -(++next)));
                        made += 5;
                    }
                    for (int k = 0; k < perDay; k++)
                    {
                        sim.Step(_data.Config.SimStep);
                        SimTestKit.AssertNoCartOverlap(sim);
                        foreach (var w in s.Workers)
                            if (w.MateId >= 0 && w.Task != null && w.Task.Kind == HaulKind.Lift)
                                Assert.IsTrue(s.Worker(w.MateId).Task != null && s.Worker(w.MateId).Task.ItemId == w.Task.ItemId, "들기는 팀이 같이 한다\n" + SimTestKit.Dump(sim));
                    }
                    sim.DrainEvents(ev);
                    Assert.IsFalse(ev.OfType<StallWarning>().Any(), $"멈춤 {crew} 시드 {seed} {day}일\n" + SimTestKit.Dump(sim));
                    ev.Clear();
                    // 출하 대신 출고 칸을 비운다
                    foreach (var f in s.FloorStacks) foreach (int id in f.Items) Ship(s, id);
                    s.FloorStacks.Clear();
                    foreach (var sp in sim.Spots.Outbound)
                    {
                        var c = s.CartAt(sp.Id);
                        if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                        foreach (int id in c.Items) Ship(s, id);
                        c.Items.Clear();
                        c.ResetIfEmpty();
                    }
                }
                Assert.IsTrue(s.Items.All(i => i.State == ItemState.Loaded), $"다 만들지 못했다 {crew} 시드 {seed} ({made}개)\n" + SimTestKit.Dump(sim));
            }
        }

        static void Ship(GameState s, int id)
        {
            s.Item(id).State = ItemState.Loaded;
            s.Item(id).Location = null;
        }
    }
}
