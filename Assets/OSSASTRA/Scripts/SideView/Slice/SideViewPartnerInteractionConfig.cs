/*
 * 正式横版伙伴互动的作者资产，引用现有个人店目录与对话。
 * 角色身份、距离和阻挡复验由 CommerceService 处理。
 */
using Ossastra.Commerce.Presentation;
using Ossastra.Commerce.Runtime;
using UnityEngine;

namespace Ossastra.SideView.Slice
{
    [CreateAssetMenu(menuName = "OSSASTRA/交互/横版伙伴装配")]
    public sealed class SideViewPartnerInteractionConfig : ScriptableObject
    {
        public string protagonistActorId = "temporary-a";
        public string partnerActorId = "temporary-b";
        public string merchantId = "merchant:florecia-personal";
        public string displayName = "芙蕾茜娅";
        public MerchantDefinitionSO merchantDefinition;
        public CommerceDialogueSO dialogue;
        public CharacterPortraitProfile portrait;
        [Min(.1f)] public float horizontalRange = 2.4f;
        [Min(.1f)] public float verticalRange = .7f;
    }
}
