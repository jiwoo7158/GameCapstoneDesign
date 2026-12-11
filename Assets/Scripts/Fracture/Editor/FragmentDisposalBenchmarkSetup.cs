using System;
using Capstone.Fragments;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class FragmentDisposalBenchmarkSetup
{
    public static void Configure(FragmentTestLayout layout, bool quick)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play를 종료한 뒤 빌드 비교를 설정하세요.");
        FragmentTestLayoutWindow.FindContext(out var manager, out var policy, out var camera);
        var retirement = manager.GetComponent<FragmentDecorativeRetirement>();
        var cleanup = manager.GetComponent<FragmentOutOfBoundsCleanup>();
        if (layout == null || layout.version != 2 || !layout.hasCamera || layout.items == null || layout.items.Length == 0)
            throw new InvalidOperationException("실제 Collider를 보존한 새 v2 배치를 카메라와 함께 저장하세요.");
        if (retirement == null || camera == null || cleanup == null || !cleanup.isActiveAndEnabled || !cleanup.IsConfigured)
            throw new InvalidOperationException("카메라 / Retirement / 활성 맵 이탈 정리를 먼저 연결하세요.");
        if (retirement.Mode != FragmentDecorativeRetirement.RetirementMode.ConditionalRetirement || retirement.PlayerTarget != camera.transform || !retirement.IsConfigured)
            throw new InvalidOperationException("동일 거리 비교를 위해 ConditionalRetirement와 Player Target = 정책 View Camera를 지정하세요. 기존 거리·수명 값은 유지됩니다.");
        var scenes = Array.FindAll(EditorBuildSettings.scenes, s => s.enabled);
        if (scenes.Length != 1 || scenes[0].path != FragmentTestLayoutLoader.TestScene)
            throw new InvalidOperationException("Build Profiles에 FragmentProjectileIntegrationTest 씬만 활성화하세요. 프로필별 목록도 확인하세요.");
        Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Configure fragment disposal comparison");
        foreach (var b in manager.GetComponents<MonoBehaviour>())
            if (b is FragmentLayoutBenchmark || b is FragmentRetirementBenchmark || b is FragmentRetirementBuildTest || b is FragmentVisibilityPolicy || b is FragmentDecorativeRetirement)
            { Undo.RecordObject(b, "Suspend policy/test before comparison"); b.enabled = false; PrefabUtility.RecordPrefabInstancePropertyModifications(b); }
        var suite = manager.GetComponent<FragmentDisposalBenchmark>();
        if (suite == null) suite = Undo.AddComponent<FragmentDisposalBenchmark>(manager.gameObject);
        Undo.RecordObject(suite, "Configure disposal suite");
        var settings = new SerializedObject(suite);
        settings.FindProperty("layout").objectReferenceValue = layout;
        settings.FindProperty("viewCamera").objectReferenceValue = camera;
        settings.FindProperty("quickComparison").boolValue = quick;
        settings.ApplyModifiedProperties(); suite.enabled = true;
        PrefabUtility.RecordPrefabInstancePropertyModifications(suite);
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene); Undo.CollapseUndoOperations(group);
        EditorUserBuildSettings.development = true; EditorUserBuildSettings.connectProfiler = false;
        Selection.activeGameObject = manager.gameObject;
        Debug.Log("[DisposalSuite] 씬 저장 후 Build And Run. 수동 발사로 저장한 배치를 OFF / 비활성화 / 삭제 조건에서 복원합니다. 발사는 하지 않습니다. 결과: FragmentDisposalBenchmarks. 빠른 비교는 수명 5초·장기 잔존 10초·1회, 약 60초 + 복원/로딩 시간입니다. 일부 파편이 남을 수 있는 예비 확인용입니다. 최종은 기존 수명·장기 기준·3회입니다.", manager);
    }
}
