// 历史场景的序列化接线与领域适配器。每个场景的普通输入只由 InteractionRoot 消费。
using Ossastra.Characters;
using Ossastra.Commerce.Presentation;
using Ossastra.Commerce.Runtime;
using Ossastra.Crafting;
using Ossastra.Interaction;
using Ossastra.SideView.Slice;
using Ossastra.SideViewWorld;
using Ossastra.UserInterface;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ossastra.Inventory
{
    [DisallowMultipleComponent]
    public sealed class InventoryInteraction : MonoBehaviour, ISceneInteractionHost
    {
        [SerializeField] private InventorySession session;
        [SerializeField] private InventoryView view;
        [SerializeField] private PrototypeCampfire campfire;
        [SerializeField] private HealingBottleService healing;
        [SerializeField] private CommerceService commerce;
        [SerializeField] private CommerceUIRoot commerceUi;
        [Header("可选合成根 / 同一交互Action")]
        [SerializeField] private CraftingRoot crafting;
        [Tooltip("旧场景保存椅与升降机的兼容接线。通用交互点自动登记。")]
        [SerializeField] private SVSliceWorldInteractable[] sliceTargets = System.Array.Empty<SVSliceWorldInteractable>();
        public InputAction interactAction = new InputAction("InventoryInteract", InputActionType.Button, "<Keyboard>/f");

        public InteractionRoot Root { get; private set; }
        internal InventorySession SceneInventory => session;
        internal InventoryView SceneView => view;
        public CharacterControlCoordinator Coordinator => session != null ? session.Coordinator : null;
        public string Prompt => Root != null && Root.TryGetFocus(out var focus) ? focus.Text : string.Empty;
        public InputAction PromptAction => Root != null ? Root.PromptAction : interactAction;
        public InputAction PartnerPromptAction => Root != null ? Root.PartnerPromptAction : null;
        public InputAction PromptDirectionalAction => Root != null ? Root.PromptDirectionalAction : null;

        // 兼容既有诊断与只读显示端；焦点与键位全部来自唯一的根。
        public readonly struct Focus
        {
            public readonly object Target;
            public readonly Vector3 WorldAnchor;
            public readonly string Text;
            internal Focus(InteractionCandidate focus) { Target = focus.Target; WorldAnchor = focus.WorldAnchor; Text = focus.Text; }
        }
        public bool TryGetFocus(out Focus value)
        {
            value = default;
            if (Root == null || !Root.TryGetFocus(out var selected)) return false;
            value = new Focus(selected);
            return true;
        }
        public bool TryGetPartnerFocus(out Focus value)
        {
            value = default;
            if (Root == null || !Root.TryGetPartnerFocus(out var selected)) return false;
            value = new Focus(selected);
            return true;
        }

        InputAction ISceneInteractionHost.LegacyAction => interactAction;
        bool ISceneInteractionHost.Ready => isActiveAndEnabled && session != null && session.Ready && view != null &&
            session.gameObject.scene == gameObject.scene && view.gameObject.scene == gameObject.scene;
        bool ISceneInteractionHost.Transitioning => SideViewTransitionRuntime.Instance != null && SideViewTransitionRuntime.Instance.Busy;
        bool ISceneInteractionHost.WindowOpen => commerceUi != null && commerceUi.IsOpen ||
            crafting != null && crafting.userInterface != null && crafting.userInterface.IsOpen;
        bool ISceneInteractionHost.BlocksWorld => view.IsOpen || view.HasCommerceCapture;

        public void BindCommerce(CommerceService service, CommerceUIRoot window)
        {
            commerce = service;
            commerceUi = window;
        }

        public InteractionRoot EnsureRoot()
        {
            if (Root == null) Root = GetComponent<InteractionRoot>();
            if (Root == null) Root = gameObject.AddComponent<InteractionRoot>();
            Root.Bind(this);
            return Root;
        }

        private void OnEnable()
        {
            interactAction.Enable();
            EnsureRoot().enabled = true;
            if (campfire != null) campfire.SetContextOwner(this);
            if (sliceTargets == null) return;
            for (int i = 0; i < sliceTargets.Length; i++)
                if (sliceTargets[i] != null && sliceTargets[i].gameObject.scene == gameObject.scene)
                    sliceTargets[i].SetLegacyOrder(this, i);
        }

        void ISceneInteractionHost.SetWindowBinding(InputAction action)
        {
            if (commerceUi != null) commerceUi.SetInteractionBinding(action);
        }
        void ISceneInteractionHost.ConfirmWindow()
        {
            if (commerceUi != null && commerceUi.IsOpen) commerceUi.TryConfirmInteraction();
            else if (crafting != null && crafting.userInterface != null && crafting.userInterface.IsOpen)
                crafting.userInterface.TryConfirmInteraction();
        }
        bool ISceneInteractionHost.TryGetPartner(out InteractionCandidate candidate)
        {
            candidate = default;
            if (commerce == null || !commerce.TryGetPartnerInteraction(out var other) || other.gameObject.scene != gameObject.scene)
                return false;
            var at = other.transform.position;
            candidate = new InteractionCandidate(other, other.ActorId, "partner", "伙伴交互", at, at, InteractionPriority.Merchant,
                context => commerce.TryGetPartnerInteraction(out var target) && target == other && commerce.TryOpenPartnerRole()
                    ? InteractionResult.Success() : InteractionResult.Reject("伙伴当前不可交互"), true);
            return true;
        }
        public void Collect(InteractionContext context, InteractionCandidates candidates)
        {
            LegacySceneActions.OfferInventory(session, view, context, candidates);
            LegacySceneActions.OfferCrafting(crafting, context, candidates);
            LegacySceneActions.OfferCommerce(commerce, context, candidates);
            LegacySceneActions.OfferCampfire(campfire, healing, context, candidates);
        }
        void ISceneInteractionHost.Feedback(string message) => view.Feedback(message);
        private void OnDisable()
        {
            if (Root != null) Root.enabled = false;
            if (campfire != null) campfire.SetContextOwner(null);
            if (sliceTargets != null)
                foreach (var target in sliceTargets) if (target != null) target.ReleaseLegacyOrder(this);
            interactAction.Disable();
        }
        private void OnDestroy() => interactAction.Dispose();
    }
}
