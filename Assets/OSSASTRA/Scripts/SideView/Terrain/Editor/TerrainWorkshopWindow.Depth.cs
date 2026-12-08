using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private static readonly string[] SpaceNames = { "兼容艺术视差", "游玩平面", "真实纵深" };
        private static readonly string[] FocusNames = { "清晰", "远景失焦", "近镜失焦" };
        private SceneView gestureView;
        private Matrix4x4 gestureDisplay, gestureCamera;
        private string gestureLayer;

        private static bool TryCaveLayerDefaults(TerrainLayer layer, out TerrainSpaceMode mode, out float depth, out TerrainFocusGroup focus)
        {
            mode = TerrainSpaceMode.TrueDepth;
            focus = TerrainFocusGroup.Sharp;
            if (layer.Id == "depth:canopy" && layer.kind == TerrainLayerKind.Foreground)
            {
                depth = -6; focus = TerrainFocusGroup.Near;
                return true;
            }
            depth = 0;
            if (layer.Id != TerrainMap.DefaultLayerId(layer.kind)) return false;
            switch (layer.kind)
            {
                case TerrainLayerKind.Far: depth = 12; focus = TerrainFocusGroup.Far; break;
                case TerrainLayerKind.Middle: depth = 5; break;
                case TerrainLayerKind.RearDecor: depth = .65f; break;
                case TerrainLayerKind.FrontDecor: depth = -.45f; break;
                default: mode = TerrainSpaceMode.GameplayPlane; break;
            }
            return true;
        }

        private void DrawLayerSpace(TerrainLayer layer)
        {
            var mode = layer.SupportsDepth ? (TerrainSpaceMode)EditorGUILayout.Popup("本地图 · 空间模式", (int)layer.spaceMode, SpaceNames) : layer.spaceMode;
            bool sideDecor = TerrainMap.IsDecorSide(layer.kind);
            float depth = layer.localDepth;
            var focus = layer.focusGroup;
            if (layer.SupportsDepth && mode == TerrainSpaceMode.TrueDepth)
            {
                depth = EditorGUILayout.DelayedFloatField(sideDecor ? "整层修饰深度（地图局部 Z）" : "独立件深度（地图局部 Z）", depth);
                focus = (TerrainFocusGroup)EditorGUILayout.Popup(sideDecor ? "整层修饰清晰度" : "独立件清晰度", (int)focus, FocusNames);
            }
            bool restore = false;
            if (AssetDatabase.GetAssetPath(map) == "Assets/OSSASTRA/SideView/PrivateValidation/OS-RENDER-02/岩洞纵深.asset" &&
                IsUniqueLayer(layer) && TryCaveLayerDefaults(layer, out var defaultMode, out float defaultDepth, out var defaultFocus))
            {
                using var disabled = new EditorGUI.DisabledScope(mode == defaultMode && depth == defaultDepth && focus == defaultFocus);
                restore = GUILayout.Button($"恢复本层岩洞推荐值（Z {defaultDepth:0.###} · {FocusNames[(int)defaultFocus]}）");
                if (restore) { mode = defaultMode; depth = defaultDepth; focus = defaultFocus; }
            }
            if (mode != layer.spaceMode || depth != layer.localDepth || focus != layer.focusGroup)
            {
                if (float.IsNaN(depth) || float.IsInfinity(depth)) return;
                CancelStroke();
                Edit(restore ? "恢复本层岩洞推荐纵深" : "修改本地图图层纵深", () => { layer.spaceMode = mode; layer.localDepth = depth; layer.focusGroup = focus; });
            }
            if (root == null) return;
            var center = root.transform.TransformPoint(Vector3.forward * layer.DisplayDepth(false));
            var camera = ScaleCamera();
            string info = $"世界 Z {center.z:0.###}　层排序 {layer.order}";
            if (camera != null)
            {
                float gameplay = Vector3.Dot(root.transform.position - camera.transform.position, camera.transform.forward);
                float distance = Vector3.Dot(center - camera.transform.position, camera.transform.forward);
                info += distance <= camera.nearClipPlane || distance >= camera.farClipPlane ? "　超出游戏相机裁剪范围" :
                    $"　游戏相机倍率 {(camera.orthographic ? 1f : gameplay / distance):0.###}×";
            }
            GUILayout.Label(info, EditorStyles.wordWrappedMiniLabel);
            if (sideDecor && mode == TerrainSpaceMode.TrueDepth)
                GUILayout.Label("按地形轮廓确定摆放位置，本层直段、转角与手摆件共用上述深度。", EditorStyles.wordWrappedMiniLabel);
            else if (!layer.SupportsDepth || mode == TerrainSpaceMode.TrueDepth)
                GUILayout.Label(layer.SupportsDepth ? "有地形支撑的贴附件保持在游玩平面。" : "地形与碰撞共用游玩平面。", EditorStyles.miniLabel);
        }

        private Matrix4x4 EditingPlane(TerrainLayer layer, bool attached, TerrainDecorGroup group=null)
            => TerrainWorkshopBake.DisplayPlane(root.transform, layer, attached, group);

        private Matrix4x4 GroupPlane(TerrainDecorGroup group)
            => EditingPlane(map.DecorLayer(group), group.family != null || !group.Foreground || group.attached, group);

        private void RememberGesture(SceneView view, Matrix4x4 display, string layer)
        {
            gestureView = view; gestureDisplay = display; gestureLayer = layer;
            gestureCamera = view.camera.projectionMatrix * view.camera.worldToCameraMatrix;
        }

        private bool GestureMatches(SceneView view, Matrix4x4 display, string layer)
            => gestureView == view && gestureDisplay == display && gestureLayer == layer &&
               gestureCamera == view.camera.projectionMatrix * view.camera.worldToCameraMatrix;

        private void CancelDepthGesture()
        {
            CancelStroke();
            status = "目标层、视图或编辑平面已改变，已取消拖动。";
            Repaint();
        }

        private bool TryPointer(Matrix4x4 display, Ray ray, out Vector2 point)
        {
            if (TerrainLayerSpace.TryAuthorPoint(display, ray, out point)) return true;
            if (pieceControl != 0 || decorControl != 0 || from.HasValue) CancelStroke();
            if (Event.current.type == EventType.MouseDown)
            {
                status = "无法与编辑平面相交，请转向目标层后再绘制。";
                Repaint();
            }
            return false;
        }
    }
}
