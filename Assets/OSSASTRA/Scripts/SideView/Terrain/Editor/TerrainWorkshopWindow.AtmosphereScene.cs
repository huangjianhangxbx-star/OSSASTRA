/* Scene 中的氛围布局。鼠标释放后再写入一条可撤销的地图记录。 */
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private enum AtmosphereTool { Select, Resize, Rotate, Region, Spot, Beam, Air, Crop }
        private static readonly Color AtmosphereGuide = new Color(.34f, .77f, .88f);
        private static readonly Color AtmosphereSelectedGuide = new Color(1f, .74f, .32f);
        private static readonly AtmosphereTool[] LightTools =
            { AtmosphereTool.Select, AtmosphereTool.Resize, AtmosphereTool.Rotate, AtmosphereTool.Crop, AtmosphereTool.Spot, AtmosphereTool.Beam, AtmosphereTool.Air };
        private static readonly string[] LightToolLabels = { "选取 / 移动", "缩放", "旋转", "裁切", "放光斑", "放光束", "放薄空气" };
        private AtmosphereTool atmosphereTool;
        private TerrainAtmosphereSpace newAtmosphereSpace = TerrainAtmosphereSpace.Behind;
        private int atmosphereControl;
        private bool atmosphereDragged;
        private Vector2 atmosphereDown, atmospherePointer, atmosphereScreenDown;
        private Matrix4x4 atmosphereGesturePlane;
        private SceneView atmosphereGestureView;
        private float atmosphereGestureViewSize;
        private Quaternion atmosphereGestureViewRotation;
        private Vector3 atmosphereGestureViewPivot;
        private TerrainAtmosphereLight atmosphereGestureLight;
        private TerrainAtmosphereRegion atmosphereGestureRegion;

        private void DrawAtmosphereTools()
        {
            if (!atmosphereSceneTools) return;
            if (atmospherePage == AtmospherePage.Compensation)
            {
                EditorGUILayout.LabelField("在 Scene 点选取样位置，Game 试调时取当前角色的位置。", EditorStyles.wordWrappedMiniLabel);
                return;
            }
            AtmosphereTool next;
            if (atmospherePage == AtmospherePage.Regions)
                next = GUILayout.Toolbar(atmosphereTool == AtmosphereTool.Region ? 1 : 0,
                    new[] { "选取 / 移动", "绘范围" }) == 1 ? AtmosphereTool.Region : AtmosphereTool.Select;
            else
            {
                next = LightTools[Mathf.Max(0, GUILayout.Toolbar(Array.IndexOf(LightTools, atmosphereTool), LightToolLabels))];
                if (IsPlacementTool(next))
                    newAtmosphereSpace = (TerrainAtmosphereSpace)EditorGUILayout.Popup("新光域的合成位置", (int)newAtmosphereSpace, AtmosphereSpaceLabels);
            }
            if (next != atmosphereTool)
            {
                atmosphereTool = next;
                atmospherePlacementPreset = null;
                CancelAtmosphereGesture();
                SceneView.RepaintAll();
            }
            string hint = next switch
            {
                AtmosphereTool.Resize => "拖动选中光域的一角，围绕锚点缩放。",
                AtmosphereTool.Rotate => "绕选中光域的锚点拖动。",
                AtmosphereTool.Crop => "给选中光域拖出裁切框。",
                AtmosphereTool.Region => "拖出一个局部氛围范围。",
                AtmosphereTool.Select => "点选轮廓后拖动。重叠光域用 Ctrl 点击轮换。",
                _ => "点击放置默认尺寸，拖动可以指定大小。"
            };
            EditorGUILayout.LabelField(hint, EditorStyles.wordWrappedMiniLabel);
        }

        private Camera AtmosphereDisplayCamera => root != null ? ScaleCamera() : null;

        private Matrix4x4 AtmospherePlane(TerrainAtmosphereSpace space) =>
            TerrainAtmosphereRuntime.Plane(root, space, AtmosphereDisplayCamera);

        private static bool IsPlacementTool(AtmosphereTool tool) =>
            tool == AtmosphereTool.Spot || tool == AtmosphereTool.Beam || tool == AtmosphereTool.Air;

        private void DrawAtmosphereScene(SceneView scene)
        {
            if (atmosphereControl != 0 && atmosphereGestureView != scene) return;
            if (root == null || root.map != map || AtmosphereData?.enabled != true || !atmosphereSceneTools)
            {
                CancelAtmosphereGesture();
                return;
            }
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                DrawAtmosphereGuides();
                return;
            }
            if (!CanEditAtmosphere || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                CancelAtmosphereGesture();
                return;
            }
            var space = atmospherePage == AtmospherePage.Lights
                ? IsPlacementTool(atmosphereTool) ? newAtmosphereSpace :
                    (atmosphereGestureLight ?? SelectedAtmosphereLight)?.space ?? TerrainAtmosphereSpace.Behind
                : TerrainAtmosphereSpace.Behind;
            var plane = AtmospherePlane(space);
            if (atmosphereControl != 0 && (GUIUtility.hotControl != atmosphereControl ||
                atmosphereGesturePlane != plane || scene.rotation != atmosphereGestureViewRotation ||
                scene.pivot != atmosphereGestureViewPivot || !Mathf.Approximately(scene.size, atmosphereGestureViewSize) ||
                e.type == EventType.Ignore || e.type == EventType.MouseLeaveWindow ||
                e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape))
            {
                CancelAtmosphereGesture();
                if (e.type == EventType.KeyDown) e.Use();
                scene.Repaint();
                return;
            }

            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(control);
            if (e.alt || e.button != 0 || (e.type != EventType.MouseDown && e.type != EventType.MouseDrag && e.type != EventType.MouseUp)) return;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (e.type == EventType.MouseDown)
            {
                if (HandleUtility.nearestControl != control) return;
                if (atmospherePage == AtmospherePage.Lights && atmosphereTool == AtmosphereTool.Select)
                {
                    PickAtmosphereLight(ray, e.control || e.command);
                    if (SelectedAtmosphereLight != null) plane = AtmospherePlane(SelectedAtmosphereLight.space);
                }
                if (!TerrainLayerSpace.TryAuthorPoint(plane, ray, out var start)) return;
                if (atmospherePage == AtmospherePage.Compensation)
                {
                    atmosphereProbe = start;
                }
                else
                {
                    if (atmospherePage == AtmospherePage.Regions && atmosphereTool == AtmosphereTool.Select)
                        atmosphereRegionId = AtmosphereData.regions.Where(item => item != null && item.bounds.Contains(start))
                            .Reverse().OrderByDescending(item => item.priority).FirstOrDefault()?.id;
                    bool mayDrag = atmospherePage == AtmospherePage.Regions
                        ? atmosphereTool == AtmosphereTool.Region || SelectedAtmosphereRegion != null
                        : IsPlacementTool(atmosphereTool) || SelectedAtmosphereLight is { locked: false };
                    if (mayDrag) BeginAtmosphereGesture(scene, plane, control, start, e.mousePosition);
                }
            }
            else
            {
                if (atmosphereControl == 0) return;
                if (!TerrainLayerSpace.TryAuthorPoint(atmosphereGesturePlane, ray, out atmospherePointer))
                {
                    CancelAtmosphereGesture();
                    return;
                }
                atmosphereDragged |= (e.mousePosition - atmosphereScreenDown).sqrMagnitude > 9f;
                if (e.type == EventType.MouseUp)
                {
                    CommitAtmosphereGesture();
                    CancelAtmosphereGesture();
                }
            }
            e.Use();
            scene.Repaint();
            Repaint();
        }

        private void PickAtmosphereLight(Ray ray, bool cycle)
        {
            var hits = AtmosphereData.lights.Where(light => light != null && light.visible &&
                TerrainLayerSpace.TryAuthorPoint(AtmospherePlane(light.space), ray, out var point) &&
                (!light.useCrop || light.crop.Contains(point)) && ContainsAtmosphereLight(light, point))
                .Reverse().OrderByDescending(light => light.space).ToArray();
            int next = Array.IndexOf(hits, SelectedAtmosphereLight) + 1;
            SelectAtmosphereLight(hits.Length == 0 ? null : hits[cycle ? next % hits.Length : 0]);
        }

        private static bool ContainsAtmosphereLight(TerrainAtmosphereLight light, Vector2 point)
        {
            Vector2 local = Quaternion.Euler(0, 0, -light.rotation) * (point - light.position);
            return Mathf.Abs(local.x) <= light.size.x * .5f && Mathf.Abs(local.y) <= light.size.y * .5f;
        }

        private void BeginAtmosphereGesture(SceneView scene, Matrix4x4 plane, int id, Vector2 start, Vector2 cursor)
        {
            atmosphereGestureLight = SelectedAtmosphereLight;
            atmosphereGestureRegion = SelectedAtmosphereRegion;
            atmosphereGestureView = scene;
            atmosphereGesturePlane = plane;
            atmosphereGestureViewRotation = scene.rotation;
            atmosphereGestureViewPivot = scene.pivot;
            atmosphereGestureViewSize = scene.size;
            atmosphereDown = atmospherePointer = start;
            atmosphereScreenDown = cursor;
            atmosphereControl = GUIUtility.hotControl = id;
        }

        private void CancelAtmosphereGesture()
        {
            if (atmosphereControl != 0 && GUIUtility.hotControl == atmosphereControl) GUIUtility.hotControl = 0;
            atmosphereControl = 0;
            atmosphereDragged = false;
            atmosphereGestureLight = null;
            atmosphereGestureRegion = null;
            atmosphereGestureView = null;
        }

        private void CommitAtmosphereGesture()
        {
            var data = AtmosphereData;
            var rect = AtmosphereDragRect(atmosphereDown, atmospherePointer);
            bool dragged = atmosphereDragged;
            Vector2 delta = atmospherePointer - atmosphereDown;
            if (atmospherePage == AtmospherePage.Regions)
            {
                if (!dragged) return;
                if (atmosphereTool == AtmosphereTool.Region && ValidBackgroundRect(rect))
                {
                    var region = new TerrainAtmosphereRegion
                    {
                        label = "局部氛围 " + (data.regions.Count + 1),
                        bounds = rect,
                        compensation = MapAtmosphereDefaults(data)
                    };
                    WriteAtmosphere("绘制局部氛围范围", () => data.regions.Add(region));
                    atmosphereRegionId = region.id;
                    atmosphereProbe = rect.center;
                    atmosphereTool = AtmosphereTool.Select;
                }
                else if (atmosphereTool == AtmosphereTool.Select && atmosphereGestureRegion != null)
                    WriteAtmosphere("移动局部氛围范围", () => atmosphereGestureRegion.bounds.position += delta);
                return;
            }
            if (IsPlacementTool(atmosphereTool))
            {
                var shape = atmosphereTool == AtmosphereTool.Beam ? TerrainAtmosphereShape.Beam :
                    atmosphereTool == AtmosphereTool.Air ? TerrainAtmosphereShape.Air : TerrainAtmosphereShape.Spot;
                var light = atmospherePlacementPreset?.CopyAsNew() ?? new TerrainAtmosphereLight
                {
                    shape = shape,
                    label = AtmosphereShapeLabels[(int)shape] + " " + (data.lights.Count + 1),
                    size = DefaultLightSize(shape),
                };
                if (atmospherePlacementPreset != null) light.label += " " + (data.lights.Count + 1);
                bool hasBounds = dragged && ValidBackgroundRect(rect);
                var newPosition = hasBounds ? rect.center : atmosphereDown;
                if (light.useCrop) light.crop.position += newPosition - light.position;
                light.position = newPosition;
                if (hasBounds) light.size = rect.size;
                light.space = newAtmosphereSpace;
                light.locked = false;
                WriteAtmosphere("放置世界光域", () => data.lights.Add(light));
                SelectAtmosphereLight(light);
                atmosphereTool = AtmosphereTool.Select;
                atmospherePlacementPreset = null;
                return;
            }
            var selected = atmosphereGestureLight;
            if (!dragged || selected == null || selected.locked) return;
            switch (atmosphereTool)
            {
                case AtmosphereTool.Select:
                    WriteAtmosphere("移动世界光域", () =>
                    {
                        selected.position += delta;
                        if (selected.useCrop) selected.crop.position += delta;
                    });
                    break;
                case AtmosphereTool.Resize:
                    WriteAtmosphere("缩放世界光域", () => selected.size = ResizedAtmosphereLight(selected));
                    break;
                case AtmosphereTool.Rotate:
                    WriteAtmosphere("旋转世界光域", () => selected.rotation = RotatedAtmosphereLight(selected));
                    break;
                case AtmosphereTool.Crop when ValidBackgroundRect(rect):
                    WriteAtmosphere("绘制世界光域裁切范围", () =>
                    {
                        selected.useCrop = true;
                        selected.crop = rect;
                    });
                    break;
            }
        }

        private static Vector2 DefaultLightSize(TerrainAtmosphereShape shape) => shape switch
        {
            TerrainAtmosphereShape.Beam => new Vector2(5, 12),
            TerrainAtmosphereShape.Air => new Vector2(14, 8),
            _ => new Vector2(8, 6)
        };

        private Vector2 ResizedAtmosphereLight(TerrainAtmosphereLight light)
        {
            Vector2 local = Quaternion.Euler(0, 0, -light.rotation) * (atmospherePointer - light.position);
            return new Vector2(Mathf.Max(.01f, Mathf.Abs(local.x) * 2), Mathf.Max(.01f, Mathf.Abs(local.y) * 2));
        }

        private float RotatedAtmosphereLight(TerrainAtmosphereLight light) => light.rotation +
            Vector2.SignedAngle(atmosphereDown - light.position, atmospherePointer - light.position);

        private static Rect AtmosphereDragRect(Vector2 a, Vector2 b) =>
            Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        private static Rect AtmosphereLightBounds(TerrainAtmosphereLight light)
        {
            Vector2 half = light.size * .5f;
            var rotation = Quaternion.Euler(0, 0, light.rotation);
            Vector3 a = rotation * half;
            Vector3 b = rotation * new Vector2(half.x, -half.y);
            var extents = new Vector2(Mathf.Max(Mathf.Abs(a.x), Mathf.Abs(b.x)),
                Mathf.Max(Mathf.Abs(a.y), Mathf.Abs(b.y)));
            return new Rect(light.position - extents, extents * 2);
        }

        private void FrameAtmosphereLight(TerrainAtmosphereLight light) =>
            FrameAtmosphereBounds(AtmospherePlane(light.space), AtmosphereLightBounds(light));

        private void FrameAtmosphereRegion(TerrainAtmosphereRegion region) =>
            FrameAtmosphereBounds(AtmospherePlane(TerrainAtmosphereSpace.Behind), region.bounds);

        private static void FrameAtmosphereBounds(Matrix4x4 plane, Rect rect)
        {
            if (SceneView.lastActiveSceneView == null) return;
            var bounds = new Bounds(plane.MultiplyPoint3x4(rect.center), Vector3.zero);
            bounds.Encapsulate(plane.MultiplyPoint3x4(rect.min));
            bounds.Encapsulate(plane.MultiplyPoint3x4(rect.max));
            bounds.Encapsulate(plane.MultiplyPoint3x4(new Vector2(rect.xMin, rect.yMax)));
            bounds.Encapsulate(plane.MultiplyPoint3x4(new Vector2(rect.xMax, rect.yMin)));
            bounds.Expand(1);
            SceneView.lastActiveSceneView.Frame(bounds, false);
        }

        private void DrawAtmosphereGuides()
        {
            var terrainPlane = AtmospherePlane(TerrainAtmosphereSpace.Behind);
            bool dragging = atmosphereControl != 0 && atmosphereDragged;
            Vector2 delta = atmospherePointer - atmosphereDown;
            if (atmospherePage == AtmospherePage.Compensation)
            {
                var compensation = AtmosphereData.Resolve(atmosphereProbe);
                var center = atmosphereProbe + compensation.offset;
                if (compensation.enabled && ValidBackgroundRect(new Rect(Vector2.zero, compensation.size)))
                    DrawBounds(new Rect(center - compensation.size * .5f, compensation.size), Color.clear, AtmosphereGuide, terrainPlane);
                Handles.Label(terrainPlane.MultiplyPoint3x4(atmosphereProbe), "角色光斑取样");
                return;
            }
            if (atmospherePage == AtmospherePage.Regions)
            {
                foreach (var region in AtmosphereData.regions)
                {
                    if (region == null || !ValidBackgroundRect(region.bounds)) continue;
                    var rect = region.bounds;
                    bool selected = region == SelectedAtmosphereRegion;
                    if (dragging && atmosphereTool == AtmosphereTool.Select && region == atmosphereGestureRegion) rect.position += delta;
                    DrawBounds(rect, Color.clear, selected ? AtmosphereSelectedGuide : AtmosphereGuide, terrainPlane);
                    if (region.controlsBaseLight && region.feather > 0 && rect.width > 2 * region.feather && rect.height > 2 * region.feather)
                        DrawBounds(Rect.MinMaxRect(rect.xMin + region.feather, rect.yMin + region.feather,
                            rect.xMax - region.feather, rect.yMax - region.feather), Color.clear, AtmosphereGuide, terrainPlane);
                    Handles.Label(terrainPlane.MultiplyPoint3x4(new Vector2(rect.xMin, rect.yMax)), region.label);
                }
            }
            else
            {
                foreach (var light in AtmosphereData.lights)
                {
                    if (light == null) continue;
                    bool selected = light == SelectedAtmosphereLight;
                    if (!selected && (!light.visible || atmosphereSolo)) continue;
                    DrawAtmosphereLightGuide(light, selected, dragging && light == atmosphereGestureLight, delta);
                }
            }
            if (!dragging || !(IsPlacementTool(atmosphereTool) || atmosphereTool == AtmosphereTool.Region ||
                atmosphereTool == AtmosphereTool.Crop)) return;
            DrawBounds(AtmosphereDragRect(atmosphereDown, atmospherePointer), Color.clear, AtmosphereSelectedGuide, atmosphereGesturePlane);
        }

        private void DrawAtmosphereLightGuide(TerrainAtmosphereLight light, bool selected, bool dragging, Vector2 delta)
        {
            var plane = AtmospherePlane(light.space);
            Vector2 position = light.position;
            Vector2 size = light.size;
            float rotation = light.rotation;
            var crop = light.crop;
            if (dragging)
            {
                if (atmosphereTool == AtmosphereTool.Select)
                {
                    position += delta;
                    crop.position += delta;
                }
                if (atmosphereTool == AtmosphereTool.Resize) size = ResizedAtmosphereLight(light);
                if (atmosphereTool == AtmosphereTool.Rotate) rotation = RotatedAtmosphereLight(light);
            }
            Color outline = selected ? AtmosphereSelectedGuide : AtmosphereGuide;
            var quad = plane * Matrix4x4.TRS(position, Quaternion.Euler(0, 0, rotation), Vector3.one);
            switch (light.shape)
            {
                case TerrainAtmosphereShape.Spot:
                    using (new Handles.DrawingScope(outline, quad * Matrix4x4.Scale(new Vector3(size.x, size.y, 1))))
                        Handles.DrawWireDisc(Vector3.zero, Vector3.forward, .5f);
                    break;
                case TerrainAtmosphereShape.Beam:
                    var half = size * .5f;
                    var throat = half.x * .2f;
                    Handles.DrawSolidRectangleWithOutline(new[]
                    {
                        quad.MultiplyPoint3x4(new Vector2(-throat, half.y)), quad.MultiplyPoint3x4(new Vector2(throat, half.y)),
                        quad.MultiplyPoint3x4(new Vector2(half.x, -half.y)), quad.MultiplyPoint3x4(new Vector2(-half.x, -half.y))
                    }, Color.clear, outline);
                    break;
                default:
                    DrawBounds(new Rect(-size * .5f, size), Color.clear, outline, quad);
                    break;
            }
            if (selected)
            {
                Handles.Label(quad.MultiplyPoint3x4(new Vector2(0, size.y * .5f)),
                    light.label + " · " + AtmosphereSpaceLabels[(int)light.space] + (light.locked ? " · 锁定" : ""));
                if (light.useCrop && ValidBackgroundRect(crop)) DrawBounds(crop, Color.clear, new Color(.78f, .65f, 1), plane);
                if (atmosphereTool == AtmosphereTool.Resize || atmosphereTool == AtmosphereTool.Rotate)
                    DrawBounds(new Rect(-size * .5f, size), Color.clear, outline, quad);
            }
        }
    }
}
