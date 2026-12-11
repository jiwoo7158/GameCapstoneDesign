# GameCapstoneDesign

### Skinned Mesh 동적·국소 파괴와 캐릭터 반응, 파편 관리를 연결하는 Unity 프로젝트

**Unity 6.3 LTS · C# · URP · Runtime Mesh Destruction**

![FinalScene에 배치된 다양한 캐릭터](docs/images/final-scene-overview.png)

<sub>통합 시연 씬 FinalScene의 캐릭터 배치 전경. 현재 씬을 편집 모드에서 렌더링한 이미지입니다.</sub>

## 프로젝트 소개

투사체가 캐릭터에 충돌하면 **충돌 주변의 메시를 실행 중에 절단하고**, 남은 본체와 분리된 파편을 생성합니다. 파괴 결과는 캐릭터의 부위별 손상·행동·애니메이션과 연결되며, 떨어져 나온 파편은 별도의 관리 시스템에서 유지·휴면·복원·회수합니다.

세 명이 개발한 **동적·국소 파괴**, **파괴 상태 캐릭터**, **파편·물리 관리**를 하나의 흐름으로 통합하였습니다. 정해진 부위를 숨기는 연출을 넘어, 현재 애니메이션 자세의 충돌 위치와 투사체 특성을 실제 메시 기하에 반영하는 것을 목표로 합니다.

![충돌 입력에서 본체·캐릭터 상태와 파편 관리로 이어지는 시스템 구조](docs/images/system-overview.svg)

## 세 가지 핵심 시스템

| 시스템 | 주요 기능 | 출력·연계 |
|---|---|---|
| **동적·국소 파괴** | 현재 Pose 충돌 매핑, 표면 전파, 케이지 절단, 단면 생성, 내부 파편화 | 남은 본체 메시, 분리 파편 메시, 파괴 정보 |
| **파괴 상태 캐릭터** | 부위별 손실과 상태 판정, 보행·절뚝거림·기어가기 전환, 애니메이터 연동과 래그돌 | 파괴 상태에 따른 이동·행동·시각적 반응 |
| **파편·물리 관리** | 파편 등록과 소유권, 거리·시야 기반 가시성 처리, 허용된 파편의 휴면·복원, 조건부 회수 | 분리 이후 파편의 수명과 물리 상태 관리 |

### 1. 동적·국소 파괴

OpenFracture의 기본 메시 절단 구조를 확장하여 **Skinned Mesh의 충돌 지점 주변을 동적으로 파괴**합니다.

- **현재 자세의 충돌 위치:** Pose 표면의 충돌 삼각형을 원본 메시 정보와 연결합니다.
- **표면을 따라 전파되는 영향 영역:** 삼각형 인접 관계와 거리·법선·방향 조건으로 주변 표면을 탐색합니다.
- **충돌에 맞춰 생성되는 케이지:** 전파 영역의 외곽, 파괴 깊이와 방향을 이용해 유한한 절단 범위를 구성합니다.
- **투사체별 파괴 형태:** 관통형·둔중형·칼날형의 폭·깊이·방향성 및 파편화 파라미터를 구분합니다.
- **반복 파괴:** 최초 에셋으로 되돌리지 않고, 직전 파괴 후 남은 메시를 다음 충돌의 입력으로 사용합니다.
- **스키닝과 표면 속성 보존:** 원본·Pose 위치, Bone Weight, UV·Normal·Tangent와 출처 정보를 결과 기하에 전달합니다.

### 2. 파괴 상태 캐릭터

파괴된 메시의 부위별 상태를 계산하고 이를 캐릭터의 행동과 애니메이션에 반영합니다.

- 본과 부위의 대응 및 스키닝 정보를 이용한 손실 평가.
- 정상·손상·파괴 상태와 이동·행동 가능 여부 계산.
- 손상 상태에 따른 이동 방식과 Animator 파라미터·레이어 연동.
- 충격 반응, 지면 보정 및 사망 상태의 래그돌 연결.

파괴 시스템은 **기하와 결과 정보**, 캐릭터 시스템은 **그 결과에 따른 상태와 반응**을 담당하도록 분리되어 있습니다.

### 3. 파편·물리 관리

분리된 파편을 등록하고, 파편이 생성된 이후의 상태를 관리합니다.

- 파편 등록·해제와 수명 상태, 생성 메시 소유권 관리.
- 거리와 시야 조건에 따른 렌더링 가시성 처리.
- 허용된 장식용 파편의 안정·수면·주변 조건을 확인한 휴면 처리.
- 재접근 또는 시야 재진입에 따른 휴면 파편 복원.
- 조건부 회수와 소유 오브젝트·메시 정리.

보존할 파편과 회수할 파편은 설정과 허용 조건으로 구분합니다.

## 파괴 알고리즘

```mermaid
flowchart TD
    A[투사체 충돌 정보] --> B[현재 Pose 매핑]
    B --> C[표면 전파]
    C --> D[유한 케이지 생성·사전 분류]
    D --> E[원본 삼각형별 독립 클리핑]
    E --> F[공통 교차 사건·경계 확정]
    F --> G[케이지 면별 독립 단면 생성]
    G --> H[Jittered Grid 파편화]
    H --> I[연결 성분·최종 소속 결정]
    I --> J[본체 재구성·내부 접합면 처리]
    J --> K[남은 본체·파편 출력]
    K --> L[캐릭터 상태 갱신]
    K --> M[파편 등록·관리]
```

### 독립 절단

전체 메시를 평면마다 다시 삼각형으로 구성하는 대신, **현재 입력의 원본 삼각형을 독립적인 계산 단위**로 사용합니다. 삼각형의 공간 범위를 검사하고, 필요한 평면 제약을 상대 좌표 다각형에 적용한 뒤 최종 경계를 삼각분할합니다. 이 과정에서 삼각형별 실제 클리핑을 조건부 병렬 실행합니다.

삼각형 내부에서는 필요한 평면 제약을 순서대로 적용하지만, 그 결과를 전체 중간 메시로 재구성하여 다음 평면에 전달하는 구조와는 다릅니다.

### 독립 단면

표면 교차선과 공통 교차점을 통합하고, 기준점 winding과 케이지 모서리의 내부 구간으로 단면 경계를 확정합니다. 이후 **각 케이지 면의 최종 영역과 삼각분할을 독립적으로 계산**합니다. 인접 면은 동일한 교차 사건과 모서리 구간을 사용합니다.

현재 표면 기반 케이지는 측면 6개와 진입·종료면으로 구성되어 있습니다. 직접 경로의 지원 조건이나 기하 검증을 만족하지 못하는 경우에는 기존 순차 절단·지연 단면 경로를 사용합니다.

### 경계 갱신과 본체 재구성

- 공통 경계 Root를 사용하여 기하 식별과 렌더링 정점 표현을 구분합니다.
- 직접 절단의 최종 경계 편집에서는 **필요할 때 지역 참조를 생성**하여 관련 정점과 삼각형을 갱신합니다.
- 용접·축약 후 영향을 받은 퇴화 기하를 처리하고, 삭제가 있을 때 최종 압축을 수행합니다.
- 내부 파편의 최종 소속을 먼저 결정하고 실제 분리된 영역에 맞춰 본체를 재구성합니다.
- 내부 접합면의 영역 처리와 재사용 가능한 원본 삼각형 복원을 연결합니다.

## 통합 시연 — FinalScene

[FinalScene](Assets/Scenes/FinalScene.unity)에서 세 시스템을 함께 확인할 수 있습니다.

- 여러 휴머노이드 캐릭터에 동일한 파괴 파이프라인을 적용합니다.
- 세 종류의 투사체로 서로 다른 충돌·파괴 형태를 확인합니다.
- 캐릭터의 이동과 파괴 상태 표시를 통해 후속 반응을 관찰합니다.
- 별도 장식용 파편 시연 영역에서 파편 관리 상태를 확인합니다.

| 입력 | 동작 |
|---|---|
| `1` / `2` / `3` | 관통형 / 둔중형 / 칼날형 투사체 선택 |
| `F` | 현재 카메라 방향으로 투사체 발사 |
| `P` | 캐릭터 순찰 이동 켜기·끄기 |
| `W` `A` `S` `D` | 관찰 카메라 이동 |
| `Q` / `E` | 카메라 하강 / 상승 |
| 마우스 우클릭 + 이동 | 카메라 시점 회전 |
| 왼쪽 `Shift` | 카메라 빠른 이동 |

## 시작하기

### 개발 환경

| 항목 | 버전·구성 |
|---|---|
| Unity Editor | **6000.3.9f1** |
| 언어 | C# |
| 렌더링 | Universal Render Pipeline |
| 입력 | Unity Input System |
| 파괴 기반 | 저장소에 포함된 OpenFracture 확장 패키지 |

### 실행

```bash
git clone https://github.com/jiwoo7158/GameCapstoneDesign.git
```

1. Unity Hub에서 내려받은 프로젝트 폴더를 추가합니다.
2. 위 Editor 버전으로 열고 패키지 복원과 에셋 임포트를 완료합니다.
3. `Assets/Scenes/FinalScene.unity`를 엽니다.
4. Play 모드에서 투사체 선택·발사와 캐릭터 반응을 확인합니다.

> **시연 빌드:** 현재 저장된 빌드 설정은 별도 테스트 씬을 선택하고 있습니다. 통합 시연을 빌드할 때는 `FinalScene`을 빌드 대상 씬으로 선택하세요.

## 소스 구성

국소 파괴 런타임 확장 코드는 **`Packages/com.dgreenheck.openfracture`에 포함**되어 있습니다. `Packages/manifest.json`이 이 로컬 패키지를 참조하므로 확장 소스를 별도로 내려받을 필요가 없습니다.

```text
Assets/
├── Scenes/FinalScene.unity           # 통합 시연 씬
├── Scenes/FinalSceneAssets/          # 시연 입력·UI·재질
├── Scripts/
│   ├── Fracture/                    # 충돌 입력·파괴 제어·연계
│   ├── CharacterDamage/             # 부위 손상·행동·애니메이션
│   └── Fragments/                   # 파편 등록·가시성·수명 관리
├── Han/Prefabs/                     # 추가 캐릭터 모델·재질·프리팹
├── Won/Characters/                  # 캐릭터·애니메이션 에셋
└── Docs/                            # 설계·개발·발표 자료

Packages/com.dgreenheck.openfracture/
├── Runtime/Scripts/Fragment/        # 케이지·절단·단면·파편화·재구성
├── Runtime/Scripts/Options/         # 파괴·절단 설정
└── Tests/                          # 기존 기하 알고리즘 테스트
```

### 주요 구현

| 구현 | 위치 |
|---|---|
| 충돌과 파괴 시스템 연결 | [CharacterDestructionController.cs](Assets/Scripts/Fracture/CharacterDestructionController.cs) |
| 현재 자세의 충돌 매핑 | [SkinnedMeshPoseMapper.cs](Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/SkinnedMeshPoseMapper.cs) |
| 표면 전파·케이지 생성 | [ImpactSurfacePropagation.cs](Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/ImpactSurfacePropagation.cs), [ImpactFractureCageBuilder.cs](Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/ImpactFractureCageBuilder.cs) |
| 독립 케이지 절단·단면 | [MeshSlicer.FiniteCage.cs](Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/MeshSlicer.FiniteCage.cs) |
| 내부 파편화 | [JitteredGridFragmenter.cs](Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/JitteredGridFragmenter.cs) |
| 본체 재구성 | [GeometryReconciler.cs](Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/GeometryReconciler.cs) |
| 부위 상태·애니메이션 | [BodyDamageModel.cs](Assets/Scripts/CharacterDamage/Runtime/BodyDamageModel.cs), [BodyDamageAnimatorDriver.cs](Assets/Scripts/CharacterDamage/Runtime/BodyDamageAnimatorDriver.cs) |
| 파편 수명 관리 | [FragmentLifecycleController.cs](Assets/Scripts/Fragments/FragmentFoundation/Runtime/FragmentLifecycleController.cs) |

## 기술 문서

- [국소 파괴 시스템 개발 종합 보고서](Assets/Docs/HanJiwoo/국소_파괴_시스템_개발_종합_보고서.md)
- [독립 절단·단면·경계 최적화 발표 자료](Assets/Docs/HanJiwoo/14주차발표ppt자료.md)
- [파트별 담당 범위](Assets/Docs/파트%20분배.md)
- [파편 기반 시스템](Assets/Scripts/Fragments/FragmentFoundation)

개발 기록은 작성 당시의 구현과 측정 조건을 포함합니다. 현재 동작을 확인할 때는 런타임 소스를 함께 참고하세요.

<details>
<summary><strong>저장소에서 제외한 로컬 자료</strong></summary>

Unity 생성 폴더, UVCS·로컬 편집기 상태, 원본 백업과 Profiler 측정 자료는 포함하지 않습니다.

- `ProfilerCaptures/`, `ProfileAnalyzer/`, `Assets/Kim/pData/`
- `SourceBackups/`
- `Assets/FragmentLayout_1125_123919.asset` 및 해당 `.meta`

위 배치 에셋은 파편 369개의 상태와 메시를 저장한 성능 비교용 스냅샷입니다. `FragmentProjectileIntegrationTest` 씬의 `FragmentDisposalBenchmark`가 참조하며, 에셋이 없는 GitHub 복사본에서는 이 저장 배치를 이용한 복원·비교를 실행할 수 없습니다. `FinalScene`의 일반 국소 파괴 시연과는 별도입니다.

</details>

## 기반 오픈소스

메시 절단의 기반으로 **OpenFracture**를 사용하고 프로젝트에 맞게 확장하였습니다. 해당 코드의 MIT 라이선스 원문은 [LICENSE.md](Packages/com.dgreenheck.openfracture/LICENSE.md)에 있습니다. 캐릭터·애니메이션·텍스처 등 리소스에는 각 원본의 이용 조건이 적용됩니다.
