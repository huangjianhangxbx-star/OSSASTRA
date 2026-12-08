using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ossastra.Interaction.Editor
{
    public static class SceneInteractableAuthoringChecks
    {
        [MenuItem("OSSASTRA/验证/场景交互/交互点配置与身份")]
        public static void Run()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            // 只撤回本验证组，并清理本次创建的唯一预制体。
            Undo.IncrementCurrentGroup();
            int validationGroup = Undo.GetCurrentGroup();
            string prefabPath = AssetDatabase.GenerateUniqueAssetPath("Assets/交互点作者验证_" + Guid.NewGuid().ToString("N") + ".prefab");
            try
            {
                var parent = new GameObject("本次验证");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(parent, scene);
                var first = new GameObject("调查点");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(first, scene);
                first.transform.SetParent(parent.transform, false);
                var point = first.AddComponent<SceneInteractable>();
                var serialized = new SerializedObject(point);
                serialized.FindProperty("inspectBody").stringValue = "第一行\n第二行";
                serialized.FindProperty("stableId").stringValue = Guid.NewGuid().ToString("N");
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(point.ConfigurationError() == null, "有效调查点应通过配置核对");
                Check(point.InReach(point.ContactWorld + new Vector3(1.8f, .5f, 0)), "距离边界应可调查");
                Check(!point.InReach(point.ContactWorld + Vector3.up * .51f), "上层角色应超出高度");
                Check(!point.InReach(point.ContactWorld + Vector3.forward * 2), "其他轨道应超出水平距离");
                var copy = UnityEngine.Object.Instantiate(first, parent.transform);
                Check(SceneInteractableEditor.HasDuplicate(point), "复制时应显示重复身份");
                var duplicate = copy.GetComponent<SceneInteractable>();
                SceneInteractableEditor.AssignNewId(duplicate);
                Check(point.StableId != duplicate.StableId && !SceneInteractableEditor.HasDuplicate(point), "修复只能改变选中副本");
                var before = point.ContactWorld;
                var expected = before + new Vector3(.25f, .1f, -.5f);
                Undo.IncrementCurrentGroup();
                SceneInteractableEditor.MoveAnchor(point, true, expected);
                Undo.FlushUndoRecordObjects();
                Check(point.ContactWorld == expected, "Scene 手柄须移动接触点");
                Undo.PerformUndo();
                Check(point.ContactWorld == before, "Undo 须恢复原锚点");
                Undo.PerformRedo();
                Check(point.ContactWorld == expected, "Redo 须恢复移动后的锚点");

                var prefab = PrefabUtility.SaveAsPrefabAsset(first, prefabPath);
                Check(prefab != null, "测试预制体应可保存");
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var inherited = instance.GetComponent<SceneInteractable>();
                Check(inherited.ContactWorld == expected && inherited.Body == point.Body &&
                    inherited.StableId == point.StableId, "Unity 预制体回读须保留锚点、内容与来源身份");
                Check(SceneInteractableEditor.HasInheritedId(inherited), "新预制体实例应指出继承的身份");
                SceneInteractableEditor.AssignNewId(inherited);
                Check(!SceneInteractableEditor.HasInheritedId(inherited) && inherited.StableId != point.StableId &&
                    prefab.GetComponent<SceneInteractable>().StableId == point.StableId, "只应覆盖实例身份，保留原预制体");
                serialized.Update();
                serialized.FindProperty("kind").enumValueIndex = (int)SceneInteractionKind.Pickup;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(point.ConfigurationError() != null, "没有物品的拾取点必须拒绝配置");
                Debug.Log("场景交互作者验证通过：调查配置、水平与高度边界、复制身份、Scene 锚点 Undo/Redo、预制体序列化回读及独立身份、无奖励拒绝。");
            }
            finally
            {
                Undo.RevertAllDownToGroup(validationGroup);
                EditorSceneManager.ClosePreviewScene(scene);
                if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null) AssetDatabase.DeleteAsset(prefabPath);
            }
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
    }
}
