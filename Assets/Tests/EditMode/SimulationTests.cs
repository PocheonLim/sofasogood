using System.Linq;
using System.Collections.Generic;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    public class SimulationTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        Simulation NewSim(bool debug = false) => new Simulation(_data, SimTestKit.NewGame(_data, 123)) { AllowDebug = debug };

        [Test]
        public void NewGame_UsesDefaultSpeed_AndStartFactory()
        {
            var s = SimTestKit.NewGame(_data, 5);
            Assert.AreEqual(_data.Config.DefaultSpeedIndex, s.SpeedIndex);
            Assert.AreEqual(_data.Config.StartFactory, s.FactoryId);
            Assert.AreEqual(5UL, s.Seed);
        }

        [Test]
        public void NewGame_ConfigSeedOverridesEntropy()
        {
            _data.Config.RngSeed = 99;
            Assert.AreEqual(99UL, SimTestKit.NewGame(_data, 5).Seed);
        }

        [Test]
        public void Command_AppliedAtNextStep_NotBefore()
        {
            var sim = NewSim();
            sim.Enqueue(new SetSpeedCommand(3));
            Assert.AreEqual(_data.Config.DefaultSpeedIndex, sim.State.SpeedIndex);
            sim.Step(_data.Config.SimStep);
            Assert.AreEqual(3, sim.State.SpeedIndex);
            Assert.AreEqual(4.0, sim.SpeedMultiplier);
        }

        [Test]
        public void SetSpeed_EmitsEvent()
        {
            var sim = NewSim();
            sim.Enqueue(new SetSpeedCommand(2));
            sim.Step(_data.Config.SimStep);
            var events = new List<SimEvent>();
            sim.DrainEvents(events);
            var speed = events.OfType<SpeedChanged>().ToList(); // M1.6: 첫 스텝에는 첫 제안 이벤트(OfferCreated)도 나온다
            Assert.AreEqual(1, speed.Count);
            Assert.AreEqual(2, speed[0].SpeedIndex);
            events.Clear();
            sim.DrainEvents(events);
            Assert.AreEqual(0, events.Count);
        }

        [Test]
        public void SetSpeed_InvalidIndexIgnored()
        {
            var sim = NewSim();
            sim.Enqueue(new SetSpeedCommand(-1));
            sim.Enqueue(new SetSpeedCommand(99));
            sim.Step(_data.Config.SimStep);
            Assert.AreEqual(_data.Config.DefaultSpeedIndex, sim.State.SpeedIndex);
        }

        [Test]
        public void DebugSpeed_RequiresAllowDebug()
        {
            int dbg = SpeedTable.DebugIndex(_data.Config);
            var normal = NewSim(false);
            normal.Enqueue(new SetSpeedCommand(dbg));
            normal.Step(_data.Config.SimStep);
            Assert.AreNotEqual(dbg, normal.State.SpeedIndex);

            var debug = NewSim(true);
            debug.Enqueue(new SetSpeedCommand(dbg));
            debug.Step(_data.Config.SimStep);
            Assert.AreEqual(dbg, debug.State.SpeedIndex);
            Assert.AreEqual(_data.Config.DebugSpeed, debug.SpeedMultiplier);
        }

        [Test]
        public void ApplyCommands_WorksWhilePaused_WithoutAdvancingTime()
        {
            var sim = NewSim();
            sim.Enqueue(new SetSpeedCommand(0));
            sim.Step(_data.Config.SimStep);
            long tick = sim.State.Tick;
            sim.Enqueue(new SetSpeedCommand(1));
            sim.ApplyCommands();
            Assert.AreEqual(1, sim.State.SpeedIndex);
            Assert.AreEqual(tick, sim.State.Tick);
        }

        [Test]
        public void Step_AdvancesTickAndTime()
        {
            var sim = NewSim();
            for (int i = 0; i < 20; i++) sim.Step(_data.Config.SimStep);
            Assert.AreEqual(20, sim.State.Tick);
            Assert.AreEqual(20 * _data.Config.SimStep, sim.State.SimTime, 1e-9);
        }
    }
}
