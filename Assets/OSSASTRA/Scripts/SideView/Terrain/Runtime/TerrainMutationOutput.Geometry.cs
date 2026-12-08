/* 求出地表原片段、挖掘显露带和地下双网格，保留无关区的作者位置。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal sealed partial class TerrainMutationOutput
    {
        private Dictionary<BatchKey, List<TerrainSurfacePolygon>> BuildGeometry(TerrainSolution basis,
            TerrainSolution current, TerrainModificationSnapshot snapshot, TerrainInteriorStyle style)
        {
            var map = workshop.map;
            float cell = TerrainScale.Cell(map);
            float chunk = cell * ChunkCells;
            var displaced = new HashSet<TerrainPoint>(snapshot.DisplacedOriginals);
            var reveal = TerrainInteriorGeometry.Reveal(snapshot.Original, snapshot.Current, snapshot.Changed, displaced, style);
            var shells = (style?.shellMarks ?? Enumerable.Empty<TerrainShellMark>())
                .Where(mark => mark?.art != null && mark.fill.width > 0 && mark.fill.height > 0)
                .ToLookup(mark => mark.art);
            var result = new Dictionary<BatchKey, List<TerrainSurfacePolygon>>();
            var currentAttachedKeys = new HashSet<(string, string)>(current.Parts
                .Where(AttachedToTerrain).Select(part => (part.DecorGroup?.id, part.Key)));
            var cleared = displaced.OrderBy(point => point.y).ThenBy(point => point.x)
                .Select(point => (cell: CellRect(point, cell), facingAir: CutClearance(snapshot.Original, point, cell))).ToArray();
            var revealedAreas = reveal.Cells.OrderBy(point => point.y).ThenBy(point => point.x)
                .Select(point => (point, rect: CellRect(point, cell))).ToArray();
            foreach (var part in basis.Parts.Where(IsTerrainPart))
            {
                if (map.UsesMesh(part.Layer, part.LayerId)) continue;
                if (AttachedToTerrain(part) && !currentAttachedKeys.Contains((part.DecorGroup?.id, part.Key)))
                    continue;
                if (part.DecorAttached && part.DecorGroup != null &&
                    displaced.Contains(new TerrainPoint(part.DecorSupport.x, part.DecorSupport.y)))
                    continue;

                bool shell = part.Layer == TerrainLayerKind.Border;
                var polygon = TerrainSurfacePolygon.FromPart(part);
                var fragments = new List<TerrainSurfacePolygon> { polygon };
                if (shell || part.Layer == TerrainLayerKind.Body || AttachedToTerrain(part))
                foreach (var (inside, facingAir) in cleared)
                {
                    var rect = shell ? facingAir : inside;
                    if (polygon.Bounds.Overlaps(rect))
                        fragments = fragments.SelectMany(piece => TerrainSurfacePolygon.Subtract(piece, rect)).ToList();
                }
                if (shell && part.Art != null)
                {
                    var originalUv = part.Art.UV;
                    foreach (var mark in shells[part.Art])
                    {
                        var normalized = Rect.MinMaxRect(Mathf.Clamp01(mark.fill.xMin), Mathf.Clamp01(mark.fill.yMin),
                            Mathf.Clamp01(mark.fill.xMax), Mathf.Clamp01(mark.fill.yMax));
                        var uv = new Rect(originalUv.position + Vector2.Scale(normalized.position, originalUv.size),
                            Vector2.Scale(normalized.size, originalUv.size));
                        foreach (var (point, rect) in revealedAreas)
                        {
                            if (polygon.Bounds.Overlaps(rect))
                                fragments = fragments.SelectMany(piece => TerrainSurfacePolygon.LetFillShow(piece, uv,
                                    rect, position => reveal.AlphaAt(position / cell, point) * Mathf.Clamp01(mark.strength))).ToList();
                        }
                    }
                }

                var depth = shell || part.Layer == TerrainLayerKind.Body ? 0 : part.DisplayDepth(map);
                foreach (var fragment in fragments)
                    Add(fragment, part.Layer, part.LayerId, part.DecorGroup?.id, part.SortOrder(map), part.Light(map),
                        part.Parallax(map), depth, part.DisplayFocus(map), part.Art?.Image, part.Tint,
                        part.Layer == TerrainLayerKind.Body);
            }

            foreach (var part in current.Parts.Where(IsTerrainPart))
            {
                if (map.UsesMesh(part.Layer, part.LayerId) || part.Art?.contactShadow?.enabled != true) continue;
                foreach (var strip in TerrainContactShadow.BrushStrips(part, current))
                    Add(TerrainSurfacePolygon.FromPart(strip), part.Layer, part.LayerId, part.DecorGroup?.id,
                        strip.SortOrder(map), part.Light(map), part.Parallax(map), part.DisplayDepth(map),
                        part.DisplayFocus(map), null, strip.Tint, false);
            }

            if (map.Visible(TerrainLayerKind.Body) && !map.UsesMesh(TerrainLayerKind.Body) && reveal.Cells.Count != 0)
            {
                var body = map.Layer(TerrainLayerKind.Body);
                var crosses = reveal.Cells.SelectMany(point => new[] { point, point.Offset(1, 0),
                    point.Offset(0, 1), point.Offset(1, 1) }).Distinct().OrderBy(point => point.y).ThenBy(point => point.x);
                foreach (var cross in crosses)
                {
                    int mask = TerrainInteriorGeometry.MaskAt(snapshot.Current, cross);
                    var maskArt = style?.maskArt != null && style.maskArt.Length > mask ? style.maskArt[mask] : null;
                    bool useMaskArt = maskArt?.Image != null;
                    var tint = style?.tint ?? new Color(.32f, .30f, .29f, 1);
                    foreach (var quarter in TerrainInteriorGeometry.Quarters(mask, cross))
                    {
                        if (!reveal.Contains(quarter.cell)) continue;
                        var bounds = new Rect(quarter.bounds.position * cell, quarter.bounds.size * cell);
                        var uv = quarter.uv;
                        if (useMaskArt)
                        {
                            var normalized = quarter.bounds.position - new Vector2(cross.x - .5f, cross.y - .5f);
                            uv = new Rect(maskArt.UV.position + Vector2.Scale(normalized, maskArt.UV.size), maskArt.UV.size * .5f);
                        }
                        var fragment = TerrainSurfacePolygon.Quad(bounds, uv)
                            .MultiplyAlpha(position => reveal.AlphaAt(position / cell, quarter.cell));
                        if (fragment == null) continue;
                        Add(fragment, TerrainLayerKind.Body, body.Id, null,
                            body.order + 1, body.light, 0, 0, TerrainFocusGroup.Sharp,
                            useMaskArt ? maskArt.Image : style?.texture, tint, true);
                    }
                }
            }
            return result;

            void Add(TerrainSurfacePolygon polygon, TerrainLayerKind layer, string layerId, string group, int order,
                float light, float parallax, float depth, TerrainFocusGroup focus, Texture2D image, Color tint, bool split)
            {
                var bounds = polygon.Bounds;
                if (!split)
                {
                    Write(polygon, Mathf.FloorToInt(bounds.center.x / chunk), Mathf.FloorToInt(bounds.center.y / chunk));
                    return;
                }
                int left = Mathf.FloorToInt(bounds.xMin / chunk), bottom = Mathf.FloorToInt(bounds.yMin / chunk);
                int right = Mathf.CeilToInt(bounds.xMax / chunk), top = Mathf.CeilToInt(bounds.yMax / chunk);
                for (int y = bottom; y < top; y++)
                for (int x = left; x < right; x++)
                {
                    if (left + 1 == right && bottom + 1 == top) Write(polygon, x, y);
                    else
                    {
                        var clipped = TerrainSurfacePolygon.Intersect(polygon, new Rect(x * chunk, y * chunk, chunk, chunk));
                        if (clipped != null) Write(clipped, x, y);
                    }
                }

                void Write(TerrainSurfacePolygon item, int x, int y)
                {
                    var key = new BatchKey(x, y, layer, layerId, group, order, Mathf.Clamp01(light), parallax, depth, focus, image, tint);
                    if (!result.TryGetValue(key, out var polygons)) result.Add(key, polygons = new List<TerrainSurfacePolygon>());
                    polygons.Add(item);
                }
            }
        }

        private static bool AttachedToTerrain(TerrainPart part) => IsTerrainPart(part) &&
            (part.DecorAttached || part.DecorGroup == null && part.Slot == TerrainSlot.Attached && part.Layer == TerrainLayerKind.Decor);

        private static bool IsTerrainPart(TerrainPart part) =>
            part.Layer == TerrainLayerKind.Body || part.Layer == TerrainLayerKind.Border ||
            part.Layer == TerrainLayerKind.Decor || TerrainMap.IsDecorSide(part.Layer);

        private static Rect CellRect(TerrainPoint point, float cell) => new Rect(point.x * cell, point.y * cell, cell, cell);

        private static Rect CutClearance(TerrainGrid original, TerrainPoint point, float cell)
        {
            // Keep overhangs beside surviving stones; remove only air-side projections of the point that was dug.
            const float projection = .32f;
            var bounds = CellRect(point, cell);
            if (!original.TryGetKit(point.Offset(-1, 0), out _)) bounds.xMin -= cell * projection;
            if (!original.TryGetKit(point.Offset(1, 0), out _)) bounds.xMax += cell * projection;
            if (!original.TryGetKit(point.Offset(0, -1), out _)) bounds.yMin -= cell * projection;
            if (!original.TryGetKit(point.Offset(0, 1), out _)) bounds.yMax += cell * projection;
            return bounds;
        }
    }
}
