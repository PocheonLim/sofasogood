# PROGRESS

Claude Code는 세션을 시작할 때 이 파일을 가장 먼저 읽고, 작업을 마칠 때마다 갱신한다.

## 현재 위치

- 마일스톤: **M1 — 생산 프로토타입**, 물류 개편 **M1.5R** 진행 중 (명세 승인됨)
- 다음 작업: M1.5R.8 마감 (soak 테스트, 운반 비율 판단, 빌드) (명세: `docs/specs/M1R-logistics.md`). M1.6은 M1.5R이 끝난 뒤
- 마지막 갱신: 2026-12-09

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
- [ ] M1.5R 물류 개편 (명세 승인, 구현 중) — 직원이 대차로 옮김, 출고 대기 영역
  - [x] M1.5R.1 레이아웃·데이터 (그리드 12×8로 확대)
  - [x] M1.5R.2 대차 모델과 생산 연결
  - [x] M1.5R.3 운반 일과 당겨 오기 (+ 자재 싣기, 출고 영역에 대차째 두기·빈 대차 반납, F1 오버레이)
  - [x] M1.5R.4 자재 구역 (MaterialTests, 파렛트 넘침 경고, 가공 작업자가 자재 적재 자리에 빈 대차 가져다 놓기)
  - [x] M1.5R.5 조립 → 포장, 2인 운반 (AssemblyDropTests, PairCarryTests, `assembly_pair` 캡처)
  - [x] M1.5R.6 출고 대기 영역 (OutboundTests, `outbound_full` 캡처)
  - [x] M1.5R.7 재고·출하 담당 UI (ShippingAssignTests, `ui_shipping` 캡처)
  - [ ] M1.5R.8 마감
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

## 질문 (사용자 확인 필요)

(2026-12-09 M0 질문 4개 답변 받음: 화폐 = 동전 아이콘 + 숫자(아이콘 전까지 임시 기호, Loc 키), 폰트 = Fusion Pixel 12px Proportional KR, 템플릿 패키지 4개 제거, .vsconfig 커밋)

## 아이디어 (현재 범위 밖)

- 지게차·핸드파렛트(자키): M5 설비 업그레이드로 운반 속도 향상 (GDD 공장 이전과 설비 해금).
- 대차 추가 구매, 출고 영역 크기 지정: M1.5R 이후.

## 알려진 문제

- 빌드 창이 작게 뜸. M7 옵션 작업 때 기본 Fullscreen Window·창 크기 조절·Alt+Enter로 수정.

- `ArtImportPostprocessor`(ART_SPEC 8장)는 아직 없다. 아트가 들어오는 M7 전에 만든다. `SpriteCatalog`는 지금 플레이스홀더만 쓴다.
- `tools/art_pipeline/`은 빈 폴더라 git에 없다 (ART_SPEC 작업 때 만든다).
- 캡처 한 번에 에디터 시작 포함 약 35초 걸린다.
