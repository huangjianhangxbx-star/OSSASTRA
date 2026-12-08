using Ossastra.Characters;
using SliceActor = Ossastra.Characters.CharacterRoot;
using Ossastra.Combat;
using Ossastra.Interaction;
using UnityEngine;

namespace Ossastra.SideView.Slice
{
    public abstract class SVSliceWorldInteractable : MonoBehaviour, ISceneInteractionProvider
    {
        [SerializeField, Min(.1f)] private float interactionRange = 2.7f;
        [SerializeField, InspectorName("机关身份"), Tooltip("用于同距排序。留空时采用本场景的层级序号。")]
        private string interactionId;
        private string optionId;
        private MonoBehaviour orderOwner;
        private int legacyOrder = int.MaxValue;
        public abstract string Prompt { get; }

        protected virtual void OnEnable()
        {
            // 只用于当前场的非持久化选项。复制的预制体也依场景层级得到确定的次序。
            string hierarchy = "";
            for (var node = transform; node != null; node = node.parent)
                hierarchy = "/" + node.GetSiblingIndex().ToString("D8") + hierarchy;
            optionId = (string.IsNullOrEmpty(interactionId) ? GetType().Name : interactionId) + hierarchy;
            SceneInteractionRegistry.Register(this);
        }

        protected virtual void OnDisable() => SceneInteractionRegistry.Unregister(this);

        internal void SetLegacyOrder(MonoBehaviour owner, int index)
        {
            if (orderOwner == owner) legacyOrder = System.Math.Min(legacyOrder, index);
            else { orderOwner = owner; legacyOrder = index; }
        }

        internal void ReleaseLegacyOrder(MonoBehaviour owner)
        {
            if (orderOwner != owner) return;
            orderOwner = null;
            legacyOrder = int.MaxValue;
        }

        public void Collect(InteractionContext context, InteractionCandidates candidates)
        {
            if (gameObject.scene != context.Scene || !IsAccessible(context.Actor)) return;
            var at = transform.position;
            candidates.Offer(new InteractionCandidate(this, optionId, "use", Prompt, at, at,
                InteractionPriority.Mechanism, Execute, true, legacyOrder));
        }

        private InteractionResult Execute(InteractionContext context)
        {
            if (!IsAccessible(context.Actor)) return InteractionResult.Reject("机关当前不可使用");
            Use(context.Actor);
            return InteractionResult.Success();
        }

        public bool IsAccessible(SliceActor actor)
        {
            return isActiveAndEnabled && actor != null && actor.TryGetComponent<CombatVitals>(out var vitals) && vitals.IsAlive &&
                (actor.transform.position - transform.position).sqrMagnitude <= interactionRange * interactionRange &&
                actor.TryGetComponent<CharacterMovement>(out var mover) && mover.Grounded && CanUse(actor);
        }

        protected virtual bool CanUse(SliceActor actor) => true;
        public abstract void Use(SliceActor actor);
    }
}
