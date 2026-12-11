using Capstone.Fragments;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[CustomEditor(typeof(FragmentProjectileReplay))]
public sealed class FragmentProjectileReplayEditor : Editor
{

    public static void ConfigureCurrentScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scene = SceneManager.GetActiveScene();
        if (scene.path != FragmentIntegrationSceneBuilder.ProjectileOutputScene)
        {
            Debug.LogWarning("Open FragmentProjectileIntegrationTest first. No scene was changed.");
            return;
        }
        var launcher = FindSingle<FractureProjectileTestLauncher>(scene);
        var manager = FindSingle<FragmentManager>(scene);
        var policy = FindSingle<FragmentVisibilityPolicy>(scene);
        if (launcher == null || manager == null || policy == null)
        {
            Debug.LogWarning("The scene must contain exactly one launcher, manager and policy.");
            return;
        }
        var replay = launcher.GetComponent<FragmentProjectileReplay>();
        if (replay == null)
        {
            replay = Undo.AddComponent<FragmentProjectileReplay>(launcher.gameObject);
            Undo.RecordObject(replay, "Configure projectile replay");
            replay.Configure(launcher, manager, policy);
            EditorUtility.SetDirty(replay);
            EditorSceneManager.MarkSceneDirty(scene);
        }
        Selection.activeGameObject = replay.gameObject;
        Debug.Log("[FragmentReplay] Ready on Main Camera. Save the scene. Existing replay settings were preserved.", replay);
    }

    private static T FindSingle<T>(Scene scene) where T : Component
    {
        T found = null;
        foreach (var item in Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (item.gameObject.scene != scene) continue;
            if (found != null) return null;
            found = item;
        }
        return found;
    }

    public override void OnInspectorGUI()
    {
        var replay = (FragmentProjectileReplay)target;
        using (new EditorGUI.DisabledScope(Application.isPlaying)) DrawDefaultInspector();
        EditorGUILayout.HelpBox("Edit mode: shots store WORLD positions and Euler angles. Default: 3 shots from the current camera pose. Verify hits first. Each OFF/ON run requires a fresh Play session. Physics outcomes may vary.", MessageType.Info);
        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            if (GUILayout.Button("Append Current Camera Pose As Shot"))
            {
                serializedObject.Update();
                var source = serializedObject.FindProperty("launcher").objectReferenceValue as FractureProjectileTestLauncher;
                if (source != null)
                {
                    var shots = serializedObject.FindProperty("shots");
                    int index = shots.arraySize++;
                    var item = shots.GetArrayElementAtIndex(index);
                    item.FindPropertyRelative("position").vector3Value = source.transform.position;
                    item.FindPropertyRelative("eulerAngles").vector3Value = source.transform.eulerAngles;
                    serializedObject.ApplyModifiedProperties();
                }
            }
        }
        using (new EditorGUI.DisabledScope(!Application.isPlaying || replay.IsRunning))
            if (GUILayout.Button("Run Once")) replay.RunOnce();
        using (new EditorGUI.DisabledScope(!replay.IsRunning))
            if (GUILayout.Button("Stop And Restore Controls")) replay.StopReplay();
        EditorGUILayout.HelpBox(replay.Status, MessageType.None);
        if (replay.IsRunning) Repaint();
    }
}
