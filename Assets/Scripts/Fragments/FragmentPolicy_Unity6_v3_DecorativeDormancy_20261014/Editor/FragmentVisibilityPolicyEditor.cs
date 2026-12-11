using UnityEditor;
using UnityEngine;

namespace Capstone.Fragments.Editor
{
    [CustomEditor(typeof(FragmentVisibilityPolicy))]
    public sealed class FragmentVisibilityPolicyEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.HelpBox(
                "거리 기준은 Distance Target입니다. Scene 카메라를 움직여도 이 대상은 움직이지 않습니다.\n" +
                "View Camera에는 Game 화면의 카메라를 연결하세요. Scene 뷰 이동은 시야 기준이 아닙니다.\n" +
                "Protect In View를 켜면 카메라 시야와 겹치는 정착 파편을 보호합니다. 벽 가림은 검사하지 않습니다.",
                MessageType.Info);
            var policy = (FragmentVisibilityPolicy)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Runtime Status", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Status", policy.Status);
            EditorGUILayout.IntField("Tracked", policy.TrackedCount);
            EditorGUILayout.IntField("Hidden By Policy", policy.HiddenCount);
            EditorGUILayout.IntField("Waiting For Sleep Delay", policy.WaitingCount);
            EditorGUILayout.IntField("Protected In View (Sleeping)", policy.ProtectedInViewCount);
            EditorGUILayout.IntField("Waiting Out Of View", policy.WaitingOutOfViewCount);
            EditorGUILayout.IntField("Skipped", policy.SkippedCount);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Decorative Dormancy Status", EditorStyles.boldLabel);
            EditorGUILayout.IntField("Inactive By Policy", policy.InactiveCount);
            EditorGUILayout.IntField("Eligible Outside View", policy.EligibleDormancyCount);
            EditorGUILayout.IntField("Waiting Dormancy Delay", policy.WaitingDormancyCount);
            EditorGUILayout.IntField("Blocked Dormancy", policy.BlockedDormancyCount);
            EditorGUILayout.IntField("Retry Waiting (last tick)", policy.DormancyRetryWaitingCount);
            EditorGUILayout.IntField("Neighbour Queries (last tick)", policy.NeighbourQueryCount);
            EditorGUILayout.IntField("Neighbour Blocked (last tick)", policy.NeighbourBlockedCount);
            EditorGUILayout.IntField("Buffer Full (last tick)", policy.NeighbourBufferFullCount);
            EditorGUILayout.LongField("Total Neighbour Queries", policy.TotalNeighbourQueries);
            EditorGUILayout.LongField("Total Neighbour Blocked", policy.TotalNeighbourBlocked);
            EditorGUILayout.LongField("Total Buffer Full", policy.TotalNeighbourBufferFull);
            EditorGUILayout.LongField("Total Retry Skipped", policy.TotalDormancyRetrySkipped);
            EditorGUILayout.HelpBox("Blocked는 이번 Tick에서 실제 검사 후 실패한 수입니다. 재시도 대기 중인 파편은 Retry Waiting에 별도 집계됩니다. 누적치는 Reset Diagnostics로만 초기화합니다.", MessageType.Info);
            EditorGUILayout.IntField("Deactivate Transitions", policy.DeactivateTransitions);
            EditorGUILayout.IntField("Reactivate Transitions", policy.ReactivateTransitions);
            EditorGUILayout.LabelField("Last Dormancy Reason", policy.LastDormancyReason, EditorStyles.wordWrappedLabel);
            EditorGUILayout.HelpBox("Inactive는 충돌도 제거합니다. 허용 마커 + 지정한 고정 Ground + 독립된 장식 큐브만 테스트하세요. " +
                "등록 수는 유지됩니다. Restore And Reset은 비활성화도 복원합니다.", MessageType.Info);
            EditorGUILayout.IntField("Hide Transitions", policy.HideTransitions);
            EditorGUILayout.IntField("Restore Transitions", policy.RestoreTransitions);
            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                if (GUILayout.Button("Reset Dormancy Diagnostics")) policy.ResetDormancyDiagnostics();
                if (GUILayout.Button("Capture Status")) policy.CaptureStatus();
                if (GUILayout.Button("Restore And Reset Timer")) policy.RestoreAndReset();
                if (GUILayout.Button(policy.enabled ? "Pause And Restore" : "Resume Policy"))
                    policy.enabled = !policy.enabled;
            }
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying;
    }
}
