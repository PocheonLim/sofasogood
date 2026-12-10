using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>아이템 생성, 단계 이름, 대차 적재 등 여러 시스템·커맨드가 함께 쓰는 조작.</summary>
    public static class ProductionOps
    {
        /// <summary>단계 이름: 공정을 하나도 안 거쳤으면 "raw", 아니면 마지막으로 마친 공정의 doneStage.</summary>
        public static string Stage(DataSet data, Item it)
        {
            if (it.StepIndex <= 0) return "raw";
            var route = data.Product(it.ProductId).Route;
            int k = it.StepIndex - 1 < route.Length ? it.StepIndex - 1 : route.Length - 1;
            return data.Process(route[k].Process).DoneStage;
        }

        /// <summary>아이템이 다음에 갈 공정 ID. route를 다 마쳤으면 null.</summary>
        public static string NextProcess(DataSet data, Item it)
        {
            var route = data.Product(it.ProductId).Route;
            return it.StepIndex < route.Length ? route[it.StepIndex].Process : null;
        }

        /// <summary>route를 다 마친 완성품인지.</summary>
        public static bool IsFinished(DataSet data, Item it) => it.StepIndex >= data.Product(it.ProductId).Route.Length;

        /// <summary>대차의 적재 한도 (실린 품목·단계 기준). 비어 있으면 0.</summary>
        public static int Capacity(GameState s, DataSet data, Cart c)
        {
            if (c.Items.Count == 0) return 0;
            var it = s.Item(c.Items[0]);
            return data.Product(it.ProductId).CartCapFor(Stage(data, it));
        }

        /// <summary>대차 적재율 0~1 (비어 있으면 0).</summary>
        public static double Load(GameState s, DataSet data, Cart c)
        {
            int cap = Capacity(s, data, c);
            return cap > 0 ? (double)c.Items.Count / cap : 0;
        }

        /// <summary>
        /// 대차에 아이템을 실을 수 있는지 (한 품목만, 닫힘·한도 확인). 품목이 달라 못 실으면 대차를 닫는다.
        /// 실을 수 없으면 막힘 사유를, 실을 수 있으면 null을 돌려준다.
        /// </summary>
        public static string CanLoad(GameState s, DataSet data, Cart c, Item it)
        {
            if (c.Items.Count > 0 && c.ProductId != it.ProductId)
            {
                c.Closed = true;
                return StationBlock.OutputClosed;
            }
            if (c.Closed) return StationBlock.OutputFull;
            int cap = data.Product(it.ProductId).CartCapFor(Stage(data, it));
            if (c.Items.Count >= cap) { c.Closed = true; return StationBlock.OutputFull; }
            return null;
        }

        /// <summary>
        /// 완료 대차가 다음 아이템(next, 같은 품목으로 처리될 아이템)을 받을 수 없는 사유. 받을 수 있거나 대차 스테이션이 아니면 null.
        /// 상태를 바꾸지 않는다 (판단에서도 부른다).
        /// </summary>
        public static string OutputBlock(GameState s, SpotTable spots, int index, Item next)
        {
            if (spots.StationDrops[index].Count > 0) return null;
            if (spots.StationOut[index] == null) return null;
            if (OutputCart(s, spots, index, next) != null) return null;
            // 받을 대차가 없다: 사유는 품목이 다름 → 가득 참 → 대차 없음 순
            bool mismatch = false, full = false;
            for (int k = 0; k < 2; k++)
            {
                var sp = k == 0 ? spots.StationOut[index] : spots.StationOut2[index];
                var c = sp == null ? null : s.CartAt(sp.Id);
                if (c == null) continue;
                if (c.Items.Count > 0 && next != null && c.ProductId != next.ProductId) mismatch = true;
                else if (c.Closed) full = true;
            }
            return mismatch ? StationBlock.OutputClosed : full ? StationBlock.OutputFull : StationBlock.NoOutputCart;
        }

        /// <summary>
        /// 다음 아이템(next)을 실을 완료 대차: 같은 품목으로 채우던(닫히지 않은) 대차 → 빈 대차 (완료 자리 2칸이면 둘 중). 없으면 null.
        /// </summary>
        public static Cart OutputCart(GameState s, SpotTable spots, int index, Item next)
        {
            Cart empty = null;
            for (int k = 0; k < 2; k++)
            {
                var sp = k == 0 ? spots.StationOut[index] : spots.StationOut2[index];
                var c = sp == null ? null : s.CartAt(sp.Id);
                if (c == null || c.Closed) continue;
                if (c.Items.Count == 0) { if (empty == null) empty = c; continue; }
                if (next == null || c.ProductId == next.ProductId) return c;
            }
            return empty;
        }

        /// <summary>다음 아이템과 품목이 달라 받을 수 없는 채우던 완료 대차를 닫는다 (닫힌 대차는 바로 당겨 갈 수 있다).</summary>
        public static void CloseMismatchedOutputs(GameState s, SpotTable spots, int index, Item next)
        {
            for (int k = 0; k < 2; k++)
            {
                var sp = k == 0 ? spots.StationOut[index] : spots.StationOut2[index];
                var c = sp == null ? null : s.CartAt(sp.Id);
                if (c != null && c.Items.Count > 0 && next != null && c.ProductId != next.ProductId) c.Closed = true;
            }
        }

        /// <summary>대차에 싣는다 (CanLoad 확인 뒤). 한도에 닿으면 닫는다.</summary>
        public static void LoadOnto(GameState s, DataSet data, Cart c, Item it)
        {
            c.Items.Add(it.Id);
            c.ProductId = it.ProductId;
            it.State = ItemState.OnCart;
            it.Location = "cart." + c.Id;
            if (c.Items.Count >= data.Product(it.ProductId).CartCapFor(Stage(data, it))) c.Closed = true;
        }

        /// <summary>대차에서 픽업일이 가장 빠른 아이템(같으면 ID 작은 것)의 인덱스. 비어 있으면 -1.</summary>
        public static int PickEarliest(GameState s, System.Collections.Generic.List<int> ids)
        {
            int best = -1;
            Item bi = null;
            for (int i = 0; i < ids.Count; i++)
            {
                var it = s.Item(ids[i]);
                if (bi == null || it.PickupDay < bi.PickupDay || (it.PickupDay == bi.PickupDay && it.Id < bi.Id))
                {
                    best = i;
                    bi = it;
                }
            }
            return best;
        }

        /// <summary>
        /// 자재를 파렛트로 만들어 빈 파렛트 자리에 내린다 (파렛트 하나 = palletCap개). 실제로 내린 개수를 돌려준다.
        /// 파렛트 자리가 모자라면 남는 수량은 버린다.
        /// </summary>
        public static int AddMaterial(GameState s, DataSet data, SpotTable spots, int orderId, string productId, int qty, double pickupDay)
        {
            var product = data.Product(productId);
            int done = 0;
            foreach (var sp in spots.Pallets)
            {
                if (done >= qty) break;
                if (s.PalletAt(sp.Id) != null) continue;
                var pallet = new Pallet { Id = s.NextPalletId++, SpotId = sp.Id, ProductId = productId };
                for (int k = 0; k < product.PalletCap && done < qty; k++, done++)
                {
                    var it = new Item
                    {
                        Id = s.NextItemId++,
                        OrderId = orderId,
                        ProductId = productId,
                        StepIndex = 0,
                        State = ItemState.OnPallet,
                        PickupDay = pickupDay,
                        Location = sp.Id,
                    };
                    s.Items.Add(it);
                    pallet.Items.Add(it.Id);
                }
                s.Pallets.Add(pallet);
            }
            return done;
        }

        /// <summary>진행이 있었음을 기록한다 (정체 경고 초기화).</summary>
        public static void NoteProgress(GameState s)
        {
            s.SinceProgress = 0;
            s.StallWarned = false;
            s.StallReason = null;
        }
    }
}
