using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Tests
{
    /// <summary>M1.6R 물류 규칙: 채운 직원이 배달, 인접 칸 상호작용·바라보기, 포장 운반 알림.</summary>
    public class LogisticsRuleTests
    {
        DataSet _data;

        [SetUp]
        public void SetUp() => _data = TestData.Load();

        double Dt => _data.Config.SimStep;

        [Test]
        public void NextStationPullsFromPrevious_CutterKeepsCutting()
        {
            var sim = SimTestKit.NewSim(_data);
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            var edger = SimTestKit.PlaceWorker(sim, "st_edge");
            SimTestKit.PutOnInput(sim, "st_cut", 2);
            var cart = sim.State.CartAt("st_cut.out");
            int deliverer = -1;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                foreach (var w in sim.State.Workers)
                    if (w.Task != null && (w.Task.Kind == HaulKind.Pull || w.Task.Kind == HaulKind.Fetch) && w.Task.CartId == cart.Id) deliverer = w.Id;
                return cart.SpotId == "st_edge.in";
            }, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(edger.Id, deliverer, "M1.8R: 공정 사이는 다음 공정(엣지) 직원이 당겨 온다");
            Assert.AreNotEqual(cutter.Id, deliverer);
            Assert.IsNotNull(sim.State.CartAt("st_cut.out"), "맞바꾸기: 가공 완료 자리에 빈 대차가 들어갔다");
        }

        [Test]
        public void MaterialLoader_DeliversTheCartItLoaded_ThenStartsWork()
        {
            var sim = SimTestKit.NewSim(_data);
            var cutter = SimTestKit.PlaceWorker(sim, "st_cut");
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 4, 10));
            var cart = sim.State.CartAt("material.cart");
            int loader = -1, deliverer = -1;
            Assert.Greater(SimTestKit.RunUntil(sim, () =>
            {
                foreach (var w in sim.State.Workers)
                {
                    if (w.Task == null) continue;
                    if (w.Task.Kind == HaulKind.LoadMaterial) loader = w.Id;
                    if (w.Task.Kind == HaulKind.Pull && w.Task.CartId == cart.Id) deliverer = w.Id;
                }
                return cart.SpotId == "st_cut.in";
            }, 3000), 0, SimTestKit.Dump(sim));
            Assert.AreEqual(cutter.Id, loader);
            Assert.AreEqual(loader, deliverer, "자재를 실은 직원이 배달한다");
            Assert.Greater(SimTestKit.RunUntil(sim, () => cutter.IsWorkingAt("st_cut"), 200), -1, "자기 담당이면 바로 작업을 시작한다");
        }

        [Test]
        public void ReassignedFiller_ReleasesCart_ToOthers()
        {
            var sim = SimTestKit.NewSim(_data);
            var a = SimTestKit.PlaceWorker(sim, "st_cut");
            var cart = SimTestKit.PutCart(sim, "material.cart", 4, "cut", closed: true);
            cart.FilledBy = a.Id;
            sim.Enqueue(new AssignWorkerCommand(a.Id, "st_pack"));
            SimTestKit.Run(sim, 1);
            Assert.AreEqual(-1, cart.FilledBy, "담당이 바뀌면 다른 직원도 배달할 수 있다");
        }

        /// <summary>그 단계에서 다루는 물건의 칸.</summary>
        static GridPos? Target(Simulation sim, Worker w)
        {
            var t = w.Task;
            var spots = sim.Spots;
            switch (t.Phase)
            {
                case HaulPhase.AttachFirst: return Logistics.CartPos(sim.Context, sim.State.Cart(t.CartId));
                case HaulPhase.Park:
                case HaulPhase.AttachParked: return t.ParkPos;
                case HaulPhase.AttachEmpty: return spots.Get(t.TargetSpot).Pos;
                case HaulPhase.Loading: return spots.MaterialCart.Pos;
                case HaulPhase.Unstack: return spots.Get(t.StackSpot).Pos;
                case HaulPhase.FetchAttachEmpty: return spots.Get(t.TargetSpot).Pos;
                case HaulPhase.FetchParkEmpty:
                case HaulPhase.FetchAttachEmptyParked: return t.ReturnPark;
                case HaulPhase.FetchAttachFull: return spots.Get(t.SourceSpot).Pos;
                case HaulPhase.FetchParkFull: return t.ParkPos;
                default: return null;
            }
        }

        [Test]
        public void AllInteractions_FromAdjacentTile_FacingTarget()
        {
            var st = Simulation.NewGame(_data, 3);
            var sim = new Simulation(_data, st) { AllowDebug = true };
            sim.Enqueue(new DebugAddMaterialCommand("nightstand", 8, 10));
            sim.Enqueue(new DebugAddMaterialCommand("bed_headboard", 3, 12));
            var hauler = new Dictionary<int, int>();
            var events = new List<SimEvent>();
            int checks = 0, detaches = 0;
            int steps = (int)(240 / Dt);
            for (int i = 0; i < steps; i++)
            {
                foreach (var c in st.Carts) hauler[c.Id] = c.HaulerId;
                sim.Step(Dt);
                events.Clear();
                sim.DrainEvents(events);
                foreach (var w in st.Workers)
                {
                    if (w.Task == null || w.State != WorkerState.Handling || w.Path.Count > 0) continue;
                    var p = Target(sim, w);
                    if (p == null) continue;
                    checks++;
                    Assert.IsTrue(Logistics.Adjacent(w.Tile, p.Value), $"{w.Name} {w.Task.Kind}/{w.Task.Phase}: 대상 {p.Value} 옆 칸이 아닌 {w.Tile}\n{SimTestKit.Dump(sim)}");
                    Assert.AreEqual(System.Math.Sign(p.Value.X - w.Tile.X), w.FaceX, $"{w.Task.Phase} 바라보기 x");
                    Assert.AreEqual(System.Math.Sign(p.Value.Y - w.Tile.Y), w.FaceY, $"{w.Task.Phase} 바라보기 y");
                }
                foreach (var e in events.OfType<CartDetached>())
                {
                    var w = st.Worker(hauler[e.CartId]);
                    var c = st.Cart(e.CartId);
                    var at = Logistics.CartPos(sim.Context, c);
                    if (w == null || at == null) continue;
                    detaches++;
                    Assert.IsTrue(Logistics.Adjacent(w.Tile, at.Value), $"대차를 {at.Value}에 놓을 때 {w.Name}은 {w.Tile}");
                }
            }
            Assert.Greater(checks, 50);
            Assert.Greater(detaches, 10);
        }

        [Test]
        public void PackHaulAlert_After7HighDays_ThenCooldown30Days()
        {
            var sim = SimTestKit.NewSim(_data);
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            sim.State.Multitask = false;
            var L = _data.Balance.Logistics;
            var notices = new List<double>();
            var events = new List<SimEvent>();
            int days = (int)L.PackHaulAlertCooldownDays + L.PackHaulAlertDays + 3;
            int steps = (int)System.Math.Round(days * _data.Config.SecondsPerDay / Dt);
            for (int i = 0; i < steps; i++)
            {
                packer.DayHaulSeconds = packer.DaySeconds; // 하루 내내 운반한 셈
                sim.Step(Dt);
                events.Clear();
                sim.DrainEvents(events);
                foreach (var e in events.OfType<Notice>())
                {
                    Assert.AreEqual(NoticeKeys.PackHaulHigh, e.Key);
                    notices.Add(sim.State.TotalDays);
                }
            }
            Assert.AreEqual(2, notices.Count, string.Join(",", notices));
            Assert.AreEqual(L.PackHaulAlertDays, notices[0], 0.01, "7일째 끝에 알림");
            Assert.GreaterOrEqual(notices[1] - notices[0], L.PackHaulAlertCooldownDays - 0.01, "30일 쿨다운");
        }

        [Test]
        public void PackHaulAlert_NotWhenBelowRatio()
        {
            var sim = SimTestKit.NewSim(_data);
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            var L = _data.Balance.Logistics;
            var events = new List<SimEvent>();
            int steps = (int)System.Math.Round((L.PackHaulAlertDays + 3) * _data.Config.SecondsPerDay / Dt);
            for (int i = 0; i < steps; i++)
            {
                packer.DayHaulSeconds = packer.DaySeconds * (L.PackHaulAlertRatio - 0.05);
                sim.Step(Dt);
                sim.DrainEvents(events);
            }
            Assert.IsFalse(events.OfType<Notice>().Any());
        }
    
        [Test]
        public void PackHaulAlert_NotWhenLogisticsWorkerExists()
        {
            var sim = SimTestKit.NewSim(_data);
            var packer = SimTestKit.PlaceWorker(sim, "st_pack");
            SimTestKit.PlaceWorker(sim, "st_cut", 50, 0, Worker.LogisticsAssignment);
            var L = _data.Balance.Logistics;
            var events = new List<SimEvent>();
            int steps = (int)System.Math.Round((L.PackHaulAlertDays + 3) * _data.Config.SecondsPerDay / Dt);
            for (int i = 0; i < steps; i++)
            {
                packer.DayHaulSeconds = packer.DaySeconds;
                sim.Step(Dt);
                sim.DrainEvents(events);
            }
            Assert.IsFalse(events.OfType<Notice>().Any(), "물류 담당이 이미 있으면 권유 알림을 띄우지 않는다");
        }
    }
}
