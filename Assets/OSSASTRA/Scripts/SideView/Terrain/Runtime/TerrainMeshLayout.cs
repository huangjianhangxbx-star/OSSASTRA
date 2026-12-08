/* 用作者占格和外露轮廓安放立体构件。表现选择不会改动原二维求解、占格或碰撞。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [Serializable]
    public sealed class TerrainMeshRule
    {
        public TerrainArt art;
        public TerrainSlot slot;
        // Body rules may select a specific logical terrain kit. Untagged rules provide the shared fallback.
        public string supportKit;
        [Min(0)] public float weight = 1;
        [Min(1)] public float spacing = 1;
        public Vector2Int extent = Vector2Int.one;
        public Vector3 offset;
        public float rotation;
        public bool alignToSupport = true;
        public bool fitToGrid;
        [Range(0, .49f)] public float cornerJoin;

        public TerrainMeshRule Copy() => (TerrainMeshRule)MemberwiseClone();
    }

    [Serializable]
    public sealed class TerrainMeshEdit
    {
        public string key;
        public TerrainArt art;
        public Vector3 offset;
        public float rotation;
        public bool locked, deleted;
    }

    public readonly struct TerrainMeshPlacement
    {
        public readonly string Key;
        public readonly TerrainLayer Layer;
        public readonly TerrainSlot Slot;
        public readonly TerrainArt Art;
        public readonly Vector3 Position, Scale;
        public readonly Quaternion Rotation;
        public readonly Vector2Int Chunk;
        public readonly bool FixedBody;

        internal TerrainMeshPlacement(string key, TerrainLayer layer, TerrainSlot slot, TerrainArt art,
            Vector3 position, Vector3 scale, Quaternion rotation, Vector2Int chunk, bool fixedBody)
        {
            Key = key;
            Layer = layer;
            Slot = slot;
            Art = art;
            Position = position;
            Scale = scale;
            Rotation = rotation;
            Chunk = chunk;
            FixedBody = fixedBody;
        }
    }

    public static class TerrainMeshLayout
    {
        private const int ChunkCells = 12;

        public static bool SupportsArt(TerrainArt art) => art != null && art.meshPrefab != null &&
            art.meshSize.x > 0 && art.meshSize.y > 0 && art.meshSize.z > 0 &&
            art.meshPrefab.GetComponentsInChildren<MeshFilter>(true).Any(filter => filter.sharedMesh != null &&
                filter.TryGetComponent<MeshRenderer>(out _));

        public static bool FollowsTerrain(TerrainLayerKind kind) =>
            kind == TerrainLayerKind.Body || kind == TerrainLayerKind.Border || kind == TerrainLayerKind.Decor ||
            TerrainMap.IsDecorSide(kind);

        public static IReadOnlyList<TerrainMeshPlacement> Solve(TerrainMap map, TerrainGrid grid = null,
            bool terrainOnly = false)
        {
            grid ??= map.Read();
            var result = new List<TerrainMeshPlacement>();
            var layers = (map.layers ?? Array.Empty<TerrainLayer>()).Where(layer => layer != null &&
                layer.presentation == TerrainPresentation.Mesh3D && map.Visible(layer) &&
                ReferenceEquals(map.Layer(layer.Id), layer) &&
                (!terrainOnly || FollowsTerrain(layer.kind))).ToArray();
            if (layers.Length == 0) return result;

            float cell = TerrainScale.Cell(map);
            var edits = (map.meshEdits ?? new List<TerrainMeshEdit>()).Where(edit => edit != null && edit.key != null)
                .GroupBy(edit => edit.key).ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
            var tiles = grid.Tiles.ToArray();
            var bands = grid.Bands().ToArray();
            var corners = grid.Corners().ToArray();
            var artAvailability = new Dictionary<TerrainArt, bool>();

            bool Usable(TerrainArt art)
            {
                if (art == null) return false;
                if (!artAvailability.TryGetValue(art, out bool valid))
                {
                    valid = SupportsArt(art);
                    artAvailability.Add(art, valid);
                }
                return valid;
            }

            foreach (var layer in layers)
            {
                var rules = (layer.meshRules ?? Array.Empty<TerrainMeshRule>())
                    .Where(rule => rule != null && rule.weight > 0 && Usable(rule.art)).ToLookup(rule => rule.slot);
                float depth = layer.spaceMode == TerrainSpaceMode.TrueDepth ? layer.localDepth : 0;

                void Add(string supportKey, TerrainSlot slot, Vector2 anchor, TerrainMeshRule rule, float angle,
                    Vector3 exactSize = default, bool fixedBody = false)
                {
                    string key = layer.Id + "|" + supportKey;
                    edits.TryGetValue(key, out var edit);
                    if (!fixedBody && edit?.deleted == true) return;
                    var art = Usable(edit?.art) ? edit.art : rule.art;
                    var scale = new Vector3(exactSize.x > 0 ? exactSize.x / art.meshSize.x : 1,
                        exactSize.y > 0 ? exactSize.y / art.meshSize.y : 1,
                        exactSize.z > 0 ? exactSize.z / art.meshSize.z : 1);
                    var orientation = fixedBody ? Quaternion.identity :
                        Quaternion.Euler(0, 0, (rule.alignToSupport ? angle : 0) + rule.rotation + (edit?.rotation ?? 0));
                    var pivot = Vector3.Scale(Vector3.Scale(art.meshPivot - Vector3.one * .5f, art.meshSize), scale);
                    var position = new Vector3(anchor.x * cell, anchor.y * cell, depth) + orientation * pivot;
                    if (!fixedBody) position += rule.offset + (edit?.offset ?? Vector3.zero);
                    var chunk = new Vector2Int(Mathf.FloorToInt(anchor.x / ChunkCells), Mathf.FloorToInt(anchor.y / ChunkCells));
                    result.Add(new TerrainMeshPlacement(key, layer, slot, art, position, scale, orientation, chunk, fixedBody));
                }

                if (layer.kind == TerrainLayerKind.Body)
                {
                    var variants = rules[TerrainSlot.Fill].ToLookup(rule => rule.supportKit ?? string.Empty,
                        StringComparer.Ordinal);
                    foreach (var tile in tiles)
                    {
                        string support = "cell:" + tile.point;
                        // Grid-fitted volumes share all three cell axes. Older terrain art retains its authored depth.
                        var applicable = variants.Contains(tile.kit) ? variants[tile.kit] : variants[string.Empty];
                        var rule = Choose(applicable, layer.Id + support);
                        if (rule != null)
                            Add(support, TerrainSlot.Fill, new Vector2(tile.point.x + .5f, tile.point.y + .5f),
                                rule, 0, new Vector3(cell, cell, rule.fitToGrid ? cell : 0), rule.fitToGrid);
                    }
                }
                else if (FollowsTerrain(layer.kind))
                {
                    var joints = corners.Select(corner => (corner, rule: Choose(
                        rules[corner.Slot].Where(item => CornerSupported(grid, corner, item)), layer.Id + corner.Key)))
                        .Where(joint => joint.rule != null).ToArray();
                    var jointsByPoint = joints.ToLookup(joint => joint.corner.Point);

                    float JoinAt(TerrainPoint point, TerrainSlot side, bool outgoing)
                    {
                        foreach (var joint in jointsByPoint[point])
                        {
                            if ((outgoing ? joint.corner.OutgoingSlot : joint.corner.IncomingSlot) != side ||
                                (edits.TryGetValue(layer.Id + "|" + joint.corner.Key, out var edit) && edit.deleted)) continue;
                            return Mathf.Clamp(joint.rule.cornerJoin, 0, .49f);
                        }
                        return 0;
                    }

                    foreach (var band in bands)
                    {
                        int dx = Math.Sign(band.End.x - band.Start.x), dy = Math.Sign(band.End.y - band.Start.y);
                        float angle = DirectionAngle(band.OutwardX, band.OutwardY);
                        float startJoin = JoinAt(band.Start, band.Slot, true);
                        float endJoin = JoinAt(band.End, band.Slot, false);
                        bool continuous = layer.kind == TerrainLayerKind.Border &&
                            (rules[band.Slot].Any(item => item.fitToGrid) || rules[TerrainSlot.Cap].Any(item => item.fitToGrid));
                        int cursor = 0;
                        while (cursor < band.Length)
                        {
                            var edge = new TerrainPoint(band.Start.x + dx * cursor, band.Start.y + dy * cursor);
                            string support = band.KeyAt(edge);
                            int remaining = band.Length - cursor;
                            var rule = Choose(rules[band.Slot].Where(item => EdgeSupported(grid, band, edge, remaining, item)),
                                layer.Id + support);
                            TerrainSlot slot = band.Slot;
                            if (rule == null && slot == TerrainSlot.Top)
                            {
                                rule = Choose(rules[TerrainSlot.Attached].Where(item => EdgeSupported(grid, band, edge, remaining, item)),
                                    layer.Id + support);
                                if (rule != null) slot = TerrainSlot.Attached;
                            }
                            if (rule == null && (continuous || cursor == 0 || remaining == 1))
                            {
                                rule = Choose(rules[TerrainSlot.Cap].Where(item => EdgeSupported(grid, band, edge, remaining, item)),
                                    layer.Id + support);
                                slot = TerrainSlot.Cap;
                            }
                            if (rule == null)
                            {
                                cursor++;
                                continue;
                            }
                            int extent = Mathf.Max(1, rule.extent.x);
                            if (extent > remaining)
                            {
                                cursor++;
                                continue;
                            }
                            bool fitted = rule.fitToGrid && layer.kind == TerrainLayerKind.Border;
                            float head = fitted && cursor == 0 ? startJoin : 0;
                            float tail = fitted && extent == remaining ? endJoin : 0;
                            float center = (extent + head - tail) * .5f;
                            float span = (extent - head - tail) * cell;
                            bool tangentOnX = rule.alignToSupport || dx != 0;
                            var size = !fitted ? Vector3.zero : tangentOnX ? new Vector3(span, 0, 0) : new Vector3(0, span, 0);
                            Add(support, slot, new Vector2(edge.x + dx * center, edge.y + dy * center), rule, angle, size);
                            cursor += fitted ? extent : Mathf.Max(extent, Mathf.RoundToInt(rule.spacing));
                        }
                    }
                    foreach (var (corner, rule) in joints)
                    {
                        Add(corner.Key, corner.Slot, new Vector2(corner.Point.x, corner.Point.y), rule,
                            DirectionAngle(corner.OutwardX, corner.OutwardY) - 45);
                    }
                }
                else if (layer.kind == TerrainLayerKind.Far || layer.kind == TerrainLayerKind.Middle ||
                    layer.kind == TerrainLayerKind.Near || layer.kind == TerrainLayerKind.Foreground)
                {
                    var variants = rules[TerrainSlot.Fill].ToArray();
                    if (variants.Length != 0)
                    {
                        var regions = map.background?.regions ?? new List<TerrainBackgroundRegion>();
                        if (regions.Count == 0 && tiles.Length != 0)
                        {
                            int left = tiles.Min(tile => tile.point.x), right = tiles.Max(tile => tile.point.x);
                            int bottom = tiles.Min(tile => tile.point.y), top = tiles.Max(tile => tile.point.y);
                            regions = new List<TerrainBackgroundRegion> { new TerrainBackgroundRegion { id = "terrain",
                                bounds = Rect.MinMaxRect(left - 4, bottom - 2, right + 5, top + 8) } };
                        }
                        float spacing = Mathf.Max(1, variants[0].spacing);
                        var taken = new HashSet<Vector2Int>();
                        foreach (var zone in regions.Where(zone => zone != null))
                        for (int y = Mathf.CeilToInt(zone.bounds.yMin / spacing); y < Mathf.CeilToInt(zone.bounds.yMax / spacing); y++)
                        for (int x = Mathf.CeilToInt(zone.bounds.xMin / spacing); x < Mathf.CeilToInt(zone.bounds.xMax / spacing); x++)
                        {
                            var anchor = new Vector2(x * spacing, y * spacing);
                            if (zone.allowed?.Count > 0 && !zone.allowed.Any(area => area.Contains(anchor)) ||
                                zone.blanks?.Any(area => area.Contains(anchor)) == true ||
                                zone.openings?.Any(area => area.Contains(anchor)) == true || !taken.Add(new Vector2Int(x, y))) continue;
                            string support = FormattableString.Invariant($"zone:{zone.id}:{x}:{y}");
                            Add(support, TerrainSlot.Fill, anchor, Choose(variants, layer.Id + support, zone.seed), 0);
                        }
                    }
                }

                foreach (var stamp in map.stamps ?? Enumerable.Empty<TerrainStamp>())
                    if (stamp != null && map.Layer(stamp.layer, stamp.layerId) == layer && Usable(stamp.art) &&
                        !string.IsNullOrEmpty(stamp.id))
                        Add("stamp:" + stamp.id, TerrainSlot.Fill, stamp.position, new TerrainMeshRule { art = stamp.art },
                            0, stamp.size * cell);
            }
            return result;
        }

        internal static string ChunkName(IGrouping<(string layerId, Vector2Int area), TerrainMeshPlacement> chunk,
            Func<TerrainArt, string> assetIdentity = null)
        {
            var hash = new Hash128();
            foreach (var part in chunk.OrderBy(part => part.Key, StringComparer.Ordinal))
            {
                hash.Append(part.Key);
                hash.Append((int)part.Slot);
                hash.Append(part.FixedBody ? 1 : 0);
                hash.Append(assetIdentity == null ? part.Art.GetInstanceID().ToString() : assetIdentity(part.Art));
                hash.Append(part.Art.meshPrefab.name);
                hash.Append(part.Position.x);
                hash.Append(part.Position.y);
                hash.Append(part.Position.z);
                hash.Append(part.Scale.x);
                hash.Append(part.Scale.y);
                hash.Append(part.Scale.z);
                hash.Append(part.Rotation.x);
                hash.Append(part.Rotation.y);
                hash.Append(part.Rotation.z);
                hash.Append(part.Rotation.w);
                hash.Append(part.Layer.meshAtmosphere ? 1 : 0);
                hash.Append(part.Art.meshAtmosphere ? 1 : 0);
            }
            return ChunkPrefix(chunk.Key) + hash;
        }

        internal static string ChunkPrefix((string layerId, Vector2Int area) key) =>
            FormattableString.Invariant($"模型块 {key.layerId} [{key.area.x},{key.area.y}] ");

        internal static IEnumerable<IGrouping<(string layerId, Vector2Int area), TerrainMeshPlacement>> Chunks(
            IReadOnlyList<TerrainMeshPlacement> parts) => parts.GroupBy(part => (part.Layer.Id, part.Chunk));

        private static TerrainMeshRule Choose(IEnumerable<TerrainMeshRule> rules, string key, int seed = 0)
        {
            var choices = rules.ToArray();
            double total = choices.Sum(rule => (double)rule.weight);
            if (total <= 0) return null;
            uint hash = unchecked(2166136261U + (uint)seed);
            foreach (char value in key) hash = unchecked((hash ^ value) * 16777619U);
            double sample = hash / (uint.MaxValue + 1.0) * total;
            foreach (var rule in choices)
            {
                sample -= rule.weight;
                if (sample < 0) return rule;
            }
            return choices[choices.Length - 1];
        }

        private static float DirectionAngle(int x, int y) => Mathf.Atan2(-x, y) * Mathf.Rad2Deg;

        internal static bool EdgeSupported(TerrainGrid grid, TerrainBand band, TerrainPoint edge, int remaining,
            TerrainMeshRule rule)
        {
            int width = Mathf.Max(1, rule.extent.x), height = Mathf.Max(1, rule.extent.y);
            if (width > remaining) return false;
            if (height == 1) return true;
            int alongX = Math.Sign(band.End.x - band.Start.x), alongY = Math.Sign(band.End.y - band.Start.y);
            int inwardX = -band.OutwardX, inwardY = -band.OutwardY;
            int x = edge.x + (inwardX < 0 || alongX < 0 ? -1 : 0);
            int y = edge.y + (inwardY < 0 || alongY < 0 ? -1 : 0);
            for (int row = 1; row < height; row++)
            for (int column = 0; column < width; column++)
                if (!grid.TryGetKit(new TerrainPoint(x + column * alongX + row * inwardX,
                    y + column * alongY + row * inwardY), out var kit) || kit != band.Kit) return false;
            return true;
        }

        internal static bool CornerSupported(TerrainGrid grid, TerrainCorner corner, TerrainMeshRule rule)
        {
            int width = Mathf.Max(1, rule.extent.x), height = Mathf.Max(1, rule.extent.y);
            if (width == 1 && height == 1) return true;
            int inwardX = -corner.OutwardX, inwardY = -corner.OutwardY;
            int x = corner.Point.x + (inwardX < 0 ? -1 : 0);
            int y = corner.Point.y + (inwardY < 0 ? -1 : 0);
            bool Supported(int px, int py) => grid.TryGetKit(new TerrainPoint(px, py), out var kit) && kit == corner.Kit;
            for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
                if (!Supported(x + column * inwardX, y + row * inwardY)) return false;
            // A recessed module extends along both exposed arms. Its inside quadrant alone is not enough.
            if (corner.Slot == TerrainSlot.Concave)
            {
                for (int step = 1; step <= width; step++)
                    if (!Supported(x - step * inwardX, y)) return false;
                for (int step = 1; step <= height; step++)
                    if (!Supported(x, y - step * inwardY)) return false;
            }
            return true;
        }
    }
}
