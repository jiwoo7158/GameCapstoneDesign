using Capstone.Fragments;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FragmentDormancyTestSetup
{

    public static void Enable() => SetPermission(true);

    public static void Disable() => SetPermission(false);

    private static void SetPermission(bool allowed)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        { Debug.LogWarning("Stop Play first, configure, then start a new run."); return; }
        var scene = SceneManager.GetActiveScene();
        if (scene.path != "Assets/Scenes/FragmentProjectileIntegrationTest.unity")
        { Debug.LogWarning("Open FragmentProjectileIntegrationTest first."); return; }
        int count = 0;
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Configure generated fragment dormancy permission");
        foreach (var bridge in Object.FindObjectsByType<FragmentRegistrationBridge>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (bridge.gameObject.scene != scene) continue;
            var settings = new SerializedObject(bridge);
            settings.FindProperty("allowGeneratedDormancyForTesting").boolValue = allowed;
            settings.ApplyModifiedProperties();
            count++;
        }
        Undo.CollapseUndoOperations(group);
        if (count > 0) EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[DormancyTest] Auto permission={(allowed ? "ON" : "OFF")} on {count} character bridges. Save scene before Play/build. Only NEW registrations are affected. Configure Allowed Ground and Enable Dormancy separately.");
    }
}
