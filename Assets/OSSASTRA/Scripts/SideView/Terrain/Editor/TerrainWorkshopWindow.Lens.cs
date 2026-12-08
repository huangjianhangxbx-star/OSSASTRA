/* 图层页的游戏镜头标定。Scene 观察相机由原有正视工具控制。 */
using Ossastra.Characters;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private bool studyLensOpen;
        private static readonly string[] ViewComparisonNames = { "原基准 · 共面", "仅纵深", "纵深与失焦" };

        private void DrawStudyLens()
        {
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            studyLensOpen = EditorGUILayout.Foldout(studyLensOpen, "镜头与纵深 · 游戏镜头", true);
            if (!studyLensOpen) return;
            const string studyPath = "Assets/OSSASTRA/SideView/PrivateValidation/OS-RENDER-02/SC_CaveDepth.unity";
            var depthExample = map.stamps?.Find(s => s != null && s.id == "osr02-decor-depth-bush");
            var sceneView = SceneView.lastActiveSceneView;
            if (depthExample != null && root != null && sceneView != null && GUILayout.Button("定位石前／石后对照台阶"))
            {
                var center = root.transform.TransformPoint(depthExample.position * map.cellSize);
                float width = root.transform.TransformVector(Vector3.right * (12 * map.cellSize)).magnitude;
                var bounds = new Bounds(center, Vector3.one * width);
                sceneView.Frame(bounds, false);
            }
            if (!EditorApplication.isPlayingOrWillChangePlaymode && (root == null || root.gameObject.scene.path != studyPath))
            {
                var study = AssetDatabase.LoadAssetAtPath<SceneAsset>(studyPath);
                if (study != null && GUILayout.Button("打开岩洞纵深样板"))
                {
                    AssetDatabase.OpenAsset(study);
                    GUIUtility.ExitGUI();
                }
            }
            var lens = map.gameLens ?? new SideViewMapLens();
            var camera = Camera.main;
            float plane = root != null ? root.transform.position.z : 0f;
            float measured = 0f;
            bool measuredHere = root != null && camera != null && camera.gameObject.scene == root.gameObject.scene
                && camera.TryGetComponent<SideViewCameraFollow>(out _) && SideViewMapLens.TryMeasure(camera, plane, out measured);
            EditorGUILayout.LabelField(measuredHere
                ? $"当前游戏相机 · {(camera.orthographic ? "正交" : "透视")}　游玩面 Z {plane:0.##}　可见高度 {measured:0.###}"
                : "本场尚未取得正对游玩面的横版主相机。", EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(!CanEdit))
            {
                bool enabled = EditorGUILayout.Toggle("此地图使用标定透视", lens.enabled);
                if (enabled != lens.enabled)
                    Edit("切换地图游戏镜头", () => { map.gameLens = lens; lens.enabled = enabled; });
                if (lens.enabled)
                {
                    float height = Mathf.Max(.1f, EditorGUILayout.DelayedFloatField("游玩面可见高度（世界单位）", lens.visibleHeight));
                    float fov = Mathf.Clamp(EditorGUILayout.DelayedFloatField("垂直视场角（度）", lens.fieldOfView), 5f, 90f);
                    if (height != lens.visibleHeight || fov != lens.fieldOfView)
                        Edit("标定游戏镜头", () => { lens.visibleHeight = height; lens.fieldOfView = fov; });
                    EditorGUILayout.LabelField($"运行机位 Z {plane-lens.PlaneDistance:0.###}　距游玩面 {lens.PlaneDistance:0.###}", EditorStyles.miniLabel);
                    using (new EditorGUI.DisabledScope(!measuredHere))
                        if (GUILayout.Button("采用当前游戏相机的可见高度"))
                            Edit("读取实际镜头构图", () => lens.visibleHeight = measured);
                    if (GUILayout.Button("恢复岩洞推荐镜头（24°）"))
                        Edit("恢复岩洞推荐镜头", () =>
                        {
                            lens.visibleHeight = SideViewMapLens.RecommendedHeight;
                            lens.fieldOfView = SideViewMapLens.RecommendedFov;
                        });
                }
            }
            if (lens.enabled && root != null && measuredHere)
            {
                EditorGUILayout.LabelField("GameView 同机位对照（运行时）", EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying))
                {
                    int current = (int)root.Comparison;
                    int next = GUILayout.Toolbar(current, ViewComparisonNames);
                    if (current != next) root.SetComparison((TerrainViewComparison)next);
                }
            }
            if (measuredHere) DrawSceneFocus(camera);
        }

        private void DrawSceneFocus(Camera camera)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("游戏相机 · B / D 分层失焦", EditorStyles.boldLabel);
            var focus = camera.GetComponent<SideViewLayerFocus>();
            if (focus == null)
            {
                using (new EditorGUI.DisabledScope(!CanEdit))
                    if (GUILayout.Button("在此相机启用分层失焦")) Undo.AddComponent<SideViewLayerFocus>(camera.gameObject);
                return;
            }
            if (focus.PreviewSuppressed) EditorGUILayout.LabelField("当前对照暂时关闭失焦，切换至「纵深与失焦」可调节半径。", EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(focus.PreviewSuppressed || !CanEdit && !EditorApplication.isPlaying))
            {
                float far = EditorGUILayout.Slider("远景半径（1080p 像素）", focus.FarRadius1080, 0f, 12f);
                float near = EditorGUILayout.Slider("近镜半径（1080p 像素）", focus.NearRadius1080, 0f, 12f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("关闭")) { far = 0f; near = 0f; }
                    if (GUILayout.Button("仅远景")) { far = 3f; near = 0f; }
                    if (GUILayout.Button("仅近镜")) { far = 0f; near = 5f; }
                    if (GUILayout.Button("远近同开")) { far = 3f; near = 5f; }
                }
                if (far == focus.FarRadius1080 && near == focus.NearRadius1080) return;
                if (!EditorApplication.isPlaying) Undo.RecordObject(focus, "设置镜头分层失焦");
                focus.Configure(far, near);
                if (!EditorApplication.isPlaying)
                {
                    EditorUtility.SetDirty(focus);
                    EditorSceneManager.MarkSceneDirty(camera.gameObject.scene);
                }
            }
        }
    }
}
