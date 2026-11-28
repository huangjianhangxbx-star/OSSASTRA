/* 脚本：CharacterAbilities
 * 功能：按装备定义绑定语义操作，并为已获准的普通动作及技能共享 Run 调度、归属与离手投递。
 * 边界：不按盾/炸弹/技能名字分派，不新增HP/体力/Current；身体动作仍由根原Runtime管理。
 * 协作：Root按输入→原动作事实→效果顺序调用；执行器只读冻结上下文，来源端口分别提交耐久/数量。
 */
using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Ossastra.CharacterCore;
using Ossastra.CharacterCore.Abilities;
using Ossastra.Combat;
namespace Ossastra.Characters
{
    [DisallowMultipleComponent]
    public sealed partial class CharacterAbilities:MonoBehaviour,ICharacterAbilityController,ICombatGuard,ICharacterOffhandStatus,ICharacterMotionOverride,ICombatEvasion,ICharacterLocomotionScale,ICharacterActionDirectionSource
    {
        private sealed class EquipmentSource:IAbilitySource,IAbilityStateSource
        {
            private readonly CharacterEquipment equipment;
            private readonly bool main,wear;
            private readonly string bindingInstance;
            public string OwnerId=>equipment?.State?.OwnerId;
            public EquipmentAbilityState RuntimeState=>equipment.State.RuntimeFor(InstanceId);
            public string InstanceId {get;}
            public EquipmentSource(CharacterEquipment equipment,bool main,bool wear,string bindingInstance=null)
            {this.equipment=equipment;this.main=main;this.wear=wear;this.bindingInstance=bindingInstance;InstanceId=main?equipment.State.RightInstanceId:equipment.State.LeftInstanceId;}
            public bool IsAvailable=>equipment!=null&&equipment.isActiveAndEnabled&&equipment.State!=null&&
                (bindingInstance==null||equipment.State.LeftInstanceId==bindingInstance)&&
                (main?equipment.RightDefinition!=null&&equipment.State.RightInstanceId==InstanceId:equipment.State.LeftInstanceId==InstanceId&&equipment.State.Durability>0);
            public bool CommitRelease(Guid id)=>IsAvailable&&(!wear||equipment.State.WearInstance(InstanceId,id));
            public bool TryReserve(Guid id)=>id!=Guid.Empty&&IsAvailable;
            public void CancelReservation() { }
        }
        private sealed class BoundGesture
        {
            public AbilityBinding binding;
            public bool main;
            public bool repeatWhileHeld;
            public CompiledAbilityExecutor executor;
            public CompiledAbilityExecutor longPressExecutor;
            public IAbilitySource source;
            public readonly Dictionary<int,BoundInput> inputs=new Dictionary<int,BoundInput>();
        }
        private sealed class BoundInput
        {
            public GestureRecognizer recognizer;
            public CharacterInputButton previous;
            public bool repeatArmed;
            public bool traversalBlocked;
        }
        // 凭据只关联已受理Run，不接管能力生命周期/费用。断开或松开发起者不能由另一设备代持。
        private readonly Dictionary<Guid,CharacterInputButton> runGestures=new Dictionary<Guid,CharacterInputButton>();
        private CharacterInputButton requestGesture;
        private readonly List<BoundGesture> bindings=new List<BoundGesture>();
        private readonly List<AbilityRun> runs=new List<AbilityRun>();
        // 即时策略可以早于身体动画结束；直到原Runtime终结都必须抑制模板近战释放。
        private readonly HashSet<Guid> ownedBodyReleases=new HashSet<Guid>();
        private readonly CombatDeliveryQueue deliveries=new CombatDeliveryQueue();
        private CombatIceWorld iceWorld;
        private string iceInstance;
        private int iceGeneration;
        private sealed class RocketMark {public CombatVitals target;public AbilityRunContext context;public double expires;}
        private readonly Dictionary<string,RocketMark> rocketMarks=new Dictionary<string,RocketMark>();
        private readonly Dictionary<string,double> rocketDirectReadyAt=new Dictionary<string,double>();
        public CombatIceWorld IceWorld=>iceWorld;
        public event Action<Guid,string,Vector3> Feedback;
        public event Action<AbilityFeedbackFact> FeedbackObserved;
        public void NotifyResourceFeedback(string kind)
            =>PublishFeedback(new AbilityFeedbackFact(Guid.Empty,"","",kind,transform.position));
        private CharacterRoot owner;
        private CharacterEquipment equipment;
        private CharacterStamina stamina;
        private CharacterInputFrame input;
        private string bindingIdentity;
        private int bindingEpoch;
        private bool previouslyAllowed;
        private bool previouslySuspended;
        private EffectSnapshot liveEffects;
        private EffectSourceRow[] liveSourceRows=Array.Empty<EffectSourceRow>();
        private int liveSourceRevision=-1;
        public string LastResult {get;private set;}="能力未初始化";
        public int AcceptedCount {get;private set;}
        public int EmittedCount {get;private set;}
        public int ResolvedCount=>deliveries.ResolvedCount;
        public int InFlightCount=>deliveries.InFlightCount;
        public bool IsBusy=>runs.Any(r=>!r.Ended);
        internal bool OccupiesTraversal => runs.Any(r => !r.Ended &&
            (r.Context.definition.executor.IsAttack ||
            (r.Context.definition.Occupancy & (AbilityOccupancy.Body | AbilityOccupancy.Motion)) != 0));
        /// <summary>装备表现只读本槽已接受Run；不借另一手或身体Replay伪造执行身份。</summary>
        public bool TryGetHandPresentation(bool main,out Guid execution,out bool guarding,out bool usesBody)
        {
            execution=Guid.Empty;guarding=false;usesBody=false;
            var run=runs.LastOrDefault(r=>!r.Ended&&r.Context.presentationMainHand==main&&r.Context.source.IsAvailable);
            if(run==null)return false;
            execution=run.Context.id;guarding=run is ICombatGuard guard&&guard.IsGuarding;usesBody=run.Context.definition.executor.UsesBodyAction;
            return true;
        }
        public float LocomotionScale=>runs.Where(r=>!r.Ended).OfType<ICharacterLocomotionScale>().Select(r=>r.LocomotionScale).DefaultIfEmpty(1).Min();
        internal bool RequiresWalk => runs.Exists(run => !run.Ended && run.RequiresWalk);
        private ICharacterMotionOverride ActiveMotion=>runs.Where(r=>!r.Ended).OfType<ICharacterMotionOverride>().FirstOrDefault(r=>r.IsActive);
        public bool IsActive=>isActiveAndEnabled&&ActiveMotion!=null;
        public Vector3 MotionVelocity=>ActiveMotion?.MotionVelocity??Vector3.zero;
        public bool IsEvading=>isActiveAndEnabled&&runs.Where(r=>!r.Ended).OfType<ICombatEvasion>().Any(r=>r.IsEvading);
        public bool IsAccepting=>runs.Any(r=>!r.Ended&&(r.Context.definition.Occupancy&AbilityOccupancy.OffHand)!=0);
        private ICombatGuard ActiveGuard=>runs.OfType<ICombatGuard>().FirstOrDefault(g=>g.IsGuarding);
        public bool IsGuarding=>isActiveAndEnabled&&ActiveGuard!=null;
        public Vector3 GuardDirection=>ActiveGuard?.GuardDirection??Vector3.zero;
        /// <summary>与本体当前动作ID精确对应的冻结方向；只读原Run，不创建另一份施法或锁向计时器。</summary>
        public bool TryGetBodyActionDirection(out Vector3 direction)
        {
            direction=Vector3.zero;
            if(owner==null||!owner.ActionActive)return false;
            var run=runs.LastOrDefault(r=>!r.Ended&&r.Context.id==owner.DataBus.ActionId&&r.Context.definition.executor.UsesBodyAction);
            if(run==null)return false;direction=run.Context.direction;return direction.sqrMagnitude>.0001f;
        }
        public bool TryGetLockedMotionDirection(out Vector3 direction)
        {
            direction=Vector3.zero;
            if(owner==null||!owner.ActionActive)return false;
            // 当前盾冲/跃击Run同时承担机动，按受理上下文锁向；普通身体攻击不进入此例外。
            var run=runs.LastOrDefault(r=>!r.Ended&&r.Context.id==owner.DataBus.ActionId&&r.Context.definition.executor.UsesBodyAction&&r is ICharacterMotionOverride);
            if(run==null)return false;direction=run.Context.direction;return direction.sqrMagnitude>.0001f;
        }
        public double MinimumDot=>ActiveGuard?.MinimumDot??1;
        public double PostureScale=>ActiveGuard?.PostureScale??1;
        public int GuardedCount {get;private set;}
        public void OnGuarded(HitOutcome outcome){if(ActiveGuard!=null){GuardedCount++;LastResult="已格挡";ActiveGuard.OnGuarded(outcome);}}

        public void Initialize(CharacterRoot root)
        {owner=root;equipment=GetComponent<CharacterEquipment>();stamina=GetComponent<CharacterStamina>();Rebind();}
        public AbilityDefinitionSO SkillDefinition(int slot)
        {
            var profile=equipment?.RightDefinition?.skillLoadout;if(profile==null||slot<0||slot>2)return null;
            if(slot==1)return profile.nativeAbility;
            if(equipment.State.RightRuntime.SkillSelections.TryGetValue(slot,out var id))return SkillChoices.FirstOrDefault(d=>d!=null&&d.definitionId==id);
            return slot==0?profile.defaultQ:profile.defaultR;
        }
        public AbilityDefinitionSO[] SkillChoices
        {
            get
            {
                var profile=equipment?.RightDefinition?.skillLoadout;
                return profile==null?Array.Empty<AbilityDefinitionSO>():profile.regularChoices.Concat(profile.experimentalChoices).Distinct().ToArray();
            }
        }
        private string[] EquippedEffectRoots=>Enumerable.Range(0,3).Select(i=>SkillDefinition(i)?.effectRoot).Where(r=>!string.IsNullOrEmpty(r)).Distinct().ToArray();
        public EffectSnapshot SnapshotEffects(bool lastRound=false)
        {
            var live=ReadLiveEffects();
            return new EffectSnapshot(live.Revision,live.Sources,equipment?.State?.RightRuntime.Frost.Current??0,lastRound);
        }
        private EffectSnapshot ReadLiveEffects()
        {
            var state=equipment?.State?.RightRuntime;
            if(liveEffects==null||liveSourceRevision!=(state?.Sources.Revision??0))
            {
                liveSourceRevision=state?.Sources.Revision??0;
                liveSourceRows=state?.Sources.Evaluate(equipment.RightDefinition?.skillLoadout?.effectProfession,EquippedEffectRoots)??Array.Empty<EffectSourceRow>();
                liveEffects=new EffectSnapshot(liveSourceRevision,liveSourceRows.Where(r=>r.Status==EffectSourceStatus.Active).ToArray(),0,false);
            }
            return liveEffects;
        }
        public EffectSourceRow[] EvaluateSources(){ReadLiveEffects();return (EffectSourceRow[])liveSourceRows.Clone();}
        public EffectSourceDefinitionSO[] SourceChoices=>equipment?.RightDefinition?.skillLoadout?.sourceCatalog.Where(d=>d!=null&&d.profession==equipment.RightDefinition.skillLoadout.effectProfession).ToArray()??Array.Empty<EffectSourceDefinitionSO>();
        public bool ToggleExperimentalSource(string definitionId)
        {
            var engagement=FindObjectOfType<CombatEngagementSession>();
            if(owner==null||!owner.GetComponent<CharacterInputHandler>().HasPlayerControl||!owner.CanSimulateIntent||owner.ActionActive||IsBusy||engagement!=null&&engagement.Engaged)return Reject("只能实控角色脱战空闲时试验授予/撤回");
            var definition=SourceChoices.FirstOrDefault(d=>d.definitionId==definitionId);if(definition==null)return Reject("来源未登记");
            var sources=equipment.State.RightRuntime.Sources;var instance=equipment.State.RightInstanceId+":trial:"+definitionId;
            if(!sources.Remove(instance))sources.Grant(instance,definition.Freeze());LastResult="试验来源已更新（非正式掉落/成长）";return true;
        }
        public bool ConfigureSkill(int slot,string definitionId)
        {
            var engagement=FindObjectOfType<CombatEngagementSession>();
            if(slot!=0&&slot!=2||owner==null||!owner.GetComponent<CharacterInputHandler>().HasPlayerControl||!owner.CanSimulateIntent||owner.ActionActive||IsBusy||
                equipment?.RightDefinition?.skillLoadout==null||engagement!=null&&engagement.Engaged)return Reject("仅实控角色脱战空闲时可修改Q/R，E固定");
            if(!string.IsNullOrEmpty(definitionId)&&!SkillChoices.Any(d=>d.definitionId==definitionId))return Reject("不是当前主手职业技能");
            equipment.State.RightRuntime.SkillSelections[slot]=definitionId??"";Rebind();LastResult="已更新技能配置";return true;
        }
        public double SkillCooldown(int slot)
        {
            var d=SkillDefinition(slot);if(d==null||equipment?.State==null)return 0;
            var state=equipment.State.RightRuntime;
            return state.Cooldowns.Remaining(equipment.State.RightInstanceId+":"+(string.IsNullOrWhiteSpace(d.cooldownIdentity)?d.definitionId:d.cooldownIdentity),state.Clock(d.cooldownPolicy));
        }
        public string ResourceSummary
        {
            get
            {
                if(equipment?.State==null)return "";var state=equipment.State.RightRuntime;var parts=new List<string>();
                if(bindings.Any(b=>b.executor!=null&&b.executor.UsesMagazine&&b.source.IsAvailable))parts.Add("弹药 "+state.Magazine.Count+" · "+(state.Magazine.IsReloading?"装填中":state.Magazine.Next==AmmoKind.Mortar?"炮弹":"普通弹"));
                if(equipment.RightDefinition?.skillLoadout?.effectProfession=="blue")parts.Add("霜寒 "+state.Frost.Current.ToString("0.0")+"/"+state.Frost.Capacity.ToString("0"));
                return string.Join(" · ",parts);
            }
        }
        public string SkillAvailability(int slot)
        {
            var definition=SkillDefinition(slot);if(definition==null)return "空槽";
            var binding=bindings.FirstOrDefault(b=>b.main&&b.binding.operation==(AbilityOperation)((int)AbilityOperation.SkillOne+slot)&&b.binding.ability==definition);
            if(binding==null||!binding.source.IsAvailable)return "来源不可用";
            if(binding.executor==null||!binding.executor.CanUseSource(binding.source))return "资源未就绪";
            if (owner.StateArbitrator.Movement.TraversalBlocksAttack && ConflictsWithLedge(binding.executor)) return "挂边动作受限";
            var request=owner.Actions.CreateRequest(binding.executor.ActionKind,CharacterActionSource.UserInterface,"availability")
                .WithAttackSemantics(binding.executor.IsAttack);
            return owner.Actions.CanAccept(request,definition.acceptCost+definition.releaseCost,out var reason)?"可用":reason=="stamina"?"体力不足":"动作/控制未就绪";
        }
        public bool RequestSkill(int slot,CharacterActionSource source)
            =>slot>=0&&slot<3&&TryRequest(SkillDefinition(slot),true,(AbilityOperation)((int)AbilityOperation.SkillOne+slot),source);
        private bool EnsureIceWorld()
        {
            if(owner==null||owner.Vitals==null||!owner.IsAlive||equipment?.State==null)return false;
            if(iceWorld!=null&&(iceInstance!=equipment.State.RightInstanceId||iceGeneration!=owner.LifeGeneration)){iceWorld.Dispose();iceWorld=null;}
            if(iceWorld==null)
            {
                iceInstance=equipment.State.RightInstanceId;iceGeneration=owner.LifeGeneration;
                var instance=iceInstance;var generation=iceGeneration;
                iceWorld=new CombatIceWorld(owner.Vitals,()=>this!=null&&isActiveAndEnabled&&owner.IsAlive&&owner.LifeGeneration==generation&&equipment.State.RightInstanceId==instance);
            }
            return true;
        }
        public void StartIceTrail(Guid execution,Func<bool> active)
        {if(EnsureIceWorld())iceWorld.StartTrail(execution,active);}
        public bool ScheduleIceColumn(Guid execution,Vector3 from,Vector3 position,string sourceId)
        {
            if(!EnsureIceWorld())return false;var state=equipment.State.RightRuntime;
            return iceWorld.ScheduleColumn(execution,from,position,()=>state.Sources.Contains(sourceId));
        }
        private bool ValidRocketContext(AbilityRunContext context)=>context.owner==owner&&owner.IsAlive&&owner.LifeGeneration==context.lifeGeneration&&context.source.IsAvailable;
        private void RefillRocket(AbilityRunContext context)
        {
            if(!ValidRocketContext(context))return;var state=context.source.RuntimeState;
            state.Cooldowns.MakeReady(context.source.InstanceId+":"+context.definition.cooldownIdentity,state.Clock(context.definition.cooldownPolicy));
        }
        /// <summary>落地与起跳共用原火箭身份；直接击杀节流与一秒死亡标记不依赖是否仍由玩家控制。</summary>
        public void TrackRocketContacts(AbilityRunContext context,IReadOnlyList<HitOutcome> receipts)
        {
            if(!context.effects.HasEffect("rocket-reset")||!ValidRocketContext(context))return;
            foreach(var receipt in receipts.Where(r=>r.Reason==HitReason.Applied))
            {
                var target=FindObjectsOfType<CombatVitals>().FirstOrDefault(v=>v.Health?.Id==receipt.TargetId&&v.Faction!=owner.Vitals.Faction);
                if(target==null)continue;
                if(receipt.HpAfter==0)
                {
                    if(!rocketDirectReadyAt.TryGetValue(context.source.InstanceId,out var ready)||owner.SimulationTime>=ready)
                    {rocketDirectReadyAt[context.source.InstanceId]=owner.SimulationTime+.5;RefillRocket(context);}
                }
                else rocketMarks[receipt.TargetId]=new RocketMark{target=target,context=context,expires=owner.SimulationTime+1};
            }
        }
        private void TickRocketMarks()
        {
            foreach(var pair in rocketMarks.ToArray())
            {
                var mark=pair.Value;
                if(mark.target==null||owner.SimulationTime>mark.expires||!ValidRocketContext(mark.context)){rocketMarks.Remove(pair.Key);continue;}
                if(!mark.target.IsAlive){RefillRocket(mark.context);rocketMarks.Remove(pair.Key);}
            }
        }
        private IEnumerable<AbilityBinding> MainBindings(EquipmentDefinitionSO definition)
        {
            if(definition.skillLoadout==null)return definition.abilityBindings??Array.Empty<AbilityBinding>();
            definition.skillLoadout.Validate();
            return (definition.abilityBindings??Array.Empty<AbilityBinding>()).Concat(Enumerable.Range(0,3).Where(i=>SkillDefinition(i)!=null)
                .Select(i=>new AbilityBinding{operation=(AbilityOperation)((int)AbilityOperation.SkillOne+i),gesture=GestureMode.Press,ability=SkillDefinition(i)}));
        }
        private void Rebind()
        {
            foreach(var old in bindings)old.executor?.StopSource(old.source);
            bindings.Clear();bindingEpoch++;
            liveEffects=null;
            if(equipment?.State==null)return;
            var used=new HashSet<AbilityOperation>();
            foreach(var pair in new[]{(definition:equipment.RightDefinition,main:true),(definition:equipment.LeftDefinition,main:false)})
            {
                if(pair.definition==null)continue;
                foreach(var binding in pair.main?MainBindings(pair.definition):pair.definition.abilityBindings??Array.Empty<AbilityBinding>())
                {
                    if(binding==null||binding.ability==null||!Enum.IsDefined(typeof(AbilityOperation),binding.operation)||
                        !Enum.IsDefined(typeof(GestureMode),binding.gesture)||float.IsNaN(binding.longPressThreshold)||float.IsInfinity(binding.longPressThreshold)||binding.longPressThreshold<=0||!used.Add(binding.operation))
                    {LastResult="拒绝："+pair.definition.name+" binding missing/duplicate operation";bindings.Clear();return;}
                    var frozen=new AbilityBinding{operation=binding.operation,gesture=binding.gesture,resourceOwner=binding.resourceOwner,longPressThreshold=binding.longPressThreshold,ability=binding.ability,longPressAbility=binding.longPressAbility};
                    var executor=frozen.ability.executor?.CompileExecutor();
                    var mainPayload=frozen.resourceOwner==AbilityResourceOwner.MainEquipment;
                    bindings.Add(new BoundGesture{binding=frozen,main=pair.main,repeatWhileHeld=executor!=null&&executor.RepeatWhileHeld,executor=executor,
                        longPressExecutor=frozen.longPressAbility?.executor?.CompileExecutor(),
                        source=new EquipmentSource(equipment,pair.main||mainPayload,false,!pair.main&&mainPayload?equipment.State.LeftInstanceId:null)});
                }
            }
            bindingIdentity=equipment.State.RightInstanceId+"/"+equipment.State.LeftInstanceId;
        }
        public void TickInput(CharacterInputFrame frame)
        {
            if(owner==null||!isActiveAndEnabled)return;input=frame;
            var identity=equipment?.State==null?null:equipment.State.RightInstanceId+"/"+equipment.State.LeftInstanceId;
            if(identity!=bindingIdentity)Rebind();
            if(previouslyAllowed!=owner.HasPlayerInput){bindingEpoch++;previouslyAllowed=owner.HasPlayerInput;}
            if(previouslySuspended!=owner.IsSimulationSuspended){bindingEpoch++;previouslySuspended=owner.IsSimulationSuspended;}
            var gestureGeneration=owner.GetComponent<CharacterInputHandler>().GestureGeneration;
            foreach(var binding in bindings)
            {
                var samples=Buttons(binding.binding.operation);
                if(samples==null)samples=new[]{new CharacterInputButton(-1,0,null,Held(binding.binding.operation),false,false)};
                bool attempted=false;
                foreach(var device in samples.Select(s=>s.DeviceId).Concat(binding.inputs.Keys).Distinct().ToArray())
                {
                    if(!binding.inputs.TryGetValue(device,out var state))
                    {state=new BoundInput{recognizer=new GestureRecognizer(binding.binding.gesture,binding.binding.longPressThreshold)};binding.inputs.Add(device,state);}
                    var sample=samples.FirstOrDefault(s=>s.DeviceId==device);
                    if (sample.Pressed && !sample.SameGesture(state.previous)) state.traversalBlocked = false;
                    if (owner.StateArbitrator.Movement.TraversalBlocksAttack && (sample.Held || sample.Pressed))
                        state.traversalBlocked = true;
                    if(sample.Pressed&&state.previous.Held&&!sample.SameGesture(state.previous))
                    {
                        // 同次update里先松再按也是新手势；先结束旧凭据，再按原资格申请新操作。
                        state.recognizer.Sample(false,owner.SimulationTime,unchecked(bindingEpoch*397^gestureGeneration));
                        state.repeatArmed=false;
                        foreach(var run in runs.Where(r=>r.Context.operation==binding.binding.operation&&r.RequiresHeld))
                            if(runGestures.TryGetValue(run.Context.id,out var origin)&&origin.SameGesture(state.previous))run.Cancel();
                    }
                    var signal=state.recognizer.Sample(sample.Held,sample.Pressed,sample.Released,owner.SimulationTime,unchecked(bindingEpoch*397^gestureGeneration));
                    if(signal==GestureSignal.Cancel||signal==GestureSignal.End)
                    {
                        state.repeatArmed=false;
                        foreach(var run in runs.Where(r=>r.Context.operation==binding.binding.operation&&r.RequiresHeld))
                            if(!runGestures.TryGetValue(run.Context.id,out var origin)||origin.SameGesture(state.previous))run.Cancel();
                    }
                    state.previous=sample;
                    var selectedExecutor = signal == GestureSignal.LongPress ? binding.longPressExecutor : binding.executor;
                    bool blocked = state.traversalBlocked && ConflictsWithLedge(selectedExecutor);
                    if (!sample.Held) state.traversalBlocked = false;
                    if (blocked)
                    {
                        state.repeatArmed = false;
                        continue;
                    }
                    if(signal==GestureSignal.Cancel||signal==GestureSignal.End)continue;
                    if(signal==GestureSignal.Trigger||signal==GestureSignal.Begin)state.repeatArmed=true;
                    if(signal==GestureSignal.None&&(!sample.Held||!owner.HasPlayerInput||input.attackHeld||!state.repeatArmed||!binding.repeatWhileHeld))continue;
                    if(attempted)continue;attempted=true; // 同一逻辑本帧只申请一次，失败也不改走另一设备重试。
                    var definition=signal==GestureSignal.LongPress?binding.binding.longPressAbility:binding.binding.ability;
                    requestGesture=sample;
                    try{TryRequest(definition,binding.main,binding.binding.operation,CharacterActionSource.Player);}
                    finally{requestGesture=default;}
                }
            }
        }
        private CharacterInputButton[] Buttons(AbilityOperation operation)=>operation==AbilityOperation.Secondary?input.offhandButtons:
            operation==AbilityOperation.SkillOne?input.skillOneButtons:operation==AbilityOperation.SkillTwo?input.skillTwoButtons:operation==AbilityOperation.SkillThree?input.skillThreeButtons:null;
        private bool Held(AbilityOperation operation)=>operation==AbilityOperation.Secondary?input.offhandHeld:
            operation==AbilityOperation.SkillOne?input.skillOneHeld:operation==AbilityOperation.SkillTwo?input.skillTwoHeld:operation==AbilityOperation.SkillThree&&input.skillThreeHeld;
        private bool Held(AbilityRun run)=>runGestures.TryGetValue(run.Context.id,out var origin)
            ? Buttons(run.Context.operation)?.Any(b=>b.Held&&b.SameGesture(origin))==true:Held(run.Context.operation);
        private static bool ConflictsWithLedge(CompiledAbilityExecutor executor)
            => executor != null && (executor.IsAttack || executor.UsesBodyAction);
        private Vector3 DeliveryPlaneDelta(Vector3 delta)
        {
            if (owner.StateMovement?.IsSideView == true) delta.z = 0f;
            else delta.y = 0f;
            return delta;
        }

        public bool TryRequest(AbilityDefinitionSO definition,bool main,AbilityOperation operation,CharacterActionSource source)
        {
            if(owner==null||!isActiveAndEnabled||!owner.HasPlayerInput||equipment?.State==null||definition==null||owner.GetComponent<CharacterInputHandler>().InventoryCaptured)return Reject("来源/控制不可用");
            var handDefinition=main?equipment.RightDefinition:equipment.LeftDefinition;
            if(handDefinition==null)return Reject("请求手别未装备来源");
            try
            {
                var mounted=main?MainBindings(handDefinition):(handDefinition.abilityBindings??Array.Empty<AbilityBinding>());
                if(!mounted.Any(b=>b!=null&&b.operation==operation&&(b.ability==definition||b.longPressAbility==definition)))return Reject("能力未装配到当前手别/操作槽");
            }
            catch(ArgumentException error){return Reject(error.Message);}
            var directory=main?equipment.RightDefinition?.skillLoadout:null;
            if(directory!=null&&definition!=directory.nativeAbility&&!SkillChoices.Contains(definition)&&
                !(equipment.RightDefinition.abilityBindings??Array.Empty<AbilityBinding>()).Any(b=>b!=null&&(b.ability==definition||b.longPressAbility==definition)))return Reject("能力不属于当前主手职业目录");
            CompiledAbility compiled;
#if UNITY_EDITOR
            // 只覆写本角色代表主手技能的受理快照，装备目录与副手载荷仍用真实定义查找。
            var snapshotSource = main ? AttackLabBindings.Resolve(owner, definition) : definition;
#else
            var snapshotSource = definition;
#endif
            try{compiled=snapshotSource.Compile();}catch(ArgumentException e){return Reject(e.Message);}
            var binding=main?null:equipment.LeftDefinition?.abilityBindings?.FirstOrDefault(b=>b!=null&&b.operation==operation&&(b.ability==definition||b.longPressAbility==definition));
            var mainPayload=binding!=null&&binding.resourceOwner==AbilityResourceOwner.MainEquipment;
            var port=new EquipmentSource(equipment,main||mainPayload,compiled.wearOnRelease,mainPayload?equipment.State.LeftInstanceId:null);
            var visualDefinition=main?equipment.RightDefinition:equipment.LeftDefinition;
            return AcceptCompiled(compiled,port,operation,source,visualDefinition?.worldSprite,visualDefinition?.worldScale??.25f,main);
        }
        /// <summary>库存/固有能力适配器也进入相同事务；来源必须属于本体，释放消费由来源实现，投递器不认识库存。</summary>
        public bool TryRequestFromSource(AbilityDefinitionSO definition,IAbilitySource port,AbilityOperation operation,CharacterActionSource source,Sprite sprite=null,float scale=.25f)
        {
            if(definition==null)return Reject("能力定义缺失");
            try{return AcceptCompiled(definition.Compile(),port,operation,source,sprite,scale);}
            catch(ArgumentException e){return Reject(e.Message);}
        }
        private bool AcceptCompiled(CompiledAbility compiled,IAbilitySource port,AbilityOperation operation,CharacterActionSource source,Sprite sprite,float scale,bool? presentationMainHand=null)
        {
            var companion=source==CharacterActionSource.Companion;
            if(owner==null||!isActiveAndEnabled||port==null||port.OwnerId!=owner.ActorId||string.IsNullOrWhiteSpace(port.InstanceId)||!Enum.IsDefined(typeof(AbilityOperation),operation)||
                (companion?owner.GetComponent<CharacterInputHandler>().HasPlayerControl||!compiled.executor.AllowsCompanionUse:!owner.HasPlayerInput))return Reject("来源/控制身份无效");
            var resources=port.RuntimeState;
            if (!OwnsSideViewDiveSource(port) && equipment != null &&
                !equipment.ValidatePresentations(out var presentationError, presentationMainHand)) return Reject(presentationError);
            if(resources==null)return Reject("来源缺少稳定运行payload");
            var key=port.InstanceId+":"+compiled.cooldownIdentity;
            if(!port.IsAvailable||resources.Cooldowns.Remaining(key,resources.Clock(compiled.cooldownPolicy))>0)return Reject("来源失效或冷却中");
            if(runs.Count>=8)return Reject("能力执行预算已满");
            CompiledAbilityExecutor executor;
            var animationPreparation=new CharacterAnimationPreparation(presentationMainHand);
            try{executor=compiled.executor.Prepare(owner,port,animationPreparation,compiled.animation);}catch(ArgumentException error){return Reject(error.Message);}
            if (owner.StateArbitrator.Movement.TraversalBlocksAttack && ConflictsWithLedge(executor))
                return Reject("ledge-action-blocked");
            if(!executor.CanUseSource(port))return Reject("来源资源不允许当前能力");
            if(!CanAccept(executor.ActionKind,out var conflict))return Reject(conflict);
            var direction=owner.DataBus.AttackDirection;
            var explicitAim=(port as IAbilityTargetSource)?.AimPoint;
            if(explicitAim.HasValue)direction=DeliveryPlaneDelta(explicitAim.Value-owner.transform.position);
            if(direction.sqrMagnitude<.0001f)return Reject("无效方向");
            var acceptanceDelivery=executor.AcceptanceDelivery??compiled.delivery;
            var landing=owner.transform.position+direction.normalized*acceptanceDelivery.range;
            if(executor.AimRange>0)
            {
                var aim=explicitAim??owner.AbilityAimPoint(input,executor.AimRange);if(!aim.HasValue)return Reject("无合法瞄准落点");
                var offset=DeliveryPlaneDelta(aim.Value-owner.transform.position);landing=owner.transform.position+Vector3.ClampMagnitude(offset,executor.AimRange);
            }
            if(acceptanceDelivery.mode==DeliveryMode.Parabolic||acceptanceDelivery.mode==DeliveryMode.RayLandingArc)
            {
                var aim=explicitAim??owner.AbilityAimPoint(input,executor.AimRange>0?executor.AimRange:acceptanceDelivery.range);if(!aim.HasValue)return Reject("无合法瞄准落点");
                var targetPoint=executor.AimRange>0?landing:aim.Value;
                var delta=DeliveryPlaneDelta(targetPoint-owner.transform.position);
                if(delta.magnitude>acceptanceDelivery.range+.0001f||!CombatDeliveryQueue.Clear(owner.transform.position,targetPoint))return Reject("落点超距或遮挡");
                var floor=Physics.RaycastAll(targetPoint+Vector3.up*.4f,Vector3.down,.8f,acceptanceDelivery.collisionLayers,QueryTriggerInteraction.Ignore)
                    .Where(h=>h.normal.y>.7f&&h.collider.GetComponentInParent<CombatVitals>()==null).OrderBy(h=>h.distance).ToArray();
                if(floor.Length==0)return Reject("落点无地面");landing=floor[0].point;
            }
            if(!owner.UsesActionPosture&&(stamina==null||!stamina.CanSpend(compiled.cost+compiled.releaseCost)))return Reject("体力不足");
            var frozenEffects=SnapshotEffects(resources.Magazine.Count==1);
            var releasePayment=Guid.NewGuid();
            if(!owner.UsesActionPosture&&compiled.releaseCost>0&&!stamina.TryReserve(releasePayment,compiled.releaseCost))return Reject("释放体力无法预留");
            bool RejectReserved(string reason){stamina?.CancelReservation(releasePayment);return Reject(reason);}
            var reservation=Guid.NewGuid();
            Guid id;
            if(compiled.executor.UsesBodyAction)
            {
                if(!owner.StateArbitrator.Combat.TryAbilityBodyAction(compiled.animation,source,"ability:"+compiled.id,compiled.cost,out id,()=>port.TryReserve(reservation),port.CancelReservation,executor.InitialPhase,animationPreparation,executor.IsAttack,compiled.author,direction,port.InstanceId))return RejectReserved(owner.LastFact);
            }
            else
            {
                var request=owner.Actions.CreateRequest(executor.ActionKind,source,"ability:"+compiled.id).WithAttackSemantics(executor.IsAttack).WithPostureTarget(executor.IsAttack ? (executor.ActionKind==CharacterActionKind.Offhand ? 15 : 30) : 0);id=request.RequestId;
                if(!owner.Actions.TryCommit(request,compiled.cost,()=>port.TryReserve(reservation)?request.RequestId:Guid.Empty,out var reason))return RejectReserved(reason);
            }
            var context=new AbilityRunContext(owner,compiled,port,id,direction.normalized,landing,Emit,operation,sprite,scale,frozenEffects,releasePayment,source,presentationMainHand);
            context.impactRun = executor.UsesBodyAction ? owner.StateArbitrator.Combat.ImpactFor(id) :
                ActionImpactRun.Accept(owner, compiled.author, compiled.author.effects, id, direction, port.InstanceId + "/" + compiled.id);
            context.OpensSwitchLink = source == CharacterActionSource.Player &&
                compiled.opensSwitchLinkOnRelease && executor.IsAttack;
            if (context.OpensSwitchLink) context.SwitchLinkIdentity = owner.StateArbitrator.Combat.CaptureSwitchIdentity();
            ConfigureRunPorts(context);
            // 回调在CreateRun之前捕获接受上下文；即时执行器可在构造Run时同步反馈。
            var definitionId=compiled.id;var sourceInstanceId=port.InstanceId;
            var requestSource=source.ToString();var requestedOperation=operation.ToString();var acceptedDelivery=compiled.delivery?.mode.ToString() ?? "action-mapping";
            context.feedback=(execution,kind,position)=>PublishFeedback(new AbilityFeedbackFact(execution,definitionId,sourceInstanceId,kind,position,
                requestSource:requestSource,operation:requestedOperation,deliveryMode:acceptedDelivery));
            RegisterRun(context, executor);
            if(source==CharacterActionSource.Player&&requestGesture.HasIdentity)runGestures[id]=requestGesture;
            if(executor.StartsCooldownOnAccept&&!resources.Cooldowns.Commit(key,id,resources.Clock(compiled.cooldownPolicy),context.ModifiedCooldown))throw new InvalidOperationException("Accepted ability cooldown conflict");
            AcceptedCount++;context.NotifyFeedback("accepted");LastResult="接受 "+compiled.displayName;return true;
        }
        public bool CanAccept(CharacterActionKind kind,out string reason)
        {
            reason=null;if(!isActiveAndEnabled)return true;
            foreach(var run in runs.Where(r=>!r.Ended))
            {
                var mask=run.Context.definition.Occupancy;
                if((kind==CharacterActionKind.Offhand||kind==CharacterActionKind.Guard||kind==CharacterActionKind.Support)&&(mask&AbilityOccupancy.OffHand)!=0)
                {reason="offhand-occupied";return false;}
            }
            return true;
        }
        private bool Reject(string reason){LastResult="拒绝："+reason;return false;}
        public bool OwnsRelease(Guid id)=>ownedBodyReleases.Contains(id);
        public void ObserveFact(ActionFact fact)
        {
            foreach(var run in runs.Where(r=>r.Context.id==fact.ActionId).ToArray())
            {
                if (run.Context.isBasicBehavior)
                {
                    if (fact.Kind == ActionFactKind.Cancelled) CancelBasicBehavior(run, fact.Reason);
                    else if (fact.Kind == ActionFactKind.Finished && !run.Ended) run.OnActionFact(fact);
                    continue;
                }
                if(fact.Kind==ActionFactKind.Cancelled){if(!run.Ended)run.Context.NotifyFeedback("cancel");run.Cancel();stamina?.CancelReservation(run.Context.releasePaymentId);}
                else if(fact.Kind==ActionFactKind.Released||fact.Kind==ActionFactKind.Finished)run.Tick(0,Held(run));
            }
            if(fact.Kind==ActionFactKind.Cancelled||fact.Kind==ActionFactKind.Finished)ownedBodyReleases.Remove(fact.ActionId);
        }
        internal void CloseAttachedContacts(Guid parent) => deliveries.CloseAttachedContacts(parent);
        internal void TickDetachedEffects(float delta)
        {
            deliveries.Tick(delta, true);
            if(iceWorld!=null){EnsureIceWorld();iceWorld?.Tick(delta);}
            TickRocketMarks();
        }
        public void TickEffects(float delta)
        {
            if(owner==null)return;
            if(!owner.IsAlive||!isActiveAndEnabled){CancelPending("life/disabled");equipment?.State?.RightRuntime.ShotEnhancements.Clear();deliveries.Clear();iceWorld?.Dispose();iceWorld=null;rocketMarks.Clear();rocketDirectReadyAt.Clear();ReleaseEndedRuns();return;}
            if(owner.IsSimulationSuspended)return;
            var controlled=owner.GetComponent<CharacterInputHandler>().HasPlayerControl;
            var live=ReadLiveEffects();
            equipment?.State?.RightRuntime.Frost.SetModifiers(live.FrostCapacity,live.FrostRecovery);
            equipment?.State?.RightRuntime.Tick(delta,controlled,!IsGuarding,1+(equipment?.State?.RightRuntime.Frost.Current??0)*live.HastePerFrost);
            equipment?.State?.LeftRuntime?.Tick(delta,controlled);
            if (owner.StateMovement?.IsSideView == true && TryGetComponent<SideViewDiveMount>(out var diveMount))
                diveMount.TickSource(delta, controlled);
            foreach(var run in runs)
            {
                var controlValid=run.Context.requestSource==CharacterActionSource.Companion?!owner.GetComponent<CharacterInputHandler>().HasPlayerControl:owner.GetComponent<CharacterInputHandler>().HasPlayerControl;
                if (run.Ended) continue;
                if(run.Context.lifeGeneration!=owner.LifeGeneration||!run.Context.source.IsAvailable||!owner.CanSimulateIntent||!controlValid)
                {
                    if (run.Context.isBasicBehavior) CancelBasicBehavior(run, "来源或控制已变更");
                    else run.Cancel();
                    if(run.Context.definition.executor.UsesBodyAction)owner.CancelOwnedMainAction(run.Context.id,"ability-source-invalid");
                    continue;
                }
                if (run.Context.isBasicBehavior && !run.Context.CanContinueBehavior)
                {
                    CancelBasicBehavior(run, "接段资格失效或窗口已过期");
                    if (run.Context.definition.executor.ControlsBasicPhases)
                        owner.CancelOwnedMainAction(run.Context.id, "basic-behavior-invalid");
                    continue;
                }
                run.Tick(delta,Held(run));
            }
            deliveries.Tick(delta);
            if(iceWorld!=null){EnsureIceWorld();iceWorld?.Tick(delta);}TickRocketMarks();
            ReleaseEndedRuns();
            foreach(var binding in bindings)
            {
                if(binding.source.IsAvailable)binding.executor?.TickSource(owner,binding.source);
                else binding.executor?.StopSource(binding.source);
            }
        }
        private void ReleaseEndedRuns()
        {
            foreach(var run in runs.Where(r=>r.Ended))
            {
                var context = run.Context;
                if (!context.definition.executor.UsesBodyAction) context.impactRun?.End();
                runGestures.Remove(context.id);
                contactRoutes.Remove(context.id);
                context.NotifyFeedback("end");
                owner.Vitals?.Recovery?.ReleaseParent(context.id);
                context.source.CancelReservation();
                stamina?.CancelReservation(context.releasePaymentId);
                if (!context.isBasicBehavior) owner.EndActionExposure(context.id);
                else deliveries.CancelParentFlights(context.id);
                deliveries.CompleteParent(context.id);
            }
            runs.RemoveAll(r=>r.Ended);
            if (contactRoutes.Count == 0) CombatContactGateway.Resolved -= RouteBehaviorContact;
        }
        private void Emit(AbilityRunContext context,AbilityEmission emission)
        {
            var release = context.FrozenBasicRelease;
            context.TryDeliver(emission, context.definition.delivery, context.definition.damageChannel,
                release == null ? context.definition.posture[emission.Index] : (float)release.PostureImpact);
        }

        private bool EmitDelivery(AbilityRunContext context,AbilityEmission emission,DeliveryParameters delivery,string channel,
            float posture, Action<Vector3> flightPosition, Vector3? origin)
        {
            if (delivery == null || (context.isBasicBehavior && (context.FrozenBasicRelease == null || !context.CanContinueBehavior)) ||
                !CommitSource(context)) return false;
            var release = context.FrozenBasicRelease;
            var power=release == null ? context.effects.Damage(channel,emission.Damage) : release.Damage;
            if(release == null && channel=="ranged-shot")
            {
                var critical=context.shot.CriticalSource==null?1:2.25;
                power=(power+emission.Damage*(context.shot.DamageMultiplier/critical-1))*critical;
            }
            var damage=Mathf.RoundToInt((float)power);
            // 仅新投递取当前政策；盾冲/火箭跃击按受理方向与落点执行，已发射弹体不追溯转弯。
            bool frozen=context.requestSource!=CharacterActionSource.Player||!owner.HasPlayerInput||
                runs.Any(r=>ReferenceEquals(r.Context,context)&&r is ICharacterMotionOverride);
            var direction=release == null ? owner.DataBus.ResolveDeliveryDirection(context.direction,frozen) : context.BasicReleaseDirection;
            var landing=context.landing;
            if(release == null && !frozen&&owner.DataBus.UsesMovementAim)
            {
                var offset=DeliveryPlaneDelta(context.landing-context.acceptedPosition);
                landing=owner.transform.position+direction*offset.magnitude;
                if (owner.StateMovement?.IsSideView == true) landing.z=context.landing.z;
                else landing.y=context.landing.y;
            }
            // 实际投递可覆写定义模式（例如同一弹仓的普通弹与迫击弹），回调只读这次投递的冻结身份。
            var definitionId=context.definition.id;var sourceInstanceId=context.source.InstanceId;
            var requestSource=context.requestSource.ToString();var operation=context.operation.ToString();var deliveryMode=delivery.mode.ToString();
            var releaseOrigin = origin ?? owner.transform.position;
            var emitted=deliveries.Emit(owner.Vitals,context.id,emission.Index,delivery,damage,posture,
                releaseOrigin,direction,landing,()=>this!=null&&isActiveAndEnabled&&owner!=null&&owner.IsAlive&&owner.LifeGeneration==context.lifeGeneration &&
                    (!context.isBasicBehavior || (context.source.IsAvailable && context.CanContinueBehavior)),
                receipts=>{LastResult="接触 "+receipts.Count+" #"+context.id.ToString("N");context.onResolved?.Invoke(emission.Index,channel,receipts);
                    PublishFeedback(new AbilityFeedbackFact(context.id,definitionId,sourceInstanceId,receipts.Any(r=>r.Reason==HitReason.Applied)?"hit":"miss",landing,
                        emission.Index,channel,deliveryMode,requestSource,operation));},context.projectileSprite,context.projectileScale,context.definition.reclaimBudget,context.definition.reclaimRate,
                basicAttackStage: context.basicStage, hitStop: release?.HitStop ?? context.hitStop, channel: channel,
                bindRelease: context.impactRun == null ? null : context.impactRun.Bind,
                preparedRelease: release, flightPosition: flightPosition, explicitFlightOrigin: origin);
            if (emitted)
            {
                EmittedCount++;
                if (context.isBasicBehavior) owner.StateArbitrator.Combat.ObserveBehaviorRelease(context.id);
                if (context.OpensSwitchLink)
                    owner.StateArbitrator.Combat.RecordOptInRelease(context.SwitchLinkIdentity, context.id);
                PublishFeedback(new AbilityFeedbackFact(context.id,definitionId,sourceInstanceId,"release",releaseOrigin,
                    emission.Index,channel,deliveryMode,requestSource,operation,direction));
            }
            return emitted;
        }
        private void PublishFeedback(AbilityFeedbackFact fact)
        {
            // 保留旧Feedback先于新观察口的顺序；单个表现观察者失败不得阻断其他观察者或能力结算。
            var legacy=Feedback;
            if(legacy!=null)foreach(Action<Guid,string,Vector3> observer in legacy.GetInvocationList())
                try{observer(fact.ExecutionId,fact.Kind,fact.Position);}catch(Exception error){Debug.LogWarning("CharacterAbilities旧反馈观察者异常："+error,this);}
            var observed=FeedbackObserved;
            if(observed!=null)foreach(Action<AbilityFeedbackFact> observer in observed.GetInvocationList())
                try{observer(fact);}catch(Exception error){Debug.LogWarning("CharacterAbilities事实观察者异常："+error,this);}
        }
        private bool CommitSource(AbilityRunContext context)
        {
            if(!context.source.IsAvailable)return false;
            if(!context.SourceCommitted)
            {
                if(!owner.UsesActionPosture&&context.definition.releaseCost>0)
                {if(!stamina.CommitReserved(context.releasePaymentId,owner.SimulationTime,()=>context.source.CommitRelease(context.id),"ability-release"))return false;}
                else if(!context.source.CommitRelease(context.id))return false;
                context.MarkSourceCommitted();
            }
            return true;
        }
        public void CancelPending(string reason)
        {
            foreach(var run in runs)
            {
                run.Context.impactRun?.End();
                if (run.Context.isBasicBehavior) CancelBasicBehavior(run, reason);
                else
                {
                    if (!run.Ended) run.Context.NotifyFeedback("cancel");
                    run.Cancel();
                }
                stamina?.CancelReservation(run.Context.releasePaymentId);
                owner?.EndActionExposure(run.Context.id);
            }
            foreach(var binding in bindings)binding.executor?.StopSource(binding.source);
        }
        private void OnDisable()
        {if(owner!=null)foreach(var run in runs)if(run.Context.definition.executor.UsesBodyAction)owner.CancelOwnedMainAction(run.Context.id,"ability-disabled");CancelPending("disabled");equipment?.State?.RightRuntime.ShotEnhancements.Clear();deliveries.Clear();iceWorld?.Dispose();iceWorld=null;rocketMarks.Clear();rocketDirectReadyAt.Clear();if(owner!=null)ReleaseEndedRuns();}
    }
}
