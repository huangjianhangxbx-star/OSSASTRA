using Ossastra.Inventory;
using Ossastra.UserInterface;
using UnityEngine;

namespace Ossastra.Interaction
{
    internal interface IScenePointAction
    {
        string Verb { get; }
        string Prompt { get; }
        InteractionPriority Priority { get; }
        bool CanOffer(InteractionContext context);
        void Bind(SceneInteractable point, InventoryInteraction services);
        InteractionResult Execute(InteractionContext context);
        void Unbind();
    }

    internal sealed class InspectAction : IScenePointAction
    {
        private SceneInteractable point;
        private InventoryView view;
        private SceneInvestigationReader reader;
        public string Verb => "inspect";
        public string Prompt => "调查";
        public InteractionPriority Priority => InteractionPriority.Inspect;
        public bool CanOffer(InteractionContext context) => point != null && view != null && view.isActiveAndEnabled && view.IsPresentationReady;

        public void Bind(SceneInteractable source, InventoryInteraction services)
        {
            point = source;
            view = services.SceneView;
            if (view == null) Debug.LogError("调查点缺少同场背包界面与输入捕获服务。", point);
        }

        public InteractionResult Execute(InteractionContext context)
        {
            var host = InteractionRoot.ForScene(context.Scene);
            if (host == null || !host.isActiveAndEnabled) return InteractionResult.Reject("当前场景的交互根尚未就绪。");
            reader = host.GetComponent<SceneInvestigationReader>();
            if (reader == null) reader = host.gameObject.AddComponent<SceneInvestigationReader>();
            return reader.Open(point, host, view, context);
        }

        public void Unbind()
        {
            if (reader != null) reader.CloseFor(point);
            point = null;
            view = null;
        }
    }

    internal sealed class FixedPickupAction : IScenePointAction
    {
        private SceneInteractable point;
        private InventorySession inventory;
        private InventoryView view;
        private string mapId;
        private bool attempted, registered;
        public string Verb => "pickup";
        public string Prompt => "拾取道具";
        public InteractionPriority Priority => InteractionPriority.FixedPickup;
        private bool Available => registered && inventory != null && inventory.Ready && inventory.CurrentMapId == mapId &&
            inventory.HasFixedPickup(mapId, point.StableId);
        public bool CanOffer(InteractionContext context) => Available && inventory.Coordinator == context.Coordinator &&
            inventory.InReach(context.Actor, point.ContactWorld);

        public void Bind(SceneInteractable source, InventoryInteraction services)
        {
            point = source;
            inventory = services.SceneInventory;
            view = services.SceneView;
            if (inventory == null) { Debug.LogError("固定拾取缺少同场库存服务。", point); return; }
            inventory.Changed += Refresh;
            Refresh();
        }

        internal void Refresh()
        {
            if (!inventory.Ready || !point.HasUniqueId)
            {
                point.SetPickupVisible(false);
                return;
            }
            if (!attempted)
            {
                if (!inventory.CanEditInventory)
                {
                    point.SetPickupVisible(false);
                    point.AwaitEditableInventory();
                    return;
                }
                // 登记可能同步发出 Changed，先占住本次装配。读档未就绪前不播种。
                attempted = true;
                mapId = inventory.CurrentMapId;
                var result = inventory.RegisterFixedPickup(mapId, point.StableId, point.ContactWorld, point.DisplayName, point.Item, point.Quantity);
                registered = result.Ok;
                if (!registered) Debug.LogError(result.Reason, point);
            }
            point.SetPickupVisible(Available);
        }

        public InteractionResult Execute(InteractionContext context)
        {
            if (inventory.Coordinator != context.Coordinator) return InteractionResult.Reject("当前主控不属于此库存会话。");
            var host = InteractionRoot.ForScene(context.Scene);
            if (host == null || !host.isActiveAndEnabled || view == null || !view.IsPresentationReady ||
                view.HasCommerceCapture || view.IsOpen)
                return InteractionResult.Reject("当前无法显示获取道具提示。");
            var receipt = host.GetComponent<ScenePickupReceipt>();
            if (receipt == null) receipt = host.gameObject.AddComponent<ScenePickupReceipt>();
            if (!receipt.Prepare(view)) return InteractionResult.Reject("获取道具提示正在使用。");

            var item = point.Item;
            var icon = point.PickupDisplayIcon;
            int count = point.Quantity;
            var result = inventory.TakeFixedPickup(mapId, point.StableId, context.Actor, context.Revision);
            if (!result.Ok) return InteractionResult.Reject(result.Reason);
            receipt.Show(view, context, item, icon, count);
            return InteractionResult.Success();
        }

        public void Unbind()
        {
            if (inventory != null) inventory.Changed -= Refresh;
        }
    }
}
