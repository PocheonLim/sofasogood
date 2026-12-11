using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>침대 공장 4차 (2인 팀·가공 라인·포장 완료품 모으기) 캡처 장면의 시작 상태.</summary>
    public static class PairScenarios
    {
        /// <summary>assignments 담당의 직원만 둔다.</summary>
        static void Crew(Simulation sim, params string[] assignments)
        {
            var s = sim.State;
            s.FirstOfferDone = true;
            s.Workers.Clear();
            foreach (var a in assignments)
            {
                var rng = new Rng(s.Rng);
                var w = WorkerOps.CreateRandom(s, sim.Data, rng, a, WorkerOps.HomeSpot(sim.Factory, a));
                w.Craft = w.Stamina = 50;
                s.Workers.Add(w);
                s.Rng = rng.State;
            }
        }

        /// <summary>자리의 대차에 침대 n개를 step번째 공정 앞 상태로 싣는다.</summary>
        static void Load(Simulation sim, string spot, int step, int n, bool closed = false)
        {
            var s = sim.State;
            var c = s.CartAt(spot);
            for (int i = 0; i < n; i++)
            {
                var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = step, PickupDay = s.TotalDays + 20, State = ItemState.OnCart, Location = "cart." + c.Id };
                s.Items.Add(it);
                c.Items.Add(it.Id);
            }
            c.ProductId = "bed";
            c.Closed = closed;
        }

        static void OnTable(Simulation sim, string station, int step, double progress)
        {
            var s = sim.State;
            var it = new Item { Id = s.NextItemId++, OrderId = -1, ProductId = "bed", StepIndex = step, PickupDay = s.TotalDays + 20, State = ItemState.InProcess, Location = station };
            s.Items.Add(it);
            s.Station(station).Current = it.Id;
            s.Station(station).Progress = progress;
        }

        static void StandAtTable(Simulation sim, Worker w, string station, int spot)
        {
            var p = sim.Factory.Stations[WorkerOps.StationIndex(sim.Factory, station)].OperatorSpots[spot];
            w.X = w.PrevX = p.X;
            w.Y = w.PrevY = p.Y;
            w.TargetStation = station;
            w.TargetSpot = p;
            w.HasTargetSpot = true;
            w.State = WorkerState.Working;
        }

        /// <summary>pair_team_full: 조립 담당과 포장 담당 둘이 침대를 하나씩 끝까지.</summary>
        public static void TeamFull(Simulation sim)
        {
            Crew(sim, "st_asm", "st_pack");
            Load(sim, "st_asm.in", 2, 2);
        }

        /// <summary>pair_bug_fixed: 둘이 포장하는 동안 조립대의 침대도 끝나 짝을 기다린다 (예전에 한 명이 떠나 멈추던 장면).</summary>
        public static void BugFixed(Simulation sim)
        {
            Crew(sim, "st_pack", "st_pack", "st_asm");
            OnTable(sim, "st_pack", 3, 0.4);
            OnTable(sim, "st_asm", 2, 0.98);
            StandAtTable(sim, sim.State.Workers[0], "st_pack", 0);
            StandAtTable(sim, sim.State.Workers[1], "st_pack", 1);
            StandAtTable(sim, sim.State.Workers[2], "st_asm", 0);
            sim.State.Workers[0].CommitItem = sim.State.Workers[1].CommitItem = sim.State.Station("st_pack").Current;
        }

        /// <summary>cut_line_two: 가공 담당 2명, 가운데 원자재 대차에 침대 6개.</summary>
        public static void CutTwo(Simulation sim)
        {
            Crew(sim, "st_cut", "st_cut");
            sim.State.Multitask = false;
            Load(sim, "st_cut.in", 0, 6);
        }

        /// <summary>batch_before_assembly: 가공·조립 담당 2명. 조립 투입 대차와 엣지 완료 대차가 찼고 앞 공정 일이 남았다.</summary>
        public static void Batch(Simulation sim)
        {
            Crew(sim, "st_cut", "st_asm");
            Load(sim, "st_asm.in", 2, 3);
            Load(sim, "st_edge.out", 2, 8, true);
            Load(sim, "st_edge.in", 1, 3);
        }

        /// <summary>packed_cart_collect: 조립·포장 담당 둘이 침대 3개를 만들어 포장대 옆 대차에 모은다.</summary>
        public static void Collect(Simulation sim)
        {
            Crew(sim, "st_asm", "st_pack");
            Load(sim, "st_asm.in", 2, 3);
        }

        /// <summary>cart_full_load: 가공 담당 1명, 남은 자재 6개.</summary>
        public static void FullLoad(Simulation sim)
        {
            Crew(sim, "st_cut");
            sim.State.Multitask = false;
            sim.Enqueue(new DebugAddMaterialCommand("bed", 6, sim.State.TotalDays + 20));
            sim.ApplyCommands();
        }

        /// <summary>이름으로 장면을 찾는다.</summary>
        public static System.Action<Simulation> Get(string id)
        {
            switch (id)
            {
                case "pair_team_full": return TeamFull;
                case "pair_bug_fixed": return BugFixed;
                case "cut_line_two": return CutTwo;
                case "batch_before_assembly": return Batch;
                case "packed_cart_collect": return Collect;
                default: return FullLoad;
            }
        }
    }
}
