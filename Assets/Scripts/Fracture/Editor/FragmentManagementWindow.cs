using System.Collections.Generic;
using Capstone.Fragments;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public sealed class FragmentManagementWindow : EditorWindow
{
    private FragmentManager manager;
    private Vector2 scroll;
    private readonly Dictionary<int, Editor> editors = new();
    private readonly HashSet<int> expanded = new();
    private bool details;
    private string snapshot;

    [MenuItem("Tools/Capstone/파편 관리 화면")]
    public static void Open()
    {
        var window = GetWindow<FragmentManagementWindow>("파편 관리");
        window.minSize = new Vector2(440, 440);
        window.UseSelection();
        window.Show();
    }
    private void UseSelection()
    {
        if (Selection.activeGameObject != null)
        {
            var selected = Selection.activeGameObject.GetComponent<FragmentManager>();
            if (selected != null) SetManager(selected);
        }
    }
    private void SetManager(FragmentManager value)
    {
        if (manager == value) return;
        ClearEditors(); manager = value; snapshot = null; expanded.Clear();
    }
    private void ClearEditors()
    {
        foreach (var editor in editors.Values) if (editor != null) DestroyImmediate(editor);
        editors.Clear();
    }
    private void OnEnable() { EditorApplication.playModeStateChanged += PlayChanged; }
    private void OnDisable() { EditorApplication.playModeStateChanged -= PlayChanged; ClearEditors(); }
    private void PlayChanged(PlayModeStateChange state) { ClearEditors(); snapshot = null; Repaint(); }
    private void OnInspectorUpdate() { if (Application.isPlaying) Repaint(); }

    private void OnGUI()
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("파편 관리", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("등록 → 일시 휴면·복원 → 최종 회수. 최종 회수된 파편은 자동 복원되지 않습니다.", MessageType.Info);
        SetManager((FragmentManager)EditorGUILayout.ObjectField("관리 대상", manager, typeof(FragmentManager), true));
        if (GUILayout.Button("Hierarchy에서 선택한 관리 대상 연결")) UseSelection();
        if (manager == null) { EditorGUILayout.HelpBox("Hierarchy에서 Fragment Management를 선택하고 위 버튼을 누르세요.", MessageType.Info); return; }
        if (EditorUtility.IsPersistent(manager)) { EditorGUILayout.HelpBox("Project의 프리팹 대신 씬의 관리 대상을 선택하세요.", MessageType.Warning); return; }
        var policy = manager.GetComponent<FragmentVisibilityPolicy>();
        var retirement = manager.GetComponent<FragmentDecorativeRetirement>();
        var cleanup = manager.GetComponent<FragmentOutOfBoundsCleanup>();
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("1. 현재 상태", EditorStyles.boldLabel);
        if (!Application.isPlaying) EditorGUILayout.HelpBox("Play 전에는 실시간 파편 수가 표시되지 않습니다.", MessageType.None);
        EditorGUILayout.LabelField("관리 중인 파편 · Registered", Application.isPlaying ? manager.RegisteredCount.ToString() : "—");
        EditorGUILayout.LabelField("일시 숨김 · Hidden", Application.isPlaying && policy != null ? policy.HiddenCount.ToString() : "—");
        EditorGUILayout.LabelField("휴면 중 · Inactive By Policy", Application.isPlaying && policy != null ? policy.InactiveCount.ToString() : "—");
        EditorGUILayout.LabelField("최종 회수 누계 · Retirement", Application.isPlaying && retirement != null ? retirement.TotalRetired.ToString() : "—");
        EditorGUILayout.LabelField("일반 조건 회수 누계", Application.isPlaying && retirement != null ? retirement.TotalNormalRetired.ToString() : "—");
        EditorGUILayout.LabelField("장기 잔존 회수 누계", Application.isPlaying && retirement != null ? retirement.TotalAgedRetired.ToString() : "—");
        if (retirement != null && retirement.Mode == FragmentDecorativeRetirement.RetirementMode.ConditionalRetirement)
        {
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var settings = new SerializedObject(retirement);
                settings.Update();
                EditorGUILayout.PropertyField(settings.FindProperty("enableAgedRetirement"), new GUIContent("오래 남은 장식 파편 회수"));
                EditorGUILayout.PropertyField(settings.FindProperty("agedRetirementSeconds"), new GUIContent("장기 잔존 기준 시간 (초)"));
                settings.ApplyModifiedProperties();
            }
            EditorGUILayout.HelpBox($"장기 회수: 추적 시작 후 최소 {retirement.EffectiveAgedRetirementSeconds:0.#}초. 명시적 Retirement 허용 + 시야 밖 대기 + 거리 보호를 유지하며 움직임 조건만 완화합니다. 실제 겹침 여부를 판정하는 기능은 아닙니다. Play 재시작/정책 재활성화 시 추적 시간이 초기화됩니다.", MessageType.None);
        }
        EditorGUILayout.LabelField("맵 이탈 회수 누계", Application.isPlaying && cleanup != null ? cleanup.TotalRetired.ToString() : "—");
        var disposer = manager.GetComponent<FragmentLifecycleController>();
        EditorGUILayout.LabelField("최종 회수 후 삭제 대기", Application.isPlaying && disposer != null ? disposer.PendingDisposals.ToString() : "—");
        EditorGUILayout.LabelField("오브젝트 삭제 요청 누계", Application.isPlaying && disposer != null ? disposer.DisposalRequests.ToString() : "—");
        if (disposer != null && disposer.PendingDisposals > 0 && !disposer.isActiveAndEnabled)
            EditorGUILayout.HelpBox("상태 전환 컴포넌트가 꺼져 있어 삭제 대기열이 정지했습니다.", MessageType.Warning);
        EditorGUILayout.LabelField("복원 정책", policy != null && policy.isActiveAndEnabled ? (policy.BenchmarkDormancyEnabled ? "ON · 숨김 + 휴면" : "ON · 렌더러 숨김") : "OFF");
        EditorGUILayout.LabelField("최종 회수 정책", retirement != null && retirement.isActiveAndEnabled ? "ON · " + retirement.Mode : "OFF");
        if (!manager.isActiveAndEnabled) EditorGUILayout.HelpBox("Fragment Manager 또는 GameObject가 비활성 상태입니다.", MessageType.Warning);
        if (policy != null && policy.enabled && policy.BenchmarkConfigurationProblem != null)
            EditorGUILayout.HelpBox("복원 정책 설정 확인: " + policy.BenchmarkConfigurationProblem, MessageType.Warning);
        if (retirement != null && retirement.enabled && !retirement.IsConfigured)
            EditorGUILayout.HelpBox("회수 설정 확인: 카메라 / Player Target / 거리·속도 설정을 확인하세요.", MessageType.Warning);
        if (Application.isPlaying && policy != null)
            EditorGUILayout.LabelField("마지막 휴면 판정", policy.LastDormancyReason ?? "없음");
        if (retirement != null && retirement.UsesLegacyTestPermission)
            EditorGUILayout.HelpBox("기존 배치 테스트용 허용 사용 중: Dormancy 허용도 회수 동의로 취급합니다. 명시적인 회수 거부는 보존됩니다.", MessageType.None);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("2. 테스트 선택 · Play 전에 적용", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("버튼은 두 정책의 ON/OFF만 전환하고 이 오브젝트의 측정 도구를 끕니다. 거리·수명·허용 설정과 파편 배치는 유지됩니다. Ctrl+Z로 되돌릴 수 있습니다.", MessageType.None);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || policy == null || retirement == null))
        {
            if (GUILayout.Button("복원 테스트 · 휴면 ON / 최종 회수 OFF")) Configure(policy, retirement, true, false);
            if (GUILayout.Button("최종 회수 테스트 · 복원 OFF / 최종 회수 ON")) Configure(policy, retirement, false, true);
            if (GUILayout.Button("통합 테스트 · 휴면 + 최종 회수 ON")) Configure(policy, retirement, true, true);
        }
        EditorGUILayout.HelpBox("휴면: 멀고 시야 밖인 허용 파편을 잠시 비활성화 → 돌아오면 복원.\n최종 회수: 수명·시야 등 선택 모드 조건 충족 → 등록 해제, 자동 복원 없음.\nDormancy는 현재 독립 BoxCollider 구조만 지원합니다.", MessageType.Info);
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("현재 상태 기록 · Console에도 출력"))
            {
                snapshot = manager.CaptureSnapshot().ToString();
                Debug.Log("[FragmentManagement] " + snapshot, manager);
                if (policy != null) policy.CaptureStatus();
                if (retirement != null) retirement.CaptureStatus();
                var lifecycle = manager.GetComponent<FragmentLifecycleController>();
                if (lifecycle != null) lifecycle.CaptureStatus();
            }
        }
        if (snapshot != null) EditorGUILayout.HelpBox("버튼을 누른 시점: " + snapshot, MessageType.None);
        if (GUILayout.Button("배치 저장 · 동일 조건 비교 열기")) FragmentTestLayoutWindow.Open();
        EditorGUILayout.Space();
        details = EditorGUILayout.Foldout(details, "3. 고급 설정 · 기존 Inspector / 측정 도구", true);
        if (details)
        {
            EditorGUILayout.HelpBox("펼친 항목만 기존 Inspector를 표시합니다. 테스트 도구 실행과 Play 중 설정 변경은 진행 중인 측정·타이머에 영향을 줄 수 있습니다.", MessageType.Warning);
            foreach (var component in manager.GetComponents<MonoBehaviour>())
            {
                if (component == null) continue;
                int id = component.GetInstanceID();
                bool open = EditorGUILayout.Foldout(expanded.Contains(id), Role(component) + " · " + component.GetType().Name, true);
                if (!open) { expanded.Remove(id); continue; }
                expanded.Add(id);
                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.Toggle("컴포넌트 사용", component.enabled);
                if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(component, "Toggle fragment component"); component.enabled = enabled; Changed(component); }
                if (!editors.TryGetValue(id, out var editor) || editor == null) { editor = Editor.CreateEditor(component); editors[id] = editor; }
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox)) editor.OnInspectorGUI();
            }
        }
        EditorGUILayout.EndScrollView();
    }
    private void Configure(FragmentVisibilityPolicy policy, FragmentDecorativeRetirement retirement, bool reversible, bool terminal)
    {
        Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("파편 테스트 모드 선택");
        foreach (var component in manager.GetComponents<MonoBehaviour>())
        {
            if (!(component is FragmentLayoutBenchmark) && !(component is FragmentRetirementBenchmark) && !(component is FragmentRetirementBuildTest || component is FragmentDisposalBenchmark)) continue;
            Undo.RecordObject(component, "Disable measurement tool"); component.enabled = false; Changed(component);
        }
        Undo.RecordObjects(new Object[] {policy, retirement}, "Set fragment policies");
        if (reversible)
        {
            var settings = new SerializedObject(policy);
            settings.FindProperty("enableDormancy").boolValue = true;
            settings.ApplyModifiedProperties();
        }
        policy.enabled = reversible; retirement.enabled = terminal;
        Changed(policy); Changed(retirement); Undo.CollapseUndoOperations(group);
    }
    private static void Changed(MonoBehaviour component)
    {
        EditorUtility.SetDirty(component);
        PrefabUtility.RecordPrefabInstancePropertyModifications(component);
        if (!Application.isPlaying) EditorSceneManager.MarkSceneDirty(component.gameObject.scene);
    }
    private static string Role(MonoBehaviour component)
    {
        if (component is FragmentManager) return "등록 명단";
        if (component is FragmentVisibilityPolicy) return "숨김·휴면·복원";
        if (component is FragmentDecorativeRetirement) return "최종 회수";
        if (component is FragmentOutOfBoundsCleanup) return "맵 이탈 정리";
        if (component is FragmentLifecycleController) return "내부 상태 전환";
        if (component is FragmentLayoutBenchmark || component is FragmentRetirementBenchmark || component is FragmentRetirementBuildTest || component is FragmentDisposalBenchmark) return "측정 전용";
        return "기타";
    }
}
