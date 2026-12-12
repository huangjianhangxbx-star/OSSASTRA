// 当前地图唯一的普通交互输入、焦点与提交端口。领域对象和界面由场景装配送入。
using System.Linq;
using Ossastra.Characters;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Ossastra.Interaction
{
    public interface ISceneInteractionHost : ISceneInteractionProvider
    {
        CharacterControlCoordinator Coordinator { get; }
        InputAction LegacyAction { get; }
        bool Ready { get; }
        bool Transitioning { get; }
        bool WindowOpen { get; }
        bool BlocksWorld { get; }
        void SetWindowBinding(InputAction action);
        void ConfirmWindow();
        bool TryGetPartner(out InteractionCandidate candidate);
        void Feedback(string message);
    }

    // 控制切换 (-200) 已完成；先路由窗口确认，再由角色 (-100) 清除受捕获的攻击边沿。
    [DefaultExecutionOrder(-110)]
    [AddComponentMenu("OSSASTRA/场景交互/交互根")]
    [DisallowMultipleComponent]
    public sealed class InteractionRoot : MonoBehaviour
    {
        private readonly DeviceActionSampler sampler = new DeviceActionSampler();
        private readonly InteractionCandidates candidates = new InteractionCandidates();
        private ISceneInteractionHost host;
        private ISceneInteractionWindow reading;
        private InteractionCandidate current, partner;
        private InteractionContext lastContext;
        private CharacterInputHandler focusInput;
        private bool focused = true, needsInputDrain = true;
        private int ignoreThroughFrame = -1;
        private float messageUntil;
        private string lastMessage;
        public string FeedbackMessage => ActiveMap && !host.WindowOpen && !ReadingOpen && !host.BlocksWorld &&
            Time.unscaledTime < messageUntil ? lastMessage : null;

        public CharacterControlCoordinator Coordinator => host?.Coordinator;
        public static InteractionRoot ForScene(Scene scene) => SceneInteractionRegistry.Owner(scene);
        public InputAction PromptAction => focusInput != null && focusInput.UsesPostureInputRouting ?
            focusInput.inputLayout.interact : host?.LegacyAction;
        public InputAction PartnerPromptAction => focusInput != null ? focusInput.inputLayout?.partnerInteract : null;
        public InputAction PromptDirectionalAction => focusInput != null && focusInput.UsesPostureInputRouting ? focusInput.movementAction : null;
        public bool TryGetFocus(out InteractionCandidate focus) { focus = current; return CanPresent && focus.Valid; }
        public bool TryGetPartnerFocus(out InteractionCandidate focus) { focus = partner; return CanPresent && focus.Valid; }

        internal void Bind(ISceneInteractionHost binding) => host = binding;
        public void SetReadingWindow(ISceneInteractionWindow window)
        {
            reading = window;
            Suppress();
        }
        public void ClearReadingWindow(ISceneInteractionWindow window)
        {
            if (!ReferenceEquals(reading, window)) return;
            reading = null;
            Suppress();
        }

        private bool ActiveMap => focused && host != null && host.Ready && !host.Transitioning &&
            gameObject.scene == SceneManager.GetActiveScene() && ForScene(gameObject.scene) == this;
        private bool ReadingOpen => reading != null && (!(reading is Behaviour b) || b != null && b.isActiveAndEnabled) && reading.IsOpen;
        private bool CanPresent => ActiveMap && lastContext.StillCurrent && focusInput != null &&
            !host.WindowOpen && !ReadingOpen && WorldAvailable(lastContext, focusInput);

        private bool WorldAvailable(InteractionContext context, CharacterInputHandler input)
        {
            var actor = context.Actor;
            return !host.BlocksWorld && input.HasPlayerInput && !input.InventoryCaptured && context.Coordinator.IsIntentSamplingAllowed &&
                actor.CanSimulateIntent && actor.IsWorldPresent && !context.Coordinator.IsWorldInputCaptured &&
                Time.timeScale > 0 && !(input.UsesPostureInputRouting && actor.StateArbitrator.Movement.TraversalBlocksAttack) &&
                EventSystem.current?.currentSelectedGameObject?.GetComponent<InputField>()?.isFocused != true;
        }

        private void OnEnable()
        {
            SceneInteractionRegistry.Attach(this);
            Suppress();
        }

        private void Update()
        {
            var previous = current;
            var previousContext = lastContext;
            current = partner = default;
            focusInput = null;
            if (!ActiveMap || Coordinator == null || !Coordinator.IsIntentSamplingAllowed)
            {
                Suppress();
                return;
            }

            var context = new InteractionContext(Coordinator, gameObject.scene);
            lastContext = context;
            if (!context.StillCurrent || !context.Actor.TryGetComponent(out CharacterInputHandler input))
            {
                Suppress();
                return;
            }
            // 换人、开关窗口或输入焦点改变时不继承前一代际的按下。
            bool changed = previousContext.Coordinator != null && (context.Revision != previousContext.Revision ||
                context.Actor != previousContext.Actor);
            if (changed) sampler.Suppress();
            bool commerceOrCrafting = host.WindowOpen;
            bool readingOpen = ReadingOpen;
            bool modal = commerceOrCrafting || readingOpen;
            var binding = input.UsesPostureInputRouting ? input.inputLayout.interact : host.LegacyAction;
            host.SetWindowBinding(binding);
            bool pressed, partnerPressed = false;
            if (input.UsesPostureInputRouting)
            {
                partnerPressed = input.TryConsumePostureInput(PostureInputCommand.PartnerInteract);
                pressed = input.TryConsumePostureInput(PostureInputCommand.Interact, modal, readingOpen && !commerceOrCrafting);
            }
            else
            {
                var actions = new[] { binding }.AsEnumerable();
                if (input.inputLayout != null) actions = actions.Concat(input.inputLayout.ConfiguredActions());
                sampler.Synchronize(actions, null, null);
                pressed = false;
                foreach (var device in sampler.Devices)
                    if (!device.ConsumedByComposite(binding)) pressed |= device.ConsumePress(binding, device.Button(binding));
            }

            // 非活动地图/禁用期间可能已累积设备边沿。首个合法采样帧只清掉旧输入。
            bool accept = !needsInputDrain && Time.frameCount > ignoreThroughFrame && !changed;
            needsInputDrain = false;
            if (modal)
            {
                if (accept && pressed)
                {
                    if (commerceOrCrafting) host.ConfirmWindow();
                    else reading.ConfirmInteraction();
                }
                return;
            }
            if (!WorldAvailable(context, input))
            {
                sampler.Suppress();
                return;
            }
            focusInput = input;
            if (input.UsesPostureInputRouting && input.inputLayout.partnerInteract?.bindings.Count > 0 &&
                host.TryGetPartner(out partner) && accept && partnerPressed)
            {
                Commit(partner, context);
                return;
            }

            candidates.Begin(context.Actor.transform.position);
            host.Collect(context, candidates);
            SceneInteractionRegistry.Collect(context, candidates);
            current = candidates.Best;
            if (!accept || !pressed) return;
            if (previous.Target != null && !current.SameOption(previous))
            {
                Feedback("交互目标已改变，请重新交互");
                return;
            }
            if (current.Valid) Commit(current, context);
        }

        private void Commit(InteractionCandidate candidate, InteractionContext context)
        {
            if (!CanPresent) return;
            var result = candidate.Submit(context);
            if (!string.IsNullOrEmpty(result.Message)) Feedback(result.Message);
            // 业务可能立刻耗尽来源或打开窗口；同帧渲染不能继续使用旧焦点。
            if (result.Ok) current = partner = default;
        }

        internal void Feedback(string message)
        {
            host.Feedback(message);
            lastMessage = message;
            messageUntil = Time.unscaledTime + 2f;
        }

        private void Suppress()
        {
            current = partner = default;
            focusInput = null;
            ignoreThroughFrame = Time.frameCount;
            needsInputDrain = true;
            sampler.Suppress();
        }
        private void OnApplicationFocus(bool value) { focused = value; Suppress(); }
        private void OnDisable()
        {
            SceneInteractionRegistry.Detach(this);
            reading = null;
            lastMessage = null;
            Suppress();
            sampler.Dispose();
        }
    }
}
