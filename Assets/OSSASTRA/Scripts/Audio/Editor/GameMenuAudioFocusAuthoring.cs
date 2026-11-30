/*
 * 脚本：GameMenuAudioFocusAuthoring
 * 功能：显式把作用域与状态适配器安装到正式菜单 owner。
 * 边界：只修改菜单 Prefab。保留已有预设、禁用状态与创作者的有效接线。
 */
using System;
using Ossastra.Development;
using Ossastra.UI.GameMenu;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ossastra.Audio.Editor
{
    public static class GameMenuAudioFocusAuthoring
    {
        public const string PresetPath = "Assets/OSSASTRA/RealGameResource/Audio/Settings/MenuMuffled.asset";

        [MenuItem("OSSASTRA/横版/七页菜单/装配听觉隔离")]
        public static void Install()
        {
            var preset = AssetDatabase.LoadAssetAtPath<AudioFocusProfileSO>(PresetPath);
            if (preset == null) throw new InvalidOperationException("找不到菜单音频焦点预设 " + PresetPath);
            bool changed = InstallForPrefab(preset);
            Debug.Log(changed ? "已为主菜单整会话装配听觉隔离。" : "菜单听觉隔离已装配。", preset);
        }

        public static bool InstallForPrefab(AudioFocusProfileSO preset)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在 Edit 模式装配菜单听觉隔离。");
            if (preset == null || !EditorUtility.IsPersistent(preset))
                throw new ArgumentException("需要已经保存的音频焦点预设。", nameof(preset));
            const string path = GameMenuAuthoring.PrefabPath;
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.assetPath == path && stage.scene.isDirty)
                throw new InvalidOperationException("请先处理菜单 Prefab 的未保存修改。");
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                throw new InvalidOperationException("找不到主菜单 Prefab " + path);

            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var owners = contents.GetComponentsInChildren<GameMenuRoot>(true);
                if (owners.Length != 1) throw new InvalidOperationException("主菜单 Prefab 需要唯一 GameMenuRoot。");
                var owner = owners[0];
                bool changed = false;
                var scope = owner.GetComponent<AudioFocusScope>();
                if (scope == null)
                {
                    scope = owner.gameObject.AddComponent<AudioFocusScope>();
                    changed = true;
                }
                var adapter = owner.GetComponent<GameMenuAudioFocusAdapter>();
                if (adapter == null)
                {
                    adapter = owner.gameObject.AddComponent<GameMenuAudioFocusAdapter>();
                    changed = true;
                }

                var scopeData = new SerializedObject(scope);
                var profile = scopeData.FindProperty("profile");
                if (profile.objectReferenceValue == null)
                {
                    profile.objectReferenceValue = preset;
                    scopeData.ApplyModifiedPropertiesWithoutUndo();
                    changed = true;
                }

                var adapterData = new SerializedObject(adapter);
                bool boundMenu = BindMissing(adapterData.FindProperty("menu"), owner);
                bool boundScope = BindMissing(adapterData.FindProperty("scope"), scope);
                if (boundMenu || boundScope)
                {
                    adapterData.ApplyModifiedPropertiesWithoutUndo();
                    changed = true;
                }
                if (changed)
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, path, out bool saved);
                    if (!saved) throw new InvalidOperationException("菜单听觉隔离装配未保存 " + path);
                }
                return changed;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static bool BindMissing(SerializedProperty property, UnityEngine.Object expected)
        {
            if (property.objectReferenceValue == expected) return false;
            if (property.objectReferenceValue != null)
                throw new InvalidOperationException("现有菜单听觉隔离绑定指向其他对象，请先检查 " + property.displayName);
            property.objectReferenceValue = expected;
            return true;
        }
    }
}
