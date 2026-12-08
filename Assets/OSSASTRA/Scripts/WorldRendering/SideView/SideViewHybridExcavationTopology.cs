using System;
using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;

namespace Ossastra.WorldRendering.SideView
{
    internal sealed class SideViewHybridExcavationTopology
    {
        private readonly List<TerrainPoint> openHoles = new();
        private readonly Dictionary<TerrainPoint, int> solids = new();
        private readonly Dictionary<int, (int min, int max)> rows = new();
        private readonly Dictionary<TerrainPoint, bool> airAccess = new();
        private readonly HashSet<TerrainPoint> component = new();
        private readonly Queue<TerrainPoint> pending = new();

        internal IReadOnlyList<TerrainPoint> OpenHoles => openHoles;
        internal IReadOnlyDictionary<TerrainPoint, int> Solids => solids;

        internal void Rebuild(TerrainGrid original, TerrainGrid current, IReadOnlyCollection<TerrainPoint> displaced, int depth)
        {
            openHoles.Clear();
            solids.Clear();
            rows.Clear();
            airAccess.Clear();
            component.Clear();
            pending.Clear();
            if (current == null || original == null || displaced == null || displaced.Count == 0) return;

            foreach (var tile in current.Tiles)
            {
                var point = tile.point;
                rows[point.y] = rows.TryGetValue(point.y, out var row) ?
                    (Math.Min(row.min, point.x), Math.Max(row.max, point.x)) : (point.x, point.x);
            }
            foreach (var point in displaced)
                if (original.TryGetKit(point, out _) && !current.TryGetKit(point, out _) && IsOpen(current, point))
                    openHoles.Add(point);

            pending.Clear();
            foreach (var point in openHoles) VisitSolids(current, point, 1);
            while (pending.Count > 0)
            {
                var point = pending.Dequeue();
                int next = solids[point] + 1;
                if (next <= depth) VisitSolids(current, point, next);
            }
        }

        private bool IsOpen(TerrainGrid terrain, TerrainPoint seed)
        {
            if (airAccess.TryGetValue(seed, out bool known)) return known;
            pending.Clear();
            component.Clear();
            pending.Enqueue(seed);
            component.Add(seed);
            bool open = false;
            while (pending.Count > 0)
            {
                var point = pending.Dequeue();
                // Past the first or last occupied cell in this row, there is a continuous path to outside air.
                if (!rows.TryGetValue(point.y, out var row) || point.x < row.min || point.x > row.max ||
                    airAccess.TryGetValue(point, out bool reachesOutside) && reachesOutside)
                {
                    open = true;
                    break;
                }
                Visit(point.Offset(-1, 0));
                Visit(point.Offset(1, 0));
                Visit(point.Offset(0, -1));
                Visit(point.Offset(0, 1));
            }
            foreach (var point in component) airAccess[point] = open;
            return open;

            void Visit(TerrainPoint point)
            {
                if (airAccess.TryGetValue(point, out bool outside) && !outside || terrain.TryGetKit(point, out _) ||
                    !component.Add(point)) return;
                pending.Enqueue(point);
            }
        }

        private void VisitSolids(TerrainGrid terrain, TerrainPoint point, int depth)
        {
            Visit(point.Offset(-1, 0));
            Visit(point.Offset(1, 0));
            Visit(point.Offset(0, -1));
            Visit(point.Offset(0, 1));

            void Visit(TerrainPoint adjacent)
            {
                if (solids.ContainsKey(adjacent) || !terrain.TryGetKit(adjacent, out _)) return;
                solids.Add(adjacent, depth);
                pending.Enqueue(adjacent);
            }
        }
    }
}
