/*
 * 运动状态：采样跳跃、挂边、退场和已接受的横版能力运动；每个固定步只调用一次原移动器。
 * 能力接管空中位移时清除旧跳跃输入，运动完成后将真实接触事实交回本次执行。
 */
using System;
using Ossastra.CharacterCore;
using UnityEngine;
namespace Ossastra.Characters
{
    public sealed class MovementStateMachine : CharacterStateMachine
    {
        public override string StateMachineName => "MovementStateMachine";
        public bool IsAirborne => owner.StateMovement != null && owner.StateMovement.IsSideView &&
            (jump.Phase == OrdinaryJumpPhase.Rising || jump.Phase == OrdinaryJumpPhase.Falling);
        public override bool IsActive => IsSwitchRetreatActive || IsAirborne || traversal?.OwnsAirState == true || (owner.StateMovement != null && owner.StateMovement.IsMoving);
        public override string CurrentStateName => IsSwitchRetreatActive ? "SwitchRetreat" : traversal?.OwnsAirState == true ? TraversalMode.ToString() :
            IsAirborne ? "Airborne/" + jump.Phase : IsActive ? "Move" : "Idle";
        public int AcceptedJumps { get; private set; }
        internal OrdinaryJumpPhase JumpPhase => jump.Phase;
        public SideViewTraversalMode TraversalMode => traversal?.Mode ??
            (IsAirborne ? SideViewTraversalMode.Airborne : SideViewTraversalMode.Grounded);
        public int TraversalRevision => traversal?.Revision ?? 0;
        public int TraversalWallSide => traversal?.WallSide ?? 0;
        public string TraversalLastRejection => traversal?.LastRejection;
        public string TraversalPhase => traversal?.CurrentPhase ?? TraversalMode.ToString();
        public Vector3? TraversalGrip => traversal?.Grip;
        public event Action<string, string> JumpInputObserved;
        internal bool TraversalBlocksAttack => traversal?.BlocksAttack == true;

        private enum JumpLaunch { None, Ordinary, Wall, Glide, DoubleJump }
        private bool extraJumpUsed, blockSprintUntilRelease;
        private int mobilityLife;
        private CharacterInputButton pendingHook, observedHook;

        internal void OnMobilityOptionChanged(SideViewMobilityOption option)
        {
            var motor = owner?.StateMovement;
            if (motor == null) return;
            if (option == SideViewMobilityOption.AirJump) motor.Gliding = false;
            if (option == SideViewMobilityOption.Grapple) { pendingHook = default; motor.EndHook(false); }
            if (option == SideViewMobilityOption.Sprint || option == SideViewMobilityOption.WallRun)
            {
                motor.SetWallVisual(0);
                if (option == SideViewMobilityOption.Sprint)
                {
                    motor.SprintRequested = false;
                    motor.ResetRunSpeed();
                    blockSprintUntilRelease = owner.DataBus?.Input.sprintHeld == true;
                }
            }
        }

        private readonly OrdinaryJumpCycle jump = new OrdinaryJumpCycle();
        private SideViewTraversal traversal;
        private CharacterInputButton pendingGesture, launchGesture;
        private CharacterActionRequest pendingRequest;
        private bool pendingTap, launchHeld, anyHeld;
        private int pendingAge, inputGeneration, controlRevision;
        private string pendingRejection;
        private uint contactRevision;
        private float accumulator;
        private float retreatVelocity, retreatRemaining;
        private int retreatControlRevision;

        internal bool IsSwitchRetreatActive => retreatRemaining > 0f;
        internal float LastSwitchRetreatDistance { get; private set; }

        internal void BeginSwitchRetreat(float signedDistance, float duration)
        {
            if (duration <= 0f || float.IsInfinity(duration) || float.IsNaN(duration)) return;
            retreatControlRevision = owner.ActionControlRevision;
            LastSwitchRetreatDistance = 0f;
            retreatVelocity = signedDistance / duration;
            retreatRemaining = duration;
            InvalidateInput();
            traversal?.SuspendInput();
        }

        internal void CancelSwitchRetreat()
        {
            retreatVelocity = 0f;
            retreatRemaining = 0f;
        }

        public override bool AllowsRequest(CharacterActionKind kind, out string reason)
            => AllowsRequest(kind, kind == CharacterActionKind.Main || kind == CharacterActionKind.Offhand, out reason);

        internal bool AllowsRequest(CharacterActionKind kind, bool isAttack, out string reason)
        {
            reason = null;
            if (TraversalBlocksAttack && (isAttack || kind == CharacterActionKind.Jump || kind == CharacterActionKind.Dodge))
            {
                reason = "ledge-action-blocked";
                return false;
            }
            if (kind != CharacterActionKind.Jump) return true;
            return AllowsJump(out _, out reason);
        }

        private bool AllowsJump(out JumpLaunch launch, out string reason)
        {
            var motor = owner.StateMovement;
            var profile = motor?.JumpProfile;
            // 普通地面和土狼跳优先。墙跳的能力和空间资格只从同一子状态取得。
            launch = profile == null ? JumpLaunch.None :
                traversal?.Mode == SideViewTraversalMode.WallRun && traversal.CanKick(profile.traversal) ? JumpLaunch.Wall :
                jump.CanLaunch(profile.ledgeGraceSteps) ? JumpLaunch.Ordinary :
                traversal?.CanKick(profile.traversal) == true ? JumpLaunch.Wall : JumpLaunch.None;
            if (launch == JumpLaunch.None && IsAirborne && !motor.Grounded && owner.HasPlayerInput &&
                owner.CanSimulateIntent && !owner.DataBus.ActionActive && owner.StateStatusEffects?.HasForcedMotion != true)
            {
                var mode = (AirJumpMode)motor.Option(SideViewMobilityOption.AirJump);
                if (mode == AirJumpMode.DoubleJump && !extraJumpUsed) launch = JumpLaunch.DoubleJump;
                if (mode == AirJumpMode.Glide && !motor.Gliding) launch = JumpLaunch.Glide;
            }
            reason = null;
            if (launch == JumpLaunch.None)
                reason = "jump-no-support";
            else if (!owner.DataBus.AllowsMovement || !owner.DataBus.MoveReady ||
                owner.DataBus.MotionOverride?.IsActive == true)
                reason = "jump-motion-not-ready";
            else if (launch != JumpLaunch.Glide && !motor.Grounded && !motor.HasJumpHeadroom())
                reason = "jump-headroom";
            return reason == null;
        }
        public void ResolveDirections(CharacterInputFrame frame)
        {
            var canMove = owner.StateFocused && !owner.IsPaused && owner.DataBus.AllowsMovement && owner.DataBus.MoveReady;
            if (owner.StateFocused && !owner.IsPaused)
                owner.StateOrienter.ResolveDirections(frame, owner.StatePointerDirection(frame), canMove, owner.StateInput.HasPlayerControl);
        }
        public void ResolvePresentation()
            =>owner.StateOrienter.ResolvePresentation(owner.DataBus,owner.StateAbilities,owner.StateInput.HasPlayerControl);
        public override void Update(float deltaTime)
        {
            float elapsed = owner.IsSimulationSuspended ? 0f : deltaTime;
            var motor = owner.StateMovement;
            if (motor == null || !motor.IsSideView)
            {
                owner.StateMover.Tick(CanMove(), elapsed);
                return;
            }
            if (mobilityLife != owner.LifeGeneration)
            {
                mobilityLife = owner.LifeGeneration;
                extraJumpUsed = false;
            }
            if (contactRevision != motor.ContactRevision)
            {
                ResetJump();
                contactRevision = motor.ContactRevision;
            }
            if (elapsed <= 0f)
            {
                CancelSwitchRetreat();
                CancelOptionalInput(motor, owner.DataBus.Input);
                accumulator = 0f;
                motor.ResetSideViewPose();
                InvalidateInput();
                traversal?.SuspendInput();
                return;
            }

            var profile = motor.JumpProfile;
            if (profile.traversal?.enabled == true && traversal == null) traversal = new SideViewTraversal(motor);
            if (profile.traversal?.enabled != true) traversal = null;
            var frame = owner.DataBus.Input;
            if (IsSwitchRetreatActive && (!owner.CanSimulateIntent || !owner.DataBus.AllowsMovement ||
                retreatControlRevision != owner.ActionControlRevision || owner.StateArbitrator.Reaction.IsActive ||
                owner.StateStatusEffects?.HasForcedMotion == true || owner.StateArbitrator.Dodge?.IsActive == true))
                CancelSwitchRetreat();
            if (controlRevision != owner.ActionControlRevision || inputGeneration != frame.jumpInputGeneration)
                CancelOptionalInput(motor, frame);
            SampleJump(frame);
            if (!frame.sprintHeld) blockSprintUntilRelease = false;
            if (frame.grappleButton.Pressed && !observedHook.SameGesture(frame.grappleButton))
            {
                observedHook = frame.grappleButton;
                pendingHook = observedHook;
            }
            if (!frame.grappleButton.Held) pendingHook = default;
            bool playerMovement = owner.HasPlayerInput && owner.EffectiveIntentKind == CharacterIntentKind.Player &&
                frame.jumpInputAvailable && !frame.jumpRequestsBlocked;
            int side = frame.move.x > .25f ? 1 : frame.move.x < -.25f ? -1 : 0;
            int device = playerMovement ? owner.StateInput.InputSources.MoveDeviceId : -1;
            // 即使本渲染帧没有执行运动步，也要观察松键与切控，不能把旧方向留给下一个抓边。
            traversal?.ObserveInput(side, playerMovement, owner.ActionControlRevision, device);
            float step = Mathf.Clamp(profile.stepSeconds, .005f, .05f);
            accumulator = Mathf.Min(accumulator + elapsed, step * 8f);
            var before = motor.transform.position;
            int steps = 0;
            // 仍在 Root 集中更新内步进，输入只采一次，每物理步只由原移动器提交一次。
            while (steps < 8 && accumulator + .000001f >= step)
            {
                accumulator = Mathf.Max(0f, accumulator - step);
                steps++;
                bool supportedBefore = motor.Grounded;
                if (owner.StateArbitrator.Reaction.IsActive || owner.DataBus.ActionActive || IsSwitchRetreatActive)
                    CancelOptionalInput(motor, frame);
                if (owner.StateArbitrator.Reaction.TryStep(motor, step))
                {
                    if (!supportedBefore && motor.Grounded) extraJumpUsed = false;
                    continue;
                }
                if (TryTickSideViewAbility(motor, profile, step))
                {
                    CancelSwitchRetreat();
                    if (!supportedBefore && motor.Grounded) extraJumpUsed = false;
                    continue;
                }
                if (TryTickSwitchRetreat(motor, profile, step)) continue;

                bool canMove = CanMove();
                bool canTraverse = canMove && owner.DataBus.MoveReady && !owner.DataBus.ActionActive &&
                    owner.DataBus.MotionOverride?.IsActive != true && owner.StateStatusEffects?.BlocksIntent != true &&
                    owner.StatePosture?.IsStaggered != true && owner.StateOffhand?.IsAccepting != true &&
                    (owner.StateAbilities as CharacterAbilities)?.OccupiesTraversal != true;
                bool optional = canTraverse && playerMovement && owner.CanSimulateIntent &&
                    owner.StateArbitrator.Dodge?.IsActive != true && owner.StateStatusEffects?.HasForcedMotion != true;
                if (!optional || TraversalBlocksAttack) CancelOptionalInput(motor, frame);
                motor.SprintRequested = optional && !TraversalBlocksAttack && !blockSprintUntilRelease && frame.sprintHeld &&
                    motor.Option(SideViewMobilityOption.Sprint) != 0;
                if (optional && !TraversalBlocksAttack && motor.Option(SideViewMobilityOption.Grapple) != 0)
                {
                    if (pendingHook.SameGesture(frame.grappleButton)) motor.BeginHook(frame);
                    pendingHook = default;
                    if (motor.PlanHook(frame, step, out var hookMotion))
                    {
                        jump.EnterExternalAirMotion();
                        ClearPending();
                        traversal?.Plan(false, step, profile);
                        motor.SetWallVisual(0);
                        var start = motor.transform.position;
                        motor.TickSideView(true, step, JumpVerticalCommand.Gravity, 1f, false, hookMotion);
                        motor.ObserveHook(start, hookMotion, step);
                        jump.Observe(false, motor.Grounded, false, motor.VerticalSpeed > 0f, profile.headLockSteps);
                        if (!supportedBefore && motor.Grounded) extraJumpUsed = false;
                        continue;
                    }
                }
                pendingHook = default;
                traversal?.SampleContact(canTraverse, profile.traversal);
                var launch = TryLaunch(profile);
                bool ordinaryJump = launch == JumpLaunch.Ordinary || launch == JumpLaunch.DoubleJump;
                bool wasHanging = TraversalBlocksAttack;
                var motion = ordinaryJump ? default : traversal?.Plan(canTraverse, step, profile) ?? default;
                if (!wasHanging && TraversalBlocksAttack)
                {
                    ClearPending();
                    jump.EnterLedge();
                    owner.StateArbitrator.Combat.ClearBuffer();
                    if (owner.DataBus.Input.attackHeld) owner.StateArbitrator.Combat.SuppressInput();
                }
                var command = jump.Step(profile.sustainSteps, profile.minimumSustainSteps);
                bool wasRising = jump.Phase == OrdinaryJumpPhase.Rising;
                bool held = launchGesture.HasIdentity ? launchHeld : anyHeld;
                float gravity = jump.GravityScale(step, held, profile.hangInitialGravity, profile.hangGravityRamp);
                motor.SetWallVisual(traversal?.Mode == SideViewTraversalMode.WallRun ? traversal.WallSide : 0);
                if (traversal?.OwnsAirState == true) motor.Gliding = false;
                motor.TickSideView(canMove, step, command, gravity, ordinaryJump, motion);
                traversal?.Observe(profile.traversal);
                bool bumped = wasRising && (motor.LastCollision & CollisionFlags.Above) != 0;
                jump.Observe(wasRising, motor.Grounded, bumped, motor.VerticalSpeed > 0f, profile.headLockSteps);
                if (motor.Grounded)
                {
                    launchGesture = default;
                    launchHeld = motor.Gliding = false;
                    if (!supportedBefore) extraJumpUsed = false;
                }
                if (pendingGesture.HasIdentity && (pendingTap || ++pendingAge > profile.queueSteps))
                    RejectPending(pendingRejection ?? "jump-buffer-expired");
            }
            if (steps > 0) motor.PublishSideViewVelocity(before, step * steps);
            motor.SetSideViewPresentationFraction(accumulator / step);
        }

        private bool CanMove() => owner.StateFocused && !owner.IsPaused && owner.DataBus.AllowsMovement &&
            (owner.DataBus.MoveReady || owner.DataBus.AbilityMotionActive ||
             owner.CanSimulateIntent && owner.StateMovement != null && owner.StateMovement.Impact && owner.StateMovement.Impact.HasInputWindow);

        private bool TryTickSwitchRetreat(CharacterMovement motor, CharacterJumpProfile profile, float step)
        {
            if (!IsSwitchRetreatActive) return false;
            InvalidateInput();
            traversal?.SuspendInput();
            var motion = motor.PlanSwitchRetreatStep(retreatVelocity * Mathf.Min(retreatRemaining, step));
            float before = motor.transform.position.x;
            motor.TickSideView(false, step, JumpVerticalCommand.Gravity, 1f, false, switchRetreat: motion);
            LastSwitchRetreatDistance += motor.transform.position.x - before;
            traversal?.Observe(profile.traversal);
            jump.Observe(false, motor.Grounded, false, motor.VerticalSpeed > 0f, profile.headLockSteps);
            retreatRemaining = Mathf.Max(0f, retreatRemaining - step);
            return true;
        }

        private bool TryTickSideViewAbility(CharacterMovement motor, CharacterJumpProfile profile, float step)
        {
            if (!owner.CanSimulateIntent || !owner.DataBus.AllowsMovement ||
                owner.StateStatusEffects?.HasForcedMotion == true || owner.StateArbitrator.Dodge?.IsActive == true)
                return false;

            var motion = (owner.StateAbilities as CharacterAbilities)?.ActiveSideViewMotion;
            if (motion == null || !motion.TryPlanStep(step, out var command)) return false;

            InvalidateInput();
            if (command.IsBounce) jump.LaunchRebound();
            else jump.EnterExternalAirMotion();
            traversal?.SuspendInput();
            traversal?.Plan(false, step, profile);
            var vertical = jump.Step(profile.sustainSteps, profile.minimumSustainSteps);
            var result = motor.TickSideView(true, step, vertical, 1f, false, abilityMotion: command);
            traversal?.Observe(profile.traversal);
            jump.Observe(command.IsBounce, result.Grounded, result.HitHead, motor.VerticalSpeed > 0f, profile.headLockSteps);
            motion.ObserveStep(result);
            return true;
        }

        private void SampleJump(CharacterInputFrame frame)
        {
            int revision = owner.ActionControlRevision;
            if (frame.jumpInputGeneration != inputGeneration)
                InvalidateInput();
            else if (revision != controlRevision)
                ClearPending();
            controlRevision = revision;
            inputGeneration = frame.jumpInputGeneration;
            if (!frame.jumpInputAvailable || !owner.HasPlayerInput || !owner.CanSimulateIntent)
            {
                InvalidateInput();
                return;
            }
            anyHeld = false;
            if (frame.jumpRequestsBlocked) ClearPending();
            if (frame.jumpButtons == null) return;
            foreach (var button in frame.jumpButtons)
            {
                if (!button.HasIdentity) continue;
                anyHeld |= button.Held;
                if (button.Pressed)
                {
                    JumpInputObserved?.Invoke("请求", null);
                    if (frame.jumpRequestsBlocked || TraversalBlocksAttack)
                        JumpInputObserved?.Invoke("拒绝", frame.jumpRequestsBlocked ? "jump-input-blocked" : "ledge-action-blocked");
                    else
                    {
                        pendingGesture = button;
                        pendingRequest = owner.Actions.CreateRequest(CharacterActionKind.Jump, CharacterActionSource.Player, "jump-input");
                        pendingAge = 0;
                        pendingRejection = null;
                        pendingTap = button.Released;
                    }
                }
                if (!button.Released) continue;
                if (launchGesture.SameGesture(button))
                {
                    jump.Release();
                    launchHeld = false;
                }
                if (pendingGesture.SameGesture(button) && !pendingTap) RejectPending(pendingRejection ?? "jump-released");
            }
        }

        private JumpLaunch TryLaunch(CharacterJumpProfile profile)
        {
            if (!pendingGesture.HasIdentity || TraversalBlocksAttack) return JumpLaunch.None;
            if (!AllowsJump(out var launch, out var blocked))
            {
                pendingRejection = blocked;
                return JumpLaunch.None;
            }
            bool accepted = owner.Actions.TryCommit(pendingRequest, 0f, () =>
            {
                if (launch == JumpLaunch.Glide)
                {
                    owner.StateMovement.Gliding = true;
                    return pendingRequest.RequestId;
                }
                if (launch == JumpLaunch.DoubleJump) extraJumpUsed = true;
                if (launch == JumpLaunch.Wall)
                {
                    jump.LaunchWall();
                    traversal.Kick(profile.traversal);
                }
                else
                {
                    jump.Launch();
                    traversal?.ClearGrabTap();
                }
                launchGesture = pendingGesture;
                launchHeld = !pendingTap;
                if (pendingTap) jump.Release();
                AcceptedJumps++;
                return pendingRequest.RequestId;
            }, out var reason);
            JumpInputObserved?.Invoke(accepted ? "受理" : "拒绝",
                accepted ? launch.ToString().ToLowerInvariant() : reason);
            // 当前准备就绪时只向账本提交一次。延迟资格仍由前置 gate 和缓冲步数控制。
            ClearPending();
            return accepted ? launch : JumpLaunch.None;
        }

        private void RejectPending(string reason)
        {
            JumpInputObserved?.Invoke("拒绝", reason);
            ClearPending();
        }

        private void ClearPending()
        {
            pendingGesture = default;
            pendingRequest = default;
            pendingAge = 0;
            pendingRejection = null;
            pendingTap = false;
        }

        private void InvalidateInput()
        {
            ClearPending();
            launchGesture = default;
            launchHeld = anyHeld = false;
            jump.CancelHold();
        }

        private void CancelOptionalInput(CharacterMovement motor, CharacterInputFrame frame)
        {
            pendingHook = default;
            if (frame.sprintHeld) blockSprintUntilRelease = true;
            motor.CancelOptionalMotion();
        }

        internal void ResetJump()
        {
            pendingHook = default;
            owner?.StateMovement?.CancelOptionalMotion();
            CancelSwitchRetreat();
            InvalidateInput();
            jump.Reset();
            traversal?.Reset();
            accumulator = 0f;
        }
    }
}
