#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Capstone.Fragments.Editor
{
    [CustomEditor(typeof(FragmentExperimentController))]
    public sealed class FragmentExperimentControllerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var controller = (FragmentExperimentController)target;
            using (new EditorGUI.DisabledScope(Application.isPlaying && controller.HasSession))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("manager"));
            serializedObject.ApplyModifiedProperties();
            EditorGUILayout.HelpBox("별도 활성 오브젝트에 배치. 기준 캡처는 모든 파편이 자연 Sleep한 후 가능합니다.", MessageType.Info);
            using (new EditorGUI.DisabledScope(!Application.isPlaying || !controller.isActiveAndEnabled))
            {
                using (new EditorGUI.DisabledScope(controller.HasSession))
                    if (GUILayout.Button("1. Capture Sleeping Baseline")) controller.CaptureBaseline();
                using (new EditorGUI.DisabledScope(!controller.HasSession))
                {
                    if (GUILayout.Button("2. A - Restore Baseline Flags")) controller.ApplyA();
                    if (GUILayout.Button("3. B - Renderers OFF")) controller.ApplyB();
                    if (GUILayout.Button("4. C - GameObjects OFF")) controller.ApplyC();
                    if (GUILayout.Button("5. Capture Status")) controller.CaptureStatus();
                    if (GUILayout.Button("6. End And Restore")) controller.EndAndRestore();
                }
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Session", controller.Mode.ToString());
            EditorGUILayout.HelpBox(controller.LastReport, MessageType.None);
        }
    }
}
#endif
