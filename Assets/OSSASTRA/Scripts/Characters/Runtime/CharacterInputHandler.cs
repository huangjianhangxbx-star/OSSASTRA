/*
 * 脚本：CharacterInputHandler
 * 功能：从 Inspector 的 InputAction 采样单角色输入快照，同一实体主手手势只交付一个按下边沿。
 * 边界：只采输入；不接受动作、不驱动物理或写HP；每实例管理Action生命周期。
 * 协作：选择器经接口读取；来源记忆归玩家会话，真实手势代际与背包访问代际分开。
 */
using UnityEngine.EventSystems;
using UnityEngine.Serialization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ossastra.Characters
{
    /// <summary>A new main-hand gesture with down input from its own input context.</summary>
    public readonly struct CharacterDiveInput
    {
        public bool Requested => GestureId != 0;
        public readonly bool HasDirection, FromPointer;
        public readonly Vector2 Direction, Pointer;
        public readonly int DeviceId, Generation;
        public readonly long GestureId;

        internal CharacterDiveInput(CharacterInputButton gesture, int generation, Vector2 direction,
            bool fromPointer, Vector2 pointer, bool hasDirection)
        {
            DeviceId = gesture.DeviceId;
            GestureId = gesture.GestureId;
            Generation = generation;
            Direction = direction;
            FromPointer = fromPointer;
            Pointer = pointer;
            HasDirection = hasDirection;
        }
    }

    public struct CharacterInputFrame
    {
        public Vector2 move, pointer, aimDirection;
        public PlayerInputSource moveSource, aimSource;
        public bool walkRequested, sprintHeld;
        public CharacterInputButton grappleButton;
        public Vector2 grappleAim;
        public bool grapplePointer;
        public bool weaponModePressed,attackHeld, dodgePressed, offhandHeld, offhandPressed, hasPointer, hasDirectionalAim, attackPointerBlocked;
        public int debugCommand;
        public bool skillOnePressed,skillTwoPressed,skillThreePressed,skillOneHeld,skillTwoHeld,skillThreeHeld;
        public bool hasAttackEdges,attackPressed,attackReleased,attackRequestsBlocked;
        public CharacterDiveInput diveInput;
        public CharacterInputButton[] offhandButtons,skillOneButtons,skillTwoButtons,skillThreeButtons;
        public bool jumpInputAvailable, jumpRequestsBlocked;
        public int jumpInputGeneration;
        public CharacterInputButton[] jumpButtons;
    }

    // Each character owns its serialized actions. Input does not accept attacks or write gameplay state.
    [DisallowMultipleComponent]
    public sealed class CharacterInputHandler : MonoBehaviour, ICharacterInputSource, ICharacterInputAvailability
    {
        [Header("移动 / VELGITA movementAction")]
        public InputAction movementAction = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
        [Header("鼠标位置 / VELGITA mouseAction")]
        public InputAction mouseAction = new InputAction("Pointer", InputActionType.Value, expectedControlType: "Vector2");
        [Header("手柄瞄准方向 / VELGITA gamePad_MouseAction")]
        public InputAction gamepadAimAction = new InputAction("GamepadAim", InputActionType.Value, expectedControlType: "Vector2");
        [Header("当前普攻 / VELGITA HoundWeaponAttack_Action")]
        [FormerlySerializedAs("attackAction")] public InputAction rightHandAction = new InputAction("RightHandAction", InputActionType.Button);
        public InputAction attackAction { get=>rightHandAction; set=>rightHandAction=value; }
        [Header("可选本体闪避 / 只在新验证场绑定")]
        public InputAction dodgeAction = new InputAction("Dodge", InputActionType.Button);
        [Header("普通跳跃 / 由共享输入配置绑定")]
        public InputAction jumpAction = new InputAction("Jump", InputActionType.Button);
        [Header("副手操作输入；具体按下/持续/长按行为由当前副手装备SO绑定决定，例如盾防、盾击、射击或投掷。")]
        [FormerlySerializedAs("offhandAction")] public InputAction leftHandAction = new InputAction("LeftHandAction", InputActionType.Button);
        public InputAction offhandAction { get=>leftHandAction; set=>leftHandAction=value; }
        public PlayerInputLayoutSO inputLayout;
        public InputAction weaponModeAction=new InputAction("WeaponMode",InputActionType.Button);
        private CharacterMovement motor;
        private void Awake()
        {
            motor = GetComponent<CharacterMovement>();
            if (inputLayout != null) inputLayout.Apply(this);
        }
        public InputAction skillOneAction = new InputAction("SkillOne",InputActionType.Button);
        public InputAction skillTwoAction = new InputAction("SkillTwo",InputActionType.Button);
        public InputAction skillThreeAction = new InputAction("SkillThree",InputActionType.Button);
        [Header("开发检查入口")]
        public InputAction debugValidAction = new InputAction("DebugValid", InputActionType.Button);
        public InputAction debugBlockedAction = new InputAction("DebugBlocked", InputActionType.Button);
        public InputAction debugResetAction = new InputAction("DebugReset", InputActionType.Button);
        public InputAction debugInspectAction = new InputAction("DebugInspect", InputActionType.Button);

        private readonly Dictionary<object, Rect> pointerRegions = new Dictionary<object, Rect>();
        private readonly Dictionary<object,bool> inventoryCaptures=new Dictionary<object,bool>();
        public bool InventoryCaptured=>inventoryCaptures.Count>0;
        internal bool BlocksSwitchLinkCompanion(CharacterRoot actor)
            => playerControl is CharacterControlCoordinator coordinator && coordinator.BlocksSwitchLinkCompanion(actor);
        /// <summary>开包只捕获战斗；数值输入再捕获移动，不撤销Current或暂停已接受动作。</summary>
        public void SetInventoryCapture(object owner,bool captured,bool captureMovement=false)
        {
            if(owner==null)return;
            var priorMovement=inventoryCaptures.Values.Any(value=>value);
            if(captured)inventoryCaptures[owner]=captureMovement;else inventoryCaptures.Remove(owner);
            if(priorMovement!=inventoryCaptures.Values.Any(value=>value))ResetPlayerInput(true, preserveJump: true);
        }
        private ICharacterPlayerControlSource playerControl;
        private bool managedPlayerInput;
        private DeviceActionSampler sampler;
        private int lastSamplerFrame = -1;
        private readonly PlayerInputSourceState localSources = new PlayerInputSourceState();
        [Header("混合输入 / 已处理Action轴后的意图门槛，不再次执行deadzone")]
        [SerializeField, Range(.01f, 1)] private float intentThreshold = .15f;
        [SerializeField, Range(.01f, 1)] private float directionChangeThreshold = .25f;
        public PlayerInputSourceState InputSources => (playerControl as IPlayerInputSourceSession)?.InputSources ?? localSources;
        // 手势只在真实重置时换代。背包访问revision不等于松键/换控，不能借此终止既有长按。
        public int GestureGeneration { get; private set; }
        public int JumpGestureGeneration { get; private set; }
        private bool movementArmed=true;
        public bool UsesPostureInputRouting => inputLayout != null && inputLayout.postureInputRouting;

        // 控制身份与设备采样许可分开：UI捕获不能暂停本体已接受副手/CD。
        public bool HasPlayerControl => !managedPlayerInput || (ControlSourceAlive && playerControl.IsPlayerControlOwner(this));
        public bool HasPlayerInput => !managedPlayerInput || (ControlSourceAlive && playerControl.IsPlayerInputAllowed(this));
        private bool ControlSourceAlive => playerControl != null &&
            (!(playerControl is Object unityObject) || unityObject != null);

        public bool CanBindPlayerControl(ICharacterPlayerControlSource source)
            => source != null && (!managedPlayerInput || !ControlSourceAlive || ReferenceEquals(playerControl, source));

        /// <summary>绑定唯一场景权威；拒绝另一存活协调者抢占同一输入。</summary>
        public bool BindPlayerControl(ICharacterPlayerControlSource source)
        {
            if (!CanBindPlayerControl(source)) return false;
            playerControl = source;
            managedPlayerInput = true;
            ResetPlayerInput();
            return true;
        }

        /// <summary>移交时清掉旧快照；不假装一次松键，必须真正观察释放后才重武装攻击。</summary>
        public void ResetPlayerInput(bool requireMovementRelease=false)
            => ResetPlayerInput(requireMovementRelease, preserveJump: false);

        private void ResetPlayerInput(bool requireMovementRelease, bool preserveJump)
        {
            CurrentFrame = default;
            GestureGeneration++;
            if (!preserveJump) JumpGestureGeneration++;
            // 背包移动捕获可以清掉方向与战斗快照，仍继续观察已接受跳跃的真实松键。
            sampler?.Suppress(preserveJump ? jumpAction : null);
            if (requireMovementRelease) movementArmed = false;
        }
        public void RegisterPointerRegion(object owner, Rect region) { pointerRegions[owner] = region; }
        public void RemovePointerRegion(object owner) { pointerRegions.Remove(owner); }

        internal bool IsPointerBlocked(Vector2 pointer)
        {
            if (EventSystem.current != null)
            {
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = pointer }, hits);
                if (hits.Any(hit => hit.module is UnityEngine.UI.GraphicRaycaster)) return true;
            }
            var guiPoint = new Vector2(pointer.x, Screen.height - pointer.y);
            foreach (var region in pointerRegions.Values) if (region.Contains(guiPoint)) return true;
            return false;
        }

        public CharacterInputFrame CurrentFrame { get; private set; }

        public bool IsConfigured => movementAction != null && movementAction.bindings.Count > 0 &&
            attackAction != null && attackAction.bindings.Count > 0 &&
            ((mouseAction != null && mouseAction.bindings.Count > 0) ||
             (gamepadAimAction != null && gamepadAimAction.bindings.Count > 0));

        private IEnumerable<InputAction> Actions()
        {
            // 同步枚举仅统一启用/禁用/释放清单；不是Unity协程，没有跨帧等待。
            yield return movementAction;
            yield return mouseAction;
            yield return gamepadAimAction;
            yield return attackAction;
            yield return dodgeAction; yield return jumpAction; yield return weaponModeAction;
            yield return offhandAction;
            yield return skillOneAction; yield return skillTwoAction; yield return skillThreeAction;
            yield return debugValidAction;
            yield return debugBlockedAction;
            yield return debugResetAction;
            yield return debugInspectAction;
        }
        private IEnumerable<InputAction> SamplingActions()
            => inputLayout==null?Actions():Actions().Concat(inputLayout.ConfiguredActions().Where(a=>a!=inputLayout.move&&a!=inputLayout.pointer&&a!=inputLayout.aim));

        internal void ReadSwitchButtons(List<CharacterInputButton> destination)
        {
            destination.Clear();
            if (!UsesPostureInputRouting || sampler == null || !HasPlayerInput || InventoryCaptured) return;
            SynchronizeSampler();
            foreach (var device in sampler.Devices)
            {
                var button = device.PosturePad != null
                    ? device.PosturePad.ReadButton(PostureInputCommand.SwitchCharacter, true)
                    : device.Button(inputLayout.switchCharacter);
                if (button.HasIdentity) destination.Add(button);
            }
        }

        public bool TryConsumePostureInput(PostureInputCommand command, bool allowCapturedInteraction = false)
            => TryConsumePostureInput(command, allowCapturedInteraction, false);

        public bool TryConsumePostureInput(PostureInputCommand command, bool allowCapturedInteraction, bool confirmCapturedDirection)
        {
            if (!UsesPostureInputRouting || sampler == null || !HasPlayerInput || !isActiveAndEnabled) return false;
            var action = inputLayout.ActionForPostureCommand(command);
            if (action == null) return false;
            SynchronizeSampler();
            bool pressed = false;
            foreach (var device in sampler.Devices)
            {
                if (device.PosturePad != null && command != PostureInputCommand.PartnerInteract)
                {
                    bool requested = device.PosturePad.ConsumePress(command);
                    // Left-stick Up remains available to uGUI navigation while a modal is open.
                    pressed |= requested && (!allowCapturedInteraction || confirmCapturedDirection && command == PostureInputCommand.Interact);
                }
                else if (command != PostureInputCommand.PartnerInteract || !device.ConsumedByComposite(action))
                    pressed |= device.ConsumePress(action, device.Button(action));
            }
            return pressed && (!InventoryCaptured || (allowCapturedInteraction && command == PostureInputCommand.Interact));
        }

        private void OnEnable()
        {
            foreach (var action in Actions()) if (action != null) action.Enable();
            sampler = new DeviceActionSampler(jumpAction, () => HasPlayerInput && !InventoryCaptured && isActiveAndEnabled,
                movementAction, UsesPostureInputRouting ? inputLayout : null);
            lastSamplerFrame = -1;
            SynchronizeSampler();
            if (UsesPostureInputRouting) InputSystem.onDeviceChange += OnPostureDeviceChanged;
        }
        private void OnDisable()
        {
            InputSystem.onDeviceChange -= OnPostureDeviceChanged;
            ResetPlayerInput(true);
            sampler?.Dispose();
            sampler = null;
            foreach (var action in Actions()) if (action != null) action.Disable();
        }
        private void OnDestroy() { sampler?.Dispose(); foreach (var action in Actions()) if (action != null) action.Dispose(); }

        private void OnPostureDeviceChanged(InputDevice device, InputDeviceChange change)
        {
            if (change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected &&
                change != InputDeviceChange.Disabled) return;
            if (sampler == null || !sampler.Devices.Any(sample => sample.Device == device)) return;
            // An ownership generation ends when the physical source disappears, without inventing a release.
            lastSamplerFrame = -1;
            ResetPlayerInput();
        }

        public CharacterInputFrame Read()
        {
            if (!HasPlayerInput || !isActiveAndEnabled || movementAction == null || !movementAction.enabled || sampler == null)
            { CurrentFrame = default; return CurrentFrame; }
            SynchronizeSampler();
            var candidates = new List<DeviceInputCandidate>();
            bool held = false, dodge = false, offhand = false, offhandPressed = false;
            bool one = false, two = false, three = false, oneHeld = false, twoHeld = false, threeHeld = false, mode = false;
            bool attackPressed=false,attackReleased=false;
            bool sprintHeld = false;
            CharacterInputButton grapple = default;
            bool grapplePointer = false;
            Vector2 grappleAim = default;
            var leftButtons=new List<CharacterInputButton>();var oneButtons=new List<CharacterInputButton>();
            var twoButtons=new List<CharacterInputButton>();var threeButtons=new List<CharacterInputButton>();
            var jumpButtons = new List<CharacterInputButton>();
            int debug = 0;
            DeviceActionSampler.DeviceSample attackDevice = null;
            CharacterInputButton attackGesture = default;
            double attackTime = double.NegativeInfinity;
            bool acceptsNewPress = !InventoryCaptured;
            foreach (var d in sampler.Devices)
            {
                var c = d.SampleAxes(movementAction, gamepadAimAction, intentThreshold, directionChangeThreshold,
                    motor != null && motor.IsSideView);
                if (d.Device is Keyboard && inputLayout?.walkToggle != null &&
                    d.ConsumePress(inputLayout.walkToggle, d.Button(inputLayout.walkToggle)) && !InventoryCaptured)
                    InputSources.ToggleKeyboardWalk();
                if (inputLayout != null && acceptsNewPress)
                {
                    sprintHeld |= d.Held(inputLayout.sprint);
                    var hook = d.Button(inputLayout.grapple);
                    if (hook.Pressed || hook.Held && !grapple.HasIdentity)
                    {
                        grapple = hook;
                        grapplePointer = !(d.Device is Gamepad);
                        grappleAim = d.Vector(gamepadAimAction);
                    }
                }
                var events=EventSystem.current;
                var ui=events?.currentInputModule as UnityEngine.InputSystem.UI.InputSystemUIInputModule;
                var navigation=events!=null&&events.sendNavigationEvents&&events.currentSelectedGameObject!=null&&events.currentSelectedGameObject.activeInHierarchy&&
                    ui?.move?.action!=null&&ui.move.action.enabled&&ui.move.action.controls.Any(control=>d.Action(movementAction).controls.Contains(control));
                d.CaptureNavigation(navigation);
                var pad = d.PosturePad;
                var weaponChord = pad == null && d.Device is Gamepad && d.Held(weaponModeAction);
                var mainButton = pad?.ReadButton(PostureInputCommand.MainHand, acceptsNewPress) ?? d.Button(rightHandAction);
                var leftButton = pad?.ReadButton(PostureInputCommand.Offhand, acceptsNewPress) ?? d.Button(leftHandAction);
                var oneButton = pad?.ReadButton(PostureInputCommand.SkillOne, acceptsNewPress) ?? d.Button(skillOneAction);
                var twoButton = pad?.ReadButton(PostureInputCommand.SkillTwo, acceptsNewPress) ?? d.Button(skillTwoAction);
                var threeButton = pad?.ReadButton(PostureInputCommand.SkillThree, acceptsNewPress) ?? d.Button(skillThreeAction);
                var trace = Ossastra.Combat.CombatTraceProbe.For(this);
                if (trace != null)
                {
                    void Edge(CharacterInputButton button, string label, double at)
                    {
                        if (!button.Pressed && !button.Released) return;
                        trace.InputEdge(label, d.Device.displayName, button.DeviceId, button.Control, button.GestureId,
                            button.Pressed, button.Released, InventoryCaptured, button.Pressed && at > 0 ? at : -1);
                    }
                    Edge(mainButton,"主手",pad?.EventTime(PostureInputCommand.MainHand) ?? d.Time(rightHandAction));
                    Edge(leftButton,"副手",pad?.EventTime(PostureInputCommand.Offhand) ?? d.Time(leftHandAction));
                    Edge(oneButton,"技能一",pad?.EventTime(PostureInputCommand.SkillOne) ?? d.Time(skillOneAction));
                    Edge(twoButton,"技能二",pad?.EventTime(PostureInputCommand.SkillTwo) ?? d.Time(skillTwoAction));
                    Edge(threeButton,"技能三",pad?.EventTime(PostureInputCommand.SkillThree) ?? d.Time(skillThreeAction));
                }
                held |= mainButton.Held && !weaponChord; offhand |= leftButton.Held && !weaponChord;
                attackReleased |= mainButton.Released;
                // 普攻与俯冲沿用同一份已消费边沿。再次读取同一输入更新不会刷新普攻缓存。
                bool mainPressed = (pad != null ? mainButton.Pressed : d.ConsumePress(rightHandAction, mainButton)) && !weaponChord;
                attackPressed |= mainPressed;
                if (mainPressed)
                {
                    double time = pad?.EventTime(PostureInputCommand.MainHand) ?? d.Time(rightHandAction);
                    if (attackDevice == null || time > attackTime ||
                        (time == attackTime && mainButton.GestureId > attackGesture.GestureId))
                    {
                        attackTime = time;
                        attackGesture = mainButton;
                        attackDevice = d;
                    }
                }
                offhandPressed |= !weaponChord && leftButton.Pressed;
                leftButtons.Add(weaponChord ? default : leftButton);
                oneButtons.Add(oneButton); twoButtons.Add(twoButton); threeButtons.Add(threeButton);
                if (pad != null) pad.ConsumeJumps(jumpButtons);
                else d.ConsumeOrderedButton(jumpButtons);
                var evasion = pad?.ReadButton(PostureInputCommand.Dodge, acceptsNewPress).Pressed ??
                    (d.Pressed(dodgeAction) && !d.ConsumedByComposite(dodgeAction));
                dodge |= evasion;
                one |= oneButton.Pressed; two |= twoButton.Pressed; three |= threeButton.Pressed;
                oneHeld |= oneButton.Held; twoHeld |= twoButton.Held; threeHeld |= threeButton.Held;
                mode |= pad?.ReadButton(PostureInputCommand.WeaponMode, acceptsNewPress).Pressed ?? d.Pressed(weaponModeAction);
                if (!weaponChord)
                {
                    if (d.Device is Gamepad || d.Device is Pointer)
                    {
                        RecordBattlePress(c, mainPressed, pad?.EventTime(PostureInputCommand.MainHand) ?? d.Time(rightHandAction));
                        RecordBattlePress(c, leftButton.Pressed, pad?.EventTime(PostureInputCommand.Offhand) ?? d.Time(leftHandAction));
                    }
                    if (d.Device is Gamepad)
                    {
                        RecordBattlePress(c, evasion, pad?.EventTime(PostureInputCommand.Dodge) ?? d.Time(dodgeAction));
                        RecordBattlePress(c, oneButton.Pressed, pad?.EventTime(PostureInputCommand.SkillOne) ?? d.Time(skillOneAction));
                        RecordBattlePress(c, twoButton.Pressed, pad?.EventTime(PostureInputCommand.SkillTwo) ?? d.Time(skillTwoAction));
                        RecordBattlePress(c, threeButton.Pressed, pad?.EventTime(PostureInputCommand.SkillThree) ?? d.Time(skillThreeAction));
                    }
                }
                if (d.Pressed(debugValidAction)) debug = 1; else if (d.Pressed(debugBlockedAction)) debug = 2;
                else if (d.Pressed(debugResetAction)) debug = 3; else if (d.Pressed(debugInspectAction)) debug = 4;
                candidates.Add(c);
            }
            if (!movementArmed)
            {
                // 所有设备真实中立才恢复；另一设备旧保持不能绕过死亡/失焦/模态保护。
                if (candidates.All(c => !c.MoveActive && !c.AimActive)) movementArmed = true;
                foreach (var c in candidates) { c.MoveActive = c.MoveChanged = c.AimActive = c.AimChanged = false; c.Move = c.Aim = Vector2.zero; }
            }
            var captureMovement = inventoryCaptures.Values.Any(value => value);
            InputSources.Resolve(candidates, !captureMovement, !InventoryCaptured);
            var pointerDevice=sampler.Devices.Where(d=>d.Device is Pointer&&d.Action(mouseAction)?.controls.Count>0)
                .OrderByDescending(d=>d.Device.deviceId==InputSources.AimDeviceId)
                .ThenByDescending(d=>d.Time(mouseAction)).FirstOrDefault();
            var frame = new CharacterInputFrame { move = InputSources.Move, aimSource = InputSources.AimSource,
                moveSource = InputSources.MoveDeviceId<0?PlayerInputSource.None:
                    candidates.Any(c => c.DeviceId == InputSources.MoveDeviceId && c.IsGamepad) ? PlayerInputSource.Gamepad : PlayerInputSource.KeyboardMouse,
                sprintHeld = sprintHeld, grappleButton = grapple,
                grapplePointer = grapplePointer, grappleAim = grappleAim,
                attackHeld = held, offhandHeld = offhand, offhandPressed = offhandPressed, dodgePressed = dodge,
                hasAttackEdges=true,attackPressed=attackPressed,attackReleased=attackReleased,
                offhandButtons=leftButtons.ToArray(),skillOneButtons=oneButtons.ToArray(),skillTwoButtons=twoButtons.ToArray(),skillThreeButtons=threeButtons.ToArray(),
                skillOnePressed = one, skillTwoPressed = two, skillThreePressed = three,
                skillOneHeld = oneHeld, skillTwoHeld = twoHeld, skillThreeHeld = threeHeld,
                weaponModePressed = mode, debugCommand = debug,
                jumpInputAvailable = true, jumpInputGeneration = JumpGestureGeneration, jumpRequestsBlocked = InventoryCaptured,
                // 手势序号来自设备事件顺序，每条记录可同时携带同一手势的按下和释放。
                jumpButtons = jumpButtons.Where(button => !InventoryCaptured || !button.Pressed)
                    .OrderBy(button => button.GestureId).ToArray() };
            if (pointerDevice != null)
            {
                frame.pointer = pointerDevice.ReadPointer();
                frame.hasPointer = frame.aimSource == PlayerInputSource.KeyboardMouse && frame.pointer.x >= 0 && frame.pointer.x <= Screen.width &&
                    frame.pointer.y >= 0 && frame.pointer.y <= Screen.height && !IsPointerBlocked(frame.pointer);
            }
            if (grapplePointer && grapple.HasIdentity)
            {
                if (pointerDevice != null && frame.pointer.x >= 0 && frame.pointer.y >= 0 &&
                    frame.pointer.x <= Screen.width && frame.pointer.y <= Screen.height && !IsPointerBlocked(frame.pointer))
                    frame.grappleAim = frame.pointer;
                else frame.grappleButton = default;
            }
            if (attackDevice != null && !InventoryCaptured)
                frame.diveInput = ReadDiveInput(attackDevice, attackGesture, pointerDevice);
            if (!frame.hasPointer)
            {
                frame.hasDirectionalAim = true;
                if (frame.aimSource == PlayerInputSource.KeyboardMouse)
                {
                    var previous = GetComponent<CharacterRoot>()?.DataBus?.AttackDirection ?? Vector3.right;
                    frame.aimDirection = new Vector2(previous.x, previous.z);
                }
                else frame.aimDirection = InputSources.LastAimDirection;
            }
            frame.attackPointerBlocked = frame.aimSource == PlayerInputSource.KeyboardMouse && !frame.hasPointer;
            if (InventoryCaptured)
            {
                // 捕获只阻止新申请；既有长按保持自己的设备手势，不凭空收到释放。
                // 主攻仍报告物理保持/释放；只消费申请边沿，不能用伪释放给旧RT重新武装。
                frame.attackRequestsBlocked=true;frame.attackPressed=false;
                frame.dodgePressed = frame.offhandPressed = frame.weaponModePressed = false;
                frame.skillOnePressed = frame.skillTwoPressed = frame.skillThreePressed = false;
                frame.offhandHeld &= CurrentFrame.offhandHeld;
                frame.skillOneHeld &= CurrentFrame.skillOneHeld; frame.skillTwoHeld &= CurrentFrame.skillTwoHeld; frame.skillThreeHeld &= CurrentFrame.skillThreeHeld;
                frame.offhandButtons=CapturedButtons(frame.offhandButtons,CurrentFrame.offhandButtons);
                frame.skillOneButtons=CapturedButtons(frame.skillOneButtons,CurrentFrame.skillOneButtons);
                frame.skillTwoButtons=CapturedButtons(frame.skillTwoButtons,CurrentFrame.skillTwoButtons);
                frame.skillThreeButtons=CapturedButtons(frame.skillThreeButtons,CurrentFrame.skillThreeButtons);
                frame.hasPointer = false;
                sampler.SuppressNewPresses();
            }
            CurrentFrame = frame; return frame;
        }

        private static void RecordBattlePress(DeviceInputCandidate candidate, bool pressed, double time)
        {
            if (!pressed) return;
            candidate.BattlePressed = true;
            candidate.BattleTime = System.Math.Max(candidate.BattleTime, time);
        }

        private void SynchronizeSampler()
        {
            if (UsesPostureInputRouting && lastSamplerFrame == Time.frameCount) return;
            lastSamplerFrame = Time.frameCount;
            if (sampler.Synchronize(SamplingActions(), mouseAction, IsPointerBlocked) && UsesPostureInputRouting)
                ResetPlayerInput();
        }

        private CharacterDiveInput ReadDiveInput(DeviceActionSampler.DeviceSample attackDevice,
            CharacterInputButton gesture, DeviceActionSampler.DeviceSample configuredPointer)
        {
            if (attackDevice.PosturePad != null)
            {
                Vector2 analog = attackDevice.PosturePad.MainHandPressMove;
                return analog.y <= -intentThreshold
                    ? new CharacterDiveInput(gesture, GestureGeneration, analog, false, default, true)
                    : default;
            }
            var moveDevice = attackDevice;
            if (attackDevice.Device is Pointer)
            {
                // Mouse and keyboard share a context, while a pad may only use its own stick.
                moveDevice = sampler.Devices.Where(device => device.Device is Keyboard && device.Candidate.MoveActive)
                    .OrderByDescending(device => device.Candidate.MoveTime)
                    .ThenBy(device => device.Device.deviceId).FirstOrDefault();
            }
            if (moveDevice == null || !moveDevice.Candidate.MoveActive) return default;
            var direction = moveDevice.Candidate.Move;
            if (attackDevice.Device is Gamepad)
            {
                bool hasAnalogMove = attackDevice.TryReadAnalogMove(out var analogMove);
                float downward = hasAnalogMove ? analogMove.y : direction.y;
                if (downward > -intentThreshold) return default;
                return new CharacterDiveInput(gesture, GestureGeneration, analogMove, false, default, hasAnalogMove);
            }
            if (direction.y > -intentThreshold) return default;

            var pointerDevice = attackDevice.Device is Pointer ? attackDevice : configuredPointer;
            bool hasPointer = pointerDevice != null && pointerDevice.Action(mouseAction)?.controls.Count > 0;
            var pointer = hasPointer ? pointerDevice.ReadPointer() : default;
            hasPointer = hasPointer && pointer.x >= 0 && pointer.x <= Screen.width &&
                pointer.y >= 0 && pointer.y <= Screen.height && !IsPointerBlocked(pointer);
            return new CharacterDiveInput(gesture, GestureGeneration, default, true, pointer, hasPointer);
        }

        private static CharacterInputButton[] CapturedButtons(CharacterInputButton[] current,CharacterInputButton[] previous)
            =>current.Select(b=>new CharacterInputButton(b.DeviceId,b.GestureId,b.Control,
                b.Held&&(previous?.Any(p=>p.Held&&p.SameGesture(b))??false),false,b.Released)).ToArray();
    }
}
