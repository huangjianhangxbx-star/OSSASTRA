/*
 * 原生地形工坊，连接素材校准、Scene 画布、图层和片段检查。
 * 所有提交经同一地图事务并重建派生结果。拖动期间只处理临时副本。
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow : EditorWindow
    {
        private string fxSelectionHint;
        private void OnWorkshopSelectionChanged()
        {
            fxSelectionHint = null;
            if (Selection.objects.Length > 1 && EditorUtility.IsPersistent(Selection.activeObject))
            {
                pieceAsset = null;
                piecePlacement = null;
                pieceSelectionHint = "从 Project 点选一个 Sprite 或预制体";
            }
            else if (Selection.objects.Length == 1 && EditorUtility.IsPersistent(Selection.activeObject))
            {
                var asset = ResolvePieceAsset(Selection.activeObject, out pieceSelectionHint);
                if (pieceAsset != asset) piecePlacement = null;
                pieceAsset = asset;
                if (tab == LayersTab && openFxId != null &&
                    (Selection.activeObject is Sprite || Selection.activeObject is Texture2D))
                {
                    fxSprite = asset as Sprite;
                    fxSelectionHint = pieceSelectionHint;
                }
            }
            Repaint();
        }
        private Sprite fxSprite;
        private TerrainLayer fxPlacement;
        private string openFxId;
        private void DrawLayerFx(TerrainLayer layer)
        {
            var folder = root.ContainerFor(layer.Id + "/fx");
            bool open = openFxId == layer.Id;
            if (EditorGUILayout.Foldout(open, $"FX 子层（{(folder ? folder.childCount : 0)}）", true) != open)
            {
                openFxId = open ? null : layer.Id;
                if (!open) OnWorkshopSelectionChanged();
            }
            if (openFxId != layer.Id) return;
            bool locked = EditorGUILayout.Toggle("锁定 FX 编辑", layer.lockFx);
            if (locked != layer.lockFx)
            {
                Undo.RecordObject(map, "锁定 FX");
                layer.lockFx = locked;
                EditorUtility.SetDirty(map);
            }
            if (folder)
            {
                if (GUILayout.Button(folder.gameObject.activeSelf ? "隐藏整层 FX" : "显示整层 FX"))
                {
                    Undo.RecordObject(folder.gameObject, "切换 FX 显示");
                    folder.gameObject.SetActive(!folder.gameObject.activeSelf);
                }
                if (GUILayout.Button("在 Scene 隔离预览 FX"))
                    SceneVisibilityManager.instance.Isolate(folder.gameObject, true);
                if (GUILayout.Button("退出隔离预览"))
                    SceneVisibilityManager.instance.ExitIsolation();
                if (locked) SceneVisibilityManager.instance.DisablePicking(folder.gameObject,true);
                else if (SceneVisibilityManager.instance.IsPickingDisabled(folder.gameObject))
                    SceneVisibilityManager.instance.EnablePicking(folder.gameObject,true);
            }
            using var disabled = new EditorGUI.DisabledScope(locked);
            bool custom = EditorGUILayout.Toggle("覆盖本层受光", layer.overrideFxLighting);
            float light = custom ? EditorGUILayout.Slider("FX 受光比例", layer.fxLighting, 0, 1) : layer.fxLighting;
            if (custom != layer.overrideFxLighting || light != layer.fxLighting)
                Edit("设置 FX 受光", () => { layer.overrideFxLighting = custom; layer.fxLighting = light; });
            EditorGUILayout.LabelField("新增 FX（从 Project 点选）", fxSprite ? fxSprite.name : "请选择素材");
            if (!string.IsNullOrEmpty(fxSelectionHint)) EditorGUILayout.HelpBox(fxSelectionHint, MessageType.Info);
            using (new EditorGUI.DisabledScope(!fxSprite))
                if (GUILayout.Button(fxPlacement == layer ? "取消放置" : "在 Scene 点击放置 FX"))
                {
                    piecePlacement = null;
                    fxPlacement = fxPlacement == layer ? null : layer;
                }
            if (folder)
                foreach (Transform child in folder)
                    if (child.TryGetComponent<SpriteRenderer>(out var fx)) DrawFxItem(fx, focusedLayerId == layer.Id);
            var legacy = root.GetComponentsInChildren<TerrainSceneDecoration>(true)
                .Where(a => a.AssignedLayer == layer && a.fxContainer && a.fxContainer.childCount > 0).ToArray();
            if (legacy.Length > 0 && GUILayout.Button("将此层旧雾片移入独立 FX"))
            {
                foreach (var anchor in legacy)
                    foreach (var fx in anchor.fxContainer.Cast<Transform>().ToArray())
                        if (fx.TryGetComponent<SpriteRenderer>(out var renderer))
                            PutFx(layer, renderer, anchor.orderOffset + (renderer.sortingOrder < 0 ? -1 : 1));
                GUIUtility.ExitGUI();
            }
        }

        private void PutFx(TerrainLayer layer, SpriteRenderer fx, int offset)
        {
            string key = layer.Id + "/fx";
            var folder = root.ContainerFor(key);
            if (!folder)
            {
                var go = new GameObject(layer.label + " FX");
                SceneManager.MoveGameObjectToScene(go, root.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(go, "创建 FX 子层");
                Undo.SetTransformParent(go.transform, root.transform, false, "归入工坊");
                folder = go.transform;
                Undo.RecordObject(root, "登记 FX 子层");
                root.layerContainers.RemoveAll(entry => entry != null && entry.layerId == key);
                root.layerContainers.Add(new TerrainWorkshopRoot.LayerContainer { layerId = key, parent = folder });
                PrefabUtility.RecordPrefabInstancePropertyModifications(root);
            }
            Undo.SetTransformParent(fx.transform, folder, "移入 FX 子层");
            var member = Undo.AddComponent<TerrainSceneDecoration>(fx.gameObject);
            member.layerFx = true;
            member.orderOffset = offset;
            member.fxDepthOffset = root.transform.InverseTransformPoint(fx.transform.position).z - layer.DecorationDepth(0);
            member.contactShadow.enabled = false;
            member.Bind(root, layer);
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            sceneLayers = null;
        }

        private bool PlaceFx()
        {
            if (fxPlacement == null) return false;
            var layer = fxPlacement;
            if (!CanEdit || !root || root.frozen || tab != LayersTab || openFxId != layer.Id ||
                map.Layer(layer.Id) != layer || layer.locked || layer.lockFx || !fxSprite)
            { fxPlacement = null; return false; }
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            { fxPlacement = null; e.Use(); Repaint(); return true; }
            if (e.alt) return true;
            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            if (e.type != EventType.MouseDown || e.button != 0) return true;
            var plane = new Plane(root.transform.forward, root.transform.TransformPoint(Vector3.forward * layer.DecorationDepth(0)));
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (!plane.Raycast(ray, out var distance)) return true;
            var go = new GameObject(fxSprite.name, typeof(SpriteRenderer));
            SceneManager.MoveGameObjectToScene(go, root.gameObject.scene);
            go.transform.position = ray.GetPoint(distance);
            Undo.RegisterCreatedObjectUndo(go,"放置雾片");
            var fx = go.GetComponent<SpriteRenderer>();
            fx.sprite = fxSprite;
            fx.color = new Color(1,1,1,.25f);
            PutFx(layer, fx, 1);
            fxPlacement = null;
            Selection.activeGameObject = go;
            e.Use();
            Repaint();
            return true;
        }
        private static void DrawFxItem(SpriteRenderer fx, bool focused)
        {
            var t = fx.transform;
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            if (focused && Event.current.type == EventType.Repaint)
                DrawFocusFill(box.rect, true);
            EditorGUILayout.LabelField($"雾片 {t.GetSiblingIndex() + 1}  {fx.name}", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var sprite = (Sprite)EditorGUILayout.ObjectField("图像", fx.sprite, typeof(Sprite), false);
            var tint = EditorGUILayout.ColorField(new GUIContent("颜色"), fx.color, true, false, false);
            tint.a = EditorGUILayout.Slider("透明度", fx.color.a, 0f, 1f);
            var pos = EditorGUILayout.Vector2Field("局部位置", t.localPosition);
            var size = EditorGUILayout.Vector2Field("缩放", t.localScale);
            var angle = EditorGUILayout.FloatField("旋转角度", t.localEulerAngles.z);
            var member = fx.GetComponent<TerrainSceneDecoration>(); int order = member ? EditorGUILayout.IntField("层内顺序偏移", member.orderOffset) : 0;
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObjects(new UnityEngine.Object[] { fx, t }, "调整雾片");
                fx.sprite = sprite;
                fx.color = tint;
                if (member) { Undo.RecordObject(member,"设置 FX 排序"); member.orderOffset = order; PrefabUtility.RecordPrefabInstancePropertyModifications(member); }
                t.localPosition = new Vector3(pos.x, pos.y, t.localPosition.z);
                t.localScale = new Vector3(size.x, size.y, t.localScale.z);
                var rotation = t.localEulerAngles;
                rotation.z = angle;
                t.localEulerAngles = rotation;
                PrefabUtility.RecordPrefabInstancePropertyModifications(fx);
                PrefabUtility.RecordPrefabInstancePropertyModifications(t);
                EditorSceneManager.MarkSceneDirty(fx.gameObject.scene);
                SceneView.RepaintAll();
            }
            if (GUILayout.Button("移除此雾片"))
            {
                Undo.DestroyObjectImmediate(fx.gameObject);
                GUIUtility.ExitGUI();
            }
        }

        private enum Brush { Paint, Erase, Rectangle, Line, Material, Select, Inspect, Stamp }
        private static readonly string[] BrushLabels = { "画", "擦", "矩形", "直线", "换材", "选区", "检查", "盖章" };
        private const int MapTab = 0, LayersTab = 1, InspectTab = 2, ScaleTab = 5, AtmosphereTab = 7, ForegroundTab = 8,
            ModificationTab = 9;
        private static readonly string[] Tabs = { "基础地形", "图层", "地形修饰", "背景", "近镜头前景", "场景氛围", "地块改造", "比例与参照" };
        private static readonly int[] MainPages = { MapTab, LayersTab, DecorTab, BackgroundTab, ForegroundTab, AtmosphereTab, ModificationTab, ScaleTab };
        [SerializeField] private TerrainWorkshopRoot root;
        [SerializeField] private TerrainMap map;
        [SerializeField] private TerrainKit kit;
        [SerializeField] private TerrainLayerKind stampLayer = TerrainLayerKind.Near;
        [SerializeField] private string stampLayerId;
        [SerializeField] private Brush brush;
        private TerrainWorkshopShelf shelf;
        private TerrainSolution result;
        private TerrainPart picked;
        private TerrainIssue issue;
        private Vector2 scroll;
        private int tab, brushWidth = 1;
        private bool captureBrush, showGuides, showCollision;
        private string status, action;

        [MenuItem("OSSASTRA/地形工坊/打开工坊")]
        public static TerrainWorkshopWindow Open()
        {
            var window = GetWindow<TerrainWorkshopWindow>("星骸·横版地形工坊");
            window.minSize = new Vector2(420, 330);
            return window;
        }

        private void OnEnable()
        {
            Selection.selectionChanged += OnWorkshopSelectionChanged;
            shelf = new TerrainWorkshopShelf();
            SceneView.duringSceneGui += DrawScene;
            SceneView.duringSceneGui += DrawFocusedSceneLayer;
            SceneView.duringSceneGui += DrawScaleScene;
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            if (root == null || EditorSceneManager.IsPreviewScene(root.gameObject.scene)) Connect(TerrainWorkshopScenes.Find(SceneManager.GetActiveScene()));
            else Refresh(false);
            OnWorkshopSelectionChanged();
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= OnWorkshopSelectionChanged;
            if (trialWindow != null) trialWindow.Close();
            CloseFamilyTrial();
            shelf?.EndDrag(true, null);
            CancelStroke();
            CancelModificationGesture();
            ClearAtmospherePreview();
            SceneView.duringSceneGui -= DrawScene;
            SceneView.duringSceneGui -= DrawFocusedSceneLayer;
            SceneView.duringSceneGui -= DrawScaleScene;
            ClearScaleCache();
            ResetLayerPreview();
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
        }

        private void OnLostFocus() { if (EditorApplication.isPlayingOrWillChangePlaymode) CancelStroke(); }
        private void OnPlayMode(PlayModeStateChange state)
        {
            shelf?.EndDrag(true, null);
            CancelStroke();
            CancelModificationGesture();
            if (state == PlayModeStateChange.ExitingPlayMode) ClearAtmospherePreview();
            ClearForegroundDraft();
            if (state == PlayModeStateChange.EnteredEditMode) Connect(TerrainWorkshopScenes.Find(SceneManager.GetActiveScene()));
        }

        private void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            // The preview snapshot is briefly an ordinary additive scene before its roots move.
            if (EditorSceneManager.IsPreviewScene(scene) ||
                scene.path.StartsWith(TerrainMapPreviewWindow.SnapshotPrefix, StringComparison.Ordinal)) return;
            Connect(TerrainWorkshopScenes.Find(scene));
        }

        private void Connect(TerrainWorkshopRoot next)
        {
            piecePlacement = null;
            fxPlacement = null;
            CancelStroke();
            ClearLayerFocus();
            DismissRegionGuides();
            sceneLayers = null;
            status = null;
            ResetLayerPreview();
            ClearAtmospherePreview();
            root = next;
            if (root != null) map = root.map;
            ResetBackgroundSelection();
            ResetForegroundSelection();
            ResetModificationSelection();
            picked = null;
            issue = null;
            if (map != null && !map.kits.Contains(kit)) kit = SavedBrush();
            Refresh(false);
        }

        private void OnUndoRedo()
        {
            CancelStroke();
            CancelModificationGesture();
            ClearForegroundDraft();
            DismissRegionGuides();
            sceneLayers = null;
            if (root != null) map = root.map;
            if (map != null && !map.kits.Contains(kit)) kit = SavedBrush();
            picked = null;
            issue = null;
            Refresh(true);
            if (tab == AtmosphereTab) RefreshAtmospherePreview();
        }

        private void Refresh(bool bake)
            => RefreshFrom(bake,null);

        private void RefreshFrom(bool bake,Func<TerrainSolution> update)
        {
            nextLayerScan = 0;
            ClearFamilyPreview();
            familyInputs=null;
            foregroundPreview = null;
            trial = null;
            draft = null;
            if (map != null)
            {
                try
                {
                    var updated=update?.Invoke();
                    result = bake && CanEdit && !root.frozen ? TerrainWorkshopBake.RebuildWithSolution(root,updated) :
                        updated ?? TerrainAssembly.Solve(map);
                    RememberFamilyInputs();
                    if (bake) ApplyLayerPreview();
                }
                catch (Exception error)
                {
                    status = error.Message;
                    Debug.LogException(error);
                }
            }
            Repaint();
            SceneView.RepaintAll();
        }

        private bool CanEdit => root != null && map != null && root.map == map && !root.locked &&
            !EditorApplication.isPlayingOrWillChangePlaymode;
        private bool EditingExperiment => root != null
            ? TerrainWorkshopScenes.UsesExperimentalTerrain(root)
            : TerrainWorkshopScenes.UsesExperimentalTerrain(map);

        private void OnGUI()
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("横版地形工坊", EditorStyles.boldLabel);
            DrawFiles();
            if (GUILayout.Button("地图成片预览")) TerrainMapPreviewWindow.Open();
            if (map == null)
            {
                CloseFamilyTrial();
                EditorGUILayout.HelpBox("打开岩洞样板，或用岩洞主题新建空地图。", MessageType.Info);
                return;
            }
            bool changed = EditorUtility.IsDirty(map) || (map.library != null && EditorUtility.IsDirty(map.library)) ||
                (map.background?.theme != null && EditorUtility.IsDirty(map.background.theme)) ||
                (map.atmosphere?.theme != null && EditorUtility.IsDirty(map.atmosphere.theme)) ||
                map.kits.Any(item => item != null && EditorUtility.IsDirty(item)) ||
                (root != null && root.gameObject.scene.isDirty) || TerrainWorkshopScenes.FamiliesFor(map).Any(f => EditorUtility.IsDirty(f));
            DrawEditingScope(changed);
            foreach (var conflict in map.LayerIdConflicts())
            {
                var names = conflict.Select((l, index) => $"{index + 1}. {l.label}").ToArray();
                EditorGUILayout.HelpBox($"图层标识重复：{string.Join("、", names)}。旧引用指向第 1 层「{conflict.First().label}」。写入图层标识时，后面的层各自取得新标识。", MessageType.Warning);
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);
            if (root == null) EditorGUILayout.HelpBox("地图资产已选中。连接带工坊地形根的场景，或新建试玩场后即可在 Scene 里绘制。", MessageType.Info);
            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                if (tab == MapTab)
                {
                    var target = string.IsNullOrEmpty(focusedLayerId) ? null : map?.Layer(focusedLayerId);
                    EditorGUILayout.LabelField(target == null ? "未聚焦图层 · 请先在图层页定位" :
                        $"当前聚焦：{target.label}", EditorStyles.boldLabel);
                    if (!GroundFocus && brush != Brush.Stamp &&
                        GUILayout.Button("聚焦地形主体以编辑占格") && map?.Layer(TerrainLayerKind.Body) is TerrainLayer body)
                        FocusSceneLayer(body);
                }
                if (tab != DecorTab && tab != LayersTab && tab != BackgroundTab && tab != AtmosphereTab && tab != ForegroundTab && tab != ModificationTab)
                    brush = (Brush)GUILayout.Toolbar((int)brush, BrushLabels, EditorStyles.miniButton);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (tab == BackgroundTab) GUILayout.Label("背景编辑", EditorStyles.miniLabel, GUILayout.Width(74));
                    else if (tab == AtmosphereTab) GUILayout.Label("氛围编辑", EditorStyles.miniLabel, GUILayout.Width(74));
                    else if (tab == ForegroundTab) GUILayout.Label("近镜构图", EditorStyles.miniLabel, GUILayout.Width(74));
                    else if (tab == ModificationTab) GUILayout.Label("改造权限", EditorStyles.miniLabel, GUILayout.Width(74));
                    else if (tab != LayersTab) captureBrush = GUILayout.Toggle(captureBrush, "启用 Scene 画笔", EditorStyles.miniButton);
                    else if (placingLayerStamp && GUILayout.Button("结束摆放",EditorStyles.miniButton)) { placingLayerStamp=false; captureBrush=false; }
                    showGuides = GUILayout.Toggle(showGuides, "边界", EditorStyles.miniButton);
                    showCollision = GUILayout.Toggle(showCollision, "碰撞", EditorStyles.miniButton);
                    if (!string.IsNullOrEmpty(focusedLayerId))
                    {
                        bool visible = GUILayout.Toggle(showFocusHighlight, "聚焦高亮", EditorStyles.miniButton);
                        if (visible != showFocusHighlight)
                        {
                            showFocusHighlight = visible;
                            SceneView.RepaintAll();
                        }
                    }
                    if (GUILayout.Button("正视", EditorStyles.miniButton)) FrameScene();
                    if (tab != BackgroundTab && tab != AtmosphereTab && tab != ForegroundTab && tab != ModificationTab)
                        brushWidth = EditorGUILayout.IntSlider(brushWidth, 1, 7, GUILayout.MinWidth(45));
                }
            }
            int activePage = Array.IndexOf(MainPages, tab);
            int nextPage = GUILayout.Toolbar(activePage, Tabs);
            if (nextPage >= 0 && nextPage != activePage)
            {
                CancelStroke();
                ChangeWorkshopPage(MainPages[nextPage]);
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            switch (tab)
            {
                case MapTab: DrawMaterials(); break;
                case LayersTab: DrawLayers(); break;
                case InspectTab: DrawInspection(); break;
                case DecorTab: DrawDecorPanel(); break;
                case BackgroundTab: DrawBackgroundPanel(); break;
                case ForegroundTab: DrawForegroundPanel(); break;
                case AtmosphereTab: DrawAtmospherePanel(); break;
                case ModificationTab: DrawModificationPanel(); break;
                case ScaleTab: DrawScalePanel(); break;
            }
            EditorGUILayout.EndScrollView();
            if (familyTrialWindow != null && (tab != DecorTab || decorPage == 2 || !showFamilySlots || ActiveDecor?.family == null))
                CloseFamilyTrial();
        }

        private void ChangeWorkshopPage(int page)
        {
            if (tab == AtmosphereTab && page != AtmosphereTab) ClearAtmospherePreview();
            if (tab == ForegroundTab && page != ForegroundTab) CancelForegroundGesture();
            if (tab == ModificationTab && page != ModificationTab) CancelModificationGesture();
            CancelStroke();
            tab = page;
            scroll = Vector2.zero;
            SceneView.RepaintAll();
            Repaint();
        }

        private void DrawFiles()
        {
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("打开手绘岩洞")) Later(OpenHandDrawnStudy);
                    if (GUILayout.Button("其他样板…")) ShowStudies();
                    if (GUILayout.Button(new GUIContent("新建手绘地图", "沿用当前手绘主题。实验地图打开时，使用手绘岩洞主题。"))) Guard(NewMap);
                    if (GUILayout.Button("连接当前地图")) Guard(BindCurrent);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(map == null))
                    {
                        if (GUILayout.Button("保存")) Guard(() =>
                        {
                            if (!TerrainWorkshopScenes.Save(CanEdit ? root : null, map)) return;
                            RememberSavedAtmosphere();
                            status = "地图和套件已保存。";
                        });
                        using (new EditorGUI.DisabledScope(EditingExperiment))
                            if (GUILayout.Button("新建试玩场")) Later(NewScene);
                    }
                    if (GUILayout.Button("试玩")) Guard(() => status = TerrainWorkshopScenes.Play(root));
                    DrawFreezeControl();
                }
            }
        }

        private void ShowStudies()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("接墙专项"), false, () => Later(OpenDecorStudy));
            menu.AddItem(new GUIContent("连续岩洞背景"), false, () => Later(OpenBackgroundStudy));
            menu.AddItem(new GUIContent("近镜前景"), false, () => Later(() =>
                EditorApplication.ExecuteMenuItem("OSSASTRA/地形工坊/打开近镜前景样板")));
            menu.AddItem(new GUIContent("场景氛围"), false, () => Later(() =>
                EditorApplication.ExecuteMenuItem("OSSASTRA/地形工坊/打开场景氛围样板")));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("实验/Hybrid 三维岩洞"), false, () => Later(TerrainHybridCaveSample.Open));
            menu.ShowAsContext();
        }

        private void OpenHandDrawnStudy()
        {
            bool alreadyOpen = SceneManager.GetActiveScene().path == TerrainWorkshopScenes.ExampleScene;
            var next = TerrainWorkshopScenes.OpenExample();
            if (next != null) OpenStudy(next, alreadyOpen);
        }

        private void OpenDecorStudy()
        {
            bool alreadyOpen = SceneManager.GetActiveScene().path == TerrainWorkshopScenes.DecorStudyScene;
            var next = TerrainWorkshopScenes.OpenDecorStudy();
            if (next != null) OpenStudy(next, alreadyOpen);
        }

        private void OpenStudy(TerrainWorkshopRoot next, bool alreadyOpen)
        {
            Connect(next);
            tab = MapTab;
            materialView = MaterialView.Map;
            scroll = Vector2.zero;
            if (!alreadyOpen) FrameScene();
            Repaint();
        }

        private void NewMap()
        {
            string path = EditorUtility.SaveFilePanelInProject("新建横版地图", "新地形地图", "asset",
                "沿用手绘素材库和套件。新图从空地形、空区域、无手摆件开始。");
            if (string.IsNullOrEmpty(path)) return;
            var next = TerrainWorkshopScenes.CreateMap(path, map);
            if (next == null) { status = "无法新建地图。请选择未使用的资产名。"; return; }
            if (CanEdit && !EditingExperiment && EditorUtility.DisplayDialog("连接新地图", "将当前工坊场连接到刚创建的空白地图？原地图资产仍可重新连接。", "连接", "仅创建"))
                Bind(next);
            else Connect(null);
            map = next;
            kit = SavedBrush();
            Refresh(false);
        }

        private void BindCurrent()
        {
            var next = TerrainWorkshopScenes.Find(SceneManager.GetActiveScene());
            if (next == null) { status = "当前场没有工坊地形根。请新建试玩场。"; return; }
            Connect(next);
            status = next.locked ? "当前地形根为只读。" : "已连接场景地形根。";
        }

        private bool Bind(TerrainMap next)
        {
            if (root == null || root.locked || next == null) return false;
            if (EditingExperiment != TerrainWorkshopScenes.UsesExperimentalTerrain(next))
            {
                status = "请选择与当前场景同路线的地图，或从「其他样板」打开对应场景。";
                return false;
            }
            Undo.RecordObject(root, "连接地图");
            root.map = next;
            picked = null;
            issue = null;
            ClearAtmospherePreview();
            map = next;
            ResetForegroundSelection();
            Refresh(true);
            return true;
        }

        private void NewScene()
        {
            string path = EditorUtility.SaveFilePanelInProject("新建横版试玩场", "SC_TerrainWorkshop", "unity", "选择新场景的位置。");
            if (string.IsNullOrEmpty(path)) return;
            var next = TerrainWorkshopScenes.CreatePlayScene(map, path);
            if (next != null) { Connect(next); FrameScene(); }
        }

        private void DrawMaterials()
        {
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                DrawAuthoringBrowser();
            }
        }

        private TerrainSolution usageSolution;
        private TerrainArt usageArt;
        private TerrainPart[] usages = Array.Empty<TerrainPart>();
        private int usageIndex;

        private void DrawMapUsages()
        {
            if (root == null || result == null || shelf.Item == null) return;
            if (usageSolution != result || usageArt != shelf.Item)
            {
                usageSolution = result;
                usageArt = shelf.Item;
                usages = result.Parts.Where(part => part.Art == usageArt).ToArray();
                usageIndex = 0;
            }
            EditorGUILayout.LabelField($"当前地图使用「{usageArt.name}」共 {usages.Length} 处");
            if (usages.Length == 0) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("上一处")) usageIndex = (usageIndex + usages.Length - 1) % usages.Length;
                GUILayout.Label($"{usageIndex + 1} / {usages.Length}");
                if (GUILayout.Button("下一处")) usageIndex = (usageIndex + 1) % usages.Length;
                if (GUILayout.Button("定位"))
                {
                    picked = usages[usageIndex];
                    tab = InspectTab;
                    issue = null;
                    var view = SceneView.lastActiveSceneView;
                    if (view != null)
                    {
                        view.pivot = PartWorldBounds(picked).center;
                        view.Repaint();
                    }
                }
            }
            EditorGUILayout.LabelField(usages[usageIndex].Key, EditorStyles.wordWrappedMiniLabel);
        }

        private void CopyKit()
        {
            if (kit == null) { status = "先选择一个套件。"; return; }
            string path = EditorUtility.SaveFilePanelInProject("复制套件", kit.name + "副本", "asset", "为本地图建立独立套件。");
            if (string.IsNullOrEmpty(path)) return;
            var next = TerrainWorkshopScenes.CopyKit(kit, path);
            if (next == null) return;
            var previous = kit;
            next.SetAuthoringId(previous.Id);
            EditorUtility.SetDirty(next);
            AssetDatabase.SaveAssetIfDirty(next);
            Edit("换用本图主题副本", () => map.kits = map.kits.Select(item => item == previous ? next : item).ToArray());
            kit = next;
            trial = null;
        }

        private TerrainLayer expandedLayer;
        private TerrainMap foldoutMap;
        private readonly Dictionary<string, bool> layerFoldouts = new Dictionary<string, bool>();
        private string layerArtPicker;
        private TerrainLayer layerDefaultPreview;
        private ILookup<TerrainLayer, Renderer> sceneLayers;
        private double nextLayerScan;
        private TerrainWorkshopRoot scannedLayerRoot;

        private static bool MatchesLayerName(string name, TerrainLayer layer)
        {
            var tokens = name.Split(new[] {' ', '_', '-', '.', '/', '（', '）'}, StringSplitOptions.RemoveEmptyEntries);
            return tokens.Any(token => string.Equals(token, layer.label, StringComparison.OrdinalIgnoreCase) ||
                (layer.Id == TerrainMap.DefaultLayerId(layer.kind) && string.Equals(token, layer.kind.ToString(), StringComparison.OrdinalIgnoreCase))) ||
                string.Equals(name, layer.label, StringComparison.OrdinalIgnoreCase);
        }

        private TerrainLayer SceneLayer(Renderer renderer)
        {
            var prefab = renderer.GetComponentInParent<TerrainPrefabPiece>(true);
            if (prefab && prefab.Owner == root) return prefab.AssignedLayer;
            if (renderer.TryGetComponent<TerrainSceneDecoration>(out var member) && member.Owner == root)
                return map.Layer(member.LayerId);
            for (var node = renderer.transform; node != null; node = node.parent)
            {
                if (node.TryGetComponent<TerrainWorkshopCardPolicy>(out var policy) && !string.IsNullOrEmpty(policy.LayerId))
                {
                    var declared = map.Layer(policy.LayerId);
                    return IsUniqueLayer(declared) ? declared : null;
                }
                var matches = map.layers.Where(l => l != null && MatchesLayerName(node.name,l)).Take(2).ToArray();
                if (matches.Length > 0) return matches.Length == 1 ? matches[0] : null;
            }
            var sorted = map.layers.Where(l => l != null && MatchesLayerName(renderer.sortingLayerName,l)).Take(2).ToArray();
            return sorted.Length == 1 ? sorted[0] : null;
        }

        private void DrawLayerSources(TerrainLayer layer, bool placeable)
        {
            var library = layer.library != null ? layer.library : BrowserLibrary;
            var parts = result?.Parts.Where(p => map.Layer(p.Layer, p.LayerId) == layer).ToArray() ?? Array.Empty<TerrainPart>();
            var placed = parts.Where(p => p.Art != null).GroupBy(p => p.Art).OrderByDescending(g => g.Count()).Select(g => g.Key).ToArray();
            var found = sceneLayers[layer].Where(r => r != null)
                .GroupBy(r => PieceRoot(r.gameObject)).Select(group => group.First()).ToArray();
            var referenced = map.decorGroups.Where(g => g != null && map.DecorLayer(g) == layer)
                .SelectMany(g => g.ArtCandidates).Where(c => c != null && c.art != null).Select(c => c.art);
            var rules = map.kits.Where(k => k != null).SelectMany(k => k.rules).Where(r => r != null);
            IEnumerable<TerrainArt> eligible = layer.kind switch
            {
                TerrainLayerKind.Body => rules.Where(r => r.slot == TerrainSlot.Fill).Select(r => r.art),
                TerrainLayerKind.Border => rules.Where(r => r.slot != TerrainSlot.Attached && r.slot != TerrainSlot.Fill)
                    .Select(r => r.art).Concat(map.kits.Where(k => k != null).Select(k => k.blockArt)),
                TerrainLayerKind.Decor => rules.Where(r => r.slot == TerrainSlot.Attached).Select(r => r.art).Concat(referenced),
                _ => referenced
            };
            if (TerrainMap.IsDecorSide(layer.kind) && library?.families != null)
                eligible = eligible.Concat(library.families.Where(f => f != null).SelectMany(f =>
                    map.decorGroups.FirstOrDefault(g => g?.family == f && map.DecorLayer(g) == layer)?.FamilyMembers ?? f.members)
                    .Where(m => m != null).Select(m => m.art));
            var choices = eligible.Concat(placed).Append(layer.art).Where(a => a != null && a.Image != null).Distinct().ToArray();
            var available = choices.Length;
            int instances = parts.Select(p => (p.DecorGroup?.id, p.Kit, p.Key)).Distinct().Count();
            int other = found.Count(r => BoundLayer(PieceRoot(r.gameObject)) != layer);
            EditorGUILayout.LabelField($"工坊素材 {available} 种　·　工坊生成 {instances} 件　·　其他画面匹配 {other} 件");
            using (new EditorGUILayout.HorizontalScope())
            {
                foreach (var art in placed.Take(5))
                {
                    var rect=GUILayoutUtility.GetRect(44,36,GUILayout.Width(44));
                    DrawDecorThumb(rect,art);
                    if (GUI.Button(rect,new GUIContent("","定位本层的 "+art.name),GUIStyle.none))
                        FocusSceneLayer(layer,parts.First(p=>p.Art==art));
                }
                foreach(var renderer in found.Take(3))
                {
                    var sprite=renderer as SpriteRenderer;
                    var texture=sprite!=null && sprite.sprite!=null ? AssetPreview.GetAssetPreview(sprite.sprite) :
                        renderer.sharedMaterial!=null ? renderer.sharedMaterial.mainTexture : null;
                    if(GUILayout.Button(new GUIContent(texture==null?renderer.name:"",texture,renderer.name),GUILayout.Width(60),GUILayout.Height(36)))
                    {
                        Selection.activeGameObject = PieceRoot(renderer.gameObject);
                        FocusSceneLayer(layer,null,renderer);
                    }
                }
                if(placed.Length==0 && found.Length==0)
                    GUILayout.Label(layer.kind==TerrainLayerKind.Body ? "主体按占格填色" : "尚无匹配画面");
            }
            if (!placeable || choices.Length == 0) return;
            using(new EditorGUI.DisabledScope(layer.locked || !CanEdit || (focusedLayerId != null && focusedLayerId != layer.Id)))
            {
                if(GUILayout.Toggle(layerArtPicker == layer.Id, "选择本层素材，在 Scene 点击放置", EditorStyles.miniButton) != (layerArtPicker == layer.Id))
                    layerArtPicker = layerArtPicker == layer.Id ? null : layer.Id;
                if (layerArtPicker == layer.Id)
                {
                    int columns = Mathf.Max(1, Mathf.FloorToInt((position.width - 55) / 78));
                    for (int row = 0; row < choices.Length; row += columns)
                    using (new EditorGUILayout.HorizontalScope())
                        foreach (var choice in choices.Skip(row).Take(columns))
                        {
                            var tile = GUILayoutUtility.GetRect(74, 52, GUILayout.Width(74));
                            DrawDecorThumb(tile, choice);
                            if (GUI.Button(tile, new GUIContent("", choice.name), GUIStyle.none)) ArmLayer(layer, choice);
                        }
                }
            }
        }

        private void DrawDecorationDepths(TerrainLayer layer)
        {
            if (!layer.SupportsDepth || layer.spaceMode != TerrainSpaceMode.TrueDepth) return;
            var spriteOffsets = sceneLayers[layer].Where(renderer => renderer)
                .Select(renderer => renderer.GetComponent<TerrainSceneDecoration>())
                .Where(member => member && member.Owner == root && member.LayerId == layer.Id)
                .Select(member => member.orderOffset);
            var groups = spriteOffsets.Concat(LayerPieces(layer).Select(item => item.GetComponent<TerrainPrefabPiece>())
                .Where(piece => piece).Select(piece => piece.orderOffset)).GroupBy(offset => offset).OrderBy(group => group.Key);
            using var disabled = new EditorGUI.DisabledScope(!CanEdit || root.frozen);
            foreach (var group in groups)
            using (new EditorGUILayout.HorizontalScope())
            {
                int offset = group.Key;
                float z = layer.DecorationDepth(offset);
                float next = EditorGUILayout.DelayedFloatField($"层内顺序 {offset}（{group.Count()} 件）纵深 Z", z);
                if (next != z && !float.IsNaN(next) && !float.IsInfinity(next))
                    Edit("调整手摆图件纵深", () => layer.SetOrderDepth(offset, next));
                using (new EditorGUI.DisabledScope(!layer.HasOrderDepth(offset)))
                    if (GUILayout.Button("恢复预设", GUILayout.Width(72)))
                        Edit("恢复手摆图件纵深", () => layer.SetOrderDepth(offset, null));
            }
        }

        private string SpriteBindingIssue(GameObject item)
        {
            if (!root || !item || item.scene != root.gameObject.scene) return "请选择当前地图中的对象";
            if (!item.TryGetComponent<SpriteRenderer>(out _) && !PrefabUtility.IsAnyPrefabInstanceRoot(item) &&
                !item.TryGetComponent<TerrainPrefabPiece>(out _)) return $"请选择 Sprite 图件或预制体实例";
            if (root.transform.IsChildOf(item.transform)) return "地图根节点及其父节点不能归入装饰层";
            if (PrefabUtility.IsPartOfPrefabInstance(item) && PrefabUtility.GetOutermostPrefabInstanceRoot(item) != item &&
                !PrefabUtility.IsAddedGameObjectOverride(item))
                return "预制体内部图件不能单独移动，请选中独立实例";
            if (item.TryGetComponent<TerrainSceneDecoration>(out var member) && member.layerFx) return "请在 FX 子层管理此物件";
            if (BoundLayer(item)?.locked == true) return "请先解锁物件的所属层";
            if (item.GetComponentInParent<Ossastra.Characters.CharacterRoot>()) return "角色图件不能归入场景装饰层";
            var owner = item.GetComponentInParent<TerrainWorkshopRoot>();
            if (owner && owner != root) return "该图件属于另一个地图工坊";
            var baked = root.transform.Find(TerrainWorkshopBake.OutputName);
            if (baked && item.transform.IsChildOf(baked)) return "工坊生成的图件请通过对应图层编辑";
            return null;
        }
        internal static void AssignDecoration(TerrainWorkshopRoot owner, TerrainLayer layer, GameObject item)
        {
            var container = owner.ContainerFor(layer.Id);
            if (!container)
            {
                var folder = new GameObject(layer.label ?? layer.Id);
                if (folder.scene != owner.gameObject.scene)
                    SceneManager.MoveGameObjectToScene(folder, owner.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(folder, "创建工坊图层集合");
                Undo.SetTransformParent(folder.transform, owner.transform, false, "收纳工坊图层");
                container = folder.transform;
                Undo.RecordObject(owner, "登记图层集合");
                owner.layerContainers.RemoveAll(entry => entry == null || entry.layerId == layer.Id);
                owner.layerContainers.Add(new TerrainWorkshopRoot.LayerContainer { layerId = layer.Id, parent = container });
                PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
            }
            if (item.transform.parent != container)
                Undo.SetTransformParent(item.transform, container, "移动到工坊图层");
            if (item.TryGetComponent<TerrainPrefabPiece>(out var prefab) ||
                PrefabUtility.IsAnyPrefabInstanceRoot(item))
            {
                var existing = item.GetComponent<TerrainSceneDecoration>();
                bool upgrading = !prefab && existing && existing.AssignedLayer != null;
                if (!prefab) prefab = Undo.AddComponent<TerrainPrefabPiece>(item);
                Undo.RecordObject(prefab, "绑定预制体图层");
                Undo.RecordObject(item.transform, "绑定预制体纵深");
                if (upgrading)
                {
                    prefab.orderOffset = existing.orderOffset;
                    // The old single-sprite binding wrote the map order directly onto the root image.
                    var image = item.GetComponent<SpriteRenderer>();
                    var original = PrefabUtility.GetCorrespondingObjectFromSource(image);
                    var previous = existing.AssignedLayer;
                    if (original && image.sortingLayerID == SortingLayer.NameToID(TerrainLayer.SortingName(previous.kind)) &&
                        image.sortingOrder == Mathf.Clamp(previous.order + (float)existing.orderOffset, short.MinValue, short.MaxValue))
                    {
                        Undo.RecordObject(image, "恢复根图像在预制体内的排序");
                        image.sortingLayerID = original.sortingLayerID;
                        image.sortingOrder = original.sortingOrder;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(image);
                    }
                }
                if (existing)
                {
                    Undo.RecordObject(existing, "转交整件排序");
                    existing.Bind(owner, null);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(existing);
                }
                prefab.Bind(owner, layer);
                PrefabUtility.RecordPrefabInstancePropertyModifications(prefab);
                PrefabUtility.RecordPrefabInstancePropertyModifications(item.transform);
                return;
            }
            var sprite = item.GetComponent<SpriteRenderer>();
            Undo.RecordObject(sprite, "调整手摆装饰排序");
            if (!item.TryGetComponent<TerrainSceneDecoration>(out var member))
                member = Undo.AddComponent<TerrainSceneDecoration>(item);
            Undo.RecordObject(member, "绑定手摆装饰图层");
            Undo.RecordObject(item.transform, "绑定手摆图件纵深");
            member.Bind(owner, layer);
            PrefabUtility.RecordPrefabInstancePropertyModifications(item.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(member);
            PrefabUtility.RecordPrefabInstancePropertyModifications(sprite);
        }

        private void ArmLayer(TerrainLayer layer,TerrainArt art)
        {
            if(layer.locked || !CanEdit || root.frozen || !IsUniqueLayer(layer))return;
            piecePlacement = null;
            fxPlacement = null;
            if (tab == LayersTab && focusedLayerId!=layer.Id) FocusSceneLayer(layer);
            placingLayerStamp=tab == LayersTab;
            shelf.Select(art);stampLayer=layer.kind;stampLayerId=layer.Id;attachedStamp=true;brush=Brush.Stamp;captureBrush=true;
            status=$"在「{layer.label}」放置「{art.name}」 · 点击 Scene 放置";Repaint();SceneView.RepaintAll();
        }

        private static void DrawFocusFill(Rect rect, bool nested)
        {
            Color color = EditorGUIUtility.isProSkin
                ? (nested ? new Color(.115f,.12f,.235f) : new Color(.16f,.17f,.33f))
                : (nested ? new Color(.71f,.72f,.86f) : new Color(.79f,.80f,.92f));
            EditorGUI.DrawRect(new Rect(rect.x+1, rect.y+1, rect.width-2, rect.height-2), color);
        }
        private static void DrawLayerRail(Rect frame, TerrainLayer layer, int number, bool open, string title)
        {
            Color color = layer.kind switch
            {
                TerrainLayerKind.Far => new Color(.37f,.73f,.72f),
                TerrainLayerKind.Middle => new Color(.59f,.78f,.47f),
                TerrainLayerKind.Near => new Color(.73f,.60f,.85f),
                TerrainLayerKind.Body => new Color(.51f,.69f,.85f),
                TerrainLayerKind.Border => new Color(.83f,.59f,.73f),
                TerrainLayerKind.Foreground => new Color(.84f,.54f,.43f),
                TerrainLayerKind.Atmosphere => new Color(.49f,.75f,.66f),
                TerrainLayerKind.FrontDecor => new Color(.77f,.67f,.50f),
                TerrainLayerKind.RearDecor => new Color(.88f,.76f,.51f),
                _ => new Color(.64f,.70f,.77f)
            };
            EditorGUI.DrawRect(new Rect(frame.x, frame.y, frame.width, 1), color);
            EditorGUI.DrawRect(new Rect(frame.x, frame.yMax-1, frame.width, 1), color);
            EditorGUI.DrawRect(new Rect(frame.xMax-1, frame.y, 1, frame.height), color);
            EditorGUI.DrawRect(new Rect(frame.x, frame.y, 4, frame.height), color);
            var rail = new Rect(frame.x+4, frame.y+1, 33, frame.height-2);
            EditorGUI.DrawRect(rail, new Color(color.r,color.g,color.b,.31f));
            var label = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(rail.x, rail.y+3, rail.width, 22), "层 "+number, label);
            int height = title.Length * 16;
            if (open && rail.height >= height+30)
                GUI.Label(new Rect(rail.x, rail.y+25, rail.width, height),
                    string.Join("\n", title.Select(c => c.ToString())), label);
        }

        private bool showLayerBlur;

        private void DrawLayerBlur()
        {
            showLayerBlur = EditorGUILayout.Foldout(showLayerBlur, "图层模糊（1080p 像素）", true);
            if (!showLayerBlur) return;
            foreach (var layer in map.layers.Where(l => l != null && l.presentation == TerrainPresentation.Sprite2D).OrderBy(l => l.order))
            {
                using var disabled = new EditorGUI.DisabledScope(!CanEdit || root.frozen || layer.locked);
                using var row = new EditorGUILayout.HorizontalScope();
                EditorGUI.BeginChangeCheck();
                float radius = EditorGUILayout.Slider(layer.label, Mathf.Max(0, layer.blurRadius1080), 0, 12);
                if (EditorGUI.EndChangeCheck())
                    Edit("修改图层模糊", () => layer.blurRadius1080 = radius);
                if (layer.blurRadius1080 < 0)
                {
                    if (GUILayout.Button("继承中 · 设为清晰", GUILayout.Width(110)))
                        Edit("设为清晰", () => layer.blurRadius1080 = 0);
                }
                else if (GUILayout.Button("恢复继承", GUILayout.Width(110)))
                    Edit("恢复图层模糊", () => layer.blurRadius1080 = -1);
            }
        }

        private void DrawLayers()
        {
            DrawStudyLens();
            DrawLayerBlur();
            if (foldoutMap != map)
            {
                foldoutMap = map;
                layerFoldouts.Clear();
                layerArtPicker = null;
                layerDefaultPreview = null;
                sceneLayers = null;
            }
            ScanSceneLayers();
            if (CanEdit && root && !root.frozen)
            {
                var legacy = sceneLayers.SelectMany(group => group)
                    .Select(r => r ? r.GetComponent<TerrainSceneDecoration>() : null)
                    .Where(m => m && m.Owner == root && SpriteBindingIssue(m.gameObject) == null && IsUniqueLayer(m.AssignedLayer) && !m.AssignedLayer.locked &&
                        (!root.ContainerFor(m.LayerId) || m.transform.parent != root.ContainerFor(m.LayerId) ||
                         NeedsPrefabBinding(m.gameObject))).Distinct().ToArray();
                if (legacy.Length > 0 && GUILayout.Button($"按已绑定图层整理 {legacy.Length} 个手摆件"))
                {
                    foreach (var member in legacy) AssignDecoration(root, member.AssignedLayer, member.gameObject);
                    EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
                    sceneLayers = null;
                    GUIUtility.ExitGUI();
                }
            }
            if (map.Layer(TerrainMap.RearDecorId) == null || map.Layer(TerrainMap.FrontDecorId) == null)
                using (new EditorGUI.DisabledScope(!CanEdit))
                    if (GUILayout.Button("为此图启用石前、石后修饰层")) Edit("启用地形修饰层", () => map.EnsureDecorLayers());
            if (map.Layer(TerrainMap.PropLayerId) == null && CanEdit && !root.frozen &&
                GUILayout.Button("启用场景物件层并更新通用层名"))
                Edit("启用角色平面物件层", map.UpgradePropLayers);
            int layerNumber = 0;
            var frameStyle = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(43, 7, 4, 5) };
            foreach (var layer in map.layers.Where(l => l != null).OrderBy(l => l.order))
            {
                layerNumber++;
                GUILayout.Space(7);
                using var box = new EditorGUILayout.VerticalScope(frameStyle);
                if (focusedLayerId == layer.Id && Event.current.type == EventType.Repaint)
                    DrawFocusFill(box.rect, false);
                if (!layerFoldouts.TryGetValue(layer.Id, out bool open))
                    open = layer.presentation == TerrainPresentation.Mesh3D ||
                        layer.art != null || (layer.kind == TerrainLayerKind.Body && map.tiles.Count > 0)
                        || sceneLayers.Contains(layer) || map.stamps.Any(s => s != null && map.Layer(s.layer,s.layerId) == layer)
                        || (result != null && result.Parts.Any(p => map.Layer(p.Layer,p.LayerId) == layer))
                        || map.decorGroups.Any(g => g != null && map.DecorLayer(g) == layer);
                var header = EditorGUILayout.GetControlRect(false, 27);
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(header, focusedLayerId == layer.Id ? (EditorGUIUtility.isProSkin ? new Color(.23f,.24f,.45f) : new Color(.69f,.70f,.87f)) : EditorGUIUtility.isProSkin
                        ? new Color(.20f,.25f,.28f) : new Color(.74f,.81f,.84f));
                    if (focusedLayerId==layer.Id) EditorGUI.DrawRect(new Rect(header.x,header.y,4,header.height),new Color(.20f,1f,.83f));
                }
                var title = (string.IsNullOrWhiteSpace(layer.label) ? layer.kind.ToString() : layer.label) + DuplicateLayerSuffix(layer);
                if (Event.current.type == EventType.Repaint) DrawLayerRail(box.rect, layer, layerNumber, open, title);
                var arrow = new Rect(header.x+5,header.y,26,header.height);
                if (GUI.Button(arrow, open ? "▼" : "▶", EditorStyles.miniLabel))
                    layerFoldouts[layer.Id] = !open;
                var locate = new Rect(header.xMax-74,header.y+4,68,header.height-8);
                var nameBox = new Rect(arrow.xMax,header.y,locate.x-arrow.xMax,header.height);
                bool focused = focusedLayerId == layer.Id;
                bool modelLayer = layer.presentation == TerrainPresentation.Mesh3D;
                float stampDepth = modelLayer && layer.spaceMode == TerrainSpaceMode.TrueDepth ? layer.localDepth : layer.DisplayDepth(false);
                string depthLabel = layer.DisplayDepth(true) == stampDepth
                    ? $"Z {stampDepth:+0.##;-0.##;0}"
                    : $"独立件 Z {stampDepth:+0.##;-0.##;0}，贴附件 Z 0";
                bool clickedTitle = GUI.Button(nameBox,new GUIContent($"{title}    ·  排序层：{TerrainLayer.SortingName(layer.kind)}" + (focused ? "    ·  已聚焦" : ""),"地图局部深度。点击在 Scene 定位并高亮此层 · "+layer.Id),EditorStyles.boldLabel);
                if (GUI.Button(locate,focused ? "再次定位" : "定位此层",EditorStyles.miniButton) || clickedTitle)
                    FocusSceneLayer(layer);
                if (!open) continue;
                GUILayout.Space(4);
                bool placeable=layer.kind!=TerrainLayerKind.Body && layer.kind!=TerrainLayerKind.Border;
                if (focused && !modelLayer) using (new EditorGUILayout.HorizontalScope())
                {
                    bool backgroundLayer = map.background?.enabled == true && map.background.theme != null &&
                        (layer == map.Layer(TerrainLayerKind.Near) || layer == map.Layer(TerrainLayerKind.Far));
                    if (backgroundLayer && GUILayout.Button("编辑此层背景"))
                    {
                        farBackground = layer.kind == TerrainLayerKind.Far;
                        ResetBackgroundSelection();
                        ClearLayerFocus();
                        tab = BackgroundTab;
                        scroll = Vector2.zero;
                        GUIUtility.ExitGUI();
                    }
                    if (GroundFocus && GUILayout.Button("绘制本层地形"))
                    {
                        ChangeWorkshopPage(MapTab);
                        brush = Brush.Paint;
                        captureBrush = true;
                        GUIUtility.ExitGUI();
                    }
                    if (placeable && GUILayout.Button(InspectingFocusedLayer ? "结束单层选取" : "仅选取／拖动此层单件"))
                        ToggleLayerInspect();
                    if (TerrainMap.IsDecorSide(layer.kind))
                        using (new EditorGUI.DisabledScope(!CanEdit || root.frozen || layer.locked || !map.Visible(layer) || !IsLayerShown(layer.kind,layer.Id)))
                            if (GUILayout.Button("在「"+title+"」画修饰"))
                            {
                                FocusFamilyLayerForPainting(layer);
                                tab = DecorTab;
                                placingLayerStamp = false;
                                captureBrush = true;
                                scroll = Vector2.zero;
                                GUIUtility.ExitGUI();
                            }
                    if (GUILayout.Button("退出聚焦")) { ClearLayerFocus(); captureBrush=false; status=null; SceneView.RepaintAll(); }
                }
                DrawWorkshopPieces(layer);
                if (Selection.gameObjects.Length > 0 && !EditorUtility.IsPersistent(Selection.activeObject))
                {
                    var selected = Selection.gameObjects.Select(SelectedPieceRoot).Distinct().ToArray();
                    string issue = selected.Select(SpriteBindingIssue).FirstOrDefault(reason => reason != null);
                    bool validSelection = selected.Length > 0 && issue == null;
                    var pending = selected.Where(item => BoundLayer(item) != layer || NeedsPrefabBinding(item) || !root.ContainerFor(layer.Id) ||
                        item.transform.parent != root.ContainerFor(layer.Id)).ToArray();
                    string label = selected.Length == 0 ? "先在 Scene 选中手摆图件" :
                        !validSelection ? issue :
                        pending.Length == 0 ? $"已归入「{title}」" :
                        !CanEdit || root.frozen || layer.locked ? "请先连接并解锁地图和图层" :
                        !IsUniqueLayer(layer) ? "图层标识重复，无法归层" :
                        $"将选中的 {pending.Length} 个物件归入「{title}」";
                    using (new EditorGUI.DisabledScope(!validSelection || pending.Length == 0 || !CanEdit ||
                        root.frozen || layer.locked || !IsUniqueLayer(layer)))
                        if (GUILayout.Button(label))
                        {
                            foreach (var item in pending) AssignDecoration(root, layer, item);
                            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
                            sceneLayers = null;
                            ApplyLayerPreview();
                            SceneView.RepaintAll();
                            Repaint();
                            GUIUtility.ExitGUI();
                        }
                }
                using (new EditorGUI.DisabledScope(!CanEdit || root.frozen || layer.locked)) DrawLayerFx(layer);
                if (modelLayer) DrawMeshOptions(layer);
                else DrawLayerSources(layer,placeable);
                DrawAtmosphereLayerLinks(layer);
                if (focused && InspectingFocusedLayer && picked != null && picked.Key.StartsWith("stamp:"))
                    DrawPieceInspection();
                DrawLayerPreviewControls(layer);
                bool expanded=expandedLayer==layer;
                if(EditorGUILayout.Foldout(expanded,title+"设置",true)!=expanded)expandedLayer=expanded?null:layer;
                if(expandedLayer!=layer)continue;
                EditorGUILayout.LabelField("空间深度", depthLabel);
                using var protectOtherLayer = new EditorGUI.DisabledScope(focusedLayerId != null && !focused);
                using (new EditorGUILayout.HorizontalScope())
                {
                    string label = EditorGUILayout.DelayedTextField("图层名称", layer.label);
                    bool visible = GUILayout.Toggle(layer.visible, "参与生成", GUILayout.Width(77));
                    bool locked = GUILayout.Toggle(layer.locked, "锁定", GUILayout.Width(48));
                    bool solo = layer.solo;
                    if (solo && GUILayout.Button("清除旧版正式独显")) solo = false;
                    if (label != layer.label || visible != layer.visible || locked != layer.locked || solo != layer.solo)
                        Edit("调整图层", () => { layer.label = label; layer.visible = visible; layer.locked = locked; layer.solo = solo; });
                }
                using (new EditorGUI.DisabledScope(layer.locked))
                {
                    if (EditingExperiment)
                    {
                        var presentation = (TerrainPresentation)EditorGUILayout.EnumPopup("表现方式", layer.presentation);
                        if (presentation != layer.presentation)
                        {
                            Edit("切换图层表现", () => layer.presentation = presentation);
                            GUIUtility.ExitGUI();
                        }
                    }
                    var library = layer.library;
                    if (placeable || modelLayer)
                    {
                        library = (TerrainLibrary)EditorGUILayout.ObjectField("本层专用选图库（可选）", library, typeof(TerrainLibrary), false);
                        if (library == null)
                            EditorGUILayout.LabelField(BrowserLibrary != null ? "当前沿用：" + BrowserLibrary.name : "当前主题和地图均未指定选图库", EditorStyles.miniLabel);
                    }
                    if (modelLayer)
                    {
                        if (library != layer.library) Edit("配置图层选图库", () => layer.library = library);
                        DrawMeshLayerSettings(layer);
                        DrawLayerDefaults(layer);
                        continue;
                    }
                    bool decor = TerrainMap.IsDecorSide(layer.kind);
                    var art = placeable && layer.kind!=TerrainLayerKind.Decor && !decor ? (TerrainArt)EditorGUILayout.ObjectField("指定底层图件", layer.art, typeof(TerrainArt), false) : layer.art;
                    var order = EditorGUILayout.DelayedIntField("绘制顺序", layer.order);
                    DrawLayerSpace(layer);
                    DrawDecorationDepths(layer);
                    float parallax = !decor && layer.spaceMode == TerrainSpaceMode.LegacyParallax ?
                        EditorGUILayout.DelayedFloatField("兼容视差", layer.parallax) : layer.parallax;
                    float light = EditorGUILayout.Slider("画片环境调色", layer.light, 0, 1);
                    float ambientResponse = EditorGUILayout.Slider(new GUIContent("场景底光影响", "0 保留画片亮度，1 完整应用 ACE 场景底光。局部灯继续独立生效。"), layer.worldAmbientResponse, 0, 1);
                    if (decor && GUILayout.Button("添加同侧子层"))
                        Edit("新增地形修饰子层", () => { expandedLayer = map.AddDecorSublayer(layer); layerFoldouts[expandedLayer.Id] = true; });
                    if (library != layer.library || art != layer.art || order != layer.order || parallax != layer.parallax || light != layer.light || ambientResponse != layer.worldAmbientResponse)
                        Edit("配置图层", () => { layer.library = library; layer.art = art; layer.order = order; layer.parallax = parallax; layer.light = light; layer.worldAmbientResponse = ambientResponse; });
                    DrawLayerDefaults(layer);
                }
            }
        }

        private void DrawLayerDefaults(TerrainLayer layer)
        {
            bool wasOpen = layerDefaultPreview == layer;
            if (EditorGUILayout.Foldout(wasOpen, "预览此层的绘制默认值", true) != wasOpen)
                layerDefaultPreview = wasOpen ? null : layer;
            if (layerDefaultPreview != layer) return;

            var theme = map.library;
            var stored = theme?.LayerDefault(layer.Id);
            var preset = stored ?? map.PreviewLayerDefault(layer);
            if (!EditingExperiment && preset.presentation == TerrainPresentation.Mesh3D)
            {
                stored = null;
                preset = TerrainMap.CreateLayers().First(item => item.kind == layer.kind);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawDefaultColumn(map.name + " · " + layer.label, layer);
                DrawDefaultColumn(stored == null ? "工坊内置默认" : theme.name + " · 主题默认", preset);
            }
            bool same = layer.order == preset.order && layer.light == preset.light && layer.parallax == preset.parallax &&
                layer.spaceMode == preset.spaceMode && layer.localDepth == preset.localDepth && layer.focusGroup == preset.focusGroup && layer.worldAmbientResponse == preset.worldAmbientResponse && layer.blurRadius1080 == preset.blurRadius1080 &&
                layer.presentation == preset.presentation && layer.library == preset.library && layer.art == preset.art;
            using (new EditorGUI.DisabledScope(!CanEdit || layer.locked || map.LayerIdConflicts().Any()))
            {
                using (new EditorGUI.DisabledScope(same))
                    if (GUILayout.Button("仅将右侧默认值应用到本地图的「"+layer.label+"」"))
                        Edit("采用本层绘制默认值", () => layer.CopyDrawingFrom(preset));
                using (new EditorGUI.DisabledScope(theme == null || (stored != null && same && layer.label == stored.label)))
                    if (GUILayout.Button("将本层当前设置存为本主题新地图的默认值"))
                    {
                        Undo.RecordObject(theme, "更新主题图层默认值");
                        theme.StoreLayerDefault(layer);
                        EditorUtility.SetDirty(theme);
                        AssetDatabase.SaveAssetIfDirty(theme);
                        status = $"已将「{layer.label}」的绘制设置存入「{theme.name}」。本主题新建地图时采用。";
                    }
            }
        }

        private void DrawDefaultColumn(string title, TerrainLayer value)
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            GUILayout.Label(title, EditorStyles.boldLabel);
            GUILayout.Label($"绘制顺序 {value.order}    视差 {value.parallax:0.###}    受光 {value.light:0.###}", EditorStyles.wordWrappedMiniLabel);
            GUILayout.Label($"{SpaceNames[(int)value.spaceMode]}    深度 {value.DisplayDepth(false):0.##}    {FocusNames[(int)value.DisplayFocus(false)]}", EditorStyles.wordWrappedMiniLabel);
            GUILayout.Label("选图库 · " + (value.library == null ? "随地图" : value.library.name), EditorStyles.miniLabel);
            GUILayout.Label("底层图件 · " + (value.art == null ? "空" : value.art.name), EditorStyles.miniLabel);
            if (value.art != null) DrawDecorThumb(GUILayoutUtility.GetRect(64, 42, GUILayout.Width(64)), value.art);
        }

        private void DrawInspection()
        {
            if (picked == null && issue == null) EditorGUILayout.HelpBox("启用“检查”工具，再点击 Scene 中的饰边。", MessageType.Info);
            if (picked != null)
            {
                EditorGUILayout.LabelField(TerrainWorkshopShelf.Label(picked.Slot), EditorStyles.boldLabel);
                EditorGUILayout.SelectableLabel(Describe(), EditorStyles.textArea, GUILayout.Height(96));
                if (picked.DecorGroup != null) {
                    if (GUILayout.Button("编辑这件修饰")) SelectDecor(picked);
                }
                else DrawPieceInspection();
                if (picked != null && picked.Art != null && GUILayout.Button("查看此件原始素材")) OpenSource(picked.Art);
                if (picked != null && map.Kit(picked.Kit) != null && GUILayout.Button("查看命中的地形铺设规则"))
                {
                    kit = map.Kit(picked.Kit);
                    shelf.Slot = picked.Slot;
                    materialView = MaterialView.Rules;
                    tab = MapTab;
                }
            }
            DrawPieceRecords();
            if (issue != null)
            {
                EditorGUILayout.HelpBox(issue.Message, MessageType.Warning);
                if (GUILayout.Button("校准缺失槽"))
                {
                    kit = map.Kit(issue.Kit);
                    shelf.Slot = issue.Slot;
                    materialView = MaterialView.Rules;
                    tab = MapTab;
                }
                if (CanEdit && map.overrides.Any(item => item.key == issue.Key) && GUILayout.Button("解除冲突覆盖"))
                {
                    string key = issue.Key;
                    Edit("解除冲突覆盖", () => map.overrides.RemoveAll(item => item.key == key));
                    issue = null;
                }
            }
            if ((issue != null || picked != null) && GUILayout.Button("复制问题描述")) EditorGUIUtility.systemCopyBuffer = Describe();
            if (result == null) return;
            EditorGUILayout.LabelField($"装配问题 · {result.Issues.Count}", EditorStyles.boldLabel);
            foreach (var warning in result.Issues.Take(30))
                if (GUILayout.Button(warning.Message, EditorStyles.miniButton)) { issue = warning; picked = null; SceneView.RepaintAll(); }
        }

        private void DrawJointInspection()
        {
            var part = picked;
            var owner = map.Kit(part.Kit);
            if (owner == null) return;
            var old = map.overrides.LastOrDefault(o => o.key == part.Key);
            EditorGUILayout.ObjectField("横向来源",part.HorizontalSource,typeof(TerrainArt),false);
            EditorGUILayout.ObjectField("竖向来源",part.VerticalSource,typeof(TerrainArt),false);
            var special = owner.jointCorners != null && part.AirQuadrant < owner.jointCorners.Length ?
                owner.jointCorners[part.AirQuadrant] : null;
            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                EditorGUI.BeginChangeCheck();
                var modes = new List<string>{"本件连续直纹"};
                if(part.StraightCandidate!=null)modes.Add("兼容直条接替");
                if(special!=null)modes.Add("方向专用角件");
                int mode=EditorGUILayout.Popup("本处接法",Mathf.Max(0,modes.IndexOf(old?.useStraight==true?"兼容直条接替":old?.art!=null?"方向专用角件":"本件连续直纹")),modes.ToArray());
                bool straight=modes[mode]=="兼容直条接替";
                float length=EditorGUILayout.Slider("本处退让（格）",old != null && old.jointLength>0 ? old.jointLength : owner.jointLength,.1f,.49f);
                float source=EditorGUILayout.Slider("本处直纹中心",old != null && old.jointSource>0 ? old.jointSource : owner.jointSource,.2f,.8f);
                bool save=EditorGUI.EndChangeCheck();
                save |= GUILayout.Button("锁定本处接法");
                bool reset=old != null && GUILayout.Button("恢复套件自动接法");
                if (save || reset) {
                    Edit("校准本处接墙", () => {
                        map.overrides.RemoveAll(o => o.key==part.Key);
                        if (!reset) map.overrides.Add(new TerrainOverride {key=part.Key, locked=true,
                            useStraight=straight,art=straight?part.StraightCandidate:modes[mode]=="方向专用角件"?special:null, jointLength=length,jointSource=source});
                    });
                    picked=result?.Parts.FirstOrDefault(p=>p.Key==part.Key);
                }
            }
        }

        private string Describe()
        {
            if (picked == null) return $"{map.name} | {issue?.Key}\n{issue?.Message}\n上次操作 {action}";
            var rule = picked.Rule;
            string measures = rule == null ? "" : $"\n跨度 {rule.span:F2}  间距 {rule.spacing:F2}  偏移 {rule.offset:F2}  接点 {rule.start:F2}–{rule.end:F2}";
            return $"{map.name} | {picked.Key}\n套件 {map.Kit(picked.Kit)?.name} | {TerrainWorkshopShelf.Label(picked.Slot)} | {picked.Reason}\n" +
                $"图件 {picked.Art?.name}  {picked.Art?.origin} | 锁定 {picked.Locked}{measures}\n上次操作 {action}";
        }

        private void Override(TerrainArt art, bool locked)
        {
            var part = picked;
            if (part == null) return;
            Edit("修改片段覆盖", () =>
            {
                map.overrides.RemoveAll(item => item.key == part.Key);
                if (art != null || locked)
                {
                    var snapshot = locked && part.Rule != null ? JsonUtility.FromJson<TerrainRule>(JsonUtility.ToJson(part.Rule)) : null;
                    map.overrides.Add(new TerrainOverride { key = part.Key, art = art, locked = locked, rule = snapshot });
                }
            });
            picked = result?.Parts.FirstOrDefault(item => item.Key == part.Key);
        }

        private void DrawFreezeControl()
        {
            using (new EditorGUI.DisabledScope(root == null || EditorApplication.isPlayingOrWillChangePlaymode || (root != null && root.locked)))
                if (GUILayout.Button(new GUIContent(root != null && root.frozen ? "解冻并刷新" : "冻结显示", "冻结当前网格与碰撞，解冻后继续编辑。")))
                {
                    Undo.RecordObject(root, "冻结地形显示");
                    root.frozen = !root.frozen;
                    EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
                    if (!root.frozen) Refresh(true);
                }
        }

        private void Edit(string label, Action apply)
            => EditRegion(label,apply,null);

        private void EditRegion(string label,Action apply,Func<TerrainSolution> update)
        {
            if (map == null || EditorApplication.isPlayingOrWillChangePlaymode || (root != null && root.locked)) return;
            Undo.RecordObject(map, label);
            apply();
            EditorUtility.SetDirty(map);
            action = label;
            RefreshFrom(true,update);
        }

        private void Guard(Action run)
        {
            try { status = null; run(); }
            catch (ExitGUIException) { throw; }
            catch (Exception error) { status = error.Message; Debug.LogException(error); }
        }

        private void Later(Action run)
        {
            EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                Guard(run);
                Repaint();
            };
        }

        private void FrameScene()
        {
            var scene = SceneView.lastActiveSceneView;
            if (scene == null) return;
            scene.LookAt(new Vector3(2, 3, 0), Quaternion.identity, 13, true, true);
            scene.in2DMode = true;
            scene.Repaint();
        }
    }
}
