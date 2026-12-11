using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Capstone.CharacterDamage.Tests
{
    /// <summary>
    /// 뼈를 가로질러 잘린 경우(전완 중간 절단)에 그 너머가 떨어진 것으로 처리되는지 확인한다.
    /// 전완은 x 2~6 구간에 길이 1짜리 마디 4개, 각 마디는 위·아래 두 줄 사각형으로 이루어진다.
    /// </summary>
    public sealed class SeveredBoneTests
    {
        private GameObject root;
        private Transform hips;
        private Transform forearm;
        private Transform hand;
        private SkinnedMeshRenderer skin;
        private BodyDamageModel model;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Character");
            hips = CreateBone("Hips", root.transform, Vector3.zero);
            forearm = CreateBone("RightForeArm", hips, new Vector3(2f, 0f, 0f));
            hand = CreateBone("RightHand", forearm, new Vector3(4f, 0f, 0f));

            var skinObject = new GameObject("Surface");
            skinObject.transform.SetParent(root.transform, false);
            skin = skinObject.AddComponent<SkinnedMeshRenderer>();
            skin.bones = new[] { hips, forearm, hand };
            skin.sharedMesh = CreateArmMesh(_ => true);

            var map = root.AddComponent<BodyPartMap>();
            map.SetDefinitions(new[]
            {
                new BodyPartMap.PartDefinition { part = BodyPart.Torso, rootBone = hips },
                new BodyPartMap.PartDefinition { part = BodyPart.RightArm, rootBone = forearm },
                new BodyPartMap.PartDefinition { part = BodyPart.RightHand, rootBone = hand }
            });

            model = root.AddComponent<BodyDamageModel>();
            model.CaptureBaseline();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
        }

        [Test]
        public void CutAcrossForearm_DetachesForearmAndHand()
        {
            // 두 번째 마디의 위·아래 줄을 모두 잘라 팔꿈치 쪽과 끊는다. 팔 면적은 25%만 줄어든다.
            skin.sharedMesh = CreateArmMesh(quad => quad.segment != 1);
            model.Reevaluate();

            CollectionAssert.AreEquivalent(new[] { forearm, hand }, model.DetachedBones);
            Assert.AreEqual(BodyPartState.Destroyed, model.GetState(BodyPart.RightHand));
            Assert.AreEqual(BodyPartState.Destroyed, model.GetState(BodyPart.RightArm));
        }

        [Test]
        public void GougeOnOneSide_KeepsForearmAttached()
        {
            // 같은 마디라도 한쪽 면만 깎이면 아직 이어져 있다.
            skin.sharedMesh = CreateArmMesh(quad => !(quad.segment == 1 && quad.top));
            model.Reevaluate();

            CollectionAssert.IsEmpty(model.DetachedBones);
            Assert.AreEqual(BodyPartState.Intact, model.GetState(BodyPart.RightHand));
        }

        private static Transform CreateBone(string name, Transform parent, Vector3 worldPosition)
        {
            var bone = new GameObject(name).transform;
            bone.SetParent(parent, true);
            bone.position = worldPosition;
            return bone;
        }

        private static Mesh CreateArmMesh(System.Func<(int segment, bool top), bool> keep)
        {
            var vertices = new List<Vector3>();
            var weights = new List<BoneWeight>();
            var triangles = new List<int>();

            void AddQuad(int boneIndex, float x, float y, float width, float height)
            {
                int start = vertices.Count;
                vertices.Add(new Vector3(x, y, 0f));
                vertices.Add(new Vector3(x + width, y, 0f));
                vertices.Add(new Vector3(x + width, y + height, 0f));
                vertices.Add(new Vector3(x, y + height, 0f));
                for (int i = 0; i < 4; i++)
                    weights.Add(new BoneWeight { boneIndex0 = boneIndex, weight0 = 1f });
                triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }

            AddQuad(0, -1f, 0f, 1f, 1f);
            for (int segment = 0; segment < 4; segment++)
            {
                if (keep((segment, true))) AddQuad(1, 2f + segment, 0f, 1f, 0.5f);
                if (keep((segment, false))) AddQuad(1, 2f + segment, -0.5f, 1f, 0.5f);
            }
            AddQuad(2, 6f, -0.5f, 1f, 1f);

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = new[]
            {
                Matrix4x4.identity,
                Matrix4x4.Translate(new Vector3(-2f, 0f, 0f)),
                Matrix4x4.Translate(new Vector3(-6f, 0f, 0f))
            };
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }
    }
}
