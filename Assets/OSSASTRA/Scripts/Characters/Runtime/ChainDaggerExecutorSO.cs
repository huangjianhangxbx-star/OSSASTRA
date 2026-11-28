/*
 * 脚本：ChainDaggerExecutorSO
 * 功能：从真实释放事件投出单目标链匕首，接收正式命中并等待目标经自身运动器到位。
 * 边界：配置只保存作者数值。Run 持有本次链、目标和位移句柄，连段窗口与第四段准入由宿主管理。
 * 协作：共享投递器报告首个实物接触，ActionImpactMotor 决定牵引是否合法并提交真实位移。
 */
using System;
using Ossastra.CharacterCore;
using Ossastra.CharacterCore.Abilities;
using Ossastra.Combat;
using Ossastra.CharacterAnimation;
using AnimationLogic = Ossastra.CharacterAnimation.EAnimationLogicState;
using Spine.Unity;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.Characters
{
    [CreateAssetMenu(menuName = "OSSASTRA/Abilities/Executors/Chain Dagger")]
    public sealed class ChainDaggerExecutorSO : AbilityExecutorSO
    {
        public DeliveryParameters projectile = new DeliveryParameters
        {
            mode = DeliveryMode.Projectile, range = 5, speed = 16, collisionRadius = .16f
        };
        [Min(.01f)] public float pullSpeed = 15;
        [Min(.01f)] public float pullTimeout = .50f;
        [Min(0)] public float dockDistance = .86f;
        [Min(.01f)] public float dockTolerance = .12f;
        [Min(.01f)] public float heightTolerance = .65f;
        [Min(.01f)] public float maxOwnerDrift = .75f;

        public override bool UsesBodyAction => true;

        public override void Validate(AbilityDefinitionSO definition)
            => throw new ArgumentException("请在普通攻击的专用行为栏配置链匕首，以绑定本段动画释放与连段资格。");

        public override CompiledAbilityExecutor CompileExecutor()
        {
            ValidateParameters();
            var delivery = projectile.Freeze();
            delivery.mode = DeliveryMode.Projectile;
            delivery.activeDuration = 0;
            delivery.followSource = false;
            delivery.stopAtFirstContact = true;
            delivery.horizontalSideView = true;
            return new Executor(delivery, pullSpeed, pullTimeout, dockDistance, dockTolerance, heightTolerance,
                maxOwnerDrift, pullAnimation, recoveryAnimation, pullEffortEvent, pullReadyEvent, pullEffortStop, dockedStop);
        }

        private void ValidateParameters()
        {
            if (projectile == null || projectile.collisionLayers.value == 0 ||
                !Positive(pullSpeed) || !Positive(pullTimeout) || !Positive(dockTolerance) ||
                !Positive(heightTolerance) || !Positive(maxOwnerDrift) || !float.IsFinite(dockDistance) || dockDistance < 0)
                throw new ArgumentException("链匕首需要可用的投递遮罩、回拉速度、回拉期限和停靠参数。");
        }

        [Serializable]
        public struct MechanismStop
        {
            [Min(0), Tooltip("相对于该事实的非负延迟，单位秒。")] public float delay;
            [Min(0)] public float attackerSeconds;
            [Min(0)] public float targetSeconds;
        }

        [Header("身体阶段")]
        [Tooltip("在实际钩中合法目标后，选当前动作映射里的回拉片段。")]
        public AnimationLogic pullAnimation = AnimationLogic.None;
        [Tooltip("回拉阶段真实发力事件，用于启动牵引。")]
        public string pullEffortEvent = "Hit";
        [Tooltip("最终片段允许接招的真实事件，留空以自然播完为许可。")]
        public string pullReadyEvent = "动作结束可覆盖";
        public AnimationLogic recoveryAnimation = AnimationLogic.None;
        [Header("机制卡肉 · 钩中停顿沿用动作 SO 的命中反馈")]
        public MechanismStop pullEffortStop;
        public MechanismStop dockedStop;

        private static bool Positive(float value) => value > 0 && float.IsFinite(value);

        private sealed class Executor : CompiledAbilityExecutor
        {
            public override bool UsesBodyAction => true;
            public override bool SupportsBasicAction => true;
            public override bool ControlsBasicPhases => pullAnimation != AnimationLogic.None;
            public override float AimRange => delivery.range;

            private readonly DeliveryParameters delivery;
            public readonly float pullSpeed, pullTimeout, dockDistance, dockTolerance, heightTolerance, maxOwnerDrift;
            private readonly AnimationLogic pullAnimation, recoveryAnimation;
            public readonly string effort, ready;
            public readonly MechanismStop effortStop, dockStop;
            public ConfiguredActionSnapshot Pull { get; private set; }
            public ConfiguredActionSnapshot Recovery { get; private set; }

            public Executor(DeliveryParameters delivery, float pullSpeed, float pullTimeout, float dockDistance,
                float dockTolerance, float heightTolerance, float maxOwnerDrift, AnimationLogic pullAnimation,
                AnimationLogic recoveryAnimation, string effort, string ready, MechanismStop effortStop, MechanismStop dockStop)
            {
                this.delivery = delivery;
                this.pullSpeed = pullSpeed;
                this.pullTimeout = pullTimeout;
                this.dockDistance = dockDistance;
                this.dockTolerance = dockTolerance;
                this.heightTolerance = heightTolerance;
                this.maxOwnerDrift = maxOwnerDrift;
                this.pullAnimation = pullAnimation;
                this.recoveryAnimation = recoveryAnimation;
                this.effort = effort;
                this.ready = ready;
                this.effortStop = effortStop;
                this.dockStop = dockStop;
            }

            public override CompiledAbilityExecutor Prepare(CharacterRoot owner, IAbilitySource source,
                CharacterAnimationPreparation preparation, ActionDefinitionSO initialAction)
            {
                if (owner.StateMovement?.IsSideView != true)
                    throw new ArgumentException("链匕首需要横版运动平面。");
                if (!ControlsBasicPhases) return this;
                if (!(owner.StatePresentation is CharacterAnimationController controller) || string.IsNullOrWhiteSpace(effort))
                    throw new ArgumentException("链匕首缺少身体动画或回拉发力事件。");

                int stage = Mathf.Max(1, preparation.Stage);
                var frozen = new Executor(delivery, pullSpeed, pullTimeout, dockDistance, dockTolerance, heightTolerance,
                    maxOwnerDrift, pullAnimation, recoveryAnimation, effort, ready, effortStop, dockStop);
                frozen.Pull = controller.PrepareBasicBehaviorPhase(initialAction, pullAnimation, stage, effort);
                if (recoveryAnimation != AnimationLogic.None)
                    frozen.Recovery = controller.PrepareBasicBehaviorPhase(initialAction, recoveryAnimation, stage, ready);
                else if (!string.IsNullOrEmpty(ready))
                    controller.PrepareBasicBehaviorPhase(initialAction, pullAnimation, stage, ready);
                return frozen;
            }

            public override bool CanUseSource(IAbilitySource source) => source != null && source.IsAvailable;
            public override AbilityRun CreateRun(AbilityRunContext context) => new Run(context, delivery, this);
        }

        private sealed class Run : AbilityRun
        {
            private enum Phase { WaitingForRelease, Flying, Hooked, WaitingForEffort, Pulling, Recovery }
            private const string Channel = "chain-dagger";
            private readonly DeliveryParameters delivery;
            private readonly Executor parameters;
            private Phase phase;
            private double deadline;
            private int emissionIndex, targetLife;
            private Guid releaseId;
            private float facing, effortDelay = -1, dockDelay = -1;
            private bool poseReady, clipComplete, successReported, continuationPublished;
            private CombatVitals target;
            private ActionImpactMotor.TargetMotion motion;
            private Vector2 dock;
            private Vector3 pullFrom, targetAttachment;
            private CharacterEquipmentSpineView equipmentView;
            private WeaponPresentationRoot weapon;
            private ChainDaggerWeaponView weaponView;
            private ChainView legacyView;

            public Run(AbilityRunContext context, DeliveryParameters delivery, Executor parameters) : base(context)
            {
                this.delivery = delivery;
                this.parameters = parameters;
            }

            public override void OnActionFact(ActionFact fact)
            {
                if (Ended || fact.ActionId != Context.id || phase != Phase.WaitingForRelease) return;
                if (fact.Kind == ActionFactKind.Finished) { End(false, "动画已结束，未收到匕首出手事件"); return; }
                if (fact.Kind != ActionFactKind.Released) return;

                var release = Context.FrozenBasicRelease;
                var direction = Context.BasicReleaseDirection;
                if (release == null || Mathf.Abs(direction.x) < .001f)
                {
                    End(false, "本次匕首没有可用的伤害释放或横向方向");
                    return;
                }

                emissionIndex = release.EmissionIndex;
                releaseId = release.ActionId;
                facing = Mathf.Sign(direction.x);
                Vector3? origin = null;
                equipmentView = Context.owner.GetComponent<CharacterEquipmentSpineView>();
                if (equipmentView == null) equipmentView = Context.owner.GetComponentInChildren<CharacterEquipmentSpineView>();
                if (equipmentView != null && equipmentView.RightUsesPrefab)
                {
                    if (!equipmentView.TryDetachRight(Context.id, out weapon))
                    {
                        End(false, "当前装备不能交接链匕首");
                        return;
                    }
                    weaponView = weapon.GetComponentInChildren<ChainDaggerWeaponView>(true);
                    string reason = null;
                    if (weaponView == null || !weaponView.Begin(Context.owner, weapon, equipmentView.BodySkeleton, direction, out reason))
                    {
                        End(false, reason ?? "武器 Prefab 缺少链匕首表现");
                        return;
                    }
                    origin = weaponView.TipPosition;
                }
                else if (parameters.ControlsBasicPhases)
                {
                    End(false, "当前主手没有链匕首 Prefab");
                    return;
                }
                else legacyView = ChainView.Create(Context.owner, facing);

                phase = Phase.Flying;
                deadline = Context.owner.SimulationTime + delivery.range / delivery.speed + .35f;
                Context.ReportBehavior("匕首飞行", detail: origin?.ToString("F3"));
                if (!Context.TryDeliver(new AbilityEmission(0, release.Damage, emissionIndex), delivery, Channel,
                    (float)release.PostureImpact, ObserveFlight, origin))
                    End(false, "来源或投递拒绝释放");
            }

            public override void OnContact(CombatContactBatch batch)
            {
                if (Ended || phase != Phase.Flying || batch.ParentExecutionId != Context.id ||
                    batch.Source != Context.owner.Vitals || batch.Cause != CombatContactCause.Direct ||
                    batch.EmissionIndex != emissionIndex || batch.Channel != Channel || batch.ActionId != releaseId) return;
                if (!Context.CanContinueBehavior) { End(false, "行为身份已失效"); return; }
                if (batch.Receipts.Count == 0)
                {
                    string reason = batch.EnvironmentContact.HasValue ? "匕首被地形阻挡" :
                        batch.EffectSemantic == CombatDeliveryQueue.RejectedProjectileContact ? "首个接触目标不合法" : "匕首落空";
                    End(false, reason);
                    return;
                }

                var receipt = batch.Receipts[0];
                var hit = receipt.Target;
                if (receipt.Outcome.Reason != HitReason.Applied || hit == null || !hit.IsAvailable ||
                    hit.Faction == CombatFaction.Neutral || hit.Faction == Context.owner.Vitals.Faction ||
                    receipt.Outcome.HpAfter <= 0 || receipt.TargetLifeRevision != hit.LifeRevision)
                {
                    End(false, "目标不具备回拉资格：" + receipt.Outcome.Reason);
                    return;
                }

                target = hit;
                targetLife = hit.LifeRevision;
                pullFrom = Context.owner.transform.position;
                var offset = hit.WorldPosition - pullFrom;
                if (Mathf.Abs(offset.y) > parameters.heightTolerance || offset.x * facing < -parameters.dockTolerance ||
                    Mathf.Abs(offset.x) > delivery.range + delivery.collisionRadius + .2f)
                {
                    End(false, "目标不在有效回拉空间");
                    return;
                }

                float spacing = parameters.dockDistance;
                if (Context.owner.TryGetComponent<CharacterController>(out var sourceBody) &&
                    hit.TryGetComponent<CharacterController>(out var targetBody))
                {
                    var sourceBounds = sourceBody.bounds;
                    var targetBounds = targetBody.bounds;
                    float sourceEdge = sourceBounds.extents.x + (sourceBounds.center.x - pullFrom.x) * facing;
                    float targetEdge = targetBounds.extents.x - (targetBounds.center.x - hit.WorldPosition.x) * facing;
                    spacing = Mathf.Max(spacing, sourceEdge + targetEdge + parameters.dockTolerance + .03f);
                }
                if (offset.x * facing < spacing - parameters.dockTolerance)
                {
                    End(false, "目标过近，已越过安全停靠点");
                    return;
                }
                if (!ActionImpactMotor.CanMoveTarget(hit, out var rejection))
                {
                    End(false, rejection);
                    return;
                }
                dock = (Vector2)pullFrom + Vector2.right * (facing * spacing);
                targetAttachment = hit.transform.InverseTransformPoint(receipt.Contact.Position);
                weaponView?.Attach(hit.transform, targetAttachment);
                phase = Phase.Hooked;
                Context.ReportBehavior("实际钩中", target, "已记录接触点");
                // 来源局部停顿期间独立投递仍可命中，阶段切换留给宿主恢复后的推进。
                if (!parameters.ControlsBasicPhases) StartPull();
            }

            public override void OnBasicAnimationEvent(string name, int occurrence)
            {
                if (Ended || occurrence != 0) return;
                if (phase == Phase.WaitingForEffort && name == parameters.effort) StartPull();
                if ((phase == Phase.WaitingForEffort || phase == Phase.Pulling || phase == Phase.Recovery) && name == parameters.ready &&
                    (parameters.Recovery == null || phase == Phase.Recovery))
                    poseReady = true;
            }

            public override void OnBasicMarker(ActionMarkerKind kind)
            {
                if (Ended || kind != ActionMarkerKind.Finish) return;
                if (phase == Phase.WaitingForRelease)
                {
                    End(false, "投掷片段结束前没有发射");
                    return;
                }
                if (phase == Phase.WaitingForEffort)
                {
                    End(false, "回拉片段结束前没有发力");
                    return;
                }
                if (phase != Phase.Pulling && phase != Phase.Recovery) return;
                clipComplete = true;
                if (string.IsNullOrEmpty(parameters.ready)) poseReady = true;
                // 事件若异常丢失，明确失败并释放控制，避免结束姿势一直锁住动作。
                else if (!poseReady && (parameters.Recovery == null || phase == Phase.Recovery))
                    End(false, "已播完但未收到最终接招许可");
            }

            public override void Tick(float delta, bool held)
            {
                if (Ended) return;
                if (!Context.CanContinueBehavior || (weapon != null && !equipmentView.OwnsRight(Context.id, weapon)))
                {
                    End(false, "来源动作或装备身份已失效");
                    return;
                }

                if (phase >= Phase.Hooked && !TargetValid())
                {
                    End(false, "本次钩中目标已经失效");
                    return;
                }
                if (phase == Phase.Hooked)
                {
                    if (Context.owner.IsLocalHitStop || Context.owner.Vitals.HasStopFor(Context.id)) return;
                    phase = Phase.WaitingForEffort;
                    if (!Context.TryChangeBasicPhase(parameters.Pull))
                    {
                        End(false, "当前动作拒绝切换到回拉阶段");
                        return;
                    }
                    Context.ReportBehavior("回拉发力准备", target, parameters.Pull.Clip);
                }
                if (phase == Phase.Flying && Context.owner.SimulationTime >= deadline)
                {
                    End(false, "飞行未收到结算回执");
                    return;
                }

                TickStop(ref effortDelay, parameters.effortStop, delta, "回拉发力");
                TickStop(ref dockDelay, parameters.dockStop, delta, "目标到位");
                if (phase == Phase.Pulling)
                {
                    if (((Vector2)(Context.owner.transform.position - pullFrom)).sqrMagnitude >
                        parameters.maxOwnerDrift * parameters.maxOwnerDrift)
                    {
                        End(false, "来源离开回拉起点");
                        return;
                    }
                    ReadMotion();
                    if (phase == Phase.Pulling) legacyView?.Update(target.transform.TransformPoint(targetAttachment));
                }
                if (phase == Phase.Recovery && !Ended) TickRecovery();
            }

            private bool TargetValid() => target != null && target.IsAvailable && target.LifeRevision == targetLife;

            private void StartPull()
            {
                if (!TargetValid() || !Context.CanContinueBehavior)
                {
                    End(false, "发力时目标或动作已失效");
                    return;
                }
                if (!ActionImpactMotor.TryMoveTarget(target, Context.id, dock, parameters.pullSpeed,
                    parameters.pullTimeout, parameters.dockTolerance, parameters.heightTolerance, out motion, out var rejection))
                {
                    End(false, rejection ?? "目标运动拒绝");
                    return;
                }

                phase = Phase.Pulling;
                motion.PauseWhile(() => Context.owner.IsSimulationSuspended || Context.owner.IsLocalHitStop ||
                    target == null || target.InHitStop || Context.owner.Vitals.HasStopFor(Context.id) || target.HasStopFor(Context.id));
                ScheduleStop(ref effortDelay, parameters.effortStop, "回拉发力");
                Context.ReportBehavior("正在回拉", target, $"停靠 X {dock.x:0.00}");
                ReadMotion();
            }

            private void ReadMotion()
            {
                switch (motion.Status)
                {
                    case ActionImpactMotor.TargetMotionStatus.Arrived:
                        if (!parameters.ControlsBasicPhases) { End(true, "目标已实际到位"); return; }
                        phase = Phase.Recovery;
                        motion = null;
                        ReturnWeapon();
                        if (parameters.Recovery != null)
                        {
                            poseReady = clipComplete = false;
                            if (!Context.TryChangeBasicPhase(parameters.Recovery))
                            {
                                End(false, "当前动作拒绝切换到收势阶段");
                                return;
                            }
                        }
                        Context.CompleteBehavior(true, "目标已实际到位", target);
                        successReported = true;
                        ScheduleStop(ref dockDelay, parameters.dockStop, "目标到位");
                        Context.ReportBehavior("目标已实际到位", target, "匕首已归手");
                        break;
                    case ActionImpactMotor.TargetMotionStatus.Failed:
                    case ActionImpactMotor.TargetMotionStatus.Cancelled:
                        End(false, motion.Reason ?? "回拉已中止");
                        break;
                }
            }

            private void TickRecovery()
            {
                if (Context.owner.Vitals.HasStopFor(Context.id) || target.HasStopFor(Context.id)) return;
                if (poseReady && !continuationPublished && Context.OpenBasicContinuation())
                {
                    continuationPublished = true;
                    // 已获得接段许可，未到期的旧反馈不能再进入下一段。
                    effortDelay = dockDelay = -1f;
                }
                if (clipComplete && continuationPublished) End(true, "收势完成");
            }

            private void ScheduleStop(ref float timer, MechanismStop settings, string label)
            {
                if (settings.attackerSeconds <= 0 && settings.targetSeconds <= 0) return;
                timer = Mathf.Max(0f, settings.delay);
                if (timer <= 0f) TickStop(ref timer, settings, 0f, label);
            }

            private void TickStop(ref float timer, MechanismStop settings, float delta, string label)
            {
                if (timer < 0f) return;
                timer -= Mathf.Max(0f, delta);
                if (timer > 0f) return;
                timer = -1f;
                Context.owner.Vitals.RequestMechanismHitStop(Context.id, label, settings.attackerSeconds);
                if (TargetValid()) target.RequestMechanismHitStop(Context.id, label, settings.targetSeconds);
            }

            private void ObserveFlight(Vector3 position)
            {
                if (Ended || phase != Phase.Flying) return;
                weaponView?.SetFlightTip(position);
                legacyView?.Update(position);
            }

            private void ReturnWeapon()
            {
                weaponView?.Rest();
                if (weapon != null && equipmentView != null) equipmentView.ReturnRight(Context.id, weapon);
                weapon = null;
                weaponView = null;
                legacyView?.Dispose();
                legacyView = null;
            }

            private void End(bool success, string reason)
            {
                if (Ended) return;
                Ended = true;
                motion?.Cancel();
                motion = null;
                ReturnWeapon();
                if (!successReported) Context.CompleteBehavior(success, reason, target);
                if (parameters.ControlsBasicPhases) Context.FinishBasicAction();
            }

            public override void Cancel()
            {
                if (Ended) return;
                Ended = true;
                motion?.Cancel();
                ReturnWeapon();
                Context.owner.Vitals.CancelHitStopForParent(Context.id);
                if (target != null) target.CancelHitStopForParent(Context.id);
                if (!successReported) Context.CompleteBehavior(false, "来源动作取消", target);
                base.Cancel();
            }
        }
        // 使用真实投递位置与接触点驱动占位链线。握持点优先复用当前装备已标定的源骨骼。
        private sealed class ChainView
        {
            private readonly CharacterRoot owner;
            private readonly float facing;
            private readonly GameObject root;
            private readonly Material material;
            private readonly LineRenderer cord, blade;
            private readonly SkeletonAnimation body;
            private readonly ResolvedRigSocket socket;
            private readonly Spine.SkeletonData socketModel;

            public static ChainView Create(CharacterRoot owner, float facing)
            {
                var shader = Shader.Find("Sprites/Default");
                return shader == null ? null : new ChainView(owner, facing, shader);
            }

            private ChainView(CharacterRoot owner, float facing, Shader shader)
            {
                this.owner = owner;
                this.facing = facing;
                root = new GameObject("链匕首 · 运行时占位") { hideFlags = HideFlags.DontSave };
                if (owner.gameObject.scene.isLoaded) SceneManager.MoveGameObjectToScene(root, owner.gameObject.scene);
                material = new Material(shader) { name = "链匕首 · 临时线材质", hideFlags = HideFlags.DontSave };
                cord = AddLine("锁链", .036f, .026f, new Color(.36f, .73f, .86f, 1));
                blade = AddLine("匕首", .10f, .015f, new Color(.81f, .94f, 1, 1));

                body = owner.GetComponentInChildren<CharacterSpineView>()?.Skeleton;
                if (owner.TryGetComponent<CharacterEquipment>(out var equipment))
                {
                    var semantic = equipment.RightDefinition?.spinePresentation?.semanticSocketId;
                    var rig = owner.Definition?.rigProfile;
                    if (rig != null && body?.Skeleton?.Data != null && !string.IsNullOrEmpty(semantic))
                    {
                        socketModel = body.Skeleton.Data;
                        try { socket = rig.Resolve(semantic, socketModel); }
                        catch (ArgumentException) { /* 未标定的角色保留身体锚点供试打。 */ }
                    }
                }
            }

            private LineRenderer AddLine(string name, float width, float tipWidth, Color color)
            {
                var part = new GameObject(name);
                part.transform.SetParent(root.transform, false);
                var line = part.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.sharedMaterial = material;
                line.startWidth = width;
                line.endWidth = tipWidth;
                line.startColor = line.endColor = color;
                line.sortingOrder = 60;
                return line;
            }

            public void Update(Vector3 end)
            {
                var grip = owner.transform.position + Vector3.up * .8f + Vector3.right * (.25f * facing);
                if (socket != null && body != null && ReferenceEquals(socketModel, body.Skeleton?.Data))
                {
                    var pose = body.Skeleton.Bones.Items[socket.BoneIndex].AppliedPose;
                    grip = body.transform.TransformPoint(socket.Position(pose));
                }
                // 同一真实接触点只作画面锚点。骨骼与匕首展示不会推写目标位置。
                var bladeBase = end - Vector3.right * (.22f * facing);
                cord.SetPosition(0, grip);
                cord.SetPosition(1, bladeBase);
                blade.SetPosition(0, bladeBase);
                blade.SetPosition(1, end);
            }

            public void Dispose()
            {
                if (root != null)
                {
                    root.SetActive(false);
                    UnityEngine.Object.Destroy(root);
                }
                if (material != null) UnityEngine.Object.Destroy(material);
            }
        }
    }
}
