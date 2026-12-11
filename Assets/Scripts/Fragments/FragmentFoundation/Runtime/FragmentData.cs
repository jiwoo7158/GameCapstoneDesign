using System;
using UnityEngine;

namespace Capstone.Fragments
{
    // 저장 데이터/다른 팀원의 코드와 연결되는 값이므로 기존 숫자를 바꾸지 않는다.
    public enum FragmentType
    {
        Blade = 0,
        Penetration = 1,
        Heavy = 2
    }

    /// <summary>
    /// 파괴 시스템이 전달하는 파편 메타데이터. Mesh와 Material은 Fragment의
    /// Unity 컴포넌트에 보관하고 여기에서는 복제하거나 소유하지 않는다.
    /// Source ID의 0은 미지정. 팀의 ID 발급 체계는 별도로 합의한다.
    /// </summary>
    [Serializable]
    public struct FragmentData
    {
        [SerializeField] private FragmentType type;
        [SerializeField, Min(0.001f)] private float massKg;
        [SerializeField] private int sourceEnemyId;
        [SerializeField] private int sourceRegionId;
        [SerializeField] private int fractureId;

        public FragmentType Type => type;
        public float MassKg => massKg;
        public int SourceEnemyId => sourceEnemyId;
        public int SourceRegionId => sourceRegionId;
        public int FractureId => fractureId;

        public FragmentData(FragmentType type, float massKg,
            int sourceEnemyId = 0, int sourceRegionId = 0, int fractureId = 0)
        {
            this.type = type;
            this.massKg = massKg;
            this.sourceEnemyId = sourceEnemyId;
            this.sourceRegionId = sourceRegionId;
            this.fractureId = fractureId;
        }

        public bool TryValidate(out string error)
        {
            if (type != FragmentType.Blade && type != FragmentType.Penetration &&
                type != FragmentType.Heavy)
            {
                error = "정의되지 않은 FragmentType입니다.";
                return false;
            }

            if (float.IsNaN(massKg) || float.IsInfinity(massKg) || massKg < 0.001f)
            {
                error = "Mass Kg는 0.001 이상의 유한한 값이어야 합니다.";
                return false;
            }

            error = null;
            return true;
        }
    }
}
