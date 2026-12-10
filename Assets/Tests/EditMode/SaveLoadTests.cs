using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    /// <summary>세이브·로드 (M1.10, SPEC 7.9·11).</summary>
    public class SaveLoadTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.LoadReal();

        static void RunDays(Simulation sim, double days)
        {
            int n = (int)System.Math.Round(days * sim.Data.Config.SecondsPerDay / sim.Data.Config.SimStep);
            for (int i = 0; i < n; i++) sim.Step(sim.Data.Config.SimStep);
        }

        int DaysPerMonth => _data.Config.DaysPerWeek * _data.Config.WeeksPerMonth;

        /// <summary>골라 받기 봇처럼 제안을 받으며 돌린다 (주문·트럭·운반이 진행 중인 상태를 만들려고).</summary>
        static void Play(Simulation sim, double days)
        {
            int n = (int)System.Math.Round(days * sim.Data.Config.SecondsPerDay / sim.Data.Config.SimStep);
            for (int i = 0; i < n; i++)
            {
                var s = sim.State;
                if (s.Offers.Count > 0 && AcceptOfferCommand.CanAccept(s, sim.Factory)) sim.Enqueue(new AcceptOfferCommand(s.Offers[0].Id));
                foreach (var st in s.Stations) if (st.Broken && !st.RepairCalled) sim.Enqueue(new CallRepairCommand(st.Id));
                sim.Step(sim.Data.Config.SimStep);
            }
        }

        [Test]
        public void RoundTrip_SameJson()
        {
            var sim = new Simulation(_data, Simulation.NewGame(_data, 11));
            Play(sim, 9.3);
            string json = SaveCodec.Serialize(sim.State);
            var file = SaveCodec.Deserialize(json, out string err);
            Assert.IsNull(err);
            Assert.AreEqual(SaveCodec.CurrentVersion, file.Version);
            Assert.AreEqual(sim.State.TotalDays, file.SavedAtGameDay);
            Assert.AreEqual(SaveCodec.Fingerprint(sim.State), SaveCodec.Fingerprint(file.State));
        }

        [Test]
        public void SaveMidGame_LoadAndRunOneMonth_EqualsNoSave()
        {
            // 주문·트럭·운반·고장이 진행 중인 아무 시점(9.3일)에 저장 → 로드해서 한 달 더 = 저장 없이 한 달 더
            var a = new Simulation(_data, Simulation.NewGame(_data, 21));
            Play(a, 9.3);
            string json = SaveCodec.Serialize(a.State);
            var b = new Simulation(_data, SaveCodec.Deserialize(json, out _).State);
            Play(a, DaysPerMonth);
            Play(b, DaysPerMonth);
            Assert.Greater(a.State.Orders.Count, 0, "주문이 진행된 상태여야 의미가 있다");
            Assert.AreEqual(SaveCodec.Fingerprint(a.State), SaveCodec.Fingerprint(b.State));
        }

        [Test]
        public void BadOrNewerFile_Rejected()
        {
            Assert.IsNull(SaveCodec.Deserialize("{ not json", out string e1));
            Assert.IsNotNull(e1);
            Assert.IsNull(SaveCodec.Deserialize("{\"Version\":99,\"State\":{}}", out string e2));
            Assert.IsNotNull(e2);
        }
    }

    /// <summary>결정론 (SPEC 11): 같은 시드·같은 입력이면 3개월 뒤 상태가 같다.</summary>
    public class DeterminismTests
    {
        [Test]
        public void SameSeed_ThreeMonths_SameState()
        {
            var data = TestData.LoadReal();
            string Run()
            {
                var sim = new Simulation(data, Simulation.NewGame(data, 7));
                int n = (int)System.Math.Round(3 * data.Config.DaysPerWeek * data.Config.WeeksPerMonth * data.Config.SecondsPerDay / data.Config.SimStep);
                for (int i = 0; i < n; i++)
                {
                    var s = sim.State;
                    if (s.Offers.Count > 0 && AcceptOfferCommand.CanAccept(s, sim.Factory)) sim.Enqueue(new AcceptOfferCommand(s.Offers[0].Id));
                    foreach (var st in s.Stations) if (st.Broken && !st.RepairCalled) sim.Enqueue(new CallRepairCommand(st.Id));
                    sim.Step(data.Config.SimStep);
                }
                Assert.Greater(sim.State.Reports.Count, 2);
                return SaveCodec.Fingerprint(sim.State);
            }
            Assert.AreEqual(Run(), Run());
        }
    }
}
