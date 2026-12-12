// 交互点的配置、范围与身份检查。蓝花存档需与交互入口共用本场的库存会话。
using System;
using Ossastra.Commerce.Runtime;
using Ossastra.Inventory;
using Ossastra.UserInterface;
using UnityEditor;
using UnityEngine;

namespace Ossastra.Interaction.Editor
{
    [CustomEditor(typeof(SceneInteractable))]
    public sealed class SceneInteractableEditor : UnityEditor.Editor
    {
        private int editAnchor;
        private static readonly string[] KindNames = { "调查文字", "拾取道具", "蓝花存档" };
        private static readonly string[] AnchorNames = { "接触点", "提示点" };

        public override void OnInspectorGUI()
        {
            var point = (SceneInteractable)target;
            serializedObject.Update();
            var kind = serializedObject.FindProperty("kind");
            kind.enumValueIndex = EditorGUILayout.Popup("交互行为", kind.enumValueIndex, KindNames);
            Field("displayName", "物件名称", "空白时沿用物件名称。");
            Field("promptText", "靠近提示", "留空时按行为显示「调查」「拾取道具」或「存档」。");
            Field("visualTarget", "绑定的场景表现", "用于标明祭坛、石像等原物体，遮挡检查忽略其自身碰撞。");

            if (kind.enumValueIndex == (int)SceneInteractionKind.Inspect)
            {
                Field("inspectTitle", "阅读标题");
                Field("inspectBody", "调查正文");
                Field("inspectText", "复用文本（可选）", "指定后使用该资产的正文。");
            }
            else if (kind.intValue == (int)SceneInteractionKind.SaveFlower)
            {
                EditorGUILayout.HelpBox("与蓝花表现放在同一物体上。每朵花按地图和实例身份记录，开花后仍可再次存档。直接试玩地图时，激活状态仅在本次试玩内保留。", MessageType.Info);
            }
            else
            {
                Field("item", "拾取物品");
                Field("quantity", "数量（件）");
                Field("pickupFlame", "拾取圣火", "物品未取时持续显示，走近才出现拾取按键。随物品时，灰色使用普通，蓝色和紫色使用稀有，金色和赤金使用珍贵。");
                Field("pickupDisplayIcon", "获得提示插图（可选）", "留空时显示物品定义中的图标。");
                Field("rewardDecoration", "取走后隐藏的装饰", "仅可指定代理下独立的奖励装饰。");
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("接近条件", EditorStyles.boldLabel);
            Field("horizontalRange", "水平范围（米）");
            Field("maxHeight", "最大高差（米）");
            Field("requiresGrounded", "角色必须落地");
            Field("checkOcclusion", "检查物理遮挡");
            if (serializedObject.FindProperty("checkOcclusion").boolValue) Field("obstructionMask", "阻挡碰撞层");
            Field("contactOffset", "接触点局部偏移");
            Field("promptOffset", "提示点局部偏移");
            EditorGUI.BeginChangeCheck();
            editAnchor = GUILayout.Toolbar(editAnchor, AnchorNames);
            if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
            EditorGUILayout.HelpBox("在 Scene 视图拖动选中的锚点。接触点放在可站立位置的脚底高度。", MessageType.None);
            if (serializedObject.ApplyModifiedProperties() && Application.isPlaying)
                point.RefreshFixedPickup();

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.TextField("存档实例身份", point.StableId);
            bool duplicate = HasDuplicate(point);
            bool inheritedId = HasInheritedId(point);
            string error = point.ConfigurationError();
            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (duplicate) EditorGUILayout.HelpBox("同场存在相同身份。选中新增的副本生成新身份，保留原物件已有的存档。", MessageType.Error);
            if (inheritedId) EditorGUILayout.HelpBox("此场景实例仍继承预制体的身份。请为该实例生成独立身份。", MessageType.Warning);
            if (!Application.isPlaying && (duplicate || inheritedId || !IsValidId(point.StableId)) && GUILayout.Button("为当前实例生成新身份"))
            {
                AssignNewId(point);
                serializedObject.Update();
            }
            if (!EditorUtility.IsPersistent(point) && point.gameObject.scene.IsValid() && point.gameObject.scene.isLoaded)
                ValidateServices(point);
        }

        private static bool IsValidId(string id) =>
            !string.IsNullOrWhiteSpace(id) && id.Length <= 128 && id.Trim() == id && !id.Contains(":");

        private void Field(string name, string label, string tip = null) =>
            EditorGUILayout.PropertyField(serializedObject.FindProperty(name), new GUIContent(label, tip), true);

        internal static bool HasDuplicate(SceneInteractable point)
        {
            var scene = point.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded || !IsValidId(point.StableId)) return false;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var other in root.GetComponentsInChildren<SceneInteractable>(true))
                    if (other != point && other.StableId == point.StableId) return true;
            return false;
        }

        internal static void AssignNewId(SceneInteractable point)
        {
            var properties = new SerializedObject(point);
            properties.FindProperty("stableId").stringValue = Guid.NewGuid().ToString("N");
            properties.ApplyModifiedProperties();
        }

        internal static bool HasInheritedId(SceneInteractable point) => PrefabUtility.GetCorrespondingObjectFromSource(point) != null &&
            !new SerializedObject(point).FindProperty("stableId").prefabOverride;

        private static void ValidateServices(SceneInteractable point)
        {
            var scene = point.gameObject.scene;
            if (UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(point.gameObject) != null) return;
            InventoryInteraction entry = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (!root.activeInHierarchy) continue;
                foreach (var candidate in root.GetComponentsInChildren<InventoryInteraction>())
                    if (candidate.isActiveAndEnabled) { entry = candidate; break; }
                if (entry != null) break;
            }
            if (entry == null)
            {
                EditorGUILayout.HelpBox("本场景缺少启用的地图交互入口（InventoryInteraction）。该入口在运行时装配交互根。", MessageType.Warning);
                return;
            }
            var binding = new SerializedObject(entry);
            var inventory = binding.FindProperty("session").objectReferenceValue as InventorySession;
            var view = binding.FindProperty("view").objectReferenceValue as InventoryView;
            if (inventory == null || view == null || inventory.gameObject.scene != scene || view.gameObject.scene != scene)
            {
                EditorGUILayout.HelpBox("地图交互入口需绑定本场的库存会话与背包界面。", MessageType.Error);
                return;
            }
            if (point.Kind == SceneInteractionKind.SaveFlower)
            {
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var service in root.GetComponentsInChildren<CommerceService>())
                        if (service.isActiveAndEnabled && service.inventory == inventory) return;
                EditorGUILayout.HelpBox("蓝花存档需要启用本场的地图存档服务（CommerceService），并与交互入口共用库存会话。", MessageType.Error);
                return;
            }
            if (point.Kind != SceneInteractionKind.Pickup) return;
            if (point.Item == null) return;
            var catalog = new SerializedObject(inventory).FindProperty("catalog");
            for (int i = 0; i < catalog.arraySize; i++)
                if (catalog.GetArrayElementAtIndex(i).objectReferenceValue == point.Item) return;
            EditorGUILayout.HelpBox("此物品未列于本场库存目录。请核实启动时是否已由业务目录登记，或选用已有目录物品。", MessageType.Warning);
        }

        private void OnSceneGUI()
        {
            var point = (SceneInteractable)target;
            Handles.color = new Color(.25f, .85f, .92f);
            var contact = point.ContactWorld;
            var up = Vector3.up * point.MaxHeight;
            Handles.DrawWireDisc(contact, Vector3.up, point.HorizontalRange);
            Handles.DrawWireDisc(contact + up, Vector3.up, point.HorizontalRange);
            Handles.DrawWireDisc(contact - up, Vector3.up, point.HorizontalRange);
            foreach (var direction in new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
            {
                var edge = contact + direction * point.HorizontalRange;
                Handles.DrawLine(edge - up, edge + up);
            }
            Handles.DrawDottedLine(contact, point.PromptWorld, 3);
            Handles.Label(contact, "接触点");
            Handles.Label(point.PromptWorld, "提示点");
            if (Application.isPlaying) return;
            EditorGUI.BeginChangeCheck();
            var updated = Handles.PositionHandle(editAnchor == 0 ? contact : point.PromptWorld, Quaternion.identity);
            if (!EditorGUI.EndChangeCheck()) return;
            MoveAnchor(point, editAnchor == 0, updated);
        }

        internal static void MoveAnchor(SceneInteractable point, bool contact, Vector3 worldPosition)
        {
            var properties = new SerializedObject(point);
            properties.FindProperty(contact ? "contactOffset" : "promptOffset").vector3Value =
                point.transform.InverseTransformPoint(worldPosition);
            properties.ApplyModifiedProperties();
        }
    }
}
