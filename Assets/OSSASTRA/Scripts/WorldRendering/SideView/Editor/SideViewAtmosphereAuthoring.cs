/*
 * 场景相机氛围和真实预设的作者入口。
 * 预览开关只影响当前相机实例。保存按钮只落盘明确选中的预设资产。
 */
using System;
using Ossastra.SideView.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView.Editor
{
    public static class SideViewAtmosphereAuthoring
    {
        public const string GrayHorrorAssetPath = "Assets/OSSASTRA/SideView/Rendering/Atmosphere/GrayHorror.asset";
        private const string RenderingFolder = "Assets/OSSASTRA/SideView/Rendering";
        private const string AtmosphereFolder = RenderingFolder + "/Atmosphere";
        internal const string DefaultProfileField = "sceneDefaultProfile";
        internal const string StrengthField = "sceneStrength";
        internal const string TransitionField = "defaultTransitionSeconds";

        /// <summary>创建首版灰雾预设，重复调用时使用现有资产和作者数值。</summary>
        public static SceneAtmosphereProfileSO CreateGrayHorror()
        {
            var existing = AssetDatabase.LoadAssetAtPath<SceneAtmosphereProfileSO>(GrayHorrorAssetPath);
            if (existing != null) return existing;
            if (AssetDatabase.LoadMainAssetAtPath(GrayHorrorAssetPath) != null ||
                System.IO.File.Exists(GrayHorrorAssetPath))
                throw new InvalidOperationException("灰雾预设路径已被其他文件占用 " + GrayHorrorAssetPath);
            if (!AssetDatabase.IsValidFolder(RenderingFolder))
                throw new InvalidOperationException("缺少当前横版渲染资源目录 " + RenderingFolder);
            if (!AssetDatabase.IsValidFolder(AtmosphereFolder))
                AssetDatabase.CreateFolder(RenderingFolder, "Atmosphere");

            var profile = ScriptableObject.CreateInstance<SceneAtmosphereProfileSO>();
            profile.colorRetention = .70f;
            profile.fogColor = new Color(.47f, .52f, .50f, 1f);
            profile.fogDensity = .06f;
            profile.farFogDensity = .035f;
            profile.softAmount = .075f;
            profile.softRadius = 2f;
            profile.bloomIntensityMultiplier = 1f;
            profile.bloomRadiusMultiplier = 1f;
            profile.overrideGrain = true;
            profile.grainStrength = .09f;
            profile.grainMonochrome = 1f;
            // 正式相机的基础材质未绑定颗粒，使用现有生成器一次性保存预设的备用纹理。
            var noise = SideViewComparisonSilksongGradeAssets.CreateCameraNoiseTexture();
            noise.name = "灰雾颗粒";
            noise.hideFlags = HideFlags.HideInHierarchy;
            AssetDatabase.CreateAsset(profile, GrayHorrorAssetPath);
            AssetDatabase.AddObjectToAsset(noise, profile);
            profile.fallbackGrainTexture = noise;
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssetIfDirty(profile);
            return profile;
        }

        /// <summary>在指定已加载的场景相机上设置默认配置。场景的保存由调用方独立决定。</summary>
        public static SideViewAtmosphereController ApplyGrayHorror(SideViewRenderComparison comparison,
            string expectedScenePath, float strength = 1f, float transitionSeconds = .8f)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || comparison == null ||
                string.IsNullOrWhiteSpace(expectedScenePath) || EditorUtility.IsPersistent(comparison))
                throw new ArgumentException("需要在 Edit 模式指定一个已加载场景中的横版相机");
            var scene = comparison.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded || !string.Equals(scene.path, expectedScenePath, StringComparison.Ordinal) ||
                !comparison.TryGetComponent<Camera>(out _))
                throw new ArgumentException("相机与指定场景不匹配 " + expectedScenePath);
            if (!float.IsFinite(strength) || !float.IsFinite(transitionSeconds))
                throw new ArgumentOutOfRangeException(nameof(strength), "氛围强度和过渡时间必须是有限值");

            var profile = CreateGrayHorror();
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("设置场景相机氛围");
            var controller = comparison.GetComponent<SideViewAtmosphereController>();
            if (controller == null)
                controller = Undo.AddComponent<SideViewAtmosphereController>(comparison.gameObject);

            var settings = new SerializedObject(controller);
            settings.FindProperty(DefaultProfileField).objectReferenceValue = profile;
            settings.FindProperty(StrengthField).floatValue = Mathf.Clamp01(strength);
            settings.FindProperty(TransitionField).floatValue = Mathf.Max(0f, transitionSeconds);
            if (settings.ApplyModifiedProperties() && PrefabUtility.IsPartOfPrefabInstance(controller))
                PrefabUtility.RecordPrefabInstancePropertyModifications(controller);
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(undoGroup);
            return controller;
        }

        internal static bool SaveProfile(SceneAtmosphereProfileSO profile)
        {
            if (profile == null || !AssetDatabase.Contains(profile)) return false;
            // Play 中的属性修改也显式标记当前 SO，保存只写入这一份资产。
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssetIfDirty(profile);
            return !EditorUtility.IsDirty(profile);
        }
    }

    [CustomEditor(typeof(SideViewAtmosphereController))]
    internal sealed class SideViewAtmosphereControllerEditor : UnityEditor.Editor
    {
        private static readonly int Saturation = Shader.PropertyToID("_SvWorldSaturation");
        private static readonly int BloomStrength = Shader.PropertyToID("_SvBloomIntensity");
        private static readonly int BloomRadius = Shader.PropertyToID("_SvBloomSize");
        private static readonly int GrainStrength = Shader.PropertyToID("_SvNoiseStrength");
        private static readonly int Fog = Shader.PropertyToID("_SvAtmosFog");
        private static readonly int FarFog = Shader.PropertyToID("_SvAtmosFar");
        private static readonly int Soft = Shader.PropertyToID("_SvAtmosSoft");
        private bool diagnostics;
        private string notification;

        public override bool RequiresConstantRepaint() => EditorApplication.isPlaying;

        public override void OnInspectorGUI()
        {
            var controller = (SideViewAtmosphereController)target;
            var comparison = controller.GetComponent<SideViewRenderComparison>();
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(SideViewAtmosphereAuthoring.DefaultProfileField),
                new GUIContent("场景默认预设", "留空时使用当前基础画面。"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(SideViewAtmosphereAuthoring.StrengthField),
                new GUIContent("总体强度", "0 为准确的基础画面，1 使用预设的全部参数。"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(SideViewAtmosphereAuthoring.TransitionField),
                new GUIContent("默认过渡（秒）", "同一相机切换预设的默认时长。进场时直接读取自己的默认值。"));
            if (serializedObject.ApplyModifiedProperties())
                EditorApplication.QueuePlayerLoopUpdate();

            var profile = controller.TargetProfile;
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(profile == null))
            {
                if (GUILayout.Button("打开当前预设"))
                {
                    Selection.activeObject = profile;
                    EditorGUIUtility.PingObject(profile);
                }
                using (new EditorGUI.DisabledScope(profile == null || !AssetDatabase.Contains(profile)))
                    if (GUILayout.Button("保存当前预设"))
                        notification = SideViewAtmosphereAuthoring.SaveProfile(profile) ? "已保存当前预设资产" : "当前预设是临时实例";
            }

            EditorGUILayout.Space(4f);
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || comparison == null || !controller.isActiveAndEnabled))
            {
                var label = controller.IsPreviewingBase ? "恢复预设预览" : "临时查看基础画面";
                if (GUILayout.Button(label))
                {
                    controller.SetBasePreview(!controller.IsPreviewingBase);
                    EditorApplication.QueuePlayerLoopUpdate();
                    Repaint();
                }
            }

            string state = !EditorApplication.isPlaying ? "进入 Play 查看实际成片。Edit 模式中保存场景可保留相机设置。" :
                "Play 中的相机绑定只影响本次运行。预设资产可单独保存。";
            EditorGUILayout.HelpBox(state, MessageType.Info);
            if (comparison == null)
                EditorGUILayout.HelpBox("此相机缺少 SideViewRenderComparison，场景氛围没有成片入口。", MessageType.Warning);
            if (!string.IsNullOrEmpty(notification))
                EditorGUILayout.LabelField(notification, EditorStyles.miniLabel);

            diagnostics = EditorGUILayout.Foldout(diagnostics, "实际成片诊断", true);
            if (diagnostics) DrawDiagnostics(controller, comparison, profile);
        }

        private static void DrawDiagnostics(SideViewAtmosphereController controller,
            SideViewRenderComparison comparison, SceneAtmosphereProfileSO profile)
        {
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("相机", controller.GetComponent<Camera>(), typeof(Camera), true);
            EditorGUILayout.LabelField("当前 Recipe", comparison == null ? "未绑定" : comparison.Active?.ToString() ?? "等待运行");
            EditorGUILayout.LabelField("预设资产", profile == null ? "原画面" : AssetDatabase.GetAssetPath(profile));
            string source = controller.IsPreviewingBase ? "临时查看基础画面" :
                profile == controller.SceneDefaultProfile ? "场景默认" : "本次运行的切换目标";
            EditorGUILayout.LabelField("配置来源", source);
            EditorGUILayout.LabelField("强度 / 过渡进度",
                controller.SceneStrength.ToString("P0") + " / " + controller.TransitionProgress.ToString("P0"));
            EditorGUILayout.LabelField("生效状态", controller.Status);
            var material = controller.EffectiveMaterial;
            if (material == null) return;
            EditorGUILayout.LabelField("有效饱和度", Read(material, Saturation));
            EditorGUILayout.LabelField("有效 Bloom 强度 / 半径", Read(material, BloomStrength) + " / " + Read(material, BloomRadius));
            EditorGUILayout.LabelField("有效颗粒强度", Read(material, GrainStrength));
            if (controller.IsApplied)
            {
                var fog = material.GetVector(Fog);
                var soft = material.GetVector(Soft);
                EditorGUILayout.LabelField("全景薄雾 / 远景追加", fog.w.ToString("0.###") + " / " + Read(material, FarFog));
                EditorGUILayout.LabelField("柔化混合 / 半径", soft.x.ToString("0.###") + " / " + soft.y.ToString("0.##") + " px");
            }
            EditorGUILayout.LabelField("氛围额外 RT", "0（沿用现有世界颜色 RT）");
        }

        private static string Read(Material material, int property)
            => material.HasProperty(property) ? material.GetFloat(property).ToString("0.###") : "无";
    }

    [CustomEditor(typeof(SceneAtmosphereProfileSO))]
    internal sealed class SceneAtmosphereProfileEditor : UnityEditor.Editor
    {
        private bool more;
        private bool saved;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.LabelField("灰调", EditorStyles.boldLabel);
            Draw(nameof(SceneAtmosphereProfileSO.colorRetention), "色彩保留",
                "相对基础画面的饱和度比例，1 保留原有饱和度。");

            EditorGUILayout.Space(5f);
            EditorGUILayout.LabelField("空气与柔化", EditorStyles.boldLabel);
            Draw(nameof(SceneAtmosphereProfileSO.fogColor), "雾色");
            Draw(nameof(SceneAtmosphereProfileSO.fogDensity), "全景薄雾", "线性世界颜色的混合量。");
            Draw(nameof(SceneAtmosphereProfileSO.shadowFogResponse), "暗部受雾",
                "近黑描边与剪影参与全景薄雾的比例。0 保留原黑色保护，1 让近黑处与中间调按同等比例受雾。");
            Draw(nameof(SceneAtmosphereProfileSO.softAmount), "柔化混合", "与轻度柔化颜色的低幅混合量。");
            Draw(nameof(SceneAtmosphereProfileSO.softRadius), "柔化半径（像素）", "按输出画面像素计，0 关闭柔化。");

            EditorGUILayout.Space(5f);
            EditorGUILayout.LabelField("UI 装饰调色", EditorStyles.boldLabel);
            Draw(nameof(SceneAtmosphereProfileSO.uiSaturation), "饱和度", "1 保持原色，0 变为灰度。");
            Draw(nameof(SceneAtmosphereProfileSO.uiContrast), "对比度", "1 保持原对比度，调高加重明暗层次。");

            EditorGUILayout.Space(5f);
            EditorGUILayout.LabelField("光与颗粒", EditorStyles.boldLabel);
            var grain = Draw(nameof(SceneAtmosphereProfileSO.overrideGrain), "调整基础颗粒",
                "覆盖原有一层颗粒的目标参数，仍沿用同一成片链。");
            using (new EditorGUI.DisabledScope(!grain.boolValue))
            {
                Draw(nameof(SceneAtmosphereProfileSO.grainStrength), "颗粒强度");
                Draw(nameof(SceneAtmosphereProfileSO.grainMonochrome), "单色比例",
                    "0 保留基础颗粒的通道权重，1 使用单色颗粒。");
            }

            more = EditorGUILayout.Foldout(more, "高级设置", true);
            if (more)
            {
                Draw(nameof(SceneAtmosphereProfileSO.farFogDensity), "远景追加薄雾", "仅对已有远景绘制层生效。");
                Draw(nameof(SceneAtmosphereProfileSO.bloomIntensityMultiplier), "Bloom 强度倍率", "1 沿用基础画面的泛光强度。");
                Draw(nameof(SceneAtmosphereProfileSO.bloomRadiusMultiplier), "Bloom 半径倍率", "1 沿用基础画面的泛光半径。");
            }

            if (serializedObject.ApplyModifiedProperties())
            {
                saved = false;
                EditorApplication.QueuePlayerLoopUpdate();
            }
            using (new EditorGUI.DisabledScope(!AssetDatabase.Contains(target)))
            {
                if (GUILayout.Button("保存此预设资产"))
                    saved = SideViewAtmosphereAuthoring.SaveProfile((SceneAtmosphereProfileSO)target);
            }
            if (saved) EditorGUILayout.LabelField("已保存 " + AssetDatabase.GetAssetPath(target), EditorStyles.miniLabel);
        }

        private SerializedProperty Draw(string field, string label, string tooltip = null)
        {
            var property = serializedObject.FindProperty(field);
            EditorGUILayout.PropertyField(property, new GUIContent(label, tooltip));
            return property;
        }
    }
}
