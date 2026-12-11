# Unity 동적 국소 파괴 시스템 발표 PPT 제작 자료

> 조사 기준일: 2026-11-20  
> 현재 개발 상태: **3단계 진행 중**  
> 목적: 실제 프로젝트 코드와 테스트를 근거로 발표 슬라이드와 발표자 설명을 구성하기 위한 기술 원고

## 조사 기준과 근거 범위

이 문서는 현재 소스 코드를 최우선 근거로 작성했다. 프로젝트의 주차별 문서와 OpenFracture 문서는 설계 의도와 변화 배경을 파악하는 보조 자료로만 사용했으며, 문서와 코드가 다를 경우 현재 코드의 동작을 기준으로 정리했다.

- 현재 생산 코드: `Assets/Scripts/Fracture`, `Packages/com.dgreenheck.openfracture/Runtime`
- 회귀 테스트: `Packages/com.dgreenheck.openfracture/Tests/Runtime`
- 보조 문서: `Assets/Docs/HanJiwoo`의 구현 설계, 주차별 작업 정리, 기존 발표 자료
- 버전 이력 한계: 현재 작업 폴더는 Git 저장소가 아니며 `.plastic` 작업공간만 존재한다. Plastic SCM 조회도 인증 실패로 사용할 수 없었다. 따라서 커밋 단위의 추가·삭제 시점은 확정하지 않고, 현재 코드와 문서 양쪽에서 확인되는 변화만 서술한다.

발표에서 사용할 핵심 문장은 다음과 같다.

> **애니메이션 중인 캐릭터의 실제 피격 표면을 찾아 동적인 볼록 케이지로 국소 영역만 절단하고, 내부는 방향성 Jittered 평면으로 파편화하며, 남은 영역은 기존 Skeleton과 Animator를 유지하는 하나의 Skinned Mesh로 다시 구성했다.**

---

# 1. 프로젝트 개요

## 1.1 프로젝트 목표

일반적인 런타임 Mesh 절단은 정적인 Mesh를 평면으로 두 조각 내는 데 집중한다. 이 프로젝트는 그보다 한 단계 확장하여 다음을 동시에 달성하는 것을 목표로 한다.

- 투사체가 맞은 위치 주변만 동적으로 파괴한다.
- 현재 애니메이션 자세에서 실제로 맞은 표면을 기준으로 파괴한다.
- 캐릭터 전체를 정적 Mesh로 바꾸지 않고 남은 본체의 스키닝과 애니메이션을 유지한다.
- 분리된 국소 영역만 추가 파편화하여 물리 파편을 만든다.
- 절단 경계를 단면으로 막아 내부가 비어 보이지 않게 한다.
- 반복 피격 시 직전 Remaining Mesh를 다음 파괴 입력으로 사용할 수 있게 한다.

기반 절단기는 OpenFracture의 평면 절단 구조를 사용하지만, 캐릭터 국소 파괴에 필요한 현재 자세 매핑, 표면 전파, 동적 케이지, Skinned Mesh 데이터, 본체 재결합, 경계 연결성 처리 등을 프로젝트에 맞게 확장했다.

## 1.2 일반적인 정적 Mesh 파괴와의 차이

| 구분 | 일반 정적 Mesh 절단 | 현재 시스템 |
|---|---|---|
| 충돌 기준 | 오브젝트 Transform 또는 정적 정점 | 현재 애니메이션 자세의 표면 삼각형 |
| 파괴 범위 | 전체 평면 절단 또는 고정 영역 | 연결된 충격 표면에서 생성한 동적 국소 케이지 |
| 정점 속성 | Position, Normal, UV 중심 | Tangent, Bone Weight, Bind Pose까지 보존·보간 |
| 본체 출력 | 정적 조각 | 기존 Animator와 Skeleton을 유지하는 Remaining Skinned Mesh |
| 파편 출력 | 일반 Mesh 조각 | 케이지 내부 후보 중 선택된 정적 Physics Debris |
| 반복 파괴 | 원본 또는 별도 상태 | 직전 Remaining Mesh를 다시 절단 가능 |

## 1.3 주요 기술적 특징

1. `SkinnedMeshPoseMapper`가 Bake된 현재 자세의 충돌을 원본 메시 삼각형에 대응시킨다.
2. `ImpactSurfacePropagation`이 실제로 간선을 공유하는 표면을 따라 충격 영향을 전파한다.
3. `ImpactFractureCageBuilder`가 전파된 표면 외곽과 투사체 방향으로 볼록 케이지 평면을 만든다.
4. `MeshSlicer`가 여러 케이지 평면을 순차 적용하며 교차점과 양쪽 Mesh를 만든다.
5. `CutBoundaryLoopExtractor`가 절단 선분을 무방향 연결 그래프로 해석해 단면 경계를 찾는다.
6. Ear Clipping을 우선 사용하고, 실패한 경계에 기존 `ConstrainedTriangulator`를 적용한다.
7. 케이지 내부만 방향성 Jittered 평면으로 재분할한다.
8. 남을 영역은 `SkinnedMeshBodyCombiner`가 하나의 Skinned Mesh로 결합한다.

### 발표용 시각 자료 제안

- 왼쪽에는 일반적인 정적 Mesh 절단, 오른쪽에는 애니메이션 캐릭터 국소 파괴를 배치한다.
- 오른쪽 그림에는 `현재 자세 충돌 → 국소 케이지 → Remaining Mesh + Debris` 세 장면만 강조한다.
- Unity 자료는 원본 캐릭터, 케이지 Gizmo, 파괴 후 Remaining Mesh와 Debris가 함께 보이는 화면이 적합하다.

---

# 2. 개발 단계와 기술적 변화

단계 구분은 프로젝트에서 사용하는 개발 계획을 따른다. 아래 내용은 커밋 순서를 재구성한 것이 아니라, 각 단계의 목표와 현재 코드에 남아 있는 결과를 연결한 것이다.

## 2.1 1단계: 기존 절단 및 단면 생성 구조 분석

### 문제

OpenFracture의 기본 평면 절단만으로는 애니메이션 캐릭터의 현재 자세, Bone Weight, 다중 SubMesh, 국소 파괴 영역, 본체와 파편의 서로 다른 출력 목적을 처리할 수 없었다.

### 접근 및 구현

- `MeshVertex`와 `FragmentData`가 Bone Weight와 Bind Pose를 운반하도록 확장했다.
- 새 교차 정점은 위치뿐 아니라 Normal, UV, Tangent, Bone Weight를 같은 보간 비율로 계산한다.
- 원본 Material SubMesh를 유지하고 마지막 슬롯 하나를 절단면 전용 SubMesh로 정규화했다.
- 본체 후보와 내부 후보를 분리한 뒤, 내부 후보에만 추가 파편화를 적용하는 구조를 만들었다.
- `TriangleProvenance`로 원본 표면과 생성된 절단면의 출처를 구분했다.

### 현재 남아 있는 구조

- `FragmentData`, `MeshSlicer`, `GeometryReconciler`, `SkinnedMeshBodyCombiner`
- 원본 SubMesh 수 + 절단면 SubMesh 1개라는 안정적인 출력 구조
- 현재 자세 좌표인 `slicePosition`과 최종 출력 좌표인 `position`의 역할 분리

## 2.2 1-1단계: 절단 오류 진단 체계 구축

### 문제

단면이 보이지 않는 현상만으로는 교차점 누락, 열린 경계, 분기, 자기 교차, 삼각분할 실패, 후속 전달 손실을 구분하기 어려웠다.

### 접근 및 구현

`CutBoundaryDiagnostics`와 요청 단위 요약을 추가하여 다음 항목을 기록한다.

- 처리·교차 삼각형 수와 교차 계산 실패
- 원시/용접 후 절단 정점과 제약선 수
- 연결 성분과 정점 차수
- 자연 폐곡선, 열린 경로, 분기 성분
- 복구된 루프
- Ear Clipping과 CDT 호출 결과
- 생성된 단면 삼각형과 제거된 퇴화·중복 간선
- 절단 작업, 케이지 평면, 내부 분할 시도 식별 정보

진단은 결과를 바꾸는 복구 엔진이 아니라, 어느 처리 단계에서 경계가 불완전해졌는지 구분하는 관찰 장치로 유지된다.

## 2.3 2단계: 절단 경계 추출 및 연결성 개선

### 기존 방식

제약선의 `v1 → v2` 방향에 의존하는 순회는 기하학적으로 같은 폐곡선이라도 선분 방향이 섞이면 경계를 찾지 못할 수 있었다.

### 발생한 문제

- 정상적인 폐곡선이 열린 경로처럼 분류될 수 있었다.
- 한 평면이 여러 독립 표면을 통과할 때 서로 다른 경계를 잘못 연결할 위험이 있었다.
- 차수 2 그래프라도 실제 2D 투영에서 자기 교차하는 경계를 단면으로 사용하면 잘못된 삼각형이 생성될 수 있었다.

### 변경한 기술적 접근

- 케이지 평면 ID별로 제약선을 먼저 분리한다.
- 양방향 인접 관계를 구성한다.
- 모든 정점의 차수가 2인 하나의 연결 성분을 단순 폐곡선 후보로 순회한다.
- 투영 면적, 연속 중복점, 비인접 선분 교차를 검사한다.
- 유효한 독립 경계는 각각 별도의 `CutBoundaryLoop`로 전달한다.
- 무방향 단순 루프가 아닌 데이터에만 기존 방향 순회와 제한적인 열린 체인 복구 경로가 남는다.

### 현재 적용 방식

무방향 단순 폐곡선 추출이 우선 경로다. 기존 방향 기반 탐색은 완전히 삭제된 것이 아니라 비정상·레거시 입력을 처리하는 보조 경로로 남아 있다.

## 2.4 3단계: 절단 알고리즘·정점 처리·단면 생성 개선

현재 진행 중인 단계에서 실제 코드에 반영된 핵심 변화는 다음과 같다.

- 서로 다른 유효 출처의 정점을 단순히 위치가 가깝다는 이유로 용접하지 않는다.
- 원본 표면과 이전 단면이 같은 기하학적 원본 간선의 동일 교차점을 표현하면 재사용할 수 있다.
- 평면 위 기존 정점은 경계 그래프에만 기록하고 불필요한 렌더링 정점을 추가하지 않는다.
- 원본 정점은 실제 보존 삼각형이 참조할 때만 결과 Mesh에 지연 매핑한다.
- `ToMesh()`는 참조되는 정점만 압축하고 모든 삼각형 인덱스를 다시 매핑한다.
- 직접 연결된 짧은 경계 간선을 경계 크기의 0.25% 기준으로 축약한다.
- 본체와 반대쪽 결과의 공유 경계 정점을 함께 이동해 T-junction을 방지한다.
- 자기 교차 선분 판정에서 외적의 면적 단위와 거리 tolerance를 비교하던 오류를 실제 점-선분 거리 계산으로 수정했다.
- Ear Clipping이 항상 같은 모서리부터 제거해 fan 형태가 집중되던 문제를 회전 탐색으로 완화했다.
- CDT의 외부 영역 판정은 제약선 방향이 아니라 even-odd 영역 판정을 사용한다.

### 단계별 발표 구성 제안

한 슬라이드에 다음 네 줄을 수평 타임라인으로 배치하면 좋다.

```text
구조 분석 → 진단 계측 → 무방향 경계 추출 → 정점·단면 정확성 및 단순화
```

각 단계 아래에는 “문제 한 문장 + 대표 코드명 한 개 + 검증 결과 한 개”만 표시하고, 상세 알고리즘은 후속 슬라이드에서 설명한다.

---

# 3. 전체 시스템 구조

## 3.1 런타임 처리 파이프라인

```text
ProjectileFractureImpact
  충돌점·노멀·진행 방향·속도·질량·파괴 유형
        ↓
CharacterDestructionController
  파괴 요청 총괄 및 대상 SkinnedMeshRenderer 선택
        ↓
SkinnedMeshPoseMapper
  현재 애니메이션 자세의 피격 삼각형을 원본 Mesh 좌표로 대응
        ↓
ImpactSurfacePropagation
  간선으로 연결된 표면을 따라 충격 영향 전파
        ↓
ImpactFractureCageBuilder
  전파 영역의 볼록 외곽 + 충돌 깊이로 케이지 평면 생성
        ↓
Fragmenter / MeshSlicer
  케이지 평면 순차 절단, 바깥 본체 후보와 내부 후보 분리
        ↓
CutBoundaryLoopExtractor
  제약선 연결 성분과 폐곡선 추출
        ↓
Ear Clipping → 실패 시 ConstrainedTriangulator
  본체와 내부 후보에 반대 winding의 단면 생성
        ↓
GeometryReconciler
  순차 절단에서 남은 본체 표면과 대응 단면 재구성
        ↓
JitteredGridFragmenter
  이름과 달리 실제로는 방향성 적응형 Jittered 평면 분할
        ↓
SelectiveFragmentSeparator
  떨어질 Debris와 본체에 붙일 조각 선택
        ↓
SkinnedMeshBodyCombiner
  보존 본체 + 부착 조각을 하나의 Remaining Mesh로 결합
        ↓
Remaining Skinned Mesh + Physics Debris
```

## 3.2 핵심 클래스와 책임

| 모듈 | 핵심 책임 | 주요 코드 |
|---|---|---|
| 충돌 입력 | 투사체 물리량과 충돌 정보를 파괴 요청으로 전달 | `ProjectileFractureImpact` |
| 요청 제어 | 렌더러 선택, 파괴 유형 옵션, 전체 단계 실행 | `CharacterDestructionController` |
| 현재 자세 매핑 | Bake된 자세의 충돌을 원본 삼각형으로 환산 | `SkinnedMeshPoseMapper.TryMapImpact()` |
| 표면 전파 | 연결 삼각형 그래프에서 영향 영역 계산 | `ImpactSurfacePropagation.Calculate()` |
| 케이지 | 전파 표면의 볼록 외곽을 절단 평면으로 변환 | `ImpactFractureCageBuilder.TryCreateSurfaceRegionPlanes()` |
| 평면 절단 | 삼각형 분류, 교차점 보간, 양쪽 결과 생성 | `MeshSlicer.SliceWithResult()` |
| 경계 추출 | 무방향 폐곡선과 비정상 경계 판별 | `CutBoundaryLoopExtractor.ExtractClosedLoops()` |
| 단면 | Ear Clipping 우선, CDT 보조 경로 | `BuildCapTriangles()` |
| 정점 관리 | 출처 용접, 단순화, 압축, 인덱스 재매핑 | `FragmentData` |
| 내부 파편화 | 목표 크기 기반 Jittered 평면 재분할 | `JitteredGridFragmenter.Fragment()` |
| 파편 선택 | 충격 강도·거리·본체 연결성으로 분리 여부 결정 | `SelectiveFragmentSeparator.Select()` |
| 본체 출력 | 스키닝 데이터를 유지해 Remaining Mesh 결합 | `SkinnedMeshBodyCombiner.Combine()` |

## 3.3 데이터 흐름에서 중요한 두 좌표

`MeshVertex`에는 절단 판단용 `slicePosition`과 최종 Mesh 출력용 `position`이 분리되어 있다.

- `slicePosition`: 현재 애니메이션 자세에서 케이지와 Mesh가 실제로 만나는 위치를 계산할 때 사용한다.
- `position`: 원본 Skinned Mesh의 로컬 좌표로, Bone Weight와 함께 최종 애니메이션 본체를 구성한다.

케이지 추출이 끝나면 내부 파편화는 다시 원본 좌표계의 절단 평면을 사용하므로 `ResetSlicePositionsToSource()`로 두 좌표의 역할을 전환한다.

### 발표용 시각 자료 제안

- 파이프라인을 세 색으로 구분한다: 입력/영향 계산, 기하 처리, 출력.
- `slicePosition`과 `position`은 같은 정점의 “현재 자세 계산 좌표 / 원본 스키닝 좌표”로 겹쳐 그린다.
- 실제 코드 캡처는 `CharacterDestructionController.TryApplyLocalFractureImpact()`의 호출 묶음만 사용한다.

---

# 4. 국소 파괴 케이지

## 4.1 케이지 생성 원리

현재 실제 투사체 경로는 고정 Box 케이지를 사용하지 않는다. `ImpactSurfacePropagation`이 선택한 연결 표면 삼각형의 정점을 충격점 주변의 2D 기준축으로 투영하고, 그 점들의 Convex Hull을 구한다.

1. 현재 자세 충돌점을 케이지의 기준점으로 사용한다.
2. 투사체 진행 방향을 깊이축으로 사용한다.
3. 표면 노멀과 파괴 유형의 축으로 접선·종법선 축을 만든다.
4. 영향 삼각형 정점을 2D로 투영한다.
5. 투영점의 Convex Hull을 만들고 최대 10개 경계점으로 단순화한다.
6. 경계의 각 변과 깊이 방향으로 측면 평면을 만든다.
7. 입구와 깊이 끝을 막는 평면 2개를 추가한다.

외곽이 10개 점까지 사용되는 일반적인 최대 구성은 측면 10개 + 끝면 2개, 즉 12개 평면이며 두 단면 링을 형상으로 표현하면 20개 꼭짓점에 대응한다. 다만 현재 코드는 전파된 표면의 Hull이 더 단순하면 경계점을 3~9개만 사용할 수 있으므로 항상 정확히 20개 정점·12면으로 고정된 프리미티브는 아니다.

## 4.2 정점 탐색의 역할

여기서 탐색하는 정점은 최종 단면 정점을 미리 정하는 것이 아니다. 충격이 도달한 연결 표면의 외곽을 추정하여 케이지의 측면 방향을 결정하는 입력이다. 실제 절단 경계 정점은 이후 케이지 평면과 원본 Mesh 삼각형 간선의 교차에서 별도로 생성된다.

따라서 케이지가 최대 20개 꼭짓점으로 표현되더라도, 고밀도 원본 Mesh와 만나는 절단 경계는 그보다 많은 교차 정점을 가질 수 있다.

## 4.3 충격 정보와 형상 변화

- 충돌 위치: 케이지 기준점
- 진행 방향: 깊이축
- 충격 반경과 표면 전파: 횡단면 외곽
- 관통 깊이와 파괴 유형: 깊이와 횡단면 스케일
- Blade 유형의 축: 긴 방향성을 가진 횡단면 구성

`TryCreateBoxCagePlanes()`는 테스트와 수동 케이지 시험 경로에 남아 있지만, 실제 투사체 런타임 경로는 `TryCreateSurfaceRegionPlanes()`를 호출하며 동적 케이지 생성 실패 시 고정 Box로 조용히 대체하지 않는다.

### 발표용 시각 자료 제안

- 영향 삼각형을 색칠한 캐릭터 표면 → 2D 투영점 → Convex Hull → 깊이를 준 케이지 순서로 4단 도식을 만든다.
- “케이지 꼭짓점 ≠ 실제 Mesh 교차점”을 별도 주석으로 표시한다.
- 관련 코드: `ImpactSurfacePropagation.cs`, `ImpactFractureCageBuilder.cs`

---

# 5. Mesh 절단 알고리즘

## 5.1 평면에 따른 삼각형 분류

`MeshSlicer.SliceWithResult()`는 원본 정점과 기존 절단 정점의 `slicePosition`을 평면에 대해 분류한다. 평면 위 정점은 명시적인 상태로 처리하여 해당 정점을 공유하는 인접 삼각형이 양쪽 결과에서 같은 절단 끝점을 사용하도록 한다.

- 세 정점이 같은 쪽: 해당 결과 Mesh에 삼각형 유지
- 평면을 가로지름: 교차점 보간 후 1개 또는 2개의 삼각형으로 분할
- 평면 위 정점·간선: 중복 렌더링 정점을 만들지 않고 기존 표면 정점과 경계 그래프를 연결

모든 원본 Material SubMesh를 각각 처리한 다음, 마지막에 기존 절단면 전용 SubMesh도 같은 평면으로 다시 절단한다. 이 구조 때문에 여러 케이지 평면을 순차 적용해도 앞선 단면이 새 케이지 경계에 맞춰 잘릴 수 있다.

## 5.2 교차 정점 보간과 양쪽 결과

교차점은 삼각형 간선과 평면의 교차 비율로 계산하며 다음 속성을 함께 보간한다.

- 원본 로컬 Position
- 현재 자세 `slicePosition`
- Normal과 UV
- Tangent
- Bone Weight

한 교차점은 본체 쪽과 내부 후보 쪽 경계에 같은 기하 위치로 전달된다. 단면 렌더링은 표면과 다른 Normal·UV를 사용하므로 같은 기하 위치에도 렌더링 정점 표현이 분리될 수 있지만, 경계 그래프의 기하 정점은 공유 관계를 유지한다.

## 5.3 동일 교차점 재사용과 출처 정보

`CutVertexSource`는 교차 정점이 어떤 원본 간선에서 왔는지 기록한다. `FragmentData.FindCoincidentCutVertex()`는 다음 우선순위로 기존 교차점을 재사용한다.

1. 같은 유효 출처
2. 출처가 없는 레거시 데이터의 위치 일치
3. 출처 표현은 다르지만 같은 기하학적 원본 간선 위의 같은 교차점

반대로 서로 다른 유효 출처는 위치만 비슷하다는 이유로 합치지 않는다. 이는 피부, 의상, 장비처럼 공간상 가까워도 독립된 표면이 하나의 분기 정점으로 합쳐지는 것을 막기 위한 결정이다.

## 5.4 다중 평면 순차 절단

`Fragmenter.ExtractSkinnedMeshLocalCageGeometry()`는 케이지 평면을 순서대로 적용한다.

- 각 평면의 바깥 결과는 본체 보존 후보로 수집한다.
- 안쪽 결과만 다음 케이지 평면으로 전달한다.
- 마지막까지 안쪽에 남은 결과가 내부 파편화 후보가 된다.
- `GeometryReconciler`가 바깥 결과와 대응 경계를 본체 데이터로 재구성한다.

이 방식은 전체 Boolean 엔진을 도입하지 않고 기존 평면 절단기를 반복 사용하여 볼록 국소 영역을 추출한다.

### 발표용 시각 자료 제안

- 삼각형 하나가 평면을 가로지를 때 `2개 교차점 → 양쪽 삼각형`으로 나뉘는 그림을 사용한다.
- 12개 케이지 평면 중 3개 정도만 예시로 표시하여 “바깥은 수집, 안쪽만 다음 평면” 흐름을 보여 준다.
- 관련 코드: `MeshSlicer.SplitTriangles()`, `Fragmenter.ExtractSkinnedMeshLocalCageGeometry()`

---

# 6. 절단 경계 추출 및 단면 생성

## 6.1 절단 경계가 중요한 이유

교차 삼각형 하나는 절단 평면 위에 선분 하나를 만든다. 전체 단면을 만들려면 이 선분들을 올바른 폐곡선으로 연결해야 한다. 한 끝점이 누락되거나 다른 표면과 잘못 합쳐지면 열린 경로, 분기, 자기 교차가 생기며 삼각분할할 수 없는 경계가 된다.

## 6.2 방향 기반 처리에서 무방향 경계로

| 항목 | 기존 방향 의존 처리 | 현재 우선 처리 |
|---|---|---|
| 연결 기준 | `v1 → v2` 방향 | 양 끝점의 무방향 인접 관계 |
| 정상 루프 조건 | 방향 순회가 이어짐 | 연결 성분의 모든 정점 차수가 2 |
| 혼합 방향 선분 | 루프 누락 가능 | 같은 기하 루프로 추출 가능 |
| 독립 영역 | 방향 순회 결과에 의존 | 연결 성분별로 분리 |
| 자기 교차 | 후속 삼각분할에 전달될 위험 | 2D 투영에서 사전 거부 |

현재 `CutBoundaryLoopExtractor`는 케이지 평면별로 선분을 분리한 뒤 무방향 단순 사이클을 먼저 추출한다. 유효하지 않은 차수 2 성분은 방향 기반 보조 경로로 우회하지 않고 자기 교차·퇴화 경계로 거부한다.

## 6.3 경계 유효성 검사

폐곡선 후보는 3D 좌표에서 가장 안정적인 축을 제거해 2D로 투영한 뒤 다음을 검사한다.

- 투영 면적이 0에 가까운지
- 연속 정점이 tolerance 안에서 겹치는지
- 비인접 간선이 proper crossing 또는 endpoint touch를 만드는지

`SegmentsIntersect()`는 외적 자체를 길이 tolerance와 비교하지 않는다. 외적을 각 선분 길이로 나눈 signed distance와 실제 점-선분 최근접 거리를 `double` 중간 계산으로 비교한다. 따라서 선분 길이에 따라 접촉 판정이 과도하게 달라지던 수치 오류를 줄였다.

## 6.4 단면 생성: Ear Clipping 우선, CDT 보조

현재 실행 순서는 다음과 같다.

1. `TryOrderClosedLoop()`로 경계 순서를 구성한다.
2. 순서를 만들 수 있으면 `TriangulateOrderedBoundary()`가 Ear Clipping을 수행한다.
3. Ear Clipping이 완성되지 못한 경우에만 `ConstrainedTriangulator`를 호출한다.
4. 생성된 같은 경계 정점과 삼각형 인덱스를 양쪽 결과에 공유하고 winding과 Normal을 반대로 적용한다.

Ear Clipping과 CDT 모두 현재 단면 내부에 별도의 중심 정점을 추가하지 않는다. 단면 삼각형 수가 많은 주된 이유는 단면 내부 정점 생성보다 원본 표면과 정확히 맞물려야 하는 경계 정점 수와 반복 절단에서 누적된 경계 세분화다.

## 6.5 Fan 형태 집중 문제 개선

기존 Ear Clipping은 매 반복마다 목록의 같은 방향에서 첫 번째 유효한 귀를 제거했다. 볼록한 다각형에서는 한 반대편 정점에 대부분의 대각선이 모이는 fan 형태가 만들어질 수 있었다.

현재 구현은 귀 하나를 제거한 뒤 다음 탐색을 남은 다각형의 반대편에서 시작한다. 이 변경은:

- 정점이나 삼각형을 추가하지 않는다.
- 단순 다각형의 `N-2` 삼각형 수를 유지한다.
- 내부 대각선이 한 정점에 집중되는 현상을 완화한다.
- Ear Clipping의 기존 유효성 조건과 CDT fallback을 유지한다.

정규 12각형 테스트에서 10개 삼각형이라는 수는 유지하면서 한 정점에 거의 모든 삼각형이 집중되지 않는 것을 검증한다.

## 6.6 CDT 외부 영역 선택 수정

`ConstrainedTriangulator`는 제약선을 Delaunay 삼각분할에 삽입한 뒤 외부 삼각형을 제거한다. 현재 코드는 제약선 방향을 inside/outside 표식으로 사용하지 않고 각 삼각형 중심에 even-odd 테스트를 적용한다. 이로써 방향이 뒤섞인 경계나 오목 경계에서 바깥 영역을 단면으로 선택하는 문제를 줄였다.

### 발표용 시각 자료 제안

- 방향이 섞인 사각형 선분을 왼쪽에, 같은 선분으로 무방향 사이클을 만든 결과를 오른쪽에 배치한다.
- Ear Clipping 비교 그림은 “한 점 중심 fan”과 “회전 탐색으로 분산된 대각선”을 같은 12각형에 표시한다.
- Ear Clipping 성공 경로와 CDT fallback 경로는 작은 분기 흐름도로 표현한다.
- 관련 테스트: `CutBoundaryLoopTests`, `ConstrainedTriangulatorTests`

---

# 7. 정점 관리 및 기하 단순화

## 7.1 기하 정점과 렌더링 정점의 구분

절단 경계에는 기하학적으로 같은 위치라도 서로 다른 렌더링 속성이 필요할 수 있다.

- 원본 표면: 기존 Normal, UV, Tangent 유지
- 단면: 절단 평면 Normal과 평면 투영 UV 사용
- 양쪽 단면: 서로 반대 Normal과 winding 사용

따라서 “같은 위치의 정점 개수”만으로 중복을 판단하지 않는다. 기하 경계 연결은 공유하되 렌더링 속성에 필요한 정점 표현은 유지한다.

## 7.2 Lazy Vertex Mapping

초기 데이터는 원본 정점을 보유하지만, 각 절단 결과에 모든 원본 정점을 복사하지 않는다. `GetOrAddMappedVertex()`는 실제로 보존되는 삼각형이 정점을 참조할 때만 결과의 `Vertices`에 추가한다.

평면 위 기존 정점도 `GetOrAddCutBoundaryVertex()`를 통해 경계 그래프에만 기록할 수 있다. 이를 통해 참조되지 않는 표면 정점이 순차 절단마다 누적되는 것을 방지한다.

## 7.3 `ToMesh()`의 미참조 정점 제거

`FragmentData.ToMesh()`는 최종 Unity Mesh 생성 직전에 모든 SubMesh의 삼각형 인덱스를 검사하여 참조된 정점만 새 배열에 복사한다.

1. 원본 정점과 CutVertex를 합친 전체 인덱스 공간에서 참조 여부를 표시한다.
2. 참조된 Position, Normal, UV, Tangent, Bone Weight만 압축한다.
3. 이전 인덱스를 새 인덱스로 매핑한다.
4. 모든 SubMesh 삼각형을 새 인덱스로 다시 기록한다.

이 기능은 단면 형상을 단순화하는 알고리즘이 아니라, 실패한 경계나 중간 계산에서 남은 **미사용 데이터가 최종 Mesh에 전달되지 않게 하는 압축 단계**다.

## 7.4 출처 기반 정점 용접

`WeldCutFaceVertices()`는 다음 원칙을 사용한다.

- 같은 유효 출처: 용접 가능
- 유효 출처가 없는 기존 데이터: 위치 기반 호환 경로 허용
- 서로 다른 유효 출처: 위치만으로 용접하지 않음
- 같은 기하 원본 간선의 동일 교차점: 출처 표현이 달라도 공유 가능
- 용접 후 0길이·중복 제약선 제거

목표는 정점 수를 무조건 줄이는 것이 아니라, 실제 같은 경계점은 연결하고 독립 표면은 분리하는 것이다.

## 7.5 연결된 경계 간선 축약

`SimplifyConnectedCutBoundary()`는 닫힌 차수 2 절단 경계에서 직접 연결된 짧은 간선만 축약한다.

- 설정: `SliceOptions.cutBoundarySimplificationRatio`
- 기본값: `0.0025f`, 즉 경계 로컬 span의 0.25%
- 연결되지 않은 정점은 공간상 가까워도 합치지 않는다.
- 하나의 축약 그룹이 0.25% 범위를 넘어 연쇄적으로 커지지 않게 제한한다.
- 루프가 최소 3개 정점 아래로 줄지 않게 한다.
- 본체 쪽과 반대쪽 표면 정점을 같은 대표점으로 이동한다.
- 축약으로 퇴화한 표면 삼각형과 제약선을 정리한다.

현재 안전 범위는 원본 표면에서 생성된 경계 선분이다. 이전 `CutFaceSubMesh` 내부를 다시 자른 선분은 기존 단면의 내부 삼각분할까지 국소 재구성해야 하므로 축약 대상에서 제외된다. 이는 0.25% 단순화가 구현되지 않았다는 뜻이 아니라, 현재 적용 범위를 기존 단면 내부까지 무리하게 확장하지 않았다는 뜻이다.

## 7.6 단순화 전후 검증 가능한 결과

결정론적 단위 테스트에서는 직접 연결된 짧은 경계를 다음처럼 검증한다.

- 경계 정점 5개 → 4개
- 제약선 5개 → 4개
- 양쪽 표면의 공유 경계 위치 동시 갱신
- 축약으로 퇴화한 표면 삼각형 제거

이 수치는 특정 테스트 형상의 결과이며 Guard02 전체 파괴의 평균 감소율로 일반화하지 않는다.

### 발표용 시각 자료 제안

- “가깝지만 연결되지 않은 두 점은 유지 / 직접 연결된 짧은 간선은 축약” 비교 그림을 사용한다.
- `5 vertices → 4 vertices` 테스트 도식을 단순화 대표 사례로 사용한다.
- Lazy Mapping과 `ToMesh()`는 `전체 원본 정점 → 참조된 정점만 출력` 필터 그림으로 표현한다.
- 관련 코드: `FragmentData.cs`, `SliceOptions.cs`, `SlicedMeshDataTests.cs`

---

# 8. 내부 파편화

## 8.1 실제 적용된 알고리즘

현재 내부 파편화는 `JitteredGridFragmenter`에서 처리한다. 실제 동작은 **충격 방향에 정렬된 세 축을 기준으로 목표 크기를 초과한 후보를 선택하고, 위치와 각도를 제한적으로 흔든 평면으로 반복 절단하는 적응형 Jittered Grid 방식**이다.

발표에서는 다음처럼 설명할 수 있다.

> 케이지 내부 후보를 충격 방향과 목표 크기에 따라 분할하며, 절단 위치와 각도에 Jitter를 적용한다.

## 8.2 처리 과정

1. 케이지 내부 후보의 크기를 충격축·접선축·종법선축으로 투영한다.
2. 각 축의 목표 월드 크기와 비교해 가장 많이 초과한 축을 선택한다.
3. 충격점에서의 깊이에 따라 가까운 조각과 먼 조각의 목표 크기를 조절한다.
4. 선택 축을 기준으로 제한된 각도 jitter를 적용한다.
5. 허용되는 분할 균형 안에서 평면 위치 jitter를 적용한다.
6. 기존 `MeshSlicer`로 절단한다.
7. 단면과 기하 품질이 유효한 두 결과만 채택한다.
8. 목표 크기, 최대 후보 수, 시도 예산에 도달할 때까지 반복한다.

실패한 시도는 원본 후보를 대체하지 않으며 다른 jitter 평면으로 재시도한다. 성공한 결과만 실제 파편 목록에 반영된다.

## 8.3 케이지 절단과 내부 파편화의 경계

- 케이지 절단: 원본 캐릭터에서 국소 영역을 본체와 분리
- 내부 파편화: 이미 분리된 `interiorCandidate`만 세분화

본체의 케이지 바깥 표면은 내부 파편화 입력이 아니다. 다만 분리되지 않도록 선택된 내부 조각은 마지막에 본체에 다시 결합될 수 있다.

## 8.4 파편 선택과 출력

`SelectiveFragmentSeparator`는 모든 내부 조각을 떨어뜨리지 않는다. 충격 강도, 충격점과의 거리, 원본 외부 표면 보유 여부, 본체 경계 접촉 여부를 점수화해 일부를 Debris로 선택한다.

- Detached: 정적 MeshRenderer, Rigidbody, Collider를 가진 물리 파편
- Attached: 보존 본체와 함께 Remaining Skinned Mesh로 결합

### 발표용 시각 자료 제안

- 충격축 기준 3축과 흔들린 절단 평면을 격자 위에 그린다.
- “BSP 트리” 그림은 사용하지 않는다.
- `interiorCandidate` 상자 안에서만 여러 조각으로 나뉘는 그림을 사용해 본체와의 경계를 명확히 한다.
- 관련 코드: `JitteredGridFragmenter.cs`, `InteriorFractureOptions.cs`, `SelectiveFragmentSeparator.cs`

---

# 9. Skinned Mesh와 애니메이션 유지

## 9.1 현재 자세 충돌과 원본 스키닝 좌표 연결

`SkinnedMeshPoseMapper`는 현재 자세를 `BakeMesh()`로 샘플링한다. 투사체 진행 구간과 가장 먼저 교차하는 삼각형을 우선 선택하고, 교차가 없을 때만 제한 거리 안의 최근접 표면을 사용한다.

선택된 현재 자세 삼각형의 Barycentric 좌표를 같은 원본 삼각형에 적용하여 Source Local 충돌점을 복원한다. 진행 방향도 현재 자세의 tangent/bitangent/normal 프레임에서 원본 프레임으로 변환한다.

## 9.2 Bone Weight 보간

절단으로 새 정점이 생기면 양 끝 정점의 Bone Weight를 교차 비율로 보간한다. 여러 본의 가중치를 합치고 정규화하여 절단 경계가 애니메이션 중에도 주변 표면과 함께 움직일 수 있게 한다.

## 9.3 Remaining Mesh 구성

`SkinnedMeshBodyCombiner`는 보존 본체와 부착 조각에서 다음을 모은다.

- Position, Normal, UV, Tangent
- Bone Weight와 Bind Pose
- 원본 Material SubMesh
- 하나의 절단면 SubMesh

결합 Mesh를 기존 `SkinnedMeshRenderer`에 적용하므로 GameObject, Animator, Skeleton, AI와 캐릭터 제어 구조는 유지된다.

## 9.4 물리 파편과의 차이

물리적으로 떨어질 조각은 절단 순간의 형태를 정적 Mesh로 사용하고 Rigidbody와 Collider를 가진다. 즉 같은 파괴 결과에서도 본체는 애니메이션 데이터 중심, Debris는 물리 시뮬레이션 중심으로 출력 목적이 다르다.

### 발표용 시각 자료 제안

- 현재 자세 삼각형과 원본 자세 삼각형을 Barycentric 점선으로 연결한다.
- 절단 교차점의 Bone Weight가 양 끝 정점에서 보간되는 막대그래프를 넣는다.
- 최종 화면에서는 Remaining Mesh에 Skeleton 선을, Debris에는 Rigidbody 아이콘을 표시한다.
- 관련 코드: `SkinnedMeshPoseMapper.cs`, `MeshVertex.cs`, `FragmentData.cs`, `SkinnedMeshBodyCombiner.cs`

---

# 10. 개발 과정에서 추가·수정·교체·삭제된 내용

## 10.1 구분 원칙

- **추가**: 현재 코드에서 프로젝트 확장 기능으로 존재하며 실제 호출되는 기능
- **수정**: 기능의 역할은 유지하지만 내부 판정·데이터 처리가 달라진 기능
- **교체**: 현재 실행 경로에서 이전 접근 대신 다른 접근이 우선 사용되는 기능
- **삭제**: 버전 이력으로 실제 제거가 확인된 기능
- **미사용/레거시 명칭**: 코드는 호출되지만 이름이 현재 알고리즘을 정확히 표현하지 않거나, 테스트 경로에만 남은 기능

## 10.2 확인된 변화

| 구분 | 기존 방식 또는 문제 | 현재 적용 내용 | 근거 코드 |
|---|---|---|---|
| 추가 | 정적 Mesh 중심 데이터 | Bone Weight, Bind Pose, Tangent 보존과 교차점 보간 | `MeshVertex`, `FragmentData`, `MeshSlicer` |
| 추가 | 기본 자세 기준 충돌 | 현재 자세 삼각형을 원본 좌표로 매핑 | `SkinnedMeshPoseMapper` |
| 추가 | 고정 범위 중심 | 연결 표면 전파와 동적 볼록 케이지 | `ImpactSurfacePropagation`, `ImpactFractureCageBuilder` |
| 추가 | 첫 결과 조각 중심 | 보존 영역 재구성 및 단일 Remaining Mesh | `GeometryReconciler`, `SkinnedMeshBodyCombiner` |
| 추가 | 절단 실패 위치 불명 | 절단 호출·경계·삼각분할 진단 | `CutBoundaryDiagnostics` |
| 추가 | 위치 중심 중복 처리 | `CutVertexSource`와 `TriangleProvenance` | 관련 Runtime 구조체 |
| 추가 | 모든 경계점 유지 | 직접 연결된 짧은 경계 간선의 0.25% 축약 | `SimplifyConnectedCutBoundary()` |
| 수정 | 모든 원본 정점을 결과에 복사 | 실제 삼각형이 참조할 때 지연 매핑 | `GetOrAddMappedVertex()` |
| 수정 | 임시·미참조 CutVertex가 출력 가능 | `ToMesh()`에서 참조 정점 압축과 인덱스 재매핑 | `FragmentData.ToMesh()` |
| 수정 | 위치만 가까우면 잘못 용접 가능 | 유효 출처와 기하 원본 간선을 함께 고려 | `WeldCutFaceVertices()` |
| 수정 | 외적과 거리 tolerance의 단위 불일치 | signed distance와 실제 점-선분 거리 사용 | `SegmentsIntersect()`, `PointOnSegment()` |
| 수정 | Ear Clipping 대각선이 한 점에 집중 | 다음 귀 탐색을 반대편으로 회전 | `TriangulateOrderedBoundary()` |
| 수정 | CDT 외부 영역이 제약선 방향에 영향 | even-odd 영역으로 삼각형 중심 분류 | `DiscardTrianglesViolatingConstraints()` |
| 교체 | 방향성 선분 순회가 정상 루프를 놓침 | 무방향 차수 2 단순 사이클을 우선 사용 | `CutBoundaryLoopExtractor` |
| 교체 | 고정 박스형 런타임 파괴 범위 | 전파된 표면의 볼록 외곽 기반 케이지 | `TryCreateSurfaceRegionPlanes()` |
| 교체 | 고정 수·과거 BSP로 해석되는 파편화 | 목표 크기 기반 방향성 Jittered 평면 분할 | `JitteredGridFragmenter.Fragment()` |

## 10.3 현재 남아 있는 레거시와 삭제 확인 범위

- `JitteredGridFragmenter`는 현재 내부 파편화 실행 경로에서 호출되며, 클래스·파일명과 진단·성능 측정 명칭을 Jittered Grid로 통일했다.
- `TryCreateBoxCagePlanes()`는 런타임 투사체의 주 경로는 아니지만 테스트와 수동 케이지 시험에서 사용되므로 미사용 코드가 아니다.
- 방향 기반 루프 추출은 무방향 경로로 완전히 삭제되지 않았고 보조 경로로 남아 있다.
- Git/Plastic 이력을 확인할 수 없으므로 실제 파일 삭제로 확정할 수 있는 항목은 이 문서에서 별도 주장하지 않는다.

### 발표용 시각 자료 제안

- “추가/수정/교체”를 색으로 구분한 3열 표를 사용한다.
- “삭제”는 확인되지 않은 내용을 채우지 말고, 레거시 명칭과 현재 동작 차이를 별도 주석으로 설명한다.
- 발표에서는 가장 중요한 세 변화만 강조한다: 현재 자세 매핑, 무방향 경계, Jittered 내부 파편화.

---

# 11. 구현 결과와 검증

## 11.1 실제 구현된 결과

- 현재 자세의 피격 표면을 원본 Skinned Mesh 절단 좌표로 매핑한다.
- 충격이 전파된 표면 외곽에서 매 충돌마다 다른 국소 케이지를 만든다.
- 케이지 평면을 순차 적용해 본체 후보와 내부 후보를 분리한다.
- 여러 독립 절단 경계를 각각 단면으로 삼각분할한다.
- 절단 정점에 Bone Weight와 렌더링 속성을 보간한다.
- 내부 후보만 방향성 Jittered 평면으로 파편화한다.
- 일부 조각은 Physics Debris로 분리하고 나머지는 Remaining Mesh에 결합한다.
- 반복 파괴를 위해 새 Remaining Mesh를 다음 입력으로 사용할 수 있다.

## 11.2 관련 테스트 범위

| 테스트 묶음 | 검증 내용 | 대표 파일 |
|---|---|---|
| 자세 매핑 | 현재 자세 충돌의 원본 삼각형 대응, 진행 경로 첫 표면 선택 | `SkinnedMeshPoseMapperTests.cs` |
| 케이지 | 충돌점·방향·범위 반영, 월드/로컬 평면 변환, 입력 검증 | `ImpactFractureCageBuilderTests.cs` |
| 경계 추출 | 혼합 방향 폐곡선, 독립 루프, 자기 교차 거부, 열린/분기 처리 | `CutBoundaryLoopTests.cs` |
| 교차 판정 | false positive, proper crossing, endpoint touch, 축척 안정성 | `CutBoundaryLoopTests.cs` |
| 삼각분할 | 오목 경계 외부 제거, 제약선 방향 독립성, 퇴화 입력 안전성 | `ConstrainedTriangulatorTests.cs`, `TriangulatorTests.cs` |
| 스키닝 | Bone Weight 보간, Bind Pose와 SubMesh 유지 | `SlicedMeshDataTests.cs` |
| 정점 용접 | 동일 출처 재사용, 다른 출처 분리, 이전 단면 공유점 연결 | `SlicedMeshDataTests.cs` |
| 경계 단순화 | 직접 연결된 0.25% 짧은 간선 축약과 양쪽 표면 갱신 | `SlicedMeshDataTests.cs` |
| 순차 절단 | 닫힌 Cube 2평면 및 12면 케이지의 연결성 | `SlicedMeshDataTests.cs` |
| 파편 선택 | 충격 강도에 따른 Attached/Detached 선택 | `SelectiveFragmentSeparatorTests.cs` |
| 본체/파편 통합 | Skinned 본체 유지, 내부 후보와 Debris 구성 | `SkinnedMeshFragmenterTests.cs` |

## 11.3 현재 코드 기준 회귀 결과

2026-11-20 Unity EditMode 전체 테스트 실행 결과:

- 전체 137개
- 통과 133개
- 실패 4개
- 신규 실패 0개

실패 4개는 이번 경계 단순화·Ear Clipping 변경 이전부터 관리되던 기준선 항목이다. 발표에서는 “전체 테스트가 모두 성공했다”고 표현하지 않고, **집중 회귀 테스트와 12면 순차 절단 테스트가 유지되었으며 신규 회귀가 없었다**고 설명하는 것이 정확하다.

추가로 확인된 집중 결과:

- `FragmentDataTests`: 29/29 통과
- 닫힌 Cube 2평면·12면 순차 절단: 2/2 통과
- 12면 테스트에서 기하학적 열린 간선 0, 비다양체 간선 0
- 정규 12각형 Ear Clipping: `N-2`인 10개 삼각형 유지, 단일 정점 집중 제한 테스트 통과
- 경계 단순화 테스트: 정점 5→4, 제약선 5→4

이 결과는 결정론적 테스트 입력에 대한 검증이며 실제 Guard02 전체 파괴의 평균 성능이나 평균 정점 감소량을 의미하지 않는다.

## 11.4 발표에 활용할 Unity 화면

1. 현재 자세 충돌점과 표면 전파 삼각형
2. 동적으로 생성된 케이지 Gizmo
3. 케이지 추출 직후의 본체 후보와 내부 후보
4. Jittered 분할 후 내부 파편
5. Animator가 계속 동작하는 Remaining Mesh
6. Rigidbody로 분리된 Physics Debris
7. 단면 Material과 Wireframe 비교

시각 자료 옆에는 결과 수치를 과장해서 넣기보다 실제 기능을 설명하는 짧은 문장을 배치한다.

---

# 12. 향후 개선 방향

현재 3단계에서 구현된 구조를 유지하며 다음 순서로 개선한다.

## 12.1 최우선: 단면 소실 안정성 개선

열린 경로, 분기 성분, 실제 자기 교차로 인해 일부 또는 전체 단면이 생성되지 않는 입력의 최초 발생 지점을 계속 개선한다. 실제 자기 교차를 강제로 삼각분할하거나 열린 경로를 무조건 연결하는 방식은 사용하지 않는다.

## 12.2 이후: 정점 단순화 고도화

현재 구현된 0.25% 연결 경계 축약을 기반으로, 이전 `CutFaceSubMesh`를 재절단한 영역도 기존 단면 삼각형과 함께 안전하게 국소 재구성할 수 있는 범위를 검토한다. 기존 단면 내부 정점까지 단순히 이동시키면 열린 간선이 생길 수 있으므로 공유 연결 정보를 함께 갱신해야 한다.

## 12.3 마지막: 성능 최적화

단면 안정성이 확보된 뒤 반복 파괴에서 누적되는 삼각형 수, 절단 시도 수, 임시 할당과 단계별 처리 시간을 동일한 결정론적 입력으로 측정한다. 측정 결과를 바탕으로 실제 병목만 최적화한다.

---

# 발표 구성 예시

다음은 이 문서를 PPT로 옮길 때의 권장 슬라이드 흐름이다.

1. 프로젝트 목표: 애니메이션 캐릭터의 동적 국소 파괴
2. 정적 Mesh 파괴와의 차이
3. 개발 단계 1→1-1→2→3
4. 전체 런타임 파이프라인
5. 현재 자세 충돌 매핑
6. 표면 전파와 동적 케이지
7. 다중 평면 순차 절단
8. 경계 추출: 방향 기반에서 무방향 그래프로
9. 단면 생성: Ear Clipping과 CDT
10. Fan 집중 완화와 CDT 영역 판정 개선
11. 정점 출처·Lazy Mapping·미참조 정점 압축
12. 0.25% 연결 경계 단순화
13. 방향성 Jittered 내부 파편화
14. Remaining Skinned Mesh와 Physics Debris
15. 테스트와 검증 결과
16. 향후 개선 순서

## 발표 마무리 문장

> 기존 OpenFracture의 평면 절단을 단순히 캐릭터에 적용한 것이 아니라, 현재 자세 충돌 매핑부터 동적 케이지, 경계 그래프, 단면 삼각분할, 스키닝 데이터 보존, 내부 파편 선택과 본체 재결합까지 하나의 런타임 파이프라인으로 확장했다. 현재는 단면 소실 안정성을 최우선으로 개선하면서, 이미 적용된 연결 경계 단순화와 정점 압축을 바탕으로 기하 복잡도와 실행 비용을 단계적으로 줄이고 있다.

---

# 주요 소스 경로 색인

| 주제 | 경로 |
|---|---|
| 투사체 충돌 | `Assets/Scripts/Fracture/ProjectileFractureImpact.cs` |
| 전체 요청 제어 | `Assets/Scripts/Fracture/CharacterDestructionController.cs` |
| 현재 자세 매핑 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/SkinnedMeshPoseMapper.cs` |
| 충격 표면 전파 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/ImpactSurfacePropagation.cs` |
| 케이지 생성 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/ImpactFractureCageBuilder.cs` |
| 국소 파괴 실행 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/Fragmenter.cs` |
| 평면 절단·단면 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/MeshSlicer.cs` |
| 정점 데이터·단순화 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/FragmentData.cs` |
| 교차점 출처 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/CutVertexSource.cs` |
| 경계 추출 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/CutBoundaryLoopExtractor.cs` |
| CDT | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/ConstrainedTriangulator.cs` |
| 진단 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/CutBoundaryDiagnostics.cs` |
| 내부 Jittered 분할 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/JitteredGridFragmenter.cs` |
| 본체 경계 재구성 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/GeometryReconciler.cs` |
| 파편 선택 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/SelectiveFragmentSeparator.cs` |
| 본체 결합 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Fragment/SkinnedMeshBodyCombiner.cs` |
| 절단 옵션 | `Packages/com.dgreenheck.openfracture/Runtime/Scripts/Options/SliceOptions.cs` |
| 회귀 테스트 | `Packages/com.dgreenheck.openfracture/Tests/Runtime` |

