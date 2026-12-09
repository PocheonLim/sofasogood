using SofaSoGood.Core.Model;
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
        /// 엣지는 1명이라 3배 느려져 엣지 투입 대차와 가공 완료 대차가 가득 찬다 (파렛트 2개).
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

        /// <summary>
        /// 물류 흐름 (M1.5R): 시작 직원 3명 + 조립 1명, 주문 3개 분량 자재 파렛트 3개.
        /// 출고 바닥 쌓기(R.6) 전이라 출고 영역 4칸이 대차로 차면 막힌다 (막힘 장면).
        /// </summary>
        public static void LogisticsFlow(Simulation sim)
        {
            var s = sim.State;
            var rng = new Rng(s.Rng);
            s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, "st_asm", WorkerOps.HomeSpot(sim.Factory, "st_asm")));
            s.Rng = rng.State;
            AddSampleOrders(sim);
        }

        /// <summary>
        /// 2인 운반 (assembly_pair): 포장 담당을 조립으로 바꾸고 조립 담당 1명을 더해 조립 2명·포장 담당 없음.
        /// 엣지까지 끝난 침대 헤드 4개를 조립 투입 대차에 싣고 시작한다.
        /// </summary>
        public static void AssemblyPair(Simulation sim)
        {
            var s = sim.State;
            foreach (var w in s.Workers) if (w.Assignment == "st_pack") w.Assignment = "st_asm";
            var rng = new Rng(s.Rng);
            s.Workers.Add(WorkerOps.CreateRandom(s, sim.Data, rng, "st_asm", WorkerOps.HomeSpot(sim.Factory, "st_asm")));
            s.Rng = rng.State;
            var cart = s.CartAt("st_asm.in");
            var route = sim.Data.Product("bed_headboard").Route;
            int step = 0;
            while (step < route.Length && route[step].Process != "assemble") step++;
            for (int i = 0; i < 4; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed_headboard", StepIndex = step, PickupDay = 10 + i };
                s.Items.Add(it);
                ProductionOps.LoadOnto(s, sim.Data, cart, it);
            }
        }

        /// <summary>담당이 stationId인 첫 직원 ID. 없으면 -1.</summary>
        public static int FindWorkerAt(Simulation sim, string stationId)
        {
            foreach (var w in sim.State.Workers) if (w.Assignment == stationId) return w.Id;
            return -1;
        }
    }
}
