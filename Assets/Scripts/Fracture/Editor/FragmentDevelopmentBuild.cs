using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class FragmentDevelopmentBuild
{
    internal static bool IsInsideDirectory(string file, string directory)
    {
        string parent = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.GetFullPath(file);
        return string.Equals(candidate, parent, StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith(parent + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    [MenuItem("Tools/Capstone/Development Build 만들기")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("Stop Play before building."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string projectRoot = Path.GetDirectoryName(Application.dataPath);
        string buildFolder = Path.Combine(projectRoot, "Builds", "FragmentComparison");
        Directory.CreateDirectory(buildFolder);
        string output;
        while (true)
        {
            output = EditorUtility.SaveFilePanel("Development 빌드 저장 · Assets 밖에 저장", buildFolder, "FragmentProjectileTest", "exe");
            if (string.IsNullOrEmpty(output)) return;
            output = Path.GetFullPath(output);
            bool internalPath = false;
            foreach (string directory in new[] { "Assets", "Packages", "Library", "Temp", "Obj", "ProjectSettings", "UserSettings" })
                internalPath |= IsInsideDirectory(output, Path.Combine(projectRoot, directory));
            if (!internalPath && string.Equals(Path.GetExtension(output), ".exe", StringComparison.OrdinalIgnoreCase)) break;
            EditorUtility.DisplayDialog("빌드 위치를 다시 선택하세요", "Assets 등 Unity 내부 폴더에는 빌드할 수 없습니다.\n\n다음 저장 창은 올바른 위치에서 열립니다:\n" + buildFolder + "\n\n파일 이름은 FragmentProjectileTest.exe로 저장하세요.", "다시 선택");
        }
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/FragmentProjectileIntegrationTest.unity" },
            locationPathName = output,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        });
        if (report.summary.result != BuildResult.Succeeded)
        { Debug.LogError($"[FragmentBuild] {report.summary.result}; errors={report.summary.totalErrors}"); return; }
        Debug.Log($"[FragmentBuild] Built {output}. Development; Autoconnect Profiler OFF; Deep Profiling OFF. Run the exe to test.");
        EditorUtility.RevealInFinder(output);
    }
}
