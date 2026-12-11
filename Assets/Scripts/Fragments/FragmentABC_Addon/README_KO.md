# Fragment A/B/C 실험 도구 — Unity 6

2026-10-08 / 김건우 캡스톤 / 추가 설치용

## 무엇을 설치하는가

제공한 FragmentManager.cs와 Fragment.cs의 공개 API에 맞춰 만든 추가 컴포넌트다.
기존 두 파일과 FragmentData, 기존 Inspector는 교체하지 않는다.
이 ZIP의 Runtime/Editor 파일만 기존 FragmentFoundation 폴더의 같은 하위 폴더로 복사한다.

예시:

Assets/_Project/FragmentFoundation/Runtime/FragmentExperimentController.cs
Assets/_Project/FragmentFoundation/Editor/FragmentExperimentControllerEditor.cs

기존 Runtime/Editor asmdef가 있다면 각각 해당 폴더 안에 넣어 같은 어셈블리에 포함한다.
기존 파일에 붙여넣거나 기존 Editor 스크립트를 교체하지 않는다. Unity가 .meta를 생성하게 둔다.

## 첫 실행: 여기까지 먼저 해보기

1. Unity Play를 종료하고 위 파일 두 개를 넣는다. Console 컴파일 오류가 없는지 확인한다.
2. Hierarchy에서 빈 GameObject를 생성해 이름을 FragmentExperiment로 지정한다.
3. Add Component에서 Fragment Experiment Controller를 추가한다.
4. 이 컴포넌트의 Manager 칸에 기존 FragmentManager가 붙은 오브젝트를 드래그한다.
5. FragmentExperiment는 파편 오브젝트의 자식으로 두지 않는다. Manager와 같은 씬의 독립 루트에 둔다.
6. Play하고 기존 Spawner로 파편 1,000개를 생성한다.
7. 기존 Manager의 Capture Snapshot을 눌러 Registered=1000, Awake=0, Sleeping=1000을 확인한다.
8. FragmentExperiment를 선택하고 `1. Capture Sleeping Baseline`을 누른다.
9. 바로 표시되는 ReadyAtSnapshot=True를 확인한다. 이것이 A 기준 상태다.
10. `3. B - Renderers OFF`를 누른다. 파편은 안 보이지만 Registered=1000, Inactive=0이어야 한다.
11. `4. C - GameObjects OFF`를 누른다. Registered=1000, Inactive=1000이어야 한다.
12. `2. A - Restore Baseline Flags`를 누른다. 큐브가 다시 보이고 Inactive=0인지 확인한다.
13. 재활성화로 Awake가 생기면 자연 Sleep까지 기다린 뒤 `5. Capture Status`를 다시 누른다.
14. 끝나면 `6. End And Restore`를 누른다.

번호는 버튼 식별자다. 매번 1→2→3→4를 반드시 누르는 뜻은 아니다.
1번 자체가 현재 자연 Sleep 상태를 기준 A로 저장한다.
버튼이 보이지 않으면 컴포넌트 우측 메뉴의 Experiment 항목에서도 동일 기능을 실행할 수 있다.

## 모드의 정확한 뜻

| 모드 | Renderer.enabled | 파편 GameObject | 물리 상태 |
|---|---|---|---|
| A | 캡처 시 원래 값 | 활성 | PhysX가 결정 |
| B | 모든 자식 Renderer까지 false | 활성 | PhysX가 결정 |
| C | 캡처 시 원래 값 | 비활성 | 시뮬레이션 참여 제외 |

C는 GameObject 비활성화 단독 조건이 되도록 Renderer 플래그를 원래 값으로 둔다.
따라서 C에서 RendererEnabled는 1000으로 보일 수 있지만 ActiveEnabledRenderers는 0이다.
이는 오류가 아니다. RendererEnabled는 컴포넌트 플래그, ActiveEnabledRenderers는 활성 계층까지 고려한 수다.
후자는 카메라 가시성/프러스텀 컬링/실제 Draw Call 수를 뜻하지 않는다.
B에서 Manager의 Sleeping이 1000으로 유지되는 것도 정상이다. Renderer 상태는 기존 물리 분류에 없다.

## 복원의 범위

원상 복원은 캡처 시 Renderer.enabled 값과 파편의 활성 플래그만 복원한다.
캡처를 모든 파편이 활성·동적·Sleeping일 때만 허용하므로 원래 activeSelf는 전부 true다.
위치, 회전, 선속도, 각속도, 접촉 정보, 정확한 이전 물리 상태는 저장/재생하지 않는다.
Sleep(), WakeUp(), isKinematic 변경은 호출하지 않는다.
A 버튼의 의미는 '강제로 Sleeping 1000개 만들기'가 아니다.
C에서 되돌린 뒤 위치가 달라지거나 더미가 무너지면 해당 회차를 동등 배치 비교로 쓰지 말고 재생성한다.

컴포넌트 비활성화/제거 시 OnDisable에서 보유 중인 파편을 복원한다.
파괴되었거나 다른 시스템에 인계/재등록된 파편은 소유권 및 RegistrationVersion 검사 후 복원에서 제외한다.
플레이 종료/씬 종료 순서에 따라 이미 사라진 파편은 복원 대상이 아니다.

## 실험 중 제한

Controller는 Manager당 하나만 둔다. 실행 중에는 Controller의 Manager를 바꾸지 않는다.
새 파편 생성, 삭제, 소유권 인계, 부모 변경, Renderer/Collider/Rigidbody 구성 변경을 하지 않는다.
플레이어 충돌·공 던지기·파괴·외부 자동 관리 스크립트도 중단한다.
파편의 부모와 Controller/Manager는 실험 내내 활성 상태로 둔다.
중첩 Fragment 또는 추가 자식 Rigidbody는 이번 실험 도구에서 지원하지 않는다.
SetActive가 사용자 OnEnable/OnDisable 코드를 호출하므로, 콜백이 임의로 씬을 수정하는 상황은 완전한 원자적 롤백 대상이 아니다.
전환 예외는 보유 중인 파편을 가능한 만큼 복원하고 세션을 무효화한다. Console 경고가 나오면 그 회차는 제외한다.

## 이번 주 측정 순서

먼저 위 1,000개 기능 확인을 끝낸다. 3,000개 적층 문제는 별도 실험으로 둔다.

- 파편 0개 기준 조건을 별도로 한 번 기록한다. 이때 Controller 기준 캡처는 필요 없다.
- 회차마다 동일 Seed, 개수, 생성 횟수/방식, Grid Size, 카메라, 바닥, 해상도, 품질, 조명/그림자를 사용한다.
- A 캡처 → 상태 확인 → 진단 클릭/로그 프레임을 제외하고 안정 구간 10초 기록.
- B 전환 → 안정화 확인 → 별도 안정 구간 10초 기록.
- C 전환 → 전환 프레임과 직후 정리 구간 제외 → 안정 구간 10초 기록.
- End And Restore 후 종료. 새 Play/동일 생성 조건으로 총 3회 반복.
- 고정 A→B→C 순서의 시간 경과 편향이 있음을 보고서에 적고, 후속 검증에서 순서 교차를 고려한다.
- A/B는 구간 전후 Sleeping=1000, C는 Inactive=1000인지 확인한다. 수치가 다르면 표에 그대로 적는다.
- Time Scale=1, Pause 해제 상태인지 확인한다. 대기 시간은 실시간과 시뮬레이션 진행이 다를 수 있다.

Capture Status와 Console 로그는 수동 진단이다. 측정 구간 중 누르지 않는다.
ReadyAtSnapshot은 누른 한 순간의 상태이며 10초 구간 전체의 안정성을 자동 보증하지 않는다.
이 도구는 프레임 로그나 평균 ms를 자동 수집/계산하지 않는다. Profiler에서 원본 캡처를 저장한다.
10초 기록을 했다는 이유로 임의의 한 프레임 값을 '10초 평균'으로 적지 않는다.
구간 집계 수단을 확보하지 못했다면 구간 평균은 미산출로 남기고 원본 캡처를 보관한다.

## Profiler에서 무엇을 보는가

- CPU Usage: 메인 스레드와 렌더 스레드 시간/주요 마커. 대기 시간이 포함되면 구분한다.
- Physics: FixedUpdate.PhysicsFixedUpdate 시간과 Calls. 프레임 내 누적값과 스텝당 값을 구분한다.
- Rendering: Batches, SetPass, Triangles. 지원/표시 문제 시 Game View Stats를 보조로 사용한다.
- GPU: 해당 플랫폼에서 지원되는 경우에만 수집. 표시되지 않으면 미측정으로 기록한다.
- GC Alloc과 프레임 피크. 전환 비용은 안정 상태 비용과 따로 기록한다.
- `Fragments.Experiment.Transition`은 코드 전환 구간을 찾는 마커다. 이후 프레임의 지연된 렌더/물리 처리 비용 전체를 포함하지 않는다.

B와 C의 개수 지표가 같아도 실제 시간은 같다고 단정할 수 없다.
B/C는 화면에서 파편이 사라지고, C는 충돌 참여까지 달라진다. 게임 품질을 보존한 최종 정책 검증이 아니다.

## Standalone Development Build에서 버튼 사용

커스텀 Inspector와 ContextMenu는 Editor 전용이다. 빌드에서는 기존 Canvas에 UI Button을 만들고 On Click()에 아래 public 메서드를 연결한다.

| 버튼 | FragmentExperimentController 메서드 |
|---|---|
| 기준 캡처 | CaptureBaseline |
| A | ApplyA |
| B | ApplyB |
| C | ApplyC |
| 상태 확인 | CaptureStatus |
| 종료/복원 | EndAndRestore |

각 Button의 On Click() + → FragmentExperiment 오브젝트 드래그 → 해당 메서드 선택.
Canvas/EventSystem은 파편 밖에 두며 프로젝트의 기존 Input System 구성에 맞는 UI 입력 모듈을 사용한다.
같은 UI를 모든 조건에 유지해 조건 사이 UI 비용을 일정하게 한다.
Standalone에서는 Inspector가 없으므로 상태 로그를 Player 로그/연결된 Profiler 환경에서 확인한다.
Development Build + Autoconnect Profiler, Deep Profile OFF를 기본으로 하며 VSync/프레임 제한 설정도 기록한다.

## 확인 체크리스트 (Unity에서 직접 실행)

1. 생성 전 캡처 거부, Awake가 남은 상태 캡처 거부.
2. 1,000개 Sleeping에서 캡처 성공.
3. A→B→C→A: 각 모드의 표시, 등록 수, 활성 수가 설명과 일치.
4. C에서 End And Restore: 파편이 다시 보이고 등록 수 유지.
5. B에서 Controller 비활성화: Renderer 원래 상태 복원.
6. 세션 도중 새 파편 생성: 다음 전환 거부, 종료/복원 가능.
7. 일부 파편 인계/삭제 후 종료: 살아 있는 동일 소유·동일 세대 파편만 복원.
8. C→A 후 Awake가 생겨도 자동으로 Sleep을 강제하지 않음.

검증 범위: 업로드된 두 스크립트와 API 호환 검토, C# 구문 분석. 이 작업 환경에는 Unity Editor/Unity 어셈블리가 없어 Unity 컴파일·PlayMode·빌드 실행은 수행하지 못했다. 위 체크리스트로 프로젝트에서 검증해야 한다.

공식 참고:
https://docs.unity3d.com/6000.0/Documentation/ScriptReference/GameObject.SetActive.html
https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Renderer-enabled.html
