using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Capstone.CharacterDamage.Editor
{
    /// <summary>
    /// Y Bot을 Humanoid로 복사하고, 부위 손상용 Animator Controller와 테스트 프리팹을 생성한다.
    ///
    /// 원본(팀원 폴더의 Y Bot.fbx)은 수정하지 않는다. Controller는 매번 새로 생성되므로
    /// 직접 수정한 내용은 다시 빌드하면 사라진다. 클립을 추가한 뒤 "Rebuild"를 실행한다.
    ///
    /// 클립 규칙: Clips 폴더에 아래 이름의 FBX(또는 .anim)를 넣는다. 대소문자, 공백, '_', '-'는 무시한다.
    ///   Idle, Walk, Limp, Crawl, OneArmLeft, OneArmRight, HitReaction, Death
    /// OneArm 슬롯 이름은 남아서 다친 쪽을 잡는 팔이다. OneArmLeft는 오른팔 파괴 시 재생된다.
    /// </summary>
    public static class CharacterDamageSetup
    {
        public const string SourceModelPath = "Assets/Han/Prefabs/Y Bot.fbx";
        public const string RootFolder = "Assets/Won/Characters/YBot_Humanoid";
        public const string ModelPath = RootFolder + "/YBot_Humanoid.fbx";
        public const string ClipFolder = RootFolder + "/Clips";
        public const string MaskFolder = RootFolder + "/Masks";
        public const string ControllerPath = RootFolder + "/YBot_Damage.controller";
        public const string PrefabPath = RootFolder + "/YBot_Damageable.prefab";
        public const string FracturePrefabPath = RootFolder + "/YBot_LocalFractureDamageable.prefab";
        public const string ProfilePath = RootFolder + "/YBot_DamageProfile.asset";

        public const string SpeedParameter = "Speed";
        public const string LeftArmLayer = "LeftArmLost";
        public const string RightArmLayer = "RightArmLost";
        public const string HitLayer = "HitReaction";
        public const string PoseReleasedState = "PoseReleased";

        private const float TransitionDuration = 0.25f;

        private static readonly (string slot, bool loop)[] ClipSlots =
        {
            ("Idle", true),
            ("Walk", true),
            ("Limp", true),
            ("Crawl", true),
            ("OneArmLeft", true),
            ("OneArmRight", true),
            ("HitReaction", false),
            ("Death", false)
        };

        [MenuItem("Tools/Character Damage/Build Y Bot Humanoid Setup")]
        public static void BuildAll()
        {
            EnsureFolder(RootFolder);
            EnsureFolder(ClipFolder);
            EnsureFolder(MaskFolder);

            Avatar avatar = ImportHumanoidModel();
            AnimatorController controller = BuildController(avatar);
            BuildPrefab(controller, avatar);

            AssetDatabase.SaveAssets();
            Debug.Log($"[CharacterDamage] Y Bot Humanoid 설정 완료: {PrefabPath}");
        }

        [MenuItem("Tools/Character Damage/Rebuild Animator Controller")]
        public static void RebuildController()
        {
            Avatar avatar = LoadAvatar();
            if (avatar == null)
            {
                Debug.LogWarning("[CharacterDamage] Humanoid 모델이 없습니다. 먼저 Build Y Bot Humanoid Setup을 실행하세요.");
                return;
            }

            AnimatorController controller = BuildController(avatar);
            AssignControllerToPrefab(controller);
            AssetDatabase.SaveAssets();
        }

        /// <summary>배치 모드 진입점: unity run . -- -executeMethod Capstone.CharacterDamage.Editor.CharacterDamageSetup.BuildAllBatch</summary>
        public static void BuildAllBatch()
        {
            try
            {
                BuildAll();
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>배치 모드 진입점: unity run . -- -executeMethod Capstone.CharacterDamage.Editor.CharacterDamageSetup.RebuildControllerBatch</summary>
        public static void RebuildControllerBatch()
        {
            try
            {
                RebuildController();
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>배치 모드 진입점: Controller를 다시 만들고 두 프리팹의 손상 설정을 갱신한다.</summary>
        public static void RebuildAndUpgradeBatch()
        {
            try
            {
                RebuildController();
                UpgradeDamagePrefabs();
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        // ---- 1. Humanoid 모델 ----

        private static Avatar ImportHumanoidModel()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath) == null &&
                !AssetDatabase.CopyAsset(SourceModelPath, ModelPath))
            {
                throw new InvalidOperationException($"{SourceModelPath}를 {ModelPath}로 복사하지 못했습니다.");
            }

            var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.isReadable = true; // 손상 집계(SkinWeightCensus)와 런타임 절단에 필요
            importer.importAnimation = false;
            importer.SaveAndReimport();

            Avatar avatar = LoadAvatar();
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
                throw new InvalidOperationException("Y Bot의 Humanoid Avatar 생성에 실패했습니다. 본 매핑을 확인하세요.");

            return avatar;
        }

        private static Avatar LoadAvatar()
        {
            return AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault();
        }

        // ---- 2. 클립 ----

        private static Dictionary<string, AnimationClip> PrepareClips(Avatar avatar)
        {
            var clips = new Dictionary<string, AnimationClip>();

            foreach (string guid in AssetDatabase.FindAssets("", new[] { ClipFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string slot = MatchSlot(Path.GetFileNameWithoutExtension(path));
                if (slot == null || clips.ContainsKey(slot))
                    continue;

                bool loop = ClipSlots.First(entry => entry.slot == slot).loop;
                if (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                    ConfigureClipImporter(path, avatar, loop);

                AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                    .OfType<AnimationClip>()
                    .FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal) &&
                                         !c.name.EndsWith(MirrorSuffix, StringComparison.Ordinal));

                if (clip != null)
                    clips[slot] = clip;
            }

            MirrorMissingArmClip(clips, "OneArmLeft", "OneArmRight");
            MirrorMissingArmClip(clips, "OneArmRight", "OneArmLeft");

            string[] missing = ClipSlots.Select(entry => entry.slot).Where(slot => !clips.ContainsKey(slot)).ToArray();
            if (missing.Length > 0)
            {
                Debug.LogWarning(
                    $"[CharacterDamage] {ClipFolder}에 없는 클립: {string.Join(", ", missing)}. " +
                    "해당 상태는 동작 없이 생성됩니다.");
            }

            return clips;
        }

        private const string MirrorSuffix = "_Mirror";

        /// <summary>한쪽 팔 클립만 있으면 같은 FBX에 좌우 반전(Mirror) 클립을 추가해 반대쪽 슬롯에 쓴다.</summary>
        private static void MirrorMissingArmClip(Dictionary<string, AnimationClip> clips, string source, string target)
        {
            if (clips.ContainsKey(target) || !clips.TryGetValue(source, out AnimationClip sourceClip))
                return;

            string path = AssetDatabase.GetAssetPath(sourceClip);
            if (!(AssetImporter.GetAtPath(path) is ModelImporter importer))
                return;

            string mirrorName = sourceClip.name + MirrorSuffix;
            ModelImporterClipAnimation[] clipAnimations = importer.clipAnimations;
            if (clipAnimations.All(c => c.name != mirrorName))
            {
                ModelImporterClipAnimation original = clipAnimations.First(c => c.name == sourceClip.name);
                var mirrored = new ModelImporterClipAnimation
                {
                    name = mirrorName,
                    takeName = original.takeName,
                    firstFrame = original.firstFrame,
                    lastFrame = original.lastFrame,
                    loopTime = original.loopTime,
                    lockRootRotation = original.lockRootRotation,
                    lockRootHeightY = original.lockRootHeightY,
                    lockRootPositionXZ = original.lockRootPositionXZ,
                    mirror = true,
                };

                importer.clipAnimations = clipAnimations.Append(mirrored).ToArray();
                importer.SaveAndReimport();
            }

            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => c.name == mirrorName);

            if (clip != null)
                clips[target] = clip;
        }

        private static string MatchSlot(string fileName)
        {
            // 정확히 일치하는 이름을 우선하고, 없으면 슬롯 이름으로 시작하는 파일(OneArmLeftWalk 등)을 쓴다.
            string normalized = new string(fileName.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            foreach ((string slot, bool _) in ClipSlots)
            {
                if (normalized == slot.ToLowerInvariant())
                    return slot;
            }

            foreach ((string slot, bool _) in ClipSlots)
            {
                if (normalized.StartsWith(slot.ToLowerInvariant(), StringComparison.Ordinal))
                    return slot;
            }

            return null;
        }

        /// <summary>
        /// Mixamo 등에서 받은 클립 FBX를 Humanoid 클립으로 설정한다.
        /// 다른 캐릭터로 받은 클립은 Y Bot과 뼈 길이가 달라 Avatar 복사 시 Rig 불일치가 나므로,
        /// 클립마다 자체 Avatar를 만들고 Humanoid 리타게팅에 맡긴다.
        /// </summary>
        private static void ConfigureClipImporter(string path, Avatar avatar, bool loop)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.sourceAvatar = null;
            importer.importAnimation = true;

            ModelImporterClipAnimation[] clipAnimations = importer.clipAnimations.Length > 0
                ? importer.clipAnimations
                : importer.defaultClipAnimations;

            foreach (ModelImporterClipAnimation clipAnimation in clipAnimations)
            {
                clipAnimation.loopTime = loop;
                clipAnimation.lockRootRotation = true;
                clipAnimation.lockRootHeightY = true;
                // 앞으로 가는 이동은 BodyDamageLocomotion이 루트를 직접 옮긴다. 자세에 넣으면(Bake Into Pose)
                // 이동이 두 번 적용되어 몸이 루트보다 최대 1.8m 앞서 갔다가 한 주기마다 순간이동한다.
                // 루트 모션으로 빼 두고 Apply Root Motion을 끈 상태라 클립은 제자리 동작이 된다.
                clipAnimation.lockRootPositionXZ = false;
            }

            importer.clipAnimations = clipAnimations;
            importer.SaveAndReimport();
        }

        // ---- 3. Avatar Mask ----

        /// <summary>다친 팔은 늘어뜨리고 남은 팔이 잡으러 움직여야 하므로 양팔을 모두 덮는다.</summary>
        private static AvatarMask CreateBothArmsMask()
        {
            // Controller처럼 GUID가 바뀌지 않도록 기존 에셋이 있으면 내용만 고친다.
            string path = $"{MaskFolder}/BothArms.mask";
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
            bool isNew = mask == null;
            if (isNew)
                mask = new AvatarMask();

            for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++)
                mask.SetHumanoidBodyPartActive(part, false);

            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftHandIK, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightHandIK, true);

            if (isNew)
                AssetDatabase.CreateAsset(mask, path);
            else
                EditorUtility.SetDirty(mask);
            return mask;
        }

        /// <summary>
        /// 피격 동작은 상체(척추·머리·양팔)에만 덮는다. 다리와 골반은 걷기·절뚝임을 그대로 따른다.
        /// </summary>
        private static AvatarMask CreateUpperBodyMask()
        {
            string path = $"{MaskFolder}/UpperBody.mask";
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(path);
            bool isNew = mask == null;
            if (isNew)
                mask = new AvatarMask();

            for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++)
                mask.SetHumanoidBodyPartActive(part, false);

            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);

            if (isNew)
                AssetDatabase.CreateAsset(mask, path);
            else
                EditorUtility.SetDirty(mask);
            return mask;
        }

        // ---- 4. Animator Controller ----

        private static AnimatorController BuildController(Avatar avatar)
        {
            Dictionary<string, AnimationClip> clips = PrepareClips(avatar);
            AnimationClip Clip(string slot) => clips.TryGetValue(slot, out AnimationClip clip) ? clip : null;

            AnimatorController controller = LoadEmptyController();

            // BodyDamageAnimatorDriver가 쓰는 파라미터 + 이동 코드가 쓸 Speed
            controller.AddParameter(SpeedParameter, AnimatorControllerParameterType.Float);
            controller.AddParameter(BodyDamageAnimatorDriver.LocomotionModeParameter, AnimatorControllerParameterType.Int);
            controller.AddParameter(BodyDamageAnimatorDriver.MoveSpeedParameter, AnimatorControllerParameterType.Float);
            controller.AddParameter(BodyDamageAnimatorDriver.IsDeadParameter, AnimatorControllerParameterType.Bool);
            controller.AddParameter(BodyDamageAnimatorDriver.CanAttackParameter, AnimatorControllerParameterType.Bool);
            controller.AddParameter(BodyDamageAnimatorDriver.PartDamagedTrigger, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(BodyDamageAnimatorDriver.PartDestroyedTrigger, AnimatorControllerParameterType.Trigger);
            controller.AddParameter(BodyDamageAnimatorDriver.LastChangedPartParameter, AnimatorControllerParameterType.Int);
            foreach (BodyPart part in BodyParts.All)
                controller.AddParameter(part + BodyDamageAnimatorDriver.DestroyedSuffix, AnimatorControllerParameterType.Bool);

            BuildLocomotionLayer(controller, Clip);
            // 피격 레이어를 팔 레이어보다 먼저 둔다. 팔이 파괴되면 잡는 자세가 피격 동작 위에 덮여 바로 보인다.
            BuildHitLayer(controller, Clip("HitReaction"), CreateUpperBodyMask());
            AvatarMask armsMask = CreateBothArmsMask();
            BuildArmLayer(controller, LeftArmLayer, armsMask, Clip("OneArmRight"), BodyPart.RightArm);
            BuildArmLayer(controller, RightArmLayer, armsMask, Clip("OneArmLeft"), BodyPart.LeftArm);

            EditorUtility.SetDirty(controller);
            return controller;
        }

        /// <summary>
        /// 다른 프리팹이 GUID로 참조하므로 파일을 지우지 않고 내용만 비운다.
        /// </summary>
        private static AnimatorController LoadEmptyController()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
                return AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            controller.layers = Array.Empty<AnimatorControllerLayer>();
            controller.parameters = Array.Empty<AnimatorControllerParameter>();
            foreach (UnityEngine.Object subAsset in AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
            {
                if (subAsset != null && subAsset != controller)
                    UnityEngine.Object.DestroyImmediate(subAsset, true);
            }

            controller.AddLayer("Base Layer");
            return controller;
        }

        /// <summary>
        /// Base Layer: Normal(Idle↔Walk 블렌드) → Limp → Crawl, 어디서든 Dead.
        /// 부위 상태는 되돌아가지 않으므로 전환도 한 방향만 둔다.
        /// </summary>
        private static void BuildLocomotionLayer(AnimatorController controller, Func<string, AnimationClip> clip)
        {
            AnimatorControllerLayer[] layers = controller.layers;
            layers[0].name = "Locomotion";
            layers[0].iKPass = true; // LegStumpGrounding이 잘린 다리 쪽 골반을 낮추는 데 쓴다.
            controller.layers = layers;

            AnimatorStateMachine machine = controller.layers[0].stateMachine;

            AnimatorState normal = controller.CreateBlendTreeInController("Normal", out BlendTree tree, 0);
            // 다리가 조금 다쳐 느려지면 걸음도 함께 느려지게 한다. Limp와 Crawl은 클립 자체가 느리다.
            normal.speedParameterActive = true;
            normal.speedParameter = BodyDamageAnimatorDriver.MoveSpeedParameter;
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = SpeedParameter;
            tree.useAutomaticThresholds = false;
            if (clip("Idle") != null) tree.AddChild(clip("Idle"), 0f);
            if (clip("Walk") != null) tree.AddChild(clip("Walk"), 1f);

            AnimatorState limp = machine.AddState("Limp", new Vector3(300f, 160f));
            limp.motion = clip("Limp");
            AnimatorState crawl = machine.AddState("Crawl", new Vector3(560f, 160f));
            crawl.motion = clip("Crawl");
            // 다리로 설 수 없으면 움직일 때만 기고, 멈추면 엎드린 자세 그대로 멈춘다.
            crawl.speedParameterActive = true;
            crawl.speedParameter = SpeedParameter;
            AnimatorState dead = machine.AddState("Dead", new Vector3(300f, 320f));
            dead.motion = clip("Death");

            machine.defaultState = normal;

            AddModeTransition(normal, limp, LocomotionMode.Limp);
            AddModeTransition(normal, crawl, LocomotionMode.Crawl);
            AddModeTransition(limp, crawl, LocomotionMode.Crawl);

            AnimatorStateTransition toDead = machine.AddAnyStateTransition(dead);
            toDead.AddCondition(AnimatorConditionMode.If, 0f, BodyDamageAnimatorDriver.IsDeadParameter);
            toDead.canTransitionToSelf = false;
            toDead.hasExitTime = false;
            toDead.duration = TransitionDuration;
        }

        private static void AddModeTransition(AnimatorState from, AnimatorState to, LocomotionMode mode)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.AddCondition(AnimatorConditionMode.Equals, (int)mode, BodyDamageAnimatorDriver.LocomotionModeParameter);
            transition.hasExitTime = false;
            transition.duration = TransitionDuration;
        }

        /// <summary>
        /// 팔 레이어: 기본 가중치 0. BodyDamageAnimatorDriver의 Layer Rule이 팔 파괴 시 1로 올린다.
        /// 잡아 줄 holdingArm까지 파괴되거나, 사망하거나, 팔로 바닥을 짚어야 하는 Crawl이 되면
        /// 잡는 자세를 끄고 Locomotion을 따른다.
        /// </summary>
        private static void BuildArmLayer(AnimatorController controller, string layerName, AvatarMask mask, AnimationClip clip, BodyPart holdingArm)
        {
            controller.AddLayer(layerName);
            AnimatorControllerLayer[] layers = controller.layers;
            int index = layers.Length - 1;
            layers[index].avatarMask = mask;
            layers[index].defaultWeight = 0f;
            layers[index].blendingMode = AnimatorLayerBlendingMode.Override;
            controller.layers = layers;

            AnimatorStateMachine machine = controller.layers[index].stateMachine;
            AnimatorState pose = machine.AddState("OneArmPose");
            pose.motion = clip;
            // 잡는 자세 클립은 걷기 동작이라, 서 있을 때도 재생하면 팔이 걷는 박자로 계속 흔들린다.
            // 이동 입력에 재생 속도를 묶어 멈추면 한 자세로 고정한다.
            pose.speedParameterActive = true;
            pose.speedParameter = SpeedParameter;
            machine.defaultState = pose;

            AnimatorState released = machine.AddState(PoseReleasedState, new Vector3(300f, 120f));
            AddReleaseTransition(pose, released).AddCondition(
                AnimatorConditionMode.If, 0f, holdingArm + BodyDamageAnimatorDriver.DestroyedSuffix);
            AddReleaseTransition(pose, released).AddCondition(
                AnimatorConditionMode.If, 0f, BodyDamageAnimatorDriver.IsDeadParameter);
            AddReleaseTransition(pose, released).AddCondition(
                AnimatorConditionMode.Equals, (int)LocomotionMode.Crawl, BodyDamageAnimatorDriver.LocomotionModeParameter);
        }

        private static AnimatorStateTransition AddReleaseTransition(AnimatorState from, AnimatorState to)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.duration = TransitionDuration;
            return transition;
        }

        /// <summary>
        /// 피격 레이어: 평소에는 동작 없는 Empty, 부위 상태가 바뀌면 HitReaction을 한 번 재생한다.
        /// 상체 마스크라 다리는 걷기를 그대로 따르고, 엎드려 기어가는 중에는 서서 맞는 동작이 어울리지 않으므로 재생하지 않는다.
        /// </summary>
        private static void BuildHitLayer(AnimatorController controller, AnimationClip clip, AvatarMask mask)
        {
            controller.AddLayer(HitLayer);
            AnimatorControllerLayer[] layers = controller.layers;
            int index = layers.Length - 1;
            layers[index].defaultWeight = 1f;
            layers[index].avatarMask = mask;
            controller.layers = layers;

            AnimatorStateMachine machine = controller.layers[index].stateMachine;
            AnimatorState empty = machine.AddState("Empty");
            AnimatorState hit = machine.AddState("Hit", new Vector3(300f, 120f));
            hit.motion = clip;
            machine.defaultState = empty;

            foreach (string trigger in new[]
                     {
                         BodyDamageAnimatorDriver.PartDamagedTrigger,
                         BodyDamageAnimatorDriver.PartDestroyedTrigger
                     })
            {
                AnimatorStateTransition toHit = machine.AddAnyStateTransition(hit);
                toHit.AddCondition(AnimatorConditionMode.If, 0f, trigger);
                toHit.AddCondition(AnimatorConditionMode.IfNot, 0f, BodyDamageAnimatorDriver.IsDeadParameter);
                toHit.AddCondition(AnimatorConditionMode.NotEqual, (int)LocomotionMode.Crawl, BodyDamageAnimatorDriver.LocomotionModeParameter);
                toHit.canTransitionToSelf = true;
                toHit.hasExitTime = false;
                toHit.duration = 0.1f;
            }

            AnimatorStateTransition back = hit.AddTransition(empty);
            back.hasExitTime = true;
            back.exitTime = 0.9f;
            back.duration = 0.15f;
        }

        // ---- 5. 프리팹 ----

        private static void BuildPrefab(AnimatorController controller, Avatar avatar)
        {
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
            try
            {
                instance.name = Path.GetFileNameWithoutExtension(PrefabPath);

                Animator animator = instance.GetComponent<Animator>();
                if (animator == null)
                    animator = instance.AddComponent<Animator>();
                animator.avatar = avatar;
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;

                var map = instance.AddComponent<BodyPartMap>();
                if (!map.AssignFromHumanoid(animator))
                    throw new InvalidOperationException("Humanoid Avatar로 부위를 지정하지 못했습니다.");

                var model = instance.AddComponent<BodyDamageModel>();
                model.Profile = LoadOrCreateProfile();
                var driver = instance.AddComponent<BodyDamageAnimatorDriver>();
                ConfigureDriver(driver, model, animator);
                instance.AddComponent<DetachedBoneHider>();
                instance.AddComponent<BodyDamageLocomotion>();
                instance.AddComponent<LegStumpGrounding>();
                instance.AddComponent<CrawlGrounding>();
                instance.AddComponent<HitRecoil>();
                instance.AddComponent<BodyDamageRagdoll>();

                PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void ConfigureDriver(BodyDamageAnimatorDriver driver, BodyDamageModel model, Animator animator)
        {
            var serialized = new SerializedObject(driver);
            serialized.FindProperty("model").objectReferenceValue = model;
            serialized.FindProperty("animator").objectReferenceValue = animator;

            SerializedProperty rules = serialized.FindProperty("layerRules");
            rules.arraySize = 2;
            SetLayerRule(rules.GetArrayElementAtIndex(0), LeftArmLayer, BodyPart.LeftArm);
            SetLayerRule(rules.GetArrayElementAtIndex(1), RightArmLayer, BodyPart.RightArm);

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetLayerRule(SerializedProperty rule, string layerName, BodyPart part)
        {
            rule.FindPropertyRelative("layerName").stringValue = layerName;
            rule.FindPropertyRelative("part").intValue = (int)part;
            rule.FindPropertyRelative("minimumState").intValue = (int)BodyPartState.Destroyed;
            rule.FindPropertyRelative("targetWeight").floatValue = 1f;
            rule.FindPropertyRelative("blendDuration").floatValue = 0.25f;
        }

        /// <summary>
        /// 이미 만들어진 프리팹에 손 부위, 임계값, 숨김, 이동, 잘린 다리 보정 컴포넌트를 반영한다.
        /// 통합 프리팹은 파괴 설정이 들어 있어 다시 생성하지 않고 이 값들만 고친다.
        /// </summary>
        [MenuItem("Tools/Character Damage/Upgrade Damage Prefabs")]
        public static void UpgradeDamagePrefabs()
        {
            foreach (string path in new[] { PrefabPath, FracturePrefabPath })
            {
                GameObject prefab = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    prefab.GetComponent<BodyPartMap>().AssignFromHumanoid(prefab.GetComponent<Animator>());
                    var model = prefab.GetComponent<BodyDamageModel>();
                    model.ResetThresholds();
                    model.Profile = LoadOrCreateProfile();

                    if (prefab.GetComponent<DetachedBoneHider>() == null)
                        prefab.AddComponent<DetachedBoneHider>();
                    if (prefab.GetComponent<BodyDamageLocomotion>() == null)
                        prefab.AddComponent<BodyDamageLocomotion>();
                    if (prefab.GetComponent<LegStumpGrounding>() == null)
                        prefab.AddComponent<LegStumpGrounding>();
                    if (prefab.GetComponent<CrawlGrounding>() == null)
                        prefab.AddComponent<CrawlGrounding>();
                    if (prefab.GetComponent<HitRecoil>() == null)
                        prefab.AddComponent<HitRecoil>();
                    if (prefab.GetComponent<BodyDamageRagdoll>() == null)
                        prefab.AddComponent<BodyDamageRagdoll>();

                    PrefabUtility.SaveAsPrefabAsset(prefab, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(prefab);
                }
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>Y Bot 판정 기준 에셋을 불러오고, 없으면 기본값(Y Bot 실측)으로 만든다.</summary>
        private static BodyDamageProfile LoadOrCreateProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<BodyDamageProfile>(ProfilePath);
            if (profile != null)
                return profile;
            profile = ScriptableObject.CreateInstance<BodyDamageProfile>();
            AssetDatabase.CreateAsset(profile, ProfilePath);
            return profile;
        }

        private static void AssignControllerToPrefab(AnimatorController controller)
        {
            GameObject prefab = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                Animator animator = prefab.GetComponent<Animator>();
                if (animator != null)
                    animator.runtimeAnimatorController = controller;
                PrefabUtility.SaveAsPrefabAsset(prefab, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefab);
            }
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}
