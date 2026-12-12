using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    /// <summary>디버그 도구와 스테이션 하루 통계 (M1.11, SPEC 9장).</summary>
    public class DebugToolsTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation New(bool debug)
        {
            var s = SimTestKit.NewGame(_data, 4);
            s.FirstOfferDone = true;
            return new Simulation(_data, s) { AllowDebug = debug };
        }

        [Test]
        public void AddCash_OnlyInDebug()
        {
            var off = New(false);
            long c0 = off.State.Cash;
            off.Enqueue(new DebugAddCashCommand());
            off.Step(_data.Config.SimStep);
            Assert.AreEqual(c0, off.State.Cash, "릴리스에서는 무시");
            var on = New(true);
            on.Enqueue(new DebugAddCashCommand());
            on.Step(_data.Config.SimStep);
            Assert.AreEqual(c0 + _data.Config.DebugCashAmount, on.State.Cash);
        }

        [Test]
        public void SpawnOffer_UpToMaxOpen()
        {
            var sim = New(true);
            for (int i = 0; i < _data.Offers.MaxOpenOffers + 2; i++) sim.Enqueue(new DebugSpawnOfferCommand());
            sim.Step(_data.Config.SimStep);
            Assert.AreEqual(_data.Offers.MaxOpenOffers, sim.State.Offers.Count);
            var off = New(false);
            off.Enqueue(new DebugSpawnOfferCommand());
            off.Step(_data.Config.SimStep);
            Assert.AreEqual(0, off.State.Offers.Count);
        }

        [Test]
        public void StationDayStats_RollOverAtDayStart()
        {
            var sim = New(true);
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 24, 20));
            int perDay = (int)System.Math.Round(_data.Config.SecondsPerDay / _data.Config.SimStep);
            for (int i = 0; i < perDay * 4; i++) sim.Step(_data.Config.SimStep); // M2R: 빈 대차에 실어 대기 칸을 거쳐 들어가 첫 가공이 조금 늦다
            var cut = sim.State.Station("st_cut");
            var lane = sim.State.Station("st_cut2"); // 가공 라인의 두 번째 자리
            Assert.Greater(cut.LastDayDone + cut.DayDone + lane.LastDayDone + lane.DayDone, 0, "가공이 무언가 끝냈다\n" + SimTestKit.Dump(sim));
            Assert.That(sim.State.Stations.All(st => st.LastDayUtilization >= 0 && st.LastDayUtilization <= 1));
            Assert.That(sim.State.Stations.Any(st => st.LastDayUtilization > 0), "어제 가동률이 잡힌다");
            Assert.Less(cut.DayBusySeconds, _data.Config.SecondsPerDay + 1e-6);
        }
    }
}
