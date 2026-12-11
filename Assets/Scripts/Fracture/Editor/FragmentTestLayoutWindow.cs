using System;
using System.Collections.Generic;
using Capstone.Fragments;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public sealed class FragmentTestLayoutWindow : EditorWindow
{
    private static string Key => "Capstone.FragmentLayout." + Application.dataPath;
    private FragmentTestLayout layout;
    private bool restoreCamera = true;
    private const int retryMode = 0; // Preserve current policy settings on manual restore.
    private string message = "";
    private FragmentLayoutBenchmark runner;
    private Vector2 scroll;
    private void OnInspectorUpdate()
    {
        if (runner != null && !string.IsNullOrEmpty(runner.OutputDirectory)) EditorPrefs.SetString(Key + ".lastOutput", runner.OutputDirectory);
        Repaint();
    }
    private FragmentLayoutBenchmark CurrentRunner()
    {
        if (runner != null) return runner;
        foreach (var item in Object.FindObjectsByType<FragmentLayoutBenchmark>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (item.gameObject.scene == SceneManager.GetActiveScene()) return runner = item;
        return null;
    }
    static FragmentTestLayoutWindow() { EditorApplication.playModeStateChanged += OnPlayState; }
    [MenuItem("Tools/Capstone/배치 저장 및 3조건 비교")]
    public static void Open() => GetWindow<FragmentTestLayoutWindow>("배치 저장 · 3조건 비교");
    private void OnEnable()
    {
        layout = AssetDatabase.LoadAssetAtPath<FragmentTestLayout>(EditorPrefs.GetString(Key + ".asset", ""));
        minSize = new Vector2(540, 650);
    }
    private void OnGUI()
    {
        EditorGUILayout.LabelField("한 번 저장하고 다음 Play에서 복원", EditorStyles.boldLabel);
        var active = CurrentRunner();
        if (EditorApplication.isPlaying && active != null && active.IsRunning)
        {
            EditorGUILayout.HelpBox(active.Status + "\n이전 측정이 실행 중입니다. 취소한 뒤 현재 배치 도구를 사용하세요.", MessageType.Info);
            if (GUILayout.Button("비교 취소 및 제어 복원", GUILayout.Height(36))) active.Cancel();
            return;
        }
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.HelpBox("기존 FragmentProjectileIntegrationTest 전용. 파편·카메라만 저장합니다. 캐릭터 파괴 상태, 공, 바닥, 물리 접촉 캐시는 저장하지 않습니다. 물리 결과는 완전히 동일하지 않을 수 있습니다. 새 비교는 OFF / 비활성화만 / 삭제까지의 3조건입니다.", MessageType.Info);
        EditorGUI.BeginChangeCheck();
        layout = (FragmentTestLayout)EditorGUILayout.ObjectField("저장된 배치", layout, typeof(FragmentTestLayout), false);
        if (EditorGUI.EndChangeCheck()) EditorPrefs.SetString(Key + ".asset", layout == null ? "" : AssetDatabase.GetAssetPath(layout));
        if (layout != null) EditorGUILayout.LabelField($"파편 {layout.items.Length}개 / {layout.capturedUtc}", EditorStyles.wordWrappedLabel);
        restoreCamera = EditorGUILayout.Toggle("저장한 카메라 위치 복원", restoreCamera);
        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || EditorApplication.isCompiling))
        {
            if (GUILayout.Button("1. 저장 준비: 파편 보호 잠금", GUILayout.Height(30)))
                Run(PrepareCapture);
            if (GUILayout.Button("2. 현재 파편 배치 저장…", GUILayout.Height(30))) Run(SaveCurrent);
        }
        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(layout == null || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isPlaying))
            if (GUILayout.Button(EditorApplication.isPlaying ? "저장 배치 다시 복원" : "Play + 저장 배치 복원", GUILayout.Height(40))) Run(PlayOrRestore);
        EditorGUILayout.HelpBox("처음만: Play → 저장 준비 → 직접 F로 파편 생성 → 배치 저장.\n이후: 배치 선택 → Play + 복원. 이미 수동 파편이 있으면 Play를 종료해야 합니다. 이 도구로 복원한 파편만 다시 교체합니다.", MessageType.None);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("최신 3조건 비교 · 실제 Collider + 전용 메시", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("새 v2 배치 사용. OFF / 비활성화만 / 삭제까지. 자동 발사는 없으며 동일 카메라 경로와 회수 규칙으로 비교합니다. 복원 비용은 측정에서 제외합니다. 이전 배치의 BoxCollider를 실제 형상으로 되돌릴 수 없으므로 새로 저장하세요.", MessageType.Info);
        using (new EditorGUI.DisabledScope(layout == null || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
        {
            if (GUILayout.Button("3조건 빠른 비교 빌드 설정")) Run(() => FragmentDisposalBenchmarkSetup.Configure(layout, true));
            if (GUILayout.Button("3조건 최종 비교 빌드 설정")) Run(() => FragmentDisposalBenchmarkSetup.Configure(layout, false));
        }
        EditorGUILayout.Space();
        if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
        EditorGUILayout.EndScrollView();
    }
    private void PrepareCapture()
    {
        FindContext(out var manager, out var policy, out _);
        var lifecycle = manager.Lifecycle;
        lifecycle.CaptureProtectionEnabled = true;
        // Stop runners first: their OnDisable can restore previous policy flags.
        foreach (var component in manager.GetComponents<MonoBehaviour>())
            if (component is FragmentLayoutBenchmark || component is FragmentRetirementBenchmark ||
                component is FragmentRetirementBuildTest || component is FragmentDisposalBenchmark)
                component.enabled = false;
        var retirement = manager.GetComponent<FragmentDecorativeRetirement>();
        if (retirement != null) retirement.enabled = false;
        policy.enabled = false;
        policy.RestoreAndReset();
        message = "저장 보호 잠금 ON. 이제 직접 발사하세요. 일반 회수·숨김·휴면 차단; 맵 이탈 정리는 유지됩니다. 이미 최종 회수된 파편은 복구되지 않습니다. Play 종료 또는 배치 복원 시 잠금이 해제됩니다.";
        Debug.Log($"[FragmentLayoutCapture] Protection=True; Registered={manager.RegisteredCount}; RetirementEnabled={(retirement != null && retirement.enabled)}; PolicyEnabled={policy.enabled}; AlreadyRetired={lifecycle.RetirementTransitions}; MapExitRemainsEnabled=True", manager);
    }
    private void Run(Action action) { try { action(); } catch (Exception ex) { message = ex.Message; Debug.LogWarning("[FragmentLayout] " + ex.Message); } }
    public static void FindContext(out FragmentManager manager, out FragmentVisibilityPolicy policy, out Camera camera)
    {
        var scene = SceneManager.GetActiveScene();
        if (scene.path != FragmentTestLayoutLoader.TestScene) throw new InvalidOperationException("FragmentProjectileIntegrationTest 씬을 먼저 열어 주세요.");
        policy = null;
        foreach (var candidate in Object.FindObjectsByType<FragmentVisibilityPolicy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (candidate.gameObject.scene != scene) continue;
            if (policy != null) throw new InvalidOperationException("정책이 여러 개여서 자동 선택하지 않습니다.");
            policy = candidate;
        }
        if (policy == null || !policy.gameObject.activeInHierarchy) throw new InvalidOperationException("활성 Manager 오브젝트의 정책이 필요합니다.");
        manager = policy.GetComponent<FragmentManager>();
        if (manager == null || !manager.isActiveAndEnabled) throw new InvalidOperationException("활성 FragmentManager가 필요합니다.");
        camera = new SerializedObject(policy).FindProperty("viewCamera").objectReferenceValue as Camera;
        foreach (var replay in Object.FindObjectsByType<FragmentProjectileReplay>(FindObjectsSortMode.None))
            if (replay.gameObject.scene == scene && replay.IsRunning) throw new InvalidOperationException("자동 발사 Replay를 먼저 중지하세요.");
    }
    private void SaveCurrent()
    {
        FindContext(out var manager, out var policy, out var camera);
        if (policy.enabled) throw new InvalidOperationException("먼저 ‘저장 준비’ 버튼으로 정책을 꺼 주세요.");
        ValidateCapture(manager);
        string assetPath = EditorUtility.SaveFilePanelInProject("파편 배치 저장", "FragmentLayout_" + DateTime.Now.ToString("MMdd_HHmmss"), "asset", "새 배치 에셋을 저장합니다. 원래 Collider와 메시를 함께 보존합니다.");
        if (string.IsNullOrEmpty(assetPath)) return;
        layout = CaptureAsset(manager, policy, camera, assetPath);
        EditorPrefs.SetString(Key + ".asset", assetPath);
        message = $"{layout.items.Length}개 저장 완료. Play 종료 후 ‘Play + 복원’을 사용하세요. 저장 준비로 정책은 OFF 상태입니다.";
    }
    private static List<Fragment> ValidateCapture(FragmentManager manager)
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Play 중에만 저장합니다.");
        var retirement = manager.GetComponent<FragmentDecorativeRetirement>();
        if (retirement != null && retirement.enabled) throw new InvalidOperationException("저장 준비로 Retirement도 먼저 끄세요.");
        var fragments = new List<Fragment>(); manager.CopyFragmentsTo(fragments);
        if (fragments.Count == 0) throw new InvalidOperationException("등록된 파편이 없습니다. 처음 한 번은 F로 파편을 생성하세요.");
        foreach (var f in fragments)
        {
            var collider = f.GetComponent<Collider>();
            bool supportedCollider = collider is BoxCollider || collider is MeshCollider mesh && mesh.convex && mesh.sharedMesh != null && mesh.sharedMesh.isReadable;
            if (!f.HasData || !f.isActiveAndEnabled || f.transform.parent != null || f.transform.childCount != 0 ||
                f.Body == null || f.Body.isKinematic || !f.Body.detectCollisions || f.MeshFilter.sharedMesh == null || !f.MeshFilter.sharedMesh.isReadable ||
                !f.MeshRenderer.enabled || f.MeshRenderer.HasPropertyBlock() || !supportedCollider || !collider.enabled || collider.isTrigger ||
                f.GetComponents<Collider>().Length != 1 || f.GetComponent<Joint>() != null ||
                f.transform.localScale.x <= 0 || f.transform.localScale.y <= 0 || f.transform.localScale.z <= 0)
                throw new InvalidOperationException(f.name + ": 활성 단일 루트 MeshRenderer + BoxCollider 또는 Convex MeshCollider + 동적 Rigidbody 파편만 지원합니다. 누락 저장은 하지 않습니다.");
            foreach (var behaviour in f.GetComponents<MonoBehaviour>())
                if (behaviour == null || !(behaviour is Fragment) && !(behaviour is FragmentDormancyPermission) && !(behaviour is FragmentRetirementPermission) && !(behaviour is GeneratedFragmentMeshOwner))
                    throw new InvalidOperationException(f.name + ": 추가 스크립트가 있어 상태 손실 방지를 위해 저장을 중단합니다.");
            foreach (var material in f.MeshRenderer.sharedMaterials)
                if (material != null)
                    foreach (var property in material.GetTexturePropertyNames())
                    {
                        var texture = material.GetTexture(property);
                        if (texture != null && !EditorUtility.IsPersistent(texture))
                            throw new InvalidOperationException(f.name + ": 런타임 생성 텍스처는 먼저 에셋으로 저장해야 합니다.");
                    }
        }
        fragments.Sort((a,b) => a.RuntimeId.CompareTo(b.RuntimeId));
        return fragments;
    }
    public static FragmentTestLayout CaptureAsset(FragmentManager manager, FragmentVisibilityPolicy policy, Camera camera, string assetPath)
    {
        if (manager.gameObject.scene.path != FragmentTestLayoutLoader.TestScene || policy.gameObject != manager.gameObject || policy.enabled)
            throw new InvalidOperationException("테스트 씬의 정책을 OFF로 만든 뒤 저장하세요.");
        if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal) || !assetPath.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || assetPath.Contains("..") ||
            AssetDatabase.LoadMainAssetAtPath(assetPath) != null || System.IO.File.Exists(assetPath))
            throw new InvalidOperationException("Assets 아래의 새 .asset 경로를 선택하세요. 기존 파일은 덮어쓰지 않습니다.");
        var fragments = ValidateCapture(manager);
        var result = CreateInstance<FragmentTestLayout>();
        bool created = false;
        try
        {
            result.sourceScene = manager.gameObject.scene.path;
            result.capturedUtc = DateTime.UtcNow.ToString("O");
            result.fixedDeltaTime = Time.fixedDeltaTime; result.gravity = Physics.gravity;
            result.hasCamera = camera != null;
            if (camera != null)
            {
                result.cameraPosition = camera.transform.position; result.cameraRotation = camera.transform.rotation;
                result.cameraOrthographic = camera.orthographic; result.cameraFieldOfView = camera.fieldOfView;
                result.cameraOrthoSize = camera.orthographicSize; result.cameraNear = camera.nearClipPlane; result.cameraFar = camera.farClipPlane;
            }
            AssetDatabase.CreateAsset(result, assetPath); created = true;
            var copies = new Dictionary<Object,Object>();
            result.items = new FragmentTestLayout.Item[fragments.Count];
            for (int i = 0; i < fragments.Count; i++)
            {
                var f = fragments[i]; var b = f.Body; var collider = f.GetComponent<Collider>(); var box = collider as BoxCollider; var meshCollider = collider as MeshCollider; var owner = f.GetComponent<GeneratedFragmentMeshOwner>(); var r = f.MeshRenderer;
                var permission = f.GetComponent<FragmentDormancyPermission>();
                var retirementPermission = f.GetComponent<FragmentRetirementPermission>();
                var materials = r.sharedMaterials;
                for (int j = 0; j < materials.Length; j++) materials[j] = Persist(materials[j], result, copies, false);
                result.items[i] = new FragmentTestLayout.Item {
                    name = f.name, mesh = Persist(f.MeshFilter.sharedMesh, result, copies, true), materials = materials,
                    position = f.transform.position, rotation = f.transform.rotation, scale = f.transform.localScale, layer = f.gameObject.layer,
                    shadowCasting = r.shadowCastingMode, receiveShadows = r.receiveShadows, lightProbeUsage = r.lightProbeUsage,
                    reflectionProbeUsage = r.reflectionProbeUsage, renderingLayerMask = r.renderingLayerMask,
                    colliderKind = meshCollider != null ? FragmentTestLayout.Item.ColliderKind.ConvexMesh : FragmentTestLayout.Item.ColliderKind.Box,
                    colliderMesh = meshCollider != null ? Persist(meshCollider.sharedMesh, result, copies, true) : null,
                    generatedSourceMesh = owner != null ? Persist(owner.SourceMesh, result, copies, true) : null,
                    cookingOptions = meshCollider != null ? meshCollider.cookingOptions : default,
                    boxCenter = box != null ? box.center : Vector3.zero, boxSize = box != null ? box.size : Vector3.one, contactOffset = collider.contactOffset,
                    physicsMaterial = Persist(collider.sharedMaterial, result, copies, false),
                    colliderIncludeLayers = collider.includeLayers, colliderExcludeLayers = collider.excludeLayers, layerOverridePriority = collider.layerOverridePriority,
                    bodyIncludeLayers = b.includeLayers, bodyExcludeLayers = b.excludeLayers,
                    retirementPermissionPresent = retirementPermission != null, retirementPermissionAllowed = retirementPermission != null && retirementPermission.IsAllowed,
                    data = f.Data, permissionPresent = permission != null, permissionAllowed = permission != null && permission.IsAllowed,
                    mass = b.mass, useGravity = b.useGravity, detectCollisions = b.detectCollisions, sleeping = b.IsSleeping(),
                    velocity = b.linearVelocity, angularVelocity = b.angularVelocity, linearDamping = b.linearDamping, angularDamping = b.angularDamping,
                    sleepThreshold = b.sleepThreshold, constraints = b.constraints, interpolation = b.interpolation, collisionDetection = b.collisionDetectionMode,
                    maxAngularVelocity = b.maxAngularVelocity, maxLinearVelocity = b.maxLinearVelocity, maxDepenetrationVelocity = b.maxDepenetrationVelocity,
                    solverIterations = b.solverIterations, solverVelocityIterations = b.solverVelocityIterations,
                    automaticCenterOfMass = b.automaticCenterOfMass, centerOfMass = b.centerOfMass,
                    automaticInertiaTensor = b.automaticInertiaTensor, inertiaTensor = b.inertiaTensor, inertiaTensorRotation = b.inertiaTensorRotation
                };
            }
            EditorUtility.SetDirty(result); AssetDatabase.SaveAssets();
            return result;
        }
        catch { if (created) AssetDatabase.DeleteAsset(assetPath); else DestroyImmediate(result); throw; }
    }
    private static T Persist<T>(T source, FragmentTestLayout owner, Dictionary<Object,Object> copies, bool copyPersistent) where T : Object
    {
        if (source == null) return null;
        if (!copyPersistent && EditorUtility.IsPersistent(source)) return source;
        if (copies.TryGetValue(source, out var previous)) return (T)previous;
        var copy = Instantiate(source); copy.name = source.name; copy.hideFlags = HideFlags.None;
        AssetDatabase.AddObjectToAsset(copy, owner); copies.Add(source, copy); return copy;
    }
    private void PlayOrRestore()
    {
        FindContext(out _, out _, out _);
        if (EditorApplication.isPlaying) { RestoreSelected(layout, restoreCamera, retryMode); message = "복원 완료. 정책 대기 시간이 지난 후 측정하세요."; return; }
        if (!string.IsNullOrEmpty(AssetDatabase.GetAssetPath(layout)))
        {
            SessionState.SetBool(Key + ".compare", false);
            SessionState.SetString(Key + ".pending", AssetDatabase.GetAssetPath(layout));
            SessionState.SetBool(Key + ".camera", restoreCamera); SessionState.SetInt(Key + ".mode", retryMode);
            EditorApplication.EnterPlaymode();
        }
    }
    private static void OnPlayState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode) SessionState.EraseString(Key + ".pending");
        if (state != PlayModeStateChange.EnteredPlayMode) return;
        string pending = SessionState.GetString(Key + ".pending", "");
        SessionState.EraseString(Key + ".pending");
        if (string.IsNullOrEmpty(pending)) return;
        EditorApplication.delayCall += () => {
            if (!EditorApplication.isPlaying) return;
            try
            {
                var selected = AssetDatabase.LoadAssetAtPath<FragmentTestLayout>(pending);
                RestoreSelected(selected, SessionState.GetBool(Key + ".camera", true), SessionState.GetInt(Key + ".mode", 0));
            }
            catch (Exception ex) { Debug.LogError("[FragmentLayout] " + ex.Message); }
        };
    }
    public static void RestoreSelected(FragmentTestLayout selected, bool cameraState, int mode)
    {
        FindContext(out var manager, out var policy, out var camera);
        manager.Lifecycle.CaptureProtectionEnabled = false;
        var benchmark = manager.GetComponent<FragmentLayoutBenchmark>();
        if (benchmark != null && benchmark.IsRunning) throw new InvalidOperationException("자동 비교 중에는 수동 복원을 할 수 없습니다.");
        var loader = manager.GetComponent<FragmentTestLayoutLoader>();
        if (loader == null) loader = manager.gameObject.AddComponent<FragmentTestLayoutLoader>();
        if (!loader.RestoreLayout(selected, manager, policy, camera, cameraState, out var error)) throw new InvalidOperationException(error);
        if (mode != 0)
        {
            var settings = new SerializedObject(policy);
            settings.FindProperty("blockedDormancyRetryInterval").floatValue = mode == 1 ? 0f : 1f;
            settings.ApplyModifiedPropertiesWithoutUndo(); policy.enabled = true;
        }
    }

}
