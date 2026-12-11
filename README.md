# GameCapstoneDesign

Unity 기반 Skinned Mesh 동적·국소 파괴, 파괴 상태 캐릭터 및 파편 관리 통합 프로젝트입니다.

## 프로젝트 실행

- Unity Editor: **6000.3.9f1** (ProjectSettings/ProjectVersion.txt 기준)
- Unity Hub에서 이 폴더를 프로젝트로 추가한 뒤 패키지와 에셋 임포트를 완료합니다.
- 통합 시연 씬: **Assets/Scenes/FinalScene.unity**
- 국소 파괴 런타임 확장은 Packages/com.dgreenheck.openfracture에 포함되어 있습니다.

## 업로드에서 제외한 로컬 자료

- Unity 생성 폴더와 UVCS·로컬 편집기 상태
- ProfilerCaptures, ProfileAnalyzer, Assets/Kim/pData의 측정 자료
- SourceBackups의 원본 백업
- Assets/FragmentLayout_1125_123919.asset 및 해당 .meta

위 배치 에셋은 로컬에 보관한 파편 성능 비교용 스냅샷입니다. FragmentProjectileIntegrationTest 씬의 Fragment Management 오브젝트에 있는 FragmentDisposalBenchmark가 참조합니다. 해당 에셋이 없는 GitHub 복사본에서는 이 저장 배치의 복원·성능 비교를 실행할 수 없습니다. 일반 국소 파괴와 FinalScene 시연은 별도 경로입니다.

현재 저장된 빌드 설정은 FragmentProjectileIntegrationTest 씬을 선택하고 있습니다. 통합 시연 빌드를 만들 때에는 FinalScene을 빌드 씬으로 선택해야 합니다. 업로드 과정에서 기존 씬이나 빌드 설정은 변경하지 않았습니다.

기술 자료는 Assets/Docs에 있습니다. OpenFracture의 라이선스는 Packages/com.dgreenheck.openfracture/LICENSE.md를 확인하십시오.
