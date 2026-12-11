using System;
using Capstone.Fragments;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class FragmentIntegrationSceneBuilder
{
    public const string OutputScene = "Assets/Scenes/FragmentIntegrationTest.unity";
    public const string ProjectileOutputScene = "Assets/Scenes/FragmentProjectileIntegrationTest.unity";

    public static void Create()
    {
        CreateScene(OutputScene);
    }

    public static void CreateProjectile()
    {
        CreateScene(ProjectileOutputScene);
    }

    private static void CreateScene(string outputScene)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play Mode before creating the integration scene.");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(outputScene) != null)
            throw new InvalidOperationException($"{outputScene} already exists. Open it instead; it will not be overwritten.");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var scene = EditorSceneManager.OpenScene("Assets/Scenes/Test_HanJiwoo.unity", OpenSceneMode.Single);
        var managerObject = new GameObject("Fragment Management");
        var manager = managerObject.AddComponent<FragmentManager>();
        var policy = managerObject.AddComponent<FragmentVisibilityPolicy>();
        Camera camera = null;
        foreach (var candidate in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
            if (candidate.gameObject.scene == scene && candidate.CompareTag("MainCamera")) camera = candidate;
        if (camera == null) throw new InvalidOperationException("The source scene needs a MainCamera.");

        var settings = new SerializedObject(policy);
        settings.FindProperty("manager").objectReferenceValue = manager;
        settings.FindProperty("distanceTarget").objectReferenceValue = camera.transform;
        settings.FindProperty("viewCamera").objectReferenceValue = camera;
        settings.FindProperty("protectInView").boolValue = true;
        settings.FindProperty("enableDormancy").boolValue = false;
        settings.ApplyModifiedPropertiesWithoutUndo();
        if (!camera.TryGetComponent<FractureProjectileTestLauncher>(out _) &&
            !camera.TryGetComponent<FragmentTestFlyCamera>(out _))
            camera.gameObject.AddComponent<FragmentTestFlyCamera>();

        int connected = 0;
        foreach (var controller in UnityEngine.Object.FindObjectsByType<CharacterDestructionController>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (controller.gameObject.scene != scene) continue;
            var bridge = controller.GetComponent<FragmentRegistrationBridge>();
            if (bridge == null) bridge = controller.gameObject.AddComponent<FragmentRegistrationBridge>();
            bridge.Configure(manager);
            var serialized = new SerializedObject(controller);
            serialized.FindProperty("fragmentRegistration").objectReferenceValue = bridge;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(bridge);
            connected++;
        }
        if (connected == 0) throw new InvalidOperationException("No character fracture controller found.");
        if (!EditorSceneManager.SaveScene(scene, outputScene))
            throw new InvalidOperationException("Could not save the integration test scene.");
        AssetDatabase.SaveAssets();
        Debug.Log($"[FragmentIntegration] Created {outputScene}; connected {connected} characters. Dormancy OFF.");
    }
}
