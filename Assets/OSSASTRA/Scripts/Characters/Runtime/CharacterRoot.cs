/*
 * 脚本：CharacterRoot
 * 功能：角色组装与明确调度；注册仲裁器/状态机拥有动作组织，接受费用沿原协调器。
 * 边界：主动作运行时由战斗状态机唯一持有；只读生命资格，不实现HP写入、设备绑定或开发GUI。
 * 协作：初始化可选Follow/Posture/ViewSpace/纯视觉深度/角色光感与定义驱动能力；光感仅读身体和最终装备，不拥有动作或网格提交。
 * 兼容：没有能力控制端口的历史场继续旧Skills/Guard/Offhand路径，新候选与旧路径互斥。
 */
using System;
using System.Collections.Generic;
using Ossastra.CharacterCore;
using Ossastra.Combat;
using UnityEngine;
using UnityEngine.Serialization;
using Ossastra.Characters.ViewSpace;

namespace Ossastra.Characters
{
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(CharacterMovement), typeof(CombatMeleeHit), typeof(CharacterInputHandler))]
    [RequireComponent(typeof(CharacterOrientation),typeof(StateArbitrator))]
    public sealed class CharacterRoot : MonoBehaviour, ICharacterViewParticipant
    {
        [SerializeField] private CharacterDefinitionSO characterDefinition;
        public CharacterDefinitionSO Definition=>characterDefinition;
        [SerializeField] private string actorId = "player";
        [FormerlySerializedAs("motor"), SerializeField] private CharacterMovement movement;
        [SerializeField] private CharacterOrientation orientation;
        [SerializeField] private MonoBehaviour view;
        [SerializeField] private CombatMeleeHit melee;
        [SerializeField] private CharacterInputHandler input;
        [SerializeField] private Camera viewCamera;
        private CharacterViewSpaceAdapter viewSpace;
        private ICharacterVisualDepth[] visualDepth = Array.Empty<ICharacterVisualDepth>();
        private Ossastra.CharacterLighting.CharacterLightingReceiver lightingReceiver;
        private object viewContextOwner;
        private Camera viewCameraBeforeContext;
        public Transform CharacterTransform => transform;
        public Vector3 LogicalDirection => orientation != null ? orientation.PresentationDirection : Vector3.right;
        public string ViewDiagnostics
        {
            get
            {
                var world = LogicalDirection;
                var observed = viewSpace != null ? viewSpace.ToPresentation(world) : world;
                var direction = view != null ? view.GetComponent<CharacterDirectionPresentation>() : null;
                var controller = presentation as Ossastra.CharacterAnimation.CharacterAnimationController;
                var action = DataBus != null && DataBus.ActionActive ? DataBus.ActionId.ToString("N").Substring(0, 8) : "无";
                var phase = DataBus != null && DataBus.ActionActive && controller != null && controller.CapturedActionId == DataBus.ActionId && controller.CapturedPhaseId != Guid.Empty
                    ? controller.CapturedPhaseId.ToString("N").Substring(0, 8) : "无";
                return (viewSpace != null ? viewSpace.Diagnostics : "未装配观察模块；沿原路径") + "\n世界(" + world.x.ToString("F2") + "," + world.z.ToString("F2") +
                    ")→观察(" + observed.x.ToString("F2") + "," + observed.z.ToString("F2") + ") 面:" + (direction != null ? direction.FaceId : "单面") +
                    (direction != null && direction.Mirrored ? " 镜像" : "") + " 动作:" + action + " 段:" + AttackStage + " 相:" + phase;
            }
        }
        [SerializeField] private CharacterFollow follow;
        [SerializeField] private CombatVitals vitals;
        [SerializeField] private CombatPosture posture;
        [SerializeField] private string postureBasicRecoveryEvent;
        internal string PostureBasicRecoveryEvent => postureBasicRecoveryEvent;
        public string LastPostureRecoveryEvent => actionPosture.LastSpineRecovery;
        [SerializeField] private StateArbitrator stateArbitrator;
        public StateArbitrator StateArbitrator=>stateArbitrator;
        private BasicActionRuntime runtime=>stateArbitrator?.Combat?.Runtime;
        internal ActionDefinitionSO[] StateActionLibrary=>ActionLibrary;
        internal void PublishActionFact(ActionFact fact)
        {
            orienter?.ObserveActionFact(fact);
            Ossastra.Audio.SideViewFeedbackRuntime.Observe(this, fact);
            ActionObserved?.Invoke(fact);
        }
        internal Vector3? StatePointerDirection(CharacterInputFrame frame)=>PointerDirection(frame);
        internal Vector3? StatePointerGroundPoint(CharacterInputFrame frame)=>PointerGroundPoint(frame);
        internal CharacterDefinitionSO StateCharacterDefinition=>characterDefinition;
        internal CharacterMovement StateMovement=>movement;
        internal CharacterOrientation StateOrientation=>orientation;
        internal CombatMeleeHit StateMelee=>melee;
        internal CharacterInputHandler StateInput=>input;
        internal Camera StateViewCamera=>viewCamera;
        internal CompanionCombatBrain StateCombatBrain=>combatBrain;
        internal ICharacterInventoryConsumer StateInventoryConsumer=>inventoryConsumer;
        internal CharacterStamina StateStamina=>stamina;
        internal CombatStatusEffects StateStatusEffects=>statusEffects;
        internal CharacterDodge StateDodge=>dodge;
        internal CharacterEquipment StateEquipment=>equipment;
        internal ShieldGuard StateGuard=>guard;
        internal CharacterOffhand StateOffhand=>offhand;
        internal ICharacterSkills StateSkills=>skills;
        internal ICharacterAbilityController StateAbilities=>abilities;
        internal CharacterMainAction StateMainAction=>mainAction;
        internal ControlAuthority StateAuthority=>authority;
        internal ICharacterInputSource StateInputSource=>inputSource;
        internal ICharacterMovement StateMover=>mover;
        internal ICharacterOrientation StateOrienter=>orienter;
        internal ICharacterPresentation StatePresentation=>presentation;
        internal ICombatHitResolver StateHitResolver=>hitResolver;
        internal CombatVitals StateVitals=>vitals;
        internal CombatPosture StatePosture=>posture;
        public bool UsesActionPosture => posture != null && posture.UsesActionPosture;
        private readonly CharacterActionPosture actionPosture = new CharacterActionPosture();
        internal bool StateFocused=>focused;
        internal bool StateReady=>ready;
        internal float StateReleaseAt=>releaseAt;
        internal float StateMoveReadyAt=>moveReadyAt;
        internal float StateAttackReadyAt=>attackReadyAt;
        internal float StateFinishAt=>finishAt;
        internal int StateDamage=>damage;
        internal float StatePostureImpact=>postureImpact;
        internal bool StateVerboseTrace=>verboseTrace;
        private ICombatLifeState lifeState;
        private CompanionCombatBrain combatBrain;
        private ICharacterInventoryConsumer inventoryConsumer;
        private ICharacterTransientItemPresentation transientItems;
        private CharacterStamina stamina;
        private CombatStatusEffects statusEffects;
        private CharacterDodge dodge;
        private CharacterEquipment equipment;
        private ShieldGuard guard;
        private CharacterOffhand offhand;
        private CharacterEquipmentView equipmentView;
        private CharacterEquipmentSpineView equipmentSpineView;
        private ICharacterSkills skills;
        private ICharacterAbilityController abilities;
        private CharacterMainAction mainAction;
        public event Action<ActionFact> ActionObserved;
        public double SimulationTime => runtime == null ? 0 : runtime.SimulationTime;
        public ICompanionMoveCandidate CombatMove => combatBrain;
        [Header("Prototype timing — not final balance")]
        [SerializeField] private float releaseAt = .3f, moveReadyAt = .5f, attackReadyAt = .8f, finishAt = 1.1f;
        [SerializeField, Min(1)] private int damage = 12;
        [SerializeField, Min(0)] private float postureImpact;
        [SerializeField] private bool verboseTrace;
        private readonly ControlAuthority authority = new ControlAuthority();
        private ICharacterInputSource inputSource;
        private CharacterIntentSelector intentSelector;
        private ICharacterMovement mover;
        private ICharacterEnvironmentClearance environmentClearance;
        private ICharacterOrientation orienter;
        private ICharacterPresentation presentation;
        private ICombatHitResolver hitResolver;
        public int AttackStage=>stateArbitrator?.Combat?.AttackStage??0;
        public int ReleaseCount=>stateArbitrator?.Combat?.ReleaseCount??0;
        public bool HasBufferedAttack=>stateArbitrator?.Combat?.HasBufferedAttack??false;
        public double ComboWindowUntil=>stateArbitrator?.Combat?.ComboWindowUntil??-1;
        private bool ready, focused = true, applicationPaused;
        private string lastFact=>stateArbitrator?.Combat?.LastFact??"Idle";
        private object respawnOwner;
        private int lifeGeneration;
        private int animationGeneration=>stateArbitrator?.Combat?.AnimationGeneration??0;
        public int LifeGeneration => lifeGeneration;
        public bool IsSimulationSuspended => !focused || IsPaused;
        public bool IsLocalHitStop => vitals != null && vitals.InHitStop;
        public CharacterDataBus DataBus { get; private set; }
        public ICharacterActionCoordinator Actions {get;private set;}
        public ICharacterAbilityController Abilities=>abilities;
        public int ActionControlRevision=>intentSelector==null?0:intentSelector.ControlRevision;
        public bool HasPlayerInput=>input!=null&&input.HasPlayerInput;
        public string ActorId => actorId;
        public string LastFact => lastFact;
        public string LastActionSource=>stateArbitrator?.Combat?.LastActionSource??"none";
        public bool IsPaused => applicationPaused;
        public bool ActionActive => DataBus != null && DataBus.ActionActive;
        public bool IsWorldPresent { get; private set; } = true;
        private readonly System.Collections.Generic.HashSet<Renderer> storedRenderers = new System.Collections.Generic.HashSet<Renderer>();
        private readonly System.Collections.Generic.HashSet<Collider> storedColliders = new System.Collections.Generic.HashSet<Collider>();
        private readonly System.Collections.Generic.List<Renderer> presenceRenderers = new System.Collections.Generic.List<Renderer>();
        private readonly System.Collections.Generic.List<Collider> presenceColliders = new System.Collections.Generic.List<Collider>();

        internal void SetWorldPresent(bool present)
        {
            if (IsWorldPresent == present) return;
            IsWorldPresent = present;
            if (vitals != null) vitals.WorldPresent = present;
            if (!present)
            {
                CancelAction("party-presence");
                offhand?.CancelAll();
                follow?.ResetIntent();
                input?.ResetPlayerInput(true);
                stateArbitrator?.Movement?.CancelSwitchRetreat();
                movement?.CancelOptionalMotion();
                movement?.Stop();
                presentation?.SetPaused(true);
                SuppressWorldComponents();
                return;
            }
            foreach (var renderer in storedRenderers) if (renderer != null) renderer.forceRenderingOff = false;
            foreach (var collider in storedColliders) if (collider != null && IsAlive) collider.enabled = true;
            storedRenderers.Clear();
            storedColliders.Clear();
            Physics.SyncTransforms();
            presentation?.SetPaused(IsSimulationSuspended || IsLocalHitStop);
        }

        private void SuppressWorldComponents()
        {
            // 衣橱和装备页能在收起期间更换子节点，连同新生成的渲染器一起隐藏。
            GetComponentsInChildren(true, presenceRenderers);
            foreach (var renderer in presenceRenderers)
                if (!renderer.forceRenderingOff) { storedRenderers.Add(renderer); renderer.forceRenderingOff = true; }
            GetComponentsInChildren(true, presenceColliders);
            foreach (var collider in presenceColliders)
                if (collider.enabled) { storedColliders.Add(collider); collider.enabled = false; }
        }

        public bool IsAlive => lifeState==null || lifeState.IsAlive;
        public bool CanSimulateIntent => ready && !(vitals != null && vitals.InHitStop) && IsAlive && isActiveAndEnabled && focused && !IsPaused && (posture == null || !posture.IsStaggered) && (statusEffects==null||!statusEffects.BlocksIntent);
        public CombatVitals Vitals => vitals;
        public event Action<CharacterRoot> Died;
        public CharacterFollow Follow => follow;
        public CharacterIntentKind EffectiveIntentKind => intentSelector == null ? CharacterIntentKind.Neutral : intentSelector.EffectiveKind;
        private readonly HashSet<object> companionMovementHolds = new HashSet<object>();
        internal bool CompanionMovementHeld => companionMovementHolds.Count > 0;

        /// <summary>暂停当前角色的主动跟随，保留碰撞、受击与已受理动作。</summary>
        public void SetCompanionMovementHold(object owner, bool held)
        {
            if (owner == null) return;
            bool previouslyHeld = CompanionMovementHeld;
            if (held) companionMovementHolds.Add(owner);
            else companionMovementHolds.Remove(owner);
            if (previouslyHeld == CompanionMovementHeld) return;
            follow?.ResetIntent();
            intentSelector?.Clear();
        }

        /// <summary>角色与可选模块启用后，由场景显式注入游戏相机，不依赖多个Camera.main碰运气。</summary>
        public bool BindViewContext(object owner, ICharacterViewContext context)
        {
            if (viewSpace == null) viewSpace = GetComponent<CharacterViewSpaceAdapter>();
            if (viewSpace == null || !viewSpace.Initialize(transform) || !viewSpace.Bind(owner, context)) return false;
            if (viewContextOwner == null) viewCameraBeforeContext = viewCamera != null ? viewCamera : Camera.main;
            viewContextOwner = owner;
            viewCamera = context.GameplayCamera;
            return true;
        }

        /// <summary>复用原输入捕获的Held/Released与手势代际规则；不制造第二套角色输入过滤器。</summary>
        public bool SetViewInputCapture(object owner, bool captured)
        {
            if (viewSpace == null || !viewSpace.SetInputCapture(owner, captured)) return false;
            if (input == null) input = GetComponent<CharacterInputHandler>();
            if (input != null) input.SetInventoryCapture(owner, captured, true);
            return true;
        }

        public bool ReleaseViewContext(object owner)
        {
            if (viewContextOwner == null || !ReferenceEquals(viewContextOwner, owner)) return false;
            if (input != null) input.SetInventoryCapture(owner, false, true);
            if (viewSpace != null) viewSpace.Release(owner);
            viewCamera = viewCameraBeforeContext;
            viewCameraBeforeContext = null;
            viewContextOwner = null;
            return true;
        }

        // 唯一转换点由选择器Player分支调用；AI/跟随的世界向量不会经过此处。
        internal CharacterInputFrame MapPlayerFrame(CharacterInputFrame frame)
        {
            if (movement != null && movement.IsSideView)
            {
                float horizontal = frame.move.x;
                frame.walkRequested = input.InputSources.ResolveSideViewWalk(frame.moveSource, horizontal);
                frame.move = new Vector2(Mathf.Abs(horizontal) >= PlayerInputSourceState.SideHorizontalThreshold ? Mathf.Sign(horizontal) : 0f, 0f);
                frame.aimDirection.y = 0f;
                return frame;
            }
            if (viewSpace == null || !viewSpace.IsEffective) return frame;
            frame.move = viewSpace.MapPlayerInput(frame.move);
            // 键鼠无合法指针时，InputHandler已从Bus取世界攻击方向，不得再次旋转。
            if (frame.hasDirectionalAim && frame.aimSource == PlayerInputSource.Gamepad)
            {
                // LastAimDirection属于玩家会话的屏幕输入记忆；空闲转镜头不能把它再次旋转成新世界历史。
                // 只有当帧实际手柄移动才转新意图；空闲沿本体已有世界历史（新生命已由Orientation重置出生方向）。
                if (frame.moveSource == PlayerInputSource.Gamepad && frame.move.sqrMagnitude >= .0001f)
                    frame.aimDirection = viewSpace.MapPlayerInput(frame.aimDirection);
                else if (orientation != null)
                {
                    var rememberedWorld = orientation.LastMoveDirection;
                    frame.aimDirection = new Vector2(rememberedWorld.x, rememberedWorld.z);
                }
            }
            return frame;
        }

        public bool CanBindCompanionIntent(ICharacterControlSession session, ICompanionIntentSource source)
            => ready && follow != null && ReferenceEquals(source,follow) && intentSelector != null && intentSelector.CanBind(session,source);
        public bool BindCompanionIntent(ICharacterControlSession session, ICompanionIntentSource source)
            => CanBindCompanionIntent(session,source) && intentSelector.Bind(session,source);
        public void ClearCompanionIntent(ICompanionIntentSource owner)
        { if (intentSelector != null) intentSelector.Clear(owner); }

        internal bool BindRespawnOwner(object owner)
        {
            if(owner==null || (respawnOwner!=null && !ReferenceEquals(respawnOwner,owner))) return false;
            respawnOwner=owner; return true;
        }
        internal void UnbindRespawnOwner(object owner)
        { if(ReferenceEquals(respawnOwner,owner)) respawnOwner=null; }
        internal bool CanRespawn(object owner) => ready && isActiveAndEnabled && !IsAlive &&
            vitals!=null && vitals.isActiveAndEnabled && ReferenceEquals(respawnOwner,owner);
        internal bool Respawn(object owner, Vector3 position)
        {
            if(!CanRespawn(owner)) return false;
            CancelAction("scene-respawn");
            statusEffects?.Clear();mainAction?.ResetState();
            if(follow!=null) follow.ResetIntent();
            if(intentSelector!=null) intentSelector.Clear();
            input.ResetPlayerInput(true);
            orientation.ResetOrientation();
            movement.Teleport(position);
            actionPosture.Clear();
            if(posture!=null) posture.ResetState();
            if(!vitals.RestoreAfterDeath()) return false;
            stamina?.Restore();
            lifeGeneration++;
            return true;
        }

        // 装备有动作库时优先采用；角色动作库只作为旧资产/未装配主手的兼容默认。
        private ActionDefinitionSO[] ActionLibrary
        {
            get { var gear=equipment!=null?equipment:GetComponent<CharacterEquipment>();var actions=gear?.RightDefinition?.actions;
                return actions!=null&&actions.Length>0?actions:characterDefinition?.basicAttacks; }
        }
#if UNITY_EDITOR
        internal void PoseEditorPreview()
        {
            ApplyDefaultSortingLayer();
            if (!(view is ICharacterPresentation previewView)) return;
            viewSpace = GetComponent<CharacterViewSpaceAdapter>();
            if (viewSpace) viewSpace.Initialize(transform);
            DataBus = new CharacterDataBus(actorId, input, movement, orientation, new BasicActionRuntime(actorId), authority, viewSpace);
            if (previewView.Initialize(DataBus)) previewView.Present();
        }
#endif
        private void ApplyDefaultSortingLayer()
        {
            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
                if (renderer.sortingLayerID == 0) renderer.sortingLayerName = "角色与交互物";
            foreach (var group in GetComponentsInChildren<UnityEngine.Rendering.SortingGroup>(true))
                if (group.sortingLayerID == 0) group.sortingLayerName = "角色与交互物";
        }

        private void Awake()
        {
            ApplyDefaultSortingLayer();
            if (viewCamera == null) viewCamera = Camera.main;
            if (viewSpace == null) viewSpace = GetComponent<CharacterViewSpaceAdapter>();
            if (viewSpace != null) viewSpace.Initialize(transform);
            // 纯视觉可选端口由本根初始化和释放；旧角色没有此组件时数组为空。
            var depths = new System.Collections.Generic.List<ICharacterVisualDepth>();
            foreach (var component in GetComponents<MonoBehaviour>())
                if (component is ICharacterVisualDepth depth) { depth.Initialize(transform); depths.Add(depth); }
            visualDepth = depths.ToArray();
            if (vitals!=null)
            {
                if (!vitals.Initialize(actorId)) { Debug.LogError("Character vitals identity/configuration invalid",this); enabled=false; return; }
                vitals.RegisterHitStopConsumer(this);
                lifeState=vitals; vitals.Died+=OnDied;
            }
            if (movement == null || orientation == null || view == null || melee == null || input == null || viewCamera == null)
            { Debug.LogError("Character requires registered input/movement/orientation/view/melee/camera", this); enabled = false; return; }
            // Inspector保留具体组件槽；运行期通过窄接口消费，不反向依赖开发GUI或测试靶。
            // 每角色只有这一条有效Frame入口；没有Director绑定时保持原玩家适配器行为。
            intentSelector = new CharacterIntentSelector(this,input);
            inputSource = intentSelector;
            combatBrain=GetComponent<CompanionCombatBrain>();
            if(combatBrain!=null) combatBrain.Initialize(this);
            foreach(var component in GetComponents<MonoBehaviour>())if(component is ICharacterInventoryConsumer consumer){inventoryConsumer=consumer;consumer.Initialize(this);break;}
            foreach(var component in GetComponents<MonoBehaviour>())if(component is ICharacterTransientItemPresentation itemView){transientItems=itemView;itemView.Initialize(this);break;}
            mover = movement;
            // 可选固定主体净空；只给原Movement返回位移，不增加另一个运动提交者。
            foreach(var component in GetComponents<MonoBehaviour>())
                if(component is ICharacterEnvironmentClearance clearance)
                {
                    if(environmentClearance!=null)throw new InvalidOperationException("Only one environment clearance per CharacterRoot");
                    if(clearance.Initialize(transform,movement.GetComponent<CharacterController>()))environmentClearance=clearance;
                    else Debug.LogWarning("Character environment clearance configuration unavailable; original movement retained",this);
                }
            movement.BindEnvironmentClearance(environmentClearance);
            orienter = orientation;
            presentation = view as ICharacterPresentation;
            hitResolver = melee;
            if (!inputSource.IsConfigured) { Debug.LogError("Character actions are not configured", this); enabled = false; return; }
            try
            {
                stateArbitrator=GetComponent<StateArbitrator>();
                if(stateArbitrator==null)throw new ArgumentException("StateArbitrator component required");
                stateArbitrator.Initialize(this);
            }
            catch (ArgumentException error) { Debug.LogError("Character configuration: " + error.Message, this); enabled = false; return; }
            // 每角色独立Bus只读取原所有者；只有确需Bus的运动和表现执行初始化。
            DataBus = new CharacterDataBus(actorId, inputSource, mover, orienter, runtime, authority, viewSpace);
            DataBus.BindTraversal(stateArbitrator.Movement);
            statusEffects=GetComponent<CombatStatusEffects>();if(statusEffects!=null)statusEffects.ControlChanged+=OnStatusControlChanged;
            if (posture != null)
            {
                if (!posture.Initialize(vitals, this)) { Debug.LogError("Character posture configuration invalid", this); enabled = false; return; }
                if (UsesActionPosture)
                {
                    actionPosture.Initialize(this, posture);
                    posture.BindActionPostureReaction(() => stateArbitrator.Reaction.IsActive);
                    posture.ActionPostureBroken += stateArbitrator.BeginPostureReaction;
                }
                else
                {
                    posture.Broken += OnPostureBroken;
                    posture.Recovered += OnPostureRecovered;
                }
            }
            stamina = UsesActionPosture ? null : GetComponent<CharacterStamina>();
            stamina?.Initialize();
            dodge=GetComponent<CharacterDodge>();if(dodge!=null)dodge.Initialize(this,stamina);
            equipment=GetComponent<CharacterEquipment>();if(equipment!=null){equipment.Initialize(this);if(equipment.State==null){enabled=false;return;}}
            guard=GetComponent<ShieldGuard>();if(guard!=null)guard.Initialize(this,stamina,equipment);
            DataBus.BindResources(stamina,dodge);
            offhand=GetComponent<CharacterOffhand>(); offhand?.Initialize(this,equipment,stamina);
            equipmentView=GetComponent<CharacterEquipmentView>();equipmentView?.Initialize(this);
            equipmentSpineView=GetComponent<CharacterEquipmentSpineView>();equipmentSpineView?.Initialize(this);
            Actions=new CharacterActionCoordinator(this,stamina,dodge,offhand);
            skills=GetComponent<CharacterSkills>();skills?.Initialize(this);
            var abilityComponent=GetComponent<CharacterAbilities>();
            if(abilityComponent!=null&&abilityComponent.enabled){abilities=abilityComponent;abilities.Initialize(this);DataBus.BindAbilityMotion(abilityComponent);}
            ready = InitializeSubsystems(DataBus, mover, presentation);
            mainAction=GetComponent<CharacterMainAction>();
            if(mainAction!=null&&mainAction.enabled){mainAction.Initialize(this);mainAction.Resolved+=OnHitReceipt;DataBus.BindMainMotion(mainAction);RefreshMainProfile();}
            if (!ready) { Debug.LogError("Character subsystem initialization failed", this); enabled = false; }
            if (UsesActionPosture && presentation is Ossastra.CharacterAnimation.CharacterAnimationController controller)
                controller.SpineSignal += actionPosture.OnSpineSignal;
            // 可选能力只接受本角色初始化；无组件/无assignment的旧场保持普通玩家行为。
            if (follow != null && !follow.Initialize(this)) Debug.LogWarning("Character follow unavailable: configuration or owner invalid", this);
            lightingReceiver=GetComponent<Ossastra.CharacterLighting.CharacterLightingReceiver>();
            if(lightingReceiver!=null)lightingReceiver.Initialize(new Ossastra.CharacterLighting.PlayerCharacterLightingSource(this));
        }

        private static bool InitializeSubsystems(CharacterDataBus dataBus, params ICharacterSubsystem[] subsystems)
        {
            foreach (var subsystem in subsystems) if (subsystem == null || !subsystem.Initialize(dataBus)) return false;
            return true;
        }

        private void Update()
        {
            if(!ready)return;
            if (!IsWorldPresent) { stateArbitrator.TickStored(Time.deltaTime); return; }
            // 场景先发布实际镜头姿态；本根缓存一次，输入映射与同帧换面使用同一观察基。
            viewSpace?.Tick();
            stateArbitrator.ManagedUpdate(Time.deltaTime);
            viewSpace?.ResolvePresentation(orienter.PresentationDirection, orienter.VisualFacingX);
            CommitPresentation();
        }

        // Spine在Update求骨骼；本根LateUpdate消费同帧挂点，Renderer稍后构建网格。
        // 此处仅推进装备表现，不执行第二次Move或结算。
        private void LateUpdate(){if (!IsWorldPresent) { SuppressWorldComponents(); return; } if(ready){if(!IsLocalHitStop)(presentation as Ossastra.CharacterAnimation.CharacterAnimationController)?.FlushSignals();equipmentView?.TickPresentation();equipmentSpineView?.TickPresentation();transientItems?.TickPresentation();
            // 装备实例已由原表现端口完成，本帧显示深度才接收同一相机；不增加第二次Move/动画提交。
            foreach(var depth in visualDepth)depth.Prepare(viewCamera);
            lightingReceiver?.TickPresentation();}}
        // 7. Animation Intent → One Commit；无子模块Update争抢主轨。
        private void CommitPresentation()
        {
            (presentation as Ossastra.AnimationPresentation.ICharacterAnimationFacts)?.CollectFacts(IsAlive, posture!=null && posture.IsStaggered, vitals!=null && vitals.IsHitReacting, animationGeneration, AttackStage);
            presentation.SetPaused(IsSimulationSuspended || IsLocalHitStop);
            if (!IsLocalHitStop) presentation.Present();
        }
        private Vector3? PointerGroundPoint(CharacterInputFrame frame)
        {
            if(!frame.hasPointer || viewCamera == null)return null;
            bool sideView = movement != null && movement.IsSideView;
            var plane = new Plane(sideView ? Vector3.forward : Vector3.up, transform.position);
            var ray = SideViewCameraFollow.GameplayRay(viewCamera, frame.pointer);
            if (!plane.Raycast(ray, out var distance)) return null;
            var point = ray.GetPoint(distance);
            if (sideView) { point.y = transform.position.y; point.z = transform.position.z; }
            return point;
        }
        /// <summary>鼠标必须有合法世界点；方向输入按当前执行器实际射程生成，绝不统一猜投掷距离。</summary>
        internal Vector3? AbilityAimPoint(CharacterInputFrame frame,float range)
            =>frame.aimSource==PlayerInputSource.KeyboardMouse?PointerGroundPoint(frame):
                frame.hasDirectionalAim&&range>0?transform.position+DataBus.AttackDirection*range:(Vector3?)null;
        internal ConfiguredActionSnapshot FreezeAbilityPhase(ActionDefinitionSO config,CharacterAnimationPreparation? preparation=null)
            =>presentation is ICharacterPreparedAnimation prepared?prepared.PrepareAnimation(config,preparation??new CharacterAnimationPreparation(true)):
                ((ICharacterConfiguredAnimation)presentation).FreezeAction(config);
        internal bool ChangeAbilityPhase(Guid id, ConfiguredActionSnapshot phase, string postureRecoveryEvent = null)
            => stateArbitrator.Combat.ChangeAbilityPhase(id, phase, postureRecoveryEvent);
        private Vector3? PointerDirection(CharacterInputFrame frame)
        {
            var point = PointerGroundPoint(frame);
            if (!point.HasValue) return null;
            var direction = point.Value - transform.position;
            direction.y = 0;
            return direction.sqrMagnitude < .0001f ? (Vector3?)null : direction;
        }

        private void Observe(ActionFact fact)=>stateArbitrator.Combat.ObserveFact(fact);
        /// <summary>主动技能使用同一主动作接受端口、Runtime和费用事务；不借用副手通道。</summary>
        public bool TryConfiguredAction(ActionDefinitionSO config,CharacterActionSource source,string label,out Guid actionId)
            =>TryAbilityBodyAction(config,source,label,config==null?0:config.staminaCost,out actionId);
        /// <summary>定义驱动身体能力复用原Runtime与接受账本；费用来自已冻结能力，不再由片段定义另付一次。</summary>
        internal bool TryAbilityBodyAction(ActionDefinitionSO config,CharacterActionSource source,string label,float cost,out Guid actionId,Func<bool> prepareSource=null,Action rollbackSource=null,ConfiguredActionSnapshot phase=null,CharacterAnimationPreparation? preparation=null,bool isAttack=true)
            =>stateArbitrator.Combat.TryAbilityBodyAction(config,source,label,cost,out actionId,prepareSource,rollbackSource,phase,preparation,isAttack);
        /// <summary>能力按已接受身份只撤回自己的主通道；副手、盾和机动不借此被全局取消。</summary>
        public bool ConsumeAnimationMarker(Guid actionId, Guid phaseId, ActionMarkerKind kind)
            => stateArbitrator.Combat.ConsumeAnimationMarker(actionId,phaseId,kind);
        internal bool DrivesActionFromEvents => stateArbitrator?.Combat?.Runtime?.EventDriven == true;
        internal bool DodgeCancelOpen => stateArbitrator.Combat.Runtime?.AllowsDodgeCancel == true;
        internal void FinishDodgeCancel(Guid actionId)
        {
            if (!DodgeCancelOpen || stateArbitrator.Combat.Runtime.ActionId != actionId) return;
            StateMainAction?.CloseAttachedContacts(actionId);
            (StateAbilities as CharacterAbilities)?.CloseAttachedContacts(actionId);
            CancelOwnedMainAction(actionId,"animation-dodge-cancel");
        }
        internal bool CancelOwnedMainAction(Guid actionId,string reason)=>stateArbitrator.Combat.CancelOwnedMainAction(actionId,reason);

        // 动作组只更新空闲候选；已受理动作继续用冻结时间线与表现，不因来源切换重新计费。
        private void RefreshMainProfile()=>stateArbitrator.Combat.RefreshMainProfile();

        private void OnHitReceipt(Guid id,bool applied)=>stateArbitrator?.Combat?.OnHitReceipt(id,applied);

        public void CancelAction(string reason){if(stateArbitrator!=null&&stateArbitrator.Combat!=null)stateArbitrator.Cancel(reason);}

        internal void RegisterActionExposure(CharacterActionRequest request, Guid id, float? target)
            => actionPosture.Register(request, id, target);

        internal void EndActionExposure(Guid id) => actionPosture.End(id);
        internal void BindActionRecoveryEvent(Guid id, string eventName) => actionPosture.BindEvent(id, eventName);
        internal void UpdateActionPosture() => actionPosture.Update();

        internal void SetReactionControl(object token, bool blocked)
        {
            if (blocked) authority.Block(token, ControlChannel.Move | ControlChannel.Attack);
            else authority.Release(token);
            if (follow != null) follow.ResetIntent();
            stateArbitrator?.Combat?.SuppressInput();
        }

        private void OnPostureBroken(string cause)
        {
            authority.Block(posture, ControlChannel.Move | ControlChannel.Attack);
            CancelAction("posture-broken:" + cause);
            if (follow != null) follow.ResetIntent();
        }
        private void OnStatusControlChanged()
        {
            if(statusEffects!=null&&statusEffects.BlocksIntent)
            {authority.Block(statusEffects,ControlChannel.Move|ControlChannel.Attack);CancelAction("combat-status");dodge?.Cancel();abilities?.CancelPending("combat-status");}
            else {authority.Release(statusEffects);stateArbitrator?.Combat?.SuppressInput();}
        }
        private void OnPostureRecovered()
        {
            authority.Release(posture);
            stateArbitrator?.Combat?.SuppressInput();
            if (follow != null) follow.ResetIntent();
        }

        private void OnDied(HitOutcome outcome)
        {
            stateArbitrator?.StopMovement();
            statusEffects?.Clear();
            mainAction?.ResetState();
            equipmentView?.Hide();equipmentSpineView?.Hide();skills?.Clear();
            // HP已由结算归零；这里仅终止本体未释放动作/有效帧，再交唯一会话处理实控。
            offhand?.CancelAll();
            CancelAction("death:"+outcome.ActorId+":"+outcome.ActionId.ToString("N"));
            if (follow!=null) follow.ResetIntent();
            if (intentSelector!=null) intentSelector.Clear();
            Died?.Invoke(this);
        }


        // 仅由独立攻击调试场调用。沿各模块的现有生命周期释放旧执行，最后递增角色代际。
        internal void ResetAttackLabActor(Vector3 position, Vector3 facing)
        {
            CancelAction("attack-lab-reset");
            stateArbitrator?.StopMovement();
            statusEffects?.Clear();
            mainAction?.ResetState();
            skills?.Clear();
            offhand?.CancelAll();
            if (abilities is CharacterAbilities active && active.enabled)
            {
                active.enabled = false;
                active.enabled = true;
            }
            actionPosture.Clear();
            vitals?.RestoreForDevelopment();
            posture?.ResetState();
            if (posture != null) authority.Release(posture);
            stamina?.Restore();
            follow?.ResetIntent();
            input?.ResetPlayerInput(true);
            movement?.Teleport(position);
            orientation?.InitializeArrivalFacing(facing);
            lifeGeneration++;
        }

        public void SetAttackRestriction(object owner, bool restricted, string reason = "attack-restricted")
        {
            if (restricted) { authority.Block(owner, ControlChannel.Attack); CancelAction(reason); }
            else authority.Release(owner);
        }

        internal void ResetHitStopControl()
        {
            vitals?.ResetHitStop();
            stateArbitrator?.Combat?.ClearBuffer();
            stateArbitrator?.Combat?.SuppressInput();
        }
        private void OnApplicationFocus(bool hasFocus)
        { focused = hasFocus; if (follow != null) follow.ResetIntent(); if (!hasFocus) { ResetHitStopControl(); CancelAction("focus-lost"); } else stateArbitrator?.Combat?.SuppressInput(); }
        private void OnApplicationPause(bool value)
          { applicationPaused = value; if(value)ResetHitStopControl(); if (follow != null) follow.ResetIntent(); }
        private void OnEnable() { stateArbitrator?.Combat?.SuppressInput(); if (intentSelector != null) intentSelector.Clear(); lightingReceiver?.TickPresentation(); }
        private void OnDisable() { ResetHitStopControl();lightingReceiver?.Suspend();environmentClearance?.Suspend();foreach(var depth in visualDepth)depth.Suspend();viewSpace?.Suspend();stateArbitrator?.StopMovement();transientItems?.Hide();statusEffects?.Clear();mainAction?.ResetState();equipmentView?.Hide();equipmentSpineView?.Hide();skills?.Clear();offhand?.CancelAll(); CancelAction("disabled"); actionPosture.Clear(); posture?.SuspendState(); authority.Release(posture); if (follow != null) follow.ResetIntent(); if (intentSelector != null) intentSelector.Clear(); if (ready && presentation != null) presentation.SetPaused(false); }
        private void OnDestroy()
        {
            lightingReceiver?.DisposeReceiver();lightingReceiver=null;
            movement?.BindEnvironmentClearance(null);
            environmentClearance?.Dispose();environmentClearance=null;
            foreach(var depth in visualDepth)depth.Dispose();
            if (viewContextOwner != null) ReleaseViewContext(viewContextOwner);
            viewSpace?.Dispose();
            if(mainAction!=null)mainAction.Resolved-=OnHitReceipt;
            if(statusEffects!=null)statusEffects.ControlChanged-=OnStatusControlChanged;
            if (vitals!=null) vitals.Died-=OnDied;
            if (presentation is Ossastra.CharacterAnimation.CharacterAnimationController controller)
                controller.SpineSignal -= actionPosture.OnSpineSignal;
            if (posture != null)
            {
                posture.Broken -= OnPostureBroken;
                posture.Recovered -= OnPostureRecovered;
                if (stateArbitrator != null) posture.ActionPostureBroken -= stateArbitrator.BeginPostureReaction;
                posture.BindActionPostureReaction(null);
            }
            authority.Release(posture);
            // 终止本角色动作后解除本对象引用；不清其它角色或场景控制权威。
            CancelAction("destroyed");
            if(stateArbitrator!=null)stateArbitrator.Dispose();
            ready = false;
            DataBus = null;

            inputSource = null;
            if (intentSelector != null) intentSelector.Clear();
            intentSelector = null;
            mover = null;
            orienter = null;
            presentation = null;
            hitResolver = null;
        }
    }
}
