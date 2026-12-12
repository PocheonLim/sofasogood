using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>2인 작업 (침대 공장 5차 피드백, 자동화 원칙): 혼자도 하고 둘이면 정확히 2배, 정원 2명, 놀지 않기.</summary>
    public class PairWorkTests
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

        // ---- 놀지 않기 ----

        /// <summary>앞 공정에 사람이 필요해도 조립 담당은 혼자 조립을 시작하고, 일이 끝난 가공 담당이 합류해 둘이 된다.</summary>
        [Test]
        public void Assembly_StartsAlone_OtherJoinsWhenFree()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PlaceWorker(sim, "st_asm");
            SimTestKit.PutOnInput(sim, "st_asm", 1, "bed");
            var raw = Bed(sim, "st_cut", 0.2);
            raw.StepIndex = 0;
            s.CartAt("st_cut.out").Closed = false;
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Station("st_asm").Progress > 0.02, 100), 0, "짝이 없어도 혼자 시작한다\n" + SimTestKit.Dump(sim));
            // M2R: 같은 순위면 완성에 가까운 조립이 먼저라, 가공하던 직원도 조립에 합류한다 (가공 진행은 그대로 남는다)
            int edge = SimTestKit.RunUntil(sim, () => s.Workers.Count(w => w.IsWorkingAt("st_asm")) == 2 || s.Station("st_asm").Current < 0, 1500);
            Assert.Greater(edge, 0);
        }

        /// <summary>일 없는 짝이 있으면 조립에 합류해 정확히 2배가 된다.</summary>
        [Test]
        public void IdleWorker_JoinsAssembly()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_asm");
            SimTestKit.PlaceWorker(sim, "st_cut");
            SimTestKit.PutOnInput(sim, "st_asm", 1, "bed");
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Workers.Count(w => w.IsWorkingAt("st_asm")) == 2, 400), 0, SimTestKit.Dump(sim));
            Assert.Less(s.Station("st_asm").Progress, 0.8);
        }

        /// <summary>조립할 것이 하나뿐이면 셋 중 둘만 조립하고, 셋째는 그리로 가지 않는다.</summary>
        [Test]
        public void PairWork_CapTwo_ThirdDoesNotJoin()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            for (int i = 0; i < 2; i++) SimTestKit.PlaceWorker(sim, "st_asm", 50, i);
            SimTestKit.PlaceWorker(sim, "st_edge", 50, 0, "st_asm");
            SimTestKit.PutOnInput(sim, "st_asm", 2, "bed");
            for (int n = 0; n < 2000; n++)
            {
                sim.Step(_data.Config.SimStep);
                foreach (var st in new[] { "st_asm", "st_pack" })
                    Assert.LessOrEqual(s.Workers.Count(w => w.TargetStation == st && w.Task == null), 2, SimTestKit.Dump(sim));
                foreach (var w in s.Workers.Where(w => w.Task != null && w.Task.Kind == HaulKind.Lift))
                    Assert.LessOrEqual(s.Workers.Count(o => o.Task != null && o.Task.Kind == HaulKind.Lift && o.Task.ItemId == w.Task.ItemId), 2, SimTestKit.Dump(sim));
            }
        }

        /// <summary>담당만 있고 담당 공정에 일이 없으면 다른 공정 일을 한다 (담당 때문에 놀지 않는다).</summary>
        [TestCase("st_cut")]
        [TestCase("st_edge")]
        [TestCase("st_asm")]
        [TestCase("st_pack")]
        public void AssignmentIsPreference_NobodyIdlesWhileWorkExists(string assignment)
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, assignment);
            var beds = SimTestKit.PutOnInput(sim, "st_cut", 1, "bed");
            beds.AddRange(SimTestKit.PutOnInput(sim, "st_asm", 1, "bed"));
            Assert.Greater(SimTestKit.RunUntil(sim, () => beds.All(b => b.StepIndex >= 4 && b.State != ItemState.Carried && b.State != ItemState.InProcess), 6000), 0, SimTestKit.Dump(sim));
        }

        /// <summary>1개만 남은 앞 공정 대차의 물건을, 일 없는 직원이 들어 작업 중인 투입 대차로 옮긴다.</summary>
        [Test]
        public void Merge_OneLeft_CarriedIntoWorkingCart()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PlaceWorker(sim, "st_cut");
            var input = SimTestKit.PutCart(sim, "st_edge.in", 3, "edge", "bed", true);
            var one = SimTestKit.PutCart(sim, "st_cut.out", 1, "edge", "bed");
            int id = one.Items[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () => input.Items.Contains(id), 400), 0, SimTestKit.Dump(sim));
            Assert.IsTrue(one.IsEmpty);
        }

        /// <summary>조립이 끝나고 포장대가 비었으면 내려놓지 않고 바로 포장대에 올린다.</summary>
        [TestCase(1)]
        [TestCase(2)]
        public void Assembled_GoesStraightToPackTable(int crew)
        {
            var sim = SimTestKit.NewSim(_data);
            for (int i = 0; i < crew; i++) SimTestKit.PlaceWorker(sim, "st_asm", 50, i);
            SimTestKit.PlaceWorker(sim, "st_cut");
            var bed = SimTestKit.PutOnInput(sim, "st_asm", 1, "bed")[0];
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                Assert.AreNotEqual(ItemState.OnFloor, bed.StepIndex == 3 ? bed.State : ItemState.Carried, "중간에 내려놓았다\n" + SimTestKit.Dump(sim));
                return sim.State.Station("st_pack").Current == bed.Id;
            }, 2000), 0, SimTestKit.Dump(sim));
        }

        /// <summary>
        /// 3명 흐름: A가 혼자 조립 시작 → B가 도움 → 둘이 포장대에 올림 → B와 C가 포장하는 동안 A는 다음 조립 → B는 다시 조립을 돕고 C는 혼자 내린다.
        /// </summary>
        [Test]
        public void ThreeWorkers_Flow()
        {
            var sim = SimTestKit.NewSim(_data);
            var s = sim.State;
            var a = SimTestKit.PlaceWorker(sim, "st_asm", 50, 0);
            var b = SimTestKit.PlaceWorker(sim, "st_cut", 50, 0, "st_none");
            b.Assignment = null;
            var c = SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            var beds = SimTestKit.PutOnInput(sim, "st_asm", 3, "bed");
            var asm = s.Station("st_asm");
            var pack = s.Station("st_pack");
            string D() => SimTestKit.Dump(sim);
            bool At(Worker w, string st) => w.IsWorkingAt(st);
            Assert.Greater(SimTestKit.RunUntil(sim, () => asm.Current >= 0 && At(a, "st_asm") && !At(b, "st_asm") && !At(c, "st_asm"), 200), 0, "A가 혼자 시작\n" + D());
            Assert.Greater(SimTestKit.RunUntil(sim, () => At(a, "st_asm") && (At(b, "st_asm") || At(c, "st_asm")), 400), 0, "짝 합류\n" + D());
            var x = s.Item(asm.Current);
            Assert.Greater(SimTestKit.RunUntil(sim, () => x.State == ItemState.Carried, 600), 0, D());
            var pair = s.Workers.Where(w => w.Task != null && w.Task.Kind == HaulKind.Lift && w.Task.ItemId == x.Id).ToList();
            Assert.AreEqual(2, pair.Count, "둘이 올린다\n" + D());
            var helper = pair.First(w => w != a);
            var third = s.Workers.First(w => !pair.Contains(w));
            Assert.Greater(SimTestKit.RunUntil(sim, () => pack.Current == x.Id && At(helper, "st_pack") && At(third, "st_pack") && At(a, "st_asm") && asm.Current >= 0 && asm.Current != x.Id, 600), 0, "B·C가 포장, A는 다음 조립\n" + D());
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Workers.Any(w => w.Task != null && w.Task.Solo && w.Task.ItemId == x.Id), 400), 0, "한 명이 혼자 내린다\n" + D());
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.Workers.Count(w => At(w, "st_asm")) == 2, 400), 0, "다시 조립을 돕는다\n" + D());
            Assert.Greater(SimTestKit.RunUntil(sim, () => beds.All(q => q.StepIndex >= 4 && (q.State == ItemState.OnCart || q.State == ItemState.OnFloor)), 4000), 0, D());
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
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.CartAt("st_edge.out") != null, 1500), 0, "빈 대차가 놓인다\n" + SimTestKit.Dump(sim));
            // M2R: 혼자인 직원은 완성에 가까운 조립을 먼저 하고, 그 뒤 엣지를 이어 간다
            Assert.Greater(SimTestKit.RunUntil(sim, () => s.CartAt("st_edge.out") != null && s.CartAt("st_edge.out").Items.Count > 0, 8000), 0, "엣지가 이어진다\n" + SimTestKit.Dump(sim));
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
            Assert.AreEqual(6, s.CartAt("st_cut.in").Items.Count + (s.Station("st_cut").Current >= 0 ? 1 : 0), "6개를 한 대차에 (놓자마자 하나를 꺼내 시작했을 수 있다)");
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
            // 미리 와서 기다리던 가공 작업자가 놓자마자 하나를 꺼내 시작했을 수 있다
            Assert.AreEqual(6, s.CartAt("st_cut.in").Items.Count + (s.Station("st_cut").Current >= 0 ? 1 : 0) + (s.Station("st_cut2").Current >= 0 ? 1 : 0), SimTestKit.Dump(sim)); // 두 가공 자리
        }

        /// <summary>포장 완료품은 포장대 옆 대차에 모으고, 주문 수량이 다 모이면 한 번에 완성품 구역으로 옮겨 한 더미로 내린다 (M2R2: 대차째 두지 않는다).</summary>
        [Test]
        public void Packed_CollectedOnCart_MovedAtOnce_UnstackedIntoOnePile()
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
                else if (cart.HaulerId >= 0 && s.FloorStacks.Count == 0) Assert.AreEqual(3, cart.Items.Count, "다 모이기 전에 옮겼다\n" + SimTestKit.Dump(sim));
                return s.FloorStacks.Sum(f => f.Items.Count) == 3;
            }, 6000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(3, max);
            Assert.AreEqual(1, s.FloorStacks.Count, "한 더미로 내린다");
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
