using SofaSoGood.Core.Sim;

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
    }
}
