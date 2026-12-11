using System;
using System.Collections.Generic;
using System.Globalization;
using SofaSoGood.Core.Data;
using SofaSoGood.Unity.Data;

namespace SofaSoGood.Unity.Bootstrap
{
    /// <summary>캡처 시나리오 하나: 시드, 시작 상태, 배속, 열어 둘 UI.</summary>
    public sealed class CaptureScenario
    {
        /// <summary>시나리오 ID (명령줄 -scenario).</summary>
        public string Id;

        /// <summary>새 게임 시드 (config.rngSeed가 0일 때 사용).</summary>
        public ulong Seed = 1;

        /// <summary>시작 배속 인덱스.</summary>
        public int SpeedIndex = 1;

        /// <summary>카메라 줌 단계 (-1 = 게임 시작과 같은 자동: 공장이 다 안 보이면 축소).</summary>
        public int ZoomIndex = -1;

        /// <summary>데이터 오류가 예상되는 시나리오 (오류를 경고로 기록).</summary>
        public bool ExpectDataErrors;

        /// <summary>데이터 소스를 바꿔치기한다 (오류 화면 확인 등).</summary>
        public Func<IDataSource, IDataSource> ConfigureData;

        /// <summary>새 게임 직후 시작 상태를 꾸민다 (디버그 커맨드를 넣는다).</summary>
        public Action<Core.Sim.Simulation> Setup;

        /// <summary>뷰를 만든 뒤 화면 상태를 꾸민다 (직원 선택 등).</summary>
        public Action<Boot> ViewSetup;

        /// <summary>읽은 데이터를 게임 시작 전에 바꾼다 (좁은 통로 시험장 등).</summary>
        public Action<DataSet> ConfigureSet;

        /// <summary>정해진 시각(캡처 초)에 할 화면 조작 (시각 순서).</summary>
        public ScriptStep[] Script;

        /// <summary>새 게임 대신 불러올 세이브 파일 경로 (저장소 루트 기준). 없으면 null.</summary>
        public string SavePath;

        /// <summary>디버그 오버레이(F1)를 켠 채 찍는다.</summary>
        public bool DebugOverlay;

        /// <summary>실제 새 게임 시작 인원(config)으로 시작한다. false면 시나리오용 4명 (M1.7R).</summary>
        public bool RealStart;

        /// <summary>찍을 시각(캡처 초). 비어 있으면 -seconds를 -shots로 고르게 나눈다.</summary>
        public float[] ShotSeconds;
    }

    /// <summary>캡처 시나리오의 시각 하나의 조작.</summary>
    public readonly struct ScriptStep
    {
        /// <summary>할 시각(캡처 초).</summary>
        public readonly float At;

        /// <summary>할 일.</summary>
        public readonly Action<Boot> Do;

        /// <summary>시각과 할 일로 만든다.</summary>
        public ScriptStep(float at, Action<Boot> act) { At = at; Do = act; }
    }

    /// <summary>캡처 시나리오 등록부. 새 시나리오는 여기에 추가한다.</summary>
    public static class CaptureScenarios
    {
        static readonly Dictionary<string, CaptureScenario> All = new Dictionary<string, CaptureScenario>();

        static CaptureScenarios()
        {
            Add(new CaptureScenario { Id = "factory_idle", RealStart = true });
            Add(new CaptureScenario { Id = "factory_zoomout", ZoomIndex = 1, RealStart = true });
            Add(new CaptureScenario { Id = "factory_busy", Setup = DebugScenarios.AddSampleOrders, DebugOverlay = true });
            Add(new CaptureScenario
            {
                Id = "bottleneck_edge",
                SpeedIndex = 3,
                Setup = DebugScenarios.BottleneckEdge,
                ViewSetup = boot => boot.Workers.Select(DebugScenarios.FindWorkerAt(boot.Simulation, "st_edge")),
            });
            Add(new CaptureScenario
            {
                Id = "logistics_flow",
                SpeedIndex = 3,
                DebugOverlay = true,
                Setup = DebugScenarios.LogisticsFlow,
                ShotSeconds = new[] { 0.5f, 1.2f, 6.8f, 7.4f, 8.0f, 8.6f, 110f }, // 4배속: 게임 2초(자재 싣기) · 4.8초(찬 자재 대차 옆에 세움) · 27~34초(엣지가 빈 대차를 끌고 가 가공 완료 자리에서 맞바꿈) · 440초
            });
            // 역할 고정 장면 (M1.9R), 1배속
            Add(new CaptureScenario
            {
                Id = "role_s1",
                DebugOverlay = true,
                Setup = DebugScenarios.RoleS1,
                ShotSeconds = new[] { 4.2f, 20.8f, 24.5f }, // 가공 자재 싣기·엣지 대기 칸에서 기다림·조립 쉼 · 엣지가 찬 대차를 잡고 빈 대차를 밀어 넣음 · 엣지 작업 시작, 가공 계속
            });
            Add(new CaptureScenario
            {
                Id = "role_s2",
                DebugOverlay = true,
                Setup = DebugScenarios.RoleS2,
                ShotSeconds = new[] { 3.5f, 6.8f, 13f }, // 조립이 빈 대차를 엣지 완료 자리 옆에 세움 · 맞바꿈 · 조립 시작, 엣지 계속
            });
            Add(new CaptureScenario
            {
                Id = "role_s3",
                DebugOverlay = true,
                Setup = DebugScenarios.RoleS3,
                ShotSeconds = new[] { 5f, 10.5f, 11.8f, 12.62f }, // 조립대 양쪽에서 2명이 작업 · 둘이 물건 양옆에서 함께 들고 이동(2장) · 같은 모양으로 내려놓음
            });
            // 제안·주문·트럭·정산 (M1.6·M1.7), 1배속
            Add(new CaptureScenario
            {
                Id = "first_offer",
                RealStart = true,
                ViewSetup = boot => boot.Orders.SetVisible(true),
                ShotSeconds = new[] { 0.5f, 2f }, // 첫날 제안이 뜬 화면 (토스트 + 주문 패널)
            });
            Add(new CaptureScenario
            {
                Id = "truck_unload",
                Setup = DebugScenarios.TruckUnload,
                ShotSeconds = new[] { 10.4f, 13.5f, 16.5f }, // 자재 트럭 도착 · 가공 담당이 하역 중(파렛트가 찬다) · 다 내리고 떠나기 직전
            });
            Add(new CaptureScenario
            {
                Id = "truck_load",
                Setup = DebugScenarios.TruckLoad,
                ShotSeconds = new[] { 10.6f, 12.0f, 13.6f, 16.0f }, // 픽업 트럭 도착 · 포장 담당이 바닥 더미에서 손으로 집음 · 들고 도크로 · 두 번째 왕복
            });
            Add(new CaptureScenario
            {
                Id = "early_pickup",
                Setup = DebugScenarios.EarlyPickup,
                ViewSetup = boot => boot.Orders.SetVisible(true),
                ShotSeconds = new[] { 0.6f, 10.6f, 12.4f, 18.5f }, // 납품 준비 완료(픽업일 전) · 다음 날 픽업 트럭 도착 · 손으로 상차 · 입금 토스트
            });
            Add(new CaptureScenario
            {
                Id = "ui_workers",
                RealStart = true, // 새 게임 그대로: 직원 2명 + 첫 달 지원자 3명 (체력 60 이상 1명 보장)
                Setup = sim => sim.State.FirstOfferDone = true,
                ViewSetup = boot => boot.Staff.SetVisible(true),
                ShotSeconds = new[] { 1f },
            });
            Add(new CaptureScenario
            {
                Id = "ui_hire",
                RealStart = true, // 지원자 1명 고용 → 직원 3명, 입사 토스트
                Setup = sim =>
                {
                    sim.State.FirstOfferDone = true;
                    var c = sim.State.Candidates[0];
                    sim.Enqueue(new SofaSoGood.Core.Sim.HireCandidateCommand(0, c.Name));
                    sim.Enqueue(new SofaSoGood.Core.Sim.FireWorkerCommand(sim.State.Workers[1].Id));
                    sim.ApplyCommands();
                },
                ViewSetup = boot => boot.Staff.SetVisible(true),
                ShotSeconds = new[] { 1.5f },
            });
            Add(new CaptureScenario
            {
                Id = "ui_save",
                RealStart = true, // 저장 창: 자동 저장·슬롯 1에 세이브가 있고 슬롯 2·3은 빔. 불러오기는 확인 단계 표시
                Setup = sim => DebugScenarios.UiSave(sim),
                ViewSetup = boot =>
                {
                    SaveService.Delete(SaveService.AutoSlot);
                    for (int n = 1; n <= SaveService.ManualSlots; n++) SaveService.Delete(SaveService.Manual(n));
                    SaveService.Save(SaveService.AutoSlot, boot.Simulation.State);
                    boot.Simulation.State.Cash += 1234; // 슬롯 1은 조금 다른 상태로
                    SaveService.Save(SaveService.Manual(1), boot.Simulation.State);
                    boot.Simulation.State.Cash -= 1234;
                    boot.Saves.Open();
                },
                ShotSeconds = new[] { 1f },
            });
            Add(new CaptureScenario
            {
                Id = "breakdown_auto",
                Setup = DebugScenarios.Breakdown,
                ShotSeconds = new[] { 2f, 7f }, // 고장 알림 토스트 + 연기 · 기사 오는 중 → 자동으로 온 기사가 수리 중(주황 원)
            });
            // 침대 공장 (M1 플레이테스트 피드백): 시드 1·4명·침대 6개의 정해진 흐름에서 장면 시각을 고른다 (1배속, 캡처 초 = 게임 초)
            Add(new CaptureScenario { Id = "bed_load_material", Setup = DebugScenarios.BedFlow, ShotSeconds = new[] { 7f, 8.4f } }); // 가공 담당이 (1,1)에서 파렛트(대각선 (0,0)·(2,0))와 끄는 대차에 붙어 싣기 · 엣지 담당도 미리 싣기
            Add(new CaptureScenario { Id = "bed_prestage", Setup = DebugScenarios.BedFlow, ShotSeconds = new[] { 10.5f, 13.2f } }); // 엣지 담당이 미리 실은 대차를 대기 칸으로 · 대기 칸에 선 찬 대차
            Add(new CaptureScenario { Id = "bed_assemble_pair", Setup = DebugScenarios.BedFlow, ShotSeconds = new[] { 74f } }); // 조립대 위(8)·아래(2)에서 둘이 조립
            Add(new CaptureScenario { Id = "bed_drop_pair", Setup = DebugScenarios.BedFlow, ShotSeconds = new[] { 76.9f, 77.3f } }); // 둘이 들고 조립대 끝 옆 칸으로 · 내려놓음
            Add(new CaptureScenario { Id = "bed_pack_pair", Setup = DebugScenarios.BedFlow, ShotSeconds = new[] { 81f, 84f } }); // 둘이 들고 포장대로 · 포장대에 올려 포장
            Add(new CaptureScenario { Id = "bed_packed_drop", Setup = DebugScenarios.BedFlow, ShotSeconds = new[] { 86.4f, 88f } }); // 둘이 포장 완료품을 들고 완료 대차로 · 내려놓음
            // 대차 옮기기 지시·겹침 금지 (M1 침대 공장 2차)
            Add(new CaptureScenario
            {
                Id = "cart_move_order",
                Setup = sim => sim.State.FirstOfferDone = true,
                Script = new[]
                {
                    new ScriptStep(0.2f, b => { b.CartOrders.Select(10); b.CartOrders.SetHover(new GridPos(8, 4)); }), // 놓을 수 있는 칸 (초록)
                    new ScriptStep(1f, b => b.Hud.ShowText(b.CartOrders.Order(b.Simulation.Factory.Stations[2].Pos))), // 작업대 (빨강 + 사유)
                    new ScriptStep(1.5f, b => b.CartOrders.Order(new GridPos(8, 4))),
                },
                ShotSeconds = new[] { 0.6f, 1.2f, 1.7f, 6.8f, 12f }, // 선택·놓을 칸 · 거부 · 대기 표시 · 옮기는 중 · 끝
            });
            Add(new CaptureScenario
            {
                Id = "cart_block_clear",
                RealStart = true,
                ConfigureSet = DebugScenarios.CorridorData,
                Setup = sim => DebugScenarios.Corridor(sim, new[] { new GridPos(15, 4), new GridPos(18, 4) }, new[] { new GridPos(16, 5) }),
                ViewSetup = DebugScenarios.CorridorCamera,
                Script = new[] { new ScriptStep(0.1f, b => b.Simulation.Enqueue(new Core.Sim.MoveCartOrder(100, new GridPos(21, 6)))) },
                ShotSeconds = new[] { 1.4f, 3.6f, 7f, 13.4f, 18.5f }, // 막힘 · 막는 대차를 당겨 뺌 · 자기 대차와 지나감 · 되돌려 놓음 · 끝
            });
            Add(new CaptureScenario
            {
                Id = "cart_cross",
                RealStart = true,
                ConfigureSet = DebugScenarios.CorridorData,
                Setup = sim => DebugScenarios.Corridor(sim, new[] { new GridPos(15, 4), new GridPos(21, 4) }, new[] { new GridPos(16, 4), new GridPos(20, 4) }),
                ViewSetup = DebugScenarios.CorridorCamera,
                Script = new[] { new ScriptStep(0.1f, b => { b.Simulation.Enqueue(new Core.Sim.MoveCartOrder(100, new GridPos(21, 6))); b.Simulation.Enqueue(new Core.Sim.MoveCartOrder(101, new GridPos(15, 6))); }) },
                ShotSeconds = new[] { 1.4f, 2.5f, 4.4f, 6.2f, 14f }, // 양쪽에서 들어옴 · 마주쳐 멈춤 · 한쪽이 비켜 줌 · 지나감 · 끝
            });
            // 사람답게 움직이기 (M1 침대 공장 3차)
            Add(new CaptureScenario { Id = "swap_plan_a", Setup = DebugScenarios.SwapPlanA, ShotSeconds = new[] { 0.3f, 1.3f, 3.6f, 6f, 9.4f } }); // 시작(빈 3·찬 6) · 빈 대차를 옆으로 · 찬 대차를 뺌 · 빈 대차를 완료 자리에 · 찬 대차를 가져감
            Add(new CaptureScenario
            {
                Id = "push_pull",
                RealStart = true,
                ConfigureSet = DebugScenarios.PocketData,
                Setup = sim => DebugScenarios.Corridor(sim, new[] { new GridPos(16, 4) }, new[] { new GridPos(17, 4) }),
                ViewSetup = DebugScenarios.CorridorCamera,
                Script = new[] { new ScriptStep(0.1f, b => b.Simulation.Enqueue(new Core.Sim.MoveCartOrder(100, new GridPos(20, 4)))) },
                ShotSeconds = new[] { 0.4f, 1.9f, 2.5f, 3.4f, 4.6f }, // 시작 · 당겨 나옴 · 옆 칸에서 돌려 잡음 · 밀어 넣음 · 끝
            });
            Add(new CaptureScenario { Id = "batch_no_edge_worker", SpeedIndex = 3, Setup = DebugScenarios.BatchNoEdge, ShotSeconds = new[] { 5f, 9f, 10f, 11f, 12f } });
            Add(new CaptureScenario { Id = "hand_carry_one", Setup = DebugScenarios.HandCarryOne, ShotSeconds = new[] { 1f, 3f, 4.5f, 7f, 9f } }); // 파렛트로 걸어감 · 집음 · 들고 감 · 바로 가공
            Add(new CaptureScenario { Id = "hand_carry_few", Setup = DebugScenarios.HandCarryFew, ShotSeconds = new[] { 2.6f, 3.1f, 4f, 5f, 8f } }); // 하나 집음 · 들고 감 · 엣지 투입 대차에 실음 · 또 하나 · 작업
            Add(new CaptureScenario { Id = "pack_to_outbound", Setup = DebugScenarios.PackToOutbound, ShotSeconds = new[] { 0.5f, 1.8f, 2.8f, 4.5f } }); // 포장 끝 · 둘이 듦 · 출고 쪽으로 · 바닥에 내려놓음
            Add(new CaptureScenario { Id = "truck_priority", Setup = DebugScenarios.TruckPriority, ShotSeconds = new[] { 9.7f, 10.5f, 11.5f, 13.5f, 16f } }); // 하던 일 · 트럭 도착 · 바로 감 · 둘이 상차
            Add(new CaptureScenario { Id = "detour_fix", Setup = DebugScenarios.Detour, ShotSeconds = new[] { 0.1f, 1f, 2f, 3f } }); // 포장대 오른쪽 아래에 선 포장 담당이 가까운 아래 자리로
            // 2인 팀·가공 라인·포장 완료품 모으기 (침대 공장 4차)
            Add(new CaptureScenario { Id = "order_priority", Setup = PairScenarios.Get("order_priority"), SpeedIndex = 2, ViewSetup = boot => boot.Orders.SetVisible(true), ShotSeconds = new[] { 3f, 40f, 70f, 80f, 88f, 98f } }); // 4개짜리가 1순위 · 4개가 먼저 공정을 지남 · 4개 포장 끝 · 픽업 트럭 도착 · 상차 · 출고 끝
            Add(new CaptureScenario { Id = "order_group", Setup = PairScenarios.Get("order_group"), SpeedIndex = 2, ViewSetup = boot => boot.Orders.SetVisible(true), ShotSeconds = new[] { 3f, 40f, 80f, 120f } }); // 두 주문이 같은 순위
            Add(new CaptureScenario { Id = "merge_cart", Setup = PairScenarios.Get("merge_cart"), ShotSeconds = new[] { 1f, 2f, 3f, 4.2f } }); // 1개 남은 대차로 · 듦 · 옮김 · 작업 중인 대차에 놓음
            Add(new CaptureScenario { Id = "solo_then_pair_assemble", Setup = PairScenarios.Get("solo_then_pair_assemble"), ShotSeconds = new[] { 3f, 10f, 20f, 32f } });
            Add(new CaptureScenario { Id = "three_worker_flow", Setup = PairScenarios.Get("three_worker_flow"), ShotSeconds = new[] { 1f, 4f, 9.5f, 13f, 15f, 17f } });
            Add(new CaptureScenario { Id = "cut_line_layout", Setup = PairScenarios.Get("cut_line_layout"), ShotSeconds = new[] { 3f, 8f, 14f } });
            Add(new CaptureScenario { Id = "packed_to_truck_side", Setup = PairScenarios.Get("packed_to_truck_side"), ShotSeconds = new[] { 0.5f, 3.5f, 5.2f, 8f } });
            // 다음 일 예상·2인 대열 (침대 공장 6차)
            Add(new CaptureScenario { Id = "four_worker_cycle", Setup = PairScenarios.Get("four_worker_cycle"), ShotSeconds = new[] { 5f, 8f, 9f, 11f, 13.5f, 16f, 17f, 19f } });
            Add(new CaptureScenario { Id = "batch_order4", Setup = PairScenarios.Get("batch_order4"), ShotSeconds = new[] { 3f, 14f, 21f, 28f, 32f, 35f, 37f, 45f, 64f, 75f } });
            Add(new CaptureScenario { Id = "batch_order20", Setup = PairScenarios.Get("batch_order20"), ShotSeconds = new[] { 20f, 35f, 38f, 44f, 47f, 70f, 90f, 98f, 106f, 130f, 165f, 172f } });
            Add(new CaptureScenario { Id = "predict_cut", Setup = PairScenarios.Get("predict_cut"), ShotSeconds = new[] { 0.5f, 2f, 4f, 6f, 8f, 10f, 12f, 14f } });
            Add(new CaptureScenario { Id = "predict_assemble", Setup = PairScenarios.Get("predict_assemble"), ShotSeconds = new[] { 0.5f, 2f, 4f, 7f, 9f, 11f, 13f, 15f } });
            Add(new CaptureScenario { Id = "idle_stay", Setup = PairScenarios.Get("idle_stay"), ShotSeconds = new[] { 3f, 12f, 16f, 22f, 30f } });
            Add(new CaptureScenario { Id = "edge_cart_consolidate", Setup = PairScenarios.Get("edge_cart_consolidate"), ShotSeconds = new[] { 0.5f, 3f, 5f, 8f, 10f, 14f, 16f, 18f } });
            Add(new CaptureScenario { Id = "outbound_front_first", Setup = PairScenarios.Get("outbound_front_first"), ShotSeconds = new[] { 9.5f, 16.5f, 18f, 20f, 24f, 28f } });
            Add(new CaptureScenario { Id = "pair_formation_diagonal", Setup = PairScenarios.Get("pair_formation_diagonal"), ShotSeconds = new[] { 11.4f, 13f, 13.6f, 14.4f, 15.6f } });
            Add(new CaptureScenario { Id = "pair_formation_inline", RealStart = true, ConfigureSet = PairScenarios.InlineData, Setup = PairScenarios.Get("pair_formation_inline"), ShotSeconds = new[] { 15.5f, 16.4f, 16.8f, 17.6f, 18.4f, 19.4f } });
            // 통과 금지 (침대 공장 5차 2단계): 양쪽에서 걸어옴 · 통로에서 마주침 · 한쪽이 물러나 비켜섬 · 지나감 · 둘 다 도착
            Add(new CaptureScenario
            {
                Id = "no_overlap",
                RealStart = true,
                ConfigureSet = DebugScenarios.CorridorData,
                Setup = PairScenarios.NoOverlap,
                ViewSetup = DebugScenarios.CorridorCamera,
                ShotSeconds = new[] { 0.3f, 0.8f, 1.6f, 2.4f, 3.2f, 6f },
            });
            Add(new CaptureScenario { Id = "truck_load_pair", Setup = DebugScenarios.TruckLoadPair, ShotSeconds = new[] { 10.6f, 13.6f, 15f, 16f } });
            Add(new CaptureScenario { Id = "layout_overview", Setup = DebugScenarios.LayoutOverview, ShotSeconds = new[] { 0.5f } });
            Add(new CaptureScenario
            {
                Id = "ui_orders",
                Setup = DebugScenarios.UiOrders,
                ViewSetup = boot => boot.Orders.SetVisible(true),
                ShotSeconds = new[] { 0.5f },
            });
            Add(new CaptureScenario
            {
                Id = "settlement",
                Setup = DebugScenarios.Settlement,
                ShotSeconds = new[] { 1.5f }, // 월말 정산 팝업 (일시정지)
            });
            // 담당 우선순위 장면 (M1.10R)
            Add(new CaptureScenario
            {
                Id = "role_s4",
                SpeedIndex = 3,
                DebugOverlay = true,
                Setup = DebugScenarios.RoleS4,
                ShotSeconds = new[] { 1.75f, 7.5f, 15f, 30f, 43f, 57f }, // 4배속, 게임 7·30·60·120·172·228초: 자재 싣기 · 가공 · 엣지로 대차 운반 · 조립 완료품 내려놓기 · 포장 · 출고로 이동
            });
            Add(new CaptureScenario
            {
                Id = "role_s5",
                DebugOverlay = true,
                Setup = DebugScenarios.RoleS5,
                ShotSeconds = new[] { 0.3f, 0.8f, 1.3f }, // 엣지는 8로, 포장은 8(물건 위 칸)로 감 · 잡기/집기 · 대차는 8에 놓이고 직원은 9, 포장은 7에서 작업
            });
            Add(new CaptureScenario
            {
                Id = "assembly_pair",
                SpeedIndex = 1,
                DebugOverlay = true,
                Setup = DebugScenarios.AssemblyPair,
                ShotSeconds = new[] { 9f, 10.5f, 13f, 20f }, // 1배속: 조립 중 · 둘이 들고 이동 · 포장 · 완료 대차에 싣고 복귀
            });
            Add(new CaptureScenario
            {
                Id = "outbound_full",
                SpeedIndex = 1,
                DebugOverlay = true,
                Setup = DebugScenarios.OutboundFull,
                ShotSeconds = new[] { 1f, 5f, 40f }, // 1배속: 시작 · 바닥에 내리는 중 · 대차째 두고 포장 막힘
            });
            OwnModelScenarios.Register(Add);
            Add(new CaptureScenario
            {
                Id = "data_error",
                ExpectDataErrors = true,
                ConfigureData = src => new OverrideDataSource(src)
                    .Set(DataLoader.ClientsFile,
                        "[{ \"id\": \"client_x\", \"nameKey\": \"client.a.name\", \"products\": { \"sofa\": 1 }, \"qty\": [5, 2], \"leadDays\": [10, 16], \"feeMultiplier\": 1.0 }]")
                    .Set(DataLoader.BalanceFile, null),
            });
        }

        static void Add(CaptureScenario s) => All[s.Id] = s;

        /// <summary>ID로 시나리오를 찾는다. 없으면 null.</summary>
        public static CaptureScenario Find(string id) => id != null && All.TryGetValue(id, out var s) ? s : null;

        /// <summary>등록된 시나리오 ID 목록.</summary>
        public static IEnumerable<string> Ids => All.Keys;
    }

    /// <summary>명령줄 캡처 인자: -scenario id -seconds n -shots k -resolution WxH.</summary>
    public sealed class CaptureArgs
    {
        /// <summary>시나리오 ID.</summary>
        public string ScenarioId;

        /// <summary>마지막 장을 찍을 게임 시간(초).</summary>
        public float Seconds = 2f;

        /// <summary>찍을 장 수 (같은 간격).</summary>
        public int Shots = 1;

        /// <summary>출력 가로 해상도.</summary>
        public int Width = 1920;

        /// <summary>출력 세로 해상도.</summary>
        public int Height = 1080;

        /// <summary>명령줄에서 읽는다. -scenario가 없으면 null.</summary>
        public static CaptureArgs FromCommandLine() => Parse(Environment.GetCommandLineArgs());

        /// <summary>인자 배열에서 읽는다. -scenario가 없으면 null.</summary>
        public static CaptureArgs Parse(string[] args)
        {
            CaptureArgs a = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                string k = args[i], v = args[i + 1];
                switch (k)
                {
                    case "-scenario":
                        a ??= new CaptureArgs();
                        a.ScenarioId = v;
                        break;
                }
            }
            if (a == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                string k = args[i], v = args[i + 1];
                switch (k)
                {
                    case "-seconds":
                        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= 0) a.Seconds = s;
                        break;
                    case "-shots":
                        if (int.TryParse(v, out var n) && n > 0) a.Shots = n;
                        break;
                    case "-resolution":
                        var parts = v.ToLowerInvariant().Split('x');
                        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) && w > 0 && h > 0)
                        {
                            a.Width = w;
                            a.Height = h;
                        }
                        break;
                }
            }
            return a;
        }
    }
}
