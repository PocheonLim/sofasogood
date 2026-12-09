using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    public class StationSpeedTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        double Factor(int present, int required, double craft) => ProductionSystem.SpeedFactor(present, required, craft, _data.Balance, _data.Workers);

        [Test]
        public void Craft50_ExactlyRequired_IsBaseSpeed() => Assert.AreEqual(1.0, Factor(1, 1, 50), 1e-9);

        [Test]
        public void SkillRange_0_6_To_1_4()
        {
            Assert.AreEqual(0.6, Factor(1, 1, 0), 1e-9);
            Assert.AreEqual(1.4, Factor(1, 1, 100), 1e-9);
        }

        [Test]
        public void Understaffed_IsThreeTimesSlowerPerMissingWorker()
        {
            Assert.AreEqual(1.0 / 3, Factor(1, 2, 50), 1e-9);
            Assert.AreEqual(1.0 / 9, Factor(1, 3, 50), 1e-9);
        }

        [Test]
        public void Overstaffed_Gets25PercentPerExtraWorker()
        {
            Assert.AreEqual(1.25, Factor(2, 1, 50), 1e-9);
            Assert.AreEqual(1.5, Factor(3, 1, 50), 1e-9);
        }

        [Test]
        public void NobodyPresent_IsZero() => Assert.AreEqual(0, Factor(0, 1, 50));

        [Test]
        public void SkillUsesAverageCraft()
        {
            // 두 명 craft 30, 70 → 평균 50 → skill 1.0
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_edge", 30, 0);
            SimTestKit.PlaceWorker(sim, "st_edge", 70, 1);
            int steps = StepsToFinish(sim, "st_edge", "bed_headboard", 1);
            Assert.AreEqual(Steps(6.0), steps, 1);
        }

        int Steps(double seconds) => (int)System.Math.Ceiling(seconds / _data.Config.SimStep - 1e-6);

        /// <summary>아이템 하나를 스테이션 입력에 넣고 출력에 나올 때까지 걸린 스텝 수.</summary>
        int StepsToFinish(Simulation sim, string stationId, string productId, int stepIndex)
        {
            var s = sim.State;
            var st = s.Station(stationId);
            var it = new Item { Id = s.NextItemId++, ProductId = productId, StepIndex = stepIndex, State = ItemState.Queued, PickupDay = 10, Location = stationId };
            s.Items.Add(it);
            st.Input.Add(it.Id);
            for (int n = 1; n < 100000; n++)
            {
                sim.Step(_data.Config.SimStep);
                if (it.StepIndex > stepIndex) return n; // 완료 즉시 다음 공정으로 넘어갈 수 있어 Output이 아니라 StepIndex로 판정
            }
            return -1;
        }

        [Test]
        public void NightstandCut_4Seconds_WithOneAverageWorker()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_cut");
            Assert.AreEqual(Steps(4.0), StepsToFinish(sim, "st_cut", "nightstand", 0), 1);
        }

        [Test]
        public void BedEdge_OneWorker_Takes18Seconds_TwoWorkers6()
        {
            // SPEC 예시: 2인 작업(침대 헤드 엣지 6초)을 craft 50 1명이 하면 18초, 2명이면 6초
            var one = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(one, "st_edge");
            Assert.AreEqual(Steps(18.0), StepsToFinish(one, "st_edge", "bed_headboard", 1), 1);

            var two = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(two, "st_edge", 50, 0);
            SimTestKit.PlaceWorker(two, "st_edge", 50, 1);
            Assert.AreEqual(Steps(6.0), StepsToFinish(two, "st_edge", "bed_headboard", 1), 1);
        }

        [Test]
        public void NightstandPack_TwoWorkers_Overstaffed()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 0);
            SimTestKit.PlaceWorker(sim, "st_pack", 50, 1);
            Assert.AreEqual(Steps(2.0 / 1.25), StepsToFinish(sim, "st_pack", "nightstand", 3), 1);
        }

        [Test]
        public void BrokenMachine_StopsProgress()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_cut");
            sim.State.Station("st_cut").Broken = true;
            Assert.AreEqual(-1, StepsToFinishLimited(sim, "st_cut", "nightstand", 0, 2000));
            Assert.AreEqual(0, sim.State.Station("st_cut").Progress);
        }

        [Test]
        public void BrokenFlag_IgnoredForNonMachineProcess()
        {
            var sim = SimTestKit.NewSim(_data);
            SimTestKit.PlaceWorker(sim, "st_asm");
            sim.State.Station("st_asm").Broken = true;
            Assert.AreEqual(Steps(4.0), StepsToFinish(sim, "st_asm", "nightstand", 2), 1);
        }

        int StepsToFinishLimited(Simulation sim, string stationId, string productId, int stepIndex, int limit)
        {
            var s = sim.State;
            var st = s.Station(stationId);
            var it = new Item { Id = s.NextItemId++, ProductId = productId, StepIndex = stepIndex, State = ItemState.Queued, PickupDay = 10, Location = stationId };
            s.Items.Add(it);
            st.Input.Add(it.Id);
            for (int n = 1; n <= limit; n++)
            {
                sim.Step(_data.Config.SimStep);
                if (it.StepIndex > stepIndex) return n; // 완료 즉시 다음 공정으로 넘어갈 수 있어 Output이 아니라 StepIndex로 판정
            }
            return -1;
        }
    }
}
