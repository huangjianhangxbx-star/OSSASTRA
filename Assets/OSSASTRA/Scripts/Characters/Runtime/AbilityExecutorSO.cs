/* 脚本：AbilityExecutorSO
 * 功能：定义专职能力行为的扩展位置；SO只负责构建每次执行的独立运行对象。
 * 边界：不在共享SO内保存可变角色状态，不按装备/技能名字集中分支。
 * 协作：来源、动作事务和调度由CharacterAbilities提供；实际投递/结算由实现消费共享Combat合同。
 */
using UnityEngine;
namespace Ossastra.Characters
{
    /// <summary>编译后执行策略；仅含冻结配置，CreateRun为每次接受创建独立状态。</summary>
    public abstract class CompiledAbilityExecutor
    {
        public abstract bool UsesBodyAction {get;}
        public virtual CharacterActionKind ActionKind=>UsesBodyAction?CharacterActionKind.Main:CharacterActionKind.Offhand;
        public virtual bool IsAttack => true;
        public virtual bool SupportsBasicAction => false;
        public virtual bool ControlsBasicPhases => false;
        public virtual CompiledAbilityExecutor Prepare(CharacterRoot owner)=>this;
        public virtual CompiledAbilityExecutor Prepare(CharacterRoot owner,IAbilitySource source)=>Prepare(owner);
        public virtual CompiledAbilityExecutor Prepare(CharacterRoot owner,IAbilitySource source,CharacterAnimationPreparation preparation)=>Prepare(owner,source);
        /// <summary>有多段身体动作的能力可以同时冻结本次请求的初始定义。</summary>
        public virtual CompiledAbilityExecutor Prepare(CharacterRoot owner,IAbilitySource source,CharacterAnimationPreparation preparation,ActionDefinitionSO initialAction)
            =>Prepare(owner,source,preparation);
        public virtual ConfiguredActionSnapshot InitialPhase=>null;
        public virtual Ossastra.Combat.DeliveryParameters AcceptanceDelivery=>null;
        public virtual bool RepeatWhileHeld=>false;
        public virtual bool AllowsCompanionUse=>false;
        public virtual bool UsesMagazine=>false;
        public virtual void TickSource(CharacterRoot owner,IAbilitySource source) { }
        public virtual void StopSource(IAbilitySource source) { }
        /// <summary>接受事务之前检查实际来源payload；不得在检查阶段扣弹或改变装填。</summary>
        public virtual bool CanUseSource(IAbilitySource source)=>true;
        public virtual bool StartsCooldownOnAccept=>true;
        public virtual float AimRange=>0;
        public abstract AbilityRun CreateRun(AbilityRunContext context);
    }
    public abstract class AbilityExecutorSO:ScriptableObject
    {
        public abstract bool UsesBodyAction {get;}
        public abstract void Validate(AbilityDefinitionSO definition);
        public abstract CompiledAbilityExecutor CompileExecutor();
    }
}
