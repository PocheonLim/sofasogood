using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>캡처 시나리오와 디버그 키(F10)가 함께 쓰는 시작 상태 묶음.</summary>
    public static class DebugScenarios
    {
        /// <summary>
        /// 주문 3개 분량의 자재를 내린다 (M1.6 주문·트럭이 생기기 전 임시: 가짜 주문 ID는 음수).
        /// 픽업일은 지금으로부터 12·14·16일 뒤.
        /// </summary>
        public static void AddSampleOrders(Simulation sim)
        {
            double today = sim.State.TotalDays;
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 10, today + 12, -1));
            sim.Enqueue(new DebugAddMaterialCommand("bookshelf", 8, today + 14, -2));
            sim.Enqueue(new DebugAddMaterialCommand("bed_headboard", 6, today + 16, -3));
        }

        /// <summary>
        /// 엣지 병목: 가공·엣지·조립·포장에 1명씩, 겸업 끔, 2인 작업인 침대 헤드 자재 20개.
        /// 엣지는 1명이라 3배 느려져 엣지 입력 버퍼와 가공 출력 버퍼가 꽉 찬다.
        /// </summary>
        public static void BottleneckEdge(Simulation sim)
        {
            var s = sim.State;
            var f = sim.Factory;
            foreach (var st in new[] { "st_asm" })
            {
                var rng = new Rng(s.Rng);
                s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, st, WorkerOps.HomeSpot(f, st)));
                s.Rng = rng.State;
            }
            sim.Enqueue(new SetMultitaskCommand(false));
            sim.Enqueue(new DebugAddMaterialCommand("bed_headboard", 20, s.TotalDays + 14, -1));
        }

        /// <summary>담당이 stationId인 첫 직원 ID. 없으면 -1.</summary>
        public static int FindWorkerAt(Simulation sim, string stationId)
        {
            foreach (var w in sim.State.Workers) if (w.Assignment == stationId) return w.Id;
            return -1;
        }
    }
}
