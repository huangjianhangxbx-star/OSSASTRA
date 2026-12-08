/* 场景氛围作者页。共享主题、地图覆盖与 Play 候选使用各自的写入范围。 */
using System;
using System.Linq;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private enum AtmospherePage { Compensation, Lights, Regions }
        private enum AtmospherePreview { Current, Saved, Off }
        private static readonly string[] AtmospherePageLabels = { "角色补偿", "世界光域", "局部范围" };
        private static readonly string[] AtmospherePreviewLabels = { "当前", "已保存", "临时关闭" };
        private static readonly string[] AtmosphereSpaceLabels = { "远景氛围", "角色后方", "前方空气" };
        private static readonly string[] AtmosphereShapeLabels = { "柔光斑", "光束", "薄空气" };
        private AtmospherePage atmospherePage;
        private AtmospherePreview atmospherePreview;
        private TerrainAtmosphere atmosphereDraft;
        [SerializeField] private TerrainAtmosphere atmosphereSaved, atmosphereSavedMap;
        [SerializeField] private TerrainMap atmosphereBaselineOwner;
        private TerrainWorkshopRoot atmospherePreviewOwner;
        private string atmosphereLightId, atmosphereRegionId;
        private bool editSharedAtmosphere, atmosphereSceneTools = true;
        private bool atmosphereSolo;
        private Vector2 atmosphereProbe;

        private bool CanEditAtmosphere => root != null && root.map == map && !root.frozen && !root.locked;
        private TerrainAtmosphere AtmosphereData => atmosphereDraft ?? map?.atmosphere;
        private TerrainAtmosphereLight SelectedAtmosphereLight =>
            AtmosphereData?.lights.FirstOrDefault(light => light != null && light.id == atmosphereLightId);
        private TerrainAtmosphereRegion SelectedAtmosphereRegion =>
            AtmosphereData?.regions.FirstOrDefault(region => region != null && region.id == atmosphereRegionId);
        private SideViewRenderComparison AtmosphereCamera => AtmosphereDisplayCamera?.GetComponent<SideViewRenderComparison>();

        public static void OpenAtmosphere(TerrainWorkshopRoot next)
        {
            var window = Open();
            window.Connect(next);
            window.ChangeWorkshopPage(AtmosphereTab);
        }

        private void DrawAtmospherePanel()
        {
            bool playing = EditorApplication.isPlaying;
            var atmosphere = AtmosphereData;
            if (atmosphereBaselineOwner != map)
            {
                atmosphereBaselineOwner = map;
                atmosphereSaved = atmosphereSavedMap = null;
                if (!EditorUtility.IsDirty(map) && !(map.atmosphere?.theme is TerrainAtmosphereTheme theme && EditorUtility.IsDirty(theme)))
                    RememberSavedAtmosphere();
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                bool dirty = EditorUtility.IsDirty(map) || (atmosphere?.theme != null && EditorUtility.IsDirty(atmosphere.theme));
                EditorGUILayout.LabelField(map.name + (dirty ? " · 有未保存修改" : " · 已保存"), EditorStyles.boldLabel);
                string source = atmosphere?.enabled == true
                    ? atmosphere.theme != null ? $"{(EditingExperiment ? "实验氛围主题" : "手绘氛围主题")}「{atmosphere.theme.name}」与本图覆盖" : "本图配置"
                    : "沿用相机的原有光斑";
                if (atmosphereDraft != null) source += " · Play 临时试调";
                EditorGUILayout.LabelField(source, EditorStyles.wordWrappedMiniLabel);
                var camera = AtmosphereCamera;
                EditorGUILayout.LabelField(playing
                    ? $"游戏镜头 · {(camera != null ? camera.Active?.ToString() ?? "尚未运行" : "未登记")}"
                    : "Scene 用于布局。进入试玩后用 Game 查看成片。", EditorStyles.wordWrappedMiniLabel);
                if (!CanEditAtmosphere)
                    EditorGUILayout.HelpBox(root == null || root.map != map ? "连接当前地图后即可编辑氛围。" :
                        root.frozen ? "工坊已冻结。解冻后才可编辑。" : "地图根已锁定。", MessageType.Info);
                if (playing && camera?.Active != SideViewRenderComparison.Recipe.OSLight)
                    EditorGUILayout.HelpBox("本图氛围由 D OSLight 显示。", MessageType.Info);
                if (playing && CanEditAtmosphere) DrawAtmospherePlayControls(atmosphere);
                if (atmosphere?.enabled == true || playing)
                {
                    using (new EditorGUI.DisabledScope(root == null || root.map != map))
                    {
                        var next = (AtmospherePreview)GUILayout.Toolbar((int)atmospherePreview, AtmospherePreviewLabels);
                        if (next != atmospherePreview)
                        {
                            if (next == AtmospherePreview.Saved && atmosphereSaved == null)
                                status = "当前窗口没有已保存氛围的对照快照，请先保存本图。";
                            else
                            {
                                atmospherePreview = next;
                                RefreshAtmospherePreview();
                            }
                        }
                    }
                }
                if (!playing && atmosphereSavedMap != null && CanEditAtmosphere && EditorUtility.IsDirty(map) &&
                    GUILayout.Button("恢复已保存的本图氛围", EditorStyles.miniButton))
                {
                    ClearAtmospherePreview();
                    var restored = atmosphereSavedMap.Copy();
                    if (!TerrainWorkshopScenes.CanUseAtmosphereTheme(EditingExperiment, restored.theme))
                    {
                        var currentTheme = map.atmosphere?.theme;
                        restored.theme = TerrainWorkshopScenes.CanUseAtmosphereTheme(EditingExperiment, currentTheme) ? currentTheme : null;
                    }
                    WriteAtmosphere("恢复上次保存的本图氛围", () => ReplaceAtmosphereData(restored));
                    GUIUtility.ExitGUI();
                }
            }

            bool authoring = CanEditAtmosphere && (playing ? atmosphereDraft != null : !EditorApplication.isPlayingOrWillChangePlaymode);
            using var disabled = new EditorGUI.DisabledScope(!authoring);
            if (atmosphere?.enabled != true)
            {
                if (GUILayout.Button("从当前有效光斑建立本图配置"))
                {
                    var camera = AtmosphereCamera;
                    var reference = camera != null ? camera.CaptureAtmosphereReference() : TerrainAtmosphereCompensation.Default;
                    var initialized = atmosphere?.Copy() ?? new TerrainAtmosphere();
                    initialized.enabled = true;
                    initialized.startupRecipe = (int)SideViewRenderComparison.Recipe.OSLight;
                    initialized.overrides = TerrainAtmosphereFields.All;
                    initialized.compensation = reference;
                    WriteAtmosphere("接管当前光斑", () => ReplaceAtmosphereData(initialized));
                    if (camera == null) status = "已从默认值建立配置。当前地图尚未连接有效的横版镜头。";
                }
                return;
            }

            var nextPage = (AtmospherePage)GUILayout.Toolbar((int)atmospherePage, AtmospherePageLabels);
            if (nextPage != atmospherePage)
            {
                atmospherePage = nextPage;
                atmosphereTool = AtmosphereTool.Select;
                atmospherePlacementPreset = null;
                CancelAtmosphereGesture();
            }

            if (!playing)
            {
                EditorGUILayout.Space(4);
                atmosphereSceneTools = GUILayout.Toggle(atmosphereSceneTools, "启用 Scene 氛围工具", EditorStyles.miniButton);
                DrawAtmosphereTools();
            }
            switch (atmospherePage)
            {
                case AtmospherePage.Compensation: DrawAtmosphereDefaults(atmosphere); break;
                case AtmospherePage.Lights: DrawAtmosphereLights(atmosphere); break;
                case AtmospherePage.Regions: DrawAtmosphereRegions(atmosphere); break;
            }
        }

        private void DrawAtmospherePlayControls(TerrainAtmosphere atmosphere)
        {
            if (atmosphereDraft == null)
            {
                if (GUILayout.Button("开始 Play 试调"))
                {
                    atmosphereDraft = atmosphere?.Copy() ?? new TerrainAtmosphere();
                    atmospherePreview = AtmospherePreview.Current;
                    RefreshAtmospherePreview();
                }
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!EditorUtility.IsPersistent(map)))
                    if (GUILayout.Button("采用到当前地图"))
                    {
                        Undo.RecordObject(map, "采用氛围试调");
                        map.atmosphere = atmosphereDraft.Copy();
                        EditorUtility.SetDirty(map);
                        atmosphereDraft = null;
                        atmospherePreview = AtmospherePreview.Current;
                        RefreshAtmospherePreview();
                        status = "已采用到地图。退出 Play 后点工坊保存写盘。";
                        GUIUtility.ExitGUI();
                    }
                if (GUILayout.Button("舍弃试调"))
                {
                    ClearAtmospherePreview();
                    GUIUtility.ExitGUI();
                }
            }
        }

        private void DrawAtmosphereDefaults(TerrainAtmosphere atmosphere)
        {
            bool playing = EditorApplication.isPlaying;
            bool experiment = EditingExperiment;
            bool compatibleTheme = TerrainWorkshopScenes.CanUseAtmosphereTheme(experiment, atmosphere.theme);
            using (new EditorGUI.DisabledScope(playing))
            {
                var theme = (TerrainAtmosphereTheme)EditorGUILayout.ObjectField(experiment ? "实验氛围主题" : "手绘氛围主题",
                    atmosphere.theme, typeof(TerrainAtmosphereTheme), false);
                if (theme != atmosphere.theme)
                {
                    if (TerrainWorkshopScenes.CanUseAtmosphereTheme(experiment, theme))
                    {
                        WriteAtmosphere("引用氛围主题", () => atmosphere.theme = theme);
                        editSharedAtmosphere = false;
                        GUIUtility.ExitGUI();
                    }
                    else status = experiment ? "请在 Hybrid 中选用实验氛围主题。" : "请为手绘地图选用手绘氛围主题。";
                }
                if (!compatibleTheme) EditorGUILayout.HelpBox("此地图沿用旧主题引用。可调整本图覆盖，或改用同路线的氛围资产。", MessageType.Info);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (experiment)
                    {
                        if ((atmosphere.theme == null || !compatibleTheme) && GUILayout.Button("使用本场独立主题"))
                        {
                            var dedicated = TerrainHybridCaveSample.GetOrCreateAtmosphereTheme(atmosphere.theme);
                            WriteAtmosphere("绑定本场独立氛围主题", () => atmosphere.theme = dedicated);
                            GUIUtility.ExitGUI();
                        }
                    }
                    else if (GUILayout.Button("新建手绘主题")) CreateAtmosphereTheme(atmosphere);
                    using (new EditorGUI.DisabledScope(atmosphere.theme == null || !compatibleTheme))
                        editSharedAtmosphere = GUILayout.Toggle(editSharedAtmosphere && compatibleTheme,
                            experiment ? "编辑实验默认" : "编辑手绘主题默认", EditorStyles.miniButton);
                }
            }
            bool shared = editSharedAtmosphere && !playing && atmosphere.theme != null && compatibleTheme;
            GUILayout.Label(shared ? (experiment ? "正在编辑实验主题默认。" : "正在编辑手绘主题默认，引用此主题的手绘图会读到修改。") : "正在编辑当前地图覆盖。",
                EditorStyles.wordWrappedMiniLabel);
            var inherited = atmosphere.theme != null ? atmosphere.theme.compensation : TerrainAtmosphereCompensation.Default;
            var compensation = shared ? atmosphere.theme.compensation : atmosphere.compensation;
            var fields = shared ? TerrainAtmosphereFields.All : atmosphere.overrides;
            var next = DrawAtmosphereCompensation(compensation, inherited, ref fields, !shared);
            if (!next.Equals(compensation) || (!shared && fields != atmosphere.overrides))
            {
                if (shared)
                {
                    Undo.RecordObject(atmosphere.theme, "调整共享氛围默认");
                    atmosphere.theme.compensation = next;
                    EditorUtility.SetDirty(atmosphere.theme);
                    atmospherePreview = AtmospherePreview.Current;
                    RefreshAtmospherePreview();
                }
                else WriteAtmosphere("调整本图角色补偿", () =>
                {
                    atmosphere.compensation = next;
                    atmosphere.overrides = fields;
                });
            }
            EditorGUILayout.LabelField("本图渲染", "D-New · OSLight");
            using var fold = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            GUILayout.Label("角色补偿取样", EditorStyles.boldLabel);
            if (!playing) atmosphereProbe = EditorGUILayout.Vector2Field("预览锚点（地图局部）", atmosphereProbe);
            Vector2 at = AtmosphereProbePoint();
            var effective = atmosphere.Resolve(at);
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ColorField("有效颜色", effective.tint);
            GUILayout.Label($"不透明度 {effective.opacity:0.###} · {(effective.enabled ? "启用" : "关闭")}", EditorStyles.miniLabel);
            GUILayout.Label($"颜色来自 {atmosphere.SourceAt(at, TerrainAtmosphereFields.Tint)}　不透明度来自 {atmosphere.SourceAt(at, TerrainAtmosphereFields.Opacity)}",
                EditorStyles.wordWrappedMiniLabel);
            GUILayout.Label($"有效尺寸 {effective.size:F2}　偏移 {effective.offset:F2}",
                EditorStyles.wordWrappedMiniLabel);
        }

        private void CreateAtmosphereTheme(TerrainAtmosphere atmosphere)
        {
            var path = EditorUtility.SaveFilePanelInProject("创建共享氛围主题", "岩洞氛围", "asset", "选择主题资产位置。");
            if (string.IsNullOrEmpty(path)) return;
            if (TerrainWorkshopScenes.IsExperimentalAssetPath(path))
            {
                status = "请为手绘主题选择实验目录之外的保存位置。";
                return;
            }
            var theme = CreateInstance<TerrainAtmosphereTheme>();
            theme.compensation = MapAtmosphereDefaults(atmosphere);
            AssetDatabase.CreateAsset(theme, path);
            Undo.RegisterCreatedObjectUndo(theme, "创建共享氛围主题");
            WriteAtmosphere("绑定共享氛围主题", () => atmosphere.theme = theme);
            editSharedAtmosphere = true;
        }

        private static TerrainAtmosphereCompensation MapAtmosphereDefaults(TerrainAtmosphere atmosphere) =>
            atmosphere.DefaultCompensation();

        private static TerrainAtmosphereCompensation DrawAtmosphereCompensation(TerrainAtmosphereCompensation value,
            TerrainAtmosphereCompensation inherited, ref TerrainAtmosphereFields fields, bool canInherit)
        {
            value.enabled = DrawAtmosphereValue("角色身后柔光", TerrainAtmosphereFields.Enabled, value.enabled, inherited.enabled, ref fields,
                canInherit, (label, field) => EditorGUILayout.Toggle(label, field));
            value.tint = DrawAtmosphereValue("光斑颜色", TerrainAtmosphereFields.Tint, value.tint, inherited.tint, ref fields,
                canInherit, (label, field) => EditorGUILayout.ColorField(label, field));
            value.opacity = DrawAtmosphereValue("不透明度", TerrainAtmosphereFields.Opacity, value.opacity, inherited.opacity, ref fields,
                canInherit, (label, field) => EditorGUILayout.Slider(label, field, 0f, 1f));
            value.size = DrawAtmosphereValue("尺寸（世界单位）", TerrainAtmosphereFields.Size, value.size, inherited.size, ref fields,
                canInherit, (label, field) => EditorGUILayout.Vector2Field(label, field));
            value.offset = DrawAtmosphereValue("偏移（世界单位）", TerrainAtmosphereFields.Offset, value.offset, inherited.offset, ref fields,
                canInherit, (label, field) => EditorGUILayout.Vector2Field(label, field));
            value.texture = DrawAtmosphereValue("光斑贴图", TerrainAtmosphereFields.Texture, value.texture, inherited.texture, ref fields,
                canInherit, (label, field) => (Texture2D)EditorGUILayout.ObjectField(label, field, typeof(Texture2D), false));
            return value;
        }

        private static T DrawAtmosphereValue<T>(string label, TerrainAtmosphereFields bit, T value, T inherited,
            ref TerrainAtmosphereFields fields, bool canInherit, Func<string, T, T> draw)
        {
            if (!canInherit) return draw(label, value);
            using var row = new EditorGUILayout.HorizontalScope();
            bool wasOverridden = (fields & bit) != 0;
            bool isOverridden = GUILayout.Toggle(wasOverridden, wasOverridden ? "本项指定" : "继承", EditorStyles.miniButton, GUILayout.Width(60));
            fields = isOverridden ? fields | bit : fields & ~bit;
            using (new EditorGUI.DisabledScope(!isOverridden))
            {
                T edited = draw(label, wasOverridden && isOverridden ? value : inherited);
                return isOverridden ? edited : value;
            }
        }

        private Vector2 AtmosphereProbePoint()
        {
            var camera = AtmosphereCamera;
            if (EditorApplication.isPlaying && root != null && camera != null && camera.TryGetHeroPosition(out Vector3 world))
                return root.transform.InverseTransformPoint(world);
            return atmosphereProbe;
        }

        private void WriteAtmosphere(string label, Action apply)
        {
            if (!CanEditAtmosphere) return;
            if (EditorApplication.isPlaying)
            {
                if (atmosphereDraft == null) return;
            }
            else
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                Undo.RecordObject(map, label);
            }
            apply();
            if (!EditorApplication.isPlaying) EditorUtility.SetDirty(map);
            atmospherePreview = AtmospherePreview.Current;
            action = label;
            RefreshAtmospherePreview();
        }

        private void ReplaceAtmosphereData(TerrainAtmosphere data)
        {
            if (EditorApplication.isPlaying) atmosphereDraft = data;
            else map.atmosphere = data;
        }

        private void RememberSavedAtmosphere()
        {
            if (map == null) return;
            atmosphereBaselineOwner = map;
            atmosphereSavedMap = map.atmosphere?.Copy() ?? new TerrainAtmosphere();
            atmosphereSaved = atmosphereSavedMap.Copy();
            if (atmosphereSaved.theme == null) return;
            atmosphereSaved.compensation = MapAtmosphereDefaults(atmosphereSaved);
            atmosphereSaved.overrides = TerrainAtmosphereFields.All;
            atmosphereSaved.theme = null;
        }

        private void ClearAtmospherePreview()
        {
            if (atmospherePreviewOwner != null) atmospherePreviewOwner.ClearAtmospherePreview();
            atmospherePreviewOwner = null;
            atmosphereDraft = null;
            atmospherePreview = AtmospherePreview.Current;
            atmosphereSolo = false;
            editSharedAtmosphere = false;
            atmospherePlacementPreset = null;
        }

        private void RefreshAtmospherePreview()
        {
            if (root == null || root.map != map) return;
            TerrainAtmosphere preview = null;
            if (atmospherePreview == AtmospherePreview.Off)
            {
                preview = new TerrainAtmosphere { enabled = true, overrides = TerrainAtmosphereFields.All };
                var comp = TerrainAtmosphereCompensation.Default;
                comp.enabled = false;
                preview.compensation = comp;
            }
            else if (atmospherePreview == AtmospherePreview.Saved) preview = atmosphereSaved;
            else if (atmosphereSolo && SelectedAtmosphereLight != null && AtmosphereData != null)
            {
                preview = AtmosphereData.Copy();
                preview.lights.RemoveAll(light => light == null || light.id != atmosphereLightId);
            }
            else preview = atmosphereDraft;

            if (atmospherePreviewOwner != null && atmospherePreviewOwner != root)
                atmospherePreviewOwner.ClearAtmospherePreview();
            if (preview != null)
            {
                root.SetAtmospherePreview(preview);
                atmospherePreviewOwner = root;
            }
            else if (atmospherePreviewOwner == root)
            {
                root.ClearAtmospherePreview();
                atmospherePreviewOwner = null;
            }
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
            Repaint();
        }
    }
}
