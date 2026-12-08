/* 从角色已有的真实 Spine 作用事件提交地形工具事务，不从普攻或动画时长推算挖掘。 */
using System;
using Ossastra.CharacterCore;
using Ossastra.Characters;
using UnityEngine;
using SideViewCharacter = Ossastra.Characters.CharacterRoot;

namespace Ossastra.SideView.TerrainWorkshop
{
    [CreateAssetMenu(menuName = "OSSASTRA/地形工坊/地形工具动作执行器")]
    public sealed class TerrainToolExecutorSO : AbilityExecutorSO
    {
        public override bool UsesBodyAction => true;

        public override void Validate(AbilityDefinitionSO definition)
        {
            if (definition.action == null || definition.releaseCost != 0 || definition.wearOnRelease)
                throw new ArgumentException("地形工具须配置经校准的动作，试验工具不扣装备耐久或释放费用。");
        }

        public override CompiledAbilityExecutor CompileExecutor() => new Executor();

        private sealed class Executor : CompiledAbilityExecutor
        {
            public override bool UsesBodyAction => true;
            public override bool IsAttack => false;
            public override bool StartsCooldownOnAccept => false;
            public override ConfiguredActionSnapshot InitialPhase { get; }

            internal Executor(ConfiguredActionSnapshot initial = null) => InitialPhase = initial;

            public override CompiledAbilityExecutor Prepare(SideViewCharacter owner, IAbilitySource source,
                CharacterAnimationPreparation preparation, ActionDefinitionSO initialAction)
            {
                if (!(source is TerrainModificationTool.Source port) || port.Owner != owner || !port.IsAvailable)
                    throw new ArgumentException("地形工具未选中或当前来源已失效。");
                var animation = owner.FreezeAbilityPhase(initialAction, preparation);
                if (!animation.Timeline.EventDriven)
                    throw new ArgumentException("此动作尚未配置正式 Spine 作用事件。");
                return new Executor(animation);
            }

            public override AbilityRun CreateRun(AbilityRunContext context) => new Run(context);
        }

        private sealed class Run : AbilityRun
        {
            private readonly TerrainModificationTool.Source source;
            private bool attempted;

            internal Run(AbilityRunContext context) : base(context)
            {
                source = (TerrainModificationTool.Source)context.source;
                context.owner.ActionObserved += Observe;
            }

            private void Observe(ActionFact fact)
            {
                if (Ended || fact.ActionId != Context.id) return;
                if (fact.Kind == ActionFactKind.Finished || fact.Kind == ActionFactKind.Cancelled)
                {
                    Cancel();
                    return;
                }
                if (fact.Kind != ActionFactKind.Released || fact.Release == null || attempted) return;
                attempted = true;
                if (Context.TryCommitSource())
                    source.Release(Context.id, fact.Release.EmissionIndex);
            }

            public override void Tick(float delta, bool held)
            {
                if (Ended || attempted || source.IsAvailable) return;
                Cancel();
                Context.owner.CancelOwnedMainAction(Context.id, "terrain-tool-context-changed");
            }

            public override void Cancel()
            {
                Context.owner.ActionObserved -= Observe;
                base.Cancel();
            }
        }
    }
}
