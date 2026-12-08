/* 局部裁切地表片段并保留原始位置、UV、绕序和内沿过渡。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    internal readonly struct TerrainSurfaceVertex
    {
        public readonly Vector2 position, uv;
        public readonly float alpha;

        public TerrainSurfaceVertex(Vector2 position, Vector2 uv, float alpha) =>
            (this.position, this.uv, this.alpha) = (position, uv, alpha);

        public static TerrainSurfaceVertex Lerp(TerrainSurfaceVertex first, TerrainSurfaceVertex second, float t) =>
            new TerrainSurfaceVertex(Vector2.Lerp(first.position, second.position, t),
                Vector2.Lerp(first.uv, second.uv, t), Mathf.Lerp(first.alpha, second.alpha, t));
    }

    internal sealed class TerrainSurfacePolygon
    {
        public readonly TerrainSurfaceVertex[] Vertices;
        public float Area
        {
            get
            {
                float sum = 0;
                var origin = Vertices[0].position;
                for (int i = 1; i < Vertices.Length - 1; i++)
                {
                    var a = Vertices[i].position - origin;
                    var b = Vertices[i + 1].position - origin;
                    sum += a.x * b.y - a.y * b.x;
                }
                return Mathf.Abs(sum * .5f);
            }
        }

        public Rect Bounds
        {
            get
            {
                var lower = Vertices[0].position;
                var upper = lower;
                foreach (var vertex in Vertices)
                {
                    lower = Vector2.Min(lower, vertex.position);
                    upper = Vector2.Max(upper, vertex.position);
                }
                return Rect.MinMaxRect(lower.x, lower.y, upper.x, upper.y);
            }
        }

        private TerrainSurfacePolygon(TerrainSurfaceVertex[] vertices) => Vertices = vertices;

        public static TerrainSurfacePolygon Quad(Rect bounds, Rect uv, float alpha = 1) =>
            new TerrainSurfacePolygon(new[]
            {
                new TerrainSurfaceVertex(bounds.min, uv.min, alpha),
                new TerrainSurfaceVertex(new Vector2(bounds.xMin, bounds.yMax), new Vector2(uv.xMin, uv.yMax), alpha),
                new TerrainSurfaceVertex(bounds.max, uv.max, alpha),
                new TerrainSurfaceVertex(new Vector2(bounds.xMax, bounds.yMin), new Vector2(uv.xMax, uv.yMin), alpha)
            });

        public static TerrainSurfacePolygon FromPart(TerrainPart part)
        {
            var uv = part.UV;
            float left = part.FlipX ? uv.xMax : uv.xMin, right = part.FlipX ? uv.xMin : uv.xMax;
            float low = part.FlipY ? uv.yMax : uv.yMin, high = part.FlipY ? uv.yMin : uv.yMax;
            float Alpha(int vertex) => (part.FadeVertices & (1 << vertex)) == 0 ? 1 : 0;
            return new TerrainSurfacePolygon(new[]
            {
                new TerrainSurfaceVertex(part.A, new Vector2(left, low), Alpha(0)),
                new TerrainSurfaceVertex(part.B, new Vector2(left, high), Alpha(1)),
                new TerrainSurfaceVertex(part.C, new Vector2(right, high), Alpha(2)),
                new TerrainSurfaceVertex(part.D, new Vector2(right, low), Alpha(3))
            });
        }

        public static IEnumerable<TerrainSurfacePolygon> Subtract(TerrainSurfacePolygon polygon, Rect bounds)
        {
            if (!polygon.Bounds.Overlaps(bounds))
            {
                yield return polygon;
                yield break;
            }
            foreach (var outside in Split(polygon, bounds, false, out _)) yield return outside;
        }

        public static TerrainSurfacePolygon Intersect(TerrainSurfacePolygon polygon, Rect bounds)
        {
            Split(polygon, bounds, false, out var inside);
            return inside;
        }

        public TerrainSurfacePolygon MultiplyAlpha(Func<Vector2, float> factor)
        {
            var result = Vertices.Select(vertex => new TerrainSurfaceVertex(vertex.position, vertex.uv,
                vertex.alpha * Mathf.Clamp01(factor(vertex.position)))).ToArray();
            return result.Any(vertex => vertex.alpha > .00001f) ? new TerrainSurfacePolygon(result) : null;
        }

        public static IEnumerable<TerrainSurfacePolygon> LetFillShow(TerrainSurfacePolygon polygon,
            Rect sourceUv, Rect area, Func<Vector2, float> fadeAt)
        {
            if (!polygon.Bounds.Overlaps(area))
            {
                yield return polygon;
                yield break;
            }
            var surrounding = Split(polygon, area, false, out var scoped);
            foreach (var outside in surrounding)
                yield return outside;
            // Use the same UV on every fragment, including mirrored and rotated silhouettes.
            if (scoped == null) yield break;
            var outsideFill = Split(scoped, sourceUv, true, out var fill);
            foreach (var opaque in outsideFill)
                yield return opaque;
            var retainedFill = fill?.MultiplyAlpha(point => 1 - fadeAt(point));
            if (retainedFill != null) yield return retainedFill;
        }

        private static List<TerrainSurfacePolygon> Split(TerrainSurfacePolygon polygon, Rect rect, bool textureSpace,
            out TerrainSurfacePolygon inside)
        {
            var outside = new List<TerrainSurfacePolygon>(4);
            Vector2 Coord(TerrainSurfaceVertex vertex) => textureSpace ? vertex.uv : vertex.position;
            var inner = polygon;
            Partition(v => Coord(v).x - rect.xMin);
            Partition(v => rect.xMax - Coord(v).x);
            Partition(v => Coord(v).y - rect.yMin);
            Partition(v => rect.yMax - Coord(v).y);
            inside = inner;
            return outside;

            void Partition(Func<TerrainSurfaceVertex, float> side)
            {
                if (inner == null) return;
                if (inner.Vertices.All(vertex => side(vertex) >= 0)) return;
                if (inner.Vertices.All(vertex => side(vertex) <= 0))
                {
                    outside.Add(inner);
                    inner = null;
                    return;
                }
                var outer = inner.Clip(side, false);
                if (outer != null) outside.Add(outer);
                inner = inner.Clip(side, true);
            }
        }

        private TerrainSurfacePolygon Clip(Func<TerrainSurfaceVertex, float> side, bool forward)
        {
            float direction = forward ? 1 : -1;
            var output = new List<TerrainSurfaceVertex>(Vertices.Length + 1);
            var previous = Vertices[Vertices.Length - 1];
            float before = side(previous) * direction;
            foreach (var current in Vertices)
            {
                float after = side(current) * direction;
                if ((before >= 0) != (after >= 0))
                    output.Add(TerrainSurfaceVertex.Lerp(previous, current, before / (before - after)));
                if (after >= 0) output.Add(current);
                previous = current;
                before = after;
            }
            if (output.Count < 3) return null;
            var piece = new TerrainSurfacePolygon(output.ToArray());
            return piece.Area > .000001f ? piece : null;
        }
    }
}
