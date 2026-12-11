using System.Collections.Generic;
using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 아바타별 파괴 판정 기준. 같은 절단이라도 메시 구성(갑옷, 옷, 분리된 메시)에 따라 손실률이 달라지므로
    /// 아바타마다 에셋 하나를 만들어 BodyDamageModel에 넣는다. 넣지 않으면 BodyDamageModel에 저장된 값을 쓴다.
    /// </summary>
    [CreateAssetMenu(menuName = "Character Damage/Body Damage Profile", fileName = "BodyDamageProfile")]
    public sealed class BodyDamageProfile : ScriptableObject
    {
        [SerializeField, Tooltip("부위별 Damaged · Destroyed 손실률")]
        private List<BodyDamageModel.PartThreshold> thresholds = BodyDamageModel.CreateDefaultThresholds();

        [SerializeField, Range(0f, 1f), Tooltip("Critical Bone(손, 발 등)이 이 비율 이상 사라지면 부위를 Destroyed로 봅니다.")]
        private float criticalBoneLoss = 0.8f;

        [SerializeField, Range(0f, 1f), Tooltip("본 자신의 표면이 이 비율 이상 사라지면 그 본과 하위 본은 떨어져 나간 것으로 봅니다.")]
        private float detachedBoneLoss = 0.9f;

        [SerializeField, Range(0f, 0.5f), Tooltip("뼈를 길이 방향으로 나눈 구간 중 이 비율 이상의 표면을 가진 구간이 통째로 사라지면 가로로 잘린 것으로 봅니다.")]
        private float severedBandMinShare = 0.08f;

        public IReadOnlyList<BodyDamageModel.PartThreshold> Thresholds => thresholds;
        public float CriticalBoneLoss => criticalBoneLoss;
        public float DetachedBoneLoss => detachedBoneLoss;
        public float SeveredBandMinShare => severedBandMinShare;

        /// <summary>부위별 기준값을 기본값(Y Bot 실측)으로 되돌린다.</summary>
        public void ResetThresholds() => thresholds = BodyDamageModel.CreateDefaultThresholds();
    }
}
