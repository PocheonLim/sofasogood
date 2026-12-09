using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Tests
{
    /// <summary>시뮬레이션 테스트 공통 도우미.</summary>
    public static class SimTestKit
    {
        /// <summary>직원 없이 새 게임을 만든다 (디버그 커맨드 허용).</summary>
        public static Simulation NewSim(DataSet data, ulong seed = 1)
        {
            var s = Simulation.NewGame(data, seed);
            s.Workers.Clear();
            return new Simulation(data, s) { AllowDebug = true };
        }

        /// <summary>스테이션 workSpot에 서서 작업 중인 직원을 하나 놓는다 (WorkerSystem 없이 테스트할 때).</summary>
        public static Worker PlaceWorker(Simulation sim, string stationId, int craft = 50, int spotIndex = 0, string assignment = null)
        {
            var def = FindStation(sim.Factory, stationId);
            var spot = def.WorkSpots[spotIndex];
            var w = new Worker
            {
                Id = sim.State.NextWorkerId++,
                Name = "test",
                Craft = craft,
                Stamina = 50,
                Assignment = assignment ?? stationId,
                State = WorkerState.Working,
                TargetStation = stationId,
                TargetSpot = spot,
                HasTargetSpot = true,
                X = spot.X, Y = spot.Y, PrevX = spot.X, PrevY = spot.Y,
            };
            sim.State.Workers.Add(w);
            return w;
        }

        /// <summary>공장 정의에서 스테이션을 찾는다.</summary>
        public static StationDef FindStation(FactoryDef f, string id)
        {
            foreach (var st in f.Stations) if (st.Id == id) return st;
            return null;
        }

        /// <summary>n스텝 진행.</summary>
        public static void Run(Simulation sim, int steps)
        {
            for (int i = 0; i < steps; i++) sim.Step(sim.Data.Config.SimStep);
        }
    }
}
