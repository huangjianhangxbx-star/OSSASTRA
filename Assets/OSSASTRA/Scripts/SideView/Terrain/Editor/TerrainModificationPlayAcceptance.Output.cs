/* 在原场的真实 Play 中检查多次局部增删、碰撞清空、渲染登记与差量恢复。直接服务操作与正式输入证据分别记录。 */
using System;
using System.IO;
using System.Linq;
using Ossastra.WorldRendering.SideView;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static partial class TerrainModificationPlayAcceptance
    {
        private static SideViewRenderComparison comparison;
        private static float jumpStart;
        private static string outputReport;

        private static void VerifyCaveOutput()
        {
            comparison = UnityEngine.Object.FindObjectOfType<SideViewRenderComparison>();
            Require(comparison != null && comparison.Active == SideViewRenderComparison.Recipe.OSLight,
                "原样板没有运行 OSLight。");
            var state = terrain.State;
            var catalog = UnityEngine.Object.FindObjectOfType<SideViewComparisonCardCatalog>();
            Require(catalog != null, "原样板的横版画片清单不可用。");
            var controller = owner.GetComponent<CharacterController>();
            Require(controller != null, "主控角色缺少 CharacterController。");
            var actorCell = (Vector2)terrain.workshop.transform.InverseTransformPoint(owner.transform.TransformPoint(controller.center))
                / TerrainScale.Cell(terrain.workshop.map);
            Require(terrain.BlocksPlacement(new TerrainPoint(Mathf.FloorToInt(actorCell.x), Mathf.FloorToInt(actorCell.y))),
                "真实角色占用的格子应挡住搭建。");
            var inside = new TerrainPoint(11, 0);
            var corner = new TerrainPoint(10, 1);
            var lower = new TerrainPoint(12, 0);
            var undamaged = new TerrainPoint(15, -1);
            Require(HitsTerrain(inside) && HitsTerrain(corner) && HitsTerrain(lower) && HitsTerrain(undamaged),
                "挖掘前的测试石台应有 3D 碰撞。");
            float maximum = 0;
            int maxCards = 0, maxColliders = 0;
            Dig("内部", inside);
            Require(!HitsTerrain(inside) && HitsTerrain(corner) && HitsTerrain(lower), "内部挖格后碰撞缺口错误。");
            CaptureOutput("04-大角块挖内部");
            Dig("外角", corner);
            Require(!HitsTerrain(corner) && HitsTerrain(lower) && HitsTerrain(undamaged), "挖外角错误影响了其他地块。");
            CaptureOutput("05-大角块挖外角");
            var channel = new[] { new TerrainPoint(10, 0), lower, new TerrainPoint(11, 1), new TerrainPoint(12, 1) };
            Dig("贯通", channel);
            Require(channel.All(point => !HitsTerrain(point)) && HitsTerrain(undamaged), "通道仍有碰撞或附近地基被清空。");
            CaptureOutput("06-拆除跨分块石台");

            int cards = CheckCatalog(catalog);
            var firstInterest = state.FindInterest("物资", Vector2.zero);
            var otherCategory = state.FindInterest("探索", Vector2.zero);
            Require(firstInterest != null && otherCategory != null, "雷达没有返回两类实际目标。");
            state.CompleteInterest(firstInterest.id);
            Require(state.FindInterest("物资", Vector2.zero) == null && state.FindInterest("探索", Vector2.zero) == otherCategory,
                "完成兴趣点后雷达筛选失效。");
            var mark = terrain.workshop.map;
            Require(!EditorUtility.IsDirty(mark), "试玩的增删格污染了作者地图。");

            string path = Path.Combine(Application.temporaryCachePath, "terrain-cave-acceptance-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                Require(state.Save(path).Success, "样板差量保存失败。");
                Require(state.Reset().Success && HitsTerrain(inside) && HitsTerrain(corner),
                    "重置未恢复石台实体和碰撞。");
                Require(state.Load(path).Success && channel.All(point => !HitsTerrain(point)) &&
                    !state.Snapshot.IsOriginal(OpenCell) && state.FindInterest("物资", Vector2.zero) == null,
                    "重载未恢复通道、新格来源或完成的目标。");
                Require(CheckCatalog(catalog) == cards, "重载后登记数量不同。");
                terrain.enabled = false;
                Require(terrain.CurrentOutput == null && HitsTerrain(inside), "停止改造时没有还原创作地形。");
                terrain.enabled = true;
                Require(terrain.CurrentOutput != null && !HitsTerrain(inside) && CheckCatalog(catalog) == cards,
                    "改造组件恢复时重复生成画片或遗留原碰撞。");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
            outputReport = $"原场直接服务验证 · 挖内部、外角、跨分块贯通；碰撞、雷达、存读重置及停启通过。"
                + $" 连续 3 次提交峰值 {maximum:F1} ms，每次重建画片最多 {maxCards}、碰撞块最多 {maxColliders}。";
            comparison.SelectLegacy();

            void Dig(string label, params TerrainPoint[] targets)
            {
                var result = state.Submit(new TerrainModificationRequest
                {
                    mapId = state.MapId, revision = state.Revision, actionId = "测试石台-" + label,
                    toolId = state.ToolId, operation = TerrainModifyOperation.Dig, points = targets
                });
                Require(result.Success && result.Results.Count(item => item.Allowed) == targets.Length,
                    $"改造服务拒绝「{label}」，原因 {result.Reason}。");
                maximum = Mathf.Max(maximum, terrain.LastPublishMilliseconds);
                maxCards = Mathf.Max(maxCards, terrain.RebuiltCards);
                maxColliders = Mathf.Max(maxColliders, terrain.RebuiltColliders);
                Debug.Log($"岩洞石台 {label} · {terrain.LastPublishMilliseconds:F1} ms · " +
                    $"画片 {terrain.RebuiltCards} · 碰撞块 {terrain.RebuiltColliders}");
            }
        }

        private static void CaptureOutput(string name)
        {
            // 同一编辑器拍摄批次内，先让原对照控制器消化运行时清单变更。
            comparison.SendMessage("LateUpdate", SendMessageOptions.RequireReceiver);
            Capture(name);
        }

        private static bool HitsTerrain(TerrainPoint point)
        {
            var root = terrain.workshop.transform;
            float size = TerrainScale.Cell(terrain.workshop.map);
            var start = root.TransformPoint((point.x + .5f) * size, (point.y + .5f) * size, -20);
            return Physics.RaycastAll(start, root.forward, 40, Physics.AllLayers, QueryTriggerInteraction.Ignore)
                .Any(hit => hit.collider is BoxCollider && hit.transform.IsChildOf(root));
        }

        private static int CheckCatalog(SideViewComparisonCardCatalog catalog)
        {
            var active = catalog.Entries.Where(entry => entry.Renderer != null && entry.Renderer.enabled && entry.Renderer.gameObject.activeInHierarchy &&
                !entry.Renderer.forceRenderingOff).Select(entry => entry.Renderer).ToArray();
            var output = terrain.CurrentOutput;
            Require(output != null && active.Any(renderer => renderer.transform.IsChildOf(output)) &&
                active.Distinct().Count() == active.Length, "运行时裁切后画片缺少登记或已重复登记。");
            return active.Length;
        }
    }
}
