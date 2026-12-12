# SPEC — Sofa So Good 구현 명세

이 문서는 Claude Code가 그대로 구현할 수 있도록 쓴 명세다. 게임 의도는 `docs/GDD.md`, 그림 규격은 `docs/ART_SPEC.md`를 본다. M0·M1은 이 문서만으로 구현할 수 있을 만큼 자세히 쓰고, M2 이후는 범위와 규칙만 정한다 (구현 전에 `docs/specs/Mx.md`로 상세화).

모든 수치는 **초기값**이다. 플레이테스트로 조정하며, 조정은 JSON에서만 한다.

---

## 1. 기술 스택

| 항목 | 선택 | 메모 |
| --- | --- | --- |
| 엔진 | Unity 6.3 LTS | |
| 렌더 | URP 2D Renderer + Pixel Perfect Camera | |
| UI | UI Toolkit (UXML/USS) | 텍스트 파일이라 AI 편집에 유리 |
| 월드 텍스트 | TextMeshPro (머리 위 숫자·느낌표) | |
| 입력 | Input System | |
| 데이터 | JSON (`StreamingAssets/Data`) + Newtonsoft Json | |
| 현지화 | Unity Localization | M1은 ko 테이블만 |
| 테스트 | Unity Test Framework (EditMode, PlayMode) | |
| Steam | Steamworks.NET | M7에서 도입 |
| 에디터 연동 | Unity CLI (배치 모드) | Claude Code가 `scripts/`로 컴파일·테스트·캡처·빌드. MCP 미사용 |

## 2. 화면 규격

- 월드 기준 해상도 **640×360**. Pixel Perfect Camera로 정수 배율만 쓴다.

| 화면 | 배율 | 보이는 월드 |
| --- | --- | --- |
| 1280×720 | 2 | 640×360 |
| 1920×1080 | 3 | 640×360 |
| 2560×1440 | 4 | 640×360 |
| 2560×1600, 1280×800 (16:10) | 4, 2 | 640×400 (세로로 더 보임) |
| 3840×2160 | 6 | 640×360 |

- 줌: 배율 단계 2개. 기본 = `floor(screenH / 360)`, 축소 = 기본 − 1 (최소 1). 축소하면 월드가 더 넓게 보인다.
- 타일: 2:1 아이소메트릭, 64×32px. PPU 64 → 타일 1개 = 가로 1유닛.
- Unity `Grid` 레이아웃은 Isometric, Cell Size (1, 0.5, 1).
- 정렬: Project Settings > Graphics의 Transparency Sort Mode = Custom Axis (0, 1, 0). 오브젝트 피벗은 바닥 중앙.
- UI: UI Toolkit PanelSettings의 Scale Mode = Constant Pixel Size, scale = `max(1, round(screenH / 540))`. 기본 글자 크기 12px 도트 폰트.

### 그리드 ↔ 월드 변환 (`IsoMapper`, Game.Unity)

```
world.x = (gx - gy) * 0.5
world.y = -(gx + gy) * 0.25
```

`gx`, `gy`는 타일 좌표(정수, 이동 중에는 실수). 화면 클릭은 역변환 후 반올림한다.

## 3. 아키텍처

```
Game.Core (순수 C#, UnityEngine 참조 없음)
  └─ Simulation: GameState + Systems + CommandQueue + EventQueue
Game.Unity (MonoBehaviour)
  ├─ Boot: 데이터 로드 → Simulation 생성 → View/UI 생성 → 매 프레임 Tick
  ├─ View: GameState를 읽어 그린다 (쓰지 않는다)
  └─ UI: 커맨드를 Enqueue, SimEvent를 받아 토스트·팝업 표시
```

### 프레임 루프

1. `Boot.Update()`: `accumulator += Time.unscaledDeltaTime * speed`.
2. `while (accumulator >= simStep) { simulation.Step(simStep); accumulator -= simStep; }` (한 프레임 최대 `maxStepsPerFrame`(64)스텝, 넘으면 버린다). 이 계산은 Core의 `FixedStepRunner`가 한다.
   - 일시정지(스텝 0회) 프레임에서는 `Simulation.ApplyCommands()`로 커맨드만 처리한다 (일시정지 해제 커맨드가 막히지 않도록).
   - 캡처 중에는 `Time.unscaledDeltaTime` 대신 `Time.captureDeltaTime`으로 고정된 `Time.deltaTime`을 쓴다 (13장).
3. View는 `GameState`와 `simulation.DrainEvents()`로 갱신한다. 이동은 직전 위치와 현재 위치를 보간한다.

### Simulation.Step 순서

1. 커맨드 처리 (`CommandQueue`)
2. `ClockSystem` — 시간 진행, 일·주·월·년 경계 이벤트
3. `OfferSystem` — 주문 제안 생성·만료
4. `TruckSystem` — 트럭 도착·대기·출발
5. `LogisticsSystem` — (M1.5R) 자재 적재 대차 닫기, 정체 시간 누적·정체 경고
6. `WorkerSystem` — 직원 판단, 운반 일 실행, 경로 이동
7. `ProductionSystem` — 스테이션 작업 진행, 완료품을 완료 대차·내려놓는 자리에 놓기

> 현재 구현 순서 (M1.6·M1.7): Clock → Offer → Truck → **Money**(월말 정산, 위 9번 EconomySystem의 M1.7 부분) → Logistics → Worker → Production. Breakdown·Hiring은 M1.8·M1.9에서 끼워 넣는다. 직원이 먼저 움직여야 같은 스텝에 자리에 도착한 작업자로 생산이 진행된다.

8. `BreakdownSystem` — 고장 판정(하루 1회), 수리 진행
9. `EconomySystem` — 일·월 경계 정산
10. `HiringSystem` — 월 경계 지원자 갱신

각 시스템은 `void Step(GameState s, StepContext ctx)`를 구현한다. `StepContext`는 `dt`, `DataSet`, `Rng`, `EventSink`를 가진다.

### 커맨드 (M1)

| 커맨드 | 인자 | 효과 |
| --- | --- | --- |
| `SetSpeed` | speedIndex | 0, 1, 2, 4배 |
| `AcceptOffer` | offerId | 제안 → 진행 주문, 자재 트럭 예약 |
| `DeclineOffer` | offerId | 제안 삭제 (코드 이름 `RejectOfferCommand`) |
| `MoveOrder` | orderId, delta | 주문(묶음)의 순위를 올리거나 내린다 (이후 자동 정렬 끔) |
| `GroupOrders` · `UngroupOrder` | orderId, otherId / orderId | 같은 품목 주문을 함께 진행으로 묶기 · 풀기 |
| `AutoSortOrders` | | 픽업일 순 자동 정렬로 되돌리기 |
| `AssignWorker` | workerId, stationId / null | 담당 지정. null = 담당 없음. M1.10R: 물류 담당(`"logistics"`)을 없앴다 (그 값은 무시) |
| `SetMultitask` | bool | 전체 겸업 허용 토글 (기본 true) |
| `HireCandidate` | candidateId | 고용 (한도 확인) |
| `FireWorker` | workerId | 해고, 퇴직금 지출 |
| `LaunchModel` · `RetireModel` | modelId | (M2) 빈 슬롯에 출시(단종 예정이면 취소) · 단종 예정 |
| `SetBaseStock` | modelId, n | (M2R) 모델의 기본 보유량 (0 ~ `stock.maxPerModel`) |
| `Debug*` | 다양 | 디버그 빌드 전용 (돈 추가, 주문 생성, 16배속) |

### SimEvent (View·UI 알림용, M1)

(M1.6·M1.7 구현 이름: `OfferCreated(offerId)`, `OrderAccepted(orderId)`, `TruckArrived(truckId, kind, orderId)`, `TruckLeft(...)`, `OrderCompleted(orderId, paid, lateDays)`, `OrderLate(orderId)`, `MonthSettled(report)`, `GameOverWarning(months)`. 제안 만료는 이벤트 없이 목록에서 지운다.) `DayStarted`, `MonthEnded(MonthReport)`, `OfferArrived`, `OfferExpired`, `TruckArrived(kind)`, `TruckDeparted`, `OrderCompleted(orderId, paid, lateDays)`, `OrderLate(orderId)`, `ItemProcessed(stationId)`, (M1.5R) `CartAttached(cartId, workerId)`, `CartDetached(cartId, spotId)`, `ItemPlaced(itemId, location)`, `StallWarning(reason, seconds)`, `StationBroken(stationId)`, `StationRepaired(stationId)`, `WorkerHired`, `WorkerFired`, `CashChanged(delta, reason)`, `GameOverWarning`.

## 4. 폴더 구조

```
Assets/
  _Project/
    Scenes/Boot.unity
    Scripts/
      Core/                    Game.Core.asmdef (noEngineReferences)
        Sim/                   Simulation, GameState, Rng, StepContext, SimEvents, Commands
        Model/                 Worker, Station, Item, Order, Offer, Truck, Candidate, Calendar
        Systems/               Clock, Offer, Truck, Production, Worker, Breakdown, Economy, Hiring
        Path/                  GridMap, AStar
        Data/                  *Def 클래스, DataSet, IDataSource, DataValidator
        Save/                  SaveFile, SaveSerializer
      Unity/                   Game.Unity.asmdef (Core 참조)
        Bootstrap/             Boot, CaptureScenarios(시나리오 등록), CaptureRunner(촬영·종료)
        Data/                  StreamingAssetsDataSource
        View/                  IsoMapper, FactoryView, WorkerView, ItemStackView, TruckView,
                               FloatingTextPool, SpriteCatalog, PlaceholderSprites, CameraController
        UI/                    UIRoot, HudController, OrdersPanel, WorkersPanel, FactoryPanel,
                               ToastController, SettlementPopup, DebugOverlay
        Localization/          Loc
      Editor/                  Game.Editor.asmdef — ProjectSetup, AssetPostprocessor, CliEntry(배치 모드 진입점), BuildScript
    UI/                        *.uxml, *.uss (PanelSettings는 코드로 생성)
      Resources/UI/DefaultTheme.tss   런타임 테마 (코드에서 Resources.Load)
    Localization/              LocalizationSettings, Locales/, Tables/ (생성물)
      Source/ko.json           문자열 원본. 여기만 고친다 (10장)
    Settings/                  URP 2D 파이프라인·렌더러·전역 설정, InputSystem_Actions (ProjectSetup이 관리)
    Art/                       ART_SPEC.md 규격의 스프라이트 (M7 전까지 비어 있어도 됨)
    Fonts/
  StreamingAssets/Data/        *.json
  Tests/
    EditMode/                  Game.Tests.EditMode.asmdef
    PlayMode/                  Game.Tests.PlayMode.asmdef
scripts/                       compile, test, capture, build (.sh / .ps1)
tools/art_pipeline/            팔레트 보정, 시트 패킹 (ART_SPEC.md)
docs/
```

## 5. 시간

| 키 (config.json) | 초기값 | 의미 |
| --- | --- | --- |
| `secondsPerDay` | 10 | 1배속에서 하루 길이(초). M1.6R: 3.6 → 10 (공정이 보이는 속도에 맞춤) |
| `daysPerWeek` | 7 | |
| `weeksPerMonth` | 4 | 한 달 = 28일 |
| `monthsPerYear` | 12 | 1년 = 336일 ≈ 1배속 56분 |
| `simStep` | 0.05 | 고정 스텝(초) |
| `maxStepsPerFrame` | 64 | 한 프레임 최대 스텝 수 (넘는 시간은 버림) |
| `maxFrameDelta` | 0.25 | 한 프레임에서 셀 실제 시간 상한(초). 로딩·창 전환으로 멈춘 프레임 뒤에 시뮬레이션이 건너뛰지 않게 |
| `speeds` | [0, 1, 2, 4] | 배속 단계. 인덱스로 지정 |
| `defaultSpeedIndex` | 1 | 새 게임 시작 배속 인덱스 |
| `debugSpeed` | 16 | 디버그 배속. 인덱스 = `speeds.length` (디버그 빌드·에디터에서만 허용) |
| `debugCashAmount` | 5000 | 디버그 돈 추가(F2) 한 번에 더하는 현금 (M1.11) |
| `endingYear` | 20 | 20년차 말 엔딩 (M6) |

### 5.1 경제 기준 (M1.6R)

하루가 10초가 되면서 한 달(280초) 생산량이 약 3배가 되었다. 일 단위 값과 단가를 아래 측정과 식으로 다시 맞췄다. 측정은 `LogisticsSoakTests`(출력만 하는 리포트 테스트)로 한다.

**측정 (시작 4명: 가공·엣지·조립·포장, 겸업 켬)**
- 포화 월 생산량 (`Saturated_MonthlyOutput_Report`): 파렛트 자리를 거래처 품목 비율의 자재로 늘 채운 채 2~3개월째를 잰다. 시드 5개의 평균은 **월 25.3개**(21.5~28.5)이고, 품목 비율은 협탁 23% · 책장 66% · 침대 헤드 12%다. 같은 방식으로 3명은 19.4개, 5명(+출하)은 27.6개.
- 주문 하나 처리 시간 (`OrderLatency_Report`, 빈 공장 기준이며 자재 트럭 1일은 빠짐):

  | 품목 | 4개 | 8개 | 12개 |
  | --- | --- | --- | --- |
  | 협탁 | 9일 | 13일 | 16일 |
  | 책장 | 10.5일 | 14.5일 | 18.5일 |
  | 침대 헤드 | 13일 | 20.5일 | 28일 |

**제안 공급** = 월 제안 수 × 평균 수량 = (28 / `meanDaysBetweenOffers`) × 평균 qty
- 목표: 포화 생산량의 1.2~1.5배 (30~38개/월). 골라 받는 재미를 위해서다.
- 평균 qty = (client_a [4,10] 평균 7 + client_b [3,8] 평균 5.5) / 2 = 6.25.
- `meanDaysBetweenOffers` 5.5 → 월 5.1건 × 6.25 = **월 약 32개 (1.26배)**.
- `offerExpireDays` 4 = 1배속 40초로, 읽고 고를 시간이다. 이 간격에서 열린 제안은 평균 1건 남짓이라 `maxOpenOffers` 4에 거의 닿지 않는다.

**납기** ("적당히 서두르면 맞출 수 있는" 정도)
- 기준: 납기 ≥ 자재 트럭 1일 + 빈 공장 처리 시간(최대 수량) + 앞 주문 대기 몇 일.
- client_a(협탁·책장, 최대 10개): 처리 약 15~16일 → `leadDays` [18, 26].
- client_b(책장·침대 헤드, 최대 8개; 침대 8개 ≈ 20.5일): `leadDays` [22, 32].
- 그래서 한 번에 2~3건을 동시에 받으면 순서를 정해 서둘러야 하고, 그 이상 받으면 늦는다.

**단가** = 월 지출 × 목표 배율 / (포화 생산량 × 평균 feeMultiplier)
- 월 지출 = 월급 4명 + 임대료. 월급 1명 = `salaryBase` 200 + 능력치 합 평균 160 × 2 = 520이므로, 520 × 4 + 600 = **2,680**.
- 목표 매출 = 2,680 × 1.15~1.25 = 3,080~3,350 (중앙 3,220).
- 평균 단가 = 3,220 / (25.3 × 1.05) ≈ **121**. 1.05는 client_b(×1.1)의 비중을 반영한 평균 배율이다.
- 품목 사이의 비율(이전 단가의 비율, 작업 시간에 비례)을 유지해 범위를 정했다: 협탁 [85,105] · 책장 [110,130] · 침대 헤드 [170,210].
- 검산: 0.23×95 + 0.66×120 + 0.12×190 ≈ 123 → 123 × 1.05 × 25.3 ≈ **3,260 = 지출의 1.22배**.
- **M1.7 재측정** (`EconomyReportTests.Saturated_Economy_Report`, 시드 3개, 품목별 평균 단가 × 생산 수): 위 단가로 4명이 월 25.8개 → 매출 3,063 / 지출 2,685 = **1.14배**로 목표 아래였다. 단가를 약 6% 올려 협탁 **[90,110]** · 책장 **[115,140]** · 침대 헤드 **[180,220]** → 매출 3,241 = **1.21배**.

  | 직원 (일감 포화) | 월 생산 | 월 매출 | 월급 | 임대료 | 이익 | 매출/지출 |
  | --- | --- | --- | --- | --- | --- | --- |
  | 1명 (가공) | 4.2 | 518 | 527 | 600 | -608 | 0.46 |
  | 2명 (가공·엣지) | 12.5 | 1,698 | 1,084 | 600 | +14 | 1.01 |
  | 3명 (+조립) | 18.5 | 2,377 | 1,588 | 600 | +189 | 1.09 |
  | 4명 (+포장) | 25.8 | 3,241 | 2,085 | 600 | +555 | 1.21 |

- **M1.7R2 판정 기준 "골라 받기"** (`EconomyReportTests.Smart_TwoToThreeMonths_Report`, 출력만): 단가를 M1.7 값의 1.25배로 — 협탁 **[115,135]** · 책장 **[145,175]** · 침대 헤드 **[225,275]**. 제안 간격 4일, 첫 제안 고정(`firstOffer`).
  - **측정 봇의 고르기 규칙**: 매 스텝 열린 제안을 앞에서부터 본다. 진행 주문이 `maxActiveOrders`면 멈춘다. 첫날 쉬운 제안(진행 주문이 없고 첫날)은 받는다. 그 밖에는 `(진행 중 주문의 남은 수량 합 + 이 제안 수량) / 인원별 하루 처리량 + 3일 ≤ 납기`이면 받고 아니면 넘긴다. 인원별 하루 처리량 가정은 침대 기준 1명 0.12 · 2명 0.25 · 3명 0.35 · 4명 0.4개 (0.08~0.6을 훑어 2~3월 매출/지출이 가장 좋은 값, 시드 10개 — "잘 돌리는 플레이어").
  - 인원별 담당: 1명 가공 · 2명 가공·조립(새 게임) · 3명 가공·엣지·조립 · 4명 +포장.
  - 판정: 첫 달을 빼고 2~3월 매출/지출, 시드 3개. 목표 2명 ≥ 0.9(현금 바닥 없음) · 3명 ≥ 1.1 · 4명 1.15~1.3. 결과는 PROGRESS "M1.7R2 경제 표". 정밀 밸런스는 M8.
- **(M1 침대 공장) 침대 단가 [225,275] → [340,410]**: 주문이 침대뿐이고 2인 들기가 생겨 4명 포화 생산이 월 12개(전 25.8개)로 줄었다. 같은 판정에서 10시드 2명 0.90 · 3명 1.11 · 4명 1.24. 표는 PROGRESS "침대 경제 표". 협탁·책장 단가는 주문이 없어 그대로 두었다.
  - **(2차 피드백) [340,410] → [400,480]**: 침대 상차가 2인 1개씩이 되어 처리량이 더 줄었다. 10시드 2명 0.98 · 3명 1.14 · 4명 1.05 (4명은 목표 미달, 대략만 맞춤).
- **실제 제안으로 플레이** (`AutoAccept_ThreeMonths_Report`, 한도 안에서 바로 수락): 4명이어도 월 매출 약 1,100~2,700으로 지출보다 적다. 첫 달은 납기(18일~)가 돌아오기 전이라 매출이 적고, 그 뒤에도 진행 주문 3건 × 납기 약 24일이 묶여 월 약 3.5건(≈22개)이 상한이다. 대금은 픽업일에 들어오므로 일찍 만들어도 빨리 받지 못한다. 3개월 뒤 현금은 4명 2,900~5,000, 1~2명은 1건씩만 받으면 4,200~6,000으로 3개월 안에 바닥나지 않는다. → PROGRESS 질문.
- M1.5R.8의 "+60"은 이 계산으로 대체했다.

**고장·트럭** (한 달 = 28일은 그대로이므로 일 단위 확률은 월 빈도로 본다)
- `dailyChancePerMachine` 0.006 (M1.8에서 0.01 → 0.006): 기계 2대(가공·엣지) × 28일 × 0.006 ≈ 월 0.34회.
- 수리는 `techArrivalDays` 0.5 + `repairDays` 1.0 = 1.5일(15초)로, 약 1~2개 분량이 밀린다. `repairCost` 200 (M1.8에서 300 → 200) ≈ 월 매출의 6%. 0.01·300이면 골라 받기 판정이 2명 0.79·3명 0.79로 떨어졌다.
- 트럭 `pickupWaitDays` 1.0(10초)은 12개 상차 7.2초를 담을 수 있어 그대로 두었다. `materialTruckDelayDays` 1과 `retryTruckEveryDays` 1도 그대로다.

모든 작업 시간(`baseTime`)은 **1배속 기준 초**다. 날짜는 `Calendar { year, month, week, day }`와 누적 일수 `totalDays`(실수)로 관리한다. HUD 표기: `1년차 3월 2주`.

## 6. 데이터 스키마 (M1)

로드는 `IDataSource`(Core 인터페이스) → `StreamingAssetsDataSource`(Unity 구현). 로드 직후 `DataValidator`가 참조 무결성(없는 productId, 중복 id, 슬롯 0 등)을 검사하고, 실패하면 에러 화면에 목록을 띄운다.

### config.json

```json
{
  "secondsPerDay": 10, "daysPerWeek": 7, "weeksPerMonth": 4, "monthsPerYear": 12,
  "simStep": 0.05, "maxStepsPerFrame": 64, "maxFrameDelta": 0.25,
  "speeds": [0, 1, 2, 4], "defaultSpeedIndex": 1, "debugSpeed": 16, "debugCashAmount": 5000,
  "endingYear": 20,
  "startCash": 8000, "startFactory": "tier1", "startWorkers": 2,
  "startAssignments": ["st_cut", "st_asm"],
  "rentPerMonth": { "tier1": 600 },
  "bankruptcyMonths": 3,
  "currencySymbolKey": "ui.currency.symbol",
  "noticeSeconds": 6,
  "rngSeed": 0
}
```

`noticeSeconds`: HUD 알림 토스트(`Notice` 이벤트)가 떠 있는 실제 초 (M1.6R).

`rngSeed` 0이면 새 게임마다 무작위 시드를 만들어 GameState에 저장한다.
`startAssignments`는 시작 직원의 담당(스테이션 ID 또는 null)이다. 개수가 `startWorkers`보다 적으면 나머지는 담당 없음. 시작 직원은 담당 자리에 서서 시작한다. `startWorkers`는 1 이상 `workerCap` 이하로 자유롭게 바꿀 수 있다 (M1.10R: 직원 1명만 있어도 혼자 출고까지 간다). **M1.7R: 새 게임은 2명(가공·조립 담당)**, 엣지·포장은 담당 우선순위 규칙 b로 처리한다. 테스트·캡처 시나리오는 따로 4명(가공·엣지·조립·포장)을 쓴다 (`DebugScenarios.UseFourCrew`, `TestData.Load`; 실제 데이터 그대로는 `TestData.LoadReal`, 캡처는 `RealStart` 시나리오만 config 인원).

### processes.json

```json
[
  { "id": "cut",      "nameKey": "process.cut.name",      "hasMachine": true,  "doneStage": "cut"       },
  { "id": "edge",     "nameKey": "process.edge.name",     "hasMachine": true,  "doneStage": "edged"     },
  { "id": "assemble", "nameKey": "process.assemble.name", "hasMachine": false, "doneStage": "assembled" },
  { "id": "pack",     "nameKey": "process.pack.name",     "hasMachine": false, "doneStage": "packed"    }
]
```

`doneStage`는 이 공정을 마친 아이템의 단계 이름이다. 아이템 스프라이트 ID `item_{productId}_{stage}`에 쓰인다 (아직 공정을 하나도 안 거친 자재는 `raw`).

### products.json

```json
[
  {
    "id": "nightstand", "nameKey": "product.nightstand.name", "size": "small",
    "palletCap": 20, "loadCap": {"raw": {"cart": 8}, "cut": {"cart": 8}, "edged": {"cart": 8}, "assembled": {"cart": 8, "floor": 4}, "packed": {"cart": 8, "floor": 16}},
    "handling": { "loadAssemble": 1, "dropAssembled": 1, "loadPack": 1, "dropPacked": 1, "loadTruck": 1 },
    "route": [
      { "process": "cut",      "baseTime": 4.0, "requiredWorkers": 1 },
      { "process": "edge",     "baseTime": 3.0, "requiredWorkers": 1 },
      { "process": "assemble", "baseTime": 4.0, "requiredWorkers": 1 },
      { "process": "pack",     "baseTime": 2.0, "requiredWorkers": 1 }
    ],
    "subcontractFee": [115, 135]
  },
  {
    "id": "bookshelf", "nameKey": "product.bookshelf.name", "size": "small",
    "palletCap": 20, "loadCap": {"raw": {"cart": 8}, "cut": {"cart": 8}, "edged": {"cart": 8}, "assembled": {"cart": 6, "floor": 4}, "packed": {"cart": 6, "floor": 12}},
    "handling": { "loadAssemble": 1, "dropAssembled": 1, "loadPack": 1, "dropPacked": 1, "loadTruck": 1 },
    "route": [
      { "process": "cut",      "baseTime": 5.0, "requiredWorkers": 1 },
      { "process": "edge",     "baseTime": 5.0, "requiredWorkers": 1 },
      { "process": "assemble", "baseTime": 4.0, "requiredWorkers": 1 },
      { "process": "pack",     "baseTime": 2.5, "requiredWorkers": 1 }
    ],
    "subcontractFee": [145, 175]
  },
  {
    "id": "bed", "nameKey": "product.bed.name", "size": "large",
    "palletCap": 10, "loadCap": {"raw": {"cart": 8}, "cut": {"cart": 8}, "edged": {"cart": 8}, "assembled": {"cart": 6, "floor": 7}, "packed": {"cart": 8, "floor": 8}}, "handCarryMax": { "raw": 1, "cut": 1, "edged": 1 },
    "handling": { "loadAssemble": 1, "dropAssembled": 2, "loadPack": 2, "dropPacked": 2, "loadTruck": 2 },
    "route": [
      { "process": "cut",      "baseTime": 5.0, "requiredWorkers": 1 },
      { "process": "edge",     "baseTime": 6.0, "requiredWorkers": 1 },
      { "process": "assemble", "baseTime": 7.0, "requiredWorkers": 2 },
      { "process": "pack",     "baseTime": 3.0, "requiredWorkers": 2 }
    ],
    "subcontractFee": [400, 480]
  }
]
```

- **(M1 침대 공장)** `handling`: 단계별로 물건을 들 때 필요한 사람 수 (1 또는 2, 검증함). `loadAssemble` 조립대에 올리기 · `dropAssembled` 조립 완료품 내려놓기 · `loadPack` 포장대에 올리기 · `dropPacked` 포장품을 완료 대차에 내려놓기 · `loadTruck` 트럭에 싣기. 2면 두 사람이 함께 든다 (7.1 2인 들기).
- **(침대 공장 5차)** `loadCap[단계]`: 품목·단계별 적재 한도. `cart` = 대차 하나(`raw` 자재, `cut`·`edged` 공정 사이, `assembled` 조립품, `packed` 포장품), `floor` = 바닥 한 칸(`assembled` 내려놓는 자리, `packed` 출고 더미). 예전 `cartCap`·`floorStackCap`·`assembledStackCap`을 합쳤다. 침대: 자재 대차 8, 조립품 대차 6·바닥 7, 포장품 대차 8·바닥 10. 지금 조립품은 바닥에만 놓으므로 `assembled.cart`는 아직 쓰이지 않는다. 칸 하나에는 한 품목만.
- **(침대 공장 3차)** `handCarryMax[stage]`(≥ 0, 선택): 한 사람이 자재·부품을 한 번에 손으로 드는 수 (`raw`·`cut`·`edged`). 없는 단계는 손으로 나르지 않는다.
- `palletCap`: 자재 파렛트 하나에 실리는 수. `loadCap`의 `cart`는 `raw`와 대차로 내보내는 공정의 `doneStage`마다 필요하다 (검증함).
- M1.10R 대차 크기를 다시 키운 이유: 흐름은 당겨 오기 규칙(지금은 7.3 "이송 묶음")이 정하므로 대차를 작게 할 필요가 없어졌다. 협탁·책장 raw/cut/edged 8, 침대 헤드 4. packed는 협탁 8, 책장 6, 침대 헤드 4.
- 대차에는 **한 품목만** 싣는다 (7.1).
- M1.6R: 대차를 작게(협탁·책장 4, 침대 헤드 2, 포장품은 조금 크게) 해서 공정 사이로 물건이 자주 흐르게 했다. "앞 공정이 쉬면 덜 찬 대차도 가져온다" 규칙은 그대로다.

### factories.json (M1.5R)

```json
[
  {
    "id": "tier1", "nameKey": "factory.tier1.name",
    "gridW": 14, "gridH": 9, "workerCap": 8, "maxActiveOrders": 3,
    "materialIn": {
      "truckPos": [-1, 0], "workSpots": [[1, 1]],
      "palletSpots": [[0, 0], [1, 0], [2, 0]],
      "stageCells": [[0, 3], [1, 3]]
    },
    "outbound": {
      "cells": [[4, 6], [3, 6], [2, 6], [1, 6]],
      "workSpots": [[0, 4], [0, 5], [0, 6], [0, 8]]
    },
    "dockOut": { "truckPos": [-1, 7], "workSpots": [[0, 7]] },
    "stations": [
      { "id": "st_cut",  "process": "cut",      "pos": [4, 1], "footprint": [2, 1],
        "operatorSides": [2], "operatorSpots": [[4, 2]], "inputCart": [5, 2], "outputCart": [3, 2] },
      { "id": "st_edge", "process": "edge",     "pos": [10, 1], "footprint": [3, 1],
        "operatorSides": [2], "operatorSpots": [[10, 2]], "inputCart": [9, 2], "outputCart": [13, 1], "autoOutput": true },
      { "id": "st_asm",  "process": "assemble", "pos": [10, 6], "footprint": [2, 1],
        "operatorSides": [8, 2], "operatorSpots": [[10, 5], [10, 7]], "inputCart": [12, 6], "dropSpots": [[9, 6], [8, 6], [7, 6]] },
      { "id": "st_pack", "process": "pack",     "pos": [6, 6], "footprint": [1, 1],
        "operatorSides": [8, 2], "operatorSpots": [[6, 5], [6, 7]], "inputFrom": "st_asm", "outputCart": [5, 6] },
      { "id": "st_cut2", "process": "cut",      "pos": [6, 1], "footprint": [1, 1], "laneOf": "st_cut",
        "operatorSides": [2], "operatorSpots": [[6, 2]], "outputCart": [7, 2] }
    ],
    "carts": [[5, 2], [3, 2], [9, 2], [13, 1], [12, 6], [5, 6], [0, 3], [1, 3], [0, 2], [8, 0], [7, 2]],
    "walls": []
  }
]
```

- **(M1 침대 공장, 아래 옛 설명보다 우선)**
  - 그리드 14×9. 가공과 엣지 사이를 한 칸 더 벌렸다.
  - **(2차 피드백) 작업 자리는 작업대를 사이에 둔 마주 보는 두 변(키패드 8·2)뿐이다.** 4·6·대각선은 안 된다. `operatorSides`: 스테이션이 허용하는 변 (8, 2 중 하나 이상, 필수). `operatorSpots`는 모두 이 변에 있어야 한다 (검증함).
  - **(5차) 가공은 3칸 작업대다.** 작업대는 (4,1)~(6,1)(키패드 4·5·6). 직원은 같은 쪽 변의 양 끝 (4,2)·(6,2)(키패드 1·3)에 서고, 두 직원 사이 (5,2)(키패드 2)에 원자재 투입 대차, 각자 바깥쪽 (3,2)·(7,2)에 완료 대차를 둔다. 1명이면 한쪽만 쓴다. 데이터는 `st_cut`(2칸) + `st_cut2`(1칸, `laneOf`)이고 화면에는 한 블록으로 그린다. 자재 미리 싣기 자리는 자재 구역 길목(2,3)을 막지 않게 (0,3)·(1,3)으로 옮겼다. `laneOf`: 이 스테이션은 그 스테이션의 두 번째 자리다 — 투입 대차(`inputCart` 생략)·담당·고장을 주 스테이션과 함께 쓰고 완료 대차만 따로 둔다. 주 스테이션과 공정이 같아야 하고, 다른 자리의 자리일 수 없다 (검증함). 침대 엣지는 1인이라 작업 자리가 (10,2) 하나다.
  - 4·6 쪽 변은 대차·내려놓는 자리용이다. **(3차) 포장 완료 대차는 포장대의 출고 쪽(키패드 4)에 둔다.**
  - 조립대·포장대는 작업자가 위·아래(8·2)에 서고, 대차와 내려놓는 자리는 작업대 양 끝에 둔다. 조립 `dropSpots`는 조립대와 포장대 사이 한 줄 3칸.
  - `materialIn.cartSpot`은 없앴다. `stageCells`: 자재를 미리 실은 대차를 세우는 칸 (가공 옆).
  - `cartStore`는 없앴다 (2차 피드백: 빈 대차를 저절로 정리하지 않는다). `carts`에는 대차 자리뿐 아니라 빈 바닥 칸도 쓸 수 있다 (세워 둔 대차로 시작). 대차는 10대.
  - **(3차)** 조립 → 포장 → 출고를 y 6 한 줄에 오른쪽에서 왼쪽으로 놓는다. `outbound.cells`는 (4,6)부터 (1,6)까지. 출고 칸은 `inputFrom`을 쓰는 작업대(포장대)와 한 칸 이상 떨어져야 한다 (검증함). 위·아래 줄(y 5·7)은 둘이 침대를 들고 지나는 길이다.
- 좌표는 `[gx, gy]`, 그리드는 x 0–13, y 0–8. `truckPos`는 그리드 바깥(벽 너머)에 트럭이 서는 자리다.
- **기계·작업대**(`pos`·`footprint`)와 벽은 걸을 수 없다. 파렛트 자리, 내려놓는 자리, 빈 대차 자리, 빈 출고 칸은 걸을 수 있다. **(M1.9R) 대차가 서 있는 칸은 걸을 수 없다** (자리·대기 칸·출고 칸에 세워 둔 대차 모두, 끄는 중인 대차는 제외). 직원끼리도 겹치지 않는다 (7.3 "통과 금지").
- M1.9R: 엣지 기계를 한 칸 왼쪽으로 옮겼다 (`pos` [7,1], 작업자 [7,2]·[9,2], 투입 [6,2], 완료 [10,1]). 완료 자리가 구석(11,1)이면 맞바꾸러 기계를 돌아가야 해서 길었다. 자재 적재 대차는 없앴다 (`carts`에서 [0,1] 제거): 가공이 자기 빈 투입 대차를 끌고 가서 싣는다. `materialIn.cartSpot`은 싣는 동안 대차를 세우는 자리로만 쓴다.
- 스테이션: `operatorSpots`(작업자 자리, 개수 = 인원 한도), 투입은 `inputCart`(대차 자리) 또는 `inputFrom`(그 스테이션의 `dropSpots`에서 받음) 중 하나, 완료는 `outputCart`(대차 자리) 또는 `dropSpots`(완료품을 하나씩 내려놓는 바닥 칸) 중 하나. `outputCart2`(선택, M1.8R)는 두 번째 완료 대차 자리다: 채우던 대차 → 빈 대차 순으로 싣고, 한 대차를 당겨 가는 동안 다른 대차에 계속 쌓는다. 기본 데이터에는 넣지 않았다 (시험 결과는 PROGRESS M1.8R). `autoOutput`은 기계 끝에 자동으로 쌓이는 표시용 플래그(엣지).
- `materialIn`: `palletSpots`(파렛트 자리), `cartSpot`(자재 적재 대차 자리), `workSpots`(하역·싣기 자리).
- `outbound`: 출고 대기 영역 `cells`, 출고 작업 자리 `workSpots`. 창고 건물은 없다. M2R부터 이 영역이 완성품 구역이다 (주문 몫과 재고를 함께 둔다, 14.3).
- M1.7R: 조립 `dropSpots`를 포장대(3,6) 옆으로 옮겼다 (전 [7,6],[6,6],[6,7]). 포장 작업자가 들어 오는 거리가 짧아진다. 조립품은 조립이 끝나면 내려놓는 칸에 바로 놓이므로 조립 쪽 걸음은 늘지 않는다.
- `carts`: 대차 시작 자리. 길이가 공장의 대차 수다.
- 검증(M1.9R, 테스트 `Layout_AllWorkSpotsConnected_WithCartsAtSpotsAndWaitTiles`): 모든 대차 자리와 대기 칸에 대차가 서 있어도 모든 작업 자리끼리 길이 있다. 빈 대차를 세울 칸을 고를 때도 그 칸에 세우면 길이 끊기는 칸은 고르지 않는다.
- 검증: 물건 자리끼리·기계 칸과 겹치지 않음, 대차 시작 자리는 대차 자리 또는 빈 바닥 칸, 투입·완료는 각각 정확히 하나, 모든 자리가 첫 작업자 자리에서 걸어서 닿음(`data.error.unreachable`), 제품 경로 공정마다 인원 한도가 맞는 스테이션.
- `workerCap`은 고용 한도.
- M1.10R: 조립 작업자 자리를 조립대 양쪽으로 옮겼다 (`operatorSpots` [[8,5],[8,7]], 작업대 [8,6]). 큰 가구는 두 사람이 조립대를 사이에 두고 조립하고 그 모양 그대로 함께 든다.
- 그리드는 10×7에서 12×8로 넓혔다 (M1.5R.1 캡처에서 대차 운반 거리가 1칸뿐이고 라벨이 겹쳐서).

### workers.json

```json
{
  "statMin": 20, "statMax": 60,
  "salaryBase": 200, "salaryPerStatPoint": 2,
  "severanceMonths": 0.5,
  "candidatesPerMonth": 3,
  "walkSpeedBase": 1.6, "walkSpeedPerStamina": 1.2,
  "skillFactorMin": 0.6, "skillFactorRange": 0.8,
  "returnThreshold": 2, "decisionInterval": 0.5,
  "firstMonthStaminaMin": 60,
  "namePoolKey": "names"
}
```

- `fixedRoles`는 M1.10R에서 없앴다 (담당 우선순위가 유일한 판단 방식). `returnThreshold`는 지금 쓰지 않는다. `helpThreshold`는 M2R에서 지웠다 (도움 문턱 없음, 14.4).
- `firstMonthStaminaMin`: 첫 달 지원자 중 1명은 stamina가 이 값 이상이다 (M1.6R).

- `decisionInterval`: 직원 판단 주기(초). 7.3의 "0.5초마다"를 데이터로 뺐다.

- 초기 경제 감각 (M1.6R, 5.1): 직원 4명 월급 합 약 2,080 + 임대료 600 = 월 2,680 지출. 일감을 채운 4명이 한 달 약 25개를 만들면 하청 수입 약 3,260(지출의 1.22배)으로 소폭 흑자.
- 능력치 4개(`craft` 손재주, `stamina` 체력, `sense` 감각, `sales` 영업)는 모두 0–100. M1에서는 `craft`와 `stamina`만 효과가 있다.
- 월급 = `salaryBase + (craft + stamina + sense + sales) * salaryPerStatPoint`.
- 이름은 `Data/names_{locale}.json`의 배열에서 뽑는다 (M1은 `names_ko.json`).

### clients.json

```json
[
  { "id": "client_a", "nameKey": "client.a.name", "dealType": "subcontract", "products": { "bed": 1, "nightstand": 0, "bookshelf": 0 }, "qty": [4, 10], "leadDays": [18, 26], "feeMultiplier": 1.0 },
  { "id": "client_b", "nameKey": "client.b.name", "dealType": "subcontract", "products": { "bed": 1, "bookshelf": 0 }, "qty": [3, 8], "leadDays": [22, 32], "feeMultiplier": 1.1 }
]
```

- (침대 공장 5차) `dealType`: 거래 성격 — `subcontract`(하청: 적은 마진, 대량) · `store`(매장: 소량, 높은 마진) · `direct`(대기업 직거래). `qty` 최대는 출고 영역에 다 들어가는 수(출고 칸 × 포장품 대차 한도)까지 키울 수 있다 (검증함). 지금의 작은 수량은 테스트용이다.
- (M1 침대 공장) `products` 가중치 0 = 당분간 주문하지 않음. 1단계 거래처는 침대만 주문한다 (협탁·책장 데이터는 남겨 둔다). 거래처마다 가중치 합은 1 이상.
- 침대는 자재 1묶음 = 침대 1개 (부품 흐름은 `docs/specs/parts-assembly.md`, M2~M3 후보). 침대 엣지는 1인(기계), 조립은 2인 작업.

### offers.json

```json
{ "meanDaysBetweenOffers": 4.0, "offerExpireDays": 4, "maxOpenOffers": 4, "materialTruckDelayDays": 1, "firstOfferOnDay": 0,
  "firstOffer": { "client": "client_a", "product": "bed", "qty": [2, 3], "leadDays": [20, 24], "materialDelayDays": 0 } }
```

- `firstOffer` (M1.7R2, 선택): 새 게임 첫 제안을 "작고 쉬운 주문"으로 고정한다. 거래처·품목은 고정, 수량·납기는 범위 안 무작위, 단가는 일반 규칙. 없으면 첫 제안도 일반 규칙.
  - `materialDelayDays` (≥ 0): 첫 제안을 수락하면 자재 트럭이 오는 날. 0 = 수락 즉시 (첫날, `Offer.First`).
- `meanDaysBetweenOffers` 5.5 → **4.0** (M1.7R2, 제안 공급 부족 해소).

- `firstOfferOnDay` (M1.6, ≥ 0): 새 게임에서 첫 제안을 바로 만드는 날. 0 = 첫 스텝. 그 뒤는 매일 확률로.

### events.json

```json
{
  "breakdown": { "dailyChancePerMachine": 0.006, "repairCost": 200, "techArrivalDays": 0.5, "repairDays": 1.0 },
  "late": { "penaltyPerDay": 0.05, "maxPenalty": 0.5, "retryTruckEveryDays": 1 },
  "truck": { "pickupWaitDays": 1.0, "loadSecondsPerUnit": 0.6, "unloadSecondsPerUnit": 0.4, "loadCarryMax": 4 }
}
```

- `truck.unloadSecondsPerUnit` (M1.6): 하역 직원이 트럭에서 파렛트로 1개 옮기는 시간.
- `truck.loadSecondsPerUnit` (M1.6): 상차 1개 시간. 집기·싣기가 각각 절반씩이다.
- `truck.loadCarryMax` (M1.6, ≥ 1): 상차 때 한 번에 손으로 드는 최대 개수.

### balance.json (모든 비율·공식 계수)

```json
{
  "understaffMultiplier": 2.0,
  "overstaffBonusPerWorker": 0.25,
  "logistics": {
    "pullMinLoad": 0.5,
    "cartAttachSeconds": 0.5,
    "cartLoadSecondsPerUnit": 0.3,
    "floorStackSecondsPerUnit": 0.3,
    "palletUnloadSeconds": 2.0,
    "haulSpeedMultiplier": 0.7,
    "carrySpeedMultiplier": { "small": 0.9, "large": 0.6 },
    "pairCarrySpeedMultiplier": 0.6,
    "soloLargeCarrySpeedMultiplier": 0.4,
    "stallWarnSeconds": 30.0,
    "prestageMaxItems": 1,
    "prestageMaxCarts": 2,
    "towWaitSeconds": 1.0,
    "towYieldSeconds": 6.0,
    "clearRetrySeconds": 0.5,
    "clearStuckSeconds": 15.0,
    "regripSeconds": 0.3,
    "directCarryMaxTiles": 3,
    "handCarryTrips": 4,
    "keepSpareCarts": 2,
    "stockMaxCarts": 3,
    "ownerYieldSeconds": 1.0,
    "waitForNextSeconds": 3.0, "nearWorkTiles": 4,
    "mergeMaxItems": 2
  },
  "money": { "clerkMarginBands": [0.0, 0.1, 0.25], "clerkVariants": 2 }
}
```

- `money.clerkMarginBands` (M1.7, 오름차순 3개): 이익률(이익 / 매출, 매출 0이면 이익 부호) 경계. 첫 값 미만 `loss`, 둘째 미만 `thin`, 셋째 미만 `ok`, 이상 `great`.
- `money.clerkVariants` (M1.7, ≥ 1): 구간마다 문구 수. 키 `clerk.month.{구간}.{1..n}`을 시뮬레이션 난수로 고른다.

- `logistics.rescueSeconds` (M2, 10): 공장이 이 시간 동안 멈추면 빈손으로 기다리는 운반 일을 모두 놓고 다시 고른다 (14.5).
- `logistics.soloLargeCarrySpeedMultiplier` (M1.10R 후속): 큰 가구를 짝 없이 혼자 들고 걷는 속도 배율 (`pairWaitTimeout` 뒤 혼자 들 때). 2인 운반(`pairCarrySpeedMultiplier`)보다 확실히 느리게 둔다.
- `logistics.pullMinItems`는 없앴다 (7.3 "이송 묶음"이 대신한다). `pullMinLoad`·`prestageMaxItems`는 역할 고정에서 쓰지 않는다 (M1 비활성).

- `logistics.towWaitSeconds` (> 0): 끄는 대차가 다른 끌려가는 대차에 막혀 이만큼 기다리면 다른 길을 찾거나 비켜선다. `towYieldSeconds` (> 0): 비켜서서 기다리는 최대 시간. `clearRetrySeconds` (> 0): 막는 대차 치우기를 다시 시도하는 간격. `clearStuckSeconds` (> 0): 치우다 이만큼 나아가지 못하면 그만둔다.
- (침대 공장 3차) `logistics.regripSeconds` (≥ 0): 대차를 밀다가 당기기로(또는 반대로) 잡는 방향을 바꾸는 시간. `directCarryMaxTiles` (≥ 0): 포장대에서 출고 칸까지 이 칸 수 안이면 포장품을 손으로 바로 옮길 수 있다. `handCarryTrips` (≥ 0): 자재·부품을 손으로 나르는 최대 왕복 횟수.
- (침대 공장 4차) `logistics.keepSpareCarts` (≥ 0): 남겨 두려는 빈 대차 수. 남는 빈 대차가 이 수 이상이면 포장품을 대차째 출고에 두고, 이보다 적으면 앞 공정이 막히기 직전으로 보고 2인 조립을 시작한다. `stockMaxCarts` (≥ 0): 조립대 쪽에 모아 두는 엣지 완료 대차 한도. `teamRestSeconds` (≥ 0): 이만큼 할 일 없이 쉰 직원은 짝이 될 수 있다.
- (침대 공장 6차) `logistics.waitForNextSeconds` (≥ 0): 담당이나 방금 하던 공정에 이 시간(초) 안에 물건이 넘어올 예정이면 멀리 가지 않고 기다린다. `nearWorkTiles` (≥ 0): 기다리는 동안에도 하는 가까운 일의 거리(걸음).
- (침대 공장 5차) `logistics.ownerYieldSeconds` (≥ 0): 쉬는 담당에게 일을 양보하는 시간. 이보다 오래 쉬고 있으면 다른 직원이 그 일을 한다. `mergeMaxItems` (≥ 0): 합치기 — 이 수 이하로 남은 대차의 물건을 작업 중인 대차로 옮긴다.
- `logistics.prestageMaxCarts` (M1 침대 공장, ≥ 0): 할 일 없는 직원이 미리 실어 가공 옆(`stageCells`)에 세워 두는 대차 수 한도.

- `packHaulAlert*`(물류 담당 권유 알림)는 M1.10R에서 물류 담당과 함께 없앴다.

- `handoffSeconds`(자동 넘기기)는 M1.5R에서 없앴다. 물류 계수의 뜻은 `docs/specs/M1R-logistics.md` 3.1.

## 7. 시스템 규칙 (M1)

### 7.1 아이템과 흐름 (M1.5R: 직원이 대차로 옮긴다)

**M1 침대 공장 (이 절의 다른 규칙보다 우선).**
- **물건은 장애물이다.** 자재가 있는 파렛트, 조립품이 놓인 내려놓는 자리, 포장품 바닥 더미, 세워 둔 대차 칸은 걸을 수 없다 (끄는 중인 대차 제외). 놓으려는 칸에 다른 직원이 서 있으면 비킬 때까지 기다린다.
- **내려놓는 자리는 쌓는다.** 칸마다 `assembledStackCap`개, 포장 쪽 칸부터 채우고 포장은 픽업일이 빠른 것부터 가져간다.
- **2인 들기** (`HaulKind.Lift`): `handling`이 2인 단계는 두 사람이 물건 위·아래(키패드 8·2)에 마주 서서 든다. 그 모양 그대로 옮기고(느린 쪽 걷기 속도 × `pairCarrySpeedMultiplier`) 그대로 내려놓는다. 침대는 조립 완료품 내려놓기·포장대에 올리기·포장품 내려놓기가 2인, 조립대에 올리기는 1인이다. 조립 작업 자체는 1인도 된다 (느림).
- **짝**: 같은 작업대 건너편 사람이 먼저, 그다음 손이 빈 직원. `pairWaitTimeout`까지 아무도 없으면 공정 순서가 앞선 직원을 부른다. **짝이 될 직원이 아예 없을 때(직원 1명)만** 혼자 느리게 든다 (× `soloLargeCarrySpeedMultiplier`).
- 포장대에 올린 두 사람은 이어서 함께 포장한다.
- **트럭 상차** (`handling.loadTruck` 2): 출고 칸에서 둘이 하나씩 들고 도크로 가서 싣고, 같은 둘이 이어서 다음 것을 싣는다. 포장 완료 대차의 침대는 트럭이 와 있으면 먼저 출고 칸으로 끌어간다.

**M1.10R 담당 우선순위 (아래 목록보다 우선).** 상세는 `docs/specs/M1R-logistics.md` 14·15장.
- 아이템 위치는 손(들기)이나 대차(끌기)로만 바뀐다. 순간이동 없음.
- 조립 완료품: 조립 작업자가 들어서 빈 내려놓는 자리로 옮긴다 (`HaulKind.CarryOut`, 들고 걷는 속도 × `carrySpeedMultiplier[size]`). 큰 가구는 조립대 양쪽(작업자 자리 둘)에서 2명이 조립하고, 끝나면 그 상대 위치 그대로 가운데 물건을 함께 든다 (`pairCarrySpeedMultiplier`). 길 찾기는 물건 칸 하나(시작은 조립대 칸) 기준이고, 화면에서 두 사람은 진행 방향에 수직으로 물건 양옆 반 칸에 그린다. 내려놓는 자리 칸까지 가서 같은 모양으로 내려놓는다. 함께 조립한 사람이 없으면 `pairWaitTimeout`까지 짝을 기다리고(`pair_wait`) 그 뒤 혼자 든다. 내려놓는 자리가 다 차 있으면 들지 않고 다음 아이템도 시작하지 않는다 (막힘 `drop_full`, 놓을 자리는 있고 옮길 사람을 기다리면 `await_carry`).
- 포장: 포장 작업자가 내려놓는 자리에서 하나씩 들고 와 포장 → 포장 완료 대차에 쌓는다.
- **M1 비활성**: 아래 "2인 운반"(조립 → 포장대로 직접 들고 가 둘이 포장)은 쓰지 않는다. 조립 완료품이 내려놓는 자리에 바로 놓이던 규칙도 쓰지 않는다.

상세 규칙은 `docs/specs/M1R-logistics.md` 2장. 요약:

- 자재 1유닛 = 가구 1개 = `Item { id, orderId, productId, stepIndex, state, pickupDay, location }`. 상태: `OnPallet` → `OnCart` → `InProcess` → (`OnCart` 또는 `OnDropSpot`) … → 포장 완료 `OnCart` → 출고 영역 → `Loaded`(M1.6).
- 자재는 파렛트로 자재 구역에 내려진다 (파렛트 하나 = `palletCap`개). 지금은 디버그 커맨드가 만든다 (M1.6에서 트럭 하역).
- 스테이션은 작업자 자리에 `Working` 직원이 있을 때만 투입에서 아이템을 꺼낸다. 투입은 투입 대차, 꺼내는 순서는 **픽업일이 빠른 것, 같으면 ID가 작은 것**.
- **포장 투입은 손으로 들어 온다 (M1.5R.5).** 포장대가 비어 있고 들고 오는 사람이 없으면, 포장 담당(또는 돕는 직원)이 내려놓는 자리에서 픽업일이 빠른 조립품 하나를 들고(`Carrying`, 속도 × `carrySpeedMultiplier[size]`) 포장대에 올리고 그 자리에서 포장한다. 포장대 하나에 들어 오기 일은 한 건만. 작업자 자리가 다 차 있으면 옆 빈 칸에서 올려만 주고 끝낸다.
- **2인 운반.** 큰 가구(`size: large`) 조립이 끝났을 때 포장 담당이 없고, 포장대가 비었고 들고 오는 사람이 없고, 조립에 작업 중인 직원이 2명이면 둘이 함께 들고(`PairCarrying`, 느린 쪽 속도 × `pairCarrySpeedMultiplier`) 포장대로 가서 둘이 포장한다(present = 2). ID가 작은 쪽이 리더로 경로를 갖고, 팔로워는 시뮬레이션 위치가 리더와 같다(화면에서 반 칸 옆). 한 명만 있고 짝(조립 담당)이 다른 일 중이면 `pairWaitTimeout`까지 조립대에서 기다린다(막힘 `pair_wait`). 그 뒤나 조건이 안 맞으면 내려놓는 자리에 둔다.
- 들어 오기·2인 운반 일은 포장이 끝날 때(진행 1)까지 이어진다. 포장 중인 시간은 운반 시간 비율에 넣지 않는다.
- 처리가 끝나면 완료 대차(조립은 빈 내려놓는 자리)에 놓는다. 놓을 수 없으면 진행 1에서 기다리고 막힘 사유를 남긴다: `no_output_cart`(완료 자리에 대차 없음), `output_full`(가득·닫힘), `output_closed`(품목이 달라 닫힘), `drop_full`(내려놓는 자리 꽉 참), `pair_wait`(2인 운반 짝 기다림).
- **대차는 한 품목만 싣는다.** 빈 대차에 처음 실린 품목이 그 대차의 품목이다. 가득 차거나, 다음에 실을 아이템의 품목이 다르거나, 자재 적재 대차에 그 품목 파렛트가 떨어지면 대차를 **닫는다**. 닫힌 대차는 더 싣지 않고 적재율과 상관없이 당겨 갈 수 있다. 비면 품목·닫힘이 초기화된다.
- 공정 사이 운반은 직원이 한다 (당겨 오기, M1.5R.3 → 7.3).
- **병목이 눈에 보여야 한다.** 대차 위 적재물(최대 6개 + 개수, 닫히면 개수 색이 바뀜), 파렛트 위 자재, 내려놓는 자리의 조립품이 그대로 보인다.

### 7.2 스테이션 작업 속도

- (M1.5R) present는 `operatorSpots`에 서서 `Working`인 직원 수다. 완료품을 놓을 곳이 없으면 진행 1에서 기다린다 (7.1 막힘 사유).

스테이션은 한 번에 아이템 1개를 처리한다. 매 스텝 진행량:

```
present  = 스테이션 workSpot에 도착해 작업 중인 직원 수 (0이면 진행 없음)
required = 현재 아이템 route step의 requiredWorkers
skill    = 작업 중인 직원 craft 평균 → skillFactorMin + craft/100 * skillFactorRange   (0.6 ~ 1.4)

if present < required: staffFactor = 1 / understaffMultiplier ^ (required - present)
else:                  staffFactor = 1 + overstaffBonusPerWorker * (present - required)

progress += dt * staffFactor * skill / baseTime        (progress가 1이 되면 완료)
```

- 고장 난 스테이션(`hasMachine` 공정만 해당)은 진행하지 않는다.
- 예시: 2인 작업(침대 헤드 엣지 6초)을 craft 50 직원 1명이 하면 6 × 2 / 1.0 = 12초, 2명이면 6초, 3명은 슬롯이 2라 불가.

### 7.3 직원 판단 (`WorkerSystem`, M1.5R)

**M1 침대 공장 (이 절의 다른 규칙보다 우선).**
- **작업은 8·2 변에서만** 한다 (`operatorSides` 안의 작업자 자리). 자재 싣기만 대각선을 허용한다.
- **자재 싣기**: 빈 대차를 끌고 가, 직원이 파렛트와 대차에 **둘 다 닿는** 칸(대각선 포함)에 서서 싣는다. 정해진 적재 자리는 없다. 다른 직원이 잡았거나 대차를 끌고 바로 옆에 선 칸은 피한다.
- **미리 싣기** (`HaulKind.Prestage`): 공정 순서로 찾아도 할 일이 없는 직원은 빈 대차에 자재를 실어 `stageCells`에 세운다 (최대 `prestageMaxCarts`대). 가공은 투입이 비면 이 대차를 먼저 가져다 쓴다.
- **2인 들기 부름**은 쉬는 직원의 다른 일(미리 싣기, 앞 공정 기다리기)보다 먼저다.
- **남는 빈 대차는 저절로 정리하지 않는다.** 쓰고 남으면 근처 빈 바닥에 세워 둔다.
- **대차 옮기기 지시** (`MoveCartOrder(cartId, target)`, 취소 `CancelCartOrder`, `GameState.CartOrders`에 저장): 자기 담당과 공정 순서 일이 없는 직원이 그 대차를 목표 칸으로 옮긴다 (`HaulKind.MoveCart`). 놓을 수 없는 칸(`Logistics.CartTargetIssue`: 막힌 칸·물건 자리·다른 대차·작업 자리·길이 막히는 칸)은 거부한다. 실은 투입·완료 대차는 빌 때까지, 작업 중인 스테이션의 완료 대차는 그 일이 끝날 때까지 기다린다 (바닥에 세워 둔 대차는 실려 있어도 바로). 대차를 잡기 전에 취소하거나 목표를 바꾸면 하던 걸음을 멈춘다.
- **대차 겹침 금지**: 대차 두 대는 한 칸에 있을 수 없다. 끌려가는 대차는 대차 칸·직원 칸·예약한 다음 칸을 차지하고, 다음 칸을 예약해야 들어간다. 기계·물건 칸에도 못 들어간다. 직원도 통과하지 않는다 (아래 "통과 금지").
  - 끌려가는 대차끼리 마주치면 `towWaitSeconds` 기다린 뒤 다른 길을 찾고, 없으면 직원 번호가 큰 쪽이 비켜서서(`towYieldSeconds`까지) 먼저 보낸다.
  - 세워진 대차가 유일한 길을 막으면 (`ClearJob`): 끌던 대차를 제자리에 세우고, 막는 대차를 가까운 빈 칸으로 끌어내고, 지나간 뒤 원래 자리에 되돌려 놓고 하던 일을 이어 간다. 바로 되돌릴 수 없으면 되돌리기 지시(`CartOrder.Auto`)를 남긴다. 치울 빈 칸이 없으면 `clearRetrySeconds`마다 다시 시도하며 기다린다. 손에 물건을 든 직원은 치우지 않는다.
  - 할 일 없이 선 직원은 대차가 들어올 칸에서 비켜 준다.
- 대차를 세울 칸은 직원이 있는 곳에서 걸어갈 수 있는 칸만 고른다.

**M1 침대 공장 3차: 사람답게 움직이기 (위 규칙보다 우선).**
- **대차 이동 계획** (`CartPlanner`): (직원 칸, 대차 칸, 잡은 방향)을 상태로 걸음 수와 잡기 바꿈 비용이 가장 작은 길을 찾는다. 당기기는 대차가 직원이 떠난 칸으로, 밀기는 대차가 앞 칸(옆으로 꺾기 포함)으로 간다. 바꿔 잡기는 `regripSeconds`.
- **맞바꾸기 계획** (`WorkerSystem.PlanSwap`): 빈 대차를 먼저 옆 칸으로 치우는지 × 찬 대차를 잡은 채 밀어 넣기(`slide`)·잠깐 세우기(`temp`)·먼저 가져다 놓기(`direct`) 후보의 총비용(걸음 + 붙이기 + 앞 공정 완료 자리가 비는 시간)이 가장 작은 것. 잠깐이라도 남의 작업 자리에는 세우지 않는다. 남은 순서는 `HaulTask.Plan`에 저장한다.
- **걷기**: 작업 자리·물건 옆 칸·들기 자리는 실제로 걷는 거리로 가장 가까운 곳. 막던 대차가 치워져 더 짧은 길이 생기면 다시 찾는다. 칸 사이에 있을 때 뒤로 물러나지 않는다.
- **운반 시점**: 다음 공정에 일할 사람이 없으면(담당도 없고, 거기서 일하거나 가는 사람도 없음) 앞 공정 작업자는 완료 대차가 찼거나 투입을 다 처리한 뒤 한 번에 옮긴다. 사람이 있으면 당겨 오기 그대로.
- **손으로 나르기** (`HaulKind.HandCarry`): 올 것이 더 없고 1개(`handCarryMax` 이내)면 들고 가서 바로 작업대에 올린다. 그보다 많고 `handCarryMax` × `handCarryTrips` 이내면 여러 번 날라 투입 대차에 싣는데, 대차로 옮기는 시간과 견줘 짧을 때만이다. 나머지는 대차.
- **포장 → 출고**: 출고 칸이 `directCarryMaxTiles` 안이고 비용이 낮으면 손으로 바로(침대는 둘이) 출고 칸에 내려놓는다. 아니면 포장 완료 대차에 쌓는다.
- **트럭 최우선** (`WorkerSystem.Truck`, 아래 "도크 일"의 1순위·보조 규칙을 대신한다): 트럭이 있으면 하역 1명, 상차 1명(`loadTruck` 2면 2명)을 바로 부른다. 순서는 쉬는 직원 → 담당 일을 막 하려던 직원·기다리는 직원 → 대차를 끌던 직원(그 칸에 세우고 감), 같으면 가까운 순. 작업 중인 직원은 지금 물건 하나를 끝내고, 손에 물건을 든 직원은 그것을 내려놓은 뒤 간다.

**M1 침대 공장 5차: 공장 자동화 원칙 (위·아래 규칙보다 우선).** 원칙은 CLAUDE.md "공장 자동화 원칙". 구현은 `WorkerSystem.Pair`. 4차의 2인 팀(`MateId`)·시작 시점 규칙은 없앴다.
- **판단 순서**: 트럭 → 서 있는 작업대의 다 만든 물건 옮기기 → 하던 도움 → 자기 담당 → 다른 공정(높은 순위 주문의 물건이 기다리는 곳부터, 같으면 공정 순서) → 가까운 혼자 들기에 짝 되기 → 대차 옮기기 지시 → 합치기 → 미리 싣기 → 앞 공정 기다리기 → 쉬기. 다른 공정의 담당이 쉰 지 `ownerYieldSeconds`가 안 됐거나 도크 일 중이면 먼저 다른 일을 찾고, 다른 일이 없으면 도크 일 중인 담당의 일은 대신한다.
- **2인 작업**: 조립·포장은 혼자도 시작한다 (0.5배). 빈 작업 자리가 있으면 손이 빈 직원이 합류해 2배가 된다. 정원 2명 — 작업 자리가 둘이고 들기의 짝도 한 명뿐이다.
- **들기**: 같은 작업대 건너편 사람 → 쉬는 직원 순으로 짝이 된다. 아무도 없으면 기다리지 않고 혼자 든다 (`HaulTask.Solo`, `soloLargeCarrySpeedMultiplier`).
- **조립 → 포장**: 포장대가 비었고 바닥에 먼저 할 물건이 없으면 내려놓지 않고 바로 포장대에 올린다.
- **나눠 가기**: 둘이 포장대에 올린 뒤 다음 조립이 남았고 쉬는 셋째가 있으면, 한 명(조립 담당)은 조립을 시작하러 가고 셋째가 포장에 들어간다. 포장을 마친 둘 중 한 명은 혼자 조립하는 사람을 도우러 가고 남은 사람이 혼자 내린다.
- **합치기**: 앞 공정 완료 대차(첫 공정은 파렛트)에 `mergeMaxItems`개 이하가 남았고 다음 공정 투입 대차가 쓰이는 중이면, 일 없는 직원이 손으로 들어 그 투입 대차로 옮긴다.
- **싣기**: 대차에는 `loadCap`까지, 남은 것이 그보다 적으면 남은 전부를 싣는다. 하역이 끝나지 않았으면 기다렸다 싣는다.
- **포장 완료품**: 포장대 옆 대차에 모은다. 대차가 차거나 그 주문 수량이 다 모이면 한 번에 **픽업 트럭에 가장 가까운 빈 출고 칸**으로 옮긴다. 남는 빈 대차가 `keepSpareCarts` 이상이면 대차째 두고, 모자라면 내려 쌓고 빈 대차를 가져온다. 다른 품목이 나오면 대차를 닫아 먼저 치운다.

**M1 침대 공장 5차 2단계: 통과 금지 (위·아래 규칙보다 우선).** 구현은 `WorkerSystem.Space`.
- **한 칸에 하나만**: 한 칸에는 직원 한 명, 대차 하나, 놓인 물건 중 하나만 있다. 걷는 직원은 떠나는 칸과 들어가는 칸을 함께 차지한다. 끄는 대차는 대차 칸·직원 칸·예약한 다음 칸, 둘이 든 물건은 앞사람·물건·뒷사람 세 칸을 차지한다. 예외: 직원과 자기가 끄는 대차의 자리바꿈, 둘이 든 물건이 바닥 물건·내려놓는 자리 위를 지나는 것.
- **들어가기**: 다음 칸이 비어 있을 때만 들어간다. 아니면 서서 기다린다. 길을 찾을 때 서 있는 사람을 피하는 길이 조금 더 긴 정도면 그 길로 간다.
- **마주침**: 쉬는 사람은 바로 비켜 준다. `towWaitSeconds`의 절반을 기다려도 막혀 있으면 돌아가는 길을 찾고, 없으면 급이 낮은 쪽(빈손 → 물건 든 사람 → 대차 → 둘이 든 물건, 같으면 직원 번호가 큰 쪽)이 비켜섰다가 상대가 지나가면(`towYieldSeconds`까지) 가던 곳으로 돌아온다. 비킬 칸에 다른 사람이 있으면 그 사람부터 비킨다. 집기·싣기처럼 시간이 걸리는 손동작 중인 사람은 비키게 하지 않는다.
- **막다른 길**: 안쪽 사람이 나와야 하면 입구에 선 사람이 먼저 물러난다.
- **하역 자리**: 마저 내리기를 기다리며 싣는 직원은 하역 자리를 막지 않는 파렛트 옆에 선다. 그런 칸이 없으면 실은 만큼만 가져간다.
- **넘겨주기**: 손으로 나른 물건을 놓을 투입 대차가 없고 작업 자리도 쉬는 사람이 차지했으면, 바로 작업대에 올려 그 사람이 하게 한다.
- 불변식은 `WorkerSystem.SpaceIssue`가 검사한다. 새 직원은 `FreeTileNear`로 빈 칸에 선다.

**M1 침대 공장 6차: 다음 일 예상 (위·아래 규칙보다 우선).** 구현은 `WorkerSystem.Team`, `WorkerSystem.Formation`.
- **제자리 대기**: 할 일이 없으면 담당 자리로 돌아가지 않고 그 자리에 선다. 대차가 들어올 칸, 물건·대차 자리, 하역·상차 자리면 가까운 빈 칸으로 비킨다. 길을 막으면 통과 금지 규칙대로 비킨다.
- **다음 일 예상**: 담당이나 방금 하던 공정에 `waitForNextSeconds` 안에 물건이 넘어올 예정이면 `nearWorkTiles`보다 먼 일을 잡지 않는다. 공장이 그 시간 이상 멈춰 있으면 기다리지 않는다.
- **도착 예측**: 누가 작업대로 대차·물건을 옮기고 있으면, 거기서 일할 직원이 미리 작업 자리에 가서 기다리다가 도착하는 즉시 시작한다 (`WorkerSystem.Predict`). 담당이 있으면 담당이, 없으면 쉬는 직원 중 가장 가까운 사람이 간다. 옮기는 사람이 담당이면 따로 부르지 않는다 (2인 작업은 남은 한 자리만 부른다). 2인 작업은 2명까지. 도착까지 `waitForNextSeconds`보다 오래 걸리면 도착 전에 끝내고 돌아올 수 있는 일만 하고, 없으면 미리 가 있는다. 곧 묶음이 다 찰 완료 대차도 다음 일 예상에 넣는다.
- **이송 묶음**: 다음 공정으로 옮기는 단위 = min(그 주문이 앞 공정을 아직 거쳐야 할 남은 수량, 대차 한도). 함께 진행하는 주문은 한 주문으로 본다. 완료 대차에 묶음이 다 모이기 전에는 가져가지 않는다 (`Logistics.LotReady`). 앞 공정이 그 주문을 더 만들 수 없으면(자재 없음, 고장, 담당만 일하는 설정에서 담당 없음, 공장이 `waitForNextSeconds` 넘게 멈춤) 모인 만큼 가져간다. 공장에 아직 들어오지 않은 자재는 세지 않는다(내리는 중이면 센다).
- **묶음 섞지 않기**: 순위가 다른 주문은 공정 사이 대차에 함께 싣지 않는다. 다른 주문의 물건이 나오면 앞 대차를 닫는다. 포장이 끝난 완성품 대차와 순위 없는 물건(디버그)은 품목만 같으면 된다.
- **모아 싣기** (`HaulKind.Gather`): 묶음이 가공 라인의 두 완료 대차에 나뉘어 있으면, 빈 투입 대차(없으면 가까운 빈 대차)를 끌고 두 곳을 돌며 `cartLoadSecondsPerUnit`씩 옮겨 싣고 간다.
- **팀 유지**: 조립·포장을 담당하거나 이어서 2개 이상 한 직원은 그 공정 팀이다. 팀이 둘이고 다음 물건이 예정돼 있으면 흩어지지 않고 기다린다. 다른 직원은 그 공정의 작업을 하지 않고 대차(당겨 오기·출고 이동)만 돕는다. 포장 팀이 있으면 조립 팀은 바로 포장대에 올리지 않고 내려놓는다.
- **거리**: 다른 공정을 도울 때 주문 순위가 같으면 걸어갈 거리가 가까운 공정부터 한다.
- **엣지 완료 대차**: 엣지에 더 올 물건이 없고 조립 투입 대차가 쓰이는 중이면, 남은 완료 대차를 조립 투입 대차 옆 빈 칸으로 옮긴다. 두 대차의 물건을 합쳐 한도 이하면 손으로 옮겨 담고 빈 대차를 치운다. 모두 일 없는 직원의 일이다.
- **2인 대열**: 물건 칸이 키패드 5일 때 양옆(8·2)이 기본이고, 막혔거나 걸음이 줄면 한쪽에 나란히(7·9, 1·3, 7·1, 9·3) 또는 길이 방향(4·6)으로 선다. (둘이 걸어갈 걸음) + (들고 갈 걸음, 대열 돌리기 포함)이 가장 작은 대열을 고른다. 가는 길에 두 사람이 물건 둘레로 한 칸씩 돌아 대열을 바꿀 수 있고, 이때 마주 본 모서리(7·3, 9·1)를 거친다. 사람·물건·사람 세 칸을 차지한다 (`HaulTask.Pose/Poses`).
- **바라보는 쪽**: 나란히 가면 둘 다 가는 쪽, 앞뒤로 가면 앞사람은 뒷걸음(가는 쪽의 반대)으로, 뒷사람은 가는 쪽. 대열을 돌릴 때는 물건 쪽.
- **상차**: 트럭에 가장 가까운 출고 칸의 물건부터.

**M1.10R 담당 우선순위 (아래 M1.6R·우선순위 목록보다 우선).** 상세: `docs/specs/M1R-logistics.md` 15장 (공정별 동작은 14장).
- 담당은 "우선순위"다. 물류 담당은 없다 (M1.10R 제거). 담당 값은 스테이션 ID 또는 null.
- a. 자기 담당 공정에 일(투입 대차의 물건, 처리 중 물건, 당겨 올 수 있는 앞 공정 완료품, 첫 공정의 자재 싣기, 포장의 출고 이동)이 있으면 그 일만 한다. 하던 물건은 반드시 끝낸다 (`Worker.CommitItem`).
- b. 자기 담당에 일이 없으면 공정 순서 가공 → 엣지 → 조립 → 포장으로 일이 있는 곳을 찾아 한다 (자재 싣기, 출고 이동 포함). 그 스테이션 담당이 지금 그 일을 할 수 있으면(쉬는 중) 양보한다. 겸업 토글(`SetMultitask`)이 꺼져 있으면 b를 하지 않는다 (테스트용, M1 UI 없음).
- c. 도우러 간 곳에서는 지금 잡은 대차 한 묶음(그 투입 대차가 빌 때까지, 또는 조립·포장 1건)을 끝낼 때까지 돌아오지 않는다 (`Worker.HelpIndex/HelpCartId/HelpItem`). 스테이션이 막혀 할 수 있는 일이 없으면 묶음이 끝난 것으로 본다. 그 뒤 a부터 다시 판단한다.
- d. 담당이 없는 직원은 b만 한다.
- 직원 1명만 있어도 가공 → 엣지 → 조립 → 포장을 혼자 다 해서 출고까지 간다.
- 공정별 동작(자재 싣기, 앞 완료 자리 옆에서 기다렸다 맞바꾸기, 조립 완료품 들기, 포장 들어 오기, 출고 이동)은 M1.9R 그대로 (`docs/specs/M1R-logistics.md` 14장). 남는 빈 대차는 출고 빈 칸에 두고, 자재 적재 자리에는 두지 않는다 (싣는 동안만 쓴다).
- **동선 (M1.10R)**:
  - 대차 끌기: 대차 이웃 칸 중 (현재 위치 → 그 칸) + (그 칸 → 목적지) 거리 합이 가장 짧은 칸에서 잡는다 (`LogisticsWalk.GrabTile`). 잡은 뒤에는 직원이 목적지 쪽으로 걷고 대차는 한 칸 뒤(직원이 지나온 칸)를 따라온다 (`Worker.TrailFrom/TrailTo`). 직원 경로는 목적지를 지나 한 칸 더 가고, 대차가 목적지 칸에 들어가면 놓는다. 놓기 위해 대차 반대편으로 돌아가지 않는다.
  - 물건 집기·내려놓기도 같다: (현재 위치 → 집는 칸) + (집는 칸 → 다음 목적지)가 가장 짧은 이웃 칸.
  - 방향 전환은 제자리에서 돌기만 한다.
- 대차가 서 있는 칸은 걸을 수 없다 (6장 factories.json). 이동 중 매 스텝 경로를 다시 확인하고, 막히면 다시 찾는다.
- **M1 비활성** (코드에서 지움): 겸업 점수(4번), 현장 돕기·운반 돕기 점수, 꼬리 규칙, 물류 담당과 "대신하는 조건", 미리 세워 두기(`prestageMaxItems`), `pullMinLoad`, 물류 담당 권유 알림.

상세: `docs/specs/M1R-logistics.md` 4장. 직원 상태: `Idle`, `Walking`, `Working`, `Hauling`(대차를 끄는 중), `Handling`(붙이기·교환·싣기 중), `Unloading`·`Loading`(M1.6). 판단은 `decisionInterval`(0.5초)마다.

**M1.6R 규칙 (아래 목록보다 먼저, 물류 담당 관련 문구는 M1.10R 이후 무시)**
- **하던 아이템은 끝낸다**: 처리 중인 아이템에 손을 댄 직원(돕는 직원 포함)은 그 아이템이 끝날 때까지 자리를 떠나지 않는다 (`Worker.CommitItem`).
- **일감 있는 담당은 자리를 지킨다**: 담당 공정에 일감(투입 대차의 아이템 또는 처리 중 아이템)이 있으면 운반·겸업을 하지 않는다. 단, 직접 채운 대차의 배달(아래)은 한다.
- **운반 책임 (M1.8R)**:
  - 자재 → 가공: 자재 대차를 실은 사람(물류 담당, 없으면 가공 작업자)이 끝까지 배달한다 (`Cart.FilledBy`, 아래 교체 순서). "채운 사람이 배달"은 이 구간에만 적용한다. 담당이 바뀌면 자기가 실은 대차의 FilledBy를 풀어 누구나 가져갈 수 있게 한다.
  - 가공 → 엣지, 엣지 → 조립: **다음 공정 작업자가 당겨 온다** (아래 당겨 오기). 완료 대차에는 FilledBy를 적지 않는다.
  - 포장 → 출고: 물류 담당 (없으면 공정 직원, 아래 물류 담당).
- **당겨 오기** (`HaulKind.Fetch`, 앞 공정 완료 자리의 찬 대차를 자기 투입으로): 자기 투입 대차가 비거나 `pullMinLoad` 조건이 되면 시작한다.
  - 순서: 빈 투입 대차를 끌고 앞 공정 완료 자리로 감 → 빈 대차를 완료 자리 옆 칸에 세움 → 찬 대차를 뗌 → 세운 빈 대차를 완료 자리에 넣음 → 찬 대차를 끌고 돌아와 투입 자리에 놓고 작업. 앞 공정 완료 자리가 비는 시간은 맞바꾸는 몇 초뿐이다.
  - 찬 대차를 떼는 순간 그 완료 자리는 이 운반이 빈 대차를 돌려놓을 자리로 예약된다 (다른 반납 일이 노리지 않음).
  - 투입 대차가 없으면 찬 대차만 당겨 온다. 완료 자리 옆에 빈 칸이 없으면 빈 대차를 끈 채 기다린다. 찬 대차를 세울 칸이 없으면 찬 대차를 바로 끌고 오고, 세워 둔 빈 대차는 나중에 반납 일이 완료 자리로 넣는다.
  - 누가 당기나: 그 스테이션 담당은 언제나. 물류 담당은 보조로, 다른 할 일이 없고(점수 1) 그 스테이션 담당이 지금 당겨 올 수 없을 때(없음·다른 운반 중·다른 곳을 돕는 중·아이템 처리 중). 다른 생산 직원은 그 스테이션에 담당이 없을 때만.
- **교체 순서** (투입 자리에 빈 대차가 있을 때): 찬 대차를 투입 자리 옆 칸에 세움 → 빈 대차를 반납 자리로 치움 → 찬 대차를 투입 자리에 놓음 → 자기 담당이면 바로 작업.
  - 세울 칸: 투입 자리 4방향 이웃 → 대각선 → 가장 가까운 빈 바닥 칸. 빈 칸이 하나도 없으면 찬 대차를 끈 채 기다린다(`WaitPark`, 정체 사유 `no_free_spot`).
  - 빈 대차 반납 자리: 대차가 필요한 완료 자리 → 찬 대차를 가져온 자리 → 가까운 빈 완료 자리. 다른 교체 운반이 곧 빈 대차를 가져올 자리는 일반 반납 일이 노리지 않는다 (`AwaitingSwapReturn`). 반납 자리가 없으면 투입 자리 근처 바닥에 세운다 (세운 빈 대차는 나중에 반납 일이 가져간다).
- **상호작용은 이웃 칸에서**: 대차 붙이기·싣기·바닥에 내리기·포장할 물건 집기는 대상 칸에 들어가지 않고 이웃한 빈 칸에 서서 한다. 직원은 대상 쪽을 바라본다 (`Worker.FaceX/FaceY`, 화면은 몸의 작은 점).
- **겸업 우선순위**: 도울 곳은 공정 순서(가공 → 엣지 → 조립 → 포장)가 앞선 곳이 먼저, 같은 순위면 일감 수가 많은 곳.
- 물류 담당(M1.7R)과 물류 담당 권유 알림(M1.6R)은 M1.10R에서 없앴다.

**도크 일 (M1.6, 하역·상차를 공정 순서 우선순위에 끼운 방법)**
- 하역은 **첫 공정(가공) 담당**, 상차는 **마지막 공정(포장) 담당**의 1순위 일이다. 이 담당은 판단할 때 돕던 묶음을 마친 바로 뒤, 자기 공정 일(위 a)보다 **먼저** 도크 일을 확인한다 (`TryDockDuty(1순위)`). 하던 아이템(`CommitItem`)과 끄는 중인 대차는 먼저 끝낸다.
- (M1.7R2) 담당이 도크 일 중이면 그 스테이션의 일은 "곧 돌아올 담당"이 있는 것으로 보고 b에서 다른 직원이 멀리서 와서 대신하지 않는다 (하역 직후 가공 담당이 노는 문제).
- 그 밖의 직원은 b(공정 순서로 일 찾기)까지 했는데 할 일이 없을 때만 도크 일을 맡는다 (`TryDockDuty(보조)`). 이때도 공정 순서(가공 → 엣지 → 조립 → 포장 담당 순, 담당 없는 직원은 마지막)로 먼저 판단한 직원이 맡는다. 1순위 담당이 있고 그 사람이 지금 운반 일을 잡고 있지 않으면 보조는 맡지 않는다 (1순위가 곧 온다).
- 트럭 하나에 직원 한 명. 도크 일은 운반 일(`HaulTask` `Unload`·`TruckLoad`)이라 우선순위 0(하던 운반 끝내기)이 적용된다. 걸어가는 중에는 놓을 수 있다.
- **하역**: `materialIn.workSpots[0]`에 서서(상태 `Unloading`) `unloadSecondsPerUnit`마다 1개를 파렛트로 옮긴다. 같은 주문의 덜 찬 파렛트 → 빈 파렛트 자리에 새 파렛트. 자리가 없으면 멈추고 트럭은 기다린다.
- **상차**: 손으로 최대 `loadCarryMax`개를 든다. 그 주문의 완성품을 출고 바닥 더미 → 출고 칸에 세운 포장품 대차(예약 안 된 것) → 포장 완료 대차 중 가장 가까운 곳에서 집고(1개 `loadSecondsPerUnit`×0.5), 들고 `dockOut.workSpots[0]`로 걸어가(걷기 × `carrySpeedMultiplier.small`, 상태 `Loading`) 1개씩 싣는다(×0.5). 더 실을 것이 있으면 반복한다. 순간 이동은 없다.

우선순위:
0. **하던 운반 끝내기**: 운반 일(`Worker.Task`)을 잡고 있으면 끝날 때까지 다시 판단하지 않는다. 담당이 바뀌면 대차를 끌기 전인 일만 놓는다 (끄는 중이면 끝까지 옮긴다).
1. **도크 일** (M1.6).
2. **담당 스테이션 작업**: 일감이 있고 빈 작업자 자리가 있으면 그 자리로 가서 일한다. 자리가 없으면 돕던 직원의 자리를 넘겨받는다.
3. **담당 공급**: 일감이 없으면(처리 중인 아이템이 없거나 완료품을 놓을 곳을 기다림) 당겨 오기 → (첫 공정이면) 자재 싣기, 자재 적재 자리에 대차가 없으면 빈 대차 가져다 놓기 → 자기 완료 자리가 대차 없어 막혔으면 빈 대차 반납 → 완성품 대차면 출고 이동. 물류 담당이 있으면 자재·출고 일은 위 "대신하는 조건"일 때만. 물류 담당은 위 점수 순서.
4. **겸업** (`SetMultitask` true, 담당 일감 없음): 4a 운반 돕기 — 점수가 가장 높은 열린 운반 일 (출고 이동·포장 막힘 40, 빈 대차 반납 35, 당겨 오기·놀고 있음 30 + 서 있는 작업자 × 5, 출고 이동 25, 미리 당겨 오기 20, 포장대로 들어 옮기기 15, 자재 싣기 10, 대차째 둔 것 정리 5; 같으면 가까운 것). 4b 현장 돕기 — 일감 ≥ `helpThreshold`인 스테이션 중 `queue × (present < required ? 2 : 1)`가 가장 높은 곳. **일감이 helpThreshold 미만이어도 그 공정으로 더 올 아이템이 없으면(꼬리) 돕는다.** 담당 일감이 `returnThreshold` 이상이면 복귀한다.
5. 담당이 없는 직원은 4번만 한다.
6. 할 일이 없으면 담당 자리에서 대기한다.

운반 일 (`HaulTask`, 잡힌 것만 직원에 저장, 대차·목표 자리 예약):
- **당겨 오기**: 투입 대차가 비었거나 없는 스테이션에, 다음 공정이 그 공정인 완료 대차(또는 자재 적재 대차)가 닫혔거나 적재율 ≥ `pullMinLoad`이거나 앞 공정이 쉬는 중이면. 빈 투입 대차가 있으면 교환(붙이기 → 앞 완료 자리로 끌고 감 → 교환 → 끌고 와서 둠), 없으면 빈손으로 가서 끌어온다. **쉬는 중** = 그 공정을 아직 거쳐야 하는 같은 품목 아이템이 공장에 없다 (자재 적재 자리는 그 품목 파렛트가 없다).
- **자재 투입(디버그)**: `palletCap`개씩 파렛트로 빈 파렛트 자리에 내린다. 자리가 모자라면 남는 수량은 버리고 `MaterialOverflow` 이벤트(로그 경고)를 낸다.
- **자재 싣기**: 자재 적재 자리 대차에 파렛트 자재를 `cartLoadSecondsPerUnit`마다 하나씩 (픽업일 빠른 것 먼저, 한 품목). 그 품목 파렛트가 떨어지고 다른 품목만 남으면 대차를 닫는다.
- **출고 이동 (M1.5R.6)**: 완성품 완료 대차를 출고 영역 빈 칸으로 끌고 가서 바닥 더미로 하나씩(`floorStackSecondsPerUnit`) 내린다. 더미 자리는 같은 품목의 덜 찬 더미(그 칸에 대차 없음) → 빈 칸 순, 더미 하나는 한 품목 최대 `floorStackCap`개. 다 내리면 빈 대차를 원래 완료 자리로 끌고 돌아간다(차 있으면 대체 자리). 바닥 자리가 모자라 다 못 내리면 남은 것은 대차째 그 칸에 둔다.
- **출고 칸이 다 차 있을 때**: 빈 칸이 없어도 출고 칸에 세워 둔 빈 대차가 있으면 맞바꾼다 (빈 대차를 먼저 끌고 와 완료 자리에 두고 찬 대차를 그 칸으로). 정체 사유 `outbound_full`은 빈 칸도 맞바꿀 빈 대차도 없을 때.
- **출고 칸**: 칸 하나에 바닥 더미 하나 또는 대차 하나. 더미가 있는 칸은 대차를 놓을 수 없다.
- **대차째 둔 것 정리**: 출고 칸에 세워 둔 포장품 대차가 있고 바닥에 내릴 자리가 생기면 그 칸에서 바닥 더미로 옮긴다(끌지 않음). 다 옮기면 대차는 빈 대차로 남아 반납 후보가 된다.
- 바닥 더미의 포장품(`OnFloor`)은 끝난 아이템으로 친다 (정체 판정). 화면: 출고 칸에 상자 최대 10개(2열 × 5단) + 개수, 가득 찬 더미는 개수 색이 바뀐다.
- **빈 대차 반납**: 대차가 없어 막힌 완료 자리 → 그 밖의 대차 없는 완료 자리(아래 공정부터) → 모든 완료 자리에 대차가 있으면 출고 빈 칸 (M1.10R: 자재 적재 자리에는 두지 않는다). 빈 대차는 출고 영역 → 당길 게 없는 투입 자리 → 파렛트가 없을 때 자재 적재 자리에서 가까운 것.
- 대차를 끄는 동안 속도 = 걷기 속도 × `haulSpeedMultiplier`. 붙이기·교환은 `cartAttachSeconds`, 놓기는 즉시.
- **교착 방지**: 도착했는데 예약한 대차가 없거나 목표 자리가 막혔으면 대체 자리(빈 대차: 대차 없는 완료 자리 → 출고 빈 칸 → 대차 없는 투입 자리, 찬 대차: 다음 공정 투입 자리 → 출고 빈 칸 → 원래 자리)에 둔다. 없으면 끈 채 기다리며 판단 주기마다 다시 찾는다.
- **정체 경고**: 마지막 진행(공정 진행, 아이템 이동, 대차 붙이기·떼기) 뒤 `stallWarnSeconds` 동안 진행이 없고 끝나지 않은 아이템이 있으면 `StallWarning(reason)`을 한 번 낸다 (`outbound_full`, `no_empty_cart`, `no_free_spot`, `unknown`). 진행이 생기면 초기화.
- **운반 시간 비율** = 직원별 `HaulSeconds / TotalSeconds` (운반 일을 잡고 있던 시간). 세이브에 누적, 디버그 오버레이에 표시.

이동: 그리드 A* (4방향, 대각선 없음). 속도(타일/초) = `walkSpeedBase + stamina/100 * walkSpeedPerStamina`.

구현 세부:
- **일감 수** = 투입(대차 또는 내려놓는 자리)의 아이템 + 처리 중. 완료품을 놓을 곳이 없어 막힌 스테이션은 0 (할 수 있는 일이 없다).
- **현장 돕기 꼬리 규칙**: 일감이 `helpThreshold` 미만이고 더 올 아이템이 있으면 돕지 않는다. 단, 앞 공정 완료 대차에 당겨 올 것이 기다리면(투입을 비워야 당겨 온다) 그 수도 일감에 더한다. 그러지 않으면 투입에 남은 1개 때문에 당겨 오기가 막힌다.
- **present**(겸업 점수용) = 그 스테이션에 자리를 잡은 직원 수(가는 중 포함). **required** = 처리 중 또는 다음 처리할 아이템의 `requiredWorkers`.
- 작업자 자리 하나에는 직원 한 명만 자리를 잡는다. 담당자가 돌아왔는데 자리가 없으면 돕던 직원의 자리를 넘겨받고, 그 직원은 바로 다시 판단한다.
- 작업 속도의 present(7.2)는 자리에 도착해 `Working`인 직원만 센다. 운반 중인 직원은 세지 않는다.

### 7.4 주문 제안과 주문

- 제안 생성: 매일 확률 `1 / meanDaysBetweenOffers`. 거래처를 무작위로 고르고 `products` 가중치로 품목을 고른다. 수량과 납기는 범위 안에서, 단가 = `subcontractFee` 범위 안 무작위 × `feeMultiplier` (10 단위 반올림).
- 열린 제안이 `maxOpenOffers`면 만들지 않는다. 제안은 `offerExpireDays` 뒤 사라진다.
- 진행 중 주문이 `maxActiveOrders`면 수락할 수 없다 (UI 버튼 비활성 + 이유 표시).
- **순위·묶기 (침대 공장 5차, `OrderPriority`)**: `GameState.OrderQueue`는 순위 순서의 묶음 목록이다. 기본은 픽업일 순 자동 정렬이고, 유저가 주문 패널에서 순위를 올리고 내리거나 같은 품목 주문을 "함께 진행"으로 묶을 수 있다 (다른 품목은 안 됨). 모든 공정은 순위가 높은 주문의 물건부터 처리한다: 순위 → (묶음 안에서) 수량이 적은 주문 → 픽업일 → ID. 대차는 한 품목만 싣지만 다른 주문 물건이 섞일 수 있다.
- 주문 = `Order { id, clientId, productId, qty, unitFee, acceptedDay, pickupDay, delivered, state }`.

### 7.5 트럭

- **자재 트럭**: 수락 `materialTruckDelayDays`일 뒤 시작 시각에 (첫 제안은 `firstOffer.materialDelayDays`, 0이면 바로) `materialIn` 앞에 도착한다. 직원이 하역(7.3 도크 일)을 끝내면 떠난다. 도크마다 트럭은 한 대씩이고, 먼저 예약된 트럭이 먼저 댄다.
- **픽업 트럭 (침대 공장 5차)**: 그 주문의 남은 수량이 **모두 출고 영역에 있을 때만** 온다. 일부만 싣지 않고, 다 실을 때까지 떠나지 않는다. 픽업일이 지나도 다 모일 때까지 오지 않고(`retryTruckEveryDays`마다 다시 본다) 지연 패널티는 계속 붙는다. 픽업일 + `pickupWaitDays`까지 다 싣지 못하면 `Late`. 여러 트럭이 올 수 있으면 순위가 높은 주문의 트럭이 먼저 댄다.
- **일찍 가져가기 (M1.7R)**: 진행 주문의 완성품이 남은 수량만큼 모두 출고 영역(바닥 더미, 출고 칸에 세운 대차)에 모이면 "납품 준비 완료"(`Order.ReadyDay`, 이벤트 `OrderReady`, 토스트·주문 패널 표시)가 되고, 픽업일 전이라도 **다음 날 시작에** 픽업 트럭이 온다 (예약된 픽업 트럭의 도착일을 당긴다). 상차가 끝나면 바로 입금하고 지연은 0이다. 다음 날이 이미 픽업일이면 그대로 픽업일에 온다.
- 동시 진행 주문은 `maxActiveOrders` 3 유지 (4건은 2단계 공장 해금 보상, GDD 메모).
- 지연 일수 = `Late`가 되기 전에 다 실으면 0, `Late`였으면 max(1, 다 실은 날 − 픽업일).
- 실린 아이템은 주문이 끝날 때 공장에서 지운다.
- 주문이 끝나면 대금 = `unitFee * qty * (1 - min(maxPenalty, penaltyPerDay * lateDays))`. 입금은 마지막 상차 때 한다.

### 7.6 돈

- 시작 자금 `startCash`.
- 월말 정산: 월급 합계 + 임대료(`rentPerMonth[factory]`) 지출. `MonthReport { revenue, salaries, rent, repairs, severance, profit, cashEnd }`를 이벤트로 보낸다.
  - (M1.7) 매출은 그 달 입금 합계. 수리비·퇴직금은 낼 때 현금에서 빠지고 정산 표에는 합계만 적는다 (M1.8·M1.9). 이익 = 매출 − 월급 − 임대료 − 수리비 − 퇴직금 (M2: − 자재비). 월 경계(다음 달 첫 스텝)에서 처리하고 보고서의 달은 지난달이다. 보고서는 `GameState.Reports`에 쌓인다.
- 정산 팝업에는 경리 실장의 한 줄 코멘트를 띄운다. 이익률 구간(`money.clerkMarginBands`)별 `loss`·`thin`·`ok`·`great` × `clerkVariants`개 (`clerk.month.loss.1` 등).
- (M1.7) 팝업이 떠 있는 동안 일시정지(배속 0)하고, 확인하면 원래 배속으로 돌아간다.
- 현금이 음수로 월말을 맞은 달이 `bankruptcyMonths` 연속이면 `GameOverWarning`. M1에서는 경고만 하고 게임은 계속된다.

### 7.7 고장

- 매일 시작 시 `hasMachine` 스테이션마다 `dailyChancePerMachine` 확률로 고장.
- 고장: 진행 멈춤, 연기 이펙트, 토스트. **수리 기사는 자동으로 부른다** (M1 플레이테스트 피드백, `CallRepair` 커맨드·버튼 없음): 고장 순간 `repairCost` 자동 지출 → `techArrivalDays` 뒤 수리 기사 도착(원으로 표시) → `repairDays` 뒤 복구.
- (M1.8 구현) `BreakdownSystem`(Money 다음): `StationState.Broken·RepairCalled·TechArriveDay·RepairDoneDay`. 고장 난 스테이션은 일감 0(`WorkCount`)이라 담당은 하던 아이템도 놓고 다른 일(규칙 b)을 한다. 처리 중 아이템은 그대로 멈췄다가 고치면 이어서 한다. 공급(당겨 오기·자재 싣기)은 계속된다. 고장 중에는 정체 경고를 세지 않는다.
- 수리비는 고장 때 현금에서 바로 빠지고 그 달 정산의 수리비(`MonthRepairs`)로 적힌다 (`BreakdownSystem.Break`가 `RepairCalled` 이벤트도 보낸다).
- 화면: 기계 위 깜빡이는 회색 원(`fx_smoke`), 그 위 "기사 오는 중 · n일" → 기사(주황 원 `char_tech`)가 작업자 자리에 서고 "수리 중 n%". 토스트: 고장(수리비 함께)·수리 완료.
- 디버그·캡처용 `DebugBreakStationCommand`(개발 빌드만).

### 7.8 고용

- 매월 초 지원자 `candidatesPerMonth`명 생성 (능력치 `statMin`~`statMax`, 이름은 이름 풀에서).
- 고용 시 즉시 합류. 직원 수가 `workerCap`이면 고용 불가.
- 해고 시 퇴직금 = 월급 × `severanceMonths`.
- **월급 일할 계산** (M1 플레이테스트 피드백): 월급 × (그 달 일한 날 / 28). 일한 날 = 정산일(또는 해고일) − max(그 달 첫날, `Worker.HiredDay`). 해고한 직원 몫은 해고할 때 바로 내고(`MonthSalaryPaid`) 정산 월급에 더한다 (`MoneySystem.ProratedSalary`).
- 새 게임 시작 시 `startWorkers`명을 무작위로 만들어 `startAssignments` 순서(가공·엣지·조립·포장)로 배치한다 (M1.10R: 1~4명 자유. M1.7R: 새 게임 2명 가공·조립, 테스트 시나리오 4명).
- 첫 달 지원자 중 1명은 stamina ≥ `firstMonthStaminaMin` (`WorkerOps.CreateCandidates`, 고용 화면은 M1.9).
- (M1.9 구현) `GameState.Candidates`: 새 게임에서 첫 달 지원자를 만들고, `HiringSystem`(Money 다음)이 매월 1일에 새로 뽑는다 (지난달 지원자는 떠난다, 이벤트 `CandidatesArrived`).
- `HireCandidateCommand(index, name)`: 이름이 맞을 때만 (늦게 온 클릭 거르기). 새 직원은 담당 없음으로 자재 하역 자리에 선다 → 플레이어가 클릭해서 담당을 정한다. 월급은 일할 계산 (위).
- `FireWorkerCommand(workerId)`: 퇴직금(월급 × `severanceMonths`, 반올림)과 그 달 일한 날만큼의 월급을 바로 내고 `MonthSeverance`에 적는다. 해고된 직원(`Worker.Fired`)은 새 일을 잡지 않고, 하던 운반을 끝까지 한 뒤(일이 없어지면) 공장에서 빠진다. 해고되지 않은 직원이 1명이면 해고할 수 없다.
- 화면: HUD "직원" 버튼 → 오른쪽 직원 패널 (주문 패널과 번갈아 열림). 위 "우리 직원 n/cap명"(이름·담당·월급, 능력치, 해고 버튼에 퇴직금), 아래 "이번 달 지원자"(이름·월급, 능력치, 고용 버튼. 가득 차면 끄고 이유 표시). 토스트: 입사·해고·새 지원자.

### 7.9 세이브

- `SaveFile { version, savedAtGameDay, rngState, state: GameState }`를 JSON으로 `Application.persistentDataPath/saves/`에 저장한다.
- 자동 저장: 매월 1일. 수동 저장 슬롯 3개. 로드 시 `version`이 현재보다 낮으면 "호환되지 않는 세이브"로 보이고 불러오지 않는다 (출시 전이라 변환 코드는 두지 않는다. M2R부터 version 3, 14.6).
- (M1.10 구현) Core `SaveCodec`(Newtonsoft, `ObjectCreationHandling.Replace`): `Serialize(state)`, `Deserialize(json, out error)`(깨진 파일·더 새 버전은 null), `Fingerprint(state)`(결정론 비교용). 시스템 안에 따로 들고 있는 상태는 없다(경로 캐시뿐)라 `GameState`만 저장하면 이어서 똑같이 돈다.
- Unity `SaveService`: `saves/auto.json`, `saves/slot1~3.json`. 배치 모드(테스트·캡처)는 `saves_batch/`. 임시 파일에 쓰고 바꿔치기. 자동 저장은 월말 정산(`MonthSettled`) 직후, 캡처 시나리오는 안 함.
- 불러오기: `Boot.LoadGame(file)` → 씬을 다시 읽고 새 Boot가 그 상태로 시작한다 (뷰를 전부 코드로 만들므로). 배속은 기본 배속으로 (저장 창이 일시정지한 상태를 가져오지 않게).
- 화면: HUD "저장" 버튼 → 가운데 창 (떠 있는 동안 일시정지). 자동 저장(불러오기만) + 슬롯 1~3(여기에 저장·불러오기), 슬롯마다 회사명·날짜·현금·직원 수. 불러오기는 한 번 더 눌러 확인.

## 8. 뷰 (M1)

| 대상 | 플레이스홀더 표현 | ID 예시 |
| --- | --- | --- |
| 바닥 | 회색 마름모 타일, 체크무늬 2톤 | `tile_floor` |
| 스테이션 | 공정별 색 아이소 블록 + 공정명 라벨(블록 윗면 위). 기계 공정 32px, 작업대(조립·포장) 18px 높이 | `station_cut` |
| 대차 자리 | 바닥 칸 안쪽 회청색 마름모 표시 | `tile_cart_spot` |
| 파렛트 자리 | 바닥 칸 나무색 마름모 표시 | `tile_pallet` |
| 내려놓는 자리 | 바닥 칸 밝은 테두리 마름모 | `tile_drop` |
| 출고 영역 | 바닥 칸 초록 반투명 + "출고" 라벨(영역 앞쪽 가장자리 바깥. "자재" 라벨은 자재 구역 바깥 x− 쪽) | `tile_outbound` |
| 대차 | 작은 회청색 아이소 블록(36px) + 적재물 상자 최대 6개 + 개수 (맨 위 상자 1px 위, 닫히면 주황 글자) | `obj_cart` |
| 파렛트 | 나무색 납작 블록(44px) + 자재 상자 최대 8개 + 개수 | `obj_pallet` |
| 아이템 | 작은 사각형, 단계별 색: 자재 베이지, 가공 연한 나무색, 엣지 테두리 있는 나무색, 조립 갈색, 포장 골판지색 | `item_{productId}_{stage}` |
| 직원 | 원. 상태별 색: 작업 초록, 이동 파랑, 운반(끄는 중·붙이기·싣기) 하늘색, 대기 진한 회색(채운 원), 겸업 주황 | `char_worker` |
| 끌리는 대차 | 직원이 지나온 칸을 한 칸 뒤에서 따라오는 대차와 적재물 (M1.10R) | `obj_cart` |
| 2인 운반 | 두 사람을 진행 방향에 수직으로 물건 칸 양옆 반 칸에, 상자는 가운데 (M1.10R 프로토타입, 정확한 모양은 아트 단계) | `char_worker` |
| 트럭 | 긴 사각형 (자재 트럭 흰색, 픽업 트럭 남색) | `truck_material`, `truck_pickup` |
| 고장 | 스테이션 위 회색 원 깜빡임 | `fx_smoke` |
| 느낌표·숫자 | TMP 텍스트, 위로 떠오르며 사라짐 | — |

- 직원 머리 위에 처리 완료 시 작은 "+1"이 뜬다 (공정 진행이 눈에 보이게).
- 스테이션 위에 진행 바 (0~1).
- **디버그 오버레이 (F1, 개발 빌드·에디터)**: 왼쪽 아래. 운반 시간 비율(평균·직원별), 스테이션 막힘 사유, 정체 경고("정체 n초: 사유"). 정체 경고는 로그에도 `Debug.LogWarning`으로 남긴다.
- 클릭: 직원 클릭 → 선택. 선택 상태에서 스테이션 클릭 → `AssignWorker`.

## 9. UI (M1)

| 화면 | 내용 |
| --- | --- |
| 새 게임 | 회사명 입력 (기본값 있음), 시작 |
| 상단 HUD | 회사명, 날짜, 현금, 배속 버튼(일시정지/1/2/4), 줌 버튼 |
| 시작 카메라 | 맵 중심에서 `StartHudOffsetPx`(16 월드 픽셀)만큼 맵을 아래로 내려 맨 위 파렛트 개수 라벨이 HUD에 가리지 않게 한다 |
| 오른쪽 패널 탭 | 주문(제안 목록 + 진행 주문, 수락·거절), 직원(목록·지원자·고용·해고), 공장(스테이션 상태, 수리 호출, 겸업 토글) |
| 주문 패널 (M1.6 구현) | HUD 현금 옆 "주문" 버튼으로 연다. 제안: 거래처·품목·수량, 단가·합계·납기·마감까지 남은 일, 수락·거절. 한도가 차면 수락을 끄고 "진행 주문이 가득 찼습니다 (최대 n건)". 진행 주문: 납품 수/수량, 픽업까지 남은 일·대금, 늦음은 빨간 글자, 끝난 주문은 7일 동안 입금액과 지연 일수를 보여 준다. **(5차)** 진행 주문은 순위 순서로 보이고 주문마다 순위 올리기·내리기·함께 진행(같은 품목이 있을 때)·묶음 풀기 버튼, 유저가 바꿨으면 "픽업일 순으로 되돌리기". 겸업 토글은 UI에 두지 않는다 (테스트용) |
| 트럭 (M1.6 구현) | 도크 바깥 칸에 1×2 상자(자재 흰색, 픽업 남색)로 0.6초 동안 들어오고, 라벨 "자재 n"(남은 수) · "상차 a/b" |
| 직원 카드 | 이름, 능력치 4개 막대, 월급, 담당, 상태 |
| 토스트 | 화면 왼쪽 아래, 최대 4개, 4초 |
| 월말 정산 팝업 | 수입·지출 표, 경리 실장 한 줄, 확인 버튼 (팝업 동안 일시정지) |
| 디버그 오버레이 (F1, 개발 빌드) | 스테이션별 대기 수·가동률·하루 처리량, 직원 상태 목록, 16배속, 돈 추가, 제안 즉시 생성 |

(M1.11 구현) 왼쪽 아래. 첫 줄에 키 안내: F1 닫기 · F2 돈 +`debugCashAmount` (`DebugAddCashCommand`) · F3 제안 즉시 (`DebugSpawnOfferCommand`, `maxOpenOffers`까지) · F9 16배속 · F10 샘플 주문. 스테이션 줄: 대기(투입 대차 수) · 어제 가동률(작업이 진행된 시간 / 하루) · 어제 처리량 · 오늘 처리량 · 고장, 막혔으면 아래에 사유. 직원 줄: 이름(담당) · 상태 · 운반 일 종류 · 운반 시간 비율. 정체 경고. 하루 통계는 `StationState.DayBusySeconds·DayDone → LastDayUtilization·LastDayDone`(ProductionSystem이 하루 시작에 넘긴다, 세이브에 포함). 모든 디버그 커맨드는 `AllowDebug`(개발 빌드·에디터)일 때만 효과가 있다.

## 10. 현지화 (M1)

- 테이블 `UI`(화면 문구)와 `Game`(품목·공정·거래처·코멘트). 키는 이 문서와 데이터 파일에 나온 것을 모두 등록한다.
- `Loc.Get(key, args)` 래퍼를 둔다. 키가 없으면 `#key#`를 보여 주고 경고 로그를 남긴다.
- M1은 ko만 채운다. 나머지 언어(en, ja, zh-Hans, zh-Hant, es)는 로케일만 만들어 둔다.
- **문자열 원본은 `Assets/_Project/Localization/Source/{locale}.json`** (`{ "UI": {키: 값}, "Game": {키: 값} }`). `SofaSoGood/Sync Localization` 메뉴(또는 ProjectSetup, 빌드)가 String Table 에셋에 동기화한다. ko 원본에 없는 키는 테이블에서 지운다. 테이블 에셋을 직접 고치지 않는다.
- 데이터 오류 문구도 키다: `DataError.Code`가 `data.error.*` 키이고 `{0}` 파일, `{1}` 위치, `{2}` 상세를 인자로 받는다.
- `LocalizationKeyTests`가 데이터의 `nameKey`·`currencySymbolKey`·`DataErrorCodes`가 ko 원본에 있는지 검사한다.
- 도트 폰트가 들어오기 전까지 UI는 OS 한글 폰트(맑은 고딕 등)를 `FontAsset.CreateFontAsset`으로 만들어 쓴다 (임시).

## 11. 테스트 (M1에서 필수)

| 테스트 | 확인 내용 |
| --- | --- |
| `CalendarTests` | 일·주·월·년 경계, 28일 = 1개월 |
| `StationSpeedTests` | 7.2 공식: 인원 부족 2배, 초과 보너스, 고장 시 정지 |
| `LogisticsFlowTests` | (M1.5R) 자재 파렛트 10개 → 모든 공정 → 출고 영역 10개 (대차로), 아이템·대차 보존, 같은 시드 같은 결과 |
| `CartTests` | (M1.5R) 한 품목 적재, 품목 변경·가득 시 닫힘과 막힘 사유, 투입 픽업일 우선, 내려놓는 자리, 디버그 자재 파렛트 |
| `HaulTests` | (M1.5R) 교환·빈손 당겨 오기와 걸린 시간, 끄는 속도, pullMinLoad와 쉬는 중, 예약 중복 없음, 자재 싣기, 출고 이동(바닥에 내리고 빈 대차 복귀)·빈 대차 반납 |
| `LogisticsSoakTests` | (M1.5R.8) 시작 직원 + 조립 1명, 주마다 디버그 주문 2개월 + 비우기, 하루 한 번 출고 완성품을 실어 감(트럭 대신): 매 스텝 아이템 보존, 정체 경고 0, 모두 출하, 같은 시드 같은 결과. 운반 시간 비율 측정 출력 |
| `ShippingAssignTests` | (M1.5R.7, M1.7R) logistics 배치와 대기 자리, 끌기 전 운반 일 놓기, 물류 담당이 출고 이동·자재 싣기·배달, 바쁠 때 생산 직원이 대신, 미리 세워 두기, 없으면 포장 작업자, 옛 값 warehouse 무시 |
| `OutboundTests` | (M1.5R.6) 같은 품목 덜 찬 더미 먼저, `floorStackCap`·품목 섞지 않음, 내리는 시간, 바닥 가득 → 대차째 두기와 빈 대차 반납, 자리 생기면 정리 |
| `PairWorkTests` | (침대 공장 5차) 혼자 조립 → 합류, 정원 2명, 2배, 담당 선호, 합치기, 바로 포장대로, 3명 흐름, 2~6명 12주 |
| `SpaceTests` | (침대 공장 5차 2단계) 한 칸에 하나만: 좁은 통로 마주침(2명·4명), 쉬는 사람 비키기, 막다른 길, 대차와 1인, 2인 들기와 1인, 6명 두 달, 제안·트럭까지 실제 게임 석 달. 매 스텝 불변식 |
| `LotTests` | (침대 공장 6차 뒤) 주문 크기대로 묶음 이동(4·20개), 자재 부족·고장이면 모인 만큼, 주문별로 나눠 싣기, 도착 예측(가공·조립에 미리 가서 기다리기) |
| `AnticipationTests` | (침대 공장 6차) 조립 2·포장 2 역할 유지, 제자리 대기, 다음 일 예상, 가까운 일 먼저, 엣지 대차 옮기기·합치기, 앞쪽부터 상차, 2인 대열·뒷걸음 |
| `OrderPriorityTests` | (침대 공장 5차) 4개 먼저·8개 먼저·묶기, 자동 정렬, 섞인 대차, 트럭에 가까운 출고 칸 |
| `AssemblyDropTests`, `PairCarryTests` | (M1.5R.5) 조립 → 내려놓는 자리, 포장 들어 오기, 2인 운반 조건·속도·짝 기다림 |
| `MaterialTests` | (M1.5R.4) 파렛트 단위·넘침 경고, 싣는 시간, 픽업일 우선, 일부만 찬 대차 당겨 가기, 자재 적재 자리 빈 대차 |
| `DeadlockTests` | (M1.5R) 교착 방지 세 경우, 자재 적재 자리 반납 제한, 정체 경고 한 번·초기화 |
| `WorkerDecisionTests` | 도크 우선, 담당 우선, 겸업 임계값·꼬리 돕기·막힌 스테이션 떠나기와 복귀 |
| `TruckOrderTests` | 정시 완료 대금, 지연 패널티, 재방문 |
| `EconomyTests` | 월말 정산 금액, 퇴직금 |
| `DeterminismTests` | 같은 시드로 3개월 시뮬레이션 → GameState 해시 동일 |
| `DataValidatorTests` | 잘못된 참조를 잡아냄 |
| `SaveLoadTests` | 저장 → 로드 → 1개월 진행 결과가 저장 안 한 쪽과 같음 |
| PlayMode `SmokeTest` | Boot 씬 로드 → 16배속으로 2개월 → 예외 없음 |

## 12. 마일스톤

각 작업은 1~2 세션 크기다. 작업이 끝날 때마다 PROGRESS.md를 갱신한다.

### M0 — 프로젝트 기반

| 작업 | 수용 기준 |
| --- | --- |
| M0.1 패키지·폴더·asmdef | 4장 구조, Core asmdef가 UnityEngine 미참조, 컴파일 성공 |
| M0.2 `ProjectSetup` 에디터 메뉴 | URP 2D 파이프라인 에셋 생성·지정, Transparency Sort Axis, Input System 활성화를 메뉴 한 번으로 처리 |
| M0.3 Boot 씬과 루프 | Boot 오브젝트 하나, 고정 스텝 루프, 배속 동작 |
| M0.4 카메라와 아이소 그리드 | 640×360 정수 배율, 10×7 바닥 타일 플레이스홀더 표시, 줌 2단계, 마우스 휠·드래그 이동 |
| M0.5 데이터 로딩·검증 | 6장 JSON 로드, 검증 실패 시 에러 화면 |
| M0.6 CLI 스크립트 | 13장의 명령 4종이 `.sh`·`.ps1` 모두 동작. `capture factory_idle`이 PNG를 만들고 Claude Code가 그 파일을 열어 확인할 수 있음 |

### M1 — 생산 프로토타입 (1차 프로토타입)

목표: 박스·원 그래픽만으로 "직원을 바꾸니 빨라진다", "병목이 보인다", "납기 긴장감"을 확인한다.

| 작업 | 수용 기준 |
| --- | --- |
| M1.1 시계·달력 | 5장, `CalendarTests` 통과, HUD 날짜 표시 |
| M1.2 공장·스테이션 모델과 뷰 | factories.json대로 배치 표시, 걷기 맵 생성 |
| M1.3 아이템 흐름 | 7.1, `FlowTests`·`PriorityTests` 통과, 버퍼 쌓임 표시 |
| M1.4 작업 속도 | 7.2, `StationSpeedTests` 통과, 진행 바 표시 |
| M1.5 직원 판단·이동 | 7.3, `WorkerDecisionTests` 통과, 클릭으로 배치 |
| M1.5R 물류 개편 | `docs/specs/M1R-logistics.md` 10장 (R.1~R.8). 직원이 대차로 옮기고 출고 대기 영역에 둔다 |
| M1.6 제안·주문·트럭 | 7.4·7.5, `TruckOrderTests` 통과, 주문 패널 |
| M1.7 돈·정산 | 7.6, `EconomyTests` 통과, 정산 팝업 |
| M1.8 고장 | 7.7, 수리 흐름 동작 |
| M1.9 고용·해고 | 7.8, 직원 패널 |
| M1.10 세이브 | 7.9, `SaveLoadTests` 통과 |
| M1.11 디버그 오버레이 | 9장 항목 표시 |
| M1.12 마감 | `DeterminismTests`, PlayMode `SmokeTest` 통과. 사용자 플레이테스트용 빌드 |

### M2 — 자사 모델과 재고 (선제조 후주문)

범위 (M2R, 플레이테스트 뒤 개편): 처음부터 자사 모델(기본형 침대) 하나로 가구점에 도매 판매. 주 단위 주문·주 단위 납기, 주문 완료 수로 모델 해금, 자재 자동 구매(현금 하한), 모델별 기본 보유량, 출고 칸과 재고 칸을 합친 완성품 구역, 순위·완성 우선 일 고르기와 팀 공정, 가장 가까운 빈 대차로 자재 싣기. 하청 제안은 꺼 둔다(M4 이후 "대기업 하청"). 상세: 14장, `docs/specs/M2.md`, GDD "주문·판매 시스템".

### M3 — 가구 개발

범위: 품목×스타일×소재 3축, 1단계는 외주 스튜디오만(진행률만 표시), 개발 단계(기획 → 도면 → 시제품 → 촬영·카탈로그 선택), 시제품이 실제 라인을 타고 지나감, 포인트 4종(디자인·품질·실용성·독창성), 출시 시 전문가 4인 평가 + 경리 실장 해설, 시장 기대치(연차별 상승), 조합 궁합 공개와 조합 노트, 원가(자재비 + 공정비)와 출고가(원가 × 평가 배율), 모델 숙련도. 직원 도전 이벤트. 상세: GDD "가구 개발".

### M4 — 영업·거래처·시장

1차 구현 (2026-12-12, M3보다 먼저, `docs/specs/M4.md`): 관계 단계, 달로 열리는 가구점 6곳, 동시 주문 상한, 거래처 탭, 경리 실장 코멘트·고용 권유, 수요 곡선 측정. 아래 원래 범위 중 나머지는 PROGRESS "아이디어".

원래 범위: 이름 있는 소매점(성향·관계도), 대기업 계약(대량·정기), 영업 담당 배치, 브랜드 고객층 5종, 고객 후기, 광고 3종, 가상 경쟁 브랜드 3~5곳, 주간 판매 차트.

### M5 — 공장 성장과 현장

범위: 공장 2·3단계(레이아웃 데이터 추가), 이전 조건과 비용, 사무실·개발팀, 도장·곡면 설비(추가 공정 경로), 칠집 외주와 색상 자재, 촬영 스튜디오, 현장 이슈 확장(불량, 자재 지연·가격 변동, 납기 임박 야근), 몰입 모드, 교육·레벨업·숙련 포인트, 연봉 협상, 능력치 `sense`·`sales` 효과.

### M6 — 연간 흐름과 엔딩

범위: 홀수 해 트렌드 발표회(유행 스타일 2년, 신규 품목 해금), 짝수 해 가구 어워드(7개 상), 4단계 전문화(대형 하청 공장, 오프라인 소매 매장)와 루트별 중간 목표, 20년차 종합 점수, 로컬 랭킹.

### M7 — 출시 준비

범위: 도트 아트 교체(ART_SPEC), 사운드·효과음(작업음, 몰입 모드), 6개 언어 번역, 경리 실장 튜토리얼, 옵션(해상도·음량·언어), Steamworks(업적, 리더보드, 클라우드 세이브), macOS 빌드 확인.

### M8 — 밸런스·QA·출시

범위: 20년 플레이 페이스 검증(단계별 목표 2/4/6/8년), 경제 곡선 조정, 버그 수정, 스토어 페이지 자료.

---

## 13. Unity CLI 연동

Claude Code는 MCP 없이 배치 모드로 Unity를 다룬다. 공통 인자: `"$UNITY_EDITOR" -batchmode -projectPath . -logFile Logs/<명령>.log`.

| 스크립트 | 하는 일 | 핵심 인자 |
| --- | --- | --- |
| `compile` | 프로젝트를 열어 스크립트 컴파일만 하고 종료 | `-quit -nographics`, 로그에서 `error CS` 줄 추출 |
| `test` | EditMode 또는 PlayMode 테스트 | `-runTests -testPlatform EditMode` 또는 `PlayMode`, `-testResults TestResults/<p>.xml` |
| `capture` | 시나리오를 실행하고 화면을 PNG로 저장 | `-executeMethod SofaSoGood.Editor.CliEntry.Capture -scenario <id> -seconds <n> -resolution 1920x1080` (`-nographics` 쓰지 않음) |
| `build` | 플레이어 빌드 | `-quit -executeMethod SofaSoGood.Editor.BuildScript.Build -target win` 또는 `mac` |
| (설정) | 프로젝트 설정 맞추기 (M0.2) | `-quit -executeMethod SofaSoGood.Editor.ProjectSetup.Run` (에디터 메뉴 `SofaSoGood/Project Setup`과 같음) |

### 캡처 동작 (`CliEntry.Capture`)

1. 플레이 모드로 Boot 씬을 실행하고 시나리오를 적용한다. 시나리오는 시드, 시작 상태(직원 수, 진행 주문, 자금), 배속, 열어 둘 UI 패널을 정한다.
2. 지정한 게임 시간(초)이 지나면 그 프레임을 1920×1080으로 렌더해 `Captures/<scenario>_<n>.png`로 저장한다. `-shots 3`이면 같은 간격으로 3장.
3. 실행 중 Error·Exception 로그가 있으면 종료 코드 1, 없으면 0으로 끝난다.
4. 같은 시점의 요약(스테이션별 대기 수, 직원 상태, 현금)을 `Captures/<scenario>_state.json`에 남겨 그림과 숫자를 같이 볼 수 있게 한다.

- 게임 시간: 캡처 중에는 `Time.captureDeltaTime = 1/30`으로 프레임 시간을 고정하고 Boot도 이 값으로 진행한다. 실행 속도와 무관하게 같은 시나리오·초 → 같은 tick이 나온다 (예: 10초 = 200 tick).
- 출력: 월드는 카메라를 RenderTexture로 렌더(`RenderPipeline.StandardRequest`), UI는 PanelSettings.targetTexture(투명 배경)로 그린 뒤 합성한다.
- 구조: `CliEntry.Capture`(에디터)가 Boot 씬을 플레이 모드로 열고, 런타임 `CaptureRunner`가 명령줄 인자를 읽어 촬영 후 종료한다. 빌드된 플레이어도 같은 인자(`-scenario ...`)로 캡처할 수 있다 (출력은 실행 파일 옆 `Captures/`). 에디터 쪽 감시자가 `seconds + 180`초 안에 끝나지 않으면 종료 코드 2로 끝낸다.
- 스크립트 인자: `capture <시나리오> [초] [-Shots n] [-Resolution WxH]`, `build win|mac [-Release]` (기본은 Development 빌드).
- M0 시나리오: `factory_idle`, `factory_zoomout`(축소 줌), `data_error`(데이터를 일부러 깨뜨려 오류 화면 확인).

M1 기본 시나리오: `factory_idle`(시작 직후), `factory_busy`(주문 3개 진행 중, 디버그 오버레이), `bottleneck_edge`(엣지에 1명만 배치), `logistics_flow`(M1.5R: 시작 직원 + 조립 1명, 주문 3개, 4배속, 시작·중간·막힘 3장 — 시나리오의 `ShotSeconds`가 찍을 시각을 정한다), `ui_orders`, `ui_workers`, `settlement`(월말 팝업).

M2R 시나리오 (`OwnModelScenarios.cs`): `orders_simple`, `model_panel_simple`, `finished_zone`, `nearest_cart_unload`, `priority_finish_first`, `group_together`, `team_cycle_real`.

---

## 14. 자사 모델과 도매 (M2R)

설계와 이유는 `docs/specs/M2.md`. 여기는 구현 기준이다. Core `RetailSystem`(해금·가구점 주문·자재 구매·배정·신선도)과 `Stock`(재고 계산·기본 보유량 채우기)이 맡고, 시스템 순서는 Clock → Offer(꺼짐) → **Retail** → Truck → Money → … 이다.

### 14.1 `models.json`

| 필드 | 뜻 |
| --- | --- |
| `models[].id` · `nameKey` | 모델 ID(곧 제품 ID)와 이름 키 |
| `models[].baseProduct` · `times` | 복사할 기준 제품과 덮어쓸 공정 시간(초). 공정 순서·크기·적재 규칙은 기준 제품과 같다 |
| `models[].materialCost` · `price` | 1개 자재비 · 기본 출고가. 실제 출고가 = `price` × 신선도 × 가구점 `priceMultiplier` (10 단위 반올림) |
| `models[].unlockOrders` | 가구점 주문을 이만큼 완료하면 열린다 (0 = 처음부터). 열리면 빈 라인업 슬롯에 자동 출시 |
| `models[].color` | 표시 색 `"#RRGGBB"` (M2R2, 필수). 상자 플레이스홀더의 띠와 UI 색 칩 |
| `lineupSlots` | 공장별 라인업 슬롯 수 |
| `freshness` | `monthlyDecay`(판매 중 달마다 줄어듦), `min`(바닥), `monthlyRest`(쉬는 동안 달마다 회복) |
| `stock` | `baseStockDefault`(새 모델의 기본 보유량), `maxPerModel`(기본 보유량 상한), `materialDelayDays`(자재 트럭 지연), `cashReserve`(자재를 살 때 남겨 둘 현금) |

### 14.2 `retailers.json`

| 필드 | 뜻 |
| --- | --- |
| `retailers[].models` | 고르는 모델과 가중치. 판매 중인 것 중에서만 고른다 |
| `intervalWeeks` · `qty` · `leadWeeks` | 주문 간격(주) · 수량 · 납기(주)의 [최소, 최대]. 주문은 주 시작에 오고, 픽업 트럭은 `leadWeeks` 뒤 주 시작에 온다 |
| `priceMultiplier` · `unlockOrders` · `unlockMonth` | 출고가 배율 · 거래가 열리는 주문 완료 수 · 거래가 열리는 달 (M4, 1 = 1년차 1월, 해를 넘어도 이어서 센다. 둘 다 넘어야 열린다) |
| `rules` | 관계도: `relationStart`, `onTime`, `late`, `cancel`, `cancelAfterDays`, `pauseBelow`·`pauseDays`·`pauseReturn` |
| `rules.stages[]` | 관계 단계 (M4): `min`(이 관계도부터, 첫 단계는 0, 오름차순), `nameKey`, `interval`(주문 간격 배율), `qtyBonus`(수량 더하기) |
| `rules.maxOpen` | 가구점 하나의 동시 진행 주문 수 (M4). 차면 새 주문을 다음 주로 미룬다 |
| `rules.hireHint.backlogPerWorker` | 경리 실장 고용 권유 (M4, 한 번): 진행 주문의 남은 수량 합 ≥ 직원 수 × 이 값이거나 늦은 주문이 있으면 |

`offers.json`의 `enabled`가 `false`면 하청 제안이 생기지 않는다 (M2R 기본값. 테스트 데이터는 M1 테스트를 위해 켠다).

### 14.3 주문·자재·완성품 구역

- 가구점 주문 = `OrderKind.Retail`. 주 시작에 `Retailer.NextOrderWeek`가 된 가구점이 주문을 낸다. 늦어도 대금은 그대로고 관계도만 깎인다. 납기 + `cancelAfterDays`가 지나면 취소되고, 그 주문에 배정된 완성품은 재고가 된다.
- 자재 구매: 하루 시작과 주문이 올 때 모델마다 부족 = (열린 주문의 남은 수량 + 기본 보유량) − (공장 안의 그 모델 + 오는 자재). `cashReserve`를 남기고 살 수 있는 만큼 사고(`MaterialsBought`), 못 사면 `MaterialsNoCash`. 자재 트럭은 `materialDelayDays`일 뒤. 산 자재는 순위가 높은 주문의 몫부터 붙고 나머지는 기본 보유량 채우기(`OrderKind.Restock`, 모델마다 하나)의 몫이다.
- M2R2 같은 모델 한곳에: 가공 전 자재는 주문을 가리지 않고 모델별로 한 대차·파렛트에 섞는다 (`ProductionOps.SameLot`). 같은 자재 트럭이 함께 와 있으면 하역 전에 하나로 합치고(`Stock.MergeMaterialTrucks`) 주문별 몫을 `Truck.Shares`에 남긴다. 내릴 때 몫 순서로 주문이 붙는다 (`Stock.TakeFromTruck`). 완성품은 칸마다 한 모델, 출구에 가까운 칸부터(`Logistics.StackSpotFor`), 칸 한도는 `loadCap.packed.floor`. 포장 완료 대차는 구역에서 더미로 내린다.
- 완성품 구역 = 공장의 `outbound.cells` (재고 칸 `stockCells`는 없앴다). 완성품이 구역에 놓이면(`Item.Landed`) 그 모델의 아직 다 모이지 않은 주문 중 순위가 가장 높은 주문에 배정된다 (같은 묶음 안에서는 납기가 빠른 쪽). 없으면 재고(`OrderId == 0`). 새 주문은 재고부터 배정받는다. 트럭은 구역에서 싣는다 (7.5).

### 14.4 우선순위와 일 고르기

- `OrderQueue`: 가구점마다 한 묶음(M2R2: 같은 가구점의 새 주문은 그 묶음에 들어가고, 새 가구점 묶음은 납기 자리)과 맨 아래의 기본 보유량 채우기. 흩어진 같은 가구점 주문은 `Refresh`가 높은 순위 묶음으로 모은다. `MoveOrderCommand`·`GroupOrdersCommand`는 채우기 주문을 옮기거나 묶지 않는다. 자동 정렬 버튼은 없다.
- 직원 판단(`WorkerSystem.HelpOrder`): 공정마다 기다리는 물건의 가장 높은 주문 순위(묶음은 하나, 순위 밖 물건은 그 다음)를 구하고, 키 = (순위, 공정 역순: 포장 → 조립 → 엣지 → 가공, 담당 여부, 거리)로 정렬한다. 담당 공정보다 키가 앞선 공정의 일을 먼저 한다. 도우러 간 대차 한 묶음은 더 앞선 일이 생기면 그만두되, 조립·포장 1건은 끝낸다.
- 팀 공정(`Reserved`): 담당이 2명 이상인 2인 작업대는 그 담당들만 작업하고 2인 들기의 짝이 된다. 다른 직원은 그 작업대의 대차 공급만 돕는다.

### 14.5 현장 규칙

- 자재 싣기(`FindPrestage`): 직원에게 가장 가까운 빈 대차(대기 칸·바닥에 세운 것·완성품 구역)에 싣고 빈 대기 칸에 세운다. 세울 대기 칸이 없으면 대기 칸의 대차만 쓴다. 가공 투입 대차를 끌고 가 싣는 일(`FindRestock`)은 그런 빈 대차가 하나도 없을 때만 한다 (`HasSpareEmptyCart`). 실은 대차는 가공 투입이 비면 교체해 넣는다 (`FindStagedSwap`).
- 손으로 합친 뒤 치울 자리가 없어 남은 빈 대차는 `GameState.StrayCarts`에 남기고, 일 없는 직원이 나중에 치운다. 플레이어가 옮겨 둔 대차는 건드리지 않는다.
- 구역에 내릴 칸 옆에 설 길이 없으면 남은 것은 대차째 목표 칸에 둔다.
- M2 첫 설계에서 더한 멈춤 풀기는 그대로: 마주 선 두 팀은 한 팀이 든 채 물러난다 (`TryRetreat`·`ResumeLift`). 세운 대차로 길이 막히면 다시 잡는다 (`ReroutePair`). `rescueSeconds` 동안 멈추면 빈손으로 기다리는 일을 놓는다.

### 14.6 세이브 v4

`SaveCodec.CurrentVersion` = 4 (M2R2·M4). `MinVersion` = 3: M2R 세이브는 `MigrateFrom3`이 가구점 실적(`Revenue`·`Done`·`OnTime`·최근 주문·`LastDoneDay`)을 남은 주문 기록으로 채운다. 2 이하는 `IncompatibleError`로 거절하고, 세이브 패널은 "호환되지 않는 세이브"로 보인다 (`Assets/Tests/EditMode/Fixtures/save_v1.json`).

### 14.7 UI

- 주문 패널(`OrdersPanel`, M2R2): 가구점마다 한 줄. 진행 주문이 있는 가구점은 순위 순서로 위에: 모델(색 칩), 모인 수/수량 합, 가장 빠른 납기, 상태. 버튼은 순위 올리기·내리기. 진행 주문이 없으면 "최근 납품 완료"(1주 안)·"대기"로 맨 아래.
- 모델 패널(`ModelsPanel`): 모델마다 이름·출고가, 재고/기본 보유량, 보유량 −/+(`SetBaseStockCommand`). 잠긴 모델은 해금 조건(주문 완료 수). 아래에 가구점(관계도·최근 주문·잠김 조건).
- 모델 해금·가구점 열림은 경리 실장 팝업(`NoticePopup`), 자재 현금 부족은 토스트.
- 거래처 탭(`RetailersPanel`, M4): 가구점마다 이름, 관계 단계·막대, 매출·끝낸 주문·납기 지킴률, 최근 주문(색 칩), 주문 경향, 경리 실장 최근 코멘트(`RetailerState.CommentKey`). 잠긴 가구점은 여는 조건. 모델 패널에서는 가구점 정보를 뺐다.
- 관계 단계가 오르거나(`RetailerStageUp`) 납기를 놓치면(`RetailerMissedDue`) 경리 실장 토스트, 고용 권유(`HireAdvised`)는 소식 팝업.
