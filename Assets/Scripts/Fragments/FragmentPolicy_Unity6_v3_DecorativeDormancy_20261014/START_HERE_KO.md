# v3: 허용한 장식용 파편의 자동 Inactive·복원

이번 목표: 넓은 고정 바닥 위에 서로 떨어진 큐브 100개를 보존하면서 자동 비활성화하고, 재접근 또는 시야 재진입 시 복원한다.
복원 대기열, 우선순위, 투사체 충돌 예측은 이번 범위에 없다. 실제 성능 개선량도 아직 검증하지 않았다.

## 1. 교체 (Play OFF)
현재 Scene과 코드를 먼저 저장/커밋한다.
- Runtime/FragmentVisibilityPolicy.cs → 기존 같은 파일 덮어쓰기.
- Editor/FragmentVisibilityPolicyEditor.cs → 기존 Editor 폴더 같은 파일 덮어쓰기.
- Runtime/FragmentDormancyPermission.cs → 일반 Runtime 폴더에 새로 추가.
기존 두 파일의 .meta를 유지한다. v1/v2/v3를 별도 이름으로 함께 넣지 않는다.
Fragment / FragmentManager / FragmentData / Spawner / FlyCamera는 수정하지 않는다.
새 Inactive 기능의 기본값은 OFF다. 새 파일을 넣는 것만으로 파편을 비활성화하지 않는다.

## 2. 테스트 전용 프리팹 만들기
1. FragmentSystem의 Fragment Test Spawner에서 Fragment Prefab 칸의 기존 프리팹을 확인한다.
2. Project 창에서 그 프리팹을 선택하고 Ctrl+D로 복제한다. 이름 예: Fragment_DecorativeTest.
3. 복제 프리팹을 열고 Fragment가 붙은 루트에 Add Component → Fragment Dormancy Permission 추가.
4. 그 컴포넌트의 Allow Dormancy를 체크하고 프리팹을 저장한다.
5. Fragment Test Spawner의 Fragment Prefab에 복제 프리팹을 넣는다. Hierarchy의 생성된 큐브가 아니라 Project의 프리팹 에셋이다.
6. 루트에는 Rigidbody/BoxCollider/MeshFilter/MeshRenderer/Fragment/FragmentDormancyPermission만 사용한다. 자식, Joint, 다른 MonoBehaviour는 이번 비활성화 실험에서 제외한다.

허용 마커가 없거나 Allow Dormancy가 꺼진 파편은 기존 Renderer 숨김 대상이 될 수 있지만 GameObject Inactive 대상은 아니다.
Play 중에 마커를 새로 추가하지 않는다. 등록 시 구조를 캐시하므로 프리팹 수정 후 새 Play에서 생성한다.

## 3. 바닥과 배치
처음에는 한 번만 +100을 누른다. 반복 생성해서 쌓지 않는다.
- Grid Size: X=10, Y=10 (Spawner의 Y 필드는 월드 Z 방향 개수)
- Gap: 1
- Scale Range: 0.25 ~ 0.4
- Initial Velocity: (0,0,0)
- Spawn On Start: OFF
- SpawnPoint: 바닥 중심 위 약 2m
- Ground: 평평한 고정 Collider, Is Trigger OFF, Rigidbody 없음

기본 Plane을 Ground로 사용한다면 Position=(0,0,0), Rotation=(0,0,0), Scale=(5,1,5), SpawnPoint=(0,2,0) 정도로 시작할 수 있다. 기존 바닥이 충분히 넓다면 유지해도 된다. 낙하 후 모든 큐브가 바닥 위에 있어야 한다.
Ground에 Rigidbody를 추가하거나 Convex를 켜서 해결하는 절차가 아니다. 정적인 Plane Collider를 쓴다.

## 4. FragmentSystem의 기존 Fragment Visibility Policy 설정
| 항목 | 값 |
|---|---|
| Manager | FragmentSystem |
| Distance Target | Main Camera |
| Manual Experiment | None (기존 A/B/C Controller도 비활성화) |
| Hide / Show Distance | 20 / 15 |
| Sleep Delay / Check Interval | 3 / 0.25 |
| Protect In View | ON |
| View Camera | Main Camera |
| View Bounds Padding / Out Of View Delay | 0.5 / 0.5 |
| Enable Dormancy | ON |
| Allowed Ground | Hierarchy의 Ground Collider |
| Deactivate / Reactivate Distance | 40 / 30 |
| Dormant Sleep Delay | 5 |
| Dormant Out Of View Delay | 2 |
| Ground Tolerance / Neighbour Padding | 0.15 / 0.1 |

Manual Experiment에는 Main Camera를 넣지 않는다. View Camera와는 다른 칸이다.

## 5. 첫 실행: 생성 → 비활성 → 시야 복원
1. 새 Play → Validate Settings → +100을 한 번만 누른다.
2. 큐브가 바닥에 정착하도록 기다린다. Manager의 Capture Snapshot에서 Registered=100, Awake=0, Sleeping=100을 확인한다.
3. Game 화면 우클릭+S로 큐브를 보면서 충분히 멀어진다. 모든 큐브에서 40m 이상 떨어져야 한다. 간격을 넓힌 100개 무리에서는 중앙으로부터 약 60m 정도 떨어지는 것이 편하다.
4. 계속 보고 있는 동안에는 시야 보호로 Inactive가 되지 않아야 한다.
5. 같은 자리에서 파편 전체가 화면 밖이 되도록 반대 방향을 본다. Sleep 관찰시간과 시야 밖 관찰시간이 각각 5초/2초 이상이 되어야 한다. 처음에는 약 6초 기다린다.
6. FragmentSystem Inspector 아래 Decorative Dormancy Status를 확인한다.
   - Status: Running; decorative dormancy
   - Tracked: 100 유지
   - Inactive By Policy: 조건을 충족한 개수만큼 증가
   - Hidden By Policy: Renderer만 숨긴 개수. Inactive 개수는 여기에 중복되지 않는다.
7. Manager Capture Snapshot을 다시 누른다. 전부 전환했다면 Registered=100, Inactive=100, MissingBody=0.
8. 같은 자리에서 카메라만 다시 파편 쪽으로 돌린다.
   - 화면 안 파편이 다음 검사에서 복원된다.
   - 전부 시야 안이면 Inactive By Policy=0, Reactivate Transitions=100.
   - Registered는 계속 100. Awake/Sleeping은 복원 직후 달라질 수 있다. 강제 Sleep을 호출하지 않는다.

모든 파편이 허용/정착/거리/시야/바닥/이웃 검사 조건을 만족해야 100이 된다. 100 미만이라고 무조건 오류는 아니다.

## 6. 거리 복원만 따로 확인
시야 복원에 가려 거리 조건을 확인하지 못하는 상황을 피한다.
1. 멀리서 다시 파편을 등지고 Inactive 상태로 만든다.
2. 반대 방향을 보는 상태를 유지하면서 S로 뒤로 이동한다. 파편을 등지고 있으므로 이번 S는 파편 쪽으로 접근하는 이동이다.
3. 각 파편의 30m 이내에 들어오면 GameObject가 복원되어 Inactive By Policy가 줄어든다.
4. 여전히 시야 밖이고 20m 이상이라면 이후 Renderer만 다시 숨겨질 수 있다. 즉 Hidden By Policy가 늘어도 물리 복원 실패가 아니다. Manager Snapshot의 Inactive를 함께 확인한다.

## 7. 중단·제외 확인
- Inactive 상태에서 Pause And Restore: 정책으로 비활성화했던 객체가 활성화되고 Inactive By Policy=0.
- Enable Dormancy OFF: 다음 검사에서 복원 후 기존 Renderer 정책으로 돌아감.
- 정책 컴포넌트 체크 OFF: OnDisable에서 즉시 정책 소유 상태 복원.
- View Camera 또는 Allowed Ground 누락: 다음 검사에서 복원하고 Status에 설정 오류 표시.
- 허용 마커 OFF: 해당 대상은 Inactive 불가. 이미 Inactive였다면 다음 검사에서 복원.
- 정책이 끄지 않은 외부 Inactive: 정책이 임의로 켜지 않음.

## 8. 수치 설명/문제 해결
- Inactive By Policy: 정책이 GameObject를 끄고 소유 중인 수. 이번 핵심 지표.
- Hidden By Policy: Renderer만 끈 수. Inactive와 서로 배타적.
- Eligible Outside View: 이번 검사에서 Sleep + 시야 밖 + 허용 마커를 충족한 활성 파편 수. 거리/고립 조건까지 통과했다는 뜻은 아니며 Inactive 대상은 포함하지 않는다.
- Waiting Dormancy Delay: 비활성 거리 밖이지만 Sleep/시야 밖 시간을 기다리는 수.
- Blocked Dormancy: 거리/시간 조건을 통과했지만 구조/바닥/이웃 검사에서 제외된 수.
- Last Dormancy Reason: 마지막 전환/차단 사유. 여러 파편 중 마지막 한 건의 값이다.
- Deactivate / Reactivate Transitions: 누적 전환 횟수. 리셋 버튼으로 초기화하지 않는다.
- Restore Transitions: Renderer 복원 횟수. Inactive로 넘기기 전 Renderer 상태를 정리할 때도 증가할 수 있다. GameObject 복원은 Reactivate Transitions로 본다.

사유별 조치:
- Unsupported structure or physical state: 단일 루트·BoxCollider 하나·자식/Joint/추가 스크립트 없음·부모 없음인지 확인.
- Not settled on the specified flat Ground: 바닥 밖 낙하, 잘못된 Ground 연결, 다른 파편 위 정착, 경사진 바닥 여부 확인.
- Another collider is too close: 큐브가 붙거나 쌓여 있음. 새 Play에서 간격을 넓히고 100개만 생성.
- Neighbour query buffer full: 근처 Collider가 많음. 첫 실험을 더 단순하게 구성.
- Eligible=0: 마커/Allow Dormancy, Sleep 여부, 시야 안 여부 확인.

## 구현과 한계
중앙에서 0.25초마다 검사. 등록된 Inactive도 Manager가 계속 보관한다. 비활성 상태에서는 저장한 월드 Bounds를 써서 시야 재진입을 판단하고, 위치로 거리 복원을 판단한다. 개별 Fragment Update는 없다.

비활성 직전 아래 방향 Raycast로 지정한 Ground를 확인하고, 확장 AABB 이웃 쿼리로 다른 Collider가 가까우면 제외한다. 이는 제한된 장면용 보수적인 필터다. '지지 관계를 완벽하게 분석했다'고 설명하면 안 된다.
비활성 중에는 충돌하지 않으므로 투사체/다른 동적 물체가 접근하는 게임플레이는 지원하지 않는다. 바닥 메시/Collider 형태/부모 구조/파편 컴포넌트를 런타임에 변경하지 않는다. Transform 변경을 관찰하면 복원하지만 그러한 변경 중 안전성을 보장하지 않는다.
정책이 Inactive를 소유하는 동안 다른 시스템에서 해당 객체를 직접 활성/비활성 제어하지 않는다.

소유권 인계는 policy.TryReleaseFragment(fragment, out data)를 사용한다. Manager.TryRelease를 직접 호출하면 정책은 이후 해당 객체를 켜거나 Renderer를 고치지 않는다. Clear Owned는 기존 Spawner가 해제 후 파괴하므로 유지할 수 있다.

정책 OFF 시 복원은 정책 소유이며 동일 등록 세대인 객체에만 적용한다. 재등록되거나 파괴된 객체를 임의 복원하지 않는다. Unity의 물리 속성/위치/속도를 덮어쓰거나 Sleep을 강제하지 않는다.

대기열/프레임당 제한 없음: 조건을 동시에 만족하면 한 검사에서 여러 개가 전환되어 부하가 생길 수 있다. 이번에는 100개부터 확인한다. 기본 Physics Scene·일반 비 XR 카메라 하나를 전제로 한다.

## 교수 설명
"정착 파편 중 명시적으로 허용한 장식용 대상에만 자동 비활성화 정책을 적용했습니다. 거리·시야·Sleep 시간을 조합하고 바닥·주변 Collider 조건으로 적용 범위를 제한했습니다. 객체 등록은 유지하며 접근이나 시야 재진입 때 복원합니다. 현재 단계는 제한된 장면에서 기능 검증이며, 성능 개선과 일반적인 충돌 보존은 아직 검증하지 않았습니다."

## 공식 참고
https://docs.unity3d.com/6000.0/Documentation/ScriptReference/GameObject.SetActive.html
https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Physics.Raycast.html
https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Physics.OverlapBoxNonAlloc.html
