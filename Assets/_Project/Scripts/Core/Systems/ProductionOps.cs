using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>아이템 생성 등 여러 시스템·커맨드가 함께 쓰는 생산 관련 조작.</summary>
    public static class ProductionOps
    {
        /// <summary>자재 더미에 자재를 qty개 내린다 (용량까지). 실제로 내린 개수를 돌려준다.</summary>
        public static int AddMaterial(GameState s, FactoryDef f, int orderId, string productId, int qty, double pickupDay)
        {
            int n = 0;
            while (n < qty && s.MaterialPile.Count < f.MaterialIn.Capacity)
            {
                var it = new Item
                {
                    Id = s.NextItemId++,
                    OrderId = orderId,
                    ProductId = productId,
                    StepIndex = 0,
                    State = ItemState.Raw,
                    PickupDay = pickupDay,
                    Location = LocationIds.MaterialIn,
                };
                s.Items.Add(it);
                s.MaterialPile.Add(it.Id);
                n++;
            }
            return n;
        }
    }
}
