using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private enum MaterialView { Map, Source, Rules }
        [SerializeField] private MaterialView materialView;
        [SerializeField] private float libraryWidth = 270;
        private bool sharedArtMode;
        internal static void PlatformCalibrationChanged(TerrainLibrary library)
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<TerrainWorkshopWindow>())
            {
                if (window.map == null || !window.CanEdit || !window.map.kits.Any(k => k && k.themeLibrary == library)) continue;
                window.trial = null;
                window.Refresh(true);
                window.Repaint();
            }
        }
        private TerrainKit pendingTheme;
        private bool brushShelfOpen;
        private string brushSearch = "";
        private readonly HashSet<string> hiddenLayers = new HashSet<string>();
        private readonly List<GameObject> hiddenByWindow = new List<GameObject>();
        private string soloLayer;

        private static string BrushName(TerrainKit theme) => theme.UsesLibrary ? theme.themeLibrary.name : theme.name;

        private void DrawEditingScope(bool changed)
        {
            string scope;
            if (tab == 2) scope = (picked?.Art != null ? picked.Art.name : "选取画片") + "  ·  仅当前地图的单件";
            else if (tab == DecorTab && decorPage != 2)
                scope = "本图笔画  " + FamilyTargetLabel(ActiveDecor) + "  /  " + (selectedFamily?.label ?? "未选素材族");
            else if (tab == DecorTab) scope = ActiveDecor?.label ?? "旧布置与前景草案";
            else if (tab == BackgroundTab) scope = $"本图背景  /  {(farBackground ? "远背景" : "近背景")}  /  {BackgroundRegion?.label ?? "尚未选择构图区"}";
            else if (tab == 0 && materialView == MaterialView.Rules) scope = (kit != null ? BrushName(kit) : "选择主题") + "  ·  引用此配置的地图";
            else if (tab == 0 && materialView == MaterialView.Source) scope = (shelf.Item != null ? shelf.Item.name : "选择原图") +
                (sharedArtMode ? "  ·  共享素材标定" : "  ·  素材浏览");
            else scope = tab == 5 ? "地图尺度与角色参照" : "当前地图";
            EditorGUILayout.LabelField(map.name + "   /   " + (kit != null ? BrushName(kit) : "未选主题") + (changed ? "    有未保存修改" : "    已保存"), EditorStyles.boldLabel);
            EditorGUILayout.LabelField((EditingExperiment ? "Hybrid 实验  ·  " : "手绘 2D  ·  ") + scope, EditorStyles.wordWrappedMiniLabel);
        }

        private void OpenSource(TerrainArt art)
        {
            sharedArtMode = false;
            shelf.Select(art);
            materialView = MaterialView.Source;
            tab = 0;
            scroll = Vector2.zero;
        }

        private void DrawAuthoringBrowser()
        {
            var next = (MaterialView)GUILayout.Toolbar((int)materialView, new[] {"地图与地形画笔", "原始素材库", "地形铺设规则"});
            if (materialView != next) { sharedArtMode = false; materialView = next; }
            if (materialView == MaterialView.Map)
            {
                EditorGUILayout.LabelField("地图场景", root ? root.gameObject.scene.name : UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
                var chosen = (TerrainMap)EditorGUILayout.ObjectField("地形绘制数据", map, typeof(TerrainMap), false);
                if (chosen != null && chosen != map)
                {
                    if (CanEdit)
                    {
                        if (!Bind(chosen)) return;
                    }
                    else { Connect(null); map = chosen; Refresh(false); }
                    kit = SavedBrush();

                }
                DrawCameraBoundsPanel();
                DrawThemeShelf();
                EditorGUILayout.LabelField($"已占 {map.tiles.Count} 格  ·  每格 {map.cellSize:F4} 世界单位");
                if (GUILayout.Button("使用当前组合绘制地形")) { captureBrush = true; brush = Brush.Paint; }
                if (GUILayout.Button("在 Scene 点选一件")) { captureBrush = true; brush = Brush.Inspect; tab = 2; }
                if (GUILayout.Button("查看角色与跳跃参照")) tab = 5;
                return;
            }
            if (materialView == MaterialView.Rules)
            {
                if (BrowserLibrary != null && (kit != null && kit.UsesLibrary || map.sourceLibraryOverride == BrowserLibrary))
                {
                    EditorGUI.BeginChangeCheck();
                    PlatformLibraryPanel.Draw(BrowserLibrary);
                    if (EditorGUI.EndChangeCheck()) { trial = null; Refresh(true); }
                    return;
                }
                if (kit == null) { EditorGUILayout.HelpBox("在当前地图中选择一个主题。", MessageType.Info); return; }
                EditorGUILayout.ObjectField("正在修改的规则资产", kit, typeof(TerrainKit), false);
                if (GUILayout.Button(trialWindow != null ? "收起横向试拼窗口" : "打开横向试拼窗口")) ToggleTrialWindow();
                if (GUILayout.Button("复制规则并仅在本图使用")) Guard(CopyKit);
                using (new EditorGUI.DisabledScope(root != null && root.locked))
                    shelf.DrawCalibration(kit, BrowserLibrary, () => OpenSource(shelf.Item), () => Refresh(true), () => { trial = null; Repaint(); });
                DrawTrial();
                return;
            }
            bool wide = position.width >= 680;
            if (wide) EditorGUILayout.BeginHorizontal();
            if (wide) EditorGUILayout.BeginVertical(GUILayout.Width(Mathf.Clamp(libraryWidth, 185, position.width - 330)));
            shelf.PanelWidth = wide ? Mathf.Clamp(libraryWidth,185,position.width - 330) : position.width;
            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("当前画笔素材库", BrowserLibrary, typeof(TerrainLibrary), false);
            }
            var previous = shelf.Item;
            shelf.DrawLibrary(BrowserLibrary, kit, () => Refresh(true), false);
            if (previous != shelf.Item) sharedArtMode = false;
            if (wide)
            {
                EditorGUILayout.EndVertical();
                var split = GUILayoutUtility.GetRect(6, 240, GUILayout.Width(6), GUILayout.ExpandHeight(true));
                EditorGUI.DrawRect(split, new Color(.22f,.22f,.22f));
                EditorGUIUtility.AddCursorRect(split, MouseCursor.ResizeHorizontal);
                int id = GUIUtility.GetControlID(FocusType.Passive, split);
                var e = Event.current;
                if (e.type == EventType.MouseDown && split.Contains(e.mousePosition)) { GUIUtility.hotControl=id; e.Use(); }
                if (GUIUtility.hotControl == id && e.type == EventType.MouseDrag) { libraryWidth=Mathf.Clamp(libraryWidth+e.delta.x,185,position.width-330); e.Use(); Repaint(); }
                if (GUIUtility.hotControl == id && e.type == EventType.MouseUp) { GUIUtility.hotControl=0; e.Use(); }
                EditorGUILayout.BeginVertical();
            }
            if (shelf.Item != null) DrawSourceDetails(shelf.Item);
            else EditorGUILayout.HelpBox("点选一张原图或裁片查看来源和用途。", MessageType.Info);
            if (wide) { EditorGUILayout.EndVertical(); EditorGUILayout.EndHorizontal(); }
        }

        private TerrainKit SavedBrush() => map.kits.FirstOrDefault(k => k && k.UsesLibrary && k.themeLibrary == map.sourceLibraryOverride)
            ?? map.kits.FirstOrDefault(k => k);

        private TerrainLibrary BrowserLibrary => map != null && map.sourceLibraryOverride != null
            ? map.sourceLibraryOverride : kit != null && kit.themeLibrary != null ? kit.themeLibrary : map?.library;

        private void SelectPlatformBrush(TerrainLibrary library)
        {
            Undo.RecordObject(map,"选择基础地形画笔");
            map.sourceLibraryOverride = library;
            EditorUtility.SetDirty(map);
            var pair = map.kits.FirstOrDefault(k => k != null && k.UsesLibrary && k.themeLibrary == library);
            if (pair == null)
            {
                pair = CreateInstance<TerrainKit>();
                pair.name = library.name;
                pair.SetAuthoringId(Guid.NewGuid().ToString("N"));
                pair.libraryBrush = true;
                pair.platformRule = library.platformRule;
                pair.themeLibrary = library;
                AssetDatabase.AddObjectToAsset(pair, map);
                EditorUtility.SetDirty(pair);
                AddMapTheme(pair);
            }
            kit = pair;
            captureBrush = true;
            brush = Brush.Paint;
        }

        private void AddMapTheme(TerrainKit theme)
        {
            if (map.kits.Any(item => item != null && item.Id == theme.Id))
            {
                status = "此主题身份已在图中。可用「复制规则并仅在本图使用」调整当前版本。";
                return;
            }
            Edit("为本图加入主题", () =>
            {
                map.kits = map.kits.Concat(new[] {theme}).ToArray();
                foreach (var source in theme.defaultDecor ?? Array.Empty<TerrainDecorGroup>())
                {
                    if (source == null) continue;
                    var group = source.ForNewMap();
                    group.kit = theme.Id;
                    if (map.decorGroups.Any(g => g != null && g.id == group.id)) group.id = Guid.NewGuid().ToString("N");
                    map.decorGroups.Add(group);
                }
            });
            kit = theme;
            pendingTheme = null;
        }

        private void DrawSourceDetails(TerrainArt art)
        {
            EditorGUILayout.LabelField(art.name, EditorStyles.boldLabel);
            var uses = map.decorGroups.Where(g => g != null && g.candidates.Any(c => c != null && c.art == art)).Select(g => g.label);
            foreach (var use in uses) EditorGUILayout.LabelField("本图修饰规则  " + use, EditorStyles.miniLabel);
            foreach (var k in map.kits.Where(k => k != null))
            {
                string used = TerrainWorkshopShelf.FindUses(art,k);
                if (used.Length != 0) EditorGUILayout.LabelField(k.name + "   " + used, EditorStyles.wordWrappedMiniLabel);
            }
            if (picked != null && CanEdit && GUILayout.Button("用此图替换已选单件 · " + (picked.Art != null ? picked.Art.name : picked.Key)))
                if (ApplyShelfToPiece(art)) tab = 2;

            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                if (GUILayout.Button("拿起此件自由摆放")) { BeginFreeStamp(); status="在 Scene 点击自由摆放。"; }
            }
            if (kit != null && GUILayout.Button("打开地形铺设规则（当前槽位：" + TerrainWorkshopShelf.Label(shelf.Slot) + "）")) { materialView=MaterialView.Rules; }
            sharedArtMode=GUILayout.Toggle(sharedArtMode, "编辑共享素材标定", EditorStyles.miniButton);
            var displayed = TerrainScale.StampCells(art, map);
            EditorGUILayout.LabelField("手摆显示尺寸", $"{displayed.x:F2} × {displayed.y:F2} 格  /  {(displayed * TerrainScale.Cell(map)).ToString("F2")} 世界单位");
            if (sharedArtMode)
            {
                if (PlatformCalibrationWindow.DrawContactShadow(art)) Refresh(true);
                EditorGUI.BeginChangeCheck();
                var cells = art.stampSizeUnit == TerrainSizeUnit.Cells ? art.stampSize
                    : TerrainScale.WorldSize(art.stampSize, art.stampSizeUnit, map) / TerrainScale.Cell(map);
                var size = EditorGUILayout.Vector2Field("手摆宽高（格，任一为 0 时自动）", cells);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(art,"调整共享手摆尺寸");
                    art.stampSizeUnit = TerrainSizeUnit.Cells;
                    art.stampSize = Vector2.Max(Vector2.zero,size);
                    EditorUtility.SetDirty(art);
                    Refresh(true);
                }
            }
            shelf.DrawSelection(BrowserLibrary,kit,()=>Refresh(true),sharedArtMode);
            DrawMapUsages();
        }

        private bool IsLayerShown(TerrainLayerKind kind, string layerId = null)
        {
            string id = string.IsNullOrEmpty(layerId) ? TerrainMap.DefaultLayerId(kind) : layerId;
            return !hiddenLayers.Contains(id) && (string.IsNullOrEmpty(soloLayer) || soloLayer == id);
        }

        private void DrawLayerPreviewControls(TerrainLayer layer)
        {
            string id = layer.Id;
            using (new EditorGUILayout.HorizontalScope())
            {
                bool hide=GUILayout.Toggle(hiddenLayers.Contains(id),"仅 Scene 隐藏",EditorStyles.miniButton);
                bool solo=GUILayout.Toggle(soloLayer==id,"仅 Scene 独显",EditorStyles.miniButton);
                if (hide == hiddenLayers.Contains(id) && solo == (soloLayer==id)) return;
                if (hide) hiddenLayers.Add(id); else hiddenLayers.Remove(id);
                if (solo) soloLayer=id; else if (soloLayer==id) soloLayer=null;
                ApplyLayerPreview();
            }
        }

        private void RestoreHiddenObjects()
        {
            foreach (var go in hiddenByWindow.Where(go => go != null)) SceneVisibilityManager.instance.Show(go, false);
            hiddenByWindow.Clear();
        }

        private void ResetLayerPreview()
        {
            RestoreHiddenObjects();
            soloLayer=null;
            hiddenLayers.Clear();
        }

        private void ApplyLayerPreview()
        {
            RestoreHiddenObjects();
            if (!root || !root.map || (soloLayer == null && hiddenLayers.Count == 0)) return;
            foreach (var layer in root.map.layers)
            {
                if (layer == null || IsLayerShown(layer.kind, layer.Id)) continue;
                foreach (var item in LayerPieces(layer))
                    foreach (var node in item.GetComponentsInChildren<Transform>(true))
                        HideForLayerPreview(node.gameObject);
            }
            var output = root.transform.Find(TerrainWorkshopBake.OutputName);
            if (!output) return;
            foreach (Transform child in output)
            {
                var model = child.GetComponentInChildren<TerrainMeshInstance>(true);
                var name=child.name.Split(' ');
                TerrainLayerKind layer;
                if (model != null) layer = model.Kind;
                else if (name.Length<2 || !Enum.TryParse(name[1],out layer)) continue;
                var policy = child.GetComponent<TerrainWorkshopCardPolicy>();
                if (IsLayerShown(layer, model?.LayerId ?? policy?.LayerId)) continue;
                HideForLayerPreview(child.gameObject);
            }
            SceneView.RepaintAll();
        }

        private void HideForLayerPreview(GameObject item)
        {
            if (SceneVisibilityManager.instance.IsHidden(item)) return;
            SceneVisibilityManager.instance.Hide(item, false);
            hiddenByWindow.Add(item);
        }
    }
}
