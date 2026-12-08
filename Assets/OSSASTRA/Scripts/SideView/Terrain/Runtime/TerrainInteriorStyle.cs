/* 地下材质、显露深度与源图中允许让位的填黑标记。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [Serializable]
    public sealed class TerrainInteriorStyle
    {
        public Texture2D texture;
        public Color tint = new Color(.68f, .72f, .77f, 1);
        [Range(1, 10)] public float revealCells = 3;
        [Range(0, 5)] public float softness = 1.2f;
        public TerrainArt[] maskArt = new TerrainArt[16];
        public List<TerrainShellMark> shellMarks = new List<TerrainShellMark>();
    }

    [Serializable]
    public sealed class TerrainShellMark
    {
        public TerrainArt art;
        public Rect fill = new Rect(.22f, .2f, .56f, .6f);
        [Range(0, 1)] public float strength = 1;
    }

    public static class TerrainInteriorGeometry
    {
        // Dual-grid display crosses the logical grid at integer corners.
        // Bits are SW (1), SE (2), NE (4), NW (8), clockwise from world bottom left.
        // Geometry uses independent quarters so a diagonal pair never closes an air path.
        public static int MaskAt(TerrainGrid grid, TerrainPoint cross)
        {
            int result = 0;
            for (int bit = 0; bit < 4; bit++)
                if (grid.TryGetKit(QuarterCell(cross, bit), out _)) result |= 1 << bit;
            return result;
        }

        public static IEnumerable<(TerrainPoint cell, Rect bounds, Rect uv)> Quarters(int mask, TerrainPoint cross)
        {
            for (int bit = 0; bit < 4; bit++)
            {
                if ((mask & (1 << bit)) == 0) continue;
                var cell = QuarterCell(cross, bit);
                float x = cell.x < cross.x ? .5f : 0, y = cell.y < cross.y ? .5f : 0;
                yield return (cell, new Rect(cell.x + x, cell.y + y, .5f, .5f), new Rect(x, y, .5f, .5f));
            }
        }

        private static TerrainPoint QuarterCell(TerrainPoint cross, int bit)
            => cross.Offset(bit == 0 || bit == 3 ? -1 : 0, bit < 2 ? -1 : 0);

        internal static TerrainInteriorExposure Reveal(TerrainGrid original, TerrainGrid current,
            IReadOnlyCollection<TerrainPoint> changed, IReadOnlyCollection<TerrainPoint> displaced, TerrainInteriorStyle style)
        {
            float radius = Mathf.Clamp(style?.revealCells ?? 1, 1, 10);
            float softness = Mathf.Clamp(style?.softness ?? 1, .5f, radius);
            var sources = new HashSet<TerrainPoint>(displaced);
            var placed = new HashSet<TerrainPoint>(changed.Where(point => current.TryGetKit(point, out _) &&
                (sources.Contains(point) || !original.TryGetKit(point, out _))));
            var result = new HashSet<TerrainPoint>(placed);
            var queue = new Queue<TerrainPoint>(sources);
            var visited = new HashSet<TerrainPoint>(sources);
            while (queue.Count > 0)
            {
                var point = queue.Dequeue();
                Visit(point.Offset(-1, 0));
                Visit(point.Offset(1, 0));
                Visit(point.Offset(0, -1));
                Visit(point.Offset(0, 1));
            }
            return new TerrainInteriorExposure(current, result, sources, placed, radius, softness);

            void Visit(TerrainPoint point)
            {
                if (!current.TryGetKit(point, out _) || !visited.Add(point) ||
                    !sources.Any(source => NearSource(point, source, radius))) return;
                result.Add(point);
                queue.Enqueue(point);
            }
        }

        private static bool NearSource(TerrainPoint cell, TerrainPoint source, float radius)
        {
            var interval = new Vector2(Mathf.Max(0, Mathf.Abs(cell.x - source.x) - 1),
                Mathf.Max(0, Mathf.Abs(cell.y - source.y) - 1));
            return interval.sqrMagnitude < radius * radius;
        }
    }

    internal sealed class TerrainInteriorExposure
    {
        private readonly TerrainGrid current;
        private readonly HashSet<TerrainPoint> shown, sources, placed;
        private readonly float radius, softness;
        private readonly Dictionary<Vector2, float> alphaSamples = new Dictionary<Vector2, float>();

        public TerrainInteriorExposure(TerrainGrid current, HashSet<TerrainPoint> shown, HashSet<TerrainPoint> sources,
            HashSet<TerrainPoint> placed, float radius, float softness)
        {
            this.current = current;
            this.shown = shown;
            this.sources = sources;
            this.placed = placed;
            this.radius = radius;
            this.softness = softness;
        }

        public IReadOnlyCollection<TerrainPoint> Cells => shown;
        public bool Contains(TerrainPoint cell) => shown.Contains(cell);

        public float AlphaAt(Vector2 position, TerrainPoint owner)
        {
            if (placed.Contains(owner)) return 1;
            if (!shown.Contains(owner)) return 0;
            // Normalize roundoff from scaled or clipped coordinates at logical and half-grid boundaries.
            position = new Vector2(SnapHalf(position.x), SnapHalf(position.y));
            if (alphaSamples.TryGetValue(position, out float existing)) return existing;
            float alpha = 0;
            if (!BordersUnrevealedSolid(position))
            {
                float distanceSquared = radius * radius;
                foreach (var source in sources)
                {
                    float x = Mathf.Max(0, position.x < source.x ? source.x - position.x : position.x - source.x - 1);
                    float y = Mathf.Max(0, position.y < source.y ? source.y - position.y : position.y - source.y - 1);
                    distanceSquared = Mathf.Min(distanceSquared, x * x + y * y);
                }
                var t = Mathf.Clamp01((radius - Mathf.Sqrt(distanceSquared)) / softness);
                alpha = t * t * (3 - 2 * t);
            }
            alphaSamples.Add(position, alpha);
            return alpha;
        }

        private bool BordersUnrevealedSolid(Vector2 position)
        {
            int right = Mathf.FloorToInt(position.x), top = Mathf.FloorToInt(position.y);
            int left = position.x == right ? right - 1 : right;
            int bottom = position.y == top ? top - 1 : top;
            for (int y = bottom; y <= top; y++)
            for (int x = left; x <= right; x++)
            {
                var cell = new TerrainPoint(x, y);
                if (!shown.Contains(cell) && current.TryGetKit(cell, out _)) return true;
            }
            return false;
        }

        private static float SnapHalf(float value)
        {
            float nearest = Mathf.Round(value * 2f) * .5f;
            return Mathf.Abs(nearest - value) <= .00002f ? nearest : value;
        }
    }
}
