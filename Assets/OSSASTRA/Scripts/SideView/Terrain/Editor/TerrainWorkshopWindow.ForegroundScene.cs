/* 近镜构图 Scene 工具。先求显示平面的逆映射，再以作者坐标暂存、采用或撤销。 */
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private int foregroundControl;
        private Vector2 foregroundDown, foregroundPointer, foregroundDraftStart, foregroundDraftEnd;
        private TerrainForegroundRegion foregroundGestureRegion, foregroundDraftRegion;
        private TerrainPart foregroundGesturePiece;
        private ForegroundTool foregroundDraftTool;
        private TerrainSolution foregroundDraftResult;

        private void DrawForegroundScene(SceneView scene)
        {
            if (root == null || map == null || root.map != map || ForegroundData?.enabled != true || ForegroundLayer == null)
            {
                CancelForegroundGesture();
                return;
            }
            var e = Event.current;
            var region = CurrentForegroundRegion;
            var layer = ForegroundLayer;
            // Scene 命中按当前已绘制的画片变换。镜头检查另外预估游戏运行后的视差。
            var plane = TerrainWorkshopBake.DisplayPlane(root.transform, layer, false);
            if (e.type == EventType.Repaint)
            {
                DrawForegroundSceneSelection(scene, region, plane);
                DrawForegroundCameraGuides(scene);
                return;
            }
            if (!CanEditForegroundLayer || !foregroundSceneTools || region == null || !IsLayerShown(layer.kind, layer.Id))
            {
                CancelForegroundGesture();
                return;
            }
            if (foregroundControl != 0 && gestureView != scene) return;
            if (foregroundControl != 0 && (GUIUtility.hotControl != foregroundControl ||
                !GestureMatches(scene, plane, layer.Id) || CurrentForegroundRegion != foregroundGestureRegion ||
                e.type == EventType.Ignore || e.type == EventType.MouseLeaveWindow))
            {
                CancelForegroundGesture();
                return;
            }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && !EditorGUIUtility.editingTextField)
            {
                bool handled = foregroundControl != 0 || foregroundDraftRegion != null || foregroundPieceKey != null;
                CancelForegroundGesture();
                ClearForegroundDraft();
                foregroundPieceKey = null;
                if (handled) e.Use();
                scene.Repaint();
                Repaint();
                return;
            }
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(control);
            if (!TerrainLayerSpace.TryAuthorPoint(plane, HandleUtility.GUIPointToWorldRay(e.mousePosition), out var local))
            {
                if (e.type == EventType.MouseUp) CancelForegroundGesture();
                return;
            }
            var author = local / TerrainScale.Cell(map);
            if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && HandleUtility.nearestControl == control)
            {
                BeginForegroundGesture(scene, region, layer, plane, control, local, author);
                e.Use();
                Repaint();
                scene.Repaint();
                return;
            }
            if (foregroundControl == 0 || GUIUtility.hotControl != foregroundControl) return;
            if (e.type == EventType.MouseDrag)
            {
                foregroundPointer = author;
                e.Use();
                scene.Repaint();
            }
            if (e.type == EventType.MouseUp && e.button == 0)
            {
                FinishForegroundGesture(author);
                e.Use();
                Repaint();
                scene.Repaint();
            }
        }

        private void BeginForegroundGesture(SceneView scene, TerrainForegroundRegion region, TerrainLayer layer,
            Matrix4x4 plane, int control, Vector2 local, Vector2 author)
        {
            if (foregroundTool == ForegroundTool.Place)
            {
                PlaceForegroundPiece(region, author);
                return;
            }
            if (foregroundTool == ForegroundTool.Anchor)
            {
                var material = FindForegroundMaterial(foregroundArt);
                var art = material != null && (material.use & TerrainForegroundUse.Structure) != 0 &&
                    material.role == TerrainForegroundRole.Outline && (region.choices.Count == 0 || region.choices.Contains(foregroundArt))
                    ? foregroundArt : null;
                EditForegroundRegion(region, "新增近镜大结构锚点", () => region.anchors.Add(new TerrainForegroundAnchor
                {
                    position = author, art = art
                }));
                return;
            }
            TerrainPart hit = null;
            if (foregroundTool == ForegroundTool.Select)
            {
                hit = ForegroundPieces.Where(part => (!foregroundOnlyCurrent || part.ForegroundRegionId == region.id) &&
                    part.Art?.Image != null && !part.ForegroundSupport && part.Bounds.Contains(local))
                    .OrderByDescending(part => part.SortOrder(map)).ThenBy(part => part.Bounds.size.sqrMagnitude).FirstOrDefault();
                foregroundPieceKey = hit?.Key;
                replaceForegroundArt = false;
                if (hit == null) return;
                foregroundRegionId = hit.ForegroundRegionId;
                region = CurrentForegroundRegion;
                if (hit.Locked) return;
            }
            else ClearForegroundDraft();
            foregroundGesturePiece = hit;
            foregroundGestureRegion = region;
            foregroundDown = foregroundPointer = author;
            foregroundControl = control;
            RememberGesture(scene, plane, layer.Id);
            GUIUtility.hotControl = control;
        }

        private void FinishForegroundGesture(Vector2 point)
        {
            var piece = foregroundGesturePiece;
            var region = foregroundGestureRegion;
            Vector2 start = foregroundDown;
            CancelForegroundGesture();
            if (region == null || (point - start).sqrMagnitude < .0025f) return;
            if (piece != null)
            {
                ModifyForegroundPiece(region, piece, "拖动近镜前景件", record =>
                {
                    record.position = piece.DecorAnchor + point - start;
                    record.rebound = true;
                });
                return;
            }
            if (foregroundTool != ForegroundTool.Axis && !ValidBackgroundRect(ForegroundRect(start, point))) return;
            foregroundDraftRegion = region;
            foregroundDraftTool = foregroundTool;
            foregroundDraftStart = start;
            foregroundDraftEnd = point;
            var temporary = JsonUtility.FromJson<TerrainForegroundRegion>(JsonUtility.ToJson(region));
            ApplyForegroundDraft(temporary);
            var layout = TerrainForegroundLayout.Solve(map, temporary);
            var candidates = layout.Parts.Where(part => part.Art?.Image != null).ToList();
            foreach (var part in candidates)
            {
                Color tint = part.Tint;
                tint.a *= .56f;
                part.Tint = tint;
            }
            foregroundDraftResult = new TerrainSolution(candidates, layout.Issues.ToList());
        }

        private void PlaceForegroundPiece(TerrainForegroundRegion region, Vector2 author)
        {
            if (foregroundArt?.Image == null)
            {
                status = "请先在前景素材中点选一张图。";
                showForegroundArt = true;
                return;
            }
            var material = FindForegroundMaterial(foregroundArt);
            var size = material != null && material.size.x > 0 && material.size.y > 0
                ? material.size : TerrainScale.StampCells(foregroundArt, map);
            var pivot = material?.pivot ?? new Vector2(.5f, 0);
            var record = TerrainForegroundLayout.CreateManual(foregroundArt, author, size, pivot);
            EditForegroundRegion(region, "手摆近镜前景件", () => region.edits.Add(record));
            foregroundPieceKey = record.key;
            foregroundTool = ForegroundTool.Select;
        }

        private void DrawForegroundDraft(TerrainForegroundRegion region)
        {
            if (foregroundDraftRegion != region || foregroundDraftResult == null) return;
            using var row = new EditorGUILayout.HorizontalScope();
            GUILayout.Label($"试摆 · {foregroundDraftResult.Parts.Count} 件", EditorStyles.miniLabel);
            if (GUILayout.Button("采用这次构图"))
            {
                EditForegroundRegion(region, "采用近镜前景构图试摆", () => ApplyForegroundDraft(region));
                ClearForegroundDraft();
                if (foregroundDraftTool == ForegroundTool.Blank) showForegroundEdits = true;
                SceneView.RepaintAll();
            }
            if (GUILayout.Button("取消试摆"))
            {
                ClearForegroundDraft();
                SceneView.RepaintAll();
            }
        }

        private void ApplyForegroundDraft(TerrainForegroundRegion region)
        {
            switch (foregroundDraftTool)
            {
                case ForegroundTool.Axis:
                    region.axisStart = foregroundDraftStart;
                    region.axisEnd = foregroundDraftEnd;
                    break;
                case ForegroundTool.Area:
                    region.bounds = ForegroundRect(foregroundDraftStart, foregroundDraftEnd);
                    break;
                case ForegroundTool.Blank:
                    region.blanks.Add(ForegroundRect(foregroundDraftStart, foregroundDraftEnd));
                    break;
            }
        }

        private void ClearForegroundDraft()
        {
            foregroundDraftRegion = null;
            foregroundDraftResult = null;
        }

        private void CancelForegroundGesture()
        {
            if (foregroundControl != 0 && GUIUtility.hotControl == foregroundControl) GUIUtility.hotControl = 0;
            foregroundControl = 0;
            foregroundGestureRegion = null;
            foregroundGesturePiece = null;
        }

        private void DrawForegroundSceneSelection(SceneView scene, TerrainForegroundRegion region, Matrix4x4 plane)
        {
            if (!foregroundSceneTools || region == null) return;
            var cell = TerrainScale.Cell(map);
            var cyan = new Color(.31f, .86f, .90f, .9f);
            var orange = new Color(.99f, .62f, .29f, .9f);
            var selected = SelectedForegroundPiece;
            if (selected != null)
            {
                var delta = foregroundGesturePiece == selected ? (foregroundPointer - foregroundDown) * cell : Vector2.zero;
                DrawBounds(new Rect(selected.Bounds.position + delta, selected.Bounds.size), Color.clear, selected.Locked ? orange : cyan,
                    TerrainWorkshopBake.DisplayPlane(root.transform, map, selected));
            }
            if (region.preset == TerrainForegroundPreset.Hanging && region.axisStart != region.axisEnd)
                DrawForegroundAxis(plane, region.axisStart, region.axisEnd, cyan);
            if (region.preset == TerrainForegroundPreset.Clusters && ValidBackgroundRect(region.bounds))
                DrawBounds(ForegroundLocal(region.bounds), Color.clear, cyan, plane);
            if (region.preset == TerrainForegroundPreset.Structure)
            {
                using var color = new Handles.DrawingScope(cyan);
                foreach (var anchor in region.anchors.Where(item => item != null))
                {
                    var world = plane.MultiplyPoint3x4(anchor.position * cell);
                    Handles.DrawWireDisc(world, scene.camera.transform.forward, HandleUtility.GetHandleSize(world) * .045f);
                }
            }
            if (showForegroundEdits || foregroundTool == ForegroundTool.Blank)
                foreach (var blank in region.blanks)
                    DrawBounds(ForegroundLocal(blank), Color.clear, orange, plane);
            if (foregroundControl != 0 && foregroundGesturePiece == null)
                DrawForegroundStroke(plane, foregroundTool, foregroundDown, foregroundPointer);
            if (foregroundDraftRegion == region)
            {
                DrawForegroundStroke(plane, foregroundDraftTool, foregroundDraftStart, foregroundDraftEnd);
                TerrainWorkshopBake.DrawPreview(root.transform, foregroundDraftResult);
            }
        }

        private void DrawForegroundStroke(Matrix4x4 plane, ForegroundTool tool, Vector2 start, Vector2 end)
        {
            var color = tool == ForegroundTool.Blank ? new Color(.98f, .60f, .28f, .9f) : new Color(.42f, .95f, .73f, .95f);
            if (tool == ForegroundTool.Axis) DrawForegroundAxis(plane, start, end, color);
            else DrawBounds(ForegroundLocal(ForegroundRect(start, end)), new Color(color.r, color.g, color.b, .10f), color, plane);
        }

        private void DrawForegroundAxis(Matrix4x4 plane, Vector2 start, Vector2 end, Color color)
        {
            float cell = TerrainScale.Cell(map);
            using var paint = new Handles.DrawingScope(color);
            Handles.DrawLine(plane.MultiplyPoint3x4(start * cell), plane.MultiplyPoint3x4(end * cell), 2);
        }

        private void FrameForegroundPiece(TerrainPart piece)
            => SceneView.lastActiveSceneView?.Frame(PartWorldBounds(piece), false);

        private void FrameForegroundArea(Rect cells)
        {
            var plane = TerrainWorkshopBake.DisplayPlane(root.transform, ForegroundLayer, false);
            var bounds = new Bounds(plane.MultiplyPoint3x4(ForegroundLocal(cells).center), Vector3.zero);
            var local = ForegroundLocal(cells);
            bounds.Encapsulate(plane.MultiplyPoint3x4(local.min));
            bounds.Encapsulate(plane.MultiplyPoint3x4(local.max));
            bounds.Encapsulate(plane.MultiplyPoint3x4(new Vector2(local.xMin, local.yMax)));
            bounds.Encapsulate(plane.MultiplyPoint3x4(new Vector2(local.xMax, local.yMin)));
            SceneView.lastActiveSceneView?.Frame(bounds, false);
        }

        private Rect ForegroundLocal(Rect cells)
        {
            float cell = TerrainScale.Cell(map);
            return new Rect(cells.position * cell, cells.size * cell);
        }

        private static Rect ForegroundRect(Vector2 a, Vector2 b)
            => Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }
}
