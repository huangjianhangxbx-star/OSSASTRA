using System;
using System.IO;
using System.Linq;
using Ossastra.SideView.Slice;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed class FormalMapBrowser : EditorWindow
    {
        private const string MapFolder = FormalSideViewScene.MapFolder;
        private string[] maps = Array.Empty<string>();
        private Vector2 scroll;

        [MenuItem("OSSASTRA/正式地图/打开地图…")]
        private static void ShowMaps() => GetWindow<FormalMapBrowser>("正式地图");

        private void OnEnable() => RefreshMaps();
        private void OnProjectChange() => RefreshMaps();

        private void RefreshMaps()
        {
            maps = AssetDatabase.IsValidFolder(MapFolder)
                ? AssetDatabase.FindAssets("t:SceneAsset", new[] { MapFolder })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray()
                : Array.Empty<string>();
            Repaint();
        }

        private void OnGUI()
        {
            if (maps.Length == 0)
            {
                EditorGUILayout.HelpBox($"正式地图目录中还没有场景。\n{MapFolder}", MessageType.Info);
                return;
            }
            bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
            if (playing) EditorGUILayout.HelpBox("结束试玩后可以打开地图。", MessageType.Info);
            using (new EditorGUI.DisabledScope(playing))
            using (var view = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = view.scrollPosition;
                foreach (var path in maps)
                {
                    var relative = path.Substring(MapFolder.Length + 1);
                    var label = relative.Substring(0, relative.Length - Path.GetExtension(relative).Length);
                    if (GUILayout.Button(new GUIContent(label, path)))
                        OpenMap(path);
                }
            }
        }

        private static void OpenMap(string path)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
            {
                EditorUtility.DisplayDialog("打开正式地图", $"找不到场景文件。\n{path}", "关闭");
                return;
            }
            if (SceneManager.GetActiveScene().path != path)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            TerrainWorkshopWindow.Open();
        }
    }
}
