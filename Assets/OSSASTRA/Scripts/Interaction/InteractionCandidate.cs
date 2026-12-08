// 场景中的一次可执行操作。资格由提供者和原业务验证，核心只比较、锁定选项身份。
using System;
using Ossastra.Characters;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.Interaction
{
    public readonly struct InteractionContext
    {
        public readonly CharacterControlCoordinator Coordinator;
        public readonly Ossastra.Characters.CharacterRoot Actor;
        public readonly Scene Scene;
        public readonly int Revision;
        public string ActorId => Actor != null ? Actor.ActorId : null;

        internal InteractionContext(CharacterControlCoordinator coordinator, Scene scene)
        {
            Coordinator = coordinator;
            Actor = coordinator.Current;
            Scene = scene;
            Revision = coordinator.ControlRevision;
        }

        internal bool StillCurrent => Coordinator != null && Actor != null && Actor == Coordinator.Current &&
            Coordinator.ControlRevision == Revision && Actor.gameObject.scene == Scene && Scene.isLoaded;
    }

    public enum InteractionPriority { LoosePickup, FixedPickup, Station, Merchant, Container, Campfire, Mechanism, Inspect }

    public readonly struct InteractionResult
    {
        public readonly bool Ok;
        public readonly string Message;
        private InteractionResult(bool ok, string message) { Ok = ok; Message = message; }
        public static InteractionResult Success(string message = null) => new InteractionResult(true, message);
        public static InteractionResult Reject(string reason) => new InteractionResult(false, reason);
    }

    public readonly struct InteractionCandidate
    {
        public readonly object Target;
        public readonly string StableId, VerbId, Text;
        public readonly Vector3 ContactWorld, WorldAnchor;
        public readonly InteractionPriority Priority;
        public readonly bool UseLegacyPromptHeight;
        internal readonly int TieOrder;
        private readonly Func<InteractionContext, InteractionResult> execute;

        public InteractionCandidate(object target, string stableId, string verbId, string text, Vector3 contactWorld,
            Vector3 promptWorld, InteractionPriority priority, Func<InteractionContext, InteractionResult> execute,
            bool useLegacyPromptHeight = false, int tieOrder = int.MaxValue)
        {
            Target = target; StableId = stableId; VerbId = verbId; Text = text;
            ContactWorld = contactWorld; WorldAnchor = promptWorld; Priority = priority;
            this.execute = execute;
            UseLegacyPromptHeight = useLegacyPromptHeight;
            TieOrder = tieOrder;
        }

        public bool Valid => Target != null && (!(Target is Behaviour component) || component != null && component.isActiveAndEnabled)
            && !string.IsNullOrEmpty(StableId) && !string.IsNullOrEmpty(VerbId) && !string.IsNullOrEmpty(Text) && execute != null;

        // 使用同一实例与同一操作，避免旧焦点在销毁/移出范围后悄悄改投新实例。
        public bool SameOption(InteractionCandidate other) => Equals(Target, other.Target) &&
            StableId == other.StableId && VerbId == other.VerbId;
        internal InteractionResult Submit(InteractionContext context) =>
            Valid && context.StillCurrent ? execute(context) : InteractionResult.Reject("交互对象或控制者已失效");
    }

    public sealed class InteractionCandidates
    {
        private Vector3 origin;
        private int bestBand;
        private float bestDistance;
        public InteractionCandidate Best { get; private set; }

        public void Begin(Vector3 actorPosition)
        {
            origin = actorPosition;
            Best = default;
            bestBand = int.MaxValue;
            bestDistance = float.PositiveInfinity;
        }

        public void Offer(InteractionCandidate option)
        {
            if (!option.Valid) return;
            int band = option.Priority == InteractionPriority.LoosePickup ? 0 :
                option.Priority == InteractionPriority.FixedPickup ? 1 : 2;
            float distance = (option.ContactWorld - origin).sqrMagnitude;
            if (float.IsNaN(distance) || float.IsInfinity(distance) || band > bestBand) return;
            if (band == bestBand && (distance > bestDistance ||
                distance == bestDistance && CompareTies(option, Best) >= 0)) return;
            Best = option;
            bestBand = band;
            bestDistance = distance;
        }

        private static int CompareTies(InteractionCandidate a, InteractionCandidate b)
        {
            int priority = a.Priority.CompareTo(b.Priority);
            if (priority != 0) return priority;
            int order = a.TieOrder.CompareTo(b.TieOrder);
            if (order != 0) return order;
            int target = string.CompareOrdinal(a.StableId, b.StableId);
            return target != 0 ? target : string.CompareOrdinal(a.VerbId, b.VerbId);
        }
    }

    public interface ISceneInteractionProvider
    {
        void Collect(InteractionContext context, InteractionCandidates candidates);
    }

    public interface ISceneInteractionWindow
    {
        bool IsOpen { get; }
        void ConfirmInteraction();
    }
}
