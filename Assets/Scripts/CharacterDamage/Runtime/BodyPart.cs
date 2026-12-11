namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 기능 손상을 판정하는 신체 부위. 값은 배열 인덱스로 사용하므로 순서를 바꾸지 않는다.
    /// </summary>
    public enum BodyPart
    {
        None = -1,
        Head = 0,
        Torso = 1,
        LeftArm = 2,
        RightArm = 3,
        LeftLeg = 4,
        RightLeg = 5,
        LeftHand = 6,
        RightHand = 7,
        LeftFoot = 8,
        RightFoot = 9
    }

    /// <summary>
    /// 부위 상태. 파괴는 되돌릴 수 없으므로 상태는 위로만 올라간다.
    /// </summary>
    public enum BodyPartState
    {
        Intact = 0,
        Damaged = 1,
        Destroyed = 2
    }

    /// <summary>
    /// 다리 손상에 따른 이동 방식. Animator의 LocomotionMode int 파라미터와 값이 같다.
    /// </summary>
    public enum LocomotionMode
    {
        Walk = 0,
        Limp = 1,
        Crawl = 2,
        None = 3
    }

    public static class BodyParts
    {
        public const int Count = 10;

        public static readonly BodyPart[] All =
        {
            BodyPart.Head,
            BodyPart.Torso,
            BodyPart.LeftArm,
            BodyPart.RightArm,
            BodyPart.LeftLeg,
            BodyPart.RightLeg,
            BodyPart.LeftHand,
            BodyPart.RightHand,
            BodyPart.LeftFoot,
            BodyPart.RightFoot
        };
    }
}
