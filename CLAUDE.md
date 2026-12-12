# CLAUDE.md — Sofa So Good: Furniture Factory Tycoon

작은 가구 공장을 키우는 2D 도트 경영 타이쿤 (Steam, PC). 카이로소프트류의 쉬운 경영 게임이지만, 핵심 재미는 **공정이 눈에 보이는 것**이다. 자재가 들어와 가공 → 엣지 → 조립 → 포장 → 창고를 거쳐 배송 기사가 싣고 나가는 과정이 화면에 보이고, 직원 배치와 성장에 따라 그 흐름이 눈에 띄게 빨라져야 한다.

## 문서 지도 (작업 전에 필요한 부분을 읽는다)

| 파일 | 언제 읽나 |
| --- | --- |
| `docs/GDD.md` | 게임 규칙과 의도. 기획 판단이 필요할 때 기준 문서 |
| `docs/SPEC.md` | 구현 명세. 아키텍처, 데이터 스키마, 시스템 규칙, 마일스톤. **모든 구현의 1차 기준** |
| `docs/ART_SPEC.md` | 스프라이트 규격, 임포트 설정, 아트 파이프라인 |
| `docs/PROGRESS.md` | 지금 어느 마일스톤의 어느 작업까지 왔는지. 세션 시작 시 가장 먼저 읽는다 |
| `docs/specs/Mx.md` | 마일스톤별 상세 명세 (M2부터는 구현 전에 직접 작성) |

GDD와 SPEC이 충돌하면 SPEC을 따르고, 충돌 내용을 PROGRESS.md의 "질문" 칸에 적는다.

## 환경

- Unity **6.3 LTS**, URP 2D Renderer, 새 Input System, UI Toolkit, Unity Localization, Newtonsoft Json (`com.unity.nuget.newtonsoft-json`), Unity Test Framework.
- Claude Code는 저장소 루트에서 실행하고, Unity와는 **Unity CLI(배치 모드)**로 연동한다. MCP는 쓰지 않는다. 컴파일 확인, 테스트, 화면 캡처, 빌드를 모두 `scripts/`의 명령으로 한다.
- 대상 플랫폼: Windows 우선, macOS 빌드는 M7에서 확인.

## 절대 규칙

1. **코드·데이터 우선.** 씬은 `Assets/_Project/Scenes/Boot.unity` 하나만 둔다. 그 안에는 `Boot` 오브젝트 하나만 있다. 나머지 오브젝트, 카메라, UI는 전부 코드로 만든다. 프리팹은 꼭 필요할 때만 쓰고, 쓰더라도 코드에서 생성 가능한 구조로 만든다.
2. **시뮬레이션 코어는 순수 C#.** `Game.Core` 어셈블리는 `UnityEngine`을 참조하지 않는다 (`noEngineReferences: true`). 게임 규칙은 전부 여기 있고, Unity 쪽(`Game.Unity`)은 화면 표시와 입력만 맡는다.
3. **상태 변경은 커맨드로만.** UI나 입력은 `GameState`를 직접 바꾸지 않는다. `ICommand`를 `Simulation.Enqueue()`로 넣으면 다음 스텝 시작에 처리된다.
4. **숫자는 데이터로.** 밸런스 수치(시간, 가격, 확률, 한도)는 `Assets/StreamingAssets/Data/*.json`에 둔다. 코드에 매직 넘버를 넣지 않는다. 새 수치가 필요하면 JSON과 SPEC의 스키마 표를 같이 고친다.
5. **문자열은 키로.** 플레이어에게 보이는 모든 글자는 Localization 키(`ui.hud.cash`, `product.nightstand.name` 등)를 쓴다. 하드코딩 금지. M1은 한국어 테이블만 채운다.
6. **그래픽은 ID로.** 모든 시각 요소는 `SpriteCatalog`에서 ID로 찾는다. 스프라이트가 없으면 `PlaceholderSprites`가 박스·원을 만든다. 아트를 교체해도 로직은 바뀌지 않아야 한다.
7. **결정론.** 시뮬레이션은 고정 스텝(`simStep`)으로 돈다. 난수는 `Rng`(시드 고정, 세이브에 상태 저장)만 쓴다. `UnityEngine.Random`, `System.Random`, `DateTime.Now`는 Core에서 금지한다.
8. **범위 지키기.** 현재 마일스톤 밖의 기능은 만들지 않는다. 좋은 아이디어가 떠오르면 PROGRESS.md의 "아이디어" 칸에 적는다.

## 공장 자동화 원칙

공장 규칙(직원 판단, 물류, 2인 작업)을 만들거나 고칠 때는 이 원칙에 맞춘다.

- 유저가 개입하지 않아도 공장은 80% 효율로 돌아가고, 개입하면 100%가 된다.
- 직원은 할 수 있는 일이 하나라도 있으면 놀지 않는다 (혼자 하면 느린 일도 혼자 한다).
- 일 고르기 (M2R): 주문 우선순위가 먼저, 같은 주문(묶음) 안에서는 완성에 가까운 공정이 먼저 (포장 → 조립 → 엣지 → 가공). 담당은 이 기준 안에서만 쓰는 "선호"다. 담당 때문에 노는 일은 없다. 담당이 2명 이상인 2인 작업대는 그 팀만 작업한다.
- 2인 작업의 정원은 2명이다. 3번째 사람은 그 작업에 끼지 않고 다른 일을 한다. 1인도 할 수 있다 (느림). 2인이면 정확히 2배 빠르다.
- 유저의 효율 수단: 주문 우선순위·묶기, 대차 옮기기 지시, 담당 선호, 고용·교육, 설비 투자.

## 명령어

`UNITY_EDITOR` 환경변수에 Unity 6.3 에디터 실행 파일 경로를 넣어 둔다. Windows는 `.ps1`, macOS·Linux는 `.sh`를 쓴다 (인자는 같다).

```bash
./scripts/compile.sh                 # 컴파일만 확인. 에러가 있으면 0이 아닌 코드로 끝나고 에러 줄을 출력
./scripts/test.sh editmode           # Core 로직 테스트 → TestResults/editmode.xml
./scripts/test.sh playmode           # 스모크 테스트 → TestResults/playmode.xml
./scripts/capture.sh <시나리오> [초]  # 게임을 실행해 화면을 PNG로 저장 → Captures/<시나리오>_*.png
./scripts/build.sh win               # Windows 빌드 → Builds/win/
```

- 모든 스크립트는 로그를 `Logs/<명령>.log`에 남기고, 끝에 Error·Exception 줄만 요약해 출력한다.
- **화면 확인은 `capture`로 한다.** 저장된 PNG를 직접 열어 보고 배치·크기·정렬을 판단한다. 시나리오는 `CaptureScenarios.cs`에 등록한다 (예: `factory_idle`, `factory_busy`, `ui_orders`).
- Unity Editor가 같은 프로젝트를 열고 있으면 배치 모드가 실패한다. 실패 로그에 프로젝트 잠금 메시지가 있으면 사용자에게 에디터를 닫아 달라고 요청한다.

## 작업 흐름

1. `docs/PROGRESS.md`를 읽고 다음 작업을 고른다.
2. 해당 작업의 SPEC 섹션을 읽는다. M2 이후 마일스톤은 `docs/specs/Mx.md`를 먼저 쓰고, 사용자 확인을 받은 뒤 구현한다.
3. Core 로직은 테스트를 먼저 쓰거나 같이 쓴다.
4. 구현 후 `compile` → `test`를 돌린다. 화면이 바뀌는 작업은 `capture`로 PNG를 찍어 직접 보고, 로그 요약에 Error·Exception이 없는지 확인한다.
5. PROGRESS.md를 갱신한다: 완료 체크, 바뀐 결정, 남은 문제.
6. 커밋은 작업 단위로 한다 (작업끼리 얽혀 따로는 컴파일되지 않으면 묶어도 된다). 메시지 형식: **앞에 영어 타입, 뒤에 한글 설명**.
   - 타입: `feat`(기능), `fix`(버그), `refactor`, `test`, `docs`, `chore`(설정·패키지·정리), `build`(빌드·스크립트).
   - 예: `feat: M1.4 아이템 이동과 버퍼 구현`, `fix: 일시정지 중 배속 커맨드가 처리되지 않던 문제`, `docs: PROGRESS M1.3 갱신`.

## 보고 형식

**보고와 대화는 항상 한국어.**

마일스톤이나 체크포인트에서 멈출 때마다 다음 순서로 보고한다.

1. 완료한 작업과 수용 기준 충족 여부
2. 테스트 결과 (개수, 실패)
3. 캡처 PNG 경로와 각 그림에서 확인한 것
4. SPEC과 다르게 한 것과 이유
5. Windows 개발 빌드 경로 (`Builds/win/SofaSoGood.exe`, 이번에 새로 빌드했는지 여부)
6. 사용자에게 확인받을 질문

## 완료 기준 (Definition of Done)

- SPEC의 해당 작업 수용 기준을 모두 만족한다.
- EditMode 테스트가 전부 통과한다.
- `capture`로 해당 화면을 찍었고, 그 실행 로그에 Error·Exception이 없다. 스모크 테스트(16배속 2개월)가 통과한다.
- 새 수치는 JSON에, 새 문자열은 Localization 테이블에 있다.
- PROGRESS.md가 갱신되어 있다.

## 코드 스타일

- C# 10 수준 문법 (Unity 6 지원 범위). `namespace SofaSoGood.Core...`, `namespace SofaSoGood.Unity...`.
- 식별자는 영어, 주석은 한국어 가능. public API에는 한 줄 요약 주석을 단다.
- 데이터 ID는 `snake_case` 문자열 (`nightstand`, `edge`, `tier1`).
- Core의 모델 클래스는 직렬화 가능한 단순 클래스로 둔다 (Newtonsoft로 세이브).
- 매 프레임 할당을 피한다 (뷰 갱신에서 LINQ·new 남발 금지, 오브젝트 풀 사용).

## 하지 말 것

- 씬 파일에 오브젝트를 손으로 추가하기, 인스펙터에서만 존재하는 설정에 의존하기 (불가피하면 Editor 스크립트로 자동화하고 SPEC에 기록).
- 실존 브랜드, 업체, 인물 이름 사용.
- 에셋 스토어나 외부 패키지 추가 (사용자 확인 없이).
- 테스트를 통과시키려고 테스트를 약하게 고치기.
