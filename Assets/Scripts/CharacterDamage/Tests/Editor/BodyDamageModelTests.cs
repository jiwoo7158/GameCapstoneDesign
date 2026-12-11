using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Capstone.CharacterDamage.Tests
{
    public sealed class BodyDamageModelTests
    {
        private GameObject root;
        private Transform hips;
        private Transform rightArm;
        private Transform rightHand;
        private SkinnedMeshRenderer skin;
        private BodyPartMap map;
        private BodyDamageModel model;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Character");
            hips = CreateBone("mixamorig:Hips", root.transform);
            rightArm = CreateBone("mixamorig:RightArm", hips);
            rightHand = CreateBone("mixamorig:RightHand", rightArm);

            var skinObject = new GameObject("Surface");
            skinObject.transform.SetParent(root.transform, false);
            skin = skinObject.AddComponent<SkinnedMeshRenderer>();
            skin.bones = new[] { hips, rightArm, rightHand };
            skin.sharedMesh = CreateQuadsMesh(includeHips: true, includeArm: true, includeHand: true, addCutFace: false);

            map = root.AddComponent<BodyPartMap>();
            map.SetDefinitions(new[]
            {
                new BodyPartMap.PartDefinition { part = BodyPart.Torso, rootBone = hips },
                new BodyPartMap.PartDefinition { part = BodyPart.RightArm, rootBone = rightArm },
                new BodyPartMap.PartDefinition { part = BodyPart.RightHand, rootBone = rightHand }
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
        public void Map_ResolvesDescendantBoneToNearestRoot()
        {
            Assert.AreEqual(BodyPart.Torso, map.Resolve(hips));
            Assert.AreEqual(BodyPart.RightArm, map.Resolve(rightArm));
            Assert.AreEqual(BodyPart.RightHand, map.Resolve(rightHand));
            Assert.AreEqual(BodyPart.None, map.Resolve(root.transform));
        }

        [Test]
        public void Baseline_AllPartsIntact()
        {
            Assert.AreEqual(BodyPartState.Intact, model.GetState(BodyPart.RightArm));
            Assert.AreEqual(0f, model.GetLoss(BodyPart.RightArm), 1e-4f);
            Assert.IsTrue(model.Capabilities.CanUseRightArm);
        }

        [Test]
        public void RemovingHand_DestroysOnlyHand()
        {
            var changes = new List<(BodyPart, BodyPartState)>();
            model.PartStateChanged += (part, _, next) => changes.Add((part, next));

            skin.sharedMesh = CreateQuadsMesh(includeHips: true, includeArm: true, includeHand: false, addCutFace: false);
            model.Reevaluate();

            Assert.AreEqual(BodyPartState.Destroyed, model.GetState(BodyPart.RightHand));
            Assert.AreEqual(BodyPartState.Intact, model.GetState(BodyPart.RightArm));
            Assert.AreEqual(BodyPartState.Intact, model.GetState(BodyPart.Torso));
            Assert.IsFalse(model.Capabilities.CanUseRightHand);
            Assert.IsTrue(model.Capabilities.CanUseRightArm);
            CollectionAssert.Contains(changes, (BodyPart.RightHand, BodyPartState.Destroyed));
        }

        [Test]
        public void DestroyedArm_MakesHandUnusable()
        {
            model.SimulateLoss(BodyPart.RightArm, 1f);

            Assert.AreEqual(BodyPartState.Intact, model.GetState(BodyPart.RightHand));
            Assert.IsFalse(model.Capabilities.CanUseRightHand);
            Assert.IsTrue(model.Capabilities.CanAttack, "왼손이 남아 있으면 공격할 수 있다.");
        }

        [Test]
        public void BothHandsLost_CannotAttack()
        {
            model.SimulateLoss(BodyPart.RightHand, 1f);
            model.SimulateLoss(BodyPart.LeftHand, 1f);

            Assert.IsFalse(model.Capabilities.CanAttack);
            Assert.IsTrue(model.Capabilities.CanUseRightArm);
        }

        [Test]
        public void RemovingHand_MarksOnlyHandBoneDetached()
        {
            skin.sharedMesh = CreateQuadsMesh(includeHips: true, includeArm: true, includeHand: false, addCutFace: false);
            model.Reevaluate();

            CollectionAssert.AreEquivalent(new[] { rightHand }, model.DetachedBones);
        }

        [Test]
        public void RemovingArm_MarksArmAndHandDetached()
        {
            skin.sharedMesh = CreateQuadsMesh(includeHips: true, includeArm: false, includeHand: false, addCutFace: false);
            model.Reevaluate();

            CollectionAssert.AreEquivalent(new[] { rightArm, rightHand }, model.DetachedBones);
        }

        [Test]
        public void RemovingOnlyArm_TreatsRemainingHandAsDetached()
        {
            // 손 메시가 남아 있어도 팔이 사라지면 몸과 끊어진 조각이다.
            skin.sharedMesh = CreateQuadsMesh(includeHips: true, includeArm: false, includeHand: true, addCutFace: false);
            model.Reevaluate();

            CollectionAssert.AreEquivalent(new[] { rightArm, rightHand }, model.DetachedBones);
            Assert.AreEqual(1f, model.GetLoss(BodyPart.RightHand), 1e-3f);
            Assert.AreEqual(BodyPartState.Destroyed, model.GetState(BodyPart.RightHand));
        }

        [Test]
        public void RemovingOnlyHips_DoesNotMarkTorsoDetached()
        {
            skin.sharedMesh = CreateQuadsMesh(includeHips: false, includeArm: true, includeHand: true, addCutFace: false);
            model.Reevaluate();

            CollectionAssert.IsEmpty(model.DetachedBones);
        }

        [Test]
        public void Hider_CollapsesBoneAndDisablesHitbox()
        {
            var hitbox = rightHand.gameObject.AddComponent<BoxCollider>();
            var hider = root.AddComponent<DetachedBoneHider>();

            skin.sharedMesh = CreateQuadsMesh(includeHips: true, includeArm: true, includeHand: false, addCutFace: false);
            model.Reevaluate();
            hider.Apply();

            Assert.AreEqual(Vector3.zero, rightHand.localScale);
            Assert.IsFalse(hitbox.enabled);
            Assert.AreEqual(Vector3.one, rightArm.localScale);
        }

        [Test]
        public void CutFaceSubmesh_IsNotCountedAsSurface()
        {
            // 절단 단면이 팔 본에 큰 면적으로 붙어 있어도 손실률 계산에서 제외되어야 한다.
            skin.sharedMesh = CreateQuadsMesh(includeHips: true, includeArm: false, includeHand: false, addCutFace: true);
            model.Reevaluate();

            Assert.AreEqual(1f, model.GetLoss(BodyPart.RightArm), 1e-3f);
        }

        [Test]
        public void States_NeverGoBackDown()
        {
            model.SimulateLoss(BodyPart.RightArm, 1f);
            model.SimulateLoss(BodyPart.RightArm, 0f);

            Assert.AreEqual(BodyPartState.Destroyed, model.GetState(BodyPart.RightArm));
        }

        [Test]
        public void SimulatedHeadLoss_KillsOnce()
        {
            int deaths = 0;
            model.Died += () => deaths++;

            model.SimulateLoss(BodyPart.Head, 1f);
            model.SimulateLoss(BodyPart.Torso, 1f);

            Assert.AreEqual(1, deaths);
            Assert.IsTrue(model.Capabilities.IsDead);
            Assert.IsFalse(model.Capabilities.CanAttack);
        }

        [TestCase(BodyPartState.Intact, BodyPartState.Intact, LocomotionMode.Walk, 1f)]
        [TestCase(BodyPartState.Damaged, BodyPartState.Intact, LocomotionMode.Walk, BodyCapabilityRules.DamagedLegSpeed)]
        [TestCase(BodyPartState.Destroyed, BodyPartState.Intact, LocomotionMode.Limp, BodyCapabilityRules.LimpSpeed)]
        [TestCase(BodyPartState.Damaged, BodyPartState.Damaged, LocomotionMode.Limp, BodyCapabilityRules.LimpSpeed)]
        [TestCase(BodyPartState.Destroyed, BodyPartState.Destroyed, LocomotionMode.Crawl, BodyCapabilityRules.CrawlSpeed)]
        public void LegStates_SelectLocomotion(
            BodyPartState left, BodyPartState right, LocomotionMode expectedMode, float expectedSpeed)
        {
            var states = new BodyPartState[BodyParts.Count];
            states[(int)BodyPart.LeftLeg] = left;
            states[(int)BodyPart.RightLeg] = right;

            BodyCapabilities capabilities = BodyCapabilityRules.Evaluate(states);

            Assert.AreEqual(expectedMode, capabilities.Locomotion);
            Assert.AreEqual(expectedSpeed, capabilities.MoveSpeedMultiplier, 1e-4f);
        }

        [TestCase(BodyPartState.Destroyed, BodyPartState.Intact, LocomotionMode.Limp, BodyCapabilityRules.LimpSpeed)]
        [TestCase(BodyPartState.Destroyed, BodyPartState.Destroyed, LocomotionMode.Crawl, BodyCapabilityRules.CrawlSpeed)]
        [TestCase(BodyPartState.Damaged, BodyPartState.Intact, LocomotionMode.Walk, BodyCapabilityRules.DamagedLegSpeed)]
        public void FootStates_AffectLocomotionLikeLegs(
            BodyPartState left, BodyPartState right, LocomotionMode expectedMode, float expectedSpeed)
        {
            var states = new BodyPartState[BodyParts.Count];
            states[(int)BodyPart.LeftFoot] = left;
            states[(int)BodyPart.RightFoot] = right;

            BodyCapabilities capabilities = BodyCapabilityRules.Evaluate(states);

            Assert.AreEqual(expectedMode, capabilities.Locomotion);
            Assert.AreEqual(expectedSpeed, capabilities.MoveSpeedMultiplier, 1e-4f);
        }

        private static Transform CreateBone(string name, Transform parent)
        {
            var bone = new GameObject(name).transform;
            bone.SetParent(parent, false);
            return bone;
        }

        /// <summary>
        /// 사각형을 본 0(Hips, 면적 1), 1(RightArm, 면적 4), 2(RightHand, 면적 1)에 100% 가중치로 붙인다.
        /// addCutFace면 팔 본에 붙은 큰 사각형을 마지막 서브메시(절단 단면)로 추가한다.
        /// </summary>
        private static Mesh CreateQuadsMesh(bool includeHips, bool includeArm, bool includeHand, bool addCutFace)
        {
            var vertices = new List<Vector3>();
            var weights = new List<BoneWeight>();
            var surface = new List<int>();
            var cut = new List<int>();

            void AddQuad(List<int> target, int boneIndex, float x, float size)
            {
                int start = vertices.Count;
                vertices.Add(new Vector3(x, 0f, 0f));
                vertices.Add(new Vector3(x + size, 0f, 0f));
                vertices.Add(new Vector3(x + size, size, 0f));
                vertices.Add(new Vector3(x, size, 0f));
                for (int i = 0; i < 4; i++)
                    weights.Add(new BoneWeight { boneIndex0 = boneIndex, weight0 = 1f });
                target.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
            }

            if (includeHips) AddQuad(surface, 0, 0f, 1f);
            if (includeArm) AddQuad(surface, 1, 2f, 2f);
            if (includeHand) AddQuad(surface, 2, 5f, 1f);
            if (addCutFace) AddQuad(cut, 1, 6f, 3f);

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity, Matrix4x4.identity };
            mesh.subMeshCount = addCutFace ? 2 : 1;
            mesh.SetTriangles(surface, 0);
            if (addCutFace)
                mesh.SetTriangles(cut, 1);
            return mesh;
        }
    }
}
