using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 파괴 시스템이 전달하는 충돌 정보. 손상 판정 자체에는 필요하지 않고,
    /// 피격 방향 애니메이션처럼 "어디서 맞았는가"가 필요한 곳에서 사용한다.
    /// </summary>
    public readonly struct BodyFractureInfo
    {
        public readonly Vector3 WorldHitPoint;
        public readonly Vector3 WorldDirection;
        public readonly float Strength;

        /// <summary>충격 범위 반경 (m). 0이면 맞은 점에서 가장 가까운 뼈로만 맞은 부위를 정한다.</summary>
        public readonly float Radius;

        public BodyFractureInfo(Vector3 worldHitPoint, Vector3 worldDirection, float strength, float radius = 0f)
        {
            WorldHitPoint = worldHitPoint;
            WorldDirection = worldDirection;
            Strength = strength;
            Radius = Mathf.Max(0f, radius);
        }
    }

    /// <summary>
    /// 캐릭터의 부위별 손실률과 상태(Intact/Damaged/Destroyed)를 관리한다.
    ///
    /// 손실률은 파괴 전후의 Skinned Mesh 표면을 본별로 비교해 직접 계산하므로
    /// 파괴 시스템은 메시를 교체하기만 하면 된다. (자동 감지)
    /// 파괴 시스템이 충돌 정보를 함께 넘기고 싶으면 NotifyFracture()를 호출한다.
    /// 모든 API는 Unity 메인 스레드에서 호출한다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BodyPartMap))]
    public sealed class BodyDamageModel : MonoBehaviour
    {
        [Serializable]
        public sealed class PartThreshold
        {
            public BodyPart part;

            [Range(0f, 1f), Tooltip("이 비율 이상 표면이 사라지면 Damaged")]
            public float damagedLoss = 0.1f;

            [Range(0f, 1f), Tooltip("이 비율 이상 표면이 사라지면 Destroyed")]
            public float destroyedLoss = 0.4f;
        }

        [Serializable]
        private struct PartDebugView
        {
            public BodyPart part;
            public BodyPartState state;
            [Range(0f, 1f)] public float loss;
        }

        [SerializeField, Tooltip("아바타별 판정 기준 에셋. 넣으면 아래 기준값 대신 이 에셋의 값을 씁니다.")]
        private BodyDamageProfile profile;

        [SerializeField]
        private List<PartThreshold> thresholds = CreateDefaultThresholds();

        [SerializeField, Range(0f, 1f), Tooltip("Critical Bone(손, 발 등)이 이 비율 이상 사라지면 부위를 Destroyed로 봅니다.")]
        private float criticalBoneLoss = 0.8f;

        [SerializeField, Range(0f, 1f), Tooltip("본 자신의 표면이 이 비율 이상 사라지면 그 본과 하위 본은 떨어져 나간 것으로 봅니다.")]
        private float detachedBoneLoss = 0.9f;

        [SerializeField, Range(0f, 0.5f), Tooltip("뼈를 길이 방향으로 나눈 구간 중 이 비율 이상의 표면을 가진 구간이 통째로 사라지면 가로로 잘린 것으로 봅니다.")]
        private float severedBandMinShare = 0.08f;

        /// <summary>끊겼다고 보려면 연속으로 비어야 하는 구간 수 (뼈 길이의 1/4)</summary>
        private const int SeveredMinBands = 2;

        /// <summary>
        /// 구간 하나가 비었다고 보는 손실률. 무릎 쪽이 86% 사라져 정강이가 떠 있던 실험 결과를 반영해
        /// 본 전체 기준(90%)보다 낮춘다. 연속 구간 조건이 있어 끝부분만 깎인 경우는 여전히 제외된다.
        /// </summary>
        private const float SeveredBandLoss = 0.8f;

        [SerializeField, Tooltip("SkinnedMeshRenderer의 메시가 바뀌면 LateUpdate에서 자동으로 다시 판정합니다.")]
        private bool autoDetectMeshChanges = true;

        [SerializeField, Tooltip("손상 집계에서 제외할 Renderer (장비, 관절 장식 등)")]
        private List<SkinnedMeshRenderer> excludedRenderers = new();

        [Header("Debug (읽기 전용)")]
        [SerializeField]
        private PartDebugView[] debugView = new PartDebugView[0];

        private BodyPartMap map;
        private BodyPartMap Map => map != null ? map : map = GetComponent<BodyPartMap>();
        private readonly HashSet<Transform> boneSet = new HashSet<Transform>();

        private readonly Dictionary<Transform, float> baselineByBone = new();
        private readonly Dictionary<Transform, float> currentByBone = new();
        private readonly HashSet<Transform> detachedBones = new();
        private readonly Dictionary<Transform, float[]> baselineBands = new();
        private readonly Dictionary<Transform, float[]> currentBands = new();
        private readonly HashSet<Mesh> baselineMeshes = new();
        private readonly List<SkinnedMeshRenderer> trackedRenderers = new();
        private readonly List<Mesh> trackedMeshes = new();

        private readonly float[] baselineByPart = new float[BodyParts.Count];
        private readonly float[] currentByPart = new float[BodyParts.Count];
        private readonly float[] measuredLoss = new float[BodyParts.Count];
        private readonly float[] simulatedLoss = new float[BodyParts.Count];
        private readonly bool[] criticalBoneLost = new bool[BodyParts.Count];
        private readonly bool[] partInRange = new bool[BodyParts.Count];
        private readonly float[] lossBeforeHit = new float[BodyParts.Count];
        private readonly BodyPartState[] states = new BodyPartState[BodyParts.Count];

        private bool hasBaseline;

        private static readonly ProfilerMarker EvaluateMarker =
            new ProfilerMarker("CharacterDamage.Evaluate");

        /// <summary>부위 상태가 바뀔 때 (부위, 이전 상태, 새 상태)</summary>
        public event Action<BodyPart, BodyPartState, BodyPartState> PartStateChanged;

        /// <summary>기능 값이 바뀔 때</summary>
        public event Action<BodyCapabilities> CapabilitiesChanged;

        /// <summary>처음 사망 판정이 났을 때 한 번</summary>
        public event Action Died;

        /// <summary>떨어져 나간 본이 새로 생겼을 때</summary>
        public event Action DetachedBonesChanged;

        /// <summary>
        /// 파괴 시스템이 맞은 정보를 넘겨 판정이 끝난 뒤 (충돌 정보, 맞은 부위).
        /// 피격 반동·사망 넉백처럼 맞은 위치·방향이 필요한 곳에서 쓴다.
        /// </summary>
        public event Action<BodyFractureInfo, BodyPart> Hit;

        public BodyCapabilities Capabilities { get; private set; } = BodyCapabilities.Healthy;
        public BodyFractureInfo? LastFracture { get; private set; }

        /// <summary>마지막으로 맞은 시각 (Time.time). 맞은 적이 없으면 음의 무한대.</summary>
        public float LastFractureTime { get; private set; } = float.NegativeInfinity;

        /// <summary>
        /// 마지막으로 맞은 부위. 충격 반경이 있으면 반경 안에서 실제로 가장 많이 잘린 부위,
        /// 없거나 잘린 부위가 없으면 맞은 위치에서 가장 가까운 뼈의 부위로 정한다.
        /// </summary>
        public BodyPart LastHitPart { get; private set; } = BodyPart.None;
        public bool HasBaseline => hasBaseline;

        /// <summary>아바타별 판정 기준. 비어 있으면 이 컴포넌트에 저장된 기준값을 쓴다. 바꾸면 바로 다시 판정하지만 상태는 올라가기만 한다.</summary>
        public BodyDamageProfile Profile
        {
            get => profile;
            set
            {
                profile = value;
                if (hasBaseline)
                    Reevaluate();
            }
        }

        private float CriticalBoneLoss => profile != null ? profile.CriticalBoneLoss : criticalBoneLoss;
        private float DetachedBoneLoss => profile != null ? profile.DetachedBoneLoss : detachedBoneLoss;
        private float SeveredBandMinShare => profile != null ? profile.SeveredBandMinShare : severedBandMinShare;

        /// <summary>실제 측정으로 표면이 사라진 본. 몸통 본은 포함하지 않는다.</summary>
        public IReadOnlyCollection<Transform> DetachedBones => detachedBones;

        public bool IsDetached(Transform bone) => bone != null && detachedBones.Contains(bone);

        public BodyPartState GetState(BodyPart part) =>
            part == BodyPart.None ? BodyPartState.Intact : states[(int)part];

        /// <summary>0 = 온전함, 1 = 부위 표면이 모두 사라짐</summary>
        public float GetLoss(BodyPart part) =>
            part == BodyPart.None ? 0f : Mathf.Max(measuredLoss[(int)part], simulatedLoss[(int)part]);

        private void Start()
        {
            if (!hasBaseline)
                CaptureBaseline();
        }

        private void LateUpdate()
        {
            if (autoDetectMeshChanges && hasBaseline && HaveTrackedMeshesChanged())
                Reevaluate();
        }

        /// <summary>
        /// 현재 메시를 "온전한 상태"로 기록한다. Start에서 자동 호출된다.
        /// </summary>
        public void CaptureBaseline()
        {
            if (!Map.TryValidate(out string error))
                Debug.LogWarning($"BodyPartMap 설정 오류: {error}", this);

            RefreshTrackedRenderers();

            baselineMeshes.Clear();
            foreach (SkinnedMeshRenderer renderer in trackedRenderers)
                baselineMeshes.Add(renderer.sharedMesh);

            Measure(baselineByBone, baselineBands);
            SumByPart(baselineByBone, baselineByPart);
            detachedBones.Clear();

            Array.Clear(measuredLoss, 0, measuredLoss.Length);
            Array.Clear(criticalBoneLost, 0, criticalBoneLost.Length);
            hasBaseline = true;

            for (int i = 0; i < BodyParts.Count; i++)
            {
                if (baselineByPart[i] <= 0f)
                    Debug.LogWarning($"{(BodyPart)i} 부위에 연결된 메시 표면이 없습니다. 루트 본 지정을 확인하세요.", this);
            }

            UpdateStates();
        }

        /// <summary>
        /// 파괴 시스템이 메시를 바꾼 직후 호출한다. 자동 감지를 켜 두었다면 호출하지 않아도
        /// 판정은 되지만, 충돌 정보를 애니메이션에 전달하려면 호출해야 한다.
        /// </summary>
        public void NotifyFracture(in BodyFractureInfo info)
        {
            // 판정으로 본이 숨겨지기 전에 맞은 부위를 먼저 정한다.
            Array.Clear(partInRange, 0, partInRange.Length);
            BodyPart hitPart = FindHitPart(info.WorldHitPoint, info.Radius, partInRange, out _);
            for (int i = 0; i < BodyParts.Count; i++)
                lossBeforeHit[i] = GetLoss((BodyPart)i);

            LastFracture = info;
            LastFractureTime = Time.time;
            Reevaluate();

            // 충격 범위가 있으면 범위 안 부위 중 이번에 실제로 가장 많이 잘린 부위를 맞은 부위로 본다.
            // 가장 가까운 뼈는 범위 가장자리를 스친 작은 부위일 수 있다.
            if (info.Radius > 0f)
            {
                float bestGain = 1e-4f;
                for (int i = 0; i < BodyParts.Count; i++)
                {
                    float gain = GetLoss((BodyPart)i) - lossBeforeHit[i];
                    if (partInRange[i] && gain > bestGain)
                    {
                        bestGain = gain;
                        hitPart = (BodyPart)i;
                    }
                }
            }
            LastHitPart = hitPart;
            Hit?.Invoke(info, hitPart);
        }

        /// <summary>
        /// 맞은 위치에서 가장 가까운 뼈(뼈에서 자식 뼈까지의 선분 기준)와 그 부위를 찾는다.
        /// 이미 떨어져 나간 뼈는 제외한다.
        /// </summary>
        public BodyPart ResolveHitPart(Vector3 worldPoint, out Transform nearestBone) =>
            FindHitPart(worldPoint, 0f, null, out nearestBone);

        // inRange가 있으면 뼈 선분이 맞은 점에서 radius 안에 드는 부위를 표시한다.
        private BodyPart FindHitPart(Vector3 worldPoint, float radius, bool[] inRange, out Transform nearestBone)
        {
            nearestBone = null;
            float best = float.MaxValue;
            if (trackedRenderers.Count == 0)
                RefreshTrackedRenderers();

            foreach (SkinnedMeshRenderer renderer in trackedRenderers)
            {
                if (renderer == null)
                    continue;
                Transform[] bones = renderer.bones;
                boneSet.Clear();
                boneSet.UnionWith(bones);
                foreach (Transform bone in bones)
                {
                    if (bone == null || detachedBones.Contains(bone) || Map.Resolve(bone) == BodyPart.None)
                        continue;
                    // 뼈 아래에 히트박스 같은 다른 오브젝트가 있을 수 있으므로 자식 뼈만 끝점으로 쓴다.
                    Vector3 end = bone.position;
                    for (int i = 0; i < bone.childCount; i++)
                    {
                        if (boneSet.Contains(bone.GetChild(i)))
                        {
                            end = bone.GetChild(i).position;
                            break;
                        }
                    }
                    float distance = DistanceToSegment(worldPoint, bone.position, end);
                    if (inRange != null && distance <= radius)
                        inRange[(int)Map.Resolve(bone)] = true;
                    if (distance < best)
                    {
                        best = distance;
                        nearestBone = bone;
                    }
                }
            }

            return nearestBone != null ? Map.Resolve(nearestBone) : BodyPart.None;
        }

        private static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(point, a + ab * t);
        }

        /// <summary>
        /// 현재 메시를 다시 측정해 부위 상태를 갱신한다.
        /// </summary>
        public void Reevaluate()
        {
            if (!hasBaseline)
            {
                CaptureBaseline();
                return;
            }

            using (EvaluateMarker.Auto())
            {
                RefreshTrackedRenderers();
                Measure(currentByBone, currentBands);
                UpdateDetachedBones();
                SumByPart(currentByBone, currentByPart);

                for (int i = 0; i < BodyParts.Count; i++)
                {
                    measuredLoss[i] = baselineByPart[i] > 0f
                        ? Mathf.Clamp01(1f - currentByPart[i] / baselineByPart[i])
                        : 0f;
                }

                EvaluateCriticalBones();
                UpdateStates();
            }
        }

        /// <summary>
        /// 실제 파괴 없이 손실률을 지정한다. 파괴 시스템이 준비되기 전 테스트용(Mock)이다.
        /// 실제 측정값보다 큰 값만 반영된다.
        /// </summary>
        public void SimulateLoss(BodyPart part, float loss)
        {
            if (part == BodyPart.None)
                return;

            simulatedLoss[(int)part] = Mathf.Clamp01(loss);
            UpdateStates();
        }

        /// <summary>
        /// 실제 파괴 없이 본과 그 하위 본이 떨어져 나간 것으로 표시한다. 테스트용(Mock)이다.
        /// 손실률은 바꾸지 않으므로 상태가 필요하면 SimulateLoss와 함께 쓴다.
        /// </summary>
        public void SimulateDetach(Transform bone)
        {
            if (bone == null)
                return;

            bool changed = false;
            foreach (Transform child in bone.GetComponentsInChildren<Transform>(true))
                changed |= detachedBones.Add(child);

            if (!changed)
                return;

            DetachedBonesChanged?.Invoke();
            UpdateStates();
        }

        private void RefreshTrackedRenderers()
        {
            trackedRenderers.Clear();
            trackedMeshes.Clear();

            foreach (SkinnedMeshRenderer renderer in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer == null || renderer.sharedMesh == null || excludedRenderers.Contains(renderer))
                    continue;

                trackedRenderers.Add(renderer);
                trackedMeshes.Add(renderer.sharedMesh);
            }
        }

        private bool HaveTrackedMeshesChanged()
        {
            for (int i = 0; i < trackedRenderers.Count; i++)
            {
                SkinnedMeshRenderer renderer = trackedRenderers[i];
                if (renderer == null || renderer.sharedMesh != trackedMeshes[i])
                    return true;
            }

            return false;
        }

        private void Measure(Dictionary<Transform, float> weightByBone, Dictionary<Transform, float[]> bandsByBone)
        {
            weightByBone.Clear();
            bandsByBone.Clear();
            foreach (SkinnedMeshRenderer renderer in trackedRenderers)
            {
                Mesh mesh = renderer.sharedMesh;

                // 파괴로 생성된 메시는 마지막 서브메시가 절단 단면이다. 원래 표면이 아니므로 제외한다.
                int surfaceSubMeshes = baselineMeshes.Contains(mesh) || mesh.subMeshCount <= 1
                    ? mesh.subMeshCount
                    : mesh.subMeshCount - 1;

                SkinWeightCensus.Accumulate(mesh, renderer.bones, surfaceSubMeshes, weightByBone, bandsByBone);
            }
        }

        private void SumByPart(Dictionary<Transform, float> weightByBone, float[] byPart)
        {
            Array.Clear(byPart, 0, byPart.Length);
            foreach (KeyValuePair<Transform, float> pair in weightByBone)
            {
                BodyPart part = Map.Resolve(pair.Key);
                if (part != BodyPart.None)
                    byPart[(int)part] += pair.Value;
            }
        }

        /// <summary>
        /// 본 자신의 표면이 사라지면 그 아래 본은 몸과 끊어진 것이다. 손바닥이 잘리면 손가락 메시가
        /// 남아 있어도 공중에 뜬 조각이므로, 하위 본까지 떨어진 것으로 보고 남은 면적에서도 뺀다.
        /// </summary>
        private void UpdateDetachedBones()
        {
            bool changed = false;
            foreach (KeyValuePair<Transform, float> pair in baselineByBone)
            {
                if (pair.Value <= 0f || detachedBones.Contains(pair.Key))
                    continue;

                // 몸통이 사라지면 사망이므로 숨기지 않는다. None은 부위 밖의 상위 본이다.
                BodyPart part = Map.Resolve(pair.Key);
                if (part == BodyPart.None || part == BodyPart.Torso)
                    continue;

                currentByBone.TryGetValue(pair.Key, out float current);
                if (1f - current / pair.Value >= DetachedBoneLoss || IsSeveredAcross(pair.Key) || HasDetachedAncestor(pair.Key))
                    changed |= detachedBones.Add(pair.Key);
            }

            // 위 순회에서 부모가 자식보다 늦게 표시될 수 있으므로 한 번 더 전파한다.
            foreach (Transform bone in baselineByBone.Keys)
            {
                if (HasDetachedAncestor(bone))
                    changed |= detachedBones.Add(bone);
            }

            foreach (Transform bone in detachedBones)
                currentByBone[bone] = 0f;

            if (changed)
                DetachedBonesChanged?.Invoke();
        }

        /// <summary>
        /// 뼈 길이 방향 구간이 연속으로 통째로 사라지면 그 너머는 몸과 끊어진 조각이다.
        /// 뼈 전체 면적은 절반쯤 남아도 전완 중간이 잘리면 손과 전완 끝이 떠 있게 되는 경우를 잡는다.
        /// 실제 절단 실험에서 끝 구간 하나만 비는 경우는 관절 조각만 깎이고 이웃 뼈의 표면이 겹쳐
        /// 이어져 있었으므로, 연속 구간 수가 <see cref="SeveredMinBands"/> 이상일 때만 끊긴 것으로 본다.
        /// 표면이 거의 없는 구간(관절 사이 빈 곳)은 판단에서 빼되 연속은 끊지 않는다.
        /// </summary>
        private bool IsSeveredAcross(Transform bone)
        {
            if (!baselineBands.TryGetValue(bone, out float[] baseline))
                return false;

            currentBands.TryGetValue(bone, out float[] current);
            float total = 0f;
            foreach (float band in baseline)
                total += band;

            int emptyRun = 0;
            for (int i = 0; i < baseline.Length; i++)
            {
                float remaining = current != null ? current[i] : 0f;
                bool empty = remaining < baseline[i] * (1f - SeveredBandLoss);

                if (baseline[i] < total * SeveredBandMinShare)
                {
                    if (!empty)
                        emptyRun = 0;
                    continue;
                }

                emptyRun = empty ? emptyRun + 1 : 0;
                if (emptyRun >= SeveredMinBands)
                    return true;
            }

            return false;
        }

        private bool HasDetachedAncestor(Transform bone)
        {
            for (Transform current = bone.parent; current != null && current != transform; current = current.parent)
            {
                if (detachedBones.Contains(current))
                    return true;
            }

            return false;
        }

        private void EvaluateCriticalBones()
        {
            foreach (BodyPartMap.PartDefinition definition in Map.Parts)
            {
                if (definition?.criticalBones == null || definition.part == BodyPart.None)
                    continue;

                foreach (Transform bone in definition.criticalBones)
                {
                    if (bone == null || !baselineByBone.TryGetValue(bone, out float baseline) || baseline <= 0f)
                        continue;

                    currentByBone.TryGetValue(bone, out float current);
                    if (1f - current / baseline >= CriticalBoneLoss)
                        criticalBoneLost[(int)definition.part] = true;
                }
            }
        }

        private void UpdateStates()
        {
            var changes = new List<(BodyPart part, BodyPartState previous, BodyPartState next)>();

            for (int i = 0; i < BodyParts.Count; i++)
            {
                var part = (BodyPart)i;
                BodyPartState next = Classify(part, GetLoss(part), criticalBoneLost[i]);

                // 파괴는 되돌릴 수 없으므로 상태는 올라가기만 한다.
                if (next > states[i])
                {
                    changes.Add((part, states[i], next));
                    states[i] = next;
                }
            }

            RefreshDebugView();

            // 다리가 떨어져 나가는 것은 상태 변화 없이도 일어날 수 있으므로 기능은 매번 다시 계산해 비교한다.
            bool wasDead = Capabilities.IsDead;
            BodyCapabilities previousCapabilities = Capabilities;
            Capabilities = BodyCapabilityRules.Evaluate(states, HasLegStump());

            if (changes.Count == 0 && Capabilities.Equals(previousCapabilities))
                return;

            foreach ((BodyPart part, BodyPartState previous, BodyPartState next) in changes)
                PartStateChanged?.Invoke(part, previous, next);

            CapabilitiesChanged?.Invoke(Capabilities);

            if (!wasDead && Capabilities.IsDead)
                Died?.Invoke();
        }

        /// <summary>다리 부위(허벅지·정강이)의 본이 떨어져 나가면 그 다리로는 디딜 수 없다. 발만 없는 경우는 제외.</summary>
        private bool HasLegStump()
        {
            foreach (Transform bone in detachedBones)
            {
                BodyPart part = Map.Resolve(bone);
                if (part == BodyPart.LeftLeg || part == BodyPart.RightLeg)
                    return true;
            }

            return false;
        }

        private BodyPartState Classify(BodyPart part, float loss, bool criticalLost)
        {
            if (criticalLost)
                return BodyPartState.Destroyed;

            PartThreshold threshold = FindThreshold(part);
            float damaged = threshold?.damagedLoss ?? 0.1f;
            float destroyed = threshold?.destroyedLoss ?? 0.4f;

            if (loss >= destroyed)
                return BodyPartState.Destroyed;
            if (loss >= damaged)
                return BodyPartState.Damaged;
            return BodyPartState.Intact;
        }

        private PartThreshold FindThreshold(BodyPart part)
        {
            IReadOnlyList<PartThreshold> source = profile != null ? profile.Thresholds : thresholds;
            foreach (PartThreshold threshold in source)
            {
                if (threshold != null && threshold.part == part)
                    return threshold;
            }

            return null;
        }

        private void RefreshDebugView()
        {
            if (debugView.Length != BodyParts.Count)
                debugView = new PartDebugView[BodyParts.Count];

            for (int i = 0; i < BodyParts.Count; i++)
            {
                debugView[i] = new PartDebugView
                {
                    part = (BodyPart)i,
                    state = states[i],
                    loss = GetLoss((BodyPart)i)
                };
            }
        }

        internal static List<PartThreshold> CreateDefaultThresholds()
        {
            return new List<PartThreshold>
            {
                new() { part = BodyPart.Head, damagedLoss = 0.05f, destroyedLoss = 0.3f },
                new() { part = BodyPart.Torso, damagedLoss = 0.1f, destroyedLoss = 0.5f },
                new() { part = BodyPart.LeftArm, damagedLoss = 0.1f, destroyedLoss = 0.4f },
                new() { part = BodyPart.RightArm, damagedLoss = 0.1f, destroyedLoss = 0.4f },
                // 실제 절단에서 허벅지는 6발에 34% 안팎에서 더 잘리지 않아 40%로는 파괴에 닿지 않았다.
                new() { part = BodyPart.LeftLeg, damagedLoss = 0.1f, destroyedLoss = 0.3f },
                new() { part = BodyPart.RightLeg, damagedLoss = 0.1f, destroyedLoss = 0.3f },
                // 손은 손목이 끊기면 100%로 뛰므로 기준값보다 연결 판정이 먼저 작동한다.
                // 실제 절단에서 손은 18~33%에서 더 잘리지 않고, 손목을 스치면 5~6%만 줄어든다.
                new() { part = BodyPart.LeftHand, damagedLoss = 0.05f, destroyedLoss = 0.18f },
                new() { part = BodyPart.RightHand, damagedLoss = 0.05f, destroyedLoss = 0.18f },
                // 발은 50% 안팎에서 절단이 멈춰 50% 기준이 결과를 우연에 맡겼다.
                new() { part = BodyPart.LeftFoot, damagedLoss = 0.2f, destroyedLoss = 0.4f },
                new() { part = BodyPart.RightFoot, damagedLoss = 0.2f, destroyedLoss = 0.4f }
            };
        }

        /// <summary>임계값을 기본값으로 되돌린다. 부위가 추가된 기존 프리팹을 갱신할 때 쓴다.</summary>
        public void ResetThresholds()
        {
            thresholds = CreateDefaultThresholds();
        }

        // ---- Mock 테스트 (Play Mode에서 컴포넌트 메뉴로 실행) ----

        [ContextMenu("Mock/Damage Right Arm")]
        private void MockDamageRightArm() => SimulateLoss(BodyPart.RightArm, 0.2f);

        [ContextMenu("Mock/Destroy Right Arm")]
        private void MockDestroyRightArm() => SimulateLoss(BodyPart.RightArm, 1f);

        [ContextMenu("Mock/Destroy Left Arm")]
        private void MockDestroyLeftArm() => SimulateLoss(BodyPart.LeftArm, 1f);

        [ContextMenu("Mock/Destroy Right Hand")]
        private void MockDestroyRightHand() => SimulateLoss(BodyPart.RightHand, 1f);

        [ContextMenu("Mock/Destroy Left Foot")]
        private void MockDestroyLeftFoot() => SimulateLoss(BodyPart.LeftFoot, 1f);

        [ContextMenu("Mock/Damage Left Leg")]
        private void MockDamageLeftLeg() => SimulateLoss(BodyPart.LeftLeg, 0.2f);

        [ContextMenu("Mock/Destroy Left Leg")]
        private void MockDestroyLeftLeg() => SimulateLoss(BodyPart.LeftLeg, 1f);

        [ContextMenu("Mock/Destroy Right Leg")]
        private void MockDestroyRightLeg() => SimulateLoss(BodyPart.RightLeg, 1f);

        [ContextMenu("Mock/Destroy Head")]
        private void MockDestroyHead() => SimulateLoss(BodyPart.Head, 1f);

        [ContextMenu("Mock/Log State")]
        private void MockLogState()
        {
            foreach (BodyPart part in BodyParts.All)
                Debug.Log($"{part}: {GetState(part)} (loss {GetLoss(part):P0})", this);
            Debug.Log(Capabilities.ToString(), this);
        }
    }
}
