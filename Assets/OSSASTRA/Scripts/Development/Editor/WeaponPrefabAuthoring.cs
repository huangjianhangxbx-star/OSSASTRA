/*
 * 脚本：WeaponPrefabAuthoring
 * 功能：从正式导出建立链匕首预制体与装备表现配置，并按实际骨骼、片段和源事件接入芙蕾。
 * 边界：仅编辑明确路径的外置武器、Rig 和回拉引用；探查先验及撤销保留作者调整，真实战斗由原运行入口处理。
 */
using System;
using System.Linq;
using Ossastra.Characters;
using Spine;
using Spine.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using AnimationClip = Ossastra.CharacterAnimation.CharacterAnimationClip;
using AnimationMap = Ossastra.CharacterAnimation.AnimationPlanMappingSO;
using AnimationPlan = Ossastra.CharacterAnimation.CharacterAnimationPlan;
using Calibration = Ossastra.CharacterAnimation.AnimationCalibrationSO;
using EventBinding = Ossastra.CharacterAnimation.AnimationCalibrationBinding;
using EventConfig = Ossastra.CharacterAnimation.AnimationClipEventConfiguration;
using EventMeaning = Ossastra.CharacterAnimation.AnimationEventMeaning;
using Logic = Ossastra.CharacterAnimation.EAnimationLogicState;
using Object = UnityEngine.Object;

namespace Ossastra.Development.Editor
{
    public static class WeaponPrefabAuthoring
    {
        private const string WeaponFolder = "Assets/OSSASTRA/RealGameResource/武器/链匕首/";
        private const string CharacterFolder = "Assets/OSSASTRA/RealGameResource/角色/主角/Freycia/";
        private const string WeaponPath = WeaponFolder + "FreyciaChainDagger.prefab";
        private const string PresentationPath = WeaponFolder + "FreyciaChainDagger_Presentation.asset";
        private const string MemberSlot = "CZ/侧正面_Weapon";
        private const string MemberAttachment = "短剑";
        private const string GripSocket = "weapon.chain.grip";
        private const string SourceSocket = "weapon.chain.source";
        private const string OriginalTip = "命中点";
        private const string GripBone = "root";
        private const string PullClip = "匕首/ATK3-命中回拉";
        private const string PullEffort = "Hit";
        private const string PullReady = "动作结束可覆盖";
        private const string DaggerTexturePath = WeaponFolder + "skeleton.png";
        private const string ChainTexturePath = WeaponFolder + "FreyciaChain_DarkOutline.png";

        public static string BuildAndBind()
        {
            RequireEditMode();
            var rig = Load<CharacterRigProfileSO>(CharacterFolder + "FreyciaShadow_Rig.asset");
            var equipment = Load<EquipmentDefinitionSO>(CharacterFolder + "FreyciaShadow_MainHand.asset");
            var existing = AssetDatabase.LoadAssetAtPath<EquipmentSpinePresentationSO>(PresentationPath);
            Require(equipment.spinePresentation == null || equipment.spinePresentation == existing,
                "当前正式主手已引用另一份表现配置，保留作者改动。");

            var bodyData = rig.model == null ? null : rig.model.GetSkeletonData(false);
            var weaponSlot = bodyData?.FindSlot(MemberSlot);
            Require(weaponSlot != null && bodyData.DefaultSkin?.GetAttachment(weaponSlot.Index, MemberAttachment) != null,
                "芙蕾模型缺少可确认的短剑附件。");
            string bodySocketBone = weaponSlot.BoneData.Name;
            Require(bodySocketBone == "侧正面-武器挂点" || bodySocketBone == "侧正面-武器2",
                "当前武器附件使用未登记的新骨骼：" + bodySocketBone);

            var grip = FindSocket(rig, GripSocket, bodySocketBone);
            var outlet = FindSocket(rig, SourceSocket, bodySocketBone);
            bool writeRig = grip == null || outlet == null;
            bool writeEquipment = equipment.spinePresentation == null;
            if (writeRig) EnsureEditable(rig);
            if (writeEquipment) EnsureEditable(equipment);

            var prefab = GetOrCreateWeapon();
            var profile = existing ?? CreatePresentation(prefab);
            Require(profile.weaponPrefab == prefab, "已有表现配置引用了另一份武器 Prefab，保留作者改动。");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("接入芙蕾外置链匕首");
            try
            {
                if (writeRig)
                {
                    Undo.RecordObject(rig, "配置链匕首角色挂点");
                    rig.sockets = (rig.sockets ?? Array.Empty<RigSocketBinding>())
                        .Concat(new[] { grip == null ? AddSocket(GripSocket, bodySocketBone) : null,
                            outlet == null ? AddSocket(SourceSocket, bodySocketBone) : null })
                        .Where(socket => socket != null).ToArray();
                    rig.contentVersion++;
                    EditorUtility.SetDirty(rig);
                }
                profile.ValidateForBody(bodyData, rig);
                rig.Resolve(SourceSocket, bodyData);
                if (writeEquipment)
                {
                    Undo.RecordObject(equipment, "引用外置链匕首");
                    equipment.spinePresentation = profile;
                    EditorUtility.SetDirty(equipment);
                }
                if (writeRig) AssetDatabase.SaveAssetIfDirty(rig);
                if (writeEquipment) AssetDatabase.SaveAssetIfDirty(equipment);
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            return Describe();
        }

        public static string BindPullPhase(string clipName = PullClip, string effortEvent = PullEffort, string readyEvent = PullReady)
        {
            RequireEditMode();
            var mapping = Load<AnimationMap>(CharacterFolder + "FreyciaShadow_Animation.asset");
            var action = Load<ActionDefinitionSO>(CharacterFolder + "FreyciaShadow_Basic3.asset");
            Require(action.executor is ChainDaggerExecutorSO, "第三段实际招式没法解析为链匕首专用行为。");
            var executor = new SerializedObject(action.executor);
            var phase = executor.FindProperty("pullAnimation");
            var effort = executor.FindProperty("pullEffortEvent");
            var ready = executor.FindProperty("pullReadyEvent");
            Require(phase != null && effort != null && ready != null, "第三段专用行为缺少回拉阶段配置。");
            Require(phase.intValue == (int)Logic.None || phase.intValue == (int)Logic.Attack_Mechanism,
                "第三段已使用其他回拉阶段映射，保留作者设置。");
            var animation = mapping.skeletonDataAsset?.GetSkeletonData(false)?.FindAnimation(clipName);
            Require(animation != null && animation.Duration > 0f, "当前芙蕾导出不包含回拉片段：" + clipName);
            var effortBinding = ResolveBinding(animation, effortEvent, EventMeaning.Presentation);
            var readyBinding = ResolveBinding(animation, readyEvent, EventMeaning.Finish);

            var rows = mapping.plansMelee.Where(entry => entry != null && entry.logicID == Logic.Attack_Mechanism).ToArray();
            Require(rows.Length <= 1, "回拉映射有多个来源，请先确认实际使用的片段。");
            if (rows.Length == 1)
            {
                var clip = rows[0].plan?.clips.SingleOrDefault(item => item != null && item.track == 0);
                Require(clip != null && clip.animaName == clipName && !clip.loop && clip.eventResponses != null &&
                    clip.eventResponses.responses.Any(item => item != null && item.eventName == effortEvent) &&
                    clip.eventResponses.responses.Any(item => item != null && item.eventName == readyEvent),
                    "当前回拉映射已有作者设置，请在实际 Mapping 中核对。");
            }
            bool changeExecutor = phase.intValue != (int)Logic.Attack_Mechanism ||
                effort.stringValue != effortEvent || ready.stringValue != readyEvent;
            if (rows.Length == 0) EnsureEditable(mapping);
            if (changeExecutor)
            {
                Require(phase.intValue == (int)Logic.None,
                    "回拉发力或收势事件已设为其他事件，保留作者设置。");
                EnsureEditable(action);
                EnsureEditable(action.executor);
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("接入芙蕾命中回拉");
            try
            {
                if (rows.Length == 0)
                {
                    var clip = new AnimationClip
                    {
                        animaName = clipName,
                        skeletonDataAsset = mapping.skeletonDataAsset,
                        eventClipId = Guid.NewGuid().ToString("N"),
                        track = 0,
                        loop = false,
                        sourceDuration = animation.Duration,
                        eventResponses = new EventConfig { responses = new[] { effortBinding, readyBinding } }
                    };
                    var plan = new AnimationPlan();
                    plan.clips.Add(clip);
                    Undo.RecordObject(mapping, "登记身体回拉片段");
                    mapping.plansMelee.Add(new AnimationMap.Entry { logicID = Logic.Attack_Mechanism, plan = plan });
                    mapping.Revision++;
                    EditorUtility.SetDirty(mapping);
                }
                if (changeExecutor)
                {
                    phase.intValue = (int)Logic.Attack_Mechanism;
                    effort.stringValue = effortEvent;
                    ready.stringValue = readyEvent;
                    if (executor.ApplyModifiedProperties())
                        EditorUtility.SetDirty(action.executor);
                }
                if (rows.Length == 0) AssetDatabase.SaveAssetIfDirty(mapping);
                if (changeExecutor) AssetDatabase.SaveAssetIfDirty(action);
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }

            return $"{clipName} {animation.Duration:F3}s / {effortEvent} {effortBinding.sourceTime:F3}s / {readyEvent} {readyBinding.sourceTime:F3}s";
        }

        private static EventBinding ResolveBinding(Spine.Animation clip, string eventName, EventMeaning meaning)
        {
            var sources = Calibration.Events(clip).Where(item => item != null && item.Data.Name == eventName).ToArray();
            Require(sources.Length == 1, clip.Name + " 需要能唯一识别的源事件：" + eventName);
            var binding = new EventBinding { semantic = meaning, track = 0 };
            EventConfig.AssignSource(binding, clip, sources[0]);
            return binding;
        }

        public static string Describe()
        {
            var equipment = Load<EquipmentDefinitionSO>(CharacterFolder + "FreyciaShadow_MainHand.asset");
            var rig = Load<CharacterRigProfileSO>(CharacterFolder + "FreyciaShadow_Rig.asset");
            var prefab = Load<GameObject>(WeaponPath);
            var weapon = prefab.GetComponent<WeaponPresentationRoot>();
            var special = prefab.GetComponent<ChainDaggerWeaponView>();
            Require(weapon != null && special != null && special.chain != null, "预制体缺少已登记的链匕首结构。");
            weapon.ValidatePresentation();
            return $"{AssetDatabase.GetAssetPath(prefab)} / {weapon.gripBone} / {special.tipBone} / " +
                $"{special.chain.sharedMaterial.mainTexture?.name} / {weapon.managedRenderers.Length} Renderers / " +
                $"{rig.sockets.Single(socket => socket.semanticSocketId == GripSocket).boneName} / " +
                AssetDatabase.GetAssetPath(equipment.spinePresentation);
        }

        private static GameObject GetOrCreateWeapon()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(WeaponPath);
            if (existing != null)
            {
                Require(existing.TryGetComponent(out WeaponPresentationRoot weapon) &&
                    existing.TryGetComponent(out ChainDaggerWeaponView special) && special.chain != null,
                    "已有预制体的链匕首结构不完整，保留作者设置。");
                weapon.ValidatePresentation();
                return existing;
            }
            var meshData = ResolveDaggerSkeleton();
            var chainMaterial = ResolveChainMaterial();

            // 预制体装配在临时编辑场景中，用户当前场景和 Prefab Stage 不参与保存。
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("FreyciaChainDagger");
                SceneManager.MoveGameObjectToScene(root, scene);
                var body = Child(root.transform, "刀身 Spine");
                // 4.3 的编辑模式迁移会在 Awake 清空刚分配给 Renderer 的旧骨架字段。
                // 沿用地形预览的显式组件顺序，建立新结构后再激活和初始化。
                body.gameObject.SetActive(false);
                var spineRenderer = body.gameObject.AddComponent<SkeletonRenderer>();
                var skeleton = body.gameObject.AddComponent<SkeletonAnimation>();
                var animationSettings = new SerializedObject(skeleton);
                var transferred = animationSettings.FindProperty("wasDeprecatedTransferred");
                if (transferred != null)
                {
                    transferred.boolValue = true;
                    animationSettings.ApplyModifiedPropertiesWithoutUndo();
                }
                spineRenderer.SkeletonDataAsset = meshData;
                spineRenderer.Animation = skeleton;
                body.gameObject.SetActive(true);
                skeleton.Initialize(true, true);

                var bodyRender = body.GetComponent<MeshRenderer>();
                Require(skeleton.IsValid && bodyRender != null, "Spine 武器模型初始化失败。");

                var chainObject = Child(root.transform, "程序长链");
                var chain = chainObject.gameObject.AddComponent<LineRenderer>();
                chain.enabled = false;
                chain.positionCount = 2;
                chain.useWorldSpace = true;
                chain.textureMode = LineTextureMode.Tile;
                chain.alignment = LineAlignment.TransformZ;
                chain.widthMultiplier = .082f;
                chain.sharedMaterial = chainMaterial;
                chain.shadowCastingMode = ShadowCastingMode.Off;
                chain.receiveShadows = false;

                var mounted = root.AddComponent<WeaponPresentationRoot>();
                mounted.visualRoot = root.transform;
                mounted.primarySkeleton = skeleton;
                mounted.gripBone = GripBone;
                mounted.managedRenderers = new Renderer[] { bodyRender, chain };
                mounted.rendererOrderOffsets = new[] { 0, -1 };
                mounted.hiddenBodySlots = new[] { MemberSlot };
                mounted.hiddenBodyAttachments = new[] { MemberAttachment };

                var view = root.AddComponent<ChainDaggerWeaponView>();
                view.tipBone = OriginalTip;
                view.chainAnchor = Child(body, "刀尾接链点");
                view.chainAnchor.localPosition = new Vector3(0f, .38f, 0f);
                view.sourceSocket = SourceSocket;
                view.chain = chain;
                view.textureWorldLength = .40f;
                mounted.ValidatePresentation();
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, WeaponPath);
                Require(prefab != null, "链匕首预制体保存失败。");
                return prefab;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static SkeletonDataAsset ResolveDaggerSkeleton()
        {
            var file = Load<TextAsset>(WeaponFolder + "skeleton.skel.bytes");
            var atlasText = Load<TextAsset>(WeaponFolder + "skeleton.atlas.txt");
            var texture = Load<Texture2D>(DaggerTexturePath);
            const string dataPath = WeaponFolder + "skeleton_SkeletonData.asset";
            var data = AssetDatabase.LoadAssetAtPath<SkeletonDataAsset>(dataPath);
            if (data == null)
            {
                const string materialPath = WeaponFolder + "skeleton_Material.mat";
                const string atlasPath = WeaponFolder + "skeleton_Atlas.asset";
                var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (material == null)
                {
                    var shader = Shader.Find("Spine/Skeleton");
                    Require(shader != null, "缺少 Spine/Skeleton 着色器。");
                    material = new Material(shader) { mainTexture = texture };
                    material.SetFloat("_StraightAlphaInput", 1f);
                    material.EnableKeyword("_STRAIGHT_ALPHA_INPUT");
                    AssetDatabase.CreateAsset(material, materialPath);
                }
                Require(material.mainTexture == texture, "独立武器的材质使用了另一张图集。");
                var atlas = AssetDatabase.LoadAssetAtPath<SpineAtlasAsset>(atlasPath);
                if (atlas == null)
                {
                    atlas = SpineAtlasAsset.CreateRuntimeInstance(atlasText, new[] { material }, true);
                    AssetDatabase.CreateAsset(atlas, atlasPath);
                }
                Require(atlas.atlasFile == atlasText && atlas.Materials.Contains(material),
                    "独立武器使用了另一份图集或材质。");
                data = SkeletonDataAsset.CreateRuntimeInstance(file, atlas, true, .003f);
                AssetDatabase.CreateAsset(data, dataPath);
            }
            Require(data.skeletonJSON == file, "武器骨架数据引用了其他导出。");
            if (!Mathf.Approximately(data.scale, .003f))
            {
                EnsureEditable(data);
                Undo.RecordObject(data, "校准短剑导入比例");
                data.scale = .003f;
                data.Clear();
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
            }
            var skeleton = data.GetSkeletonData(false);
            Require(skeleton?.FindBone(GripBone) != null && skeleton.FindBone(OriginalTip) != null,
                "导入的短剑缺少根握持点或命中点。");
            return data;
        }

        private static Material ResolveChainMaterial()
        {
            var texture = Load<Texture2D>(ChainTexturePath);
            var importer = AssetImporter.GetAtPath(ChainTexturePath) as TextureImporter;
            Require(importer != null, "卡通锁链需要可用的透明贴图导入器。");
            if (importer.wrapModeU != TextureWrapMode.Repeat || importer.wrapModeV != TextureWrapMode.Clamp)
            {
                importer.wrapModeU = TextureWrapMode.Repeat;
                importer.wrapModeV = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
                texture = Load<Texture2D>(ChainTexturePath);
            }
            const string path = WeaponFolder + "FreyciaChain_DarkOutline.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null)
            {
                Require(material.mainTexture == texture, "锁链材质已指定其他贴图，保留作者设置。");
                return material;
            }
            var shader = Shader.Find("Ossastra/SideView/CombatEffect");
            Require(shader != null, "缺少横版透明战斗表现着色器。");
            material = new Material(shader) { mainTexture = texture };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static EquipmentSpinePresentationSO CreatePresentation(GameObject prefab)
        {
            var value = ScriptableObject.CreateInstance<EquipmentSpinePresentationSO>();
            value.weaponPrefab = prefab;
            value.semanticSocketId = GripSocket;
            value.followSlotColor = false;
            value.followSlotAttachmentVisibility = false;
            value.localOffset = new Vector3(0f, 0f, -.015f);
            value.sortingOrderOffset = 1;
            value.presentationEvidence = "正式短剑导出。独立根握持；命中点与刀尾分别作为投递和链条末端。";
            AssetDatabase.CreateAsset(value, PresentationPath);
            return value;
        }

        private static RigSocketBinding FindSocket(CharacterRigProfileSO rig, string semantic, string bone)
        {
            var routes = (rig.sockets ?? Array.Empty<RigSocketBinding>())
                .Where(entry => entry != null && entry.semanticSocketId == semantic).ToArray();
            Require(routes.Length <= 1, "角色 Rig 有重复挂点：" + semantic);
            var existing = routes.SingleOrDefault();
            Require(existing == null || (existing.kind == RigSocketKind.Bone && existing.boneName == bone),
                "角色 Rig 已配置另一条挂点，保留作者设置：" + semantic);
            return existing;
        }

        private static RigSocketBinding AddSocket(string semantic, string bone) =>
            new RigSocketBinding { semanticSocketId = semantic, kind = RigSocketKind.Bone, boneName = bone };

        private static Transform Child(Transform parent, string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        private static T Load<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            Require(asset != null, "缺少已导入资产：" + path);
            return asset;
        }

        private static void RequireEditMode()
            => Require(!EditorApplication.isPlayingOrWillChangePlaymode, "请在编辑模式写入武器资产。");

        private static void EnsureEditable(Object value)
        {
            Require(value != null && AssetDatabase.IsOpenForEdit(value) && !EditorUtility.IsDirty(value),
                "资产无法写入或有未保存调整：" + AssetDatabase.GetAssetPath(value));
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
