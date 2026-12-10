# PROGRESS

Claude Code는 세션을 시작할 때 이 파일을 가장 먼저 읽고, 작업을 마칠 때마다 갱신한다.

## 현재 위치

- 마일스톤: **M1 — 생산 프로토타입**, **M1.10R 담당 우선순위·물류 담당 제거·동선·2인 운반 모양** 구현·테스트 완료 → 보고 후 멈춤 (지시: M1.6·M1.7은 사용자가 빌드 확인 후 지시)
- 다음 작업: **M1.6 제안·주문·트럭 → M1.7 돈·정산** (2026-12-10 지시 받음, 아직 시작 안 함). M1.10R 답변 반영 완료: 혼자 드는 큰 가구 속도 `soloLargeCarrySpeedMultiplier` 0.4, ART_SPEC에 2인 운반 후 물러나기 메모, 겸업 토글은 테스트용으로만 유지.
- M1.6 메모: `offers.json`에 `firstOfferOnDay`가 아직 없다 (SPEC 7.4에 추가 필요). 하역은 가공 담당 1순위 → 공정 순서, 상차는 포장 담당 1순위 → 공정 순서, 상차도 대차·손으로 옮기는 모습. M1.7은 1/2/3/4명 경제 표 + 4명 3개월 월별 표, "4명 매출 = 지출 × 1.15~1.25", 1~2명 시작 시 3개월 현금 버팀 확인.
- 마지막 갱신: 2026-12-10

## 체크리스트

### M0 — 프로젝트 기반
- [x] M0.1 패키지·폴더·asmdef
- [x] M0.2 ProjectSetup 에디터 메뉴
- [x] M0.3 Boot 씬과 루프
- [x] M0.4 카메라와 아이소 그리드
- [x] M0.5 데이터 로딩·검증
- [x] M0.6 테스트 스크립트

### M1 — 생산 프로토타입
- [x] M1.1 시계·달력
- [x] M1.2 공장·스테이션 모델과 뷰
- [x] M1.3 아이템 흐름
- [x] M1.4 작업 속도
- [x] M1.5 직원 판단·이동
- [x] M1.5R 물류 개편 — 직원이 대차로 옮김, 출고 대기 영역
  - [x] M1.5R.1 레이아웃·데이터 (그리드 12×8로 확대)
  - [x] M1.5R.2 대차 모델과 생산 연결
  - [x] M1.5R.3 운반 일과 당겨 오기 (+ 자재 싣기, 출고 영역에 대차째 두기·빈 대차 반납, F1 오버레이)
  - [x] M1.5R.4 자재 구역 (MaterialTests, 파렛트 넘침 경고, 가공 작업자가 자재 적재 자리에 빈 대차 가져다 놓기)
  - [x] M1.5R.5 조립 → 포장, 2인 운반 (AssemblyDropTests, PairCarryTests, `assembly_pair` 캡처)
  - [x] M1.5R.6 출고 대기 영역 (OutboundTests, `outbound_full` 캡처)
  - [x] M1.5R.7 재고·출하 담당 UI (ShippingAssignTests, `ui_shipping` 캡처)
  - [x] M1.5R.8 마감 (LogisticsSoakTests, 운반 비율 판단 → 시작 직원 4명, 빈 대차와 맞바꾸는 출고 이동, Windows 빌드)
- [x] M1.6R 플레이 피드백 반영 (대차 크기, 채운 사람이 배달·교체 순서, 이웃 칸 상호작용, 작업 우선순위, 하루 10초·경제 재조정, 출하 담당 권유 알림)
- [~] M1.7R 물류 담당·레이아웃 (구현·테스트 완료, 측정 목표 미달 — 아래 "M1.7R 측정")
- [~] M1.8R 공정 사이 당겨 오기 (구현·테스트 완료, 측정 목표 일부 미달 — 아래 "M1.8R 측정", 3번 시험 포함)
- [x] M1.9R 역할 고정 동작 (겸업·돕기·대신하기 M1 비활성, 대차 칸 막힘, 조립 완료품 손으로 옮기기, S1~S3 시나리오 테스트·캡처)
- [ ] M1.6 제안·주문·트럭
- [ ] M1.7 돈·정산
- [ ] M1.8 고장
- [ ] M1.9 고용·해고
- [ ] M1.10 세이브
- [ ] M1.11 디버그 오버레이
- [ ] M1.12 마감 (결정론·스모크 테스트, 플레이테스트 빌드)

### M2 ~ M8
- [ ] M2 자사 모델과 재고 — 시작 전 `docs/specs/M2.md` 작성
- [ ] M3 가구 개발
- [ ] M4 영업·거래처·시장
- [ ] M5 공장 성장과 현장
- [ ] M6 연간 흐름과 엔딩
- [ ] M7 출시 준비
- [ ] M8 밸런스·QA·출시

## 작업 기록

| 날짜 | 작업 | 결과 | 메모 |
| --- | --- | --- | --- |
| 2026-12-08 | 저장소 정리 | .gitignore, 초기 파일 커밋·푸시 | |
| 2026-12-08 | M0.1 패키지·폴더·asmdef | Localization 1.5.14, Newtonsoft 3.2.2 추가. SPEC 4장 폴더, asmdef 5개 (Core는 `noEngineReferences: true`) | Localization이 Addressables를 끌고 온다 (`Assets/AddressableAssetsData`) |
| 2026-12-08 | M0.2 ProjectSetup | 메뉴 `SofaSoGood/Project Setup` / `-executeMethod ...ProjectSetup.Run`. URP 2D 에셋을 `_Project/Settings`로 옮겨 지정(Graphics + 모든 Quality), 정렬 Custom Axis (0,1,0)(Graphics와 Renderer2D 둘 다), Input System만 활성, 템플릿 씬 삭제, Boot 씬·빌드 목록, Localization 설정·로케일 6개·테이블 UI/Game | 다시 실행해도 결과가 같다 |
| 2026-12-08 | M0.3 Boot 씬과 루프 | Boot 오브젝트 하나. `FixedStepRunner`(고정 스텝, 프레임당 64 상한), `Simulation`(커맨드 큐·이벤트 큐), `SetSpeedCommand`. 키: Space 일시정지 토글, 0~3 배속, F9 디버그 16배속 | 배속 UI 버튼은 M1 HUD |
| 2026-12-08 | M0.4 카메라·아이소 그리드 | Pixel Perfect Camera, 기본 배율 floor(h/360), 축소 1단계, 휠 줌, 드래그 이동(4px 임계), 그리드 범위 제한. 10×7 체크 바닥 | `capture factory_idle`(3배), `factory_zoomout`(2배) 확인 |
| 2026-12-08 | M0.5 데이터 로딩·검증 | 6장 JSON 9개 + `names_ko.json`. `DataLoader`(모르는 필드도 오류), `DataValidator`(중복 ID, 참조, 범위, 그리드 밖, 칸 겹침, workSpot, 인원 감당 스테이션). 실패 시 UI Toolkit 오류 화면 | `capture data_error` 확인 |
| 2026-12-08 | M0.6 CLI 스크립트 | `compile`·`test`·`capture`·`build`의 `.sh`·`.ps1` 모두 실행 확인. 공통 로그 요약은 `_common.*` | EditMode 60개 통과, PlayMode 스모크 통과, Windows 빌드 성공, 빌드된 플레이어로도 캡처 확인 |
| 2026-12-09 | M1.1 시계·달력 | Calendar(1년차 1월 1주 1일 시작, 28일=1달), ClockSystem(경계 플래그 + DayStarted), HUD(회사명·날짜·현금·배속·줌, UXML/USS). CalendarTests 7개 통과 | 현금 표시: ui.currency.amount = 임시 기호 ◎ + 숫자. icon_coin 아트가 생기면 기호 대신 아이콘 |
| 2026-12-09 | M1.2 공장·스테이션 모델과 뷰 | StationState·Item 모델, GridMap(스테이션·창고·자재 더미 칸 막음)·A*(4방향, 결정론), 아이소 블록 플레이스홀더, UI Toolkit 월드 라벨. GridMapTests 6개 통과 | 자재 더미 칸도 걷기 불가로 둠 (바뀐 결정 참고) |
| 2026-12-09 | M1.3 아이템 흐름 | ProductionSystem(자재 더미 → 공정 → 창고, handoffSeconds 미끄러짐, 버퍼 용량, 픽업일 우선), ItemStackView(스택 최대 8개 + 개수, 이동 중 아이템). FlowTests 7개·PriorityTests 2개 통과 | 주문·트럭 전이라 DebugAddMaterialCommand(F10, factory_busy 시나리오)로 자재를 넣는다. processes.json에 doneStage 추가 |
| 2026-12-09 | M1.4 작업 속도 | SPEC 7.2 속도식(staffFactor × skill, 고장 시 정지) ProductionSystem.SpeedFactor, 스테이션 진행 바(22×3px, 작업자 없음 회색·고장 빨강). StationSpeedTests 11개 통과 | 기계 없는 공정(조립·포장)은 Broken 무시 |
| 2026-12-09 | M1.5 직원 판단·이동 | WorkerSystem(0.5초 판단: 담당 → 겸업 지원 → 대기, A* 이동), AssignWorker·SetMultitask 커맨드, 시작 직원 3명, WorkerView(상태별 색, 보간, 선택 고리·이름, +1), 클릭 배치. WorkerDecisionTests 17개 통과 | 도크 일(우선순위 1)은 M1.6에서 |
| 2026-12-09 | M1.1~M1.5 플레이테스트 | 사용자 확인: 색 구분, 병목 체감, 겸업, 클릭 배치, 배속 모두 괜찮음 | 방향 전환: 자동 넘기기 폐지, 직원이 대차로 운반 (M1.5R) |
| 2026-12-09 | M1.5R 명세 | `docs/specs/M1R-logistics.md` 작성, GDD 생산 시스템에 물류·출고 대기 영역 반영. 구현 안 함 | 사용자 검토 대기. M1.6은 M1.5R 뒤 |
| 2026-12-09 | M1.5R.1~2 | 새 레이아웃(대차·파렛트·내려놓는 자리·출고 영역), 대차 한 품목 적재·닫기, 스테이션 막힘 사유, CargoView. EditMode 121개 통과 | 운반(R.3) 전이라 공정 사이로 물건이 움직이지 않음. 스키마 변경으로 R.1·R.2를 한 커밋으로 묶음 |
| 2026-12-09 | M1.5R.3 | 운반 일(당겨 오기 교환·빈손, 자재 싣기, 출고 이동, 빈 대차 반납), 예약, 단계 실행기, 교착 방지·정체 경고, 운반 시간 비율, F1 오버레이, `logistics_flow` 캡처. EditMode 148개·PlayMode 스모크 통과 | 운반 시간 비율(협탁 10~12개 흐름 테스트): 시작 직원 13%, +조립 10%. 캡처 시나리오(주문 3개, 4배속) 중간 17%, 막힘 시점 14%. 목표 20~25%보다 낮음 → R.8 밸런스에서 판단 |
| 2026-12-09 | 화면 수정 | 개수 라벨을 맨 위 상자 1px 위로(고정 높이 버그), 공정 라벨 블록 윗면, 영역 라벨 바깥 가장자리, 대기 직원 진한 회색 | 전후: `Captures/before_logistics_flow_*.png` → `after_logistics_flow_*.png` |
| 2026-12-09 | M1.5R.4 | MaterialTests 7개, `MaterialOverflow` 경고, 가공 작업자의 자재 적재 자리 빈 대차 가져다 놓기 | 겸업이 꺼져 있으면 자재 적재 자리에 대차가 돌아오지 않던 문제 |
| 2026-12-09 | M1.5R.5 | 포장 들어 오기(Carry), 2인 운반(PairCarry, 짝 기다림 `pair_wait`), 들고 걷는 상자·2인 표시, 꼬리 규칙에 앞 공정 대기분 포함 | 들어 오기 때문에 시작 직원 10개 흐름에서 조립 투입 1개가 남아 당겨 오기가 막히던 것을 꼬리 규칙 보완으로 해결 |
| 2026-12-09 | M1.5R.6 | 바닥 더미(FloorStack)·내리기·대차째 두기·빈 대차 복귀·정리(Tidy), 출고 칸 더미 표시, 시나리오 Setup을 뷰 생성 전으로 옮김 | 자재 라벨을 벽 따라 앞쪽으로 (자재 대차 개수와 겹침) |
| 2026-12-09 | M1.5R.7 | 출하 담당 초상·직원 목록 팝업(ShippingPanel), 시나리오 ViewSetup을 UI 생성 뒤로, 시작 카메라를 HUD 높이만큼 내림 | 초상 가로를 48px 고정 대신 최소 48px ("비어 있음"이 넘침) |
| 2026-12-09 | M1.5R.8 | LogisticsSoakTests(아이템 보존 매 스텝, 정체 0, 모두 출하, 결정론), 운반 비율 측정 → 시작 직원 4명·단가 +60, 출고 이동 빈 대차 맞바꾸기, Windows 빌드 | 테스트 EditMode 181 / PlayMode 1 통과 |
| 2026-12-09 | M1.6R 플레이 피드백 반영 | 대차 4/2, 채운 사람 배달·교체 순서, 이웃 칸 상호작용·바라보기, 일감 있으면 자리 지킴·공정 순서 돕기, 하루 10초·경제 재조정(SPEC 5.1), 출하 권유 알림·토스트, 첫 달 stamina 60 지원자 | EditMode 198 · PlayMode 1 통과, `logistics_flow` 캡처 |
| 2026-12-10 | M1.7R 물류 담당·레이아웃 | 물류 담당(일·대신 조건·미리 세워 두기), 조립 내려놓는 자리 이동, 알림 문구 변경 | EditMode 203 통과. 측정 목표 미달로 멈춤 |
| 2026-12-10 | M1.8R 공정 사이 당겨 오기 | `HaulKind.Fetch`(빈 투입 대차를 끌고 가 앞 공정 완료 자리 옆에서 맞바꿈), 물류 담당 보조, 채운 사람 배달은 자재 구간만, 지나간 막힘 표시 정리, 선택 `outputCart2` | EditMode 209/209, PlayMode 1/1. 4명/3명 1.27배 충족, 4+물류/4명 1.17배 미달 |
| 2026-12-10 | M1.9R 역할 고정 | `fixedRoles`(역할만 함, 돕기 없음), 가공 `Restock`(자기 빈 대차로 자재 싣기), 엣지·조립 `FetchWait`(앞 완료 옆에서 기다렸다 `pullMinItems`개면 밀어 넣어 맞바꿈), 조립 `CarryOut`(손으로 내려놓는 자리, 큰 가구 2명), 서 있는 대차 칸 막힘(`GridMap` 대차 층, 이동 중 경로 재확인), 엣지 기계 한 칸 왼쪽·자재 적재 대차 제거, `RoleScenarioTests` S1~S3 + 불변식, 캡처 `role_s1~3` | EditMode 188 통과, PlayMode 스모크 통과. 지운 테스트 27개·이름 바꿔 다시 쓴 것 4개 (아래 "M1.9R 지운 테스트") |
| 2026-12-10 | M1.10R 담당 우선순위 | 물류 담당 제거(데이터·UI·Loc·테스트), `fixedRoles` 제거, `DecidePriority`(a 자기 담당 → b 공정 순서로 돕기 → c 한 묶음 끝까지 → d 담당 없음은 b만), cartCap 8/8/4·packed 8/6/4, 잡는 칸 `GrabTile`·대차 한 칸 뒤 따라오기(`TrailFrom/To`)·목적지 지나 놓기, 조립 작업자 자리 양쪽 [8,5]·[8,7]·2인 운반 가운데 출발·수직 양옆 그리기, 남는 빈 대차는 출고 칸(자재 적재 자리 금지), 들고 오는 물건도 일감, S4·S5a·S5b·S6 + 불변식 2개, 캡처 `role_s3/s4/s5` | EditMode 184/184, PlayMode 스모크 통과. 지운 테스트 아래 "M1.10R 지운 테스트" |

## 바뀐 결정

(SPEC과 다르게 구현한 것, 그 이유)

- **config.json 키 3개 추가**: `maxStepsPerFrame`(64), `defaultSpeedIndex`(1), `debugSpeed`(16). 매직 넘버를 없애려고. SPEC 5·6장 갱신함.
- **디버그 배속은 인덱스 `speeds.length`**: `SetSpeed`가 인덱스를 받으므로 16배속도 인덱스로 표현. 디버그 빌드·에디터에서만 허용.
- **일시정지 중 커맨드 처리**: 스텝이 0회인 프레임에는 `ApplyCommands()`로 커맨드만 처리한다. 그렇지 않으면 일시정지 해제 커맨드가 영원히 처리되지 않는다. SPEC 3장 갱신.
- **캡처 시간은 고정 프레임 시간**: 배치 모드 시작 프레임이 1~2초씩 걸려 실제 시간 기준이면 결과가 매번 달랐다. `Time.captureDeltaTime = 1/30`과 `Time.deltaTime`을 써서 같은 초 → 같은 tick. SPEC 13장 갱신.
- **문자열 원본 파일**: String Table 에셋(YAML)은 손으로 고치기 어려워서 `Localization/Source/ko.json`을 원본으로 두고 동기화한다. SPEC 10장 갱신.
- **UI 테마는 Resources**: 코드로 만든 PanelSettings에 테마를 넣으려고 `UI/Resources/UI/DefaultTheme.tss`를 둔다.
- **SpeedChanged 이벤트 추가**: SPEC의 M1 이벤트 목록에 없지만 배속 UI 갱신에 필요해서 추가.
- **월드 텍스트는 TextMeshPro 대신 UI Toolkit 오버레이**(`WorldLabels`): 라벨·버퍼 개수·이름·"+1"을 같은 픽셀 폰트로 그린다. TMP 폰트 에셋을 따로 만들 필요가 없어서.
- ~~자재 더미 칸은 걷기 불가~~ → M1.5R: 기계·작업대와 벽만 막힌다. 파렛트·대차·출고 칸은 걸을 수 있다.
- **주문·트럭(M1.6) 전 자재 투입은 디버그 커맨드**: `DebugAddMaterialCommand`(가짜 주문 ID는 음수). 개발 빌드에서 F10, 캡처 시나리오 `factory_busy`·`bottleneck_edge`가 쓴다.
- **데이터 키 추가**: processes.json `doneStage`, workers.json `decisionInterval`(0.5), config.json `startAssignments`(가공·엣지·포장). SPEC 6장 갱신.
- **직원 판단 세부 규칙**(일감 수 정의, 자리 점유, 담당자 복귀 시 자리 넘겨받기)을 SPEC 7.3에 적음.
- **현금 표시는 M1.1부터**: HUD 현금은 시작 자금 8,000 고정 (돈이 움직이는 건 M1.7).
- **스모크 테스트의 "2개월"**: 달력은 M1.1이라 config 값으로 계산한 시뮬레이션 시간(2 × 28일 × 3.6초)만큼 16배속으로 돌린다. M1.1 이후 달력 기준으로 바꾼다.

- **(M1.5R) 그리드 10×7 → 12×8**: 첫 캡처(`Captures/factory_idle_before_10x7.png`)에서 대차 사이 운반 거리가 1칸뿐이고 "자재"·"가공" 라벨이 겹쳤다. 사용자 허용 범위. SPEC 6장·명세 3.4 갱신.
- **(M1.5R) 파렛트 자리 3칸**: 디버그 주문 3품목이 한 번에 들어가도록 (명세 초안은 2칸).
- **(M1.5R) R.1·R.2 한 커밋**: 스키마가 바뀌면 생산·직원 코드가 함께 바뀌어야 컴파일된다.
- **(M1.5R) `scripts/test.* <platform> [필터]`**: 테스트 일부만 돌리는 선택 인자 추가.

- **(M1.5R.3) 앞 공정 "쉬는 중" 정의 강화**: 그 공정을 아직 거쳐야 하는 같은 품목 아이템이 없을 때. 처음 정의로는 1~2개짜리 대차가 자꾸 옮겨져 출고 영역이 금방 막혔다. 명세 2.3에 기록.
- **(M1.5R.3) 빈 대차 반납은 막힌 완료 자리 먼저**, 막힌 스테이션은 일감 0, **꼬리 돕기**(더 올 아이템이 없으면 helpThreshold 미만도 돕기): 테스트에서 나온 가짜 교착을 막으려고. 명세 2.6·4장, SPEC 7.3에 기록.
- **(M1.5R.3) 포장 담당·겸업 직원도 막히기 전 출고 이동**(점수 25): 시작 배치에 출하 담당이 없어 마지막 몇 개가 포장 완료 대차에 남지 않게.
- **(M1.5R.3) 담당 변경 시 끄는 중인 대차는 목표까지 옮긴다** (명세: 가장 가까운 자리에 내려놓기). 몇 초라 단순화.
- **(M1.5R.3) 가공·엣지를 한 칸 오른쪽으로**: 세 번째 파렛트 자리(2,0)가 가공기 뒤에 가려졌다. factories.json·명세 3.4·SPEC 6장 갱신.
- **(M1.5R.3) `StationBlocked` 이벤트는 안 만들었다**: 막힘 사유는 `StationState.Blocked`로 오버레이가 직접 읽는다.
- **(M1.5R.3) 캡처 시나리오 `ShotSeconds`**: 시작·중간·막힘처럼 간격이 다른 장면을 찍으려고.

- **(M1.5R.4) 가공 작업자가 자재 적재 자리에 빈 대차를 가져다 놓는다**: 겸업이 꺼져 있으면 자재 적재 자리에 대차가 돌아오지 않아 자재가 멈췄다. 디버그 자재가 넘치면 `MaterialOverflow` 이벤트(로그 경고).
- **(M1.5R.5) 포장 들어 오기는 포장대 하나에 한 건**, 작업자 자리가 다 차 있으면 옆 칸에서 올려만 주고 끝낸다. 들고 와서 포장하는 시간은 운반 시간 비율에서 뺀다.
- **(M1.5R.5) 2인 운반 짝 기다림은 막힘 사유 `pair_wait`**로 보인다. 짝 = 그 공정 담당인데 거기서 작업 중이 아닌 직원.
- **(M1.5R.5) 현장 돕기 꼬리 규칙 보완**: 앞 공정 완료 대차에서 당겨 올 수가 일감에 더해진다. 투입에 1개가 남아 당겨 오기가 막히던 가짜 교착을 막으려고.
- **(M1.5R.6) 출고 이동은 빈 칸이 없으면 출고 칸에 세워 둔 빈 대차와 맞바꾼다** (명세: 빈 칸으로만): 세 칸이 다른 품목 더미이고 한 칸에 빈 대차가 서 있으면 출고 영역에 자리가 있는데도 포장이 막혔다(R.8 캡처). 당겨 오기의 교환 흐름을 그대로 쓴다.
- **(M1.5R.6) 캡처 시나리오 Setup은 뷰를 만들기 전에**, ViewSetup은 HUD·초상까지 만든 뒤에 부른다.
- **(M1.5R.7) 출하 초상 가로는 최소 48px**(명세 48×48 고정): "비어 있음"이 넘쳤다. 시작 카메라는 맵을 16 월드 픽셀 내려 맨 위 파렛트 개수가 HUD에 가리지 않게 했다 (전 "6" 문제의 원인 중 하나).
- **(M1.5R.8) 시작 직원 3명 → 4명 (가공·엣지·조립·포장)**, `subcontractFee` 품목마다 +60: 섞인 주문 2개월 soak에서 3명은 운반 시간 비율 25.8~30.5%로 목표(20~25%)를 넘었다. 사용자 지침대로 운반 속도 대신 인원을 늘렸다. 4명은 24.1~26.2%, +1명(5명)은 22.0~24.7%. 협탁만 흐르는 `logistics_flow`는 15~19%. 월급 증가분(평균 약 520/월)을 4명 처리량(약 8개/월)으로 나눠 품목당 +60.
- **(M1.5R.8) soak 테스트의 트럭**: M1.6 전이라 하루 한 번 출고 영역 완성품을 실어 간 것으로 친다. 2개월 주문 뒤 주문 없이 최대 6개월 더 돌려 모두 출하되는지로 가짜 교착을 본다 (명세 "24시간 대기"는 하루 3.6초라 정상 대기와 구분이 안 돼 정체 경고 0회로 판정).

- **(M1.6R) 사용자 플레이 결정 반영** (이전 M1.5R.8 질문 3개는 이걸로 답변됨):
  - 대차 크기: 협탁·책장 4(포장품 6·5), 침대 헤드 2(포장품 3).
  - `secondsPerDay` 10, 경제 재조정: SPEC 5.1에 식과 측정. 단가는 +60 대신 협탁 [85,105] · 책장 [110,130] · 침대 헤드 [170,210].
  - 채운 사람이 배달 (`Cart.FilledBy`), 교체 순서: 옆 칸에 세움 → 빈 대차 치움 → 찬 대차 놓음.
  - 대체 동작:
    - 옆 칸이 없으면 대각선 → 가장 가까운 빈 바닥 칸.
    - 빈 칸이 아예 없으면 끈 채 기다림 (`WaitPark`). DeadlockTests에 둘 다 있음.
  - 출하 담당 권유 알림 `notice.pack_haul_high`. 첫 달 지원자 stamina 60 보장 (`firstMonthStaminaMin`).
- **(M1.6R) 명세와 다르게/더 한 것**:
  - 출고 이동은 출하 담당이 있으면 출하 담당이 한다 (채운 사람 배달 규칙의 예외).
  - 담당이 바뀌면 자기가 채운 대차를 풀어 준다.
  - 다음 공정과 품목이 다른 완료 대차는 작업자가 없어도 닫는다 (포화 테스트에서 찾은 교착).
  - 교체로 치운 빈 대차는 찬 대차를 가져온 자리로 돌려놓는다. 다른 반납 일이 그 자리를 노리지 않게 했다 (`AwaitingSwapReturn`). 반납 자리가 없으면 멀리 출고 칸까지 끌지 않고 근처 바닥에 세운다.
  - 조립 → 포장 들어 오기와 다음 처리 아이템의 순서를 맞췄다 (픽업일 → ID).
  - `DeadlockTests.Case2_ReturnSpotTaken`의 첫 반납 자리 기대값이 바뀐 규칙에 맞게 st_pack.out → st_cut.out으로 바뀌었다 (자리를 뺏기면 대체 자리로 간다는 검사는 그대로).

- **(M1.7R) 물류 담당**:
  - 재고·출하 담당 → 물류 담당 (`"logistics"`, Loc "물류").
  - 물류 담당의 일: 자재 싣기, 가공 투입까지 배달(교체·미리 세워 두기), 출고 이동, 빈 대차 반납, 정리.
  - 바쁠 때 생산 직원이 대신하는 조건은 SPEC 7.3에 적었다.
  - 대기 자리를 출고 작업 자리에서 자재 하역 자리로 옮겼다.
  - 조립 내려놓는 자리를 포장대 옆 [4,6],[5,6],[4,7]로 옮겼다.
  - 새 수치 `prestageMaxItems` 1.
- **(M1.7R) 시험만 하고 넣지 않은 것**: 남는 빈 대차 2~3대를 바닥에 세워 둔 포화 실험. 대차가 없어 막히는 시간(`no_output_cart`)과 생산량이 그대로였다 (아래 원인).

### M1.10R 바뀐 결정

- **물류 담당 제거**: `Worker.LogisticsAssignment`, `ShippingPanel`(물류 초상·팝업), 출고 영역 클릭 배치, `balance.json packHaulAlert*`와 알림 `notice.pack_haul_high`, Loc `ui.logistics.*`·`ui.worker.logistics`·`ui.common.close`, 하루 운반 비율 집계(`DayHaulSeconds` 등)를 지웠다. `AssignWorker(id, "logistics")`는 무시된다.
- **`workers.json fixedRoles` 제거**: 판단은 담당 우선순위 하나. 옛 점수 판단(`DecideCore`, 겸업 점수·현장 돕기·꼬리 규칙·대신하기)은 코드에서 지웠다.
- **b(돕기)는 `State.Multitask`를 따른다**: 기본 켜짐. UI는 없고 테스트에서 행동을 떼어 볼 때만 끈다.
- **도우러 갈 때 그 스테이션 담당이 쉬고 있으면 양보**한다 (담당이 할 수 있는 일을 남이 가로채지 않게).
- **담당의 앞 공정 옆 기다리기(`FetchWait`)는 돕기보다 뒤**: 자기 담당에 당장 할 일이 없으면 먼저 다른 곳을 돕고, 그것도 없으면 앞 완료 자리 옆에서 빈 대차로 기다린다. 기다리는 중에는 돕기로 끊지 않는다.
- **큰 가구 짝**: 그 스테이션에서 일하던 사람(담당이 아니어도)이 짝. 짝이 없으면 `pairWaitTimeout`까지 기다리고 혼자 든다. 리더는 들기 시작할 때 두 사람 가운데 칸(조립대 칸)으로 옮긴다 (시뮬레이션 위치는 물건 칸 하나).
- **남는 빈 대차는 출고 빈 칸으로** (`ReturnTarget`): 자재 적재 자리에 두면 가공이 자기 대차로 자재를 실을 수 없어 막혔다 (2개월 soak에서 확인).
- **들고 오는 중인 물건도 그 공정 일감** (`WorkCount`): 포장대에 둘이 있을 때 한 명이 들고 오는 사이 다른 한 명이 자리를 떴다가 0.5초 판단 주기 뒤에 돌아와 `NightstandPack_TwoWorkers_Overstaffed`가 2스텝 늦었다.
- **포장 담당은 대차째 둔 것 정리(`Tidy`)도 한다** (물류 담당이 하던 일, 출고 이동의 일부로 봄).

### M1.10R 지운 테스트 (물류 담당·옛 판단 전제)

- 지운 것 (9개): LogisticsRuleTests: PackHaulAlert_After7HighDays_ThenCooldown30Days, PackHaulAlert_NotWhenBelowRatio, PackHaulAlert_NotWhenLogisticsWorkerExists / ShippingAssignTests: AssignLogistics_SetsAssignment_AndWorkerGoesToMaterialWorkSpot, ShippingWorker_TakesOutboundMove_PackWorkerKeepsPacking, Logistics_LoadsAndDeliversMaterial_CutWorkerStaysAtStation, Logistics_Free_PackWorkerDoesNotMoveOut, NoShippingWorker_PackWorkerMovesOwnCart(→ PackWorker_MovesOwnClosedCart로 합침) / WorkerDecisionTests: UnassignedWorker_StaysPut_DoesNotHelp (규칙 d와 반대)
- 새 규칙으로 다시 쓰고 이름을 바꾼 것: AssignShipping_ReleasesUnstartedHaul → AssignOtherStation_ReleasesUnstartedHaul, AssignUnknownStation_Ignored → AssignUnknownOrRemovedValue_Ignored ("logistics"도 무시), DeadlockTests.ReturnEmpty_ToMaterialSpot_OnlyWhenAllOutputsHaveCarts → ReturnEmpty_ToOutputFirst_ThenOutboundCell_NeverMaterialSpot, S1(…_AsmRests 제거: 조립이 엣지를 도울 수 있다), S3(양쪽에서 조립·가운데 출발·내려놓는 자리 칸까지 확인 추가)
- 고친 것: OutboundTests의 출고 직원을 물류 → 포장 담당, LogisticsSoakTests 인원을 3/4/5(+물류) → 1/2/4

### M1.10R 참고 측정 (목표 판정 없음, `LogisticsSoakTests`)

| 측정 | 1명 (가공 담당) | 2명 (가공·엣지) | 4명 (가공·엣지·조립·포장) |
| --- | --- | --- | --- |
| 포화 월 생산량 (seed 31~35) | 평균 4.0 (3.5 / 6.0 / 3.5 / 3.5 / 3.5) | 평균 11.8 (12.5 / 12.0 / 12.0 / 9.5 / 13.0) | 평균 25.1 (22.5 / 26.0 / 24.0 / 25.5 / 27.5) |
| 포화 운반 비율 | 27.5~36.0 % | 25.6~31.8 % | 29.3~32.5 % |
| 협탁 10개 한 묶음 (seed 1~3) | 325.2 / 295.9 / 333.9초 | 205.6 / 204.5 / 212.4초 | 141.9 / 143.9 / 150.5초 |
| 한 묶음 운반 비율 | 37.2~40.3 % | 33.4~33.8 % | 26.2~28.9 % |
| 2개월 주문 soak 출하 / 투입 (seed 11~13) | 5 / 40 | 10 / 40 | 30~35 / 40 |

- 4명 포화 생산량은 M1.9R 19.0 → 25.1 (대차 8, 남는 직원이 다른 공정을 도움).
- 1명 월 생산량은 출고까지 한 묶음 단위(대차 8개)로 끊겨 값이 계단처럼 나온다.
- 운반 비율에서 앞 공정 옆에서 기다리는 시간(`FetchWait`)은 뺐다.

### M1.9R 지운 테스트 (돕기·겸업·대신하기 전제)

- 지운 것 (27개):
  - AssemblyDropTests: NoPackWorker_Multitask_HelperCarriesTail
  - DeadlockTests: Case1_NoSpareEmptyCart_PullsEmptyHanded_ThenReturnRestoresFlow, Case2_EmptyVanishedWhileParked_PlacesFullDirectly, Case2_NoSpotForEmpty_ParksItOnFloor_ThenFullPlaced, Case2_ReturnSpotTaken_EmptyGoesToAlternative, Case3_NoEmptyCart_BlocksWithNoOutputCart_ThenResumesWhenCartEmpties, NoFreeFloorAtAll_WaitsHoldingFull_ThenParksWhenTileFrees, NoTileBesideInput_ParksAtNearestFreeFloor, SwapOrder_ParkBeside_ClearEmpty_PlaceFull_ThenWork
  - HaulTests: PackedCart_MovesToOutbound_ThenEmptyCartReturns, SamePull_IsNotClaimedTwice, ShippingWorker_MovesPackedCart_BeforeHelping
  - LogisticsRuleTests: MaterialLoader_DeliversTheCartItLoaded_ThenStartsWork
  - PairCarryTests: Large_NoPacker_TwoAssemblers_CarryTogether_ThenPack, PartnerBusy_WaitsUpToTimeout_ThenDrops
  - ShippingAssignTests: Logistics_Busy_CutWorkerSubstitutes_WhenCutStarved, Logistics_PrestagesFullMaterialCart_BesideCutInput_BeforeItEmpties
  - WorkerDecisionTests: BelowHelpThreshold_HelpsTail_WhenNothingMoreComing, HelpPriority_AssemblyBeforePack_EvenWithLessWork, HelpPriority_FollowsProcessOrder, Helper_LeavesBlockedStation, Helper_PrefersUnderstaffedStation, Helper_ReturnsWhenOwnQueueReachesReturnThreshold, IdleWorker_HelpsStationOverHelpThreshold, Owner_DisplacesHelper, UnassignedWorker_OnlyHelps_OtherwiseStaysPut, WorkerFinishesItemInProgress_BeforeLeaving
- 새 규칙으로 다시 쓰고 이름을 바꾼 것 (4개): DeadlockTests.Fetch_OnlyOneTileBesideOutput_TakesFullWithoutSwap_EmptyReturnedLater → Fetch_OnlyOneTileBesideOutput_StillSwaps, HaulTests.LoadMaterial_ClosesWhenProductRunsOut_ThenCutPullsIt → …_ThenCutBringsItBack, MaterialTests.Loading_StopsWhenCartFull_ThenCutPullsIt → …_ThenCutBringsItBack, MaterialTests.MaterialCart_PartialPulled_WhenPalletsOfProductRunOut → PartialCart_BroughtBack_WhenPalletsOfProductRunOut
- 2인 운반은 S3(`RoleScenarioTests`)가 대신한다.

### M1.9R 참고 측정 (목표 판정 없음, `LogisticsSoakTests`)

| 측정 | 3명 (가공·엣지·포장) | 4명 | 4명 + 물류 |
| --- | --- | --- | --- |
| 포화 월 생산량 (seed 31~35) | 0 (조립 담당 없음 → 조립 안 함) | 평균 19.0 (13.5 / 21.5 / 15.0 / 19.5 / 25.5) | 평균 18.7 (13.5 / 18.5 / 15.0 / 21.0 / 25.5) |
| 포화 운반 비율 | 0 % | 21.0~28.8 % | 전체 16.3~22.3 %, 생산 직원 16.1~21.5 % |
| 협탁 10개 한 묶음 (seed 1~3) | 끝나지 않음 (조립 없음) | 155.1 / 166.2 / 166.2초 | 152.8 / 165.8 / 163.0초 |
| 한 묶음 운반 비율 | 1.5 % | 22.7~24.5 % | 17.5~18.7 % |

- 운반 비율에서 앞 공정 옆에서 기다리는 시간(`FetchWait`)은 뺐다.

### M1.8R 측정 (포화 월 생산량, seed 31~35, `LogisticsSoakTests`)

바뀐 것: 공정 사이는 다음 공정 작업자가 당겨 옴(`Fetch`, 완료 자리 옆에서 맞바꿈), 물류 담당 보조 당겨 오기, 지나간 막힘 표시(`Station.Blocked`)가 남던 문제 수정 (이전 측정의 `no_output_cart` 18~27%는 일부가 이 표시 잔상이었다).

| 측정 | 3명 | 4명 | 4명 + 물류 | 목표 |
| --- | --- | --- | --- | --- |
| 월 생산량 (평균) | 18.1 | 22.9 | 26.7 | 4명/3명 ≥ 1.25 → **1.27 충족**. 4+물류/4명 ≥ 1.2 → **1.17 미달** |
| 완료 대차 없음 (가공 / 엣지 / 조립 내려놓을 칸 없음) | 4~5 / 5~6 / 0~2 % | 5~6 / 3~7 / 0~2 % | 5~7 / 4~10 / 0~1 % | ≤ 5% → **가공·엣지 경계~미달** |
| 운반 비율 | 36~43 % | 36~44 % | 전체 36~40 %, 생산 직원 22~26 % | 물류 없음 30~40% → **절반 초과**. 물류 있음 15~25% → **대체로 충족** (2개 시드 26%) |
| 협탁 10개 한 묶음 (참고, seed 1~3) | 평균 171.2초 | 평균 154.1초 | 평균 150.0초 | 목표 없음 |

**3번 시험: 완료 자리 2칸** (가공 (6,2), 엣지 (11,2) 추가 + 대차 2대, 테스트 안에서만 데이터 변경)

| 측정 | 3명 | 4명 | 4명 + 물류 |
| --- | --- | --- | --- |
| 월 생산량 (평균) | 17.9 | 25.7 | 25.9 |
| 완료 대차 없음 (가공 / 엣지 / 조립) | 0 / 0 / 0~3 % | 0 / 0 / 0~6 % | 0 / 0 / 0~4 % |
| 운반 비율 | 36~41 % | 36~44 % | 전체 36~42 %, 생산 직원 21~31 % |

- 2칸이면 "대차 없음"은 0이 되고 4명은 +12%지만, 4+물류는 그대로라 4+물류/4명 = 1.01배로 오히려 나빠진다.
- 2칸에서 막힘은 `output_closed`(채우던 대차와 다음 아이템 품목이 달라 닫힘)로 옮겨 간다: 가공 25~34%, 엣지 13~16%. 대차 한도(2~6개)보다 주문 묶음이 잘게 섞이면 품목이 바뀔 때마다 대차가 닫히고, 닫힌 대차 두 대가 당겨 가기를 기다린다.
- 4+물류의 상한은 엣지·조립 작업자가 당겨 오기에 쓰는 시간(조립 30~45%, 엣지 13~25%)이다. 물류 담당은 보조라 담당이 처리 중일 때만 대신하고, 대기 시간이 10~40%다.
- 코드는 `outputCart2`를 지원하도록 남겼고, factories.json 기본값에는 넣지 않았다.

### M1.7R 측정 (출력만 하는 리포트 `LogisticsSoakTests`)

| 측정 | 3명 (조립 없음) | 4명 | 4명 + 물류 담당 | 목표 |
| --- | --- | --- | --- | --- |
| 협탁 10개 한 묶음 (seed 1~3) | 149.7 / 154.9 / 162.5초 (평균 155.7) | 143.6 / 140.8 / 140.5초 (평균 141.6) | 139.4 / 134.5 / 155.9초 (평균 143.3) | 4+물류가 4명의 1.3배 → **0.99배, 미달** |
| 포화 월 생산량 (seed 31~35) | 평균 18.9개 | 평균 24.0개 | 평균 27.2개 | 4+물류가 4명의 1.2배 → **1.13배, 미달** |
| 운반 비율 (한 묶음) | 34~36 % | 28~30 % | 전체 24~26 %, 생산 직원 21~23 % | |
| 운반 비율 (포화) | 35~41 % | 34~39 % | 전체 32~39 %, 생산 직원 27~32 % | 물류 없음 30~40 % → **충족**. 물류 있음 생산 직원 15~25 % → **미달** (한 묶음은 충족) |

- 4명/3명 월 생산량은 1.27배다. M1.6R 1.30배에서 조금 내려갔는데, 레이아웃 변경 뒤 시드 편차 범위 안이다.
- **미달 원인** (포화 진단, 시드 32):
  - 가공·엣지·포장이 `no_output_cart`(완료 자리에 대차 없음)로 시간의 18~27%를 막혀 있다.
  - 원인은 교체 운반 한 번이다. 채운 사람이 찬 완료 대차를 끌고 가 다음 투입 옆에 세우고, 빈 대차를 치운 뒤, 그 빈 대차를 원래 완료 자리로 돌려놓는다. 그동안(6~10초, 대차 하나 분량 작업의 절반 정도) 그 스테이션은 완료품을 놓을 곳이 없다.
  - 물류 담당은 자재 쪽과 출고 쪽만 맡으므로 공정 사이(가공 → 엣지 → 조립)의 이 대기는 줄지 않는다.
  - 남는 빈 대차를 늘려도 그대로였다. 대차 수가 아니라 교체 순서·채운 사람 배달 규칙이 원인이다.
  - 한 묶음은 가공이 끝나는 시각이 82초 → 69초로 당겨졌다 (물류 담당이 미리 세워 두기). 하지만 뒤 공정을 대차 묶음이 차례로 지나가는 꼬리(약 60초)가 그대로라 전체 시간은 같다.

### M1.6R 측정 (시작 4명 기준, 출력만 하는 리포트 테스트 `LogisticsSoakTests`)

| 측정 | 3명 (조립 없음) | 4명 (시작 배치) | 5명 |
| --- | --- | --- | --- |
| 협탁 10개 한 묶음 완료 (seed 1~3) | 157.1 / 158.8 / 167.9초 | 142.8 / 144.7 / 148.2초 | (+ 조립 1) 161.5 / 141.3 / 149.7초 |
| 그 묶음의 운반 비율 | 33.6~35.9 % | 30.1~31.6 % | 24.0~25.4 % |
| 포화 월 생산량 (seed 31~35) | 평균 19.4개 (16.0~22.0) | 평균 25.3개 (21.5~28.5) | (+ 출하) 평균 27.6개 (25.0~29.5) |
| 포화 운반 비율 | 34~40 % | 36~40 % | 34~38 % |

- 협탁 한 묶음은 4명이 3명보다 1.11배 빠르다 (목표 1.3배 미달). 이유: 한 묶음은 대차 묶음이 공정을 차례로 지나가는 지연이 대부분이고, 가공 자리가 하나라 사람을 늘려도 겹치지 않는다.
- 포화(여러 주문이 동시에 흐름)에서는 4명이 3명의 1.30배, 5명이 4명의 1.09배.
- 운반 비율은 포화에서 36~40%로 목표(20~30%)를 넘는다. 협탁 한 묶음 4명은 약 31%.
- 시험한 조정: `cartAttachSeconds` 0.3·`haulSpeedMultiplier` 0.85로 바꾸면 한 묶음 4명은 약 145초 · 운반 약 31%, 포화 운반은 33~37%. 모두 1~4%p만 내려 데이터는 원래대로 두었다 (질문 참고).

### M1.5R.8 밸런스 확인 (명세 13장)

| 측정 | 3명 (가공·엣지·포장) | 4명 (시작 배치, + 조립) | 5명 |
| --- | --- | --- | --- |
| 섞인 주문 soak 2개월 운반 비율 (seed 11~13) | 25.8 / 26.5 / 30.5 % | 24.8 / 24.1 / 26.2 % | (+ 조립) 22.0 / 22.9 / 24.7 % |
| 섞인 주문 soak 2개월 출하 수 (투입 40) | 5 | 10 | 10 |
| 협탁 10개 파렛트 → 출고 바닥 (seed 1~3) | 162.0 / 161.3 / 161.2초 | 155.0 / 159.2 / 161.2초 | (+ 출하) 159.3 / 154.0 / 161.6초 |
| 협탁 10개 운반 비율 | 22.1~25.3 % | 18.3~19.4 % | 15.1~16.0 % |

- 섞인 주문(침대 2인 작업·들어 오기 포함)에서는 4명이 처리량 2배, 운반 비율 목표 경계(약 25%).
- 협탁 한 묶음(10개)은 인원과 상관없이 약 155~162초: 한 대차 묶음이 공정을 차례로 지나가고 가공 자리가 하나라 사람을 늘려도 겹치지 않는다. 사람 수 효과는 여러 주문이 동시에 흐를 때 보인다.

## 질문 (사용자 확인 필요)

- **(M1.10R)** 2인 운반을 내려놓은 뒤 두 사람은 시뮬레이션 위치(물건 칸)에서 걷기 시작해 화면에서 반 칸 모이며 출발한다. 아트 단계에서 내려놓은 뒤 양옆 칸으로 한 걸음 물러나는 동작을 넣을지?
- **(M1.10R)** 1명일 때 침대 헤드(조립·엣지 2인 작업)는 혼자 3배 느리게 하고, 큰 가구는 짝을 `pairWaitTimeout`(5초) 기다린 뒤 혼자 든다. 그대로 둘지?
- **(M1.10R)** 겸업 토글(`SetMultitask`)은 UI 없이 남겼다 (꺼지면 규칙 b를 하지 않음). M1.9 고용·M2 이후에 플레이어 옵션으로 쓸지, 지울지?
- (M1.9R 질문 3개는 2026-12-10 M1.10R 지시로 답변됨: 3명도 돌아가게 담당 우선순위로, 물류 담당 제거)

(2026-12-09 M0 질문 4개 답변 받음: 화폐 = 동전 아이콘 + 숫자(아이콘 전까지 임시 기호, Loc 키), 폰트 = Fusion Pixel 12px Proportional KR, 템플릿 패키지 4개 제거, .vsconfig 커밋)

- (M1.5R.8 질문 3개는 2026-12-09 M1.6R 지시로 답변됨. M1.6R 질문 2개는 2026-12-10 답변: 1.3배는 월 생산량 기준, 운반 비율은 M1.7R 기준)
- **(M1.8R) 남은 미달: 4+물류/4명 1.17배 (목표 1.2), 가공·엣지 대차 없음 5~10%, 물류 없음 운반 비율 36~44%** (하나 고르기):
  1. 물류 담당의 당겨 오기를 보조가 아닌 정규 일로 올린다 (예: 담당이 처리 중이고 투입이 곧 비면 점수 20 정도). 엣지·조립 작업자의 운반 시간을 덜어 4+물류 배수를 올리는 데 가장 직접적이다. 대신 "다음 공정이 당겨 온다"는 그림이 물류 담당 쪽으로 기운다.
  2. 완료 자리 2칸을 기본 데이터로 넣는다 (4명 +12%, 대차 없음 0%). 4+물류 배수는 1.01배가 되므로 1번과 같이 해야 한다.
  3. 목표를 지금 값으로 본다 (1.17배, 대차 없음 ≤ 8%, 물류 없음 운반 35~45%).
- (M1.7R 다음 안 질문은 2026-12-10 M1.8R 지시(2번 방향)로 답변됨)
- ~~(M1.7R) 목표 미달 다음 안~~ (지난 질문, 기록용):
  1. 공정 사이 대차는 물류 담당이 일 없을 때 대신 배달한다 (채운 사람 배달 규칙 완화). 예상 효과가 가장 크다.
  2. 완료 자리에서 찬 대차를 떼는 순간 빈 대차를 먼저 넣는다: 교체 순서를 "빈 대차 가져와 옆에 세움 → 찬 대차 뗌 → 빈 대차 넣음 → 배달"로 바꾼다.
  3. 완료 자리를 2칸(대차 2대)으로 늘린다 (레이아웃·데이터).
  4. 목표를 지금 측정값 근처로 조정한다.
- **(M1.6R) 운반 비율 목표 20~30%**: 포화 4명은 36~40%. 더 내리려면 다음 중 하나가 필요하다:
  - 조립 내려놓는 자리를 포장대 가까이 옮기기 (레이아웃 변경).
  - 운반 계수 올리기 (`haulSpeedMultiplier` 0.7 → 0.85 등, 효과 1~4%p).
  - 운반 비율 목표 자체를 포화 기준 35~40%로 보기.
- **(M1.6R) 한 묶음 1.3배 목표**: 협탁 10개 한 묶음은 4명/3명 = 1.11배이고, 포화 처리량은 1.30배다. 한 묶음 기준도 맞춰야 하면 가공 작업자 자리 2개 같은 공정 병렬화가 필요하다 (M5 설비 범위). 처리량 기준으로 봐도 될지.

## 아이디어 (현재 범위 밖)

- 지게차·핸드파렛트(자키): M5 설비 업그레이드로 운반 속도 향상 (GDD 공장 이전과 설비 해금).
- 대차 추가 구매, 출고 영역 크기 지정: M1.5R 이후.

## 알려진 문제

- 빌드 창이 작게 뜸. M7 옵션 작업 때 기본 Fullscreen Window·창 크기 조절·Alt+Enter로 수정.

- `ArtImportPostprocessor`(ART_SPEC 8장)는 아직 없다. 아트가 들어오는 M7 전에 만든다. `SpriteCatalog`는 지금 플레이스홀더만 쓴다.
- `tools/art_pipeline/`은 빈 폴더라 git에 없다 (ART_SPEC 작업 때 만든다).
- 캡처 한 번에 에디터 시작 포함 약 35초 걸린다.
