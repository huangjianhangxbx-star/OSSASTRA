using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainWorkshopPrefabAcceptance
    {
        private const string SourcePath = "Assets/OSSASTRA/WorldProps/Prefabs/WorldProp_2D_Template.prefab";

        public static string Run()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var map = ScriptableObject.CreateInstance<TerrainMap>();
            Undo.IncrementCurrentGroup();
            int testGroup = Undo.GetCurrentGroup();
            string fallbackPath = null;
            try
            {
                var host = new GameObject("工坊图件验收");
                SceneManager.MoveGameObjectToScene(host, scene);
                var owner = host.AddComponent<TerrainWorkshopRoot>();
                owner.map = map;
                var middle = map.Layer(TerrainLayerKind.Middle);
                var far = map.Layer(TerrainLayerKind.Far);
                var front = map.Layer(TerrainLayerKind.Foreground);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
                if (!prefab || !prefab.GetComponentInChildren<SpriteRenderer>(true)?.sprite)
                {
                    fallbackPath = AssetDatabase.GenerateUniqueAssetPath("Assets/__WorkshopAcceptanceProp.prefab");
                    prefab = CreateFallbackProp(scene, fallbackPath);
                }
                Require(prefab && !prefab.GetComponent<SpriteRenderer>(), "验收需使用根节点没有 SpriteRenderer 的工程预制体。");
                var sourceRenderer = prefab.GetComponentInChildren<SpriteRenderer>(true);
                var sprite = sourceRenderer.sprite;
                var position = new Vector3(3f, 7f, 0f);
                var single = TerrainWorkshopWindow.PlaceWorkshopPiece(owner, middle, sprite, position);
                Require(single && single.GetComponent<SpriteRenderer>().sprite == sprite &&
                    single.GetComponent<TerrainSceneDecoration>().AssignedLayer == middle, "单图件没有沿用手摆图件的入口。");

                var item = TerrainWorkshopWindow.PlaceWorkshopPiece(owner, middle, prefab, position);
                Require(item && PrefabUtility.GetCorrespondingObjectFromSource(item) == prefab &&
                    PrefabUtility.GetPrefabInstanceStatus(item) == PrefabInstanceStatus.Connected, "放置后的预制体失去源资产连接。");
                var piece = item.GetComponent<TerrainPrefabPiece>();
                var body = item.GetComponentInChildren<SpriteRenderer>(true);
                var whole = item.GetComponent<SortingGroup>();
                Require(piece && piece.AssignedLayer == middle && item.transform.parent == owner.ContainerFor(middle.Id) &&
                    whole && whole.enabled && whole.sortingOrder == middle.order, "实例未被作为一个物件归入目标图层。");
                Require(body.sprite == sprite && body.sortingOrder == sourceRenderer.sortingOrder &&
                    item.GetComponent<Collider>() && (Vector2)item.transform.position == (Vector2)position,
                    "放置改变了预制体原有图像、局部排序、碰撞或坐标。");

                var drawing = item.AddComponent<TerrainPrefabDrawing>();
                var group = new TerrainPrefabDrawing.Group
                {
                    label = "独立部件", node = body.transform, layerId = front.Id, orderOffset = 2
                };
                drawing.groups = new[] { group };
                Require(drawing.TryValidate(out var issue), issue);
                piece.Apply();
                var part = body.GetComponent<SortingGroup>();
                var actorValue = SortingLayer.GetLayerValueFromID(SortingLayer.NameToID("角色与交互物"));
                Require(part && part.enabled && part.sortAtRoot && part.sortingOrder == front.order + 2 &&
                    SortingLayer.GetLayerValueFromID(whole.sortingLayerID) < actorValue &&
                    SortingLayer.GetLayerValueFromID(part.sortingLayerID) > actorValue, "独立部件未能跨到角色前方。");

                Undo.IncrementCurrentGroup();
                TerrainWorkshopWindow.AssignDecoration(owner, far, item);
                Undo.FlushUndoRecordObjects();
                Require(piece.AssignedLayer == far && item.transform.parent == owner.ContainerFor(far.Id) &&
                    whole.sortingOrder == far.order && part.sortingOrder == front.order + 2 &&
                    body.transform.IsChildOf(item.transform), "跨层移动未能同时保留归属、绘制覆盖及预制体层级。");
                Undo.PerformUndo();
                Require(piece.AssignedLayer == middle && item.transform.parent == owner.ContainerFor(middle.Id),
                    "撤销跨层移动未能恢复物件归属及父节点。");
                Undo.PerformRedo();
                Require(piece.AssignedLayer == far && item.transform.parent == owner.ContainerFor(far.Id),
                    "重做跨层移动未能恢复目标层。");

                drawing.groups = new[] { group, new TerrainPrefabDrawing.Group { node = body.transform.parent } };
                Require(!drawing.TryValidate(out _), "必须拒绝父子重复参与绘制分组。");
                drawing.groups = new[] { group };
                group.node = single.transform;
                Require(!drawing.TryValidate(out _), "必须拒绝引用其他图件。");
                group.node = body.transform;
                group.layerId = string.Empty;
                group.orderOffset = 0;
                piece.Apply();
                Require(!part || !part.enabled || !part.sortAtRoot, "恢复跟随所属层后仍被独立绘制。");

                far.locked = true;
                Require(!TerrainWorkshopWindow.PlaceWorkshopPiece(owner, far, prefab, position),
                    "锁定图层仍然允许放置。");
                Require(!prefab.GetComponent<TerrainPrefabPiece>() && !sourceRenderer.GetComponent<SortingGroup>(),
                    "工坊修改了源预制体的绘制设置。");
                return "Sprite 与预制体放置、预制体连接和碰撞、角色前后排序、跨层与撤销重做、非法分组及锁层通过。";
            }
            finally
            {
                Undo.RevertAllDownToGroup(testGroup);
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(map);
                if (fallbackPath != null && AssetDatabase.LoadMainAssetAtPath(fallbackPath))
                    AssetDatabase.DeleteAsset(fallbackPath);
            }
        }

        private static GameObject CreateFallbackProp(Scene scene, string path)
        {
            // The full workshop uses the local art fixture. A clean checkout can run the
            // same hierarchy, collision and draw-order assertions with Unity's built-in sprite.
            var sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            Require(sprite, "无法加载验收所需的 Unity 内置 Sprite。");
            var root = new GameObject("验收物件", typeof(BoxCollider));
            SceneManager.MoveGameObjectToScene(root, scene);
            try
            {
                var visual = new GameObject("外观", typeof(SpriteRenderer));
                SceneManager.MoveGameObjectToScene(visual, scene);
                visual.transform.SetParent(root.transform, false);
                var renderer = visual.GetComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.sortingOrder = 3;
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
