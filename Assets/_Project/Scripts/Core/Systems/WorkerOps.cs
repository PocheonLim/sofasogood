using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>직원 생성·조회 도우미.</summary>
    public static class WorkerOps
    {
        /// <summary>월급 = salaryBase + 능력치 합 × salaryPerStatPoint (SPEC 6 workers.json).</summary>
        public static int Salary(Worker w, WorkersDef d) => d.SalaryBase + (w.Craft + w.Stamina + w.Sense + w.Sales) * d.SalaryPerStatPoint;

        /// <summary>걷기 속도(타일/초) = walkSpeedBase + stamina/100 × walkSpeedPerStamina.</summary>
        public static double WalkSpeed(Worker w, WorkersDef d) => d.WalkSpeedBase + w.Stamina / 100.0 * d.WalkSpeedPerStamina;

        /// <summary>능력치를 statMin~statMax에서 뽑고 이름 풀에서 이름을 골라 직원을 만든다. 위치는 지정한 칸.</summary>
        public static Worker CreateRandom(GameState s, DataSet data, Rng rng, string assignment, GridPos pos)
        {
            var d = data.Workers;
            var w = new Worker
            {
                Id = s.NextWorkerId++,
                Craft = rng.Range(d.StatMin, d.StatMax),
                Stamina = rng.Range(d.StatMin, d.StatMax),
                Sense = rng.Range(d.StatMin, d.StatMax),
                Sales = rng.Range(d.StatMin, d.StatMax),
                Assignment = assignment,
                State = WorkerState.Idle,
                X = pos.X, Y = pos.Y, PrevX = pos.X, PrevY = pos.Y,
            };
            w.Name = PickName(s, data, rng);
            return w;
        }

        /// <summary>
        /// 이번 달 지원자 candidatesPerMonth명을 만든다 (ID는 고용할 때 매긴다: -1). 첫 달이면 그중 한 명은
        /// 체력을 firstMonthStaminaMin 이상으로 보장한다 (출하 담당 후보, M1.6R). 고용 흐름은 M1.9.
        /// </summary>
        public static System.Collections.Generic.List<Worker> CreateCandidates(GameState s, DataSet data, Rng rng, bool firstMonth)
        {
            var d = data.Workers;
            var list = new System.Collections.Generic.List<Worker>();
            int n = d.CandidatesPerMonth;
            int lucky = firstMonth && n > 0 ? rng.Range(0, n - 1) : -1;
            int nextId = s.NextWorkerId;
            for (int i = 0; i < n; i++)
            {
                var w = CreateRandom(s, data, rng, null, default);
                w.Id = -1;
                if (i == lucky && w.Stamina < d.FirstMonthStaminaMin)
                    w.Stamina = rng.Range(d.FirstMonthStaminaMin, System.Math.Max(d.FirstMonthStaminaMin, d.StatMax));
                list.Add(w);
            }
            s.NextWorkerId = nextId;
            return list;
        }

        /// <summary>지금 직원들과 겹치지 않는 이름을 고른다. 풀이 다 쓰였으면 겹쳐도 된다.</summary>
        static string PickName(GameState s, DataSet data, Rng rng)
        {
            var pool = data.Names;
            if (pool == null || pool.Count == 0) return string.Empty;
            int start = rng.Range(0, pool.Count - 1);
            for (int k = 0; k < pool.Count; k++)
            {
                string n = pool[(start + k) % pool.Count];
                bool used = false;
                foreach (var o in s.Workers) if (o.Name == n) { used = true; break; }
                if (!used) return n;
            }
            return pool[start];
        }

        /// <summary>담당에 맞는 기본 자리: 스테이션 첫 작업자 자리, 출하 담당은 출고 영역 대기 자리, 없으면 자재 하역 자리.</summary>
        public static GridPos HomeSpot(FactoryDef f, string assignment)
        {
            if (assignment == Worker.ShippingAssignment && f.Outbound.WorkSpots != null && f.Outbound.WorkSpots.Length > 0) return f.Outbound.WorkSpots[0];
            var st = FindStation(f, assignment);
            if (st != null && st.Slots > 0) return st.OperatorSpots[0];
            return f.MaterialIn.WorkSpots.Length > 0 ? f.MaterialIn.WorkSpots[0] : new GridPos(0, 0);
        }

        /// <summary>공장 정의에서 스테이션 인덱스를 찾는다. 없으면 -1.</summary>
        public static int StationIndex(FactoryDef f, string id)
        {
            if (id == null) return -1;
            for (int i = 0; i < f.Stations.Length; i++) if (f.Stations[i].Id == id) return i;
            return -1;
        }

        /// <summary>공장 정의에서 스테이션을 찾는다.</summary>
        public static StationDef FindStation(FactoryDef f, string id)
        {
            int i = StationIndex(f, id);
            return i < 0 ? null : f.Stations[i];
        }
    }
}
