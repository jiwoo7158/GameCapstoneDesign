#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Capstone.CharacterDamage.Tests
{
    /// <summary>
    /// Tools/Character Damage/Build Y Bot Humanoid Setup으로 생성한 프리팹이
    /// 부위 상태를 Animator 파라미터·레이어·상태로 올바르게 전달하는지 확인한다.
    /// </summary>
    public sealed class YBotDamageAnimatorTests
    {
        private const string PrefabPath = "Assets/Won/Characters/YBot_Humanoid/YBot_Damageable.prefab";
        private const string FracturePrefabPath = "Assets/Won/Characters/YBot_Humanoid/YBot_LocalFractureDamageable.prefab";
        // Y Bot 기준 잡는 손~팔 뼈 거리. 어깨가 넓은 아바타는 팔 표면(갑옷 등)이 뼈에서 멀어 그만큼 늘린다.
        private const float YBotHoldingDistance = 0.3f;
        private const float YBotShoulderWidth = 0.375f;
        // 내리막에서 발바닥이 바닥 아래로 들어가도 되는 한계 (Y Bot 기준, 체격에 비례)
        private const float YBotMaxSoleSink = 0.10f;
        private const float HangingElbowAngle = 150f;
        private const float HitReactionEnd = 3f; // 몸 전체를 덮는 피격 동작이 끝난 뒤에 자세를 잰다

        private GameObject character;
        private BodyDamageModel model;
        private Animator animator;
        private float measuredSpeedParameter;
        private float holdingDistance;
        private float standingAnkleHeight;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assume.That(prefab, Is.Not.Null, "Y Bot Humanoid 프리팹을 먼저 생성해야 합니다.");

            character = Object.Instantiate(prefab);
            model = character.GetComponent<BodyDamageModel>();
            animator = character.GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // 카메라 없는 테스트 씬에서도 본 위치를 갱신

            // 애니메이션이 돌기 전 기본 자세로 아바타 치수를 잰다.
            float shoulderWidth = Vector3.Distance(animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position,
                animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position);
            holdingDistance = YBotHoldingDistance * shoulderWidth / YBotShoulderWidth;
            standingAnkleHeight = animator.GetBoneTransform(HumanBodyBones.LeftFoot).position.y - character.transform.position.y;
            yield return null; // Start에서 기준값 측정
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(character);
            yield return null;
        }

        [Test]
        public void Prefab_IsHumanoidWithMeasuredParts()
        {
            Assert.IsTrue(animator.isHuman);
            Assert.IsTrue(model.HasBaseline);

            var map = character.GetComponent<BodyPartMap>();
            Assert.IsTrue(map.TryValidate(out string error), error);
            Assert.AreEqual(BodyPart.RightArm, map.Resolve(animator.GetBoneTransform(HumanBodyBones.RightUpperArm)));
            Assert.AreEqual(BodyPart.LeftLeg, map.Resolve(animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg)));
        }

        [UnityTest]
        public IEnumerator DestroyedRightArm_SetsParameterAndRaisesArmLayer()
        {
            int layer = animator.GetLayerIndex("RightArmLost");
            Assert.AreEqual(0f, animator.GetLayerWeight(layer), 1e-3f);

            model.SimulateLoss(BodyPart.RightArm, 1f);
            yield return new WaitForSeconds(0.5f);

            Assert.IsTrue(animator.GetBool("RightArmDestroyed"));
            Assert.IsFalse(animator.GetBool("LeftArmDestroyed"));
            Assert.AreEqual(1f, animator.GetLayerWeight(layer), 1e-3f);
            Assert.AreEqual(0f, animator.GetLayerWeight(animator.GetLayerIndex("LeftArmLost")), 1e-3f);
        }

        [Test]
        public void Map_SeparatesHandFromArm()
        {
            var map = character.GetComponent<BodyPartMap>();

            Assert.AreEqual(BodyPart.RightHand, map.Resolve(animator.GetBoneTransform(HumanBodyBones.RightHand)));
            Assert.AreEqual(BodyPart.RightHand, map.Resolve(animator.GetBoneTransform(HumanBodyBones.RightIndexDistal)));
            Assert.AreEqual(BodyPart.RightArm, map.Resolve(animator.GetBoneTransform(HumanBodyBones.RightLowerArm)));
        }

        [Test]
        public void Map_SeparatesFootFromLeg()
        {
            var map = character.GetComponent<BodyPartMap>();

            Assert.AreEqual(BodyPart.LeftFoot, map.Resolve(animator.GetBoneTransform(HumanBodyBones.LeftFoot)));
            Assert.AreEqual(BodyPart.LeftFoot, map.Resolve(animator.GetBoneTransform(HumanBodyBones.LeftToes)));
            Assert.AreEqual(BodyPart.LeftLeg, map.Resolve(animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg)));
        }

        [UnityTest]
        public IEnumerator DestroyedLeftFoot_LimpsWithoutDestroyingLeg()
        {
            model.SimulateLoss(BodyPart.LeftFoot, 1f);
            yield return new WaitForSeconds(0.5f);

            Assert.AreEqual(BodyPartState.Intact, model.GetState(BodyPart.LeftLeg));
            Assert.AreEqual((int)LocomotionMode.Limp, animator.GetInteger("LocomotionMode"));
        }

        [UnityTest]
        public IEnumerator DestroyedRightHand_DoesNotRaiseArmLayer()
        {
            model.SimulateLoss(BodyPart.RightHand, 1f);
            yield return new WaitForSeconds(0.5f);

            Assert.AreEqual(BodyPartState.Intact, model.GetState(BodyPart.RightArm));
            Assert.IsFalse(model.Capabilities.CanUseRightHand);
            Assert.AreEqual(0f, animator.GetLayerWeight(animator.GetLayerIndex("RightArmLost")), 1e-3f);
        }

        [UnityTest]
        public IEnumerator Locomotion_MovesAtDamagedSpeed()
        {
            var locomotion = character.GetComponent<BodyDamageLocomotion>();

            float healthy = 0f;
            yield return MeasureDistance(locomotion, result => healthy = result);
            Assert.Greater(healthy, 0.5f);
            Assert.Greater(measuredSpeedParameter, 0.9f);

            model.SimulateLoss(BodyPart.LeftLeg, 1f);
            float limping = 0f;
            yield return MeasureDistance(locomotion, result => limping = result);
            Assert.AreEqual(healthy * BodyCapabilityRules.LimpSpeed, limping, healthy * 0.2f);

            model.SimulateLoss(BodyPart.Head, 1f);
            yield return null;
            float dead = 0f;
            yield return MeasureDistance(locomotion, result => dead = result);
            Assert.AreEqual(0f, dead, 1e-3f);
            Assert.AreEqual(0f, measuredSpeedParameter, 1e-3f);
        }

        [UnityTest]
        public IEnumerator Locomotion_MovesFractureCharacterWithKinematicRigidbody()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FracturePrefabPath);
            Assume.That(prefab, Is.Not.Null);
            GameObject fractureCharacter = Object.Instantiate(prefab);
            try
            {
                yield return null;
                Vector3 start = fractureCharacter.transform.position;
                fractureCharacter.GetComponent<BodyDamageLocomotion>().SetMoveInput(Vector3.right);
                yield return new WaitForSeconds(0.5f);

                Assert.Greater(fractureCharacter.transform.position.x - start.x, 0.3f);
            }
            finally
            {
                Object.Destroy(fractureCharacter);
            }
        }

        [UnityTest]
        public IEnumerator DestroyedArm_HoldPoseStaysStillWhileStanding()
        {
            model.SimulateLoss(BodyPart.RightArm, 1f);
            yield return new WaitForSeconds(HitReactionEnd);

            Transform elbow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform holdingHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Vector3 elbowMin = Vector3.one * 99f, elbowMax = -elbowMin, handMin = elbowMin, handMax = -elbowMin;
            for (float t = 0f; t < 2f; t += Time.deltaTime)
            {
                yield return null;
                Vector3 e = character.transform.InverseTransformPoint(elbow.position);
                Vector3 h = character.transform.InverseTransformPoint(holdingHand.position);
                elbowMin = Vector3.Min(elbowMin, e); elbowMax = Vector3.Max(elbowMax, e);
                handMin = Vector3.Min(handMin, h); handMax = Vector3.Max(handMax, h);
            }

            // 정상 Idle의 숨쉬기 동작이 약 1.5cm이므로 그 수준이어야 한다(수정 전 팔꿈치 4.4cm).
            Assert.Less((elbowMax - elbowMin).magnitude, 0.025f, "서 있을 때 다친 팔이 걷는 박자로 흔들리면 안 된다.");
            Assert.Less((handMax - handMin).magnitude, 0.025f, "잡아 주는 손도 흔들리면 안 된다.");
        }

        [UnityTest]
        public IEnumerator DestroyedArmThenDeath_DropsArmPoseIntoRagdoll()
        {
            var ragdoll = character.GetComponent<BodyDamageRagdoll>();
            model.SimulateLoss(BodyPart.RightArm, 1f);
            yield return new WaitForSeconds(HitReactionEnd);
            model.SimulateLoss(BodyPart.Head, 1f);
            yield return new WaitForSeconds(0.5f);

            Assert.IsTrue(ragdoll.IsRagdoll);
            Assert.IsFalse(animator.enabled, "사망하면 Animator를 꺼서 잡는 자세를 포함한 모든 애니메이션이 멈춰야 한다.");
        }

        [UnityTest]
        public IEnumerator DestroyedArmThenCrawl_ReleasesArmPose()
        {
            model.SimulateLoss(BodyPart.RightArm, 1f);
            yield return new WaitForSeconds(HitReactionEnd);
            model.SimulateLoss(BodyPart.LeftLeg, 1f);
            model.SimulateLoss(BodyPart.RightLeg, 1f);
            yield return new WaitForSeconds(1f);

            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Crawl"));
            Assert.IsFalse(animator.GetCurrentAnimatorStateInfo(animator.GetLayerIndex("RightArmLost")).IsName("OneArmPose"),
                "기어갈 때는 팔로 바닥을 짚어야 하므로 잡는 자세를 풀어야 한다.");
        }

        [UnityTest]
        public IEnumerator RealFracture_KeepsSkinningAndAnimatesRemainingMesh()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FracturePrefabPath);
            Assume.That(prefab, Is.Not.Null);
            GameObject target = Object.Instantiate(prefab);
            try
            {
                var targetAnimator = target.GetComponent<Animator>();
                targetAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var targetModel = target.GetComponent<BodyDamageModel>();
                // 파괴 컨트롤러는 Assembly-CSharp에 있어 테스트 어셈블리에서 이름으로 찾아 호출한다.
                Component destruction = target.GetComponent("CharacterDestructionController");
                Assume.That(destruction, Is.Not.Null);
                // 파괴 쪽에 오버로드가 있으므로 기본 버전(위치, 법선, 방향, 반경, 깊이, 세기, 속도, 질량)을 고른다.
                var applyImpact = destruction.GetType().GetMethods()
                    .First(m => m.Name == "TryApplyLocalFractureImpact" && m.GetParameters().Length == 8);
                SkinnedMeshRenderer[] renderers = target.GetComponentsInChildren<SkinnedMeshRenderer>();
                int[] boneCounts = renderers.Select(r => r.bones.Length).ToArray();
                Mesh[] originals = renderers.Select(r => r.sharedMesh).ToArray();
                yield return null;

                // 손목을 바깥쪽에서 수평으로 맞힌다. 절단 결과가 매번 조금씩 달라 손이 떨어질 때까지 반복한다.
                var shots = new System.Text.StringBuilder();
                for (int shot = 0; shot < 6 && targetModel.GetState(BodyPart.RightHand) != BodyPartState.Destroyed; shot++)
                {
                    Vector3 wrist = Vector3.Lerp(
                        targetAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm).position,
                        targetAnimator.GetBoneTransform(HumanBodyBones.RightHand).position, 0.9f);
                    Vector3 outward = wrist - targetAnimator.GetBoneTransform(HumanBodyBones.Chest).position;
                    outward.y = 0f;
                    outward.Normalize();
                    // 투사체처럼 전완 히트박스 표면의 접촉점을 쓴다. 뼈 위치는 메시 안쪽이라 절단 범위가 달라진다.
                    var forearm = targetAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm).GetComponentInChildren<Collider>();
                    Vector3 contact = forearm != null && forearm.enabled ? forearm.ClosestPoint(wrist + outward) : wrist;
                    object applied = applyImpact.Invoke(destruction, new object[] { contact, outward, -outward, 0.14f, 0.14f, 1f, 0f, 1f });
                    yield return new WaitForSeconds(0.2f);
                    // 피격 동작으로 팔이 움직이는 동안 쏘면 파괴 쪽이 "충돌 지점을 메시에 대응시키지 못함"으로 절단을 거부한다
                    // (파괴 담당 코드의 동작). 이 테스트는 스키닝 유지를 보는 것이므로 피격 동작이 끝난 뒤 다음 발을 쏜다.
                    int hitLayer = targetAnimator.GetLayerIndex("HitReaction");
                    for (float wait = 0f; wait < 2f && !targetAnimator.GetCurrentAnimatorStateInfo(hitLayer).IsName("Empty"); wait += Time.deltaTime)
                        yield return null;
                    shots.Append($"{shot + 1}발 적용={applied} 손={targetModel.GetLoss(BodyPart.RightHand):P0} 팔={targetModel.GetLoss(BodyPart.RightArm):P0}; ");
                }

                // 손이 끝까지 잘리는지는 파괴 쪽 절단 결과에 달려 있다(12주차 머지 후 6발에 손 약 21%).
                // 이 테스트는 스키닝 유지를 확인하므로 손 파괴 여부는 경고로만 남긴다.
                Assert.Greater(targetModel.GetLoss(BodyPart.RightHand), 0f, "실제 절단으로 손 표면이 줄어야 한다. " + shots);
                // 손이 붙은 채로 기준(18%)을 넘어 Destroyed가 될 수 있으므로 숨김은 손 본이 떨어져 나간 경우만 본다.
                Transform handBone = targetAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                if (targetModel.IsDetached(handBone))
                    Assert.AreEqual(Vector3.zero, handBone.localScale);
                else if (targetModel.GetState(BodyPart.RightHand) != BodyPartState.Destroyed)
                    Debug.LogWarning("6발 안에 손이 Destroyed까지 잘리지 않음: " + shots);
                Assert.Less(targetModel.GetState(BodyPart.Torso), BodyPartState.Destroyed);

                // 충격 범위에 걸린 메시만 교체된다. 교체된 메시는 스키닝 정보를 그대로 가져야 한다.
                Assert.IsTrue(renderers.Where((r, i) => r.sharedMesh != originals[i]).Any(), "절단된 메시가 없다.");
                for (int i = 0; i < renderers.Length; i++)
                {
                    Mesh mesh = renderers[i].sharedMesh;
                    if (mesh == originals[i])
                        continue;
                    Assert.AreEqual(boneCounts[i], renderers[i].bones.Length, $"{renderers[i].name} 본 배열이 바뀌었다.");
                    Assert.AreEqual(boneCounts[i], mesh.bindposes.Length, $"{renderers[i].name} 바인드포즈 수가 본 수와 다르다.");
                    Assert.AreEqual(mesh.vertexCount, mesh.GetBonesPerVertex().Length, $"{renderers[i].name} 정점 가중치가 빠졌다.");
                }

                // 남은 메시가 스켈레톤을 따라 움직이는지: 걷는 동안 두 시점의 스키닝 결과가 달라야 한다.
                // Speed 파라미터는 이동 코드가 매 프레임 덮어쓰므로 이동 입력으로 걷게 한다.
                target.GetComponent<BodyDamageLocomotion>().SetMoveInput(Vector3.forward);
                SkinnedMeshRenderer surface = renderers.OrderByDescending(r => r.sharedMesh.vertexCount).First();
                var first = new Mesh();
                var second = new Mesh();
                yield return new WaitForSeconds(0.3f);
                surface.BakeMesh(first);
                yield return new WaitForSeconds(0.3f);
                surface.BakeMesh(second);
                float moved = first.vertices.Zip(second.vertices, Vector3.Distance).Max();
                Assert.Greater(moved, 0.02f, "절단 후 메시가 애니메이션을 따라가지 않는다.");
            }
            finally
            {
                Object.Destroy(target);
            }
        }

        [UnityTest]
        public IEnumerator DetachedShin_CrawlsWhenMovingAndStopsProneWhenStill()
        {
            var grounding = character.GetComponent<LegStumpGrounding>();
            var locomotion = character.GetComponent<BodyDamageLocomotion>();
            model.SimulateDetach(animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg));

            locomotion.SetMoveInput(Vector3.forward);
            yield return new WaitForSeconds(1f);
            Assert.AreEqual(LocomotionMode.Crawl, model.Capabilities.Locomotion);
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Crawl"), "정강이가 없으면 걷지 않고 기어간다.");
            Assert.AreEqual(0f, grounding.Drop, 1e-3f, "기어갈 때는 골반 보정을 하지 않는다.");
            Assert.AreEqual(2f * BodyScale.Of(animator) * BodyCapabilityRules.CrawlSpeed, locomotion.CurrentSpeed, 1e-3f);

            locomotion.SetMoveInput(Vector3.zero);
            yield return AssertStopsProne(grounding, "정강이가 없으면 멈춰도 일어서지 않고 엎드린 채 멈춘다.");
        }

        [UnityTest]
        public IEnumerator BothFeetDetached_CrawlsAndStopsProneWhenStill()
        {
            var grounding = character.GetComponent<LegStumpGrounding>();
            var locomotion = character.GetComponent<BodyDamageLocomotion>();
            // 실제 절단에서는 떨어진 발의 면적이 0이 되어 발이 Destroyed가 된다. Mock에서는 둘을 함께 넣는다.
            model.SimulateLoss(BodyPart.LeftFoot, 1f);
            model.SimulateLoss(BodyPart.RightFoot, 1f);
            model.SimulateDetach(animator.GetBoneTransform(HumanBodyBones.LeftFoot));
            model.SimulateDetach(animator.GetBoneTransform(HumanBodyBones.RightFoot));

            locomotion.SetMoveInput(Vector3.forward);
            yield return new WaitForSeconds(1f);
            Assert.AreEqual(LocomotionMode.Crawl, model.Capabilities.Locomotion, "양쪽 발이 없으면 기어간다.");
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Crawl"));
            Assert.AreEqual(0f, grounding.Drop, 1e-3f);

            locomotion.SetMoveInput(Vector3.zero);
            yield return AssertStopsProne(grounding, "양쪽 발이 없으면 멈춰도 엎드린 채 멈춘다.");
        }

        [UnityTest]
        public IEnumerator Crawling_KeepsHandsAndChestAboveGroundWithoutLiftingLegs()
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.position = character.transform.position;
            ground.transform.localScale = Vector3.one * 5f;
            var grounding = character.GetComponent<CrawlGrounding>();
            var locomotion = character.GetComponent<BodyDamageLocomotion>();
            try
            {
                model.SimulateLoss(BodyPart.LeftLeg, 1f);
                model.SimulateLoss(BodyPart.RightLeg, 1f);
                yield return new WaitForSeconds(HitReactionEnd);
                locomotion.SetMoveInput(Vector3.forward);

                grounding.enabled = false;
                var before = new float[4];
                yield return SampleLowest(before);
                grounding.enabled = true;
                var after = new float[4];
                yield return SampleLowest(after);

                float floor = character.transform.position.y;
                Assert.Less(before[0], floor - 0.05f, "보정 전에는 손이 바닥 아래로 들어간다(측정 전제).");
                Assert.GreaterOrEqual(after[0], floor + 0.02f, "손은 바닥 위에 짚어야 한다.");
                Assert.GreaterOrEqual(after[1], floor + 0.10f, "가슴이 바닥 아래로 파고들면 안 된다.");
                Assert.AreEqual(before[2], after[2], 0.03f, "다리 높이는 바뀌면 안 된다.");
                Assert.AreEqual(before[3], after[3], 0.03f, "골반 높이는 바뀌면 안 된다.");
            }
            finally
            {
                Object.Destroy(ground);
            }
        }

        // 다리가 긴 아바타처럼 골반이 기준보다 높이 뜨는 경우를 기준값을 낮춰 만든다.
        [UnityTest]
        public IEnumerator Crawling_LowersHighHipsWithoutSinkingKnees()
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.position = character.transform.position;
            ground.transform.localScale = Vector3.one * 5f;
            var grounding = character.GetComponent<CrawlGrounding>();
            const float lowHip = 0.14f;
            typeof(CrawlGrounding).GetField("hipHeight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(grounding, lowHip);
            float scale = BodyScale.Of(animator);
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform leftKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rightKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            try
            {
                model.SimulateLoss(BodyPart.LeftLeg, 1f);
                model.SimulateLoss(BodyPart.RightLeg, 1f);
                yield return new WaitForSeconds(HitReactionEnd);
                character.GetComponent<BodyDamageLocomotion>().SetMoveInput(Vector3.forward);
                yield return new WaitForSeconds(5f); // 골반 평균이 자리 잡을 때까지

                float floor = character.transform.position.y;
                float hipSum = 0f, lowestKnee = float.MaxValue;
                int frames = 0;
                for (float t = 0f; t < 2f; t += Time.deltaTime)
                {
                    yield return null;
                    hipSum += hips.position.y - floor;
                    lowestKnee = Mathf.Min(lowestKnee, leftKnee.position.y - floor, rightKnee.position.y - floor);
                    frames++;
                }
                Assert.Greater(grounding.HipDrop, 0.02f, "골반이 기준보다 높으면 내린다.");
                Assert.Less(hipSum / frames, (lowHip + 0.04f) * scale, "골반 평균 높이가 기준 가까이 내려와야 한다.");
                Assert.GreaterOrEqual(lowestKnee, 0.09f * scale - 0.01f, "골반을 내려도 무릎은 바닥 위에 있어야 한다.");
            }
            finally
            {
                Object.Destroy(ground);
            }
        }

        [UnityTest]
        public IEnumerator Walking_FollowsRampHeight()
        {
            GameObject[] scene = BuildRamp();
            var locomotion = character.GetComponent<BodyDamageLocomotion>();
            try
            {
                locomotion.SetMoveInput(Vector3.forward);
                yield return new WaitForSeconds(3f);
                locomotion.SetMoveInput(Vector3.zero);
                yield return new WaitForSeconds(0.3f);

                Vector3 root = character.transform.position;
                Assert.IsTrue(GroundProbe.TryGetHeight(character.transform, root, 0.5f, 2f, out float ground, out _));
                Assert.Greater(root.y, 0.8f, "경사로를 올라가야 한다.");
                Assert.AreEqual(ground, root.y, 0.05f, "루트는 경사면 높이를 따라가야 한다.");
            }
            finally
            {
                foreach (GameObject go in scene) Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator Walking_BodyStaysOverRoot()
        {
            // 걷기 클립의 앞으로 가는 이동이 자세에 섞이면 몸이 루트보다 최대 1.8m 앞서 갔다가 순간이동했다.
            var locomotion = character.GetComponent<BodyDamageLocomotion>();
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            locomotion.SetMoveInput(Vector3.forward);
            float farthest = 0f;
            for (float t = 0f; t < 3f; t += Time.deltaTime)
            {
                yield return null;
                Vector3 offset = hips.position - character.transform.position;
                offset.y = 0f;
                farthest = Mathf.Max(farthest, offset.magnitude);
            }

            Assert.Less(farthest, 0.15f, "걷는 동안 몸은 루트 위에 있어야 한다.");
        }

        [UnityTest]
        public IEnumerator WalkingUpAndDownRamp_KneesBendForwardAndFeetStayOnGround()
        {
            GameObject[] scene = BuildRamp();
            try
            {
                foreach (bool uphill in new[] { true, false })
                {
                    character.transform.SetPositionAndRotation(
                        uphill ? new Vector3(0f, 0.3f, 2f) : new Vector3(0f, 2f, 8.5f),
                        uphill ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f));
                    var locomotion = character.GetComponent<BodyDamageLocomotion>();
                    yield return new WaitForSeconds(0.5f);
                    locomotion.SetMoveInput(uphill ? Vector3.forward : Vector3.back);

                    var hip = new[] { animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg), animator.GetBoneTransform(HumanBodyBones.RightUpperLeg) };
                    var knee = new[] { animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg), animator.GetBoneTransform(HumanBodyBones.RightLowerLeg) };
                    var ankle = new[] { animator.GetBoneTransform(HumanBodyBones.LeftFoot), animator.GetBoneTransform(HumanBodyBones.RightFoot) };
                    float mostBackward = 0f, lowestAnkle = 9f;
                    for (float t = 0f; t < 2.5f; t += Time.deltaTime)
                    {
                        yield return null;
                        for (int i = 0; i < 2; i++)
                        {
                            // 고관절-발목 선에서 무릎이 몸 앞쪽(+)으로 나와 있는지
                            Vector3 h = hip[i].position, k = knee[i].position, a = ankle[i].position;
                            Vector3 line = a - h;
                            Vector3 onLine = h + line * Mathf.Clamp01(Vector3.Dot(k - h, line) / line.sqrMagnitude);
                            mostBackward = Mathf.Min(mostBackward, Vector3.Dot(k - onLine, character.transform.forward));
                            if (GroundProbe.TryGetHeight(character.transform, a, 0.5f, 1f, out float ground, out _))
                                lowestAnkle = Mathf.Min(lowestAnkle, a.y - ground);
                        }
                    }
                    locomotion.SetMoveInput(Vector3.zero);

                    string way = uphill ? "오르막" : "내리막";
                    // 수정 전: 무릎이 최대 27cm 뒤로 꺾이고 내리막에서 발목이 33cm 박힘. 걷기 클립 자체도 약 8cm 뒤로 나온다.
                    Assert.Greater(mostBackward, -0.06f, $"{way}에서 무릎이 뒤로 꺾이면 안 된다.");
                    // 발목 뼈 높이는 아바타마다 달라서, 서 있을 때 발목 높이를 빼 발바닥 기준으로 본다.
                    Assert.Greater(lowestAnkle - standingAnkleHeight, -YBotMaxSoleSink * BodyScale.Of(animator),
                        $"{way}에서 발이 바닥 아래로 깊이 들어가면 안 된다.");
                }
            }
            finally
            {
                foreach (GameObject go in scene) Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator StandingOnSideSlope_PlacesEachFootOnItsGround()
        {
            // 캐릭터 좌우로 25도 기운 바닥. 왼발과 오른발 아래 바닥 높이가 다르다.
            var slope = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slope.transform.rotation = Quaternion.Euler(0f, 0f, 25f);
            slope.transform.localScale = new Vector3(6f, 0.2f, 6f);
            slope.transform.position = character.transform.position - slope.transform.up * 0.1f;
            try
            {
                Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                float flatAnkle = 0.5f * (leftFoot.position.y + rightFoot.position.y) - character.transform.position.y;
                yield return new WaitForSeconds(1.5f);

                foreach (Transform foot in new[] { leftFoot, rightFoot })
                {
                    Assert.IsTrue(GroundProbe.TryGetHeight(character.transform, foot.position, 0.5f, 1f, out float ground, out _));
                    Assert.AreEqual(flatAnkle, foot.position.y - ground, 0.03f, $"{foot.name}는 그 자리 바닥 위에 평지와 같은 높이로 놓여야 한다.");
                }
            }
            finally
            {
                Object.Destroy(slope);
            }
        }

        [UnityTest]
        public IEnumerator CrawlingUpRamp_KeepsHandsAboveLocalGround()
        {
            GameObject[] scene = BuildRamp();
            var locomotion = character.GetComponent<BodyDamageLocomotion>();
            try
            {
                model.SimulateLoss(BodyPart.LeftLeg, 1f);
                model.SimulateLoss(BodyPart.RightLeg, 1f);
                yield return new WaitForSeconds(HitReactionEnd);
                character.transform.position = new Vector3(0f, 0.6f, 3.2f); // 경사로 중간
                locomotion.SetMoveInput(Vector3.forward);
                yield return new WaitForSeconds(0.5f);

                float lowestHand = float.MaxValue;
                float liftSum = 0f;
                int frames = 0;
                var crawl = character.GetComponent<CrawlGrounding>();
                for (float t = 0f; t < 3f; t += Time.deltaTime)
                {
                    yield return null;
                    liftSum += crawl.LiftAngle;
                    frames++;
                    foreach (HumanBodyBones bone in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                    {
                        Vector3 hand = animator.GetBoneTransform(bone).position;
                        if (GroundProbe.TryGetHeight(character.transform, hand, 0.6f, 1.2f, out float ground, out _))
                            lowestHand = Mathf.Min(lowestHand, hand.y - ground);
                    }
                }

                Assert.Greater(character.transform.position.y, 0.6f, "경사로를 기어 올라가야 한다.");
                Assert.GreaterOrEqual(lowestHand, 0.02f, "경사면에서도 손은 그 자리 바닥 위에 짚어야 한다.");
                // 평지에서도 몸을 끌어당기는 순간에는 잠깐 젖힌다(최대 약 30도). 경사에 몸을 맞추지 않으면 거의 내내 최대치(40도)였다.
                Assert.Less(liftSum / frames, 12f, "경사면에서도 척추는 대부분 거의 젖히지 않아야 한다.");
            }
            finally
            {
                foreach (GameObject go in scene) Object.Destroy(go);
            }
        }

        // 평지(y=0)와, z=1에서 시작해 앞으로 15도 올라가는 길이 10m 경사로.
        private static GameObject[] BuildRamp()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.localScale = Vector3.one * 5f;
            var ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ramp.transform.rotation = Quaternion.Euler(-15f, 0f, 0f);
            ramp.transform.localScale = new Vector3(3f, 0.2f, 10f);
            ramp.transform.position = new Vector3(0f, 0f, 1f) + ramp.transform.forward * 5f - ramp.transform.up * 0.1f;
            return new[] { floor, ramp };
        }

        // Crawl 클립 한 주기 동안 [손, 가슴, 발, 골반] 본의 가장 낮은 높이를 잰다.
        // 보정 전후를 같은 구간으로 비교하려고 주기 시작점에서 재기 시작한다.
        private IEnumerator SampleLowest(float[] lowest)
        {
            for (int i = 0; i < lowest.Length; i++)
                lowest[i] = float.MaxValue;
            float Cycle() => animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
            int startCycle = Mathf.FloorToInt(Cycle()) + 1;
            while (Cycle() < startCycle)
                yield return null;
            while (Cycle() < startCycle + 1)
            {
                yield return null; // 배치 모드에서는 WaitForEndOfFrame이 오지 않는다. 이 시점의 본은 직전 프레임 LateUpdate까지 반영된 최종 자세다.
                lowest[0] = Mathf.Min(lowest[0], Mathf.Min(Y(HumanBodyBones.LeftHand), Y(HumanBodyBones.RightHand)));
                lowest[1] = Mathf.Min(lowest[1], Y(HumanBodyBones.Chest));
                lowest[2] = Mathf.Min(lowest[2], Mathf.Min(Y(HumanBodyBones.LeftFoot), Y(HumanBodyBones.RightFoot)));
                lowest[3] = Mathf.Min(lowest[3], Y(HumanBodyBones.Hips));
            }

            float Y(HumanBodyBones bone) => animator.GetBoneTransform(bone).position.y;
        }

        // 입력이 없으면 Crawl 상태에 머물고 클립 재생도 멈춰야 한다(제자리에서 기는 동작 반복 없음).
        private IEnumerator AssertStopsProne(LegStumpGrounding grounding, string message)
        {
            yield return new WaitForSeconds(1f);
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Crawl"), message);
            float before = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
            yield return new WaitForSeconds(0.5f);
            Assert.AreEqual(before, animator.GetCurrentAnimatorStateInfo(0).normalizedTime, 1e-3f, "멈추면 기는 동작도 멈춰야 한다.");
            Assert.AreEqual(0f, grounding.Drop, 1e-3f, "엎드린 자세에는 골반 보정을 하지 않는다.");
        }

        [UnityTest]
        public IEnumerator DetachedFoot_LowersByAnkleHeightOnly()
        {
            var grounding = character.GetComponent<LegStumpGrounding>();
            Transform leftAnkle = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform leftKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            yield return null;
            float ground = character.transform.position.y;
            float ankle = leftAnkle.position.y - ground;
            float knee = leftKnee.position.y - ground;

            model.SimulateDetach(leftAnkle);
            yield return new WaitForSeconds(1f);

            Assert.Greater(grounding.Drop, 0f);
            Assert.Less(grounding.Drop, knee * 0.5f, "발만 잘리면 무릎까지 내려가면 안 된다.");
            Assert.AreEqual(ankle, grounding.Drop, 0.03f);
        }

        [UnityTest]
        public IEnumerator DetachedFootThenDeath_StopsLowering()
        {
            var grounding = character.GetComponent<LegStumpGrounding>();
            model.SimulateDetach(animator.GetBoneTransform(HumanBodyBones.LeftFoot));
            yield return new WaitForSeconds(1f);
            Assert.Greater(grounding.Drop, 0.05f);

            model.SimulateLoss(BodyPart.Head, 1f);
            yield return new WaitForSeconds(1f);
            Assert.AreEqual(0f, grounding.Drop, 1e-3f, "누운 동작에는 골반 보정을 하지 않는다.");
        }

        private IEnumerator MeasureDistance(BodyDamageLocomotion locomotion, System.Action<float> result)
        {
            locomotion.SetMoveInput(Vector3.forward);
            yield return null;
            Vector3 start = character.transform.position;
            yield return new WaitForSeconds(0.5f);
            result(Vector3.Distance(start, character.transform.position));
            measuredSpeedParameter = animator.GetFloat("Speed");
            locomotion.SetMoveInput(Vector3.zero);
            yield return null;
        }

        [UnityTest]
        public IEnumerator DestroyedRightArm_LeftHandHoldsRightArm()
        {
            model.SimulateLoss(BodyPart.RightArm, 1f);
            yield return new WaitForSeconds(HitReactionEnd);

            Assert.Less(HandToArmDistance(HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), holdingDistance);
            Assert.Greater(ElbowAngle(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand), HangingElbowAngle);
        }

        [UnityTest]
        public IEnumerator NotifyFracture_RecordsHitPartFromHitPoint()
        {
            yield return null;
            Vector3 head = animator.GetBoneTransform(HumanBodyBones.Head).position;
            Vector3 forearm = Vector3.Lerp(animator.GetBoneTransform(HumanBodyBones.LeftLowerArm).position,
                animator.GetBoneTransform(HumanBodyBones.LeftHand).position, 0.5f);
            Vector3 shin = Vector3.Lerp(animator.GetBoneTransform(HumanBodyBones.RightLowerLeg).position,
                animator.GetBoneTransform(HumanBodyBones.RightFoot).position, 0.5f);

            model.NotifyFracture(new BodyFractureInfo(head, Vector3.forward, 1f));
            Assert.AreEqual(BodyPart.Head, model.LastHitPart);
            Assert.AreEqual(Time.time, model.LastFractureTime, 1e-4f);
            model.NotifyFracture(new BodyFractureInfo(forearm, Vector3.forward, 1f));
            Assert.AreEqual(BodyPart.LeftArm, model.LastHitPart);
            model.NotifyFracture(new BodyFractureInfo(shin, Vector3.forward, 1f));
            Assert.AreEqual(BodyPart.RightLeg, model.LastHitPart);
        }

        [UnityTest]
        public IEnumerator HitFromSideOrFront_LeansUpperBodyWithHitDirectionAndRecovers()
        {
            // 반동은 척추를 돌리므로 회전축에서 먼 머리의 움직임으로 잰다.
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            yield return new WaitForSeconds(0.5f);

            foreach (Vector3 hitDirection in new[] { character.transform.right, character.transform.forward })
            {
                Vector3 rest = character.transform.InverseTransformPoint(head.position);
                Vector3 localDirection = character.transform.InverseTransformDirection(hitDirection);
                model.NotifyFracture(new BodyFractureInfo(chest.position, hitDirection, 15f));

                float pushed = 0f;
                for (float t = 0f; t < 0.3f; t += Time.deltaTime)
                {
                    yield return null;
                    Vector3 now = character.transform.InverseTransformPoint(head.position);
                    pushed = Mathf.Max(pushed, Vector3.Dot(now - rest, localDirection));
                }
                yield return new WaitForSeconds(0.8f);
                Vector3 after = character.transform.InverseTransformPoint(head.position);

                Assert.Greater(pushed, 0.05f, $"맞은 방향({localDirection})으로 상체가 밀려야 한다.");
                Assert.Less(Vector3.Dot(after - rest, localDirection), 0.02f, "반동 뒤에는 원래 자세로 돌아와야 한다.");
            }
        }

        // 실제 절단에서 손은 18~33%에서 더 잘리지 않으므로 손바닥을 맞히면 기준(18%)에 닿아야 한다.
        [UnityTest]
        public IEnumerator RealFracture_PalmHitsDestroyHand()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FracturePrefabPath);
            Assume.That(prefab, Is.Not.Null);
            GameObject target = Object.Instantiate(prefab);
            try
            {
                var targetAnimator = target.GetComponent<Animator>();
                targetAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var targetModel = target.GetComponent<BodyDamageModel>();
                Component destruction = target.GetComponent("CharacterDestructionController");
                Assume.That(destruction, Is.Not.Null);
                var applyImpact = destruction.GetType().GetMethods()
                    .First(m => m.Name == "TryApplyLocalFractureImpact" && m.GetParameters().Length == 8);
                yield return null;

                var shots = new System.Text.StringBuilder();
                for (int shot = 0; shot < 6 && targetModel.GetState(BodyPart.RightHand) != BodyPartState.Destroyed; shot++)
                {
                    Vector3 hand = targetAnimator.GetBoneTransform(HumanBodyBones.RightHand).position;
                    Transform finger = targetAnimator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                    Vector3 palm = finger != null ? Vector3.Lerp(hand, finger.position, 0.6f) : hand;
                    Vector3 direction = target.transform.forward;
                    applyImpact.Invoke(destruction, new object[] { palm + direction * 0.03f, direction, -direction, 0.14f, 0.14f, 1f, 0f, 1f });
                    yield return new WaitForSeconds(0.2f);
                    int hitLayer = targetAnimator.GetLayerIndex("HitReaction");
                    for (float wait = 0f; wait < 2f && !targetAnimator.GetCurrentAnimatorStateInfo(hitLayer).IsName("Empty"); wait += Time.deltaTime)
                        yield return null;
                    shots.Append($"{targetModel.GetLoss(BodyPart.RightHand):P0} ");
                }

                Assert.AreEqual(BodyPartState.Destroyed, targetModel.GetState(BodyPart.RightHand), "손바닥을 맞히면 손이 파괴되어야 한다. " + shots);
                Assert.Less(targetModel.GetState(BodyPart.RightArm), BodyPartState.Destroyed, "손만 맞혔으므로 팔은 파괴되면 안 된다.");
            }
            finally
            {
                Object.Destroy(target);
            }
        }

        [UnityTest]
        public IEnumerator NotifyFracture_WithRadiusButNoCut_FallsBackToNearestBone()
        {
            yield return null;
            Vector3 forearm = Vector3.Lerp(animator.GetBoneTransform(HumanBodyBones.LeftLowerArm).position,
                animator.GetBoneTransform(HumanBodyBones.LeftHand).position, 0.5f);
            // 반경 안에 손·팔·몸통이 모두 들어도 이번에 잘린 부위가 없으면 가장 가까운 뼈로 정한다.
            model.NotifyFracture(new BodyFractureInfo(forearm, Vector3.forward, 1f, 0.4f));
            Assert.AreEqual(BodyPart.LeftArm, model.LastHitPart);
            Assert.AreEqual(0.4f, model.LastFracture.Value.Radius, 1e-6f);
        }

        [UnityTest]
        public IEnumerator Profile_OverridesThresholds()
        {
            yield return null;
            model.SimulateLoss(BodyPart.RightArm, 0.2f);
            Assert.AreEqual(BodyPartState.Damaged, model.GetState(BodyPart.RightArm), "기본 기준(40%)에서는 20%가 Damaged");

            var profile = ScriptableObject.CreateInstance<BodyDamageProfile>();
            try
            {
                profile.Thresholds.First(t => t.part == BodyPart.RightArm).destroyedLoss = 0.15f;
                model.Profile = profile;
                Assert.AreEqual(BodyPartState.Destroyed, model.GetState(BodyPart.RightArm), "프로필 기준(15%)에서는 20%가 Destroyed");

                model.Profile = null;
                Assert.AreEqual(BodyPartState.Destroyed, model.GetState(BodyPart.RightArm), "파괴는 되돌릴 수 없으므로 프로필을 빼도 그대로다");
            }
            finally
            {
                Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator DeathFromHit_KnocksBodyAlongHitDirection()
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.position = character.transform.position;
            ground.transform.localScale = Vector3.one * 5f;
            try
            {
                var ragdoll = character.GetComponent<BodyDamageRagdoll>();
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                yield return new WaitForSeconds(0.3f);
                Vector3 start = hips.position;
                Vector3 hitDirection = character.transform.right;

                // 파괴 시스템이 머리를 맞혔다고 알리고, 그 타격으로 죽는다.
                model.NotifyFracture(new BodyFractureInfo(animator.GetBoneTransform(HumanBodyBones.Head).position, hitDirection, 15f));
                model.SimulateLoss(BodyPart.Head, 1f);
                yield return new WaitForSeconds(1.5f);

                Vector3 moved = Vector3.ProjectOnPlane(hips.position - start, Vector3.up);
                Assert.Greater(ragdoll.LastKnockback.magnitude, 0f, "맞고 죽으면 넉백을 줘야 한다.");
                Assert.Greater(Vector3.Dot(moved, hitDirection), 0.25f, "맞은 방향으로 밀리며 쓰러져야 한다.");
            }
            finally
            {
                Object.Destroy(ground);
            }
        }

        [UnityTest]
        public IEnumerator HitWhileStanding_MovesUpperBodyOnly()
        {
            int hitLayer = animator.GetLayerIndex("HitReaction");
            Transform[] knees = { animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg), animator.GetBoneTransform(HumanBodyBones.RightLowerLeg) };
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            yield return new WaitForSeconds(0.5f);

            // 피격 전 서 있을 때 무릎·머리 위치(루트 기준)
            Vector3[] restKnee = new Vector3[2];
            for (int i = 0; i < 2; i++) restKnee[i] = character.transform.InverseTransformPoint(knees[i].position);
            Vector3 restHead = character.transform.InverseTransformPoint(head.position);

            model.SimulateLoss(BodyPart.Head, 0.1f); // 머리 Damaged: 피격 동작 1회
            bool played = false;
            float kneeMove = 0f, headMove = 0f;
            for (float t = 0f; t < 1.5f; t += Time.deltaTime)
            {
                yield return null;
                played |= animator.GetCurrentAnimatorStateInfo(hitLayer).IsName("Hit");
                for (int i = 0; i < 2; i++)
                    kneeMove = Mathf.Max(kneeMove, Vector3.Distance(restKnee[i], character.transform.InverseTransformPoint(knees[i].position)));
                headMove = Mathf.Max(headMove, Vector3.Distance(restHead, character.transform.InverseTransformPoint(head.position)));
            }

            Assert.IsTrue(played, "피격 동작은 재생되어야 한다.");
            Assert.Greater(headMove, 0.05f, "상체는 맞는 반응을 보여야 한다.");
            Assert.Less(kneeMove, 0.04f, "피격 동작이 다리를 움직이면 안 된다.");
        }

        [UnityTest]
        public IEnumerator HitWhileCrawling_DoesNotRaiseBody()
        {
            int hitLayer = animator.GetLayerIndex("HitReaction");
            model.SimulateLoss(BodyPart.LeftLeg, 1f);
            model.SimulateLoss(BodyPart.RightLeg, 1f);
            yield return new WaitForSeconds(HitReactionEnd);
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Crawl"));

            model.SimulateLoss(BodyPart.Head, 0.1f);
            bool played = false;
            for (float t = 0f; t < 1.5f; t += Time.deltaTime)
            {
                yield return null;
                played |= animator.GetCurrentAnimatorStateInfo(hitLayer).IsName("Hit");
            }

            Assert.IsFalse(played, "엎드려 기어가는 중에는 서서 맞는 동작을 재생하지 않는다.");
        }

        [UnityTest]
        public IEnumerator DestroyedRightArm_HoldsRightAwayDespiteHitReaction()
        {
            // 수정 전에는 파괴 직후 약 2초 동안 피격 동작이 잡는 자세를 덮었다.
            model.SimulateLoss(BodyPart.RightArm, 1f);
            yield return new WaitForSeconds(0.6f);

            Assert.Less(HandToArmDistance(HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), holdingDistance,
                "피격 동작 중에도 잡는 자세가 보여야 한다.");
        }

        [UnityTest]
        public IEnumerator DestroyedLeftArm_RightHandHoldsLeftArm()
        {
            model.SimulateLoss(BodyPart.LeftArm, 1f);
            yield return new WaitForSeconds(HitReactionEnd);

            Assert.Less(HandToArmDistance(HumanBodyBones.RightHand, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), holdingDistance);
            Assert.Greater(ElbowAngle(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand), HangingElbowAngle);
        }

        [UnityTest]
        public IEnumerator DestroyedBothArms_TurnsHoldingPoseOff()
        {
            model.SimulateLoss(BodyPart.RightArm, 1f);
            model.SimulateLoss(BodyPart.LeftArm, 1f);
            yield return new WaitForSeconds(HitReactionEnd);

            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(animator.GetLayerIndex("LeftArmLost")).IsName("PoseReleased"));
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(animator.GetLayerIndex("RightArmLost")).IsName("PoseReleased"));
            Assert.Greater(HandToArmDistance(HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), holdingDistance);
            Assert.Greater(HandToArmDistance(HumanBodyBones.RightHand, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), holdingDistance);
        }

        private float HandToArmDistance(HumanBodyBones hand, HumanBodyBones upperArm, HumanBodyBones lowerArm)
        {
            Vector3 handPosition = animator.GetBoneTransform(hand).position;
            return Mathf.Min(
                Vector3.Distance(handPosition, animator.GetBoneTransform(upperArm).position),
                Vector3.Distance(handPosition, animator.GetBoneTransform(lowerArm).position));
        }

        private float ElbowAngle(HumanBodyBones upperArm, HumanBodyBones lowerArm, HumanBodyBones hand)
        {
            Vector3 elbow = animator.GetBoneTransform(lowerArm).position;
            return Vector3.Angle(animator.GetBoneTransform(upperArm).position - elbow, animator.GetBoneTransform(hand).position - elbow);
        }

        [UnityTest]
        public IEnumerator DestroyedLeg_MovesLocomotionToLimp()
        {
            model.SimulateLoss(BodyPart.LeftLeg, 1f);
            yield return new WaitForSeconds(0.5f);

            Assert.AreEqual((int)LocomotionMode.Limp, animator.GetInteger("LocomotionMode"));
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Limp"));
        }

        [UnityTest]
        public IEnumerator DestroyedHead_SwitchesToRagdoll()
        {
            var ragdoll = character.GetComponent<BodyDamageRagdoll>();
            Assert.IsFalse(ragdoll.IsRagdoll);
            Assert.AreEqual(11, ragdoll.Bodies.Count());
            Assert.IsTrue(ragdoll.Bodies.All(body => body.isKinematic), "살아 있는 동안은 애니메이션이 본을 움직인다.");

            model.SimulateLoss(BodyPart.Head, 1f);
            yield return new WaitForSeconds(0.5f);

            Assert.IsTrue(animator.GetBool("IsDead"));
            Assert.IsTrue(ragdoll.IsRagdoll);
            Assert.IsFalse(animator.enabled);
            Assert.IsTrue(ragdoll.Bodies.All(body => !body.isKinematic), "사망하면 모든 본이 물리로 움직인다.");
        }

        [UnityTest]
        public IEnumerator DeathWhileStanding_FallsWithoutRising()
        {
            yield return FallAfterDeath(rise => Assert.Less(rise, 0.05f, "서 있다가 죽어도 골반이 위로 솟으면 안 된다."),
                hipsAboveGround => Assert.Less(hipsAboveGround, 0.35f, "바닥까지 쓰러져야 한다."));
        }

        [UnityTest]
        public IEnumerator DeathWhileCrawling_DoesNotStandUp()
        {
            model.SimulateLoss(BodyPart.LeftLeg, 1f);
            model.SimulateLoss(BodyPart.RightLeg, 1f);
            yield return new WaitForSeconds(HitReactionEnd);
            Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(0).IsName("Crawl"));

            yield return FallAfterDeath(rise => Assert.Less(rise, 0.05f, "기어가다 죽으면 일어나지 않고 그대로 쓰러져야 한다."),
                hipsAboveGround => Assert.Less(hipsAboveGround, 0.35f));
        }

        [UnityTest]
        public IEnumerator HeadSeveredAtDeath_DoesNotHangBodyInAir()
        {
            // 머리가 떨어져 나가면서 죽으면 숨긴 머리 본이 공중에 고정되어 몸이 매달리면 안 된다.
            model.SimulateDetach(animator.GetBoneTransform(HumanBodyBones.Neck));
            yield return FallAfterDeath(rise => Assert.Less(rise, 0.05f),
                hipsAboveGround => Assert.Less(hipsAboveGround, 0.35f, "머리가 떨어져도 몸은 바닥까지 쓰러져야 한다."));
            Assert.IsNull(animator.GetBoneTransform(HumanBodyBones.Head).GetComponent<CharacterJoint>());
        }

        [UnityTest]
        public IEnumerator DetachedForearmThenDeath_LeavesForearmOutOfPhysics()
        {
            var ragdoll = character.GetComponent<BodyDamageRagdoll>();
            Transform forearm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform upperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            model.SimulateDetach(forearm);
            yield return null;

            model.SimulateLoss(BodyPart.Head, 1f);
            yield return new WaitForSeconds(1f);

            var forearmBody = forearm.GetComponent<Rigidbody>();
            Assert.IsTrue(forearmBody.isKinematic && !forearmBody.detectCollisions, "숨긴 본은 물리에서 빠져야 한다.");
            Assert.IsNull(forearm.GetComponent<CharacterJoint>(), "숨긴 본의 관절은 끊어야 한다.");
            Assert.IsFalse(upperArm.GetComponent<Rigidbody>().isKinematic, "남은 상완은 물리로 움직인다.");
            Assert.IsTrue(ragdoll.Bodies.All(body => IsFinite(body.position)));
        }

        [UnityTest]
        public IEnumerator FracturePrefab_RagdollReusesHitboxColliders()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FracturePrefabPath);
            Assume.That(prefab, Is.Not.Null);
            GameObject target = Object.Instantiate(prefab, new Vector3(5f, 0f, 0f), Quaternion.identity);
            try
            {
                yield return null;
                Collider[] hitboxes = target.GetComponentsInChildren<Collider>(true)
                    .Where(c => c.name.StartsWith("FractureCollider_")).ToArray();
                Assert.AreEqual(10, hitboxes.Length);

                var ragdoll = target.GetComponent<BodyDamageRagdoll>();
                Assert.IsNotNull(ragdoll);
                var bodies = ragdoll.Bodies.ToList();
                foreach (Collider hitbox in hitboxes)
                    Assert.Contains(hitbox.attachedRigidbody, bodies, $"{hitbox.name}는 래그돌 본에 붙어야 한다.");
            }
            finally
            {
                Object.Destroy(target);
            }
        }

        // 사망 직전 골반 높이에서 얼마나 솟았는지와, 3초 뒤 바닥 위 골반 높이를 넘겨준다.
        private IEnumerator FallAfterDeath(System.Action<float> checkRise, System.Action<float> checkRest)
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.position = character.transform.position;
            ground.transform.localScale = Vector3.one * 5f;
            try
            {
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                yield return new WaitForFixedUpdate();
                float before = hips.position.y;
                float highest = before;

                model.SimulateLoss(BodyPart.Head, 1f);
                for (float t = 0f; t < 3f; t += Time.deltaTime)
                {
                    highest = Mathf.Max(highest, hips.position.y);
                    yield return null;
                }

                checkRise(highest - before);
                checkRest(hips.position.y - ground.transform.position.y);
            }
            finally
            {
                Object.Destroy(ground);
            }
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
    }
}
#endif
