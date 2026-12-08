/* 工坊用实际游戏相机检查近镜画幅、材质裁边和路线书签，不移动游戏镜头。 */
using System.Collections.Generic;
using System.Linq;
using Ossastra.Characters;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private const int ForegroundBookmarkLimit = 6;
        private readonly List<TerrainForegroundView> foregroundBookmarks = new();
        private TerrainMap foregroundBookmarkMap;
        private bool foregroundCameraOpen, foregroundViewGuide = true;
        private int foregroundBookmarkIndex = -1;
        private Hash128 foregroundCheckedVersion;
        private readonly List<ForegroundRisk> foregroundRouteRisks = new();
        private bool foregroundRouteChecked;

        private struct ForegroundRisk
        {
            public int view;
            public string name, message;
            public Vector3 position;
        }

        private Matrix4x4 ForegroundDisplayMatrix(TerrainLayer layer, Camera camera) =>
            TerrainWorkshopBake.ForegroundDisplayPlaneAt(root.transform, layer,
                camera != null ? camera.transform.position : root.transform.position,
                camera != null && camera.TryGetComponent<SideViewCameraFollow>(out _));

        private void DrawForegroundCameraPanel()
        {
            if (foregroundBookmarkMap != map)
            {
                foregroundBookmarkMap = map;
                foregroundBookmarks.Clear();
                foregroundBookmarkIndex = -1;
                foregroundRouteChecked = false;
                foregroundRouteRisks.Clear();
            }
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            foregroundCameraOpen = EditorGUILayout.Foldout(foregroundCameraOpen, "游戏镜头与裁边检查", true);
            if (!foregroundCameraOpen) return;
            var camera = ScaleCamera();
            var layer = ForegroundLayer;
            if (root == null || camera == null || camera.gameObject.scene != root.gameObject.scene || layer == null)
            {
                EditorGUILayout.LabelField("连接有横版游戏相机的地图后，即可查看该层的游戏画幅。", EditorStyles.wordWrappedMiniLabel);
                return;
            }
            bool guide = GUILayout.Toggle(foregroundViewGuide, "在 Scene 显示视口和选中件裁边", EditorStyles.miniButton);
            if (guide != foregroundViewGuide)
            {
                foregroundViewGuide = guide;
                SceneView.RepaintAll();
            }
            var current = new TerrainForegroundView(camera);
            bool follows = camera.TryGetComponent<SideViewCameraFollow>(out _);
            var pieces = ForegroundPieces.ToArray();
            var focus = camera.GetComponent<Ossastra.WorldRendering.SideView.SideViewLayerFocus>();
            string blur = focus == null || focus.PreviewSuppressed ? "关闭" : $"{focus.NearRadius1080:0.#} px";
            EditorGUILayout.LabelField($"{layer.label} · {(camera.orthographic ? "正交" : "透视")} · {camera.aspect:0.00}:1 · 近镜失焦 {blur}",
                EditorStyles.wordWrappedMiniLabel);
            var currentPlane = ForegroundDisplayMatrix(layer, camera);
            if (!current.TryFootprint(currentPlane, out _))
                EditorGUILayout.HelpBox("本层未完整进入当前视口，请检查实际纵深、镜头朝向与近远裁剪。", MessageType.Warning);
            else
            {
                var currentRisks = new List<ForegroundRisk>();
                CollectForegroundRisks(current, currentPlane, pieces, -1, currentRisks);
                if (currentRisks.Count != 0)
                {
                    string message = $"当前机位有 {currentRisks.Count} 处风险 · {currentRisks[0].message}";
                    EditorGUILayout.HelpBox(message, MessageType.Warning);
                    if (GUILayout.Button("定位当前机位首处风险")) FocusForegroundRisk(currentRisks[0]);
                }
                else EditorGUILayout.LabelField("当前机位没有发现已标注裁边或近裁剪风险。");
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(foregroundBookmarks.Count >= ForegroundBookmarkLimit))
                    if (GUILayout.Button($"记住当前机位（{foregroundBookmarks.Count}/{ForegroundBookmarkLimit}）"))
                    {
                        foregroundBookmarks.Add(current);
                        foregroundBookmarkIndex = foregroundBookmarks.Count - 1;
                        foregroundRouteChecked = false;
                        SceneView.RepaintAll();
                    }
                using (new EditorGUI.DisabledScope(foregroundBookmarks.Count == 0))
                {
                    if (GUILayout.Button("检查书签路线"))
                    {
                        foregroundRouteRisks.Clear();
                        for (int i = 0; i < foregroundBookmarks.Count; i++)
                        {
                            var shot = foregroundBookmarks[i];
                            var plane = TerrainWorkshopBake.ForegroundDisplayPlaneAt(root.transform, layer, shot.Position, follows);
                            if (!shot.TryFootprint(plane, out _))
                                foregroundRouteRisks.Add(new ForegroundRisk {
                                    view = i, position = plane.MultiplyPoint3x4(Vector3.zero),
                                    message = "该机位未完整看到近镜平面"
                                });
                            CollectForegroundRisks(shot, plane, pieces, i, foregroundRouteRisks);
                        }
                        foregroundCheckedVersion = ForegroundCheckVersion(layer);
                        foregroundRouteChecked = true;
                    }
                    if (GUILayout.Button("清空书签"))
                    {
                        foregroundBookmarks.Clear();
                        foregroundBookmarkIndex = -1;
                        foregroundRouteChecked = false;
                        foregroundRouteRisks.Clear();
                        SceneView.RepaintAll();
                    }
                }
            }
            if (foregroundBookmarks.Count == 0) return;
            var labels = new[] { "当前游戏机位" }.Concat(foregroundBookmarks.Select((s, i) =>
                $"书签 {i + 1} · X {s.Position.x:0.#} / Y {s.Position.y:0.#} / {s.Aspect:0.00}:1")).ToArray();
            int view = EditorGUILayout.Popup("Scene 画幅叠线", foregroundBookmarkIndex + 1, labels) - 1;
            if (view != foregroundBookmarkIndex)
            {
                foregroundBookmarkIndex = view;
                SceneView.RepaintAll();
            }
            if (!foregroundRouteChecked) return;
            bool changed = foregroundCheckedVersion != ForegroundCheckVersion(layer) || !foregroundBookmarks.Any(s => s.MatchesFraming(camera));
            if (changed)
            {
                EditorGUILayout.HelpBox("镜头画幅、图层或构图参数已变。更新相关书签，再检查路线。", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField($"已检查 {foregroundBookmarks.Count} 个机位 · {foregroundRouteRisks.Count} 处风险");
            foreach (var risk in foregroundRouteRisks.Take(6))
                if (GUILayout.Button($"书签 {risk.view + 1} · {risk.name} {risk.message}")) FocusForegroundRisk(risk);
        }

        private Hash128 ForegroundCheckVersion(TerrainLayer layer) =>
            Hash128.Compute(JsonUtility.ToJson(map.foreground) + JsonUtility.ToJson(layer) +
                root.transform.localToWorldMatrix.ToString() + root.Comparison);

        private static void CollectForegroundRisks(TerrainForegroundView view, Matrix4x4 plane,
            IEnumerable<TerrainPart> pieces, int bookmark, List<ForegroundRisk> risks)
        {
            foreach (var part in pieces)
            {
                Vector3 center = plane.MultiplyPoint3x4(part.Bounds.center);
                string name = part.Art != null ? part.Art.name : "前景件";
                bool near = view.IsTooNear(plane.MultiplyPoint3x4(part.A)) || view.IsTooNear(plane.MultiplyPoint3x4(part.B))
                    || view.IsTooNear(plane.MultiplyPoint3x4(part.C)) || view.IsTooNear(plane.MultiplyPoint3x4(part.D));
                if (near)
                {
                    risks.Add(new ForegroundRisk { view = bookmark, name = name, position = center, message = "图件触及近裁剪" });
                    continue;
                }
                foreach (var edge in TerrainForegroundView.CutSegments(part))
                {
                    if (!view.SeesEdge(plane, edge.start, edge.end)) continue;
                    risks.Add(new ForegroundRisk {
                        view = bookmark, name = name, position = plane.MultiplyPoint3x4((edge.start + edge.end) * .5f),
                        message = "标注裁边进入视口，确认是否有遮盖"
                    });
                }
            }
        }



        private void FocusForegroundRisk(ForegroundRisk risk)
        {
            foregroundBookmarkIndex = risk.view;
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(new Bounds(risk.position, Vector3.one * 3), false);
        }

        private void DrawForegroundCameraGuides(SceneView scene)
        {
            var camera = ScaleCamera();
            var layer = ForegroundLayer;
            if (!foregroundCameraOpen || !foregroundViewGuide || root == null || camera == null || layer == null ||
                camera.gameObject.scene != root.gameObject.scene) return;
            bool bookmarked = foregroundBookmarkIndex >= 0 && foregroundBookmarkIndex < foregroundBookmarks.Count;
            var view = bookmarked ? foregroundBookmarks[foregroundBookmarkIndex] : new TerrainForegroundView(camera);
            var plane = bookmarked
                ? TerrainWorkshopBake.ForegroundDisplayPlaneAt(root.transform, layer, view.Position,
                    camera.TryGetComponent<SideViewCameraFollow>(out _))
                : ForegroundDisplayMatrix(layer, camera);
            var prior = Handles.color;
            if (view.TryFootprint(plane, out var corners))
            {
                Handles.color = bookmarked ? new Color(.63f, .68f, 1) : new Color(.56f, .88f, .75f);
                for (int i = 0; i < corners.Length; i++)
                    Handles.DrawDottedLine(plane.MultiplyPoint3x4(corners[i]), plane.MultiplyPoint3x4(corners[(i + 1) % corners.Length]), 4);
            }
            var selected = SelectedForegroundPiece;
            if (selected != null)
                foreach (var edge in TerrainForegroundView.CutSegments(selected))
                {
                    Handles.color = view.SeesEdge(plane, edge.start, edge.end) ? new Color(1, .43f, .25f) : new Color(1, .79f, .4f);
                    Handles.DrawAAPolyLine(3, plane.MultiplyPoint3x4(edge.start), plane.MultiplyPoint3x4(edge.end));
                }
            Handles.color = prior;
        }
    }
}
