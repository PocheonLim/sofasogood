using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>
    /// 물류 장시간 테스트 (M1.5R.8, M1.6R): 시작 직원 4명(+ 선택: 물류 담당), 디버그 주문을 주마다 넣고 2개월.
    /// 트럭(M1.6) 대신 하루 한 번 출고 영역의 완성품을 실어 간 것으로 친다 (진짜 막힘은 이 테스트의 대상이 아니다).
    /// </summary>
    public class LogisticsSoakTests
    {
        static readonly string[] Products = { "nightstand", "bookshelf", "bed_headboard" };
        const int OrderQty = 5;

        internal DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        sealed class Result
        {
            public Simulation Sim;
            public int Created;
            public int Shipped;
            public double HaulRatio;
            public int Stalls;
            public List<string> StallReasons = new List<string>();
        }

        /// <summary>직원 한 명을 더한다 (시드 난수로 능력치).</summary>
        internal static void AddWorker(Simulation sim, DataSet data, string assignment)
        {
            var s = sim.State;
            var rng = new Rng(s.Rng);
            s.Workers.Add(WorkerOps.CreateRandom(s, data, rng, assignment, WorkerOps.HomeSpot(sim.Factory, assignment)));
            s.Rng = rng.State;
        }

        Result Soak(ulong seed, double months, bool shipper = false, double drainMonths = 0)
        {
            var s = Simulation.NewGame(_data, seed);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            if (shipper) AddWorker(sim, _data, Worker.LogisticsAssignment);
            var cfg = _data.Config;
            double dayLen = cfg.SecondsPerDay;
            int stepsPerDay = (int)System.Math.Round(dayLen / cfg.SimStep);
            int days = (int)System.Math.Round(months * cfg.WeeksPerMonth * cfg.DaysPerWeek);
            int drainDays = (int)System.Math.Round(drainMonths * cfg.WeeksPerMonth * cfg.DaysPerWeek);
            var r = new Result { Sim = sim };
            var events = new List<SimEvent>();
            int next = 0;
            for (int day = 0; day < days + drainDays; day++)
            {
                if (day >= days && s.Items.All(i => i.State == ItemState.Loaded)) break; // 주문을 멈춘 뒤 다 나갔다
                if (day < days && day % cfg.DaysPerWeek == 0 && s.Pallets.Count < sim.Spots.Pallets.Count)
                {
                    sim.Enqueue(new DebugAddMaterialCommand(Products[next % Products.Length], OrderQty, s.TotalDays + 10, -(next + 1)));
                    next++;
                    r.Created += OrderQty;
                }
                for (int k = 0; k < stepsPerDay; k++)
                {
                    sim.Step(cfg.SimStep);
                    sim.DrainEvents(events);
                    foreach (var e in events)
                        if (e is StallWarning sw) { r.Stalls++; r.StallReasons.Add(sw.Reason); }
                    events.Clear();
                    CheckConservation(sim);
                }
                r.Shipped += TruckPickup(sim);
            }
            r.HaulRatio = s.Workers.Sum(w => w.HaulSeconds) / s.Workers.Sum(w => w.TotalSeconds);
            return r;
        }

        /// <summary>트럭 대신: 출고 영역 바닥 더미와 세워 둔 대차의 완성품을 실어 간 것으로 한다.</summary>
        static int TruckPickup(Simulation sim)
        {
            var s = sim.State;
            int n = 0;
            foreach (var f in s.FloorStacks)
                foreach (int id in f.Items) { s.Item(id).State = ItemState.Loaded; s.Item(id).Location = null; n++; }
            s.FloorStacks.Clear();
            foreach (var sp in sim.Spots.Outbound)
            {
                var c = s.CartAt(sp.Id);
                if (c == null || c.IsEmpty || c.ReservedBy >= 0) continue;
                foreach (int id in c.Items) { s.Item(id).State = ItemState.Loaded; s.Item(id).Location = null; n++; }
                c.Items.Clear();
                c.ResetIfEmpty();
            }
            return n;
        }

        /// <summary>아이템 보존: 모든 아이템이 상태에 맞는 곳 정확히 한 군데에 있다.</summary>
        static void CheckConservation(Simulation sim)
        {
            var s = sim.State;
            var seen = new Dictionary<int, int>();
            void Add(int id) => seen[id] = seen.TryGetValue(id, out int c) ? c + 1 : 1;
            foreach (var p in s.Pallets) foreach (int id in p.Items) { Add(id); Assert.AreEqual(ItemState.OnPallet, s.Item(id).State); }
            foreach (var c in s.Carts) foreach (int id in c.Items) { Add(id); Assert.AreEqual(ItemState.OnCart, s.Item(id).State); }
            foreach (var st in s.Stations) if (st.Current >= 0) { Add(st.Current); Assert.AreEqual(ItemState.InProcess, s.Item(st.Current).State); }
            foreach (var d in s.DropSlots) if (d.ItemId >= 0) { Add(d.ItemId); Assert.AreEqual(ItemState.OnDropSpot, s.Item(d.ItemId).State); }
            foreach (var f in s.FloorStacks) foreach (int id in f.Items) { Add(id); Assert.AreEqual(ItemState.OnFloor, s.Item(id).State); }
            foreach (var w in s.Workers)
            {
                var t = w.Task;
                if (t == null || (!t.IsCarry && t.Kind != HaulKind.CarryOut) || t.ItemId < 0 || s.Item(t.ItemId).State != ItemState.Carried) continue;
                if (t.Phase == HaulPhase.PairFollow) continue; // 리더 쪽에서 센다
                Add(t.ItemId);
            }
            foreach (var it in s.Items)
            {
                if (it.State == ItemState.Loaded) { Assert.IsFalse(seen.ContainsKey(it.Id)); continue; }
                Assert.IsTrue(seen.TryGetValue(it.Id, out int n) && n == 1, $"아이템 {it.Id} ({it.State}) 위치 {n}곳\n" + SimTestKit.Dump(sim));
            }
            Assert.AreEqual(s.Items.Count(i => i.State != ItemState.Loaded), seen.Count);
        }

        [Test]
        public void TwoMonths_ConservesItems_NoFakeDeadlock()
        {
            // 2개월 동안 주마다 주문(주문량이 4명 처리량보다 많다)을 넣고, 그 뒤 주문 없이 최대 6개월 더 돌려 모두 출하되는지 본다
            var r = Soak(11, 2, drainMonths: 6);
            TestContext.WriteLine($"2개월 + 비우기: 투입 {r.Created}, 출하 {r.Shipped}, 남음 {r.Sim.State.Items.Count(i => i.State != ItemState.Loaded)}, 게임 {r.Sim.State.TotalDays:F0}일, 운반 시간 비율 {r.HaulRatio:P1}, 정체 경고 {r.Stalls} ({string.Join(",", r.StallReasons)})");
            Assert.AreEqual(r.Created, r.Sim.State.Items.Count, "만든 수 = 아이템 수");
            Assert.AreEqual(0, r.Stalls, "트럭이 실어 가는데도 정체 경고(가짜 교착)가 났다: " + string.Join(",", r.StallReasons) + "\n" + SimTestKit.Dump(r.Sim));
            Assert.AreEqual(r.Created, r.Shipped, "주문을 멈추면 남은 것이 모두 출하된다 (가짜 교착 없음)\n" + SimTestKit.Dump(r.Sim));
        }

        /// <summary>운반 시간 비율 측정 (판단용 출력, 단언 없음): 시작 4명 / + 물류 담당, 2개월 주문 구간만. 결과는 PROGRESS 기록 참조.</summary>
        [Test]
        public void HaulRatio_Report()
        {
            foreach (bool ship in new[] { false, true })
                foreach (ulong seed in new ulong[] { 11, 12, 13 })
                {
                    var r = Soak(seed, 2, ship);
                    TestContext.WriteLine($"[haul] {(ship ? "시작+출하" : "시작")} {r.Sim.State.Workers.Count}명 seed {seed}: 운반 {r.HaulRatio:P1}, 출하 {r.Shipped}/{r.Created}, 정체 {r.Stalls}, 직원별 " +
                        string.Join(", ", r.Sim.State.Workers.Select(w => $"{w.Assignment} {w.HaulSeconds / w.TotalSeconds:P0}")));
                }
            Assert.Pass();
        }

        /// <summary>
        /// 일감을 채운 생산량 측정 (M1.6R 경제 기준, 출력만): 시작 4명, 파렛트 자리가 비면 거래처 품목 비율대로 자재를 바로 채운다.
        /// 첫 달은 버리고(공장이 차는 구간) 2~3개월째 출하 수와 운반 비율을 잰다.
        /// </summary>
        [Test]
        public void Saturated_MonthlyOutput_Report()
        {
            foreach (int crew in new[] { 3, 4, 5 })
                foreach (ulong seed in new ulong[] { 31, 32, 33, 34, 35 })
                {
                    var r = Saturated(seed, crew);
                    bool ship = crew == 5;
                    TestContext.WriteLine($"[sat] {r.Workers}명 seed {seed}: 월 {r.PerMonth:F1}개 (협탁 {r.ByProduct["nightstand"] / 2.0:F1}, 책장 {r.ByProduct["bookshelf"] / 2.0:F1}, 침대 {r.ByProduct["bed_headboard"] / 2.0:F1}), 작업량 {r.WorkSecondsPerMonth:F0}초/월, 운반 {r.HaulRatio:P1}, 생산 직원 운반 {r.ProdHaul:P1}, 완료 대차 없음(조립은 내려놓을 칸 없음) {r.NoOutput}, 직원별 {r.PerWorker}");
                }
            Assert.Pass();
        }

        sealed internal class SatResult
        {
            public int Workers;
            public double PerMonth;
            public double WorkSecondsPerMonth;
            public string NoOutput;
            public double ProdHaul;
            public double HaulRatio;
            public string PerWorker;
            public Dictionary<string, int> ByProduct = new Dictionary<string, int> { { "nightstand", 0 }, { "bookshelf", 0 }, { "bed_headboard", 0 } };
        }

        /// <summary>진단용: 포화 측정의 매 스텝 뒤 호출 (2개월째부터).</summary>
        internal static System.Action<Simulation> SatStepHook;
        /// <summary>진단용: 포화 측정 시작 전 호출.</summary>
        internal static System.Action<Simulation> SatSetupHook;

        internal SatResult Saturated(ulong seed, int crew)
        {
            var s = Simulation.NewGame(_data, seed);
            var sim = new Simulation(_data, s) { AllowDebug = true };
            if (crew == 3) s.Workers.RemoveAll(w => w.Assignment == "st_asm");
            if (crew == 5) AddWorker(sim, _data, Worker.LogisticsAssignment);
            SatSetupHook?.Invoke(sim);
            var cfg = _data.Config;
            int stepsPerDay = (int)System.Math.Round(cfg.SecondsPerDay / cfg.SimStep);
            int monthDays = cfg.WeeksPerMonth * cfg.DaysPerWeek;
            // 거래처가 번갈아 주문한다고 보고 품목 비율 = 거래처별 비율의 평균, 수량 = 거래처 qty 중간값
            var rng = new Rng(Rng.CreateState(seed * 7919 + 1));
            int order = 0;
            var r = new SatResult { Workers = s.Workers.Count };
            var noOut = new int[s.Stations.Count];
            int satSteps = 0;
            double haul0 = 0, total0 = 0;
            var haulW0 = new double[s.Workers.Count];
            var totalW0 = new double[s.Workers.Count];
            for (int day = 0; day < monthDays * 3; day++)
            {
                if (day == monthDays)
                {
                    haul0 = s.Workers.Sum(w => w.HaulSeconds);
                    total0 = s.Workers.Sum(w => w.TotalSeconds);
                    for (int i = 0; i < s.Workers.Count; i++) { haulW0[i] = s.Workers[i].HaulSeconds; totalW0[i] = s.Workers[i].TotalSeconds; }
                }
                while (s.Pallets.Count < sim.Spots.Pallets.Count)
                {
                    var client = _data.Clients[order % _data.Clients.Count];
                    string product = PickWeighted(client.Products, rng);
                    int qty = (client.Qty.Min + client.Qty.Max) / 2;
                    sim.Enqueue(new DebugAddMaterialCommand(product, qty, s.TotalDays + 30, -(order + 1)));
                    sim.ApplyCommands();
                    order++;
                }
                for (int k = 0; k < stepsPerDay; k++)
                {
                    sim.Step(cfg.SimStep);
                    if (day < monthDays) continue;
                    SatStepHook?.Invoke(sim);
                    satSteps++;
                    for (int q = 0; q < s.Stations.Count; q++)
                    {
                        string b = s.Stations[q].Blocked;
                        if (b == StationBlock.NoOutputCart || b == StationBlock.DropFull) noOut[q]++;
                    }
                }
                var shipped = new List<Item>();
                foreach (var f in s.FloorStacks) foreach (int id in f.Items) shipped.Add(s.Item(id));
                foreach (var sp in sim.Spots.Outbound)
                {
                    var c = s.CartAt(sp.Id);
                    if (c != null && c.ReservedBy < 0) foreach (int id in c.Items) shipped.Add(s.Item(id));
                }
                TruckPickup(sim);
                if (day >= monthDays)
                    foreach (var it in shipped)
                    {
                        r.ByProduct[it.ProductId]++;
                        foreach (var step in _data.Product(it.ProductId).Route) r.WorkSecondsPerMonth += step.BaseTime * step.RequiredWorkers;
                    }
            }
            r.PerMonth = r.ByProduct.Values.Sum() / 2.0;
            r.NoOutput = string.Join(", ", s.Stations.Select((st, q) => $"{st.Id} {(double)noOut[q] / satSteps:P0}"));
            r.WorkSecondsPerMonth /= 2.0;
            r.HaulRatio = (s.Workers.Sum(w => w.HaulSeconds) - haul0) / (s.Workers.Sum(w => w.TotalSeconds) - total0);
            double ph = 0, pt = 0;
            for (int i = 0; i < s.Workers.Count; i++)
                if (s.Workers[i].Assignment != Worker.LogisticsAssignment) { ph += s.Workers[i].HaulSeconds - haulW0[i]; pt += s.Workers[i].TotalSeconds - totalW0[i]; }
            r.ProdHaul = ph / pt;
            r.PerWorker = string.Join(", ", s.Workers.Select((w, i) => $"{w.Assignment} {(w.HaulSeconds - haulW0[i]) / (w.TotalSeconds - totalW0[i]):P0}"));
            if (r.PerMonth < 5) TestContext.WriteLine("[sat-dump]\n" + SimTestKit.Dump(sim) + string.Join(" ", s.Pallets.Select(p => p.SpotId + ":" + p.ProductId + "x" + p.Items.Count)) + $" stall={s.StallWarned} {s.StallReason} since={s.SinceProgress:F0}");
            return r;
        }

        static string PickWeighted(Dictionary<string, int> weights, Rng rng)
        {
            int total = weights.Values.Sum();
            int roll = rng.Range(1, total);
            foreach (var kv in weights.OrderBy(k => k.Key, System.StringComparer.Ordinal))
            {
                roll -= kv.Value;
                if (roll <= 0) return kv.Key;
            }
            return weights.Keys.First();
        }

        /// <summary>
        /// 밸런스 확인(명세 13장, 출력만): 협탁 10개가 파렛트 → 출고 영역 바닥까지 걸리는 시간과 운반 비율.
        /// 3명(가공·엣지·포장), 4명(시작 배치), 5명(+ 물류 담당).
        /// </summary>
        [Test]
        public void FlowTime_Report()
        {
            foreach (int crew in new[] { 3, 4, 5 })
                foreach (ulong seed in new ulong[] { 1, 2, 3 })
                {
                    var st = Simulation.NewGame(_data, seed);
                    var sim = new Simulation(_data, st) { AllowDebug = true };
                    if (crew == 3) st.Workers.RemoveAll(w => w.Assignment == "st_asm");
                    if (crew == 5) AddWorker(sim, _data, Worker.LogisticsAssignment);
                    sim.Enqueue(new DebugAddMaterialCommand("nightstand", 10, 10));
                    int steps = SimTestKit.RunUntil(sim, () => st.FloorStacks.Sum(f => f.Items.Count) == 10, (int)(900 / _data.Config.SimStep));
                    double haul = st.Workers.Sum(w => w.HaulSeconds) / st.Workers.Sum(w => w.TotalSeconds);
                    var prod = st.Workers.Where(w => w.Assignment != Worker.LogisticsAssignment).ToList();
                    double prodHaul = prod.Sum(w => w.HaulSeconds) / prod.Sum(w => w.TotalSeconds);
                    string label = crew == 5 ? "4명+물류" : crew + "명";
                    TestContext.WriteLine($"[flow] {label} seed {seed}: 협탁 10개 {steps * _data.Config.SimStep:F1}초, 운반 {haul:P1}, 생산 직원 운반 {prodHaul:P1}");
                }
            Assert.Pass();
        }

        /// <summary>
        /// 주문 하나 처리 시간 측정 (M1.6R 납기 기준, 출력만): 시작 4명, 빈 공장에 자재 q개를 넣고 모두 출고 바닥에 내릴 때까지 (일 단위).
        /// </summary>
        [Test]
        public void OrderLatency_Report()
        {
            foreach (var product in Products)
                foreach (int q in new[] { 4, 8, 12 })
                {
                    var days = new List<double>();
                    foreach (ulong seed in new ulong[] { 1, 2, 3 })
                    {
                        var st = Simulation.NewGame(_data, seed);
                        var sim = new Simulation(_data, st) { AllowDebug = true };
                        sim.Enqueue(new DebugAddMaterialCommand(product, q, 30));
                        int steps = SimTestKit.RunUntil(sim, () => st.Items.Count == q && st.FloorStacks.Sum(f => f.Items.Count) + OnOutboundCarts(sim) == q, (int)(3000 / _data.Config.SimStep));
                        days.Add(steps < 0 ? double.NaN : st.TotalDays);
                    }
                    TestContext.WriteLine($"[lat] {product} {q}개: {string.Join(" / ", days.Select(d => d.ToString("F1")))}일");
                }
            Assert.Pass();
        }

        static int OnOutboundCarts(Simulation sim)
        {
            int n = 0;
            foreach (var sp in sim.Spots.Outbound) { var c = sim.State.CartAt(sp.Id); if (c != null && c.HaulerId < 0) n += c.Items.Count; }
            return n;
        }

        [Test]
        public void SameSeed_SameResult()
        {
            var a = Soak(23, 1);
            var b = Soak(23, 1);
            Assert.AreEqual(a.Shipped, b.Shipped);
            Assert.AreEqual(a.HaulRatio, b.HaulRatio);
            for (int i = 0; i < a.Sim.State.Workers.Count; i++)
            {
                Assert.AreEqual(a.Sim.State.Workers[i].X, b.Sim.State.Workers[i].X);
                Assert.AreEqual(a.Sim.State.Workers[i].Y, b.Sim.State.Workers[i].Y);
            }
            for (int i = 0; i < a.Sim.State.Carts.Count; i++) Assert.AreEqual(a.Sim.State.Carts[i].SpotId, b.Sim.State.Carts[i].SpotId);
        }
    }
}
