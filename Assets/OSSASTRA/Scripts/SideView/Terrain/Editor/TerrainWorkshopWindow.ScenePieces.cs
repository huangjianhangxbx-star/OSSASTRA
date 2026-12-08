using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private Object pieceAsset;
        private string pieceSelectionHint, openPieceList;
        private TerrainLayer piecePlacement;
        private GameObject expandedPiece;

        private static Object ResolvePieceAsset(Object selected, out string hint)
        {
            hint = null;
            if (selected is Sprite) return selected;
            if (selected is GameObject go && PrefabUtility.IsPartOfPrefabAsset(go) &&
                AssetDatabase.IsMainAsset(go)) return go;
            if (selected is Texture2D)
            {
                var sprites = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(selected)).OfType<Sprite>().ToArray();
                if (sprites.Length == 1) return sprites[0];
                hint = sprites.Length > 1 ? "在 Project 展开图集并点选一个 Sprite 切片" : "请选用已导入为 Sprite 的图像";
            }
            return null;
        }

        private static GameObject PieceRoot(GameObject item)
        {
            var piece = item.GetComponentInParent<TerrainPrefabPiece>(true);
            return piece ? piece.gameObject : item;
        }

        private static GameObject SelectedPieceRoot(GameObject item)
        {
            var piece = item.GetComponentInParent<TerrainPrefabPiece>(true);
            if (piece) return piece.gameObject;
            if (item.GetComponent<TerrainSceneDecoration>()) return item;
            var prefab = PrefabUtility.GetOutermostPrefabInstanceRoot(item);
            return prefab && !prefab.GetComponentInChildren<TerrainWorkshopRoot>(true) ? prefab : item;
        }

        private TerrainLayer BoundLayer(GameObject item)
        {
            if (item.TryGetComponent<TerrainPrefabPiece>(out var piece) && piece.Owner == root)
                return piece.AssignedLayer;
            return item.TryGetComponent<TerrainSceneDecoration>(out var single) && single.Owner == root
                ? single.AssignedLayer : null;
        }

        private static bool NeedsPrefabBinding(GameObject item) =>
            PrefabUtility.IsAnyPrefabInstanceRoot(item) && !item.TryGetComponent<TerrainPrefabPiece>(out _);

        private IEnumerable<GameObject> LayerPieces(TerrainLayer layer)
        {
            var folder = root ? root.ContainerFor(layer.Id) : null;
            if (!folder) yield break;
            foreach (Transform child in folder)
                if (BoundLayer(child.gameObject) == layer) yield return child.gameObject;
        }

        private bool SelectFocusedScenePiece(Vector2 mouse, TerrainLayer layer)
        {
            var hit = HandleUtility.PickGameObject(mouse, false);
            if (!hit) return false;
            var item = PieceRoot(hit);
            if (layer == null || BoundLayer(item) != layer || item.transform.parent != root.ContainerFor(layer.Id))
                return false;
            picked = null;
            pickedMeshKey = null;
            Selection.activeGameObject = item;
            return true;
        }

        private void DrawWorkshopPieces(TerrainLayer layer)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(pieceAsset ? "Project 素材　" + pieceAsset.name :
                    pieceSelectionHint ?? "在 Project 点选 Sprite 或预制体", EditorStyles.miniLabel);
                using var disabled = new EditorGUI.DisabledScope(!pieceAsset || !CanEdit || root.frozen ||
                    layer.locked || !IsUniqueLayer(layer));
                bool armed = piecePlacement == layer;
                if (GUILayout.Button(armed ? "取消放置" : "在 Scene 放置物件", EditorStyles.miniButton, GUILayout.Width(122)))
                {
                    CancelStroke();
                    fxPlacement = null;
                    placingLayerStamp = false;
                    captureBrush = false;
                    if (!armed && focusedLayerId != null && focusedLayerId != layer.Id) ClearLayerFocus();
                    piecePlacement = armed ? null : layer;
                    SceneView.RepaintAll();
                }
            }
            var items = LayerPieces(layer).ToArray();
            if (items.Length == 0) return;
            bool open = openPieceList == layer.Id;
            if (EditorGUILayout.Foldout(open, $"手摆物件（{items.Length}）", true) != open)
                openPieceList = open ? null : layer.Id;
            if (openPieceList != layer.Id) return;
            foreach (var item in items)
            {
                bool details = expandedPiece == item;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (EditorGUILayout.Foldout(details, item.name, true) != details)
                        expandedPiece = details ? null : item;
                    if (GUILayout.Button("选中整件", EditorStyles.miniButton, GUILayout.Width(70)))
                    {
                        Selection.activeGameObject = item;
                        EditorGUIUtility.PingObject(item);
                    }
                }
                if (expandedPiece != item) continue;
                EditorGUILayout.LabelField("所属层", layer.label);
                if (!item.TryGetComponent<TerrainPrefabPiece>(out _)) continue;
                var drawing = item.GetComponent<TerrainPrefabDrawing>();
                bool split = drawing && drawing.enabled && drawing.groups != null && drawing.groups.Any(g => g?.node);
                if (split && !drawing.TryValidate(out string issue))
                {
                    EditorGUILayout.HelpBox(issue, MessageType.Warning);
                    split = false;
                }
                EditorGUILayout.LabelField("绘制方式", split ? "分组绘制" : "整体绘制");
                if (split)
                    foreach (var group in drawing.groups)
                    {
                        if (group == null || !group.node) continue;
                        var target = map.Layer(group.layerId);
                        string destination = string.IsNullOrEmpty(group.layerId) ? "跟随所属层" :
                            target != null ? target.label : "目标层缺失，跟随所属层";
                        string offset = group.orderOffset == 0 ? "" : $"（顺序 {group.orderOffset:+#;-#}）";
                        EditorGUILayout.LabelField(string.IsNullOrWhiteSpace(group.label) ? group.node.name : group.label, destination + offset);
                    }
                var source = PrefabUtility.GetCorrespondingObjectFromSource(item);
                using (new EditorGUI.DisabledScope(!source))
                    if (GUILayout.Button(new GUIContent("编辑预制体", "在预制体根节点添加「图件绘制分组」可指定部件的绘制层。"), EditorStyles.miniButton))
                        AssetDatabase.OpenAsset(source);
            }
        }

        internal static GameObject PlaceWorkshopPiece(TerrainWorkshopRoot owner, TerrainLayer layer, Object asset, Vector3 worldPosition)
        {
            if (!owner || !owner.map || layer == null || owner.map.Layer(layer.Id) != layer || layer.locked ||
                owner.locked || owner.frozen || !asset || !EditorUtility.IsPersistent(asset)) return null;
            var source = ResolvePieceAsset(asset, out _);
            if (!source) return null;
            var scene = owner.gameObject.scene;
            GameObject item;
            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("放置场景物件");
            try
            {
                if (source is GameObject prefab)
                    item = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                else
                {
                    item = new GameObject(source.name, typeof(SpriteRenderer));
                    SceneManager.MoveGameObjectToScene(item, scene);
                    item.GetComponent<SpriteRenderer>().sprite = (Sprite)source;
                }
                Undo.RegisterCreatedObjectUndo(item, "放置场景物件");
                Undo.RecordObject(item.transform, "设置物件位置");
                item.transform.position = worldPosition;
                AssignDecoration(owner, layer, item);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            catch
            {
                Undo.RevertAllDownToGroup(undo);
                throw;
            }
            Undo.CollapseUndoOperations(undo);
            return item;
        }

        private bool HandleWorkshopPiecePlacement()
        {
            var layer = piecePlacement;
            if (layer == null) return false;
            if (tab != LayersTab || !CanEdit || root.frozen || layer.locked || !IsUniqueLayer(layer) || !pieceAsset)
            {
                piecePlacement = null;
                return false;
            }
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                piecePlacement = null;
                e.Use();
                Repaint();
                return true;
            }
            if (e.alt) return true;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(control);
            if (e.type != EventType.MouseDown || e.button != 0) return true;
            float z = layer.spaceMode == TerrainSpaceMode.TrueDepth && layer.SupportsDepth ? layer.DecorationDepth(0) : 0f;
            var plane = new Plane(root.transform.forward, root.transform.TransformPoint(Vector3.forward * z));
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (!plane.Raycast(ray, out float distance)) return true;
            var item = PlaceWorkshopPiece(root, layer, pieceAsset, ray.GetPoint(distance));
            piecePlacement = null;
            if (item)
            {
                Selection.activeGameObject = item;
                openPieceList = layer.Id;
                sceneLayers = null;
                ApplyLayerPreview();
            }
            e.Use();
            SceneView.RepaintAll();
            Repaint();
            return true;
        }
    }
}
