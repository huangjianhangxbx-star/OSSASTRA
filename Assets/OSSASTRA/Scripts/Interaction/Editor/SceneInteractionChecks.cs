using System;
using UnityEditor;
using UnityEngine;

namespace Ossastra.Interaction.Editor
{
    public static class SceneInteractionChecks
    {
        [MenuItem("OSSASTRA/场景交互/验证选择与登记")]
        public static void Run()
        {
            CheckSelection();
            if (Application.isPlaying) CheckPlayRegistration();
            Debug.Log(Application.isPlaying ? "INTERACT-01 选择、请求身份和启停登记通过" : "INTERACT-01 选择和请求身份通过");
        }

        public static void CheckSelection()
        {
            var choices = new InteractionCandidates();
            choices.Begin(Vector3.zero);
            var owner = new object();
            InteractionCandidate Option(string name, float distance, InteractionPriority priority) =>
                new InteractionCandidate(owner, name, "use", name, Vector3.right * distance, Vector3.up, priority,
                    context => InteractionResult.Success());

            var station = Option("station", 2, InteractionPriority.Station);
            var inspect = Option("altar", 1, InteractionPriority.Inspect);
            choices.Offer(station);
            choices.Offer(inspect);
            Expect(choices.Best.SameOption(inspect), "距离优先");
            choices.Offer(Option("merchant", 1, InteractionPriority.Merchant));
            Expect(choices.Best.StableId == "merchant", "同距保留商人顺序");
            choices.Offer(Option("stone-b", 3, InteractionPriority.FixedPickup));
            choices.Offer(Option("stone-a", 3, InteractionPriority.FixedPickup));
            Expect(choices.Best.StableId == "stone-a", "固定拾取和稳定身份");
            choices.Offer(Option("ground", 5, InteractionPriority.LoosePickup));
            Expect(choices.Best.StableId == "ground", "动态散落物优先");
            Expect(!choices.Best.SameOption(inspect), "旧焦点失效不能改投其他请求");
            choices.Begin(Vector3.zero);
            Expect(!choices.Best.Valid, "清理前次焦点");
            foreach (var rank in new[] { InteractionPriority.Mechanism, InteractionPriority.Campfire, InteractionPriority.Container,
                InteractionPriority.Merchant, InteractionPriority.Station })
            {
                choices.Offer(Option("legacy", 1, rank));
                Expect(choices.Best.Priority == rank, "同距原目标顺序 " + rank);
            }
            choices.Offer(Option("non-finite", float.NaN, InteractionPriority.LoosePickup));
            Expect(choices.Best.Priority == InteractionPriority.Station, "无效坐标不能抢占焦点");
            choices.Begin(Vector3.zero);
            InteractionCandidate Mechanism(string id, int order) => new InteractionCandidate(owner, id, "use", id,
                Vector3.right, Vector3.up, InteractionPriority.Mechanism, c => InteractionResult.Success(), true, order);
            choices.Offer(Mechanism("a-dynamic", int.MaxValue));
            choices.Offer(Mechanism("b-legacy", 1));
            choices.Offer(Mechanism("z-legacy", 0));
            Expect(choices.Best.StableId == "z-legacy", "历史同距机关保留原数组次序");
        }

        // 在 Play 同一帧创建/禁用/销毁瞬态对象，不触发 Start 中的库存/内容绑定。
        public static void CheckPlayRegistration()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("此检查需要 Play 模式");
            var obj = new GameObject("交互登记检查") { hideFlags = HideFlags.HideAndDontSave };
            var scene = obj.scene;
            var before = SceneInteractionRegistry.RegisteredCount(scene);
            try
            {
                var point = obj.AddComponent<SceneInteractable>();
                Expect(SceneInteractionRegistry.RegisteredCount(scene) == before + 1, "运行中生成后登记");
                SceneInteractionRegistry.Register(point);
                Expect(SceneInteractionRegistry.RegisteredCount(scene) == before + 1, "重复登记幂等");
                point.enabled = false;
                Expect(SceneInteractionRegistry.RegisteredCount(scene) == before, "禁用即注销");
                point.enabled = true;
                Expect(SceneInteractionRegistry.RegisteredCount(scene) == before + 1, "重新启用后登记");
                var mechanism = obj.AddComponent<Ossastra.SideView.Slice.SVSliceElevatorCall>();
                Expect(SceneInteractionRegistry.RegisteredCount(scene) == before + 2, "未写入旧数组的新机关也会登记");
                mechanism.enabled = false;
                Expect(SceneInteractionRegistry.RegisteredCount(scene) == before + 1, "机关禁用时注销");
                mechanism.enabled = true;
                Expect(SceneInteractionRegistry.RegisteredCount(scene) == before + 2, "机关重新启用后只登记一次");
            }
            finally { UnityEngine.Object.DestroyImmediate(obj); }
            Expect(SceneInteractionRegistry.RegisteredCount(scene) == before, "销毁不留登记");
        }

        private static void Expect(bool value, string meaning)
        {
            if (!value) throw new InvalidOperationException(meaning);
        }
    }
}
