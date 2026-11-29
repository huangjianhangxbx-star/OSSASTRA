/*
 * 脚本：CharacterControlCoordinator
 * 功能：保存同组角色唯一的玩家实控对象，并读取Inspector切换输入。
 * 边界：不接管各角色动作时钟、HP或AI；不使用全局单例。
 * 协作：在Root之前读取手动切换，通过可选连携组件准备专项交接；订阅本体死亡立即交接，玩家/伙伴只读同一许可/代际，不复制Current。
 */
using System;
using System.Collections.Generic;
using Ossastra.CharacterCore;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ossastra.Characters
{
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class CharacterControlCoordinator : MonoBehaviour, ICharacterPlayerControlSource, ICharacterControlSession, IPlayerInputSourceSession
    {
        [SerializeField] private CharacterRoot[] characters = Array.Empty<CharacterRoot>();
        [SerializeField, Min(0)] private int initialIndex;
        [Header("切换实控角色 / 可在Inspector修改")]
        public InputAction switchAction = new InputAction("SwitchCharacter", InputActionType.Button);
        private readonly HashSet<object> inputCaptures=new HashSet<object>();
        private readonly HashSet<object> inventoryCaptures=new HashSet<object>();
        public void SetInventoryCapture(object owner, bool captured)
            => SetInventoryCapture(owner, captured, preserveAcceptedMotion: false);

        /// <summary>Owner capture can block switching while an already accepted motion keeps its control generation.</summary>
        public void SetInventoryCapture(object owner, bool captured, bool preserveAcceptedMotion)
        {
            if (owner == null) return;
            var changed = captured ? inventoryCaptures.Add(owner) : inventoryCaptures.Remove(owner);
            if (!changed) return;
            if (!preserveAcceptedMotion) ControlRevision++;
            switchLink?.Interrupt();
            switchIntent.SuppressUntilRelease();
        }
        private readonly AttackIntent switchIntent = new AttackIntent();
        private CharacterInputHandler[] inputs;
        private CharacterSwitchLink switchLink;
        internal bool CanManuallySwitch => configured && isActiveAndEnabled && focused && !applicationPaused &&
            inputCaptures.Count == 0 && inventoryCaptures.Count == 0;
        public bool IsWorldInputCaptured => inputCaptures.Count > 0;
        public bool SwitchLinkReady => switchLink != null && switchLink.CanShowReady();
        internal bool BlocksSwitchLinkCompanion(CharacterRoot actor)
            => switchLink != null && switchLink.BlocksCompanion(actor);
        private bool configured, bindingsOwned, focused = true, applicationPaused;
        private int handoverFrame = -1;
        public CharacterRoot Current { get; private set; }
        public IReadOnlyList<CharacterRoot> Characters => Array.AsReadOnly(characters);
        public string Status { get; private set; } = "未初始化";
        public int ControlRevision { get; private set; }
        /// <summary>只跟踪实控角色身份的变更，独立于窗口输入捕获。</summary>
        public int ControlSelectionRevision { get; private set; }
        // 玩家会话共用；切换角色/设备不复制来源记忆，也不因来源变化递增控制代际。
        public PlayerInputSourceState InputSources { get; } = new PlayerInputSourceState();
        public bool IsIntentSamplingAllowed => configured && isActiveAndEnabled && focused && !applicationPaused &&
            Current != null && Current.IsAlive && Current.isActiveAndEnabled && Current.DataBus != null && Time.frameCount > handoverFrame;

        /// <summary>UI临时捕获物理输入，不暂停世界或换Current；同一owner只能持有一份。</summary>
        public void SetInputCapture(object owner,bool captured)
        {
            if(owner==null)return;var changed=captured?inputCaptures.Add(owner):inputCaptures.Remove(owner);if(!changed)return;
            ControlRevision++;switchIntent.SuppressUntilRelease();switchLink?.Interrupt();
            if(bindingsOwned)foreach(var input in inputs)if(input!=null)input.ResetPlayerInput(true);
        }
        private void Awake()
        {
            switchLink = GetComponent<CharacterSwitchLink>();
            if (characters == null) characters = Array.Empty<CharacterRoot>();
            inputs = new CharacterInputHandler[characters.Length];
            var identities = new HashSet<string>(StringComparer.Ordinal);
            var sources = new HashSet<CharacterInputHandler>();
            var valid = characters.Length >= 2 && initialIndex < characters.Length && initialIndex >= 0 &&
                switchAction != null && switchAction.bindings.Count > 0;
            // 先完整校验，再绑定；合法成员在配置错误时也归本协调者关闭，不能退回双控。
            for (var i = 0; i < characters.Length; i++)
            {
                var character = characters[i];
                if (character == null) { valid = false; continue; }
                inputs[i] = character.GetComponent<CharacterInputHandler>();
                if (inputs[i] == null || !sources.Add(inputs[i]) ||
                    string.IsNullOrWhiteSpace(character.ActorId) || !identities.Add(character.ActorId)) valid = false;
            }
            foreach (var input in inputs)
                if (input != null && !input.CanBindPlayerControl(this))
                { Status = "输入已归另一协调者；拒绝抢占"; enabled = false; return; }
            foreach (var input in inputs) if (input != null) input.BindPlayerControl(this);
            bindingsOwned = true;
            foreach (var character in characters) if (character!=null) character.Died+=OnCharacterDied;
            configured = valid;
            if (!valid) { Status = "角色／身份／输入配置无效，输入关闭"; enabled = false; }
        }

        private void OnEnable()
        {
            switchIntent.SuppressUntilRelease();
            if (!configured) return;
            switchAction.Enable();
            if (characters[initialIndex]!=null && characters[initialIndex].IsAlive) Select(characters[initialIndex]);
            else SelectSurvivor(false);
        }

        private void Update()
        {
            if (Current != null && !Current.IsAlive) SelectSurvivor(true);
            else if (Current != null && (!Current.isActiveAndEnabled || Current.DataBus == null)) Revoke("当前角色不可用");
            switchLink?.Advance(focused && !applicationPaused ? Time.deltaTime : 0);
            var input = Current != null ? Current.StateInput : null;
            if (input != null && input.UsesPostureInputRouting)
            {
                if (input.TryConsumePostureInput(PostureInputCommand.SwitchCharacter)) SwitchManually();
                return;
            }
            var held = switchAction != null && switchAction.enabled && switchAction.IsPressed();
            if (switchIntent.Observe(held) && focused && !applicationPaused) SwitchManually();
        }

        /// <summary>只有Current对应的输入源可消费玩家输入；切换当帧新源禁止采样。</summary>
        public bool IsPlayerInputAllowed(ICharacterInputSource source) => inputCaptures.Count==0&&IsPlayerControlOwner(source);
        public bool IsPlayerControlOwner(ICharacterInputSource source)
        {
            if (!IsIntentSamplingAllowed) return false;
            for (var i = 0; i < characters.Length; i++)
                if (characters[i] == Current) return ReferenceEquals(inputs[i], source);
            return false;
        }

        /// <summary>场景级切人入口；不会取消、复制或重建任一角色的已接受动作。</summary>
        public bool SwitchNext()
        {
            if (!CanManuallySwitch) return false;
            if (TryGetNext(out var next)) { Select(next); return true; }
            Revoke("没有可控制角色");
            return false;
        }

        private void SwitchManually()
        {
            if (!CanManuallySwitch || !TryGetNext(out var next))
            {
                SwitchNext();
                return;
            }
            if (switchLink == null || !switchLink.TrySwitch(next)) Select(next);
        }

        internal bool TryGetNext(out CharacterRoot next)
        {
            var index = Array.IndexOf(characters, Current);
            for (int step = 1; step <= characters.Length; step++)
            {
                var candidate = characters[(index + step) % characters.Length];
                if (candidate == null || !candidate.IsAlive || !candidate.isActiveAndEnabled || candidate.DataBus == null)
                    continue;
                next = candidate;
                return true;
            }
            next = null;
            return false;
        }

        internal void CommitLinkedSwitch(CharacterRoot outgoing, CharacterRoot incoming)
        {
            if (Current != outgoing || incoming == outgoing)
                throw new InvalidOperationException("Control changed during a prepared switch link.");
            Select(incoming, linkedSwitch: true);
        }

        /// <summary>场景重建后按稳定身份恢复实控，不把焦点状态误当作角色选择。</summary>
        public bool TryRestoreControl(string actorId)
        {
            if (!configured || !isActiveAndEnabled || string.IsNullOrWhiteSpace(actorId)) return false;
            foreach (var candidate in characters)
            {
                if (candidate == null || candidate.ActorId != actorId || !candidate.IsAlive ||
                    !candidate.isActiveAndEnabled || candidate.DataBus == null) continue;
                if (Current != candidate) Select(candidate);
                return true;
            }
            return false;
        }

        private void Select(CharacterRoot next, bool requireMovementRelease=false, bool linkedSwitch=false)
        {
            // 先撤回旧权威并清所有快照，再授予新身份。整帧禁入避免外部晚调用导致同帧双控。
            var previous = Current;
            previous?.ResetHitStopControl();
            if (next != previous) next?.ResetHitStopControl();
            Current = null;
            ControlRevision++;
            if (next != previous) ControlSelectionRevision++;
            foreach (var input in inputs) if (input != null) input.ResetPlayerInput(requireMovementRelease);
            handoverFrame = Time.frameCount;
            Current = next;
            if (next != null) next.StateArbitrator?.Movement?.CancelSwitchRetreat();
            if (!linkedSwitch) switchLink?.Interrupt();
            Status = next == null ? "无实控" : "玩家输入 → " + next.ActorId;
        }

        private void Revoke(string reason) { Select(null); Status = reason; }

        /// <summary>返场只补空缺的实控；不抢存活者Current。恢复者本体已重武装输入。</summary>
        internal void ReconcileAfterRespawn()
        {
            if(!configured || !isActiveAndEnabled) return;
            if(Current!=null && Current.IsAlive && Current.isActiveAndEnabled) return;
            SelectSurvivor(true);
        }
        private void OnCharacterDied(CharacterRoot character)
        { if (bindingsOwned && configured && character==Current) SelectSurvivor(true); }

        private void SelectSurvivor(bool deathTransfer)
        {
            if (!configured || !isActiveAndEnabled) return;
            var index=Array.IndexOf(characters,Current);
            for (var step=1;step<=characters.Length;step++)
            {
                var candidate=characters[(index+step)%characters.Length];
                if (candidate!=null && candidate.IsAlive && candidate.isActiveAndEnabled && candidate.DataBus!=null)
                { Select(candidate,deathTransfer); return; }
            }
            Select(null,deathTransfer); Status="无可控制角色";
        }

        /// <summary>显式开发回放：由外部先恢复同一组实体，随后重新选合法存活者；无自动返场。</summary>
        public void RestoreControlForDevelopment()
        {
            if (!configured || !isActiveAndEnabled) return;
            foreach (var candidate in characters)
                if (candidate!=null && candidate.IsAlive && candidate.isActiveAndEnabled && candidate.DataBus!=null)
                { Select(candidate,true); return; }
            Select(null,true); Status="无可控制角色";
        }
        private void OnDisable()
        {
            if (switchAction != null) switchAction.Disable();
            switchIntent.SuppressUntilRelease();
            // 未取得绑定所有权的失败实例不能清理其它协调者的快照或重武装状态。
            if (bindingsOwned)
            {
                if (configured) Revoke("协调者禁用，输入关闭");
                else foreach (var input in inputs) if (input != null) input.ResetPlayerInput();
            }
        }
        private void OnApplicationFocus(bool value)
        {
            focused = value;
            switchLink?.Interrupt();
            ControlRevision++;
            switchIntent.SuppressUntilRelease();
            if (bindingsOwned) foreach (var input in inputs) if (input != null) input.ResetPlayerInput(true);
        }
        private void OnApplicationPause(bool value)
        {
            applicationPaused = value;
            switchLink?.Interrupt();
            ControlRevision++;
            switchIntent.SuppressUntilRelease();
            if (bindingsOwned) foreach (var input in inputs) if (input != null) input.ResetPlayerInput(true);
        }
        // 输入仍保留“曾受管理”的关系；本对象销毁后查询失败关闭，不能突然恢复多个玩家源。
        private void OnDestroy()
        {
            if (bindingsOwned) foreach (var character in characters) if (character!=null) character.Died-=OnCharacterDied;
            if (switchAction != null) switchAction.Dispose();
        }
    }
}
