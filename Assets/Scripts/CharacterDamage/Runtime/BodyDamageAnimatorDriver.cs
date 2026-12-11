using System;
using System.Collections.Generic;
using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// BodyDamageModel의 상태를 Animator 파라미터와 레이어 가중치로 전달한다.
    ///
    /// Animator Controller에 아래 이름의 파라미터가 있으면 값을 쓰고, 없으면 무시한다.
    /// 따라서 Controller에는 필요한 파라미터만 추가하면 된다.
    ///
    ///   bool    {부위}Destroyed      예: RightArmDestroyed, LeftLegDestroyed
    ///   int     {부위}State          0 Intact, 1 Damaged, 2 Destroyed
    ///   int     LocomotionMode       0 Walk, 1 Limp, 2 Crawl, 3 None
    ///   float   MoveSpeedMultiplier  상태의 Speed Multiplier 파라미터로 연결 가능
    ///   bool    IsDead
    ///   bool    CanAttack
    ///   trigger PartDamaged / PartDestroyed   상태가 바뀐 순간 한 번
    ///   int     LastChangedPart      직전에 바뀐 부위 (BodyPart 값)
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BodyDamageAnimatorDriver : MonoBehaviour
    {
        [Serializable]
        public sealed class LayerRule
        {
            [Tooltip("Animator Controller의 레이어 이름")]
            public string layerName;

            public BodyPart part;

            [Tooltip("부위가 이 상태 이상이 되면 레이어를 켭니다.")]
            public BodyPartState minimumState = BodyPartState.Destroyed;

            [Range(0f, 1f)]
            public float targetWeight = 1f;

            [Min(0f), Tooltip("가중치가 목표값까지 바뀌는 시간(초)")]
            public float blendDuration = 0.25f;
        }

        public const string DestroyedSuffix = "Destroyed";
        public const string StateSuffix = "State";
        public const string LocomotionModeParameter = "LocomotionMode";
        public const string MoveSpeedParameter = "MoveSpeedMultiplier";
        public const string IsDeadParameter = "IsDead";
        public const string CanAttackParameter = "CanAttack";
        public const string PartDamagedTrigger = "PartDamaged";
        public const string PartDestroyedTrigger = "PartDestroyed";
        public const string LastChangedPartParameter = "LastChangedPart";

        [SerializeField]
        private BodyDamageModel model;

        [SerializeField]
        private Animator animator;

        [SerializeField]
        private List<LayerRule> layerRules = new();

        private readonly Dictionary<int, AnimatorControllerParameterType> availableParameters = new();
        private int[] layerIndices = Array.Empty<int>();
        private float[] layerWeights = Array.Empty<float>();
        private RuntimeAnimatorController cachedController;

        private void Reset()
        {
            model = GetComponentInParent<BodyDamageModel>();
            animator = GetComponentInChildren<Animator>();
        }

        private void Awake()
        {
            if (model == null)
                model = GetComponentInParent<BodyDamageModel>();
            if (animator == null)
                animator = GetComponentInChildren<Animator>();
        }

        private void OnEnable()
        {
            if (model == null)
            {
                Debug.LogWarning("BodyDamageModel이 연결되지 않았습니다.", this);
                return;
            }

            model.PartStateChanged += OnPartStateChanged;
            model.CapabilitiesChanged += OnCapabilitiesChanged;

            // Animator가 다시 켜지면 파라미터가 초기화되므로 현재 상태를 다시 쓴다.
            ApplyAll();
        }

        private void OnDisable()
        {
            if (model == null)
                return;

            model.PartStateChanged -= OnPartStateChanged;
            model.CapabilitiesChanged -= OnCapabilitiesChanged;
        }

        private void Update()
        {
            if (animator == null || model == null || !EnsureParameterCache())
                return;

            for (int i = 0; i < layerRules.Count; i++)
            {
                int layerIndex = layerIndices[i];
                if (layerIndex < 0)
                    continue;

                LayerRule rule = layerRules[i];
                float target = model.GetState(rule.part) >= rule.minimumState ? rule.targetWeight : 0f;
                float step = rule.blendDuration <= 0f ? 1f : Time.deltaTime / rule.blendDuration;

                layerWeights[i] = Mathf.MoveTowards(layerWeights[i], target, step);
                animator.SetLayerWeight(layerIndex, layerWeights[i]);
            }
        }

        private void OnPartStateChanged(BodyPart part, BodyPartState previous, BodyPartState next)
        {
            if (!EnsureParameterCache())
                return;

            ApplyPart(part);
            SetInt(LastChangedPartParameter, (int)part);
            SetTrigger(next == BodyPartState.Destroyed ? PartDestroyedTrigger : PartDamagedTrigger);
        }

        private void OnCapabilitiesChanged(BodyCapabilities capabilities)
        {
            if (EnsureParameterCache())
                ApplyCapabilities(capabilities);
        }

        private void ApplyAll()
        {
            if (!EnsureParameterCache())
                return;

            foreach (BodyPart part in BodyParts.All)
                ApplyPart(part);

            ApplyCapabilities(model.Capabilities);
        }

        private void ApplyPart(BodyPart part)
        {
            BodyPartState state = model.GetState(part);
            SetBool(part + DestroyedSuffix, state == BodyPartState.Destroyed);
            SetInt(part + StateSuffix, (int)state);
        }

        private void ApplyCapabilities(BodyCapabilities capabilities)
        {
            SetInt(LocomotionModeParameter, (int)capabilities.Locomotion);
            SetFloat(MoveSpeedParameter, capabilities.MoveSpeedMultiplier);
            SetBool(IsDeadParameter, capabilities.IsDead);
            SetBool(CanAttackParameter, capabilities.CanAttack);
        }

        /// <summary>
        /// Controller가 바뀌었을 때만 파라미터 목록과 레이어 인덱스를 다시 읽는다.
        /// </summary>
        private bool EnsureParameterCache()
        {
            if (animator == null || animator.runtimeAnimatorController == null)
                return false;

            if (cachedController == animator.runtimeAnimatorController &&
                layerIndices.Length == layerRules.Count)
            {
                return true;
            }

            cachedController = animator.runtimeAnimatorController;
            availableParameters.Clear();
            foreach (AnimatorControllerParameter parameter in animator.parameters)
                availableParameters[parameter.nameHash] = parameter.type;

            layerIndices = new int[layerRules.Count];
            layerWeights = new float[layerRules.Count];
            for (int i = 0; i < layerRules.Count; i++)
            {
                string layerName = layerRules[i]?.layerName;
                layerIndices[i] = string.IsNullOrEmpty(layerName) ? -1 : animator.GetLayerIndex(layerName);
                if (layerIndices[i] < 0)
                {
                    Debug.LogWarning($"Animator에 '{layerName}' 레이어가 없습니다.", this);
                    continue;
                }

                layerWeights[i] = animator.GetLayerWeight(layerIndices[i]);
            }

            return true;
        }

        private bool Has(string parameterName, AnimatorControllerParameterType type, out int hash)
        {
            hash = Animator.StringToHash(parameterName);
            return availableParameters.TryGetValue(hash, out AnimatorControllerParameterType actual) && actual == type;
        }

        private void SetBool(string parameterName, bool value)
        {
            if (Has(parameterName, AnimatorControllerParameterType.Bool, out int hash))
                animator.SetBool(hash, value);
        }

        private void SetInt(string parameterName, int value)
        {
            if (Has(parameterName, AnimatorControllerParameterType.Int, out int hash))
                animator.SetInteger(hash, value);
        }

        private void SetFloat(string parameterName, float value)
        {
            if (Has(parameterName, AnimatorControllerParameterType.Float, out int hash))
                animator.SetFloat(hash, value);
        }

        private void SetTrigger(string parameterName)
        {
            if (Has(parameterName, AnimatorControllerParameterType.Trigger, out int hash))
                animator.SetTrigger(hash);
        }
    }
}
