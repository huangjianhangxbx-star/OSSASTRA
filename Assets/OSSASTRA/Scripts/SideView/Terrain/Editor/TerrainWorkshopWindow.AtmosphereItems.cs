/* 氛围世界光域、局部范围与关联实际灯。这些操作写作者记录并沿用统一预览。 */
using System;
using System.Linq;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private static readonly string[] AtmosphereLampLabels = { "仅可见光雾", "地图自有灯", "关联场景灯" };
        private static readonly string[] AtmosphereLampGroupLabels = { "场景", "角色", "场景和角色" };
        private bool atmosphereLampAdvanced;
        private TerrainAtmosphereLight atmospherePlacementPreset;
        private Vector2 atmosphereLightShelfScroll;
        private static readonly string[] AtmosphereIcons = { "●", "▼", "≈" };

        private void DrawAtmosphereLights(TerrainAtmosphere atmosphere)
        {
            DrawAtmospherePresets(atmosphere);
            var lights = atmosphere.lights.Where(item => item != null).ToArray();
            if (lights.Length == 0)
            {
                EditorGUILayout.HelpBox("用 Scene 工具放置固定光斑、光束或薄空气。", MessageType.Info);
                return;
            }
            var light = SelectedAtmosphereLight;
            EditorGUILayout.LabelField("本图世界光域", EditorStyles.boldLabel);
            using (var shelf = new EditorGUILayout.ScrollViewScope(atmosphereLightShelfScroll, GUILayout.Height(80)))
            {
                atmosphereLightShelfScroll = shelf.scrollPosition;
                using var row = new EditorGUILayout.HorizontalScope();
                foreach (var item in lights)
                {
                    if (!DrawAtmosphereLightTile(item, item == light, item.visible ? item.locked ? " · 锁定" : "" : " · 隐藏")) continue;
                    SelectAtmosphereLight(item);
                    light = item;
                }
            }
            if (light == null)
            {
                EditorGUILayout.HelpBox("从列表或 Scene 选择一个光域。", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("定位")) FrameAtmosphereLight(light);
                if (GUILayout.Toggle(atmosphereSolo, "预览独显", EditorStyles.miniButton) != atmosphereSolo)
                {
                    atmosphereSolo = !atmosphereSolo;
                    RefreshAtmospherePreview();
                }
                if (GUILayout.Button("复制"))
                {
                    var copy = light.CopyAsNew();
                    copy.locked = false;
                    copy.label += " 副本";
                    copy.position += Vector2.right * .5f;
                    WriteAtmosphere("复制光域", () => atmosphere.lights.Add(copy));
                    SelectAtmosphereLight(copy);
                    GUIUtility.ExitGUI();
                }
                using (new EditorGUI.DisabledScope(light.locked))
                    if (GUILayout.Button("移除"))
                    {
                        WriteAtmosphere("移除光域", () => atmosphere.lights.Remove(light));
                        SelectAtmosphereLight(null);
                        GUIUtility.ExitGUI();
                    }
            }
            bool locked = EditorGUILayout.Toggle("锁定光域", light.locked);
            if (locked != light.locked) WriteAtmosphere("更改光域锁定", () => light.locked = locked);

            using var disabled = new EditorGUI.DisabledScope(light.locked);
            EditorGUI.BeginChangeCheck();
            string label = EditorGUILayout.DelayedTextField("名称", light.label);
            bool visible = EditorGUILayout.Toggle("显示光雾", light.visible);
            var shape = (TerrainAtmosphereShape)EditorGUILayout.Popup("形状", (int)light.shape, AtmosphereShapeLabels);
            var space = (TerrainAtmosphereSpace)EditorGUILayout.Popup("合成位置", (int)light.space, AtmosphereSpaceLabels);
            Vector2 at = EditorGUILayout.Vector2Field("锚点（地图局部）", light.position);
            Vector2 size = EditorGUILayout.Vector2Field("宽高（世界单位）", light.size);
            float rotation = EditorGUILayout.DelayedFloatField("旋转角度", light.rotation);
            Texture2D texture = (Texture2D)EditorGUILayout.ObjectField("光雾贴图", light.texture, typeof(Texture2D), false);
            Texture2D mask = (Texture2D)EditorGUILayout.ObjectField("形状遮罩", light.mask, typeof(Texture2D), false);
            Color tint = EditorGUILayout.ColorField("颜色", light.tint);
            float opacity = EditorGUILayout.Slider("不透明度", light.opacity, 0, 1);
            float softness = EditorGUILayout.Slider("柔边", light.softness, .01f, 1f);
            bool cropOn = EditorGUILayout.Toggle("使用地图局部裁切", light.useCrop);
            Rect crop = light.useCrop ? light.crop : AtmosphereLightBounds(light);
            if (cropOn) crop = EditorGUILayout.RectField("裁切范围", crop);

            var regions = atmosphere.regions.Where(item => item != null).ToArray();
            int currentRegion = Array.FindIndex(regions, item => item.id == light.regionId);
            if (currentRegion < 0 && !string.IsNullOrEmpty(light.regionId))
                EditorGUILayout.HelpBox("绑定范围已不存在。还可撤销删除，或在这里选择其他范围。", MessageType.Warning);
            int regionIndex = EditorGUILayout.Popup("局部颜色来源", currentRegion + 1,
                regions.Select(item => item.label).Prepend("本件指定").ToArray());
            string regionId = regionIndex != currentRegion + 1 ? (regionIndex == 0 ? null : regions[regionIndex - 1].id) : light.regionId;
            var regionFields = light.regionFields;
            if (regionIndex > 0)
            {
                regionFields = ToggleAtmosphereLightField("使用范围颜色", regionFields, TerrainAtmosphereFields.Tint);
                regionFields = ToggleAtmosphereLightField("使用范围不透明度", regionFields, TerrainAtmosphereFields.Opacity);
            }
            if (EditorGUI.EndChangeCheck())
                WriteAtmosphere("调整世界光域", () =>
                {
                    light.label = label;
                    light.visible = visible;
                    light.shape = shape;
                    light.space = space;
                    if (FiniteAtmosphereVector(at)) light.position = at;
                    if (FiniteAtmosphereVector(size)) light.size = Vector2.Max(size, Vector2.one * .01f);
                    if (float.IsFinite(rotation)) light.rotation = rotation;
                    light.texture = texture;
                    light.mask = mask;
                    light.tint = tint;
                    light.opacity = opacity;
                    light.softness = softness;
                    light.useCrop = cropOn;
                    if (ValidBackgroundRect(crop)) light.crop = crop;
                    light.regionId = regionId;
                    light.regionFields = regionFields;
                });
            var effective = atmosphere.ResolveLight(light);
            float modulation = SideViewAtmosphereLights.VisibilityMultiplier(root, light);
            GUILayout.Label($"有效不透明度 {Mathf.Clamp01(effective.opacity * modulation):0.###}　关联灯调制 ×{modulation:0.##}",
                EditorStyles.wordWrappedMiniLabel);
            GUILayout.Label("光域使用 Alpha 合成。", EditorStyles.wordWrappedMiniLabel);
            if (!SideViewRenderComparison.IsAtmosphereSpaceVisible(root, light.space))
                EditorGUILayout.HelpBox("该合成位置对应的图层已关闭。", MessageType.Info);
            DrawAtmosphereLamp(light);
        }

        private void DrawAtmospherePresets(TerrainAtmosphere atmosphere)
        {
            if (EditorApplication.isPlaying || atmosphere.theme?.presets is not { Length: > 0 } presets) return;
            EditorGUILayout.LabelField("主题光域样式", EditorStyles.boldLabel);
            using var row = new EditorGUILayout.HorizontalScope();
            foreach (var preset in presets)
            {
                if (preset == null || !DrawAtmosphereLightTile(preset, atmospherePlacementPreset == preset, "")) continue;
                CancelAtmosphereGesture();
                atmospherePlacementPreset = preset;
                newAtmosphereSpace = preset.space;
                atmosphereTool = preset.shape == TerrainAtmosphereShape.Beam ? AtmosphereTool.Beam :
                    preset.shape == TerrainAtmosphereShape.Air ? AtmosphereTool.Air : AtmosphereTool.Spot;
                atmosphereSceneTools = true;
                status = $"已拿起「{preset.label}」。在 Scene 点击放置。";
                SceneView.RepaintAll();
            }
            GUILayout.FlexibleSpace();
        }

        private static bool DrawAtmosphereLightTile(TerrainAtmosphereLight light, bool selected, string suffix)
        {
            var rect = GUILayoutUtility.GetRect(102, 53, GUILayout.Width(102), GUILayout.Height(53));
            var tooltip = light.label + " · " + AtmosphereSpaceLabels[(int)light.space] + suffix;
            bool clicked = GUI.Button(rect, new GUIContent("", tooltip));
            if (Event.current.type != EventType.Repaint) return clicked;
            var image = new Rect(rect.x + 4, rect.y + 3, rect.width - 8, 30);
            EditorGUI.DrawRect(image, new Color(.09f, .13f, .17f));
            Color gui = GUI.color;
            GUI.color = light.tint;
            if (light.texture != null) GUI.DrawTexture(image, light.texture, ScaleMode.ScaleToFit, true);
            else
            {
                var glyph = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { fontSize = 20, normal = { textColor = Color.white } };
                GUI.Label(image, AtmosphereIcons[(int)light.shape], glyph);
            }
            GUI.color = gui;
            if (selected) EditorGUI.DrawRect(new Rect(image.x, image.yMax, image.width, 2), AtmosphereSelectedGuide);
            GUI.Label(new Rect(rect.x + 4, image.yMax + 2, rect.width - 8, 15), light.label + suffix, EditorStyles.miniLabel);
            return clicked;
        }

        private static TerrainAtmosphereFields ToggleAtmosphereLightField(string label, TerrainAtmosphereFields fields,
            TerrainAtmosphereFields field) => EditorGUILayout.Toggle(label, (fields & field) != 0) ? fields | field : fields & ~field;

        private static bool FiniteAtmosphereVector(Vector2 value) => float.IsFinite(value.x) && float.IsFinite(value.y);

        private void SelectAtmosphereLight(TerrainAtmosphereLight light)
        {
            atmosphereLightId = light?.id;
            atmospherePage = AtmospherePage.Lights;
            if (light == null) atmosphereSolo = false;
            RefreshAtmospherePreview();
        }

        private void DrawAtmosphereLamp(TerrainAtmosphereLight light)
        {
            using var section = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            GUILayout.Label("实际 OSLight 照明", EditorStyles.boldLabel);
            var lamp = light.lamp ?? new TerrainAtmosphereLamp();
            var kind = (TerrainAtmosphereLampKind)EditorGUILayout.Popup("灯的归属", (int)lamp.kind, AtmosphereLampLabels);
            if (kind != lamp.kind)
                WriteAtmosphere("设定关联灯归属", () =>
                {
                    light.lamp = lamp;
                    lamp.kind = kind;
                    if (kind == TerrainAtmosphereLampKind.External) lamp.externalId = lamp.externalScenePath = null;
                });
            if (kind == TerrainAtmosphereLampKind.None) return;

            var existing = SideViewAtmosphereLights.FindExternal(root, lamp);
            if (kind == TerrainAtmosphereLampKind.External)
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                {
                    var next = (SideViewAceLight)EditorGUILayout.ObjectField("本场 OSLight 灯", existing, typeof(SideViewAceLight), true);
                    if (next != existing)
                    {
                        if (next == null || BindAtmosphereSceneLamp(next))
                            WriteAtmosphere("关联场景现有灯", () =>
                            {
                                lamp.externalId = next != null ? next.AtmosphereId : null;
                                lamp.externalScenePath = next != null ? next.AtmosphereSourceScene : null;
                            });
                    }
                    using (new EditorGUI.DisabledScope(existing == null))
                        if (GUILayout.Button("采用为地图自有灯"))
                            WriteAtmosphere("采用外部灯参数", () => light.lamp = SideViewAtmosphereLights.Capture(existing, root));
                }
                if (!string.IsNullOrEmpty(lamp.externalId) && existing == null)
                    EditorGUILayout.HelpBox("此灯未随地图继承。当前场没有可核验的同源灯。", MessageType.Warning);
            }

            EditorGUI.BeginChangeCheck();
            bool enabled = EditorGUILayout.Toggle("启用实际照明", lamp.enabled);
            var groups = (SideViewAceLightGroups)(EditorGUILayout.Popup("受光对象",
                Mathf.Clamp((int)lamp.groups - 1, 0, 2), AtmosphereLampGroupLabels) + 1);
            bool follow = EditorGUILayout.Toggle("位置与方向跟随光雾", lamp.followTransform);
            bool linkSize = EditorGUILayout.Toggle("灯大小联动光雾", lamp.linkSize);
            bool linkTint = EditorGUILayout.Toggle("灯色联动光雾", lamp.linkTint);
            bool linkOpacity = EditorGUILayout.Toggle("灯强跟随光雾不透明度", lamp.linkOpacity);
            float weight = EditorGUILayout.Slider("可见光雾读取灯强的权重", lamp.modulationWeight, 0, 1);
            float limit = EditorGUILayout.FloatField("灯强调制上限", lamp.modulationLimit);
            Vector2 size = lamp.size, at = lamp.localPosition;
            float intensity = lamp.intensity, rotation = lamp.localRotation;
            float falloff = lamp.falloff, innerScale = lamp.innerScale, edgeOffset = lamp.edgeOffset, emission = lamp.emission;
            Color ambient = lamp.ambient, bright = lamp.bright, highlight = lamp.highlight;
            Texture2D mask = lamp.mask;

            if (kind == TerrainAtmosphereLampKind.Managed)
            {
                intensity = EditorGUILayout.Slider("实际灯强", lamp.intensity, 0, 4);
                if (!linkSize) size = EditorGUILayout.Vector2Field("灯的作用尺寸", lamp.size);
                if (!follow)
                {
                    at = EditorGUILayout.Vector2Field("灯的地图局部位置", lamp.localPosition);
                    rotation = EditorGUILayout.FloatField("灯的旋转", lamp.localRotation);
                }
                atmosphereLampAdvanced = EditorGUILayout.Foldout(atmosphereLampAdvanced, "光色通道与遮罩", true);
                if (atmosphereLampAdvanced)
                {
                    ambient = EditorGUILayout.ColorField(new GUIContent("基础光"), lamp.ambient, true, true, true);
                    bright = EditorGUILayout.ColorField(new GUIContent("亮部光"), lamp.bright, true, true, true);
                    highlight = EditorGUILayout.ColorField(new GUIContent("高光"), lamp.highlight, true, true, true);
                    mask = (Texture2D)EditorGUILayout.ObjectField("实际灯的遮罩", lamp.mask, typeof(Texture2D), false);
                    falloff = EditorGUILayout.Slider("衰减", lamp.falloff, .1f, 10f);
                    innerScale = EditorGUILayout.Slider("内部尺度", lamp.innerScale, .1f, 10f);
                    edgeOffset = EditorGUILayout.Slider("边缘位移", lamp.edgeOffset, 0, 2);
                    emission = EditorGUILayout.Slider("自发光", lamp.emission, 0, 1);
                }
            }
            if (EditorGUI.EndChangeCheck())
                WriteAtmosphere("调整关联实际照明", () =>
                {
                    lamp.enabled = enabled;
                    lamp.groups = groups;
                    lamp.followTransform = follow;
                    lamp.linkSize = linkSize;
                    lamp.linkTint = linkTint;
                    lamp.linkOpacity = linkOpacity;
                    lamp.modulationWeight = weight;
                    if (float.IsFinite(limit)) lamp.modulationLimit = Mathf.Max(0, limit);
                    if (FiniteAtmosphereVector(size)) lamp.size = Vector2.Max(size, Vector2.one * .01f);
                    if (FiniteAtmosphereVector(at)) lamp.localPosition = at;
                    if (float.IsFinite(rotation)) lamp.localRotation = rotation;
                    lamp.intensity = intensity;
                    lamp.ambient = ambient;
                    lamp.bright = bright;
                    lamp.highlight = highlight;
                    lamp.mask = mask;
                    lamp.falloff = falloff;
                    lamp.innerScale = innerScale;
                    lamp.edgeOffset = edgeOffset;
                    lamp.emission = emission;
                });
        }

        private bool BindAtmosphereSceneLamp(SideViewAceLight lamp)
        {
            if (lamp.gameObject.scene != root.gameObject.scene || string.IsNullOrEmpty(lamp.gameObject.scene.path))
            {
                status = "请选择当前已保存场景中的 OSLight 灯。";
                return false;
            }
            var compared = AtmosphereCamera?.LightMapOwner;
            if (compared == null || !compared.IsAuthoredAtmosphereSource(lamp))
            {
                status = "请选择已经登记在当前 OSLight 灯表中的灯。";
                return false;
            }
            Undo.RecordObject(lamp, "登记氛围灯身份");
            lamp.EnsureAtmosphereId();
            PrefabUtility.RecordPrefabInstancePropertyModifications(lamp);
            EditorUtility.SetDirty(lamp);
            EditorSceneManager.MarkSceneDirty(lamp.gameObject.scene);
            return true;
        }

        private void DrawAtmosphereRegions(TerrainAtmosphere atmosphere)
        {
            var regions = atmosphere.regions.Where(item => item != null).ToArray();
            if (regions.Length == 0)
            {
                EditorGUILayout.HelpBox("用 Scene 的「绘范围」框选角色补偿发生变化的位置。", MessageType.Info);
                return;
            }
            var region = SelectedAtmosphereRegion;
            int index = Array.IndexOf(regions, region);
            int next = EditorGUILayout.Popup("局部范围", index, regions.Select(item => item.label).ToArray());
            if (next >= 0 && next != index)
            {
                region = regions[next];
                atmosphereRegionId = region.id;
                SceneView.RepaintAll();
            }
            if (region == null)
            {
                GUILayout.Label("从列表或 Scene 选择一个范围。", EditorStyles.wordWrappedMiniLabel);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("定位")) FrameAtmosphereRegion(region);
                if (GUILayout.Button("复制"))
                {
                    var copy = region.CopyAsNew();
                    copy.label += " 副本";
                    copy.bounds.position += Vector2.right * .5f;
                    WriteAtmosphere("复制氛围范围", () => atmosphere.regions.Add(copy));
                    atmosphereRegionId = copy.id;
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("移除"))
                {
                    WriteAtmosphere("移除氛围范围", () => atmosphere.regions.Remove(region));
                    atmosphereRegionId = null;
                    GUIUtility.ExitGUI();
                }
            }

            EditorGUI.BeginChangeCheck();
            string label = EditorGUILayout.DelayedTextField("名称", region.label);
            Rect bounds = EditorGUILayout.RectField("范围（地图局部）", region.bounds);
            float feather = EditorGUILayout.DelayedFloatField("边界羽化（世界单位）", region.feather);
            int priority = EditorGUILayout.DelayedIntField("重叠优先级", region.priority);
            bool controls = EditorGUILayout.Toggle("基础光区域", region.controlsBaseLight);
            var preset = region.baseLightPreset;
            var world = region.worldBase;
            var character = region.characterBase;
            if (controls)
            {
                preset = (TerrainAtmosphereTheme)EditorGUILayout.ObjectField("基础光预设（氛围主题）", preset, typeof(TerrainAtmosphereTheme), false);
                using (new EditorGUI.DisabledScope(preset))
                {
                    world = EditorGUILayout.ColorField(new GUIContent("场景基础光"), preset ? preset.regionWorld : world, true, false, true);
                    character = EditorGUILayout.ColorField(new GUIContent("角色基础光"), preset ? preset.regionCharacter : character, true, false, true);
                }
            }
            var fields = region.overrides;
            var compensation = DrawAtmosphereCompensation(region.compensation, MapAtmosphereDefaults(atmosphere), ref fields, true);
            if (EditorGUI.EndChangeCheck())
                WriteAtmosphere("调整局部氛围范围", () =>
                {
                    region.label = label;
                    if (ValidBackgroundRect(bounds)) region.bounds = bounds;
                    if (float.IsFinite(feather)) region.feather = Mathf.Max(0, feather);
                    region.priority = priority;
                    region.controlsBaseLight = controls;
                    region.baseLightPreset = preset;
                    region.worldBase = world;
                    region.characterBase = character;
                    region.compensation = compensation;
                    region.overrides = fields;
                });
            var point = AtmosphereProbePoint();
            GUILayout.Label($"当前取样权重 {region.Weight(point):0.###}　颜色来自 {atmosphere.SourceAt(point, TerrainAtmosphereFields.Tint)}",
                EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawAtmosphereLayerLinks(TerrainLayer layer)
        {
            var data = map?.atmosphere;
            if (data?.enabled != true || layer.Id != TerrainMap.DefaultLayerId(layer.kind)) return;
            TerrainAtmosphereSpace? space = layer.kind switch
            {
                TerrainLayerKind.Far => TerrainAtmosphereSpace.Far,
                TerrainLayerKind.Atmosphere => TerrainAtmosphereSpace.Behind,
                TerrainLayerKind.Foreground => TerrainAtmosphereSpace.Front,
                _ => null
            };
            if (!space.HasValue) return;
            foreach (var light in data.lights.Where(item => item != null && item.space == space.Value))
            {
                if (!GUILayout.Button($"氛围 · {light.label}", EditorStyles.miniButton)) continue;
                ChangeWorkshopPage(AtmosphereTab);
                SelectAtmosphereLight(light);
                FrameAtmosphereLight(light);
                GUIUtility.ExitGUI();
            }
        }
    }
}
