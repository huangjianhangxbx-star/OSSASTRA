/* 用受控网格回归改格权限、原表层来源与差量读档。 */
using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static class TerrainModificationAcceptance
    {
        public static string Run()
        {
            var map = ScriptableObject.CreateInstance<TerrainMap>();
            var kit = ScriptableObject.CreateInstance<TerrainKit>();
            var slot = Path.Combine(Application.temporaryCachePath, "terrain-acceptance-" + Guid.NewGuid().ToString("N"));
            try
            {
                kit.SetAuthoringId("stone");
                map.kits = new[] { kit };
                map.tiles = new[] { (0, 2), (1, 2), (2, 2), (3, 2), (4, 2), (5, 2) }
                    .Select(cell => new TerrainTile(new TerrainPoint(cell.Item1, cell.Item2), "stone")).ToList();
                var rules = map.modification;
                rules.enabled = true;
                rules.id = "acceptance";
                rules.toolId = "test-drill";
                rules.placementKit = "stone";
                rules.bounds = new RectInt(0, 0, 9, 7);
                rules.breakableAreas.Add(new RectInt(0, 2, 5, 1));
                rules.protections.Add(new TerrainProtectionSource { id = "room", area = new RectInt(2, 1, 2, 3) });
                rules.protections.Add(new TerrainProtectionSource
                {
                    id = "fixture", objectId = "same-author-id", anchor = new TerrainPoint(2, 3),
                    area = new RectInt(0, -1, 1, 1)
                });
                rules.protections.Add(new TerrainProtectionSource
                {
                    id = "access", area = new RectInt(3, 3, 1, 1), blockDig = false, blockPlace = true
                });
                rules.interests.Add(new TerrainInterestPoint { id = "supply", category = "物资", point = new TerrainPoint(4, 5) });
                rules.interests.Add(new TerrainInterestPoint { id = "story", category = "剧情", point = new TerrainPoint(3, 3) });
                var shared = new TerrainPoint(2, 2);
                Require(rules.ProtectionAt(shared, TerrainModifyOperation.Dig).Count() == 2, "同一格应列出两个保护来源。");
                var moved = new TerrainModificationState(map, _ => true, _ => new TerrainPoint(4, 3));
                Require(moved.Check(new TerrainPoint(4, 2), TerrainModifyOperation.Dig) == TerrainModifyReason.Protected,
                    "作者对象移动后应以实际接触格计算保护。");
                var missing = new TerrainModificationState(map, _ => true, _ => null);
                Require(missing.Check(shared, TerrainModifyOperation.Dig) == TerrainModifyReason.Protected,
                    "关联对象缺失时，独立区域仍保护原格。");
                rules.protections.RemoveAt(1);
                var state = new TerrainModificationState(map, _ => true);
                Require(state.Check(shared, TerrainModifyOperation.Dig) == TerrainModifyReason.Protected,
                    "移除对象来源不能解除剩余独立保护。");

                var valid = new TerrainPoint(1, 2);
                var range = state.Submit(Request(state, "range", TerrainModifyOperation.Dig, valid, valid, shared,
                    new TerrainPoint(0, 2), new TerrainPoint(-1, 2), new TerrainPoint(5, 2)));
                Require(range.Success && range.Revision == 1 &&
                    range.Results.Select(item => item.Reason).SequenceEqual(new[] { TerrainModifyReason.Allowed,
                        TerrainModifyReason.Protected, TerrainModifyReason.Boundary, TerrainModifyReason.OutsideMap,
                        TerrainModifyReason.NotBreakable }), "跨保护区范围请求应逐格裁决、一次提交。");
                var duplicate = state.Submit(Request(state, "range", TerrainModifyOperation.Dig, new TerrainPoint(4, 2)));
                Require(!duplicate.Success && duplicate.Reason == TerrainModifyReason.Duplicate, "同一动作作用重复到达时应拒绝。");
                var old = Request(state, "old", TerrainModifyOperation.Dig, new TerrainPoint(4, 2));
                old.revision = 0;
                Require(state.Submit(old).Reason == TerrainModifyReason.Stale, "旧修订应拒绝。");
                var ordinary = Request(state, "ordinary", TerrainModifyOperation.Dig, new TerrainPoint(4, 2));
                ordinary.toolId = "basic-attack";
                Require(state.Submit(ordinary).Reason == TerrainModifyReason.InvalidTool, "普通攻击不能当作挖掘工具。");
                Require(!state.Submit(Request(state, "body", TerrainModifyOperation.Place, valid),
                    _ => TerrainModifyReason.ActorOverlap).Success && state.Revision == 1, "不能先将地块放进角色。");
                Require(state.Submit(Request(state, "rebuild", TerrainModifyOperation.Place, valid)).Success &&
                    state.Snapshot.DisplacedOriginals.Contains(valid) && !state.Snapshot.IsOriginal(valid),
                    "挖除后放回同材质必须保留玩家格身份。");
                Require(state.Submit(Request(state, "clearance", TerrainModifyOperation.Place, new TerrainPoint(3, 3))).Reason ==
                    TerrainModifyReason.Protected, "独立禁放置权限应生效。");

                Require(state.FindInterest("物资", new Vector2(3, 3))?.id == "supply", "类别筛选应找到相符的真实位置。");
                Require(state.CompleteInterest("supply") && state.FindInterest("物资", Vector2.zero) == null,
                    "已完成雷达目标应立即隐藏。");
                Require(state.Save(slot).Success, "样板档应能保存。");
                Require(state.Save(slot).Success, "相同基底的存档应能原子更新。");
                var restored = new TerrainModificationState(map, _ => true);
                Require(restored.Load(slot).Success && restored.Snapshot.Current.TryGetKit(valid, out var restoredKit) &&
                    restoredKit == "stone" && !restored.Snapshot.IsOriginal(valid) &&
                    restored.FindInterest("物资", Vector2.zero) == null && map.tiles.Count == 6,
                    "重进应找回玩家格与完成状态，同时源地图保持原样。");
                var denied = new TerrainModificationState(map, _ => false);
                Require(denied.Submit(Request(denied, "output", TerrainModifyOperation.Dig, valid)).Reason ==
                    TerrainModifyReason.OutputFailed && denied.Snapshot.IsOriginal(valid) && denied.Revision == 0,
                    "派生输出未准备好就不能发布实体变化。");
                Require(restored.Reset().Success && restored.Snapshot.IsOriginal(valid) &&
                    restored.FindInterest("物资", Vector2.zero) != null, "显式重置应恢复源格与兴趣点。");
                string saved = File.ReadAllText(slot);
                rules.baseVersion++;
                var different = new TerrainModificationState(map, _ => true);
                Require(different.Load(slot).Reason == TerrainModifyReason.BaselineMismatch &&
                    different.Save(slot).Reason == TerrainModifyReason.BaselineMismatch && File.ReadAllText(slot) == saved,
                    "基底不匹配时，读取和另存到同一路径均应保留原文件。");
                return "地块改造通过：保护并集、跨格裁决、工具代际、放置阻塞、原外壳来源、输出失败、雷达筛选及差量重载。";
            }
            finally
            {
                if (File.Exists(slot)) File.Delete(slot);
                UnityEngine.Object.DestroyImmediate(map);
                UnityEngine.Object.DestroyImmediate(kit);
            }
        }

        private static TerrainModificationRequest Request(TerrainModificationState state, string action,
            TerrainModifyOperation operation, params TerrainPoint[] points) => new TerrainModificationRequest
            {
                mapId = state.MapId, toolId = state.ToolId, revision = state.Revision,
                actionId = action, operation = operation, points = points
            };

        private static void Require(bool valid, string explanation)
        {
            if (!valid) throw new InvalidOperationException(explanation);
        }
    }
}
