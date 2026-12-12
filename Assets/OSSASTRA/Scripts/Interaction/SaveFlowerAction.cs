// 普通交互负责仲裁与提示，地图存档服务确认结果，蓝花表现独立播完演出。
using System;
using System.Threading.Tasks;
using Ossastra.Commerce.Runtime;
using Ossastra.Inventory;
using Ossastra.SideView.Slice;
using UnityEngine;

namespace Ossastra.Interaction
{
    internal sealed class SaveFlowerAction : IScenePointAction
    {
        private SceneInteractable point;
        private SaveFlowerView view;
        private CommerceService commerce;
        private bool restored;
        private bool saving;

        public string Verb => "save-flower";
        public string Prompt => commerce != null && commerce.IsMapPreview ? "试玩激活" : "存档";
        public InteractionPriority Priority => InteractionPriority.Mechanism;

        public void Bind(SceneInteractable source, InventoryInteraction services)
        {
            point = source;
            view = source.GetComponent<SaveFlowerView>();
            commerce = FormalSideViewScene.FindActive<CommerceService>(source.gameObject.scene);
            if (commerce == null || services.SceneInventory == null || commerce.inventory != services.SceneInventory)
            {
                Debug.LogError("蓝花存档点需要与交互根共用同一库存会话的地图存档服务。", point);
                commerce = null;
                return;
            }
            Refresh();
        }

        // 库存首次 Changed 早于 OnInventoryReady。由交互点在服务就绪后同步一次。
        internal void Refresh()
        {
            if (restored || commerce == null || view == null || point == null) return;
            if (!commerce.CanSaveFlower || !point.HasUniqueId || view.IsPlaying)
            {
                point.AwaitFlowerRestore();
                return;
            }
            view.Restore(commerce.IsFlowerActive(point.StableId));
            restored = true;
        }

        public bool CanOffer(InteractionContext context) => !saving && restored &&
            view != null && view.isActiveAndEnabled && !view.IsPlaying &&
            commerce != null && commerce.CanSaveFlower && commerce.inventory.Coordinator == context.Coordinator;

        public InteractionResult Execute(InteractionContext context)
        {
            var root = InteractionRoot.ForScene(context.Scene);
            if (root == null || !root.isActiveAndEnabled || !CanOffer(context))
                return InteractionResult.Reject("当前无法使用蓝花存档点。");
            saving = true;
            view.Begin(commerce.IsFlowerActive(point.StableId));
            _ = SaveAsync(root);
            return InteractionResult.Success();
        }

        private async Task SaveAsync(InteractionRoot root)
        {
            bool success = false;
            try
            {
                success = await commerce.SaveFlowerAsync(point.StableId);
            }
            catch (Exception error)
            {
                Debug.LogException(error, point);
            }
            finally
            {
                saving = false;
            }

            // 等待写盘期间可能卸载地图、停用或重新绑定该交互点。
            if (point == null || view == null || commerce == null) return;
            view.Resolve(success);
            if (root == null || !root.isActiveAndEnabled || root != InteractionRoot.ForScene(point.gameObject.scene)) return;
            if (!success) root.Feedback("存档失败，请再次尝试。");
            else if (commerce.IsMapPreview) root.Feedback("仅本次试玩生效，未写入存档。");
        }

        public void Unbind()
        {
            // 旧请求的回调不能确认新绑定。清掉未确认的等待，再启用时从存档服务读取。
            if (saving && view != null) view.Resolve(false);
            restored = false;
            point = null;
            view = null;
            commerce = null;
        }
    }
}
