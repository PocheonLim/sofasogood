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
            var spot = def.OperatorSpots[spotIndex];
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

        /// <summary>
        /// 스테이션 투입(대차, 또는 inputFrom이면 내려놓는 자리)에 아이템을 바로 놓는다. 한도 검사 없이 테스트 준비용.
        /// stepIndex는 그 스테이션 공정의 route 인덱스로 맞춘다. 놓은 아이템을 돌려준다.
        /// </summary>
        public static System.Collections.Generic.List<Item> PutOnInput(Simulation sim, string stationId, int n, string product = "nightstand", double pickupDay = 10, int orderId = -1)
        {
            var s = sim.State;
            int idx = SofaSoGood.Core.Systems.WorkerOps.StationIndex(sim.Factory, stationId);
            var st = s.Stations[idx];
            var route = sim.Data.Product(product).Route;
            int stepIndex = 0;
            for (int i = 0; i < route.Length; i++) if (route[i].Process == st.Process) stepIndex = i;
            var list = new System.Collections.Generic.List<Item>();
            var inSpot = sim.Spots.StationIn[idx];
            Cart cart = null;
            if (inSpot != null)
            {
                cart = s.CartAt(inSpot.Id);
                if (cart == null)
                {
                    cart = new Cart { Id = NextCartId(s), SpotId = inSpot.Id };
                    s.Carts.Add(cart);
                }
            }
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = orderId, ProductId = product, StepIndex = stepIndex, PickupDay = pickupDay };
                s.Items.Add(it);
                list.Add(it);
                if (cart != null)
                {
                    cart.Items.Add(it.Id);
                    cart.ProductId = product;
                    it.State = ItemState.OnCart;
                    it.Location = "cart." + cart.Id;
                    continue;
                }
                foreach (var sp in sim.Spots.StationDrops[sim.Spots.InputFrom[idx]])
                {
                    var slot = s.Drop(sp.Id);
                    if (slot.ItemId >= 0) continue;
                    slot.ItemId = it.Id;
                    it.State = ItemState.OnDropSpot;
                    it.Location = sp.Id;
                    break;
                }
            }
            return list;
        }

        /// <summary>새 대차 ID.</summary>
        public static int NextCartId(GameState s)
        {
            int max = 0;
            foreach (var c in s.Carts) if (c.Id > max) max = c.Id;
            return max + 1;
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
