/* 定向验证双网格编码、贴图坐标与跨格裁切。 */
using System;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainMutationOutputAcceptance
    {
        public static string Run()
        {
            var crossing = new TerrainPoint(0, 0);
            var bits = new[] { new TerrainPoint(-1, -1), new TerrainPoint(0, -1),
                new TerrainPoint(0, 0), new TerrainPoint(-1, 0) };
            for (int mask = 0; mask < 16; mask++)
            {
                var grid = new TerrainGrid(bits.Where((_, i) => (mask & (1 << i)) != 0)
                    .Select((point, i) => new TerrainTile(point, (i % 2 == 0) ? "a" : "b")));
                Check(TerrainInteriorGeometry.MaskAt(grid, crossing) == mask, $"双网格位序错误 {mask}。");
                var shape = TerrainInteriorGeometry.Quarters(mask, crossing).ToArray();
                Check(shape.Length == bits.Count(point => grid.TryGetKit(point, out _)), $"双网格覆盖错误 {mask}。");
                Check(shape.All(quarter => quarter.bounds.size == Vector2.one * .5f),
                    "地下图形超出对应实体格。");
            }

            var outline = TerrainSurfacePolygon.Quad(new Rect(-1, 0, 4, 2), new Rect(0, 0, 1, 1));
            var solid = TerrainSurfacePolygon.Subtract(outline, new Rect(0, 0, 1, 1)).ToArray();
            Check(solid.All(piece => piece.Area > 0) && Mathf.Abs(solid.Sum(piece => piece.Area) - 7) < .001f,
                "跨格大素材的空位裁切错误。");
            Check(solid.SelectMany(piece => piece.Vertices)
                .All(v => Mathf.Abs(v.uv.x - (v.position.x + 1) / 4) < .0001f),
                "跨格切分没有保留原来的贴图坐标。");

            var blackFill = new Rect(.25f, .125f, .5f, .75f);
            var revealArea = new Rect(0, 0, 1, 2);
            var retained = TerrainSurfacePolygon.LetFillShow(outline, blackFill, revealArea, _ => 1).ToArray();
            Check(Mathf.Abs(retained.Sum(piece => piece.Area) - 6.5f) < .001f,
                "填黑让位没有限制在标记与显露区的交集。");
            var partial = TerrainSurfacePolygon.LetFillShow(outline, blackFill, revealArea, _ => .4f).ToArray();
            Check(Mathf.Abs(partial.Sum(piece => piece.Area) - 8) < .001f &&
                partial.Count(piece => piece.Vertices.All(vertex => Mathf.Abs(vertex.alpha - .6f) < .001f)) == 1,
                "柔化内沿改变了未标记片段的透明度。");

            var removed = new TerrainPoint(1, 1);
            var side = new TerrainPoint(0, 1);
            var acrossAir = new TerrainPoint(3, 1);
            var original = new TerrainGrid(new[] { new TerrainTile(removed, "a"), new TerrainTile(side, "a"),
                new TerrainTile(acrossAir, "a") });
            var current = new TerrainGrid(original.Tiles.Where(tile => !tile.point.Equals(removed)));
            var visible = TerrainInteriorGeometry.Reveal(original, current, new[] { removed }, new[] { removed },
                new TerrainInteriorStyle { revealCells = 4 });
            Check(visible.Contains(side) && !visible.Contains(removed) && !visible.Contains(acrossAir),
                "显露带越过空气或在气口里生成了实体。");

            // Place the sample across the runtime 12-cell chunk boundary and into the soft edge.
            var old = new TerrainPoint(10, 0);
            var row = Enumerable.Range(10, 6).Select(x => new TerrainTile(new TerrainPoint(x, 0), "a")).ToArray();
            var rim = TerrainInteriorGeometry.Reveal(new TerrainGrid(row), new TerrainGrid(row.Skip(1)),
                new[] { old }, new[] { old }, new TerrainInteriorStyle { revealCells = 3, softness = 3 });
            float leftAtSeam = rim.AlphaAt(new Vector2(12, .5f), new TerrainPoint(11, 0));
            float rightAtSeam = rim.AlphaAt(new Vector2(12, .5f), new TerrainPoint(12, 0));
            Check(leftAtSeam > 0 && leftAtSeam < 1 && Mathf.Approximately(leftAtSeam, rightAtSeam),
                "分块接缝左右没有共享同一个渐变值。");
            Check(rim.AlphaAt(new Vector2(11, .5f), new TerrainPoint(11, 0)) > .99f &&
                rim.AlphaAt(new Vector2(13.5f, .5f), new TerrainPoint(13, 0)) < leftAtSeam &&
                rim.AlphaAt(new Vector2(14, .5f), new TerrainPoint(13, 0)) <= .001f,
                "断面必须清晰，显露掩边必须渐隐到黑色。");
            return "双网格 16 种占格、异材质交界、跨格气口、原 UV、填黑交集、显露传播与跨块连续渐变通过。";
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
