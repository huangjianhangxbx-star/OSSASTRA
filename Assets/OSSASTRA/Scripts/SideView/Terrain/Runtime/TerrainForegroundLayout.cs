/* 近镜前景按作者区域解算，输出给既有地形批次。相机只读显示位置，不进入生成。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed class TerrainForegroundResult
    {
        private readonly List<TerrainPart> parts = new List<TerrainPart>();
        private readonly List<TerrainIssue> issues = new List<TerrainIssue>();
        public IReadOnlyList<TerrainPart> Parts => parts;
        public IReadOnlyList<TerrainIssue> Issues => issues;
        internal void Add(TerrainPart part) => parts.Add(part);
        internal void Add(TerrainIssue issue) => issues.Add(issue);
    }

    public static class TerrainForegroundLayout
    {
        private const string ManualPrefix = "fg:manual:";
        private const string SupportSuffix = "/support";
        internal const string StructurePrefix = "fg:structure:";

        public static bool IsManual(string key) => key?.StartsWith(ManualPrefix, StringComparison.Ordinal) == true;
        public static bool IsGeneratedSupport(string key) => key?.StartsWith("fg:", StringComparison.Ordinal) == true &&
            key.EndsWith(SupportSuffix, StringComparison.Ordinal);

        public static TerrainDecorEdit CreateManual(TerrainArt art, Vector2 position, Vector2 size, Vector2 pivot) =>
            new TerrainDecorEdit
            {
                key = ManualPrefix + Guid.NewGuid().ToString("N"), art = art, position = position,
                size = SizeValid(size) ? size : Vector2.one, pivot = pivot, rebound = true
            };

        public static TerrainForegroundResult Solve(TerrainMap map, TerrainForegroundRegion region)
        {
            var result = new TerrainForegroundResult();
            if (map?.foreground?.enabled != true || region?.enabled != true) return result;
            float cell = TerrainScale.Cell(map);
            var layer = map.Layer(TerrainLayerKind.Foreground, region.layerId);
            if (layer == null || layer.kind != TerrainLayerKind.Foreground || string.IsNullOrWhiteSpace(region.id))
            {
                result.Add(new TerrainIssue
                {
                    ForegroundRegionId = region.id, Key = "fg:" + region.id,
                    Slot = TerrainSlot.Attached, Position = Finite(region.bounds.center) ? region.bounds.center * cell : Vector2.zero,
                    Message = "此构图区缺少身份或有效的近镜前景图层。"
                });
                return result;
            }
            if (map.Visible(layer)) new Layout(map, region, layer, cell, result).Build();
            return result;
        }

        private static bool Finite(Vector2 v) => float.IsFinite(v.x) && float.IsFinite(v.y);
        private static bool SizeValid(Vector2 v) => Finite(v) && v.x > .001f && v.y > .001f;
        private static bool Usable(TerrainArt art) => art != null && art.Image != null && SizeValid(art.PixelSize);
        private static bool ValidJoin(TerrainForegroundMaterial material) =>
            !string.IsNullOrWhiteSpace(material.joinKey) && Finite(material.join) &&
            material.join.x >= 0 && material.join.y <= 1 && material.join.y - material.join.x > .05f;

        private sealed class Layout
        {
            private readonly TerrainMap map;
            private readonly TerrainForegroundRegion region;
            private readonly TerrainLayer layer;
            private readonly float cell;
            private readonly TerrainForegroundResult result;
            private readonly TerrainForegroundMaterial[] all;
            private readonly TerrainForegroundMaterial[] eligible;
            private readonly TerrainForegroundMaterial cover;
            private readonly Dictionary<string, TerrainDecorEdit> edits = new Dictionary<string, TerrainDecorEdit>(StringComparer.Ordinal);
            private readonly HashSet<string> emitted = new HashSet<string>(StringComparer.Ordinal);
            private float Spacing => float.IsFinite(region.spacing) ? Mathf.Max(.3f, region.spacing) : 5;
            private float Density => float.IsFinite(region.density) ? Mathf.Clamp01(region.density) : 0;
            private int ClusterCount => Mathf.Clamp(region.clusterCount, 1, 8);

            public Layout(TerrainMap map, TerrainForegroundRegion region, TerrainLayer layer, float cell, TerrainForegroundResult result)
            {
                this.map = map;
                this.region = region;
                this.layer = layer;
                this.cell = cell;
                this.result = result;
                var use = region.preset switch
                {
                    TerrainForegroundPreset.Hanging => TerrainForegroundUse.Hanging,
                    TerrainForegroundPreset.Clusters => TerrainForegroundUse.Clusters,
                    _ => TerrainForegroundUse.Structure
                };
                all = (map.foreground.materials ?? Enumerable.Empty<TerrainForegroundMaterial>())
                    .Where(m => m != null && Usable(m.art)).GroupBy(m => m.art).Select(g => g.First()).ToArray();
                cover = all.FirstOrDefault(m => m.art == region.supportArt);
                eligible = all.Where(m => m != cover && (m.use & use) != 0 &&
                    (region.choices == null || region.choices.Count == 0 || region.choices.Contains(m.art))).ToArray();
                foreach (var edit in region.edits ?? Enumerable.Empty<TerrainDecorEdit>())
                    if (edit != null && !string.IsNullOrWhiteSpace(edit.key)) edits[edit.key] = edit;
            }

            public void Build()
            {
                var outlines = eligible.Where(m => m.role == TerrainForegroundRole.Outline).ToArray();
                switch (region.preset)
                {
                    case TerrainForegroundPreset.Hanging: Hang(outlines); break;
                    case TerrainForegroundPreset.Clusters: Cluster(outlines); break;
                    case TerrainForegroundPreset.Structure: Structures(outlines); break;
                }
                foreach (var edit in edits.Values)
                {
                    if (emitted.Contains(edit.key) || edit.deleted || IsGeneratedSupport(edit.key)) continue;
                    if (edit.key.StartsWith(StructurePrefix, StringComparison.Ordinal) && HasEarlierStructureOwner(edit.key))
                    {
                        Issue("此共享大件已由前一个构图区管理，本区保留手调记录。", edit.position, edit.key);
                        continue;
                    }
                    if (!IsManual(edit.key))
                        Issue("此单件的自动位置已变化，手调记录仍保留。", edit.position, edit.key);
                    if (edit.locked || edit.rebound || IsManual(edit.key))
                        RenderEdit(edit, StructureForPiece(edit.key), null);
                }
            }

            private string Key(string slot) => "fg:" + region.id + ":" + slot;
            private float Roll(string key, string part) =>
                TerrainAssembly.Stable01(FormattableString.Invariant($"{map.foreground.id}|{region.seed}|{key}|{part}"));
            private float Scale(string key)
            {
                if (!Finite(region.scaleRange)) return 1;
                float a = Mathf.Clamp(Mathf.Min(region.scaleRange.x, region.scaleRange.y), .15f, 5),
                    b = Mathf.Clamp(Mathf.Max(region.scaleRange.x, region.scaleRange.y), .15f, 5);
                return Mathf.Lerp(a, b, Roll(key, "尺寸"));
            }
            private int SlotCount(float span)
            {
                double count = Math.Floor(span / (double)Spacing);
                if (count > 1024) Issue("构图区超过 1024 组上限，请拆分范围或增加间距。", region.bounds.center);
                return (int)Math.Min(1024, Math.Max(1, count));
            }
            private TerrainForegroundMaterial Pick(TerrainForegroundMaterial[] pool, string key) =>
                pool[Mathf.Min(pool.Length - 1, (int)(Roll(key, "候选") * pool.Length))];

            private void Cluster(TerrainForegroundMaterial[] outlines)
            {
                if (!Finite(region.bounds.position) || !SizeValid(region.bounds.size))
                {
                    Issue("请先画一个有效的底部构图区。", region.bounds.center);
                    return;
                }
                if (outlines.Length == 0)
                {
                    Issue("底部簇群缺少标为完整轮廓的候选。", region.bounds.center);
                    return;
                }
                int count = SlotCount(region.bounds.width);
                float pitch = Mathf.Min(Spacing, region.bounds.width);
                for (int n = 0; n < count; n++)
                {
                    string structure = Key(FormattableString.Invariant($"簇:{n}"));
                    if (Roll(structure, "密度") >= Density) continue;
                    float center = region.bounds.xMin + (n + .5f) * pitch;
                    for (int j = 0; j < ClusterCount; j++)
                    {
                        string key = PieceKey(structure, j);
                        var at = new Vector2(center + (Roll(key, "散开") - .5f) * pitch * .44f,
                            region.bounds.yMin + region.bounds.height * (.2f + Roll(key, "高度") * .28f));
                        PlaceOutline(key, structure, Pick(outlines, key), at, Scale(key), null);
                    }
                }
            }

            private void Structures(TerrainForegroundMaterial[] outlines)
            {
                var used = new HashSet<string>(StringComparer.Ordinal);
                foreach (var anchor in region.anchors ?? Enumerable.Empty<TerrainForegroundAnchor>())
                {
                    if (anchor == null || string.IsNullOrWhiteSpace(anchor.id) || !used.Add(anchor.id)) continue;
                    string key = StructurePrefix + anchor.id;
                    if (HasEarlierStructureOwner(key)) continue;
                    var material = anchor.art == null
                        ? (outlines.Length > 0 ? Pick(outlines, key) : null)
                        : outlines.FirstOrDefault(m => m.art == anchor.art);
                    if (material == null)
                    {
                        Issue("侧向锚点缺少可单独放置的完整根柱。", anchor.position, key);
                        continue;
                    }
                    float scale = float.IsFinite(anchor.scale) ? Mathf.Clamp(anchor.scale, .15f, 5) : 1;
                    PlaceOutline(key, key, material, anchor.position, Scale(key) * scale, anchor.flip);
                }
            }

            private bool HasEarlierStructureOwner(string key) =>
                (map.foreground.regions ?? Enumerable.Empty<TerrainForegroundRegion>())
                .TakeWhile(candidate => candidate?.id != region.id).Any(candidate => candidate?.enabled == true &&
                    ((candidate.preset == TerrainForegroundPreset.Structure &&
                        candidate.anchors?.Any(anchor => anchor != null && StructurePrefix + anchor.id == key) == true) ||
                        candidate.edits?.Any(edit => edit != null && edit.key == key &&
                            (edit.deleted || edit.locked || edit.rebound)) == true));

            private void Hang(TerrainForegroundMaterial[] outlines)
            {
                Vector2 start = region.axisStart, stop = region.axisEnd;
                float length = (stop - start).magnitude;
                if (!float.IsFinite(length) || length < .05f)
                {
                    Issue("请先画一条有效的顶部挂接轴。", start);
                    return;
                }
                var ends = eligible.Where(m => m.role == TerrainForegroundRole.End &&
                    ValidJoin(m) && (m.cutEdges & TerrainForegroundCut.Bottom) == 0).ToArray();
                var middles = eligible.Where(m => m.role == TerrainForegroundRole.Middle &&
                    ValidJoin(m) && ends.Any(e => e.joinKey == m.joinKey)).ToArray();
                if (middles.Length == 0 && eligible.Any(m => m.role == TerrainForegroundRole.Middle))
                    Issue("顶部重复中段缺少同组自然收尾或有效接续区间。", start);
                if (outlines.Length == 0 && middles.Length == 0)
                {
                    Issue("顶部垂挂需要完整垂挂件，或经过标定的中段与自然端头。", start);
                    return;
                }
                int count = SlotCount(length);
                float pitch = Mathf.Min(Spacing, length);
                for (int n = 0; n < count; n++)
                {
                    string cluster = Key(FormattableString.Invariant($"挂:{n}"));
                    if (Roll(cluster, "密度") >= Density) continue;
                    for (int j = 0; j < ClusterCount; j++)
                    {
                        string structure = PieceKey(cluster, j);
                        float t = (n + .5f + (Roll(structure, "散开") - .5f) * .48f) * pitch / length;
                        var support = Vector2.Lerp(start, stop, t);
                        if (middles.Length == 0 || (outlines.Length > 0 && Roll(structure, "组合") > .55f))
                            PlaceOutline(structure, structure, Pick(outlines, structure), support, Scale(structure), null);
                        else
                        {
                            var middle = Pick(middles, structure);
                            var endsForMiddle = ends.Where(e => e.joinKey == middle.joinKey).ToArray();
                            PlaceChain(structure, support, Scale(structure), middle, Pick(endsForMiddle, structure + "/端"));
                        }
                    }
                }
            }

            private void PlaceOutline(string key, string structure, TerrainForegroundMaterial material,
                Vector2 position, float scale, bool? flip)
            {
                var size = NaturalSize(material) * scale;
                var pivot = MaterialPivot(material);
                var mirror = flip ?? (material.mirror && Roll(key, "翻向") < .5f);
                if (mirror) pivot.x = 1 - pivot.x;
                var bounds = new Rect(position - Vector2.Scale(pivot, size), size);
                if (Blank(bounds)) return;
                var cut = material.cutEdges;
                if (cut == TerrainForegroundCut.Top && MatchesAutomatic(key, material, bounds, mirror) &&
                    TryCover(structure, bounds, out var coverBounds))
                {
                    Place(key, structure, material, position, bounds, mirror, TerrainForegroundCut.None);
                    PlaceCover(structure, coverBounds);
                }
                else Place(key, structure, material, position, bounds, mirror, cut);
            }

            private void PlaceChain(string structure, Vector2 support, float scale, TerrainForegroundMaterial middle,
                TerrainForegroundMaterial end)
            {
                int middleCount = Roll(structure, "段数") < .45f ? 1 : 2;
                var specs = new List<(TerrainForegroundMaterial material, Rect bounds, Vector2 anchor, TerrainForegroundCut cut)>(middleCount + 1);
                bool mirror = middle.mirror && end.mirror && Roll(structure, "翻向") < .5f;
                for (int i = 0; i <= middleCount; i++)
                {
                    bool last = i == middleCount;
                    var material = last ? end : middle;
                    var size = NaturalSize(material) * scale;
                    var pivot = MaterialPivot(material);
                    if (mirror) pivot.x = 1 - pivot.x;
                    var bottom = new Vector2(support.x - pivot.x * size.x, support.y - material.join.y * size.y);
                    var bounds = new Rect(bottom, size);
                    if (Blank(bounds)) return;
                    specs.Add((material, bounds, bottom + Vector2.Scale(pivot, size), material.cutEdges));
                    support.y = bottom.y + material.join.x * size.y;
                }
                bool intact = Enumerable.Range(0, specs.Count).All(i =>
                    MatchesAutomatic(PieceKey(structure, i), specs[i].material, specs[i].bounds, mirror));
                var outerCut = (specs[0].cut & TerrainForegroundCut.Top) |
                    (specs[specs.Count - 1].cut & TerrainForegroundCut.Bottom);
                foreach (var piece in specs)
                    outerCut |= piece.cut & (TerrainForegroundCut.Left | TerrainForegroundCut.Right);
                Rect coverBounds = default;
                bool covered = intact && outerCut == TerrainForegroundCut.Top &&
                    TryCover(structure, specs[0].bounds, out coverBounds);
                bool valid = intact && (outerCut == TerrainForegroundCut.None || covered);
                if (!valid)
                    Issue(intact ? "悬挂接续仍有未遮住的外裁边，此组合跳过。"
                        : "人工修改打断了接续，保留人工件并跳过剩余自动段。", specs[0].anchor, structure);
                for (int i = 0; i < specs.Count; i++)
                {
                    var piece = specs[i];
                    string key = PieceKey(structure, i);
                    if (!valid && !edits.ContainsKey(key)) continue;
                    var cut = piece.cut;
                    if (valid && (i > 0 || covered)) cut &= ~TerrainForegroundCut.Top;
                    if (valid && i < specs.Count - 1) cut &= ~TerrainForegroundCut.Bottom;
                    Place(key, structure, piece.material, piece.anchor, piece.bounds, mirror, cut);
                }
                if (covered) PlaceCover(structure, coverBounds);
            }

            private bool MatchesAutomatic(string key, TerrainForegroundMaterial material, Rect bounds, bool mirror)
            {
                if (!edits.TryGetValue(key, out var edit)) return true;
                var low = edit.position - Vector2.Scale(edit.pivot, edit.size);
                return !edit.deleted && edit.art == material.art && edit.flip == mirror && !edit.flipY &&
                    (bounds.position - low).sqrMagnitude < .000001f && (bounds.size - edit.size).sqrMagnitude < .000001f;
            }

            // 同一前景层中的承载件必须以标定的不透明区跨过整条裁边，镜头运动不参与判定。
            private bool TryCover(string structure, Rect hangingBounds, out Rect bounds)
            {
                bounds = default;
                if (region.preset != TerrainForegroundPreset.Hanging || cover == null ||
                    cover.role != TerrainForegroundRole.Outline || cover.cutEdges != TerrainForegroundCut.None ||
                    region.tint.a < 1f || edits.ContainsKey(structure + SupportSuffix)) return false;
                var opaque = cover.supportOpaque;
                if (!SizeValid(opaque.size) || !Finite(opaque.position) ||
                    opaque.xMin < 0 || opaque.yMin < 0 || opaque.xMax > 1 || opaque.yMax > 1) return false;
                var size = NaturalSize(cover);
                var opaqueSize = Vector2.Scale(opaque.size, size);
                float overlap = Mathf.Min(.1f, hangingBounds.height * .2f);
                if (opaqueSize.x < hangingBounds.width + 2f * overlap || opaqueSize.y < 2f * overlap) return false;
                var cutCenter = new Vector2(hangingBounds.center.x, hangingBounds.yMax);
                bounds = new Rect(cutCenter - Vector2.Scale(opaque.center, size), size);
                return !Blank(bounds);
            }

            private void PlaceCover(string structure, Rect bounds)
            {
                string key = structure + SupportSuffix;
                if (emitted.Add(key))
                    Render(key, structure, cover.art, bounds.center, bounds, false, false, false, false,
                        cover.role, TerrainForegroundCut.None, support: true);
            }

            private bool Blank(Rect bounds) => region.blanks?.Any(area => SizeValid(area.size) && area.Overlaps(bounds)) == true;
            private Vector2 NaturalSize(TerrainForegroundMaterial material) =>
                SizeValid(material.size) ? material.size : TerrainScale.StampCells(material.art, map);
            private static Vector2 MaterialPivot(TerrainForegroundMaterial material) => Finite(material.pivot)
                ? new Vector2(Mathf.Clamp01(material.pivot.x), Mathf.Clamp01(material.pivot.y)) : Vector2.one * .5f;

            private void Place(string key, string structure, TerrainForegroundMaterial material, Vector2 anchor,
                Rect bounds, bool flip, TerrainForegroundCut cut)
            {
                if (!emitted.Add(key)) return;
                if (edits.TryGetValue(key, out var edit))
                {
                    if (!edit.deleted) RenderEdit(edit, structure, material, cut);
                    return;
                }
                if (cut != TerrainForegroundCut.None)
                {
                    Issue("此素材有未遮住的裁边。顶部截根需要同层承载件及覆盖整条切口的不透明区。",
                        anchor, key);
                    return;
                }
                Render(key, structure, material.art, anchor, bounds, flip, false, false, false, material.role, cut);
            }

            private void RenderEdit(TerrainDecorEdit edit, string structure, TerrainForegroundMaterial automatic,
                TerrainForegroundCut? automaticCut = null)
            {
                if (!Usable(edit.art) || !SizeValid(edit.size) || !Finite(edit.position) || !Finite(edit.pivot))
                {
                    Issue("此人工件的素材或尺寸已无效，记录仍保留。", edit.position, edit.key);
                    return;
                }
                var material = all.FirstOrDefault(m => m.art == edit.art);
                if (material == null) Issue("此手摆素材尚未标注裁边，请查看原图并沿路线检查。", edit.position, edit.key);
                if (edit.locked && material != null && !eligible.Contains(material))
                    Issue("锁定件已不在本区候选中，人工记录及摆放仍保留。", edit.position, edit.key);
                var bounds = new Rect(edit.position - Vector2.Scale(edit.pivot, edit.size), edit.size);
                if (Blank(bounds)) Issue("人工件与本区留白相交。", edit.position, edit.key);
                if (region.preset == TerrainForegroundPreset.Clusters && !region.bounds.Contains(edit.position))
                    Issue("人工件的锚点已经移出构图区。", edit.position, edit.key);
                var cut = automatic == material ? automaticCut ?? TerrainForegroundCut.None :
                    material?.cutEdges ?? TerrainForegroundCut.None;
                if (cut != TerrainForegroundCut.None)
                    Issue("此人工前景件仍有未遮住的裁边，已保留编辑记录。", edit.position, edit.key);
                Render(edit.key, structure, edit.art, edit.position, bounds, edit.flip, edit.flipY, edit.locked, true,
                    material?.role ?? TerrainForegroundRole.Outline, cut);
            }

            private void Render(string key, string structure, TerrainArt art, Vector2 anchor, Rect authorBounds,
                bool flipX, bool flipY, bool locked, bool edited, TerrainForegroundRole role, TerrainForegroundCut cut,
                bool support = false)
            {
                if (!Finite(authorBounds.position) || !SizeValid(authorBounds.size))
                {
                    Issue("前景画片的显示尺寸无效。", anchor, key);
                    return;
                }
                var bounds = new Rect(authorBounds.position * cell, authorBounds.size * cell);
                if (flipX) cut = SwapCuts(cut, TerrainForegroundCut.Left, TerrainForegroundCut.Right);
                if (flipY) cut = SwapCuts(cut, TerrainForegroundCut.Top, TerrainForegroundCut.Bottom);
                result.Add(new TerrainPart
                {
                    Key = key, Reason = edited ? "人工前景画片" : "按构图预设生成", Art = art,
                    Layer = layer.kind, LayerId = layer.Id, Slot = TerrainSlot.Attached, DecorAnchor = anchor,
                    Bounds = bounds, A = bounds.min, B = new Vector2(bounds.xMin, bounds.yMax),
                    C = bounds.max, D = new Vector2(bounds.xMax, bounds.yMin), Start = bounds.center, End = bounds.center,
                    UV = art.UV, Tint = region.tint, FlipX = flipX, FlipY = flipY, Locked = locked, Overridden = edited,
                    ForegroundRegionId = region.id, ForegroundStructureId = structure, ForegroundRole = role,
                    ForegroundCutEdges = cut, ForegroundSupport = support
                });
            }

            private static TerrainForegroundCut SwapCuts(TerrainForegroundCut cut, TerrainForegroundCut a, TerrainForegroundCut b)
            {
                var first = (cut & a) != 0 ? b : TerrainForegroundCut.None;
                var second = (cut & b) != 0 ? a : TerrainForegroundCut.None;
                return (cut & ~(a | b)) | first | second;
            }

            private static string PieceKey(string structure, int index) =>
                FormattableString.Invariant($"{structure}/{index}");

            private static string StructureForPiece(string key)
            {
                if (IsManual(key)) return key;
                int separator = key.LastIndexOf('/');
                return separator < 0 ? key : key.Substring(0, separator);
            }

            private void Issue(string message, Vector2 position, string key = null) => result.Add(new TerrainIssue
            {
                ForegroundRegionId = region.id, Key = key ?? "fg:" + region.id,
                Slot = TerrainSlot.Attached, Position = Finite(position) ? position * cell : Vector2.zero, Message = message
            });
        }
    }
}
