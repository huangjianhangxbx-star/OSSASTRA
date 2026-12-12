/*
 * 场景作者配置与范围资格。输入由 InteractionRoot 仲裁，调查、拾取和存档由各自行为提交。
 * 稳定身份只在作者创建或显式修复时生成，运行中不改写存档身份。
 */
using System;
using System.Collections.Generic;
using Ossastra.Characters;
using Ossastra.Inventory;
using UnityEngine;

namespace Ossastra.Interaction
{
    using ItemDefinitionSO = Ossastra.Characters.ItemDefinitionSO;

    public enum SceneInteractionKind { Inspect, Pickup, SaveFlower = 3 }

    [DisallowMultipleComponent, AddComponentMenu("OSSASTRA/场景交互/交互点")]
    public sealed class SceneInteractable : MonoBehaviour, ISceneInteractionProvider
    {
        [SerializeField] private SceneInteractionKind kind;
        [SerializeField] private string stableId, displayName, promptText;
        [SerializeField] private Transform visualTarget;
        [SerializeField] private Vector3 contactOffset, promptOffset = new Vector3(0, .85f, 0);
        [SerializeField, Min(.01f)] private float horizontalRange = 1.8f, maxHeight = .5f;
        [SerializeField] private bool requiresGrounded = true, checkOcclusion = true;
        [SerializeField] private LayerMask obstructionMask = Physics.DefaultRaycastLayers;
        [SerializeField] private string inspectTitle;
        [SerializeField, TextArea(3, 10)] private string inspectBody;
        [SerializeField] private TextAsset inspectText;
        [SerializeField] private ItemDefinitionSO item;
        [SerializeField, Min(1)] private int quantity = 1;
        [SerializeField] private GameObject rewardDecoration;
        [SerializeField] private PickupFlameStyle pickupFlame;
        [SerializeField] private Sprite pickupDisplayIcon;

        private static readonly Dictionary<(int, string), HashSet<SceneInteractable>> Identities = new();
        private (int, string) registeredIdentity;
        private readonly RaycastHit[] hits = new RaycastHit[12];
        private IScenePointAction action;
        private ScenePickupFlame flame;
        private bool started;

        public string StableId => stableId;
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? gameObject.name : displayName;
        public string Title => string.IsNullOrWhiteSpace(inspectTitle) ? DisplayName : inspectTitle;
        public string Body => inspectText != null ? inspectText.text : inspectBody;
        public ItemDefinitionSO Item => item;
        public Sprite PickupDisplayIcon => pickupDisplayIcon != null ? pickupDisplayIcon : item?.icon;
        public int Quantity => quantity;
        public SceneInteractionKind Kind => kind;
        public bool HasUniqueId => Identities.TryGetValue(registeredIdentity, out var group) && group.Count == 1;
        public Vector3 ContactWorld => transform.TransformPoint(contactOffset);
        public Vector3 PromptWorld => transform.TransformPoint(promptOffset);
        public GameObject RewardDecoration => rewardDecoration;
        public float HorizontalRange => horizontalRange;
        public float MaxHeight => maxHeight;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetIdentities() => Identities.Clear();

#if UNITY_EDITOR
        private void Reset()
        {
            if (string.IsNullOrEmpty(stableId))
                stableId = Guid.NewGuid().ToString("N");
        }
#endif

        private void OnEnable()
        {
            registeredIdentity = (gameObject.scene.handle, stableId);
            if (!Identities.TryGetValue(registeredIdentity, out var group))
                Identities.Add(registeredIdentity, group = new HashSet<SceneInteractable>());
            group.Add(this);
            if (group.Count > 1)
            {
                Debug.LogError("同场交互点身份重复，请在副本 Inspector 生成新身份：" + stableId, this);
                foreach (var point in group) point.RefreshFixedPickup();
            }
            SceneInteractionRegistry.Register(this);
            if (started) BindAction();
        }

        private void Start()
        {
            started = true;
            BindAction();
        }

        private void BindAction()
        {
            var error = ConfigurationError();
            if (error != null) { Debug.LogError(error, this); return; }
            var host = InteractionRoot.ForScene(gameObject.scene);
            if (host == null)
            {
                // 场景与交互根可先后启用。等登记完成，只查场景索引。
                Invoke(nameof(BindAction), .5f);
                return;
            }
            if (!host.TryGetComponent<InventoryInteraction>(out var services))
            { Debug.LogError("此交互根缺少调查窗口和固定拾取需要的地图服务接线。", this); return; }
            action = kind switch
            {
                SceneInteractionKind.Pickup => new FixedPickupAction(),
                SceneInteractionKind.SaveFlower => new SaveFlowerAction(),
                _ => new InspectAction()
            };
            action.Bind(this, services);
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(RefreshFixedPickup));
            CancelInvoke(nameof(RestoreFlower));
            CancelInvoke(nameof(BindAction));
            SceneInteractionRegistry.Unregister(this);
            if (flame != null) flame.Hide();
            action?.Unbind();
            action = null;
            if (!Identities.TryGetValue(registeredIdentity, out var group)) return;
            group.Remove(this);
            if (group.Count == 0) Identities.Remove(registeredIdentity);
            else if (group.Count == 1)
                foreach (var remaining in group) remaining.RefreshFixedPickup();
        }

        public string ConfigurationError()
        {
            if (string.IsNullOrWhiteSpace(stableId) || stableId.Length > 128 || stableId.Trim() != stableId || stableId.Contains(":"))
                return "实例身份须为 1 至 128 个字符，不能含冒号或两端空白。请为此交互点生成身份。";
            if (visualTarget != null && visualTarget.gameObject.scene != gameObject.scene)
                return "绑定的表现物体必须位于本场景。";
            if (!Finite(contactOffset) || !Finite(promptOffset) || !Finite(horizontalRange) || !Finite(maxHeight) ||
                horizontalRange <= 0 || maxHeight < 0)
                return "锚点与范围必须是有限数，水平范围须大于零，高差不能为负。";
            if (kind == SceneInteractionKind.Inspect)
                return string.IsNullOrWhiteSpace(Body) ? "请填写调查正文或指定含文字的文本资产。" : null;
            if (kind == SceneInteractionKind.SaveFlower)
            {
                if (!TryGetComponent<SaveFlowerView>(out var flower) || !flower.enabled)
                    return "请在交互点所在物体上添加并启用蓝花存档点表现（SaveFlowerView）。";
                return flower.Configured ? null : "请在蓝花存档点表现中指定带蓝花材质的「主花与光效」。";
            }
            if (kind != SceneInteractionKind.Pickup) return "未知的交互行为。";
            if (item == null || string.IsNullOrWhiteSpace(item.definitionId)) return "请选择有稳定定义 ID 的物品。";
            if (quantity < 1 || quantity > (item.equipment != null ? 1 : item.maxStack))
                return "数量必须为一个合法的完整条目，不能超过单组上限。";
            if (rewardDecoration != null && (rewardDecoration.transform == transform ||
                !rewardDecoration.transform.IsChildOf(transform) || (visualTarget != null && visualTarget.IsChildOf(rewardDecoration.transform))))
                return "奖励装饰必须为代理下独立的子物体，不能包含绑定的场景表现。";
            return null;
        }

        public bool InReach(Vector3 position)
        {
            Vector3 delta = position - ContactWorld;
            return Mathf.Abs(delta.y) <= maxHeight && delta.x * delta.x + delta.z * delta.z <= horizontalRange * horizontalRange;
        }

        private bool Accessible(InteractionContext context)
        {
            var actor = context.Actor;
            if (!isActiveAndEnabled || action == null || !HasUniqueId || gameObject.scene != context.Scene ||
                actor == null || actor.gameObject.scene != context.Scene || !actor.CanSimulateIntent ||
                context.Coordinator == null || context.Coordinator.Current != actor ||
                context.Coordinator.ControlRevision != context.Revision || !InReach(actor.transform.position)) return false;
            if (requiresGrounded && (!actor.TryGetComponent<CharacterMovement>(out var move) || !move.Grounded)) return false;
            return !checkOcclusion || HasLineOfSight(actor.transform);
        }

        private bool HasLineOfSight(Transform actor)
        {
            // 从脚上方检验接触通道，忽略地面、自身与明确绑定的装饰，不忽略墙体。
            Vector3 from = actor.position + Vector3.up * .8f;
            Vector3 delta = ContactWorld + Vector3.up * .8f - from;
            float distance = delta.magnitude;
            if (distance < .001f) return true;
            int count = Physics.RaycastNonAlloc(from, delta / distance, hits, distance, obstructionMask, QueryTriggerInteraction.Ignore);
            RaycastHit[] result = hits;
            if (count == hits.Length)
            {
                result = Physics.RaycastAll(from, delta / distance, distance, obstructionMask, QueryTriggerInteraction.Ignore);
                count = result.Length;
            }
            for (int i = 0; i < count; ++i)
            {
                var hit = result[i].collider.transform;
                if (hit.IsChildOf(actor) || hit.IsChildOf(transform) || (visualTarget != null && hit.IsChildOf(visualTarget))) continue;
                if (hit.GetComponentInParent<Ossastra.Combat.CombatVitals>() != null) continue;
                return false;
            }
            return true;
        }

        public void Collect(InteractionContext context, InteractionCandidates candidates)
        {
            if (!Accessible(context) || !action.CanOffer(context)) return;
            var text = string.IsNullOrWhiteSpace(promptText) ? action.Prompt : promptText;
            candidates.Offer(new InteractionCandidate(this, stableId, action.Verb, text, ContactWorld, PromptWorld, action.Priority, Execute));
        }

        private InteractionResult Execute(InteractionContext context)
        {
            if (!Accessible(context) || !action.CanOffer(context))
                return InteractionResult.Reject("目标不再可用，请重新靠近。");
            return action.Execute(context);
        }

        internal void SetPickupVisible(bool hasReward)
        {
            if (rewardDecoration != null && rewardDecoration.activeSelf != hasReward)
                rewardDecoration.SetActive(hasReward);

            if (hasReward && pickupFlame != PickupFlameStyle.Hidden)
            {
                if (flame == null) flame = ScenePickupFlame.Create(transform);
                flame.Show(ContactWorld, pickupFlame, item.rarity);
            }
            else if (flame != null) flame.Hide();
        }

        internal void AwaitFlowerRestore()
        {
            if (!IsInvoking(nameof(RestoreFlower))) Invoke(nameof(RestoreFlower), .2f);
        }

        private void RestoreFlower() => (action as SaveFlowerAction)?.Refresh();

        internal void AwaitEditableInventory()
        {
            if (!IsInvoking(nameof(RefreshFixedPickup))) Invoke(nameof(RefreshFixedPickup), .5f);
        }

        // 等待库存就绪、身份冲突解除或作者在 Play 中修改外观时，重新同步此实例。
        public void RefreshFixedPickup()
        {
            if (action is FixedPickupAction pickup) pickup.Refresh();
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    }
}
