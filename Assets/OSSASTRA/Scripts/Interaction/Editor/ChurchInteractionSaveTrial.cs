using System;
using System.IO;
using System.Linq;
using Ossastra.Commerce.Persistence;
using Ossastra.Commerce.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.Interaction.Editor
{
    /// <summary>首张教堂尚未进入标题地图目录。单次 Play 在原库存 Start 前装配专用档案，沿用原读写屏障。</summary>
    [InitializeOnLoad]
    public static class ChurchInteractionSaveTrial
    {
        const string Menu = "OSSASTRA/验证/场景交互/教堂隔离存档/";
        const string ScenePath = "Assets/OSSASTRA/RealGameResource/MAP/游戏地图/01/第一张地图.unity";
        const string Profile = "interact-01-church";
        const string PreviousStart = "OSSASTRA.Interact01.Trial.PreviousStart";
        const string RunDirectory = CommerceService.EditorTrialKey + "Directory";
        static double startupDeadline;
        static string Folder => Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/INTERACT-01/ChurchSave"));

        static ChurchInteractionSaveTrial()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(RunDirectory, "").Length > 0)
                {
                    startupDeadline = EditorApplication.timeSinceStartup + 15;
                    EditorApplication.delayCall += CheckFirstFrame;
                }
                if (state == PlayModeStateChange.EnteredEditMode) RestoreStartupScene();
            };
            EditorApplication.quitting += RestoreStartupScene;
        }

        [MenuItem(Menu + "新建并进入教堂")]
        public static void StartNew()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            string folder = Path.Combine(Folder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + "-" + Guid.NewGuid().ToString("N"));
            Launch(folder, true);
        }

        [MenuItem(Menu + "冷读最近教堂档")]
        public static void ContinueLatest()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            string directory = Directory.Exists(Folder) ? Directory.EnumerateDirectories(Folder)
                .OrderByDescending(path => path, StringComparer.Ordinal)
                .FirstOrDefault(path => File.Exists(new CommerceFileSaveStore(path).PathForProfile(Profile))) : null;
            if (directory == null) { Debug.LogWarning("尚无写出的教堂隔离档，请先新建。"); return; }
            Launch(directory, false);
        }

        static void Launch(string directory, bool newGame)
        {
            var target = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            if (target == null) { Debug.LogError("找不到首张教堂地图：" + ScenePath); return; }
            SessionState.SetString(PreviousStart, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
            SessionState.SetString(RunDirectory, directory);
            SessionState.SetString(CommerceService.EditorTrialKey + "Scene", ScenePath);
            SessionState.SetString(CommerceService.EditorTrialKey + "Map", "map-01");
            SessionState.SetString(CommerceService.EditorTrialKey + "Profile", Profile);
            SessionState.SetBool(CommerceService.EditorTrialKey + "New", newGame);
            EditorSceneManager.playModeStartScene = target;
            EditorApplication.isPlaying = true;
        }

        static void CheckFirstFrame()
        {
            string directory = SessionState.GetString(RunDirectory, "");
            if (directory.Length == 0 || !EditorApplication.isPlaying) return;
            var scene = SceneManager.GetActiveScene();
            var services = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CommerceService>(true)).ToArray();
            string expected = new CommerceFileSaveStore(directory).PathForProfile(Profile);
            if (services.Length == 1 && services[0].inventory != null && services[0].inventory.isActiveAndEnabled &&
                !services[0].inventory.Ready && EditorApplication.timeSinceStartup < startupDeadline)
            {
                EditorApplication.delayCall += CheckFirstFrame;
                return;
            }
            if (scene.path != ScenePath || services.Length != 1 || !services[0].Ready || services[0].SavePath != expected)
            {
                Debug.LogError("[INTERACT-01] 隔离档启动检查失败：" + (services.FirstOrDefault()?.Diagnostic ?? scene.path));
                EditorApplication.isPlaying = false;
            }
        }

        [MenuItem(Menu + "保存成功后结束试玩")]
        public static async void SaveAndStop()
        {
            string directory = SessionState.GetString(RunDirectory, "");
            if (directory.Length == 0 || !EditorApplication.isPlaying) return;
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) return;
            var service = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CommerceService>()).SingleOrDefault();
            if (service == null || !service.Ready || service.SavePath != new CommerceFileSaveStore(directory).PathForProfile(Profile))
            { Debug.LogError("[INTERACT-01] 当前没有就绪的教堂隔离档。"); return; }
            try
            {
                if (!await service.CloseForTitleAsync()) { Debug.LogError("[INTERACT-01] " + service.Diagnostic); return; }
                Debug.Log("[INTERACT-01] 已写入教堂隔离档：" + service.SavePath);
                EditorApplication.isPlaying = false;
            }
            catch (Exception error) { Debug.LogError("[INTERACT-01] 隔离档关闭失败：" + error.Message); }
        }

        static void RestoreStartupScene()
        {
            if (SessionState.GetString(RunDirectory, "").Length == 0) return;
            if (AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene) == ScenePath)
            {
                string previous = SessionState.GetString(PreviousStart, "");
                EditorSceneManager.playModeStartScene = previous.Length == 0 ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
            }
            SessionState.EraseString(RunDirectory);
            SessionState.EraseString(PreviousStart);
            SessionState.EraseString(CommerceService.EditorTrialKey + "Scene");
            SessionState.EraseString(CommerceService.EditorTrialKey + "Map");
            SessionState.EraseString(CommerceService.EditorTrialKey + "Profile");
            SessionState.EraseBool(CommerceService.EditorTrialKey + "New");
        }
    }
}
