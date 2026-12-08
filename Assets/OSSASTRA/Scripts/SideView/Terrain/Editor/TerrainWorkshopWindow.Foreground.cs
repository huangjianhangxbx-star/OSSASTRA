/* 近镜前景作者页。用图片选择构图素材，按区保存局部生成规则和手调记录。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private enum ForegroundTool { Select, Place, Area, Axis, Anchor, Blank }
        private static readonly string[] ForegroundPresets = { "顶部垂挂", "底部簇群", "侧向大结构" };
        private static readonly string[] ForegroundTools = { "选取 / 移动", "手摆一件", "画构图区", "画挂接轴", "放结构锚点", "画留白" };
        private string foregroundRegionId, foregroundLayerId, foregroundPieceKey;
        private TerrainForegroundPreset newForegroundPreset;
        private ForegroundTool foregroundTool;
        private TerrainArt foregroundArt;
        private bool foregroundSceneTools = true, foregroundOnlyCurrent = true, showForegroundArt, showForegroundPieces;
        private bool showForegroundEdits, showForegroundRules, replaceForegroundArt;
        private Vector2 foregroundArtScroll, foregroundPieceScroll;

        private TerrainForeground ForegroundData => map?.foreground;
        private TerrainForegroundRegion CurrentForegroundRegion => ForegroundData?.regions
            .FirstOrDefault(region => region != null && region.id == foregroundRegionId) ??
            ForegroundData?.regions.FirstOrDefault(region => region != null);
        private TerrainLayer ForegroundLayer
        {
            get
            {
                var region = CurrentForegroundRegion;
                var current = map?.Layer(region?.layerId ?? foregroundLayerId);
                return current?.kind == TerrainLayerKind.Foreground ? current :
                    map?.layers.FirstOrDefault(layer => layer?.kind == TerrainLayerKind.Foreground &&
                        layer.spaceMode == TerrainSpaceMode.TrueDepth && layer.localDepth < 0) ??
                    map?.Layer(TerrainLayerKind.Foreground);
            }
        }
        private IEnumerable<TerrainPart> ForegroundPieces => result?.Parts.Where(part =>
            !string.IsNullOrEmpty(part.ForegroundRegionId) && part.LayerId == ForegroundLayer?.Id) ??
            Enumerable.Empty<TerrainPart>();
        private TerrainPart SelectedForegroundPiece => string.IsNullOrEmpty(foregroundPieceKey) ? null :
            ForegroundPieces.FirstOrDefault(part => part.Key == foregroundPieceKey);
        private bool CanEditForeground => CanEdit && !root.frozen;
        private bool CanEditForegroundLayer => CanEditForeground && ForegroundLayer != null &&
            IsUniqueLayer(ForegroundLayer) && !ForegroundLayer.locked;

        public static void OpenForeground(TerrainWorkshopRoot next)
        {
            var window = Open();
            window.Connect(next);
            window.ChangeWorkshopPage(ForegroundTab);
        }

        private void ResetForegroundSelection()
        {
            CancelForegroundGesture();
            foregroundRegionId = foregroundLayerId = foregroundPieceKey = null;
            foregroundArt = null;
            replaceForegroundArt = false;
            foregroundTool = ForegroundTool.Select;
            ClearForegroundDraft();
        }

        private void DrawForegroundPanel()
        {
            var data = ForegroundData;
            var region = CurrentForegroundRegion;
            var layer = ForegroundLayer;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(region == null ? "近镜头前景" :
                    region.label + " · " + ForegroundPresets[(int)region.preset], EditorStyles.boldLabel);
                if (layer != null)
                {
                    string space = layer.spaceMode == TerrainSpaceMode.TrueDepth ? $"Z {layer.DisplayDepth(false):0.##}" :
                        layer.spaceMode == TerrainSpaceMode.LegacyParallax ? $"视差 {layer.parallax:0.##}" : "游玩平面";
                    using var row = new EditorGUILayout.HorizontalScope();
                    GUILayout.Label($"{layer.label} · {space} · {FocusNames[(int)layer.DisplayFocus(false)]} · 顺序 {layer.order} · 受光 {layer.light:0.##}", EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("图层参数", GUILayout.Width(70)))
                    {
                        ChangeWorkshopPage(LayersTab);
                        FocusSceneLayer(layer);
                        GUIUtility.ExitGUI();
                    }
                }
                else EditorGUILayout.HelpBox("请先在图层页建立一个前景层。", MessageType.Info);
                using (new EditorGUI.DisabledScope(!CanEditForeground))
                {
                    bool enabled = EditorGUILayout.ToggleLeft("启用本图近镜头前景", data?.enabled == true);
                    if (enabled != (data?.enabled == true))
                    {
                        Edit("更改本图近镜头前景启用状态", () =>
                        {
                            map.foreground ??= new TerrainForeground();
                            map.foreground.enabled = enabled;
                        });
                        GUIUtility.ExitGUI();
                    }
                }
            }
            if (data?.enabled != true || layer == null) return;
            DrawForegroundCameraPanel();
            using (new EditorGUI.DisabledScope(!CanEditForeground))
            {
                DrawForegroundRegions(data, region, layer);
                if (region == null) return;
                DrawForegroundTools(region);
                DrawForegroundIssues(region);
                DrawForegroundMaterialGallery(data, region, layer);
                DrawForegroundPieceGallery(region);
                DrawForegroundSelection(data, region);
                DrawForegroundRecords(region);
            }
        }

        private void DrawForegroundRegions(TerrainForeground data, TerrainForegroundRegion region, TerrainLayer layer)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var regions = data.regions.Where(item => item != null).ToArray();
            DrawForegroundRegionCards(regions, region);
            using (new EditorGUILayout.HorizontalScope())
            {
                newForegroundPreset = (TerrainForegroundPreset)EditorGUILayout.Popup((int)newForegroundPreset, ForegroundPresets);
                using (new EditorGUI.DisabledScope(!CanEditForegroundLayer))
                    if (GUILayout.Button("新增构图区", GUILayout.Width(92)))
                    {
                        var next = new TerrainForegroundRegion
                        {
                            label = ForegroundPresets[(int)newForegroundPreset],
                            preset = newForegroundPreset,
                            layerId = layer.Id,
                            bounds = default,
                            axisStart = default,
                            axisEnd = default
                        };
                        Edit("新增近镜前景构图区", () => data.regions.Add(next));
                        ClearForegroundDraft();
                        foregroundRegionId = next.id;
                        foregroundPieceKey = null;
                        foregroundSceneTools = true;
                        foregroundTool = next.preset == TerrainForegroundPreset.Hanging ? ForegroundTool.Axis :
                            next.preset == TerrainForegroundPreset.Clusters ? ForegroundTool.Area : ForegroundTool.Anchor;
                        GUIUtility.ExitGUI();
                    }
            }

            var layers = map.layers.Where(item => item?.kind == TerrainLayerKind.Foreground && IsUniqueLayer(item)).ToArray();
            if (layers.Length > 0)
            {
                int selected = EditorGUILayout.Popup("输出层", Array.IndexOf(layers, layer), layers.Select(item => item.label).ToArray());
                if (selected >= 0 && layers[selected] != layer)
                {
                    string id = layers[selected].Id;
                    if (region == null) foregroundLayerId = id;
                    else if (!layer.locked) EditForegroundRegion(region, "调整近镜前景输出层", () => region.layerId = id);
                    foregroundPieceKey = null;
                    ClearForegroundDraft();
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
            }
            if (region == null) return;
            using var disabled = new EditorGUI.DisabledScope(!CanEditForegroundLayer);
            showForegroundRules = EditorGUILayout.Foldout(showForegroundRules, "本区布置参数", true);
            if (!showForegroundRules) return;
            EditorGUI.BeginChangeCheck();
            string label = EditorGUILayout.DelayedTextField("构图区名称", region.label);
            bool enabled = EditorGUILayout.ToggleLeft("显示本区", region.enabled);
            int seed = EditorGUILayout.DelayedIntField("本区种子", region.seed);
            float cell = TerrainScale.Cell(map);
            float spacing = region.preset == TerrainForegroundPreset.Structure ? region.spacing :
                Mathf.Clamp(EditorGUILayout.DelayedFloatField("簇间距（世界单位）", region.spacing * cell) / cell, .2f, 100);
            int count = region.preset == TerrainForegroundPreset.Structure ? region.clusterCount :
                Mathf.Clamp(EditorGUILayout.DelayedIntField("每簇最多", region.clusterCount), 1, 8);
            float density = region.preset == TerrainForegroundPreset.Structure ? region.density :
                EditorGUILayout.Slider("充实程度", region.density, 0, 1);
            var scale = EditorGUILayout.Vector2Field("大小范围（最小 / 最大）", region.scaleRange);
            if (EditorGUI.EndChangeCheck() && float.IsFinite(spacing) && float.IsFinite(scale.x) && float.IsFinite(scale.y))
                EditForegroundRegion(region, "调整近镜前景布置", () =>
                {
                    if (!string.IsNullOrWhiteSpace(label)) region.label = label;
                    region.enabled = enabled; region.seed = seed;
                    region.spacing = spacing; region.clusterCount = count; region.density = density;
                    region.scaleRange = new Vector2(Mathf.Clamp(scale.x, .1f, 6), Mathf.Clamp(scale.y, Mathf.Clamp(scale.x, .1f, 6), 8));
                });
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("重算本区")) RefreshFrom(true, () => TerrainAssembly.SolveForegroundRegion(map, result, region.id));
                if (GUILayout.Button("删除构图区") && EditorUtility.DisplayDialog("删除近镜前景构图区",
                    $"删除「{region.label}」及其留白和手调，可撤销。", "删除", "取消"))
                {
                    EditForegroundRegion(region, "删除近镜前景构图区", () => data.regions.Remove(region));
                    foregroundRegionId = foregroundPieceKey = null;
                    ClearForegroundDraft();
                    GUIUtility.ExitGUI();
                }
            }
        }

        private void DrawForegroundRegionCards(TerrainForegroundRegion[] regions, TerrainForegroundRegion current)
        {
            if (regions.Length == 0) return;
            const float width = 112;
            int columns = Mathf.Max(1, Mathf.FloorToInt((EditorGUIUtility.currentViewWidth - 64) / (width + 7)));
            for (int start = 0; start < regions.Length; start += columns)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                foreach (var region in regions.Skip(start).Take(columns))
                {
                    using var card = new EditorGUILayout.VerticalScope(GUILayout.Width(width));
                    var picture = GUILayoutUtility.GetRect(width, 47, GUILayout.Width(width));
                    var representative = result?.Parts.FirstOrDefault(part => part.ForegroundRegionId == region.id && part.Art?.Image != null)?.Art;
                    if (representative != null) TerrainWorkshopShelf.DrawArt(picture, representative, false, 0);
                    else GUI.Box(picture, ForegroundPresets[(int)region.preset], EditorStyles.helpBox);
                    if (region == current)
                        EditorGUI.DrawRect(new Rect(picture.x, picture.yMax - 2, picture.width, 2), Color.cyan);
                    var tooltip = region.label + " · " + ForegroundPresets[(int)region.preset];
                    bool imageClicked = GUI.Button(picture, new GUIContent("", tooltip), GUIStyle.none);
                    bool captionClicked = GUILayout.Button(new GUIContent(region.label, tooltip), EditorStyles.miniButton, GUILayout.Width(width));
                    if ((!imageClicked && !captionClicked) || current == region) continue;
                    CancelForegroundGesture();
                    ClearForegroundDraft();
                    foregroundRegionId = region.id;
                    foregroundPieceKey = null;
                    foregroundTool = ForegroundTool.Select;
                    SceneView.RepaintAll();
                    GUIUtility.ExitGUI();
                }
                GUILayout.FlexibleSpace();
            }
        }

        private void DrawForegroundTools(TerrainForegroundRegion region)
        {
            using var edit = new EditorGUI.DisabledScope(!CanEditForegroundLayer);
            foregroundSceneTools = EditorGUILayout.ToggleLeft("启用 Scene 前景工具", foregroundSceneTools);
            var tools = region.preset switch
            {
                TerrainForegroundPreset.Hanging => new[] { ForegroundTool.Select, ForegroundTool.Place, ForegroundTool.Axis, ForegroundTool.Blank },
                TerrainForegroundPreset.Clusters => new[] { ForegroundTool.Select, ForegroundTool.Place, ForegroundTool.Area, ForegroundTool.Blank },
                _ => new[] { ForegroundTool.Select, ForegroundTool.Place, ForegroundTool.Anchor, ForegroundTool.Blank }
            };
            int selected = GUILayout.Toolbar(Array.IndexOf(tools, foregroundTool), tools.Select(tool => ForegroundTools[(int)tool]).ToArray());
            if (selected >= 0 && tools[selected] != foregroundTool)
            {
                CancelForegroundGesture();
                ClearForegroundDraft();
                foregroundSceneTools = true;
                foregroundTool = tools[selected];
                SceneView.RepaintAll();
            }
            if (foregroundTool == ForegroundTool.Select)
                foregroundOnlyCurrent = EditorGUILayout.ToggleLeft("只选当前构图区", foregroundOnlyCurrent);
            GUILayout.Label(foregroundTool switch
            {
                ForegroundTool.Axis => "在 Scene 从挂接轴的一端拖向另一端。",
                ForegroundTool.Area => "在 Scene 框选簇群区域。框底作为落点基准。",
                ForegroundTool.Anchor => "在 Scene 点击放一处大结构锚点。可先选图，或由本区候选决定。",
                ForegroundTool.Place => "先在素材中选一张图，再在 Scene 点击摆放。",
                ForegroundTool.Blank => "在 Scene 框选希望保留游玩视窗的位置。",
                _ => "只拾取当前前景层。点击选中图件，拖动可移动，Esc 取消。"
            }, EditorStyles.wordWrappedMiniLabel);
            DrawForegroundDraft(region);
        }

        private void DrawForegroundIssues(TerrainForegroundRegion region)
        {
            var issues = result?.Issues.Where(issue => issue.ForegroundRegionId == region.id).ToArray();
            if (issues == null || issues.Length == 0) return;
            void ShowIssue(TerrainIssue issue)
            {
                var point = issue.Position;
                var plane = TerrainWorkshopBake.DisplayPlane(root.transform, ForegroundLayer, false);
                SceneView.lastActiveSceneView?.Frame(new Bounds(plane.MultiplyPoint3x4(point), Vector3.one * 2), false);
            }
            foreach (var issue in issues.Take(4))
                if (GUILayout.Button(issue.Message, EditorStyles.miniButton)) ShowIssue(issue);
            if (issues.Length > 4)
                GUILayout.Label($"本区另有 {issues.Length - 4} 项提示。", EditorStyles.miniLabel);
        }

        private void EditForegroundRegion(TerrainForegroundRegion region, string actionLabel, Action apply)
        {
            if (!CanEditForegroundLayer) return;
            EditRegion(actionLabel, apply, () => TerrainAssembly.SolveForegroundRegion(map, result, region.id));
        }

        private TerrainForegroundMaterial FindForegroundMaterial(TerrainArt art)
            => ForegroundData?.materials.FirstOrDefault(item => item != null && item.art == art);

        private static TerrainForegroundUse ForegroundUse(TerrainForegroundPreset preset) => preset switch
        {
            TerrainForegroundPreset.Hanging => TerrainForegroundUse.Hanging,
            TerrainForegroundPreset.Clusters => TerrainForegroundUse.Clusters,
            _ => TerrainForegroundUse.Structure
        };
    }
}
