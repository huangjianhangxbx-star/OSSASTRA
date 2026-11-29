/* 脚本：InventoryInteraction
 * 功能：唯一交互输入上下文；明确类型的散落物优先（手动丢弃/自然奖励），其余从商人、合法容器与篝火中选最近项。
 * 边界：一次按键只提交一个命令；专属伙伴输入只开窗，现有举动键负责打开普通目标和确认。
 * 协作：距离/LOS/容量仍由会话服务复验，篝火沿原服务，旧场原输入不变。
 */
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Ossastra.Characters;
using Ossastra.UserInterface;
using Ossastra.Commerce.Runtime;
using Ossastra.Commerce.Presentation;
using Ossastra.Crafting;
using Ossastra.SideView.Slice;
namespace Ossastra.Inventory
{
    public sealed class InventoryInteraction:MonoBehaviour
    {
        [SerializeField] private InventorySession session;
        [SerializeField] private InventoryView view;
        [SerializeField] private PrototypeCampfire campfire;
        [SerializeField] private HealingBottleService healing;
        [SerializeField] private CommerceService commerce;
        [SerializeField] private CommerceUIRoot commerceUi;
        [Header("可选合成根 / 同一交互Action，不新增F")]
        [SerializeField] private CraftingRoot crafting;
        [SerializeField] private SVSliceWorldInteractable[] sliceTargets = System.Array.Empty<SVSliceWorldInteractable>();
        public InputAction interactAction=new InputAction("InventoryInteract",InputActionType.Button,"<Keyboard>/f");
        private bool focused=true;
        private readonly DeviceActionSampler sampler=new DeviceActionSampler();
        public readonly struct Focus
        {
            public readonly object Target;
            public readonly Vector3 WorldAnchor;
            public readonly string Text;

            internal Focus(object target, Vector3 worldAnchor, string text)
            {
                Target = target;
                WorldAnchor = worldAnchor;
                Text = text;
            }
        }

        private Focus currentFocus, partnerFocus;
        private CharacterInputHandler focusInput;
        public string Prompt => currentFocus.Text ?? string.Empty;
        public CharacterControlCoordinator Coordinator => session != null ? session.Coordinator : null;

        public void BindCommerce(CommerceService service, CommerceUIRoot window)
        {
            commerce = service;
            commerceUi = window;
        }

        private bool HasFocusContext => isActiveAndEnabled && focused && session != null && session.Ready &&
            focusInput != null && focusInput.HasPlayerInput && !focusInput.InventoryCaptured && Coordinator != null &&
            Coordinator.Current != null && Coordinator.Current.gameObject == focusInput.gameObject;

        public bool TryGetFocus(out Focus value)
        {
            value = currentFocus;
            if (!HasFocusContext) return false;
            if (value.Target is SVSliceWorldInteractable target && (target == null || !target.isActiveAndEnabled))
                return false;
            return value.Target != null && !string.IsNullOrEmpty(value.Text);
        }

        public bool TryGetPartnerFocus(out Focus value)
        {
            value = partnerFocus;
            return HasFocusContext && value.Target is CharacterRoot other && other != null && other.isActiveAndEnabled;
        }

        public InputAction PartnerPromptAction => focusInput != null ? focusInput.inputLayout?.partnerInteract : null;

        public InputAction PromptAction => focusInput != null && focusInput.UsesPostureInputRouting
            ? focusInput.inputLayout.interact : interactAction;

        public InputAction PromptDirectionalAction => focusInput != null && focusInput.UsesPostureInputRouting
            ? focusInput.movementAction : null;

        private void OnEnable(){interactAction.Enable();sampler.Suppress();}
        private void Start(){if(campfire!=null)campfire.SetContextOwner(this);}
        private void Update()
        {
            currentFocus = partnerFocus = default;
            focusInput = null;
            if(session==null||!session.Ready||view==null)return;
            var actor=session.Coordinator.Current;
            if(actor==null||!focused){sampler.Suppress();return;}
            var input = actor.GetComponent<CharacterInputHandler>();
            if (input == null) { sampler.Suppress(); return; }
            var layout = input.inputLayout;
            if (commerceUi != null) commerceUi.SetInteractionBinding(input.UsesPostureInputRouting ? layout.interact : interactAction);
            bool commerceOpen = commerceUi != null && commerceUi.IsOpen;
            bool craftingOpen = crafting != null && crafting.userInterface != null && crafting.userInterface.IsOpen;
            bool windowOwnsInteraction = commerceOpen || craftingOpen;
            bool pressed;
            bool partnerPressed = false;
            if (input.UsesPostureInputRouting)
            {
                partnerPressed = input.TryConsumePostureInput(PostureInputCommand.PartnerInteract);
                pressed = input.TryConsumePostureInput(PostureInputCommand.Interact, windowOwnsInteraction) &&
                    (windowOwnsInteraction || !actor.StateArbitrator.Movement.TraversalBlocksAttack);
            }
            else
            {
                sampler.Synchronize(layout==null?new[]{interactAction}:new[]{interactAction}.Concat(layout.ConfiguredActions()),null,null);
                pressed=sampler.Devices.Any(d=>d.Pressed(interactAction)&&!d.ConsumedByComposite(interactAction));
            }
            // 商店捕获会关闭角色玩家源，但不应同时切断这个已打开窗口自己的确认入口。
            if(commerceOpen){if(pressed)commerceUi.TryConfirmInteraction();return;}
            if(craftingOpen){if(pressed)crafting.userInterface.TryConfirmInteraction();return;}
            if(!input.HasPlayerInput||!actor.CanSimulateIntent||EventSystem.current?.currentSelectedGameObject?.GetComponent<InputField>()?.isFocused==true){sampler.Suppress();return;}
            if (input.UsesPostureInputRouting && actor.StateArbitrator.Movement.TraversalBlocksAttack) return;
            focusInput = input;
            if (input.UsesPostureInputRouting && !input.InventoryCaptured && layout.partnerInteract?.bindings.Count > 0 &&
                commerce != null && commerce.TryGetPartnerInteraction(out var other))
            {
                if (partnerPressed && commerce.TryOpenPartnerRole()) return;
                partnerFocus = new Focus(other, other.transform.position, "伙伴交互");
            }
            var nearest=session.AccessibleExternal.OrderBy(id=>Vector3.SqrMagnitude((session.ContainerPosition(id)??actor.transform.position)-actor.transform.position)).ToArray();
            var manual=nearest.FirstOrDefault(id=>session.IsLoosePickup(id));
            var merchant=commerce==null?null:commerce.NearestTarget();
            var merchantDistance=merchant==null?float.PositiveInfinity:(merchant.transform.position-actor.transform.position).sqrMagnitude;
            var containerDistance=nearest.Length==0?float.PositiveInfinity:(session.ContainerPosition(nearest[0]).Value-actor.transform.position).sqrMagnitude;
            var fireAvailable=campfire!=null&&campfire.CanRefill(healing);
            var fireDistance=fireAvailable?(campfire.transform.position-actor.transform.position).sqrMagnitude:float.PositiveInfinity;
            var station=crafting==null?null:crafting.NearestTarget();
            var stationDistance=station==null?float.PositiveInfinity:(station.Anchor-actor.transform.position).sqrMagnitude;
            // 平距时按工位→商人→容器→篝火固定优先；各类内部均按稳定身份排序。
            var useStation=station!=null&&stationDistance<=containerDistance&&stationDistance<=merchantDistance&&stationDistance<=fireDistance;
            var useFire=fireAvailable&&fireDistance<containerDistance&&fireDistance<merchantDistance&&fireDistance<stationDistance;
            var useMerchant=merchant!=null&&merchantDistance<=containerDistance&&merchantDistance<=fireDistance&&merchantDistance<stationDistance;
            var sliceTarget=sliceTargets.Where(target=>target!=null&&target.IsAccessible(actor))
                .OrderBy(target=>(target.transform.position-actor.transform.position).sqrMagnitude).FirstOrDefault();
            var sliceDistance=sliceTarget==null?float.PositiveInfinity:(sliceTarget.transform.position-actor.transform.position).sqrMagnitude;
            var useSlice=sliceTarget!=null&&sliceDistance<stationDistance&&sliceDistance<merchantDistance&&sliceDistance<containerDistance&&sliceDistance<fireDistance;
            if (manual != null)
                currentFocus = new Focus(manual, session.ContainerPosition(manual) ?? actor.transform.position, "拾取");
            else if (useSlice)
                currentFocus = new Focus(sliceTarget, sliceTarget.transform.position, sliceTarget.Prompt);
            else if (useStation)
                currentFocus = new Focus(station, station.Anchor, station.definition.displayName);
            else if (useFire)
                currentFocus = new Focus(campfire, campfire.transform.position, "篝火补给");
            else if (useMerchant)
                currentFocus = new Focus(merchant, merchant.transform.position, merchant.displayName);
            else if (nearest.Length > 0)
                currentFocus = new Focus(nearest[0], session.ContainerPosition(nearest[0]) ?? actor.transform.position, "打开容器");
            if(!pressed)return;
            // 优先散落条目；容器与篝火分支互斥。
            if(manual!=null)
            {
                var item=session.Ledger.Items.FirstOrDefault(i=>i.Location.ContainerId==manual);if(item==null)return;
                var result=session.Move(session.Ledger.Plan(item.Id,"team"));view.Feedback(result.Ok?"已拾取 "+session.Definition(item.DefinitionId).displayName:result.Reason);session.ReclaimEmptyGround();return;
            }
            if(useSlice){sliceTarget.Use(actor);return;}
            if(useStation){crafting.Open(station);return;}
            if(useFire){healing.TryRefill(campfire);view.Feedback(healing.LastResult);return;}
            if(useMerchant){commerce.OpenRole(merchant);return;}
            if(nearest.Length>0){view.OpenExternal(nearest[0]);return;}
        }
        private void OnApplicationFocus(bool value){focused=value;sampler.Suppress();}
        private void OnDisable(){interactAction.Disable();sampler.Dispose();}
        private void OnDestroy(){if(campfire!=null)campfire.SetContextOwner(null);sampler.Dispose();interactAction.Dispose();}
    }
}
