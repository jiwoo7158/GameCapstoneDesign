namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 부위 상태를 게임플레이가 읽을 기능 값으로 바꾼 결과.
    /// AI, 이동, 전투 코드는 메시나 부위 상태 대신 이 값만 보면 된다.
    /// </summary>
    public readonly struct BodyCapabilities
    {
        public readonly bool IsDead;
        public readonly bool CanUseLeftArm;
        public readonly bool CanUseRightArm;
        public readonly bool CanUseLeftHand;
        public readonly bool CanUseRightHand;
        public readonly LocomotionMode Locomotion;
        public readonly float MoveSpeedMultiplier;

        /// <summary>정강이 이상이 떨어져 나가 그 다리로 설 수 없다. 서지 않고 기어간다.</summary>
        public readonly bool HasLegStump;

        public BodyCapabilities(
            bool isDead,
            bool canUseLeftArm,
            bool canUseRightArm,
            bool canUseLeftHand,
            bool canUseRightHand,
            LocomotionMode locomotion,
            float moveSpeedMultiplier,
            bool hasLegStump = false)
        {
            HasLegStump = hasLegStump;
            IsDead = isDead;
            CanUseLeftArm = canUseLeftArm;
            CanUseRightArm = canUseRightArm;
            CanUseLeftHand = canUseLeftHand;
            CanUseRightHand = canUseRightHand;
            Locomotion = locomotion;
            MoveSpeedMultiplier = moveSpeedMultiplier;
        }

        /// <summary>무기를 쥘 손이 하나라도 남아 있어야 공격할 수 있다.</summary>
        public bool CanAttack => !IsDead && (CanUseLeftHand || CanUseRightHand);

        public static readonly BodyCapabilities Healthy =
            new BodyCapabilities(false, true, true, true, true, LocomotionMode.Walk, 1f);

        public override string ToString()
        {
            return $"Dead={IsDead}, LeftArm={CanUseLeftArm}, RightArm={CanUseRightArm}, " +
                   $"LeftHand={CanUseLeftHand}, RightHand={CanUseRightHand}, " +
                   $"Locomotion={Locomotion}, Speed={MoveSpeedMultiplier:0.##}, LegStump={HasLegStump}";
        }

        public bool Equals(in BodyCapabilities other) =>
            IsDead == other.IsDead &&
            CanUseLeftArm == other.CanUseLeftArm && CanUseRightArm == other.CanUseRightArm &&
            CanUseLeftHand == other.CanUseLeftHand && CanUseRightHand == other.CanUseRightHand &&
            Locomotion == other.Locomotion && MoveSpeedMultiplier.Equals(other.MoveSpeedMultiplier) &&
            HasLegStump == other.HasLegStump;
    }

    /// <summary>
    /// 부위 상태 → 기능 값 변환 규칙. 수치는 게임 조정용 시작값이다.
    /// </summary>
    public static class BodyCapabilityRules
    {
        public const float DamagedLegSpeed = 0.8f;
        public const float LimpSpeed = 0.5f;
        public const float CrawlSpeed = 0.2f;

        /// <param name="states">BodyPart 값을 인덱스로 하는 부위 상태 배열</param>
        /// <param name="hasLegStump">다리 부위의 본이 떨어져 나가 디딜 다리가 없는 쪽이 있는지</param>
        public static BodyCapabilities Evaluate(BodyPartState[] states, bool hasLegStump = false)
        {
            bool isDead =
                states[(int)BodyPart.Head] == BodyPartState.Destroyed ||
                states[(int)BodyPart.Torso] == BodyPartState.Destroyed;

            if (isDead)
                return new BodyCapabilities(true, false, false, false, false, LocomotionMode.None, 0f);

            bool canUseLeftArm = states[(int)BodyPart.LeftArm] != BodyPartState.Destroyed;
            bool canUseRightArm = states[(int)BodyPart.RightArm] != BodyPartState.Destroyed;

            // 팔이 파괴되면 손이 남아 있어도 쓸 수 없다.
            bool canUseLeftHand = canUseLeftArm && states[(int)BodyPart.LeftHand] != BodyPartState.Destroyed;
            bool canUseRightHand = canUseRightArm && states[(int)BodyPart.RightHand] != BodyPartState.Destroyed;

            // 발이 다치면 그 다리로 제대로 디딜 수 없으므로 이동은 둘 중 더 나쁜 상태를 따른다.
            BodyPartState left = Worse(states[(int)BodyPart.LeftLeg], states[(int)BodyPart.LeftFoot]);
            BodyPartState right = Worse(states[(int)BodyPart.RightLeg], states[(int)BodyPart.RightFoot]);
            int destroyedLegs =
                (left == BodyPartState.Destroyed ? 1 : 0) + (right == BodyPartState.Destroyed ? 1 : 0);
            int damagedLegs =
                (left == BodyPartState.Damaged ? 1 : 0) + (right == BodyPartState.Damaged ? 1 : 0);

            LocomotionMode locomotion;
            float speed;
            // 정강이가 없으면 무릎으로는 걸을 수 없으므로 기어간다.
            if (destroyedLegs == 2 || hasLegStump)
            {
                locomotion = LocomotionMode.Crawl;
                speed = CrawlSpeed;
            }
            else if (destroyedLegs == 1 || damagedLegs == 2)
            {
                locomotion = LocomotionMode.Limp;
                speed = LimpSpeed;
            }
            else if (damagedLegs == 1)
            {
                locomotion = LocomotionMode.Walk;
                speed = DamagedLegSpeed;
            }
            else
            {
                locomotion = LocomotionMode.Walk;
                speed = 1f;
            }

            return new BodyCapabilities(
                false, canUseLeftArm, canUseRightArm, canUseLeftHand, canUseRightHand, locomotion, speed, hasLegStump);
        }

        private static BodyPartState Worse(BodyPartState a, BodyPartState b) => a > b ? a : b;
    }
}
