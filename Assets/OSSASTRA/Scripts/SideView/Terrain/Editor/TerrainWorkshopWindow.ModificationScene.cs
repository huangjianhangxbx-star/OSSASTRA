/* Scene 工具把改造框选和接触模板落在真实地形平面上。预览只绘制引导线，松开鼠标后才保存作者规则。 */
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private static readonly Color ModificationBoundary = new Color(.94f, .73f, .30f);
        private static readonly Color ModificationDigArea = new Color(.29f, .90f, .58f);
        private static readonly Color ModificationProtection = new Color(1f, .38f, .33f);
        private static readonly Color ModificationObject = new Color(.62f, .57f, 1f);

        private void ResetModificationSelection()
        {
            CancelModificationGesture();
            protectionId = interestId = null;
            modificationCell = null;
            modificationBrush = ModificationBrush.Inspect;
        }

        private void CancelModificationGesture()
        {
            if (modificationControl != 0 && GUIUtility.hotControl == modificationControl) GUIUtility.hotControl = 0;
            modificationControl = 0;
            modificationStart = modificationEnd = null;
        }

        private void DrawModificationScene(SceneView view)
        {
            var config = map?.modification;
            if (!CanEdit || root.frozen || config?.enabled != true)
            {
                if (modificationStart.HasValue) CancelModificationGesture();
                return;
            }
            var e = Event.current;
            var id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(id);
            if (e.type == EventType.Ignore || e.type == EventType.MouseLeaveWindow ||
                e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && !EditorGUIUtility.editingTextField)
            {
                if (modificationStart.HasValue)
                {
                    CancelModificationGesture();
                    view.Repaint();
                    if (e.type == EventType.KeyDown) e.Use();
                }
                return;
            }
            float size = TerrainScale.Cell(map);
            var plane = EditingPlane(null, false);
            if (!TryPointer(plane, HandleUtility.GUIPointToWorldRay(e.mousePosition), out var position)) return;
            var cell = new TerrainPoint(Mathf.FloorToInt(position.x / size), Mathf.FloorToInt(position.y / size));
            if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && HandleUtility.nearestControl == id)
            {
                modificationCell = cell;
                if (modificationBrush == ModificationBrush.Interest) PlaceInterest(config, cell);
                else if (modificationBrush != ModificationBrush.Inspect)
                {
                    modificationControl = id;
                    GUIUtility.hotControl = id;
                    modificationStart = modificationEnd = cell;
                }
                e.Use();
                view.Repaint();
                Repaint();
            }
            else if (modificationStart.HasValue && GUIUtility.hotControl == modificationControl)
            {
                if (e.type == EventType.MouseDrag)
                {
                    modificationEnd = cell;
                    e.Use();
                    view.Repaint();
                }
                else if (e.type == EventType.MouseUp && e.button == 0)
                {
                    var area = ModificationRectangle(modificationStart.Value, cell);
                    CancelModificationGesture();
                    ApplyModificationStroke(config, area, e.shift);
                    e.Use();
                    view.Repaint();
                }
            }
            if (e.type == EventType.Repaint && showModificationGuides)
                DrawModificationGuides(config, plane);
        }

        private void PlaceInterest(TerrainModificationConfig config, TerrainPoint cell)
        {
            var point = config.interests.FirstOrDefault(x => x != null && x.id == interestId);
            if (point != null && config.Includes(cell))
                EditModification("定位雷达兴趣点", () => point.point = cell);
            else status = point == null ? "请先在雷达列表中选中一项。" : "兴趣点请放在本地图的有效范围内。";
        }

        internal static RectInt ModificationRectangle(TerrainPoint a, TerrainPoint b) =>
            new RectInt(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Abs(a.x - b.x) + 1, Mathf.Abs(a.y - b.y) + 1);

        private void ApplyModificationStroke(TerrainModificationConfig config, RectInt area, bool erase)
        {
            var source = ActiveProtection(config);
            var anchor = source?.IsObject == true ? TerrainProtectionAnchor.Resolve(root, source.objectId) : new TerrainPoint(0, 0);
            bool editsSource = modificationBrush == ModificationBrush.Protection || modificationBrush == ModificationBrush.Cells && source != null;
            if (editsSource && (source == null || !anchor.HasValue))
            {
                status = "请先选择有有效接触点的保护来源。";
                return;
            }
            if (modificationBrush == ModificationBrush.Bounds)
                EditModification("绘制地图改造范围", () => config.bounds = area);
            else if (modificationBrush == ModificationBrush.Protection)
                EditModification("绘制保护范围", () => source.area = new RectInt(area.x - anchor.Value.x, area.y - anchor.Value.y, area.width, area.height));
            else if (modificationBrush == ModificationBrush.Breakable && !erase)
                EditModification("绘制地块挖掘资格", () =>
                {
                    config.breakableAreas.Add(area);
                    config.unbreakableCells.RemoveAll(point => area.Contains(new Vector2Int(point.x, point.y)));
                });
            else if (area.width > 128 || area.height > 128)
                status = "调整单格时，请框选更小的范围。";
            else
                EditModification("调整地块规则", () =>
                {
                    foreach (var p in area.allPositionsWithin)
                    {
                        var absolute = new TerrainPoint(p.x, p.y);
                        if (editsSource)
                        {
                            if (source.TryLocal(absolute, anchor.Value, out var local))
                                SetModificationCell(local, erase, source.added, source.removed);
                        }
                        else SetModificationCell(absolute, erase, config.breakableCells, config.unbreakableCells);
                    }
                });
        }

        private static void SetModificationCell(TerrainPoint cell, bool erase,
            System.Collections.Generic.List<TerrainPoint> positive, System.Collections.Generic.List<TerrainPoint> negative)
        {
            var add = erase ? negative : positive;
            var remove = erase ? positive : negative;
            remove.Remove(cell);
            if (!add.Contains(cell)) add.Add(cell);
        }

        private void DrawModificationGuides(TerrainModificationConfig config, Matrix4x4 plane)
        {
            var grid = map.Read();
            DrawModificationArea(config.bounds, ModificationBoundary, .015f, plane);
            int edge = Mathf.Min(config.boundaryWidth, Mathf.Min(config.bounds.width, config.bounds.height) / 2);
            if (edge > 0)
                DrawModificationArea(new RectInt(config.bounds.x + edge, config.bounds.y + edge,
                    config.bounds.width - edge * 2, config.bounds.height - edge * 2), ModificationBoundary, 0, plane);
            foreach (var area in config.breakableAreas) DrawModificationArea(area, ModificationDigArea, .08f, plane);
            var selected = ActiveProtection(config);
            foreach (var source in config.protections.Where(source => source != null))
            {
                var anchor = source.IsObject ? TerrainProtectionAnchor.Resolve(root, source.objectId) : new TerrainPoint(0, 0);
                if (!anchor.HasValue || !source.blockDig && !source.blockPlace) continue;
                var point = anchor.Value;
                var color = source.IsObject ? ModificationObject : ModificationProtection;
                int pad = source.padding;
                DrawModificationArea(new RectInt(source.area.x + point.x - pad, source.area.y + point.y - pad,
                    source.area.width + pad * 2, source.area.height + pad * 2), color, source == selected ? .13f : .04f, plane);
                if (source.IsObject) MarkModificationPoint(point, source.label, color, plane);
                if (source != selected) continue;
                foreach (var tile in grid.Tiles)
                    if (source.Covers(tile.point, point))
                        DrawModificationArea(new RectInt(tile.point.x, tile.point.y, 1, 1), color, .2f, plane);
                foreach (var extra in source.added)
                    DrawModificationArea(new RectInt(extra.x + point.x, extra.y + point.y, 1, 1), color, .16f, plane);
            }
            foreach (var point in config.interests.Where(point => point != null && point.active))
                MarkModificationPoint(point.point, point.label, Color.cyan, plane);
            if (modificationStart.HasValue && modificationEnd.HasValue)
                DrawModificationArea(ModificationRectangle(modificationStart.Value, modificationEnd.Value), Color.white, .08f, plane);
            else if (modificationCell.HasValue)
                DrawModificationArea(new RectInt(modificationCell.Value.x, modificationCell.Value.y, 1, 1), Color.white, .06f, plane);
        }

        private void DrawModificationArea(RectInt area, Color color, float alpha, Matrix4x4 plane)
        {
            if (area.width <= 0 || area.height <= 0) return;
            float cell = TerrainScale.Cell(map);
            DrawBounds(new Rect(area.x * cell, area.y * cell, area.width * cell, area.height * cell),
                new Color(color.r, color.g, color.b, alpha), color, plane);
        }

        private void MarkModificationPoint(TerrainPoint point, string label, Color color, Matrix4x4 plane)
        {
            var at = plane.MultiplyPoint3x4(new Vector3(point.x + .5f, point.y + .5f) * TerrainScale.Cell(map));
            using var scope = new Handles.DrawingScope(color);
            Handles.DrawWireDisc(at, plane.MultiplyVector(Vector3.forward), TerrainScale.Cell(map) * .21f);
            Handles.Label(at, label);
        }
    }
}
