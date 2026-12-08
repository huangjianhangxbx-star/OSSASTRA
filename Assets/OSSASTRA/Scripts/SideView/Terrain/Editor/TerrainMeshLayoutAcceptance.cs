/* 对占格改动、跨格支撑和人工删件作纯数据验收，测试对象均为内存临时物。 */
using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainMeshLayoutAcceptance
    {
        public static string Run()
        {
            var map = ScriptableObject.CreateInstance<TerrainMap>();
            var art = ScriptableObject.CreateInstance<TerrainArt>();
            var soilArt = ScriptableObject.CreateInstance<TerrainArt>();
            var reloaded = ScriptableObject.CreateInstance<TerrainMap>();
            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                model.SetActive(false);
                art.meshPrefab = model;
                art.meshSize = new Vector3(2, 3, 1);
                map.cellSize = 1;
                map.tiles = Enumerable.Range(0, 4).SelectMany(x => Enumerable.Range(0, 2)
                    .Select(y => new TerrainTile(new TerrainPoint(x, y), "rock"))).ToList();
                Require(TerrainMeshLayout.Solve(map).Count == 0, "旧地图未保持二维默认值。");

                var body = map.Layer(TerrainLayerKind.Body);
                body.presentation = TerrainPresentation.Mesh3D;
                body.meshRules = new[] { new TerrainMeshRule { art = art, slot = TerrainSlot.Fill } };
                var edge = map.Layer(TerrainLayerKind.Border);
                edge.presentation = TerrainPresentation.Mesh3D;
                edge.meshRules = new[] {
                    new TerrainMeshRule { art = art, slot = TerrainSlot.Top, extent = new Vector2Int(2, 1) },
                    new TerrainMeshRule { art = art, slot = TerrainSlot.Ceiling },
                    new TerrainMeshRule { art = art, slot = TerrainSlot.Convex, extent = new Vector2Int(2, 2) },
                    new TerrainMeshRule { art = art, slot = TerrainSlot.Cap }
                };
                var layer = map.Layer(TerrainLayerKind.Far);
                layer.presentation = TerrainPresentation.Mesh3D;
                layer.spaceMode = TerrainSpaceMode.TrueDepth;
                layer.localDepth = 10;
                layer.meshRules = new[] { new TerrainMeshRule { art = art, slot = TerrainSlot.Fill, spacing = 2 } };
                var zone = new TerrainBackgroundRegion { id = "test-region", bounds = new Rect(0, 0, 4, 4), seed = 13 };
                zone.blanks.Add(new Rect(2, 2, 1, 1));
                map.background.regions.Add(zone);

                var full = TerrainMeshLayout.Solve(map);
                var cells = full.Where(part => part.Layer == body).ToArray();
                Require(cells.Length == 8 && cells.All(part => part.Scale == new Vector3(.5f, 1f / 3f, 1)),
                    "主体未按每个占格适配，或把原模型厚度改掉了。");
                Require(full.Count(part => part.Layer == layer) == 3 && full.Where(part => part.Layer == layer)
                    .All(part => Mathf.Approximately(part.Position.z, 10)), "背景布局未遵守留白或图层 Z。");
                var ends = full.Where(part => part.Slot == TerrainSlot.Convex).Select(part => part.Key).ToArray();
                Require(ends.Length == 4, "完整块应有四个合法凸角。");
                var down = full.First(part => part.Slot == TerrainSlot.Ceiling);
                Require(Vector3.Dot(down.Rotation * Vector3.up, Vector3.down) > .99f, "底边接头方向错误。");

                var cut = map.Read();
                cut.Paint(new[] { new TerrainPoint(1, 1) }, null);
                var exposed = TerrainMeshLayout.Solve(map, cut, true);
                Require(exposed.Count(part => part.Layer == body) == 7 && exposed.All(part => part.Key != body.Id + "|cell:1,1"),
                    "挖掉的占格仍保留三维主体。");
                Require(exposed.Where(part => part.Slot == TerrainSlot.Convex).Count(part => ends.Contains(part.Key)) < 4,
                    "跨格凸角失去支撑后仍生成。");
                Require(exposed.Any(part => part.Slot == TerrainSlot.Cap && part.Position.y == 2 &&
                    Mathf.Approximately(part.Position.x, .5f)), "被挖成一格的顶边没有换用短端。");
                Require(exposed.Any(part => part.Key == body.Id + "|cell:3,0"), "无关占格的标识丢失。");

                map.meshEdits.Add(new TerrainMeshEdit { key = down.Key, deleted = true });
                map.meshEdits.Add(new TerrainMeshEdit { key = cells[0].Key, art = art,
                    offset = new Vector3(0, 0, .25f), locked = true });
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(map), reloaded);
                var restored = TerrainMeshLayout.Solve(reloaded);
                Require(restored.All(part => part.Key != down.Key) &&
                    restored.Single(part => part.Key == cells[0].Key).Position.z == .25f &&
                    reloaded.meshEdits.Any(edit => edit.key == cells[0].Key && edit.locked),
                    "序列化恢复后丢了人工锁定、位移或删件决定。");
                Require(restored.Select(part => part.Key).Distinct().Count() == restored.Count,
                    "恢复逻辑形状后重复生成了同身份的构件。");

                soilArt.meshPrefab = model;
                soilArt.meshSize = art.meshSize;
                body.meshRules = new[]
                {
                    new TerrainMeshRule { art = art, slot = TerrainSlot.Fill, weight = 1000 },
                    new TerrainMeshRule { art = soilArt, slot = TerrainSlot.Fill, supportKit = "soil" }
                };
                var vein = new TerrainPoint(2, 0);
                var mixed = map.Read();
                mixed.Paint(new[] { vein }, "soil");
                var mixedBody = TerrainMeshLayout.Solve(map, mixed, true).Where(part => part.Layer == body).ToArray();
                Require(mixedBody.Length == 8 && mixedBody.Single(part => part.Key == body.Id + "|cell:" + vein).Art == soilArt &&
                    mixedBody.Count(part => part.Art == art) == 7, "指定给土层的模型未优先用于土层，或漏入了石层。");
                mixed.Paint(new[] { vein }, "unknown-kit");
                Require(TerrainMeshLayout.Solve(map, mixed, true).Single(part => part.Key == body.Id + "|cell:" + vein).Art == art,
                    "没有专用候选的套件未采用通用主体候选。");

                VerifyFittedModules(map, art, soilArt);
                return "三维地形数据通过：二维兼容、方块尺寸、直边接缝、主体套件选材、层间纵深、跨格支撑、露底方向和人工记录往返。";
            }
            finally
            {
                Object.DestroyImmediate(reloaded);
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(art);
                Object.DestroyImmediate(soilArt);
                Object.DestroyImmediate(map);
            }
        }

        private static void VerifyFittedModules(TerrainMap map, TerrainArt art, TerrainArt cornerArt)
        {
            map.meshEdits.Clear();
            map.cellSize = .75f;
            var body = map.Layer(TerrainLayerKind.Body);
            var border = map.Layer(TerrainLayerKind.Border);
            var cornerAnchor = new Vector2(.125f, -.25f);
            cornerArt.meshPivot = Vector3.one * .5f -
                new Vector3(cornerAnchor.x / cornerArt.meshSize.x, cornerAnchor.y / cornerArt.meshSize.y, 0);
            body.meshRules = new[] { new TerrainMeshRule { art = art, slot = TerrainSlot.Fill,
                fitToGrid = true, offset = Vector3.one, rotation = 15 } };
            border.meshRules = new[] {
                new TerrainMeshRule { art = art, slot = TerrainSlot.Top, fitToGrid = true },
                new TerrainMeshRule { art = cornerArt, slot = TerrainSlot.Convex, cornerJoin = .25f },
                new TerrainMeshRule { art = art, slot = TerrainSlot.Concave, cornerJoin = .25f }
            };
            var placed = TerrainMeshLayout.Solve(map, terrainOnly: true);
            var sample = placed.Single(part => part.Key == body.Id + "|cell:0,0");
            var dimensions = Vector3.Scale(sample.Scale, art.meshSize);
            Require((dimensions - Vector3.one * .75f).sqrMagnitude < .000001f &&
                sample.Position == new Vector3(.375f, .375f, 0) && Quaternion.Angle(sample.Rotation, Quaternion.identity) < .01f,
                "三维方块没有服从实际格尺寸，或受素材偏移、旋转或厚度影响。");

            var rails = placed.Where(part => part.Slot == TerrainSlot.Top).OrderBy(part => part.Position.x).ToArray();
            Require(rails.Length == 4, "连续顶边应由四格构件接合。");
            float Start(TerrainMeshPlacement part) => part.Position.x - part.Scale.x * art.meshSize.x * .5f;
            float End(TerrainMeshPlacement part) => part.Position.x + part.Scale.x * art.meshSize.x * .5f;
            for (int index = 1; index < rails.Length; index++)
                Require(Mathf.Approximately(End(rails[index - 1]), Start(rails[index])), "连续顶边的相邻构件发生重叠或露缝。");
            Require(Mathf.Approximately(Start(rails[0]), .1875f) && Mathf.Approximately(End(rails[3]), 2.8125f),
                "相邻拐角的接头未占用各自正好四分之一格。");
            var corner = map.Read().Corners().Single(item => item.Point.Equals(new TerrainPoint(4, 2)));
            var fittedCorner = placed.Single(part => part.Key == border.Id + "|" + corner.Key);
            var worldJoin = fittedCorner.Position + fittedCorner.Rotation * (Vector3)cornerAnchor;
            Require((worldJoin - new Vector3(3, 1.5f, 0)).sqrMagnitude < .000001f,
                "模型原生拐角的接点未随构件朝向旋转至逻辑顶点。");

            var cut = map.Read();
            cut.Paint(new[] { new TerrainPoint(1, 1) }, null);
            var afterCut = TerrainMeshLayout.Solve(map, cut, true);
            var shortRail = afterCut.Single(part => part.Slot == TerrainSlot.Top && part.Position.y == 1.5f && part.Position.x < .75f);
            Require(Mathf.Approximately(Start(shortRail), .1875f) && Mathf.Approximately(End(shortRail), .5625f),
                "挖掘后新凸角未接管原顶边的端头。");

            var crossing = new TerrainGrid(Enumerable.Range(9, 6).SelectMany(x => Enumerable.Range(0, 2)
                .Select(y => new TerrainTile(new TerrainPoint(x, y), "rock"))));
            string[] Names() => TerrainMeshLayout.Chunks(TerrainMeshLayout.Solve(map, crossing, true))
                .Select(chunk => TerrainMeshLayout.ChunkName(chunk)).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            var before = Names();
            var crossCut = new[] { new TerrainPoint(11, 1), new TerrainPoint(12, 1) };
            crossing.Paint(crossCut, null);
            var after = Names();
            Require(before.Length == 4 && !before.Intersect(after).Any(),
                "跨空间块挖掘未更新两侧主体和边带的实际签名。");
            crossing.Paint(crossCut, "rock");
            Require(before.SequenceEqual(Names()), "跨空间块回填没有恢复原接头、主体身份和输出签名。");

            var recess = new TerrainGrid(Enumerable.Range(0, 4).SelectMany(x => Enumerable.Range(0, 4)
                .Where(y => x >= 2 || y < 2).Select(y => new TerrainTile(new TerrainPoint(x, y), "rock"))));
            var recessedVertex = new TerrainPoint(2, 2);
            var large = new TerrainMeshRule { art = art, slot = TerrainSlot.Concave, extent = new Vector2Int(2, 2) };
            var originalCorner = recess.Corners().Single(corner => corner.Slot == TerrainSlot.Concave && corner.Point.Equals(recessedVertex));
            Require(TerrainMeshLayout.CornerSupported(recess, originalCorner, large), "完整双臂不应拒绝合法大凹角。");
            recess.Paint(new[] { new TerrainPoint(0, 1) }, null);
            var survivingCorner = recess.Corners().Single(corner => corner.Slot == TerrainSlot.Concave && corner.Point.Equals(recessedVertex));
            Require(!TerrainMeshLayout.CornerSupported(recess, survivingCorner, large) &&
                TerrainMeshLayout.CornerSupported(recess, survivingCorner, border.meshRules[2]),
                "凹角仍在但一侧支撑变短时，应放弃原大件并允许合法小件。");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
