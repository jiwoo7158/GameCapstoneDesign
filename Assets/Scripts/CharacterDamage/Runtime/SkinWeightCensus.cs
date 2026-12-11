using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace Capstone.CharacterDamage
{
    /// <summary>
    /// Skinned Mesh 표면이 본마다 얼마나 붙어 있는지를 "면적 × 가중치"로 집계한다.
    ///
    /// 정점 수가 아니라 면적을 쓰는 이유: 절단은 삼각형을 잘게 나눠 정점을 늘리지만
    /// 표면 면적은 거의 보존한다. 따라서 파괴 전후 값을 비교하면 실제로 떨어져 나간
    /// 표면의 비율을 얻을 수 있다. 좌표는 Bind Pose 기준이라 현재 애니메이션 자세와 무관하다.
    /// </summary>
    public static class SkinWeightCensus
    {
        /// <summary>뼈 하나를 길이 방향으로 나누는 구간 수</summary>
        public const int BandCount = 8;

        private static readonly List<Vector3> Vertices = new();
        private static readonly List<int> Triangles = new();
        private static float[] vertexAreas = new float[0];

        /// <summary>
        /// 메시의 앞쪽 <paramref name="surfaceSubMeshCount"/>개 서브메시만 집계해
        /// <paramref name="weightByBone"/>에 더한다. 절단 단면(Cut Face) 서브메시는
        /// 원래 표면이 아니므로 호출 측에서 개수를 줄여 제외한다.
        /// <paramref name="bandsByBone"/>을 주면 하위 본이 하나인 뼈의 표면을 뼈 길이 방향
        /// <see cref="BandCount"/>개 구간으로도 나눠 더한다. 어떤 구간이 통째로 사라지면 그 뼈는 가로로 잘린 것이다.
        /// </summary>
        public static void Accumulate(
            Mesh mesh,
            Transform[] bones,
            int surfaceSubMeshCount,
            Dictionary<Transform, float> weightByBone,
            Dictionary<Transform, float[]> bandsByBone = null)
        {
            if (mesh == null || bones == null || weightByBone == null)
                return;

            if (!mesh.isReadable)
            {
                Debug.LogWarning($"'{mesh.name}' 메시가 Read/Write 비활성이라 손상 집계에서 제외합니다.");
                return;
            }

            NativeArray<byte> bonesPerVertex = mesh.GetBonesPerVertex();
            if (bonesPerVertex.Length == 0)
                return;

            NativeArray<BoneWeight1> boneWeights = mesh.GetAllBoneWeights();

            mesh.GetVertices(Vertices);
            int vertexCount = Vertices.Count;
            if (vertexAreas.Length < vertexCount)
                vertexAreas = new float[vertexCount];
            System.Array.Clear(vertexAreas, 0, vertexCount);

            Matrix4x4[] bindPoses = bandsByBone != null ? mesh.bindposes : null;
            Vector3[] axes = bandsByBone != null ? BoneAxes(bones, bindPoses) : null;
            int[] weightStart = bandsByBone != null ? WeightStarts(bonesPerVertex, vertexCount) : null;

            int subMeshCount = Mathf.Min(surfaceSubMeshCount, mesh.subMeshCount);
            for (int subMesh = 0; subMesh < subMeshCount; subMesh++)
            {
                mesh.GetTriangles(Triangles, subMesh);
                for (int i = 0; i + 2 < Triangles.Count; i += 3)
                {
                    int a = Triangles[i];
                    int b = Triangles[i + 1];
                    int c = Triangles[i + 2];
                    float area = Vector3.Cross(Vertices[b] - Vertices[a], Vertices[c] - Vertices[a]).magnitude * 0.5f;
                    float share = area / 3f;
                    vertexAreas[a] += share;
                    vertexAreas[b] += share;
                    vertexAreas[c] += share;

                    if (weightStart != null && area > 0f)
                    {
                        // 구간은 삼각형 중심으로 정한다. 정점으로 나누면 잘린 구간 경계에 걸친 이웃 조각의
                        // 정점 면적이 남아 구간이 통째로 사라진 것을 놓친다.
                        Vector3 centroid = (Vertices[a] + Vertices[b] + Vertices[c]) / 3f;
                        AccumulateBands(a, share, centroid, bones, bindPoses, axes, bonesPerVertex, boneWeights, weightStart, bandsByBone);
                        AccumulateBands(b, share, centroid, bones, bindPoses, axes, bonesPerVertex, boneWeights, weightStart, bandsByBone);
                        AccumulateBands(c, share, centroid, bones, bindPoses, axes, bonesPerVertex, boneWeights, weightStart, bandsByBone);
                    }
                }
            }

            int weightIndex = 0;
            for (int vertex = 0; vertex < vertexCount && vertex < bonesPerVertex.Length; vertex++)
            {
                int influenceCount = bonesPerVertex[vertex];
                float area = vertexAreas[vertex];

                for (int k = 0; k < influenceCount; k++, weightIndex++)
                {
                    if (area <= 0f)
                        continue;

                    BoneWeight1 influence = boneWeights[weightIndex];
                    if (influence.weight <= 0f ||
                        influence.boneIndex < 0 ||
                        influence.boneIndex >= bones.Length)
                    {
                        continue;
                    }

                    Transform bone = bones[influence.boneIndex];
                    if (bone == null)
                        continue;

                    weightByBone.TryGetValue(bone, out float total);
                    weightByBone[bone] = total + area * influence.weight;
                }
            }

            Vertices.Clear();
            Triangles.Clear();
        }

        private static int[] WeightStarts(NativeArray<byte> bonesPerVertex, int vertexCount)
        {
            var starts = new int[vertexCount];
            int index = 0;
            for (int vertex = 0; vertex < vertexCount && vertex < bonesPerVertex.Length; vertex++)
            {
                starts[vertex] = index;
                index += bonesPerVertex[vertex];
            }
            return starts;
        }

        /// <summary>정점 하나의 면적 몫을 그 정점에 영향을 주는 뼈들의 구간(삼각형 중심 기준)에 더한다.</summary>
        private static void AccumulateBands(
            int vertex, float share, Vector3 centroid,
            Transform[] bones, Matrix4x4[] bindPoses, Vector3[] axes,
            NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> boneWeights, int[] weightStart,
            Dictionary<Transform, float[]> bandsByBone)
        {
            if (vertex >= bonesPerVertex.Length)
                return;

            for (int k = 0; k < bonesPerVertex[vertex]; k++)
            {
                BoneWeight1 influence = boneWeights[weightStart[vertex] + k];
                if (influence.weight <= 0f || influence.boneIndex < 0 || influence.boneIndex >= bones.Length)
                    continue;

                Vector3 axis = axes[influence.boneIndex];
                Transform bone = bones[influence.boneIndex];
                if (axis == Vector3.zero || bone == null)
                    continue;

                // 뼈 원점에서 하위 본까지를 0~1로 보고 몇 번째 구간인지 구한다.
                Vector3 local = bindPoses[influence.boneIndex].MultiplyPoint3x4(centroid);
                float along = Vector3.Dot(local, axis) / axis.sqrMagnitude;
                int band = Mathf.Clamp(Mathf.FloorToInt(along * BandCount), 0, BandCount - 1);

                if (!bandsByBone.TryGetValue(bone, out float[] bands))
                    bandsByBone[bone] = bands = new float[BandCount];
                bands[band] += share * influence.weight;
            }
        }

        /// <summary>
        /// 각 뼈의 Bind Pose 공간에서 유일한 하위 본까지의 벡터. 하위 본이 없거나 여럿(손 등)이면 0.
        /// </summary>
        private static Vector3[] BoneAxes(Transform[] bones, Matrix4x4[] bindPoses)
        {
            var axes = new Vector3[bones.Length];
            if (bindPoses == null || bindPoses.Length != bones.Length)
                return axes;

            for (int i = 0; i < bones.Length; i++)
            {
                int child = -1;
                for (int j = 0; j < bones.Length; j++)
                {
                    if (bones[j] == null || bones[i] == null || bones[j].parent != bones[i])
                        continue;
                    if (child >= 0)
                    {
                        child = -2;
                        break;
                    }
                    child = j;
                }

                if (child < 0)
                    continue;

                Vector3 childOrigin = bindPoses[child].inverse.MultiplyPoint3x4(Vector3.zero);
                Vector3 axis = bindPoses[i].MultiplyPoint3x4(childOrigin);
                if (axis.sqrMagnitude > 1e-8f)
                    axes[i] = axis;
            }

            return axes;
        }
    }
}
