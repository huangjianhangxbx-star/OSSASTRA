using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private void DrawBackgroundScene(SceneView scene)
        {
            if (backgroundControl != 0 && gestureView != scene) return;
            var layer = map != null ? BackgroundLayer : null;
            if (!CanEditBackgroundLayer(layer) || (backgroundTool == BackgroundTool.Region && !CanDrawBackgroundRegion()))
            { CancelBackgroundGesture(); return; }
            var plane = EditingPlane(layer, false);
            var e = Event.current;
            if (backgroundControl != 0 && (!GestureMatches(scene, plane, layer.Id) ||
                GUIUtility.hotControl != backgroundControl || e.type == EventType.Ignore || e.type == EventType.MouseLeaveWindow ||
                (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)))
            {
                CancelBackgroundGesture();
                scene.Repaint();
                return;
            }
            if (e.type == EventType.Repaint)
            {
                DrawBackgroundGuides(plane);
                return;
            }
            if (layer.presentation == TerrainPresentation.Mesh3D && backgroundTool == BackgroundTool.Select) return;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(id);
            if (e.alt || e.button != 0 || (e.type != EventType.MouseDown && e.type != EventType.MouseDrag && e.type != EventType.MouseUp)) return;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (!TerrainLayerSpace.TryAuthorPoint(plane, ray, out var local)) { CancelBackgroundGesture(); return; }
            var cells = local / TerrainScale.Cell(map);
            if (e.type == EventType.MouseDown && HandleUtility.nearestControl == id)
            {
                if (backgroundTool == BackgroundTool.Select) SelectBackgroundAt(ray, cells, e);
                if (backgroundTool == BackgroundTool.Select && BackgroundLandmark == null && BackgroundPiece == null)
                { e.Use(); scene.Repaint(); return; }
                if (NeedsBackgroundRegion && BackgroundRegion == null)
                { status = "先选择或画出构图区。"; Repaint(); e.Use(); return; }
                backgroundControl = id;
                GUIUtility.hotControl = id;
                backgroundDown = backgroundPointer = cells;
                backgroundScreenDown = e.mousePosition;
                backgroundDragged = false;
                RememberGesture(scene, plane, layer.Id);
                e.Use();
                scene.Repaint();
                return;
            }
            if (backgroundControl == 0 || GUIUtility.hotControl != backgroundControl) return;
            backgroundPointer = cells;
            backgroundDragged |= (e.mousePosition - backgroundScreenDown).sqrMagnitude > 9;
            if (e.type == EventType.MouseUp)
            {
                bool commit = backgroundDragged;
                var start = backgroundDown;
                CancelBackgroundGesture();
                if (commit) CommitBackgroundGesture(start, cells);
            }
            e.Use();
            scene.Repaint();
            Repaint();
        }

        private bool NeedsBackgroundRegion => backgroundTool == BackgroundTool.Opening ||
            backgroundTool == BackgroundTool.Allow || backgroundTool == BackgroundTool.Blank;

        private void SelectBackgroundAt(Ray ray, Vector2 cells, Event e)
        {
            var layer = BackgroundLayer;
            var hits = VisibleRayHits(map, result, root.transform, ray, p => p.Layer == layer.kind &&
                (p.Art != null && !string.IsNullOrEmpty(p.BackgroundRegionId) || !string.IsNullOrEmpty(p.BackgroundLandmarkId)) &&
                map.Layer(p.Layer, p.LayerId)?.Id == layer.Id);
            int previous = Array.FindIndex(hits, p => p.Key == backgroundPieceKey ||
                (backgroundLandmarkId != null && p.BackgroundLandmarkId == backgroundLandmarkId));
            ClearBackgroundPiece();
            if (hits.Length > 0)
            {
                var hit = hits[e.control || e.command ? (previous + 1) % hits.Length : 0];
                backgroundLandmarkId = hit.BackgroundLandmarkId;
                if (string.IsNullOrEmpty(backgroundLandmarkId))
                {
                    backgroundLandmarkId = null;
                    backgroundPieceKey = hit.Key;
                    if (backgroundRegionId != hit.BackgroundRegionId) backgroundPiecePage = 0;
                    backgroundRegionId = hit.BackgroundRegionId;
                }
            }
            else
            {
                var region = map.background.regions.FirstOrDefault(r => r != null && r.bounds.Contains(cells));
                if (region != null && backgroundRegionId != region.id)
                {
                    backgroundRegionId = region.id;
                    backgroundPiecePage = 0;
                }
            }
            status = hits.Length > 0 ? null : "此处未选中图件。可从「本层图件」点缩略图定位和编辑。";
            Repaint();
        }

        private void CancelBackgroundGesture()
        {
            if (backgroundControl != 0 && GUIUtility.hotControl == backgroundControl) GUIUtility.hotControl = 0;
            backgroundControl = 0;
            backgroundDragged = false;
        }

        private static Rect DraggedBackgroundRect(Vector2 a, Vector2 b)
        {
            return Rect.MinMaxRect(Mathf.Floor(Mathf.Min(a.x,b.x)), Mathf.Floor(Mathf.Min(a.y,b.y)),
                Mathf.Ceil(Mathf.Max(a.x,b.x)), Mathf.Ceil(Mathf.Max(a.y,b.y)));
        }

        private void CommitBackgroundGesture(Vector2 start, Vector2 end)
        {
            if (map == null || !CanEditBackgroundLayer(BackgroundLayer)) return;
            var data = map.background;
            var region = BackgroundRegion;
            if (backgroundTool == BackgroundTool.Select)
            {
                var landmark = BackgroundLandmark;
                var piece = BackgroundPiece;
                if (landmark != null && !landmark.locked) EditLandmark(landmark, "移动共享巨构", () => landmark.bounds.position += end - start);
                else if (piece != null && !piece.Locked && !data.edits.Any(change => change.key == piece.Key && change.locked))
                    EditPiece(piece, "移动背景单件", () => data.Edit(piece).offset += end - start);
                return;
            }
            var rect = DraggedBackgroundRect(start, end);
            if (!ValidBackgroundRect(rect)) return;
            if (backgroundTool == BackgroundTool.Region)
            {
                if (CanDrawBackgroundRegion()) CreateBackgroundRegion(rect, newBackgroundPreset);
                return;
            }
            if (backgroundTool == BackgroundTool.Landmark)
            {
                if (data.theme.landmark == null || data.theme.landmark.Image == null)
                { status = "主题中尚未指定共享巨构图件。"; return; }
                var added = new TerrainBackgroundLandmark
                {
                    id = Guid.NewGuid().ToString("N"), label = "共享巨构 " + (data.landmarks.Count + 1), bounds = rect
                };
                EditLandmark(added, "放置地图级共享巨构", () =>
                {
                    data.landmarks.Add(added);
                    region?.landmarkIds.Add(added.id);
                });
                backgroundLandmarkId = added.id;
                backgroundTool = BackgroundTool.Select;
                status = "已放置共享巨构，可从其他构图区勾选引用。";
                return;
            }
            if (region == null) return;
            var clipped = Rect.MinMaxRect(Mathf.Max(rect.xMin, region.bounds.xMin), Mathf.Max(rect.yMin, region.bounds.yMin),
                Mathf.Min(rect.xMax, region.bounds.xMax), Mathf.Min(rect.yMax, region.bounds.yMax));
            if (!ValidBackgroundRect(clipped)) { status = $"笔画在「{region.label}」范围外。"; return; }
            var boxes = backgroundTool == BackgroundTool.Opening ? region.openings :
                backgroundTool == BackgroundTool.Allow ? region.allowed : region.blanks;
            string label = backgroundTool == BackgroundTool.Opening ? "背墙开口" : backgroundTool == BackgroundTool.Allow ? "普通件允许区" : "背景留白";
            EditBackgroundRegion(region, "绘制" + label, () => boxes.Add(clipped));
            status = $"已更新「{region.label}」的{label}。";
        }

        private void CreateBackgroundRegion(Rect bounds, TerrainBackgroundPreset preset)
        {
            var regions = map.background.regions;
            var added = new TerrainBackgroundRegion
            {
                label = BackgroundPresets[(int)preset] + " " + (regions.Count + 1),
                preset = preset,
                bounds = bounds
            };
            Edit("绘制并生成构图区", () => regions.Add(added));
            ClearBackgroundPiece();
            backgroundRegionId = added.id;
            backgroundTool = BackgroundTool.Select;
            status = $"已生成「{added.label}」 · {bounds.width} × {bounds.height} 格。可在 Game 查看，在工坊保存或撤销。";
        }

        private void DrawBackgroundGuides(Matrix4x4 plane)
        {
            var region = BackgroundRegion;
            var structure = BackgroundLandmark;
            var piece = BackgroundPiece;
            void Outline(Rect cells, Color color)
            {
                DrawBounds(BackgroundLocal(cells), Color.clear, color, plane);
            }
            if (!farBackground && region != null && (showBackgroundGeometry || NeedsBackgroundRegion || backgroundTool == BackgroundTool.Region))
            {
                Outline(region.bounds, new Color(.30f, .75f, .93f));
                if (showBackgroundGeometry || backgroundTool == BackgroundTool.Opening)
                    foreach (var box in region.openings) Outline(box, new Color(1,.72f,.30f));
                if (showBackgroundGeometry || backgroundTool == BackgroundTool.Allow)
                    foreach (var box in region.allowed) Outline(box, new Color(.38f,.82f,.58f));
                if (showBackgroundGeometry || backgroundTool == BackgroundTool.Blank)
                    foreach (var box in region.blanks) Outline(box, new Color(.90f,.48f,.60f));
            }
            if (backgroundTool == BackgroundTool.Select && (structure != null || piece != null))
            {
                var rect = structure != null ? structure.bounds : piece.BackgroundFullBounds;
                if (backgroundControl != 0 && backgroundDragged && !(structure?.locked ?? piece.Locked))
                    rect.position += backgroundPointer - backgroundDown;
                Outline(rect, new Color(1,.8f,.25f));
            }
            else if (backgroundControl != 0 && backgroundDragged)
                Outline(DraggedBackgroundRect(backgroundDown, backgroundPointer), Color.white);
        }
    }
}

