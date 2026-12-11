using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// 한 지점 아래의 바닥 높이를 레이캐스트로 읽는다.
    /// 캐릭터 자신의 Collider와 굴러다니는 물체(물리로 움직이는 파편 등)는 바닥으로 보지 않는다.
    /// </summary>
    public static class GroundProbe
    {
        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        /// <param name="self">무시할 캐릭터 루트</param>
        /// <param name="point">높이를 읽을 지점</param>
        /// <param name="above">지점 위 어디서부터 쏠지 (m)</param>
        /// <param name="below">지점 아래 어디까지 찾을지 (m)</param>
        public static bool TryGetHeight(Transform self, Vector3 point, float above, float below,
            out float height, out Vector3 normal)
        {
            height = 0f;
            normal = Vector3.up;
            Vector3 origin = point + Vector3.up * above;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, Hits, above + below,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            float best = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                Collider collider = Hits[i].collider;
                if (collider.transform.IsChildOf(self))
                    continue;
                Rigidbody body = collider.attachedRigidbody;
                if (body != null && !body.isKinematic)
                    continue;
                if (Hits[i].point.y > best)
                {
                    best = Hits[i].point.y;
                    normal = Hits[i].normal;
                }
            }

            if (float.IsNegativeInfinity(best))
                return false;
            height = best;
            return true;
        }
    }
}
