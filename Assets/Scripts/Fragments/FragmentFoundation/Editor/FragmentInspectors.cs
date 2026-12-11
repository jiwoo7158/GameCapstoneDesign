using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Capstone.Fragments.Editor
{
    [CustomEditor(typeof(FragmentTestSpawner))]
    public sealed class FragmentTestSpawnerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var spawner = (FragmentTestSpawner)target;
            // 실험 도중 참조/시드/격자를 변경하면 비교 조건과 정리 소유권이 달라진다.
            using (new EditorGUI.DisabledScope(Application.isPlaying))
                DrawDefaultInspector();

            EditorGUILayout.Space();
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("설정을 연결한 뒤 Play하세요. 입력 시스템과 무관하게 아래 버튼으로 실행합니다.", MessageType.Info);
                if (GUILayout.Button("Validate Settings"))
                {
                    if (spawner.TryValidateSettings(out string error))
                        Debug.Log("[Fragments] 설정 검증 성공. 바닥 위치/Layer 충돌 설정은 별도로 확인하세요.", spawner);
                    else
                        Debug.LogWarning(error, spawner);
                }
                return;
            }

            using (new EditorGUI.DisabledScope(!spawner.isActiveAndEnabled || spawner.IsSpawning))
            {
                if (GUILayout.Button("Spawn Configured")) spawner.SpawnConfigured();
                EditorGUILayout.BeginHorizontal();
                DrawSpawnButton(spawner, 100);
                DrawSpawnButton(spawner, 500);
                DrawSpawnButton(spawner, 1000);
                EditorGUILayout.EndHorizontal();
            }
            if (GUILayout.Button("Print Owned Count"))
                Debug.Log($"[Fragments] Spawner owned={spawner.GetOwnedCount()}", spawner);
            if (GUILayout.Button("Clear Owned (test fragments only)"))
                spawner.ClearOwned();
        }

        private static void DrawSpawnButton(FragmentTestSpawner spawner, int count)
        {
            if (GUILayout.Button($"+{count}") && !spawner.TrySpawn(count, out string error))
                Debug.LogWarning(error, spawner);
        }
    }

    [CustomEditor(typeof(FragmentManager))]
    public sealed class FragmentManagerEditor : UnityEditor.Editor
    {
        private FragmentSnapshot snapshot;
        private bool hasSnapshot;
        private readonly List<Fragment> scratch = new List<Fragment>();
        private readonly List<Fragment> awake = new List<Fragment>();
        private bool capturedAwake;

        private void CaptureAwake(FragmentManager manager)
        {
            awake.Clear();
            manager.CopyFragmentsTo(scratch);
            foreach (var fragment in scratch)
            {
                if (fragment == null || fragment.Owner != manager) continue;
                var body = fragment.Body;
                if (body != null && fragment.gameObject.activeInHierarchy &&
                    !body.isKinematic && !body.IsSleeping()) awake.Add(fragment);
            }
            capturedAwake = true;
        }

        private void DrawAwakeTools(FragmentManager manager)
        {
            EditorGUILayout.Space();
            if (GUILayout.Button("Find Awake Fragments")) CaptureAwake(manager);
            if (!capturedAwake) return;
            EditorGUILayout.HelpBox($"캡처 당시 Awake: {awake.Count}개. 현재 상태는 달라질 수 있습니다. Find 버튼으로 갱신하세요.\nFocus는 Scene 뷰만 이동하며 Game 카메라와 물리 상태는 변경하지 않습니다.", MessageType.Info);
            if (GUILayout.Button("Select Captured Awake Fragments"))
            {
                var objects = new List<Object>();
                foreach (var fragment in awake)
                    if (fragment != null && fragment.Owner == manager) objects.Add(fragment.gameObject);
                if (objects.Count > 0) Selection.objects = objects.ToArray();
            }
            foreach (var fragment in awake)
            {
                if (fragment == null || fragment.Owner != manager) continue;
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField(fragment, typeof(Fragment), true);
                if (GUILayout.Button("Focus", GUILayout.Width(55)))
                {
                    if (SceneView.lastActiveSceneView != null)
                    {
                        Bounds bounds = fragment.MeshRenderer != null
                            ? fragment.MeshRenderer.bounds : new Bounds(fragment.transform.position, Vector3.one);
                        bounds.Expand(0.5f);
                        SceneView.lastActiveSceneView.Frame(bounds, false);
                    }
                    EditorGUIUtility.PingObject(fragment.gameObject);
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("파편 관리 화면 열기", GUILayout.Height(30)))
            {
                Selection.activeGameObject = ((FragmentManager)target).gameObject;
                EditorApplication.ExecuteMenuItem("Tools/Capstone/파편 관리 화면");
            }
            using (new EditorGUI.DisabledScope(Application.isPlaying))
                DrawDefaultInspector();
            if (!Application.isPlaying)
                return;
            var manager = (FragmentManager)target;
            EditorGUILayout.LabelField("Registered Count", manager.RegisteredCount.ToString());
            if (GUILayout.Button("Capture Snapshot (manual)"))
            {
                snapshot = manager.CaptureSnapshot();
                hasSnapshot = true;
                Debug.Log($"[FragmentManager] Frame={Time.frameCount}; {snapshot}", manager);
            }
            DrawAwakeTools(manager);
            if (hasSnapshot)
                EditorGUILayout.HelpBox(snapshot.ToString() + "\n수동 캡처 시점의 값입니다.", MessageType.Info);
        }
    }

    [CustomEditor(typeof(Fragment))]
    public sealed class FragmentEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var fragment = (Fragment)target;
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("자동 등록하지 않습니다. Spawner 또는 파괴 시스템이 TryInitialize를 호출합니다.", MessageType.Info);
                return;
            }
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Owner", fragment.Owner, typeof(FragmentManager), true);
                EditorGUILayout.IntField("Runtime Id", fragment.RuntimeId);
                EditorGUILayout.Toggle("Has Data", fragment.HasData);
                if (fragment.Body != null)
                {
                    EditorGUILayout.Toggle("Sleeping Now", fragment.Body.IsSleeping());
                    EditorGUILayout.FloatField("Speed (m/s)", fragment.Body.linearVelocity.magnitude);
                    EditorGUILayout.FloatField("Angular Speed (rad/s)", fragment.Body.angularVelocity.magnitude);
                }
                if (fragment.HasData)
                {
                    EditorGUILayout.EnumPopup("Type", fragment.Data.Type);
                    EditorGUILayout.FloatField("Mass Kg", fragment.Data.MassKg);
                    EditorGUILayout.IntField("Source Enemy", fragment.Data.SourceEnemyId);
                    EditorGUILayout.IntField("Source Region", fragment.Data.SourceRegionId);
                    EditorGUILayout.IntField("Fracture Id", fragment.Data.FractureId);
                }
            }
        }
    }
}
