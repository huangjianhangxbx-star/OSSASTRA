using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static partial class TerrainAssembly
    {
        // The editor uses this for openings and edits inside an existing region. Changes to
        // extents or ownership order use the full solve, as they can expose adjacent regions.
        public static TerrainSolution SolveBackgroundRegion(TerrainMap map, TerrainSolution baseline, string regionId)
        {
            if (baseline == null || !baseline.HasTerrain(map) || map.background?.enabled != true ||
                map.background.theme == null || string.IsNullOrEmpty(regionId) ||
                !map.background.regions.Any(region => region != null && region.id == regionId))
                return Solve(map);

            var solver = new Solver(map, baseline.Grid, baseline);
            return solver.ReplaceBackground(baseline, regionId, null);
        }

        public static TerrainSolution SolveBackgroundLandmark(TerrainMap map, TerrainSolution baseline, string landmarkId)
        {
            if (baseline == null || !baseline.HasTerrain(map) || map.background?.enabled != true ||
                map.background.theme == null || string.IsNullOrEmpty(landmarkId))
                return Solve(map);
            return new Solver(map, baseline.Grid, baseline).ReplaceBackground(baseline, null, landmarkId);
        }

        private sealed partial class Solver
        {
            public TerrainSolution ReplaceBackground(TerrainSolution baseline, string regionId, string landmarkId)
            {
                if (landmarkId == null) PlaceBackground(regionId);
                else PlaceLandmarks(landmarkId);
                bool Original(TerrainPart p) => landmarkId == null ?
                    p.BackgroundRegionId == regionId : p.BackgroundLandmarkId == landmarkId;
                var merged = baseline.Parts.Where(p => !Original(p)).ToList();
                int at = baseline.Parts.TakeWhile(p => !Original(p)).Count();
                merged.InsertRange(Math.Min(at, merged.Count), parts);
                return new TerrainSolution(merged,
                    baseline.Issues.Where(i => landmarkId == null ? i.BackgroundRegionId != regionId :
                        i.Key != "bg:landmark:" + landmarkId).Concat(issues).ToList(),
                    baseline.blockCells, baseline.decorSurface, baseline.Grid, map, baseline.CollisionBoxes);
            }

            private void PlaceBackground(string onlyRegion = null)
            {
                var bg = map.background;
                if (bg?.enabled != true || bg.theme == null) return;
                var occupied = new List<Rect>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var region in bg.regions)
                {
                    if (region == null || !ValidBackgroundRect(region.bounds)) continue;
                    if (string.IsNullOrEmpty(region.id) || !seen.Add(region.id))
                    {
                        if (onlyRegion == null)
                            BackgroundIssue(region.id, "区域身份为空或重复，请为此区域分配独立身份。", region.bounds.center);
                        continue;
                    }
                    if (onlyRegion == null || region.id == onlyRegion)
                    {
                        PlaceBackgroundRegion(region, occupied);
                        foreach (string id in region.landmarkIds.Distinct())
                            CheckLandmarkReference(region, id);
                    }
                    occupied.Add(region.bounds);
                }

                if (onlyRegion == null) PlaceLandmarks(null);
            }

            private void CheckLandmarkReference(TerrainBackgroundRegion region, string id)
            {
                if (!map.background.landmarks.Any(l => l != null && l.id == id))
                    BackgroundIssue(region.id, "此区域引用的共享巨构已丢失：" + id, region.bounds.center, "bg:landmark:" + id);
            }

            private void PlaceLandmarks(string onlyId)
            {
                var bg = map.background;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var landmark in bg.landmarks)
                {
                    if (landmark == null || onlyId != null && landmark.id != onlyId) continue;
                    if (string.IsNullOrEmpty(landmark.id) || !seen.Add(landmark.id))
                    {
                        BackgroundIssue(null, "共享巨构身份为空或重复。", landmark.bounds.center, "bg:landmark:" + landmark.id);
                        continue;
                    }
                    var art = landmark.art != null ? landmark.art : bg.theme.landmark;
                    if (!HasArt(art) || !ValidBackgroundRect(landmark.bounds))
                    {
                        BackgroundIssue(null, "共享巨构缺少有效图件或尺寸。", landmark.bounds.center, "bg:landmark:" + landmark.id);
                        continue;
                    }
                    foreach (var component in bg.theme.landmarkParts)
                        if (component != null && HasArt(component.art))
                            LandmarkPiece(component.art, component.normalizedBounds, 1);
                    LandmarkPiece(art, bg.theme.landmarkArtBounds, 2);

                    void LandmarkPiece(TerrainArt image, Rect relative, int orderOffset)
                    {
                        if (!ValidBackgroundRect(relative)) return;
                        var rect = new Rect(landmark.bounds.min + Vector2.Scale(relative.min, landmark.bounds.size),
                            Vector2.Scale(relative.size, landmark.bounds.size));
                        var part = AddRectangle("bg:landmark:" + landmark.id, null, TerrainSlot.Attached,
                            TerrainLayerKind.Far, image, null, rect, Color.white, null, "地图共享巨构");
                        if (part == null) return;
                        part.BackgroundLandmarkId = landmark.id;
                        part.BackgroundFullBounds = landmark.bounds;
                        part.Locked = landmark.locked;
                        part.backgroundSortOffset = orderOffset;
                    }
                }
                if (onlyId != null)
                    foreach (var region in bg.regions.Where(r => r != null && r.landmarkIds.Contains(onlyId)))
                        CheckLandmarkReference(region, onlyId);
            }

            private void BackgroundIssue(string regionId, string message, Vector2 position, string key = null)
            {
                issues.Add(new TerrainIssue { BackgroundRegionId = regionId, Key = key ?? "bg:" + regionId,
                    Position = position * cell, Message = message, Slot = TerrainSlot.Attached });
            }

            private void PlaceBackgroundRegion(TerrainBackgroundRegion region, List<Rect> occupied)
            {
                var bg = map.background;
                var theme = bg.theme;
                var owned = new List<Rect> { region.bounds };
                foreach (var earlier in occupied) SubtractBackground(owned, earlier);

                foreach (var area in owned)
                {
                    var air = AddRectangle("bg:" + region.id + ":air", null, TerrainSlot.Attached, TerrainLayerKind.Far,
                        null, null, area, theme.airColor, null, "区域底色");
                    if (air == null) continue;
                    air.BackgroundRegionId = region.id;
                    air.BackgroundFullBounds = region.bounds;
                    air.backgroundSortOffset = -2;
                }
                var ordinary = BackgroundAllowed(owned, region.allowed);
                foreach (var blank in region.blanks) SubtractBackground(ordinary, blank);
                var near = new List<Rect>(ordinary);
                foreach (var hole in region.openings) SubtractBackground(near, hole);

                var edits = new Dictionary<string, TerrainBackgroundEdit>(StringComparer.Ordinal);
                foreach (var edit in bg.edits.Where(e => e != null && e.regionId == region.id && !string.IsNullOrEmpty(e.key)))
                    edits[edit.key] = edit;
                var emitted = new HashSet<string>(StringComparer.Ordinal);

                DrawField("wall", theme.walls, theme.wallSize, TerrainLayerKind.Near, near, theme.wallTint, 0);
                DrawField("column", theme.columns, theme.columnSize, TerrainLayerKind.Near, near, theme.columnTint, 1);
                DrawField("distant", theme.distant, theme.distantSize, TerrainLayerKind.Far, ordinary, theme.distantTint, 0);

                foreach (var edit in edits.Values)
                    if (!emitted.Contains(edit.key))
                        BackgroundIssue(region.id, "规则或范围变更，原单件位置已失效。已保留手调记录，可恢复自动。",
                            edit.capturedBounds.size != Vector2.zero ? edit.capturedBounds.center : region.bounds.center, edit.key);

                void DrawField(string role, TerrainArt[] choices, Vector2 size, TerrainLayerKind layer, List<Rect> mask,
                    Color tint, int orderOffset)
                {
                    var valid = choices?.Where(HasArt).ToArray();
                    if (valid == null || valid.Length == 0) return;
                    if (!ValidBackgroundRect(new Rect(Vector2.zero, size)))
                    {
                        BackgroundIssue(region.id, "背景主题中图件的格尺寸无效。", region.bounds.center);
                        return;
                    }
                    var rect = region.bounds;
                    int x0 = Mathf.FloorToInt(rect.xMin / size.x), x1 = Mathf.CeilToInt(rect.xMax / size.x);
                    int y0 = Mathf.FloorToInt(rect.yMin / size.y), y1 = Mathf.CeilToInt(rect.yMax / size.y);
                    if ((x1 - (double)x0) * (y1 - (double)y0) > 131072)
                    {
                        BackgroundIssue(region.id, "此范围的图件数过多。请检查主题的图件尺寸或拆分构图范围。", rect.center);
                        return;
                    }
                    for (int x = x0; x < x1; x++)
                    {
                        Vector2 run = role == "column" ? BackgroundColumnRun(bg, region, x, size.x) : default;
                        for (int y = y0; y < y1; y++)
                        {
                            if (!BackgroundSlot(region.preset, role, x, y)) continue;
                            string key = FormattableString.Invariant($"bg:{region.id}:{role}:{x}:{y}");
                            emitted.Add(key);
                            edits.TryGetValue(key, out var edit);
                            if (edit?.hidden == true) continue;
                            Rect natural = new Rect(new Vector2(x * size.x, y * size.y), size);
                            Rect full = natural;
                            bool frozen = edit?.locked == true && ValidBackgroundRect(edit.capturedBounds);
                            if (frozen) full = edit.capturedBounds;
                            if (edit != null)
                            {
                                full.position += edit.offset;
                                var overrideSize = edit.sizeOverride;
                                if (overrideSize.x > 0 && overrideSize.y > 0 && float.IsFinite(overrideSize.x) && float.IsFinite(overrideSize.y))
                                    full.size = overrideSize;
                            }
                            // A continuous column keeps its construction and texture through region seams.
                            string rolls = role == "column" ? FormattableString.Invariant($"bg1|{bg.id}|column|{x}") :
                                FormattableString.Invariant($"bg1|{bg.id}|{region.seed}|{key}");
                            var art = valid[(int)(Stable01(rolls) * valid.Length)];
                            if (frozen && HasArt(edit.capturedArt)) art = edit.capturedArt;
                            if (edit?.replacement != null && HasArt(edit.replacement)) art = edit.replacement;
                            if (role == "column")
                                BackgroundColumnSlices(natural, run, theme.columnFootEnd, theme.columnHeadStart, Slice);
                            else
                                Slice(natural.yMin, natural.yMax, 0, 1);

                            void Slice(float yMin, float yMax, float vMin, float vMax)
                            {
                                if (yMax <= yMin) return;
                                var band = Rect.MinMaxRect(full.xMin, full.yMin + (yMin - natural.yMin) / size.y * full.height,
                                    full.xMax, full.yMin + (yMax - natural.yMin) / size.y * full.height);
                                if (!IntersectBackground(full, band, out Rect tile)) return;
                                Rect source = art.UV;
                                var bandUv = new Rect(source.x, source.y + vMin * source.height,
                                    source.width, (vMax - vMin) * source.height);
                                foreach (var allowed in mask)
                                {
                                    if (!IntersectBackground(tile, allowed, out Rect visible)) continue;
                                    var part = AddRectangle(key, null, TerrainSlot.Attached, layer, art, null, visible,
                                        tint, null, role == "wall" ? "连续背墙" : role == "column" ? "近背景柱列" : "普通远景");
                                    if (part == null) continue;
                                    part.BackgroundRegionId = region.id;
                                    part.BackgroundFullBounds = full;
                                    part.backgroundSortOffset = orderOffset;
                                    part.Overridden = edit != null;
                                    part.Locked = edit?.locked == true;
                                    Vector2 lo = Rect.NormalizedToPoint(bandUv, Rect.PointToNormalized(band, visible.min));
                                    Vector2 hi = Rect.NormalizedToPoint(bandUv, Rect.PointToNormalized(band, visible.max));
                                    part.UV = Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y);
                                }
                            }
                        }
                    }
                }
            }

            // Join overlapping/touching author extents before deciding where a column stops.
            // A window merely cuts the existing column, so it never receives an extra capital.
            private static Vector2 BackgroundColumnRun(TerrainBackground bg, TerrainBackgroundRegion owner, int x, float width)
            {
                float sampleX = Mathf.Clamp((x + .5f) * width, owner.bounds.xMin + .00001f, owner.bounds.xMax - .00001f);
                var intervals = bg.regions.Where(r => r != null && ValidBackgroundRect(r.bounds) &&
                    r.bounds.xMin <= sampleX && r.bounds.xMax > sampleX && BackgroundSlot(r.preset, "column", x, 0))
                    .Select(r => r.bounds).OrderBy(r => r.yMin);
                float low = float.PositiveInfinity, high = float.NegativeInfinity;
                foreach (var area in intervals)
                {
                    if (area.yMin > high + .00001f)
                    {
                        if (low <= owner.bounds.center.y && high >= owner.bounds.center.y) break;
                        low = area.yMin;
                        high = area.yMax;
                    }
                    else high = Mathf.Max(high, area.yMax);
                }
                return new Vector2(low, high);
            }

            private static void BackgroundColumnSlices(Rect tile, Vector2 run, float footEnd, float headStart,
                Action<float, float, float, float> draw)
            {
                float foot = Mathf.Clamp(footEnd, 0, .45f), head = Mathf.Clamp(headStart, .55f, 1);
                float naturalHeight = Mathf.Min(tile.height, run.y - run.x);
                float footTop = run.x + foot * naturalHeight, headBase = run.y - (1 - head) * naturalHeight;
                if (foot > 0) draw(run.x, footTop, 0, foot);
                if (head < 1) draw(headBase, run.y, head, 1);
                float y0 = Mathf.Max(footTop, tile.yMin), y1 = Mathf.Min(headBase, tile.yMax);
                float pitch = tile.height * (head - foot);
                int first = Mathf.FloorToInt(y0 / pitch), last = Mathf.CeilToInt(y1 / pitch);
                for (int i = first; i < last; i++)
                {
                    float start = i * pitch;
                    float lo = Mathf.Max(start, y0), hi = Mathf.Min((i + 1) * pitch, y1);
                    draw(lo, hi, foot + (lo - start) / tile.height, foot + (hi - start) / tile.height);
                }
            }

            private static bool BackgroundSlot(TerrainBackgroundPreset preset, string role, int x, int y)
            {
                // All lattice indices use the map origin, including for negative coordinates.
                // Columns in shafts share one vertical axis; hall bays keep broad gaps between piers.
                if (role == "wall")
                    return preset == TerrainBackgroundPreset.Corridor ||
                        (preset == TerrainBackgroundPreset.Hall ? x % 3 == 0 : x % 3 != 0);
                if (role == "column")
                    return x % (preset == TerrainBackgroundPreset.Corridor ? 8 :
                        preset == TerrainBackgroundPreset.Hall ? 4 : 3) == 0;
                return (x - y) % (preset == TerrainBackgroundPreset.Hall ? 2 : 3) == 0;
            }

            private static bool ValidBackgroundRect(Rect r) => r.width > .0001f && r.height > .0001f &&
                !float.IsInfinity(r.xMax) && !float.IsInfinity(r.yMax) &&
                !float.IsNaN(r.xMax) && !float.IsNaN(r.yMax);

            private static bool IntersectBackground(Rect a, Rect b, out Rect shared)
            {
                shared = Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin),
                    Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));
                return ValidBackgroundRect(shared);
            }

            private static void SubtractBackground(List<Rect> pieces, Rect cut)
            {
                for (int i = pieces.Count - 1; i >= 0; i--)
                {
                    Rect r = pieces[i];
                    if (!IntersectBackground(r, cut, out Rect h)) continue;
                    pieces.RemoveAt(i);
                    if (h.xMin > r.xMin) pieces.Add(Rect.MinMaxRect(r.xMin, r.yMin, h.xMin, r.yMax));
                    if (h.xMax < r.xMax) pieces.Add(Rect.MinMaxRect(h.xMax, r.yMin, r.xMax, r.yMax));
                    if (h.yMin > r.yMin) pieces.Add(Rect.MinMaxRect(h.xMin, r.yMin, h.xMax, h.yMin));
                    if (h.yMax < r.yMax) pieces.Add(Rect.MinMaxRect(h.xMin, h.yMax, h.xMax, r.yMax));
                }
            }

            private static List<Rect> BackgroundAllowed(List<Rect> owned, List<Rect> allowed)
            {
                if (allowed.Count == 0) return new List<Rect>(owned);
                var union = new List<Rect>();
                foreach (var rect in owned)
                foreach (var box in allowed)
                {
                    if (!IntersectBackground(rect, box, out Rect overlap)) continue;
                    var delta = new List<Rect> { overlap };
                    foreach (var used in union) SubtractBackground(delta, used);
                    union.AddRange(delta);
                }
                return union;
            }
        }
    }
}
