using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private const int BackgroundTab = 6;
        private enum BackgroundTool { Select, Region, Opening, Allow, Blank, Landmark }
        private enum BackgroundThemeArtRole { Walls, Columns, Distant, Landmark, LandmarkParts }
        private enum BackgroundArtPicker { Closed, Add, Replace }
        private static readonly string[] NearThemeArtLabels = { "后壁", "柱列" };
        private static readonly string[] FarThemeArtLabels = { "远处轮廓", "共享巨构主图", "共享巨构配件" };
        private int backgroundThemeSlot, backgroundThemeArtIndex = -1;
        private BackgroundArtPicker backgroundThemePicker;
        private Vector2 themeArtScroll, themePickerScroll, backgroundReplacementScroll;
        private TerrainArt[] backgroundProjectArt;
        private static readonly string[] BackgroundPresets = { "通道", "大厅", "竖井" };
        private static readonly string[] NearTools = { "选取 / 移动", "画构图区", "画背墙开口", "画允许区", "画留白" };
        private static readonly string[] FarTools = { "选取 / 移动", "放共享巨构" };
        private BackgroundTool backgroundTool;
        private TerrainBackgroundPreset newBackgroundPreset;
        private bool farBackground, showBackgroundArt, showBackgroundGeometry, showBackgroundEdits, showBackgroundReplacement;
        private string backgroundRegionId, backgroundPieceKey, backgroundLandmarkId;
        private int backgroundControl, backgroundPiecePage;
        private Vector2 backgroundDown, backgroundPointer;
        private Vector2 backgroundScreenDown;
        private bool backgroundDragged;
        private TerrainLayer BackgroundLayer => map.Layer(farBackground ? TerrainLayerKind.Far : TerrainLayerKind.Near);
        private TerrainBackgroundRegion BackgroundRegion => map.background?.regions.FirstOrDefault(r => r != null && r.id == backgroundRegionId);
        private TerrainBackgroundLandmark BackgroundLandmark => map.background?.landmarks.FirstOrDefault(l => l != null && l.id == backgroundLandmarkId);
        private TerrainPart BackgroundPiece => backgroundPieceKey == null ? null :
            result?.Parts.FirstOrDefault(p => p.Key == backgroundPieceKey && !string.IsNullOrEmpty(p.BackgroundRegionId));

        private void ResetBackgroundSelection()
        {
            backgroundRegionId = null;
            backgroundTool = BackgroundTool.Select;
            ClearBackgroundPiece();
            ResetBackgroundThemeGallery();
        }

        private void ClearBackgroundPiece()
        {
            backgroundPieceKey = backgroundLandmarkId = null;
            showBackgroundReplacement = false;
        }

        [MenuItem("OSSASTRA/地形工坊/打开连续岩洞背景样板")]
        private static void OpenBackgroundWorkshop()
        {
            var window = Open();
            window.Guard(window.OpenBackgroundStudy);
        }

        private void OpenBackgroundStudy()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            string path = TerrainWorkshopScenes.ExampleScene;
            var scene = SceneManager.GetActiveScene();
            if (scene.path != path)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            Connect(TerrainWorkshopScenes.Find(scene));
            tab = BackgroundTab;
            scroll = Vector2.zero;
            Repaint();
        }

        private void DrawBackgroundPanel()
        {
            var data = map.background;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("当前正在试玩。退出 Play 后即可在本图放置或编辑背景。", MessageType.Info);
            using var mapDisabled = new EditorGUI.DisabledScope(!CanEdit || root.frozen);
            if (data?.enabled != true)
            {
                if (GUILayout.Button("为当前地图启用连续背景"))
                    Edit("启用连续背景", () => { map.background ??= new TerrainBackground(); map.background.enabled = true; });
                return;
            }

            var theme = (TerrainBackgroundTheme)EditorGUILayout.ObjectField("本图背景主题", data.theme, typeof(TerrainBackgroundTheme), false);
            if (theme != data.theme)
            {
                Edit("更换本图背景主题", () => data.theme = theme);
                ResetBackgroundThemeGallery();
            }
            bool hasMeshBackground = map.UsesMesh(TerrainLayerKind.Near) || map.UsesMesh(TerrainLayerKind.Far);
            if (theme == null && !hasMeshBackground)
            {
                EditorGUILayout.HelpBox("选择背景主题后，可以在 Scene 拖出通道、大厅和竖井。", MessageType.Info);
                return;
            }
            if (backgroundRegionId == null || BackgroundRegion == null)
                backgroundRegionId = data.regions.FirstOrDefault(r => r != null)?.id;

            if (theme != null) DrawBackgroundDepths(theme);
            if (theme == null && !map.UsesMesh(BackgroundLayer?.kind ?? TerrainLayerKind.Near))
                farBackground = map.UsesMesh(TerrainLayerKind.Far);
            int side = GUILayout.Toolbar(farBackground ? 1 : 0, new[] { "近背景 · 后壁与柱列", "远背景 · 轮廓与共享巨构" });
            if ((side == 1) != farBackground)
            {
                CancelBackgroundGesture();
                farBackground = side == 1;
                backgroundPiecePage = 0;
                ResetBackgroundThemeGallery();
                backgroundTool = BackgroundTool.Select;
                ClearBackgroundPiece();
                SceneView.RepaintAll();
            }
            if (BackgroundRegion == null)
            {
                EditorGUILayout.HelpBox("本图还没有构图区。可按当前游戏镜头生成一块通道背景，也可在 Scene 自定范围。", MessageType.Info);
                using (new EditorGUI.DisabledScope(!CanDrawBackgroundRegion()))
                {
                    if (GUILayout.Button("在游戏镜头内生成第一块背景") && CreateFirstBackgroundInGameView())
                        GUIUtility.ExitGUI();
                    if (GUILayout.Button("在 Scene 框选构图区"))
                        BeginBackgroundRegionDrawing();
                }
                if (CanEdit && !root.frozen && !CanDrawBackgroundRegion())
                    EditorGUILayout.HelpBox("请在「图层」页确认近、远背景层都已解锁，并显示近背景层。", MessageType.Info);
            }
            var layer = BackgroundLayer;
            if (layer == null)
            {
                EditorGUILayout.HelpBox("地图中缺少此背景层，请检查图层配置。", MessageType.Warning);
                return;
            }
            EditorGUILayout.LabelField($"{layer.label}   ·   Z {layer.DisplayDepth(false):0.##}   ·   排序 {layer.order}", EditorStyles.miniLabel);
            if (layer.locked || !map.Visible(layer) || !IsLayerShown(layer.kind,layer.Id))
                EditorGUILayout.HelpBox("目标层已锁定或隐藏，可在「图层」页恢复编辑。", MessageType.Info);
            using var layerDisabled = new EditorGUI.DisabledScope(layer.locked || !map.Visible(layer) || !IsLayerShown(layer.kind,layer.Id));

            DrawBackgroundRegionChoice(data);
            if (layer.presentation == TerrainPresentation.Mesh3D)
            {
                DrawMeshBackgroundControls(layer);
                return;
            }
            if (theme == null) return;
            int toolIndex = farBackground ? (backgroundTool == BackgroundTool.Landmark ? 1 : 0) : (int)backgroundTool;
            int next = GUILayout.Toolbar(toolIndex, farBackground ? FarTools : NearTools);
            if (next != toolIndex)
            {
                CancelBackgroundGesture();
                backgroundTool = farBackground && next == 1 ? BackgroundTool.Landmark : (BackgroundTool)next;
                if (backgroundTool != BackgroundTool.Select) ClearBackgroundPiece();
                SceneView.RepaintAll();
            }
            if (backgroundTool == BackgroundTool.Region)
                newBackgroundPreset = (TerrainBackgroundPreset)GUILayout.Toolbar((int)newBackgroundPreset, BackgroundPresets);
            EditorGUILayout.LabelField(BackgroundToolHint(), EditorStyles.wordWrappedMiniLabel);
            DrawBackgroundSelection(data);
            if (backgroundTool == BackgroundTool.Select) DrawBackgroundRegionPieces();
            if (BackgroundRegion != null)
            {
                var region = BackgroundRegion;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("定位构图区")) FrameBackground(region.bounds, layer);
                    if (GUILayout.Button("重新生成此构图区"))
                    {
                        RefreshFrom(true, () => TerrainAssembly.SolveBackgroundRegion(map, result, region.id));
                        status = $"已重算「{region.label}」";
                    }
                }
                foreach (var warning in result?.Issues.Where(i => i.BackgroundRegionId == region.id).Select(i => i.Message).Distinct() ?? Enumerable.Empty<string>())
                    EditorGUILayout.HelpBox(warning, MessageType.Warning);
                if (!farBackground) DrawBackgroundRanges(region);
            }
            if (farBackground) DrawBackgroundLandmarks(data);
            DrawBackgroundOverrides(data);
            showBackgroundArt = EditorGUILayout.Foldout(showBackgroundArt, "共享主题用料", true);
            if (showBackgroundArt) DrawBackgroundThemeGallery(theme);
        }

        private bool CanEditBackgroundLayer(TerrainLayer layer) =>
            CanEdit && !root.frozen && map.background?.enabled == true && layer != null &&
            (map.background.theme != null || layer.presentation == TerrainPresentation.Mesh3D) &&
            !layer.locked && map.Visible(layer) && IsLayerShown(layer.kind, layer.Id);

        private bool CanDrawBackgroundRegion()
        {
            if (BackgroundLayer?.presentation == TerrainPresentation.Mesh3D) return CanEditBackgroundLayer(BackgroundLayer);
            var far = map?.Layer(TerrainLayerKind.Far);
            return far != null && !far.locked && CanEditBackgroundLayer(map.Layer(TerrainLayerKind.Near));
        }

        private void BeginBackgroundRegionDrawing()
        {
            if (!CanDrawBackgroundRegion()) return;
            CancelBackgroundGesture();
            ClearBackgroundPiece();
            if (BackgroundLayer?.presentation != TerrainPresentation.Mesh3D) farBackground = false;
            backgroundTool = BackgroundTool.Region;
            status = "在 Scene 按住左键拖出背景范围，松开后生成。";
            var view = SceneView.lastActiveSceneView;
            if (view == null) view = GetWindow<SceneView>();
            view.Focus();
            view.Repaint();
            Repaint();
        }

        private bool CreateFirstBackgroundInGameView()
        {
            if (!CanDrawBackgroundRegion() || map.background.regions.Any(r => r != null)) return false;
            var camera = ScaleCamera();
            if (camera == null || !camera.isActiveAndEnabled || camera.cameraType != CameraType.Game || camera.targetTexture != null)
            {
                status = "当前地图没有可用的游戏镜头，可改用「在 Scene 框选构图区」。";
                Repaint();
                return false;
            }
            var plane = EditingPlane(map.Layer(TerrainLayerKind.Near), false);
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 4; i++)
            {
                var ray = camera.ViewportPointToRay(new Vector3(i % 2, i / 2, 0));
                if (!TerrainLayerSpace.TryAuthorPoint(plane, ray, out var point) ||
                    camera.WorldToViewportPoint(plane.MultiplyPoint3x4(point)).z > camera.farClipPlane)
                {
                    status = "当前游戏镜头未完整照到近背景平面，可改用「在 Scene 框选构图区」。";
                    Repaint();
                    return false;
                }
                var cells = point / TerrainScale.Cell(map);
                min = Vector2.Min(min, cells);
                max = Vector2.Max(max, cells);
            }
            var rect = DraggedBackgroundRect(min, max);
            if (!ValidBackgroundRect(rect)) return false;
            CancelBackgroundGesture();
            CreateBackgroundRegion(rect, TerrainBackgroundPreset.Corridor);
            return true;
        }

        private void DrawBackgroundDepths(TerrainBackgroundTheme theme)
        {
            var near = map.Layer(TerrainLayerKind.Near);
            var far = map.Layer(TerrainLayerKind.Far);
            if (near == null || far == null) return;
            bool same = near.spaceMode == TerrainSpaceMode.TrueDepth && far.spaceMode == TerrainSpaceMode.TrueDepth &&
                Mathf.Approximately(near.localDepth, theme.nearDepth) && Mathf.Approximately(far.localDepth, theme.farDepth);
            EditorGUILayout.LabelField($"本图 Z　近 {near.DisplayDepth(false):0.##} ／ 远 {far.DisplayDepth(false):0.##}　　 主题推荐　近 {theme.nearDepth:0.##} ／ 远 {theme.farDepth:0.##}",
                EditorStyles.wordWrappedMiniLabel);
            using var disabled = new EditorGUI.DisabledScope(same || !theme.HasUsableDepths || near.locked || far.locked);
            string label = same ? "本图已采用推荐纵深" : "仅此地图 · 采用近远背景推荐纵深";
            if (!theme.HasUsableDepths) label = "请在主题中设置有效纵深，远背景 Z 应大于近背景 Z";
            else if (near.locked || far.locked) label = "采用主题推荐纵深需先解锁近、远背景层";
            if (GUILayout.Button(label, EditorStyles.miniButton))
            {
                CancelBackgroundGesture();
                Edit("本图近远背景采用推荐纵深", () => theme.ApplyRecommendedDepths(near, far));
            }
        }

        private string BackgroundToolHint()
        {
            switch (backgroundTool)
            {
                case BackgroundTool.Select: return "点下方实景图件缩略图，或在 Scene 点图选中。拖动可移动，Ctrl 点击轮换重叠件。";
                case BackgroundTool.Region: return "在 Scene 拖出新构图区，松开后按所选预设铺设。";
                case BackgroundTool.Landmark: return "在 Scene 按住左键拖出巨构的范围，松开后放置。可单独放置，也可在近背墙开口后从窗内观看。";
                default:
                    if (BackgroundRegion == null) return "先画一个构图区。";
                    if (backgroundTool == BackgroundTool.Opening) return "在所选区内拖出开口，开口同时裁去近背墙和柱列。";
                    return backgroundTool == BackgroundTool.Blank ? "拖出留白，区内的近景和远景普通件在这里让空。" :
                        "拖出普通件可生成的范围，作用于本区近、远背景。";
            }
        }

        private void DrawBackgroundRegionChoice(TerrainBackground data)
        {
            var regions = data.regions.Where(r => r != null).ToArray();
            if (regions.Length == 0) return;
            int current = Array.FindIndex(regions, r => r.id == backgroundRegionId);
            int next = EditorGUILayout.Popup("当前构图区", Mathf.Max(0, current),
                regions.Select(r => $"{r.label}  ·  {r.bounds.width:0.#} × {r.bounds.height:0.#} 格").ToArray());
            if (next != current && next >= 0)
            {
                CancelBackgroundGesture();
                backgroundRegionId = regions[next].id;
                backgroundPiecePage = 0;
                ClearBackgroundPiece();
                SceneView.RepaintAll();
            }
        }

        private void EditBackgroundRegion(TerrainBackgroundRegion region, string label, Action apply)
        {
            EditRegion(label, apply, () => TerrainAssembly.SolveBackgroundRegion(map, result, region.id));
        }

        private void DrawBackgroundRanges(TerrainBackgroundRegion region)
        {
            showBackgroundGeometry = EditorGUILayout.Foldout(showBackgroundGeometry, $"编辑「{region.label}」范围与开口", true);
            if (!showBackgroundGeometry) return;
            var name = EditorGUILayout.DelayedTextField("区名", region.label);
            if (!string.IsNullOrWhiteSpace(name) && name != region.label) EditBackgroundRegion(region, "命名构图区", () => region.label = name);
            int preset = GUILayout.Toolbar((int)region.preset, BackgroundPresets);
            // Changing a preset may extend or detach a continuous column in an adjacent region.
            if (preset != (int)region.preset) Edit("更改构图预设", () => region.preset = (TerrainBackgroundPreset)preset);
            var bounds = EditorGUILayout.RectField("构图区（格）", region.bounds);
            if (bounds != region.bounds && ValidBackgroundRect(bounds)) Edit("调整构图区", () => region.bounds = bounds);
            int seed = EditorGUILayout.DelayedIntField("构图种子", region.seed);
            if (seed != region.seed) EditBackgroundRegion(region, "调整构图种子", () => region.seed = seed);
            DrawBackgroundBoxList(region, "开口", region.openings);
            DrawBackgroundBoxList(region, "允许区", region.allowed);
            DrawBackgroundBoxList(region, "留白", region.blanks);
            if (GUILayout.Button("移除此构图区") && EditorUtility.DisplayDialog("移除构图区", $"移除「{region.label}」及其范围设置？可以撤销。", "移除", "取消"))
            {
                Edit("移除构图区", () => { map.background.regions.Remove(region); map.background.edits.RemoveAll(e => e != null && e.regionId == region.id); });
                ClearBackgroundPiece();
                GUIUtility.ExitGUI();
            }
        }

        private void DrawMeshBackgroundControls(TerrainLayer layer)
        {
            if (GUILayout.Button("在图层中选配和移动模型"))
            {
                tab = LayersTab;
                scroll = Vector2.zero;
                FocusSceneLayer(layer);
                GUIUtility.ExitGUI();
            }
            int index = Mathf.Clamp((int)backgroundTool, 0, NearTools.Length - 1);
            int selected = GUILayout.Toolbar(index, new[] { "查看画面", "画构图区", "画开口", "画允许区", "画留白" });
            if (selected != index || backgroundTool == BackgroundTool.Landmark)
            {
                CancelBackgroundGesture();
                backgroundTool = (BackgroundTool)selected;
                SceneView.RepaintAll();
            }
            if (BackgroundRegion is not TerrainBackgroundRegion region) return;
            if (GUILayout.Button("定位构图区")) FrameBackground(region.bounds, layer);
            DrawBackgroundRanges(region);
        }

        private void DrawBackgroundBoxList(TerrainBackgroundRegion region, string title, List<Rect> boxes)
        {
            for (int i = 0; i < boxes.Count; i++)
            {
                int index = i;
                using var row = new EditorGUILayout.HorizontalScope();
                var box = EditorGUILayout.RectField($"{title} {i + 1}", boxes[i]);
                if (box != boxes[i] && ValidBackgroundRect(box)) EditBackgroundRegion(region, "调整" + title, () => boxes[index] = box);
                if (GUILayout.Button("定位", GUILayout.Width(46))) FrameBackground(boxes[i], map.Layer(TerrainLayerKind.Near));
                if (GUILayout.Button("移除", GUILayout.Width(46)))
                {
                    EditBackgroundRegion(region, "移除" + title, () => boxes.RemoveAt(index));
                    GUIUtility.ExitGUI();
                }
            }
        }

        private static bool ValidBackgroundRect(Rect rect)
            => float.IsFinite(rect.x) && float.IsFinite(rect.y) && float.IsFinite(rect.width) && float.IsFinite(rect.height)
               && rect.width > .001f && rect.height > .001f;

        private void FrameBackground(Rect cells, TerrainLayer layer)
        {
            var scene = SceneView.lastActiveSceneView;
            if (scene == null || root == null || layer == null) return;
            var plane = EditingPlane(layer, false);
            var rect = BackgroundLocal(cells);
            var bounds = new Bounds(plane.MultiplyPoint3x4(rect.min), Vector3.zero);
            bounds.Encapsulate(plane.MultiplyPoint3x4(new Vector2(rect.xMin, rect.yMax)));
            bounds.Encapsulate(plane.MultiplyPoint3x4(rect.max));
            bounds.Encapsulate(plane.MultiplyPoint3x4(new Vector2(rect.xMax, rect.yMin)));
            scene.Frame(bounds, false);
        }

        private Rect BackgroundLocal(Rect cells) => new Rect(cells.position * map.cellSize, cells.size * map.cellSize);

        private void ResetBackgroundThemeGallery()
        {
            backgroundThemeSlot = 0;
            backgroundThemeArtIndex = -1;
            backgroundThemePicker = BackgroundArtPicker.Closed;
            themeArtScroll = themePickerScroll = Vector2.zero;
        }

        private TerrainArt[] BackgroundArtChoices(IEnumerable<TerrainArt> preferred)
        {
            backgroundProjectArt ??= AssetDatabase.FindAssets("t:TerrainArt")
                .Select(guid => AssetDatabase.LoadAssetAtPath<TerrainArt>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(art => art != null && art.Image != null)
                .OrderBy(art => art.name, StringComparer.CurrentCulture)
                .ToArray();
            var library = BackgroundLayer.library ?? BrowserLibrary;
            return preferred.Concat(library?.items ?? Array.Empty<TerrainArt>()).Concat(backgroundProjectArt)
                .Where(art => art != null && art.Image != null).Distinct().ToArray();
        }

        private static TerrainArt[] BackgroundThemeArtItems(TerrainBackgroundTheme theme, BackgroundThemeArtRole role)
        {
            return role switch
            {
                BackgroundThemeArtRole.Walls => theme.walls ?? Array.Empty<TerrainArt>(),
                BackgroundThemeArtRole.Columns => theme.columns ?? Array.Empty<TerrainArt>(),
                BackgroundThemeArtRole.Distant => theme.distant ?? Array.Empty<TerrainArt>(),
                BackgroundThemeArtRole.Landmark => new[] { theme.landmark },
                BackgroundThemeArtRole.LandmarkParts => (theme.landmarkParts ?? Array.Empty<TerrainBackgroundLandmarkPiece>())
                    .Select(part => part?.art).ToArray(),
                _ => Array.Empty<TerrainArt>()
            };
        }

        private void DrawBackgroundThemeGallery(TerrainBackgroundTheme theme)
        {
            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            var labels = farBackground ? FarThemeArtLabels : NearThemeArtLabels;
            int slot = GUILayout.Toolbar(Mathf.Clamp(backgroundThemeSlot, 0, labels.Length - 1), labels);
            if (slot != backgroundThemeSlot)
            {
                ResetBackgroundThemeGallery();
                backgroundThemeSlot = slot;
            }
            var role = (BackgroundThemeArtRole)(slot + (farBackground ? (int)BackgroundThemeArtRole.Distant : 0));
            var items = BackgroundThemeArtItems(theme, role);
            int[] visible = Enumerable.Range(0, items.Length).Where(i => items[i]?.Image != null).ToArray();
            bool selected = visible.Contains(backgroundThemeArtIndex);

            EditorGUILayout.LabelField($"「{theme.name}」 · 引用此主题的地图共用这些图件", EditorStyles.wordWrappedMiniLabel);
            DrawFamilyArtGrid(visible, i => items[i], i => i == backgroundThemeArtIndex, i =>
            {
                backgroundThemeArtIndex = i;
                backgroundThemePicker = BackgroundArtPicker.Closed;
            }, ref themeArtScroll, "这里还没有配置图件。");
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(role == BackgroundThemeArtRole.Landmark && visible.Length > 0))
                    if (GUILayout.Button("添加图件")) OpenThemePicker(BackgroundArtPicker.Add);
                using (new EditorGUI.DisabledScope(!selected))
                {
                    if (GUILayout.Button("换图")) OpenThemePicker(BackgroundArtPicker.Replace);
                    if (GUILayout.Button("移除所选图件")) CommitBackgroundThemeArt(theme, role, backgroundThemeArtIndex, null);
                }
            }
            if (backgroundThemePicker != BackgroundArtPicker.Closed)
            {
                bool replacing = backgroundThemePicker == BackgroundArtPicker.Replace;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(replacing ? "点击缩略图替换所选图件" : "点击缩略图加入候选", EditorStyles.boldLabel);
                    if (GUILayout.Button("关闭选图", GUILayout.Width(86))) backgroundThemePicker = BackgroundArtPicker.Closed;
                }
                var preferred = items.Concat(theme.walls ?? Array.Empty<TerrainArt>())
                    .Concat(theme.columns ?? Array.Empty<TerrainArt>()).Concat(theme.distant ?? Array.Empty<TerrainArt>());
                bool AlreadyUsed(TerrainArt art) => role == BackgroundThemeArtRole.LandmarkParts
                    ? replacing && selected && items[backgroundThemeArtIndex] == art
                    : items.Contains(art);
                using (new EditorGUI.DisabledScope(replacing && !selected))
                    DrawFamilyArtGrid(BackgroundArtChoices(preferred), art => art, AlreadyUsed, art =>
                        CommitBackgroundThemeArt(theme, role, replacing ? backgroundThemeArtIndex : -1, art),
                        ref themePickerScroll, "先在原始素材库收录所需图件。", true);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("定位主题参数")) Selection.activeObject = theme;
                if (GUILayout.Button("按主题重算本图")) { Refresh(true); status = "已按共享主题重算本图。"; }
            }
        }

        private void OpenThemePicker(BackgroundArtPicker mode)
        {
            backgroundThemePicker = mode;
            themePickerScroll = Vector2.zero;
            backgroundProjectArt = null;
        }

        private void CommitBackgroundThemeArt(TerrainBackgroundTheme theme, BackgroundThemeArtRole role, int index, TerrainArt art)
        {
            Undo.RecordObject(theme, "编辑共享背景主题用料");
            if (!UpdateBackgroundThemeArt(theme, role, index, art)) return;
            EditorUtility.SetDirty(theme);
            backgroundThemeArtIndex = art == null ? -1 : index >= 0 ? index
                : BackgroundThemeArtItems(theme, role).Length - 1;
            backgroundThemePicker = BackgroundArtPicker.Closed;
            Refresh(true);
            status = $"已更新「{theme.name}」的共享用料并重算本图，可撤销。";
            GUIUtility.ExitGUI();
        }

        private static bool UpdateBackgroundThemeArt(TerrainBackgroundTheme theme, BackgroundThemeArtRole role, int index, TerrainArt art)
        {
            var items = BackgroundThemeArtItems(theme, role);
            if (index < -1 || index >= items.Length || (index == -1 && art == null) ||
                (index >= 0 && items[index] == art) ||
                (art != null && (art.Image == null ||
                    (role != BackgroundThemeArtRole.LandmarkParts && items.Contains(art))))) return false;

            if (role == BackgroundThemeArtRole.Landmark)
            {
                theme.landmark = art;
                return true;
            }
            if (role == BackgroundThemeArtRole.LandmarkParts)
            {
                var parts = theme.landmarkParts ?? Array.Empty<TerrainBackgroundLandmarkPiece>();
                if (index == -1)
                    theme.landmarkParts = parts.Append(new TerrainBackgroundLandmarkPiece { art = art }).ToArray();
                else if (art == null)
                    theme.landmarkParts = parts.Where((part, i) => i != index).ToArray();
                else if (parts[index] != null)
                    parts[index].art = art;
                else
                    parts[index] = new TerrainBackgroundLandmarkPiece { art = art };
                return true;
            }

            var next = index == -1 ? items.Append(art).ToArray()
                : art == null ? items.Where((item, i) => i != index).ToArray()
                : items.Select((item, i) => i == index ? art : item).ToArray();
            switch (role)
            {
                case BackgroundThemeArtRole.Walls: theme.walls = next; break;
                case BackgroundThemeArtRole.Columns: theme.columns = next; break;
                case BackgroundThemeArtRole.Distant: theme.distant = next; break;
                default: return false;
            }
            return true;
        }
    }
}
