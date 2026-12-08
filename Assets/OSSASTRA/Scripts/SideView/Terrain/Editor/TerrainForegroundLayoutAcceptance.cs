/* 验证近镜头构图的稳定身份、局部重建与人工决定。测试图只在内存中存在。 */
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainForegroundLayoutAcceptance
    {
        [MenuItem("OSSASTRA/地形工坊/验证近镜头前景数据")]
        private static void VerifyMenu() => Debug.Log(Run());

        public static string Run()
        {
            var map = ScriptableObject.CreateInstance<TerrainMap>();
            var art = ScriptableObject.CreateInstance<TerrainArt>();
            var endArt = ScriptableObject.CreateInstance<TerrainArt>();
            var supportArt = ScriptableObject.CreateInstance<TerrainArt>();
            var texture = new Texture2D(8, 8);
            try
            {
                art.texture = texture;
                map.cellSize = .5f;
                map.foreground.enabled = true;
                var material = new TerrainForegroundMaterial { art = art, size = new Vector2(2, 3) };
                map.foreground.materials.Add(material);
                var bottom = new TerrainForegroundRegion
                {
                    id = "bottom", preset = TerrainForegroundPreset.Clusters, bounds = new Rect(0, 0, 12, 2),
                    spacing = 3, clusterCount = 2, density = 1
                };
                var side = new TerrainForegroundRegion { id = "side", preset = TerrainForegroundPreset.Structure };
                side.anchors.Add(new TerrainForegroundAnchor { id = "pillar", position = new Vector2(40, 2) });
                map.foreground.regions.Add(bottom);
                map.foreground.regions.Add(side);
                var sideDraft = JsonUtility.FromJson<TerrainForegroundRegion>(JsonUtility.ToJson(side));
                Require(TerrainForegroundLayout.Solve(map, sideDraft).Parts.Count == 1,
                    "复制构图区试摆时，把同身份的正式记录错认成了提前占用的另一个区。");

                var first = TerrainForegroundLayout.Solve(map, bottom).Parts.ToArray();
                Require(first.Length >= 2, "底部至少产生两个合法候选。");
                var again = TerrainForegroundLayout.Solve(map, bottom).Parts;
                Require(first.Select(p => (p.Key, p.Bounds)).SequenceEqual(again.Select(p => (p.Key, p.Bounds))),
                    "重复生成导致位置或身份变化。");
                var structure = TerrainForegroundLayout.Solve(map, side).Parts.Single();
                Require(structure.DecorAnchor == new Vector2(40, 2) && structure.Bounds.center == new Vector2(20, 1),
                    "侧向锚点没有从格坐标正确映射到同一作者平面。");
                var adjacent = new TerrainForegroundRegion { id = "adjacent", preset = TerrainForegroundPreset.Structure };
                adjacent.anchors.Add(side.anchors[0]);
                map.foreground.regions.Add(adjacent);
                Require(TerrainForegroundLayout.Solve(map, adjacent).Parts.Count == 0, "相邻区重复生成了一件共享结构。");
                var beforeTransfer = TerrainAssembly.Solve(map);
                side.anchors.Clear();
                var afterTransfer = TerrainAssembly.SolveForegroundRegion(map, beforeTransfer, side.id);
                Require(afterTransfer.Parts.Single(p => p.Key == structure.Key).ForegroundRegionId == adjacent.id,
                    "局部解算没有把共享结构交回仍引用它的相邻区。");
                var retained = TerrainDecorEdit.From(structure, map.cellSize);
                retained.locked = true;
                side.edits.Add(retained);
                var lockedOwner = TerrainAssembly.Solve(map).Parts.Single(p => p.Key == structure.Key);
                Require(lockedOwner.ForegroundRegionId == side.id && lockedOwner.Locked,
                    "先前的锁定大件丢失或被相邻区重复生成。");
                side.edits.Clear();
                side.anchors.Add(adjacent.anchors[0]);

                var deleted = TerrainDecorEdit.From(first[0], map.cellSize);
                deleted.deleted = true;
                bottom.edits.Add(deleted);
                var moved = TerrainDecorEdit.From(first[1], map.cellSize);
                moved.position = new Vector2(2, 3.5f);
                moved.locked = true;
                bottom.edits.Add(moved);
                var previous = TerrainAssembly.Solve(map);
                var previousSide = previous.Parts.Single(p => p.ForegroundRegionId == side.id);
                ++bottom.seed;
                var selective = TerrainAssembly.SolveForegroundRegion(map, previous, bottom.id);
                Require(selective.Parts.Any(p => ReferenceEquals(p, previousSide)), "局部求解重建了无关区实例。");
                var changed = TerrainForegroundLayout.Solve(map, bottom).Parts;
                Require(changed.All(p => p.Key != deleted.key), "本区换种后删件复活。");
                Require(changed.Single(p => p.Key == moved.key).DecorAnchor == moved.position, "本区换种移动了锁定件。");
                Require(TerrainForegroundLayout.Solve(map, side).Parts.Single().Bounds == structure.Bounds,
                    "本区换种改变了另一个区。");
                // Fixture textures and art have no asset path. Use Unity's in-session JSON
                // references here; the authored sample verifies actual asset save and reopen.
                var snapshot = JsonUtility.ToJson(map);
                var roundTrip = ScriptableObject.CreateInstance<TerrainMap>();
                try
                {
                    JsonUtility.FromJsonOverwrite(snapshot, roundTrip);
                    var restoredRegion = roundTrip.foreground.regions[0];
                    Require(restoredRegion.edits.Any(e => e.key == deleted.key && e.deleted) &&
                        restoredRegion.edits.Any(e => e.key == moved.key && e.locked && e.art == art),
                        "测试地图读回的手调记录或临时图件引用不完整。");
                    var restored = TerrainForegroundLayout.Solve(roundTrip, restoredRegion).Parts;
                    Require(restored.All(p => p.Key != deleted.key) && restored.Any(p => p.Key == moved.key && p.Locked),
                        "序列化往返丢失了锁定或删除决定。");
                }
                finally { Object.DestroyImmediate(roundTrip); }

                var hanging = new TerrainForegroundRegion
                {
                    id = "top", preset = TerrainForegroundPreset.Hanging, axisStart = new Vector2(0, 8),
                    axisEnd = new Vector2(8, 8), spacing = 3, density = 1
                };
                material.cutEdges = TerrainForegroundCut.Top;
                var unsupported = TerrainForegroundLayout.Solve(map, hanging);
                Require(unsupported.Parts.Count == 0 && unsupported.Issues.Count > 0,
                    "只有挂接轴、没有上端承载时，仍自动生成了悬空截根。");
                supportArt.texture = texture;
                var supportMaterial = new TerrainForegroundMaterial
                {
                    art = supportArt, size = new Vector2(5, 2), supportOpaque = new Rect(.38f, .3f, .24f, .4f)
                };
                hanging.supportArt = supportArt;
                map.foreground.materials.Add(supportMaterial);
                Require(TerrainForegroundLayout.Solve(map, hanging).Parts.Count == 0,
                    "承载件不透明区窄于切口时仍然生成根部。");
                supportMaterial.supportOpaque = new Rect(.15f, .3f, .7f, .4f);
                var supported = TerrainForegroundLayout.Solve(map, hanging).Parts;
                var root = supported.First(p => p.Art == art);
                var support = supported.Single(p => p.ForegroundSupport && p.ForegroundStructureId == root.ForegroundStructureId);
                Require(root.ForegroundCutEdges == TerrainForegroundCut.None && root.LayerId == support.LayerId &&
                    TerrainForegroundLayout.IsGeneratedSupport(support.Key) && support.SortOrder(map) > root.SortOrder(map),
                    "合法承接没有同层遮源裁边或没有稳定承载身份。");
                var rootMoved = TerrainDecorEdit.From(root, map.cellSize);
                rootMoved.position += Vector2.right;
                rootMoved.rebound = rootMoved.locked = true;
                hanging.edits.Add(rootMoved);
                var replacedRoot = TerrainForegroundLayout.Solve(map, hanging).Parts;
                Require(replacedRoot.Any(p => p.Key == root.Key && p.Locked &&
                    p.ForegroundCutEdges == TerrainForegroundCut.Top) &&
                    !replacedRoot.Any(p => p.ForegroundStructureId == root.ForegroundStructureId && p.ForegroundSupport),
                    "移动人工根后仍将裁边标为被旧承载遮住，或丢失了人工根。");
                hanging.edits.Clear();
                material.role = TerrainForegroundRole.Middle;
                material.join = new Vector2(.1f, .9f);
                material.joinKey = "测试接续";
                material.cutEdges = TerrainForegroundCut.Top | TerrainForegroundCut.Bottom;
                var missingEnd = TerrainForegroundLayout.Solve(map, hanging);
                Require(missingEnd.Parts.Count == 0 && missingEnd.Issues.Count > 0, "缺自然端头时仍排出了断开的重复件。");
                endArt.texture = texture;
                map.foreground.materials.Add(new TerrainForegroundMaterial
                {
                    art = endArt, role = TerrainForegroundRole.End, size = new Vector2(2, 3), joinKey = material.joinKey,
                    join = material.join, cutEdges = TerrainForegroundCut.Top
                });
                var joined = TerrainForegroundLayout.Solve(map, hanging).Parts;
                var middle = joined.First();
                var end = joined.Single(p => p.ForegroundStructureId == middle.ForegroundStructureId &&
                    p.Art == endArt);
                Require((end.ForegroundCutEdges & TerrainForegroundCut.Top) == 0, "合法接续依然把内部边当作暴露裁边。");
                var deletedMiddle = TerrainDecorEdit.From(middle, map.cellSize);
                deletedMiddle.deleted = true;
                hanging.edits.Add(deletedMiddle);
                var broken = TerrainForegroundLayout.Solve(map, hanging);
                Require(broken.Parts.All(p => p.ForegroundStructureId != middle.ForegroundStructureId) &&
                    broken.Issues.Count > 0, "拆掉接续后仍生成悬空端头。");
                var lockedEnd = TerrainDecorEdit.From(end, map.cellSize);
                lockedEnd.locked = true;
                hanging.edits.Add(lockedEnd);
                var exposed = TerrainForegroundLayout.Solve(map, hanging).Parts.Single(p => p.Key == end.Key);
                Require(exposed.Locked && (exposed.ForegroundCutEdges & TerrainForegroundCut.Top) != 0,
                    "拆掉连接后应保留锁定件并恢复裁边检查。");
                return "近镜头前景数据通过：稳定生成、局部更新、共享锚点、锁定删除序列化、同层裁边承接和断开接续。";
            }
            finally
            {
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(art);
                Object.DestroyImmediate(endArt);
                Object.DestroyImmediate(supportArt);
                Object.DestroyImmediate(map);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
