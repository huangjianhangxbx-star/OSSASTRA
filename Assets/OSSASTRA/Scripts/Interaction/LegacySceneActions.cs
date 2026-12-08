// 已存在的领域只向仲裁器提供选项。每个选项保留原业务的请求与复验。
using System.Linq;
using Ossastra.Characters;
using Ossastra.Commerce.Runtime;
using Ossastra.Crafting;
using Ossastra.Inventory;
using Ossastra.UserInterface;
using UnityEngine;

namespace Ossastra.Interaction
{
    internal static class LegacySceneActions
    {
        internal static void OfferInventory(InventorySession inventory, InventoryView view,
            InteractionContext context, InteractionCandidates candidates)
        {
            foreach (string id in inventory.AccessibleExternal)
            {
                var at = inventory.ContainerPosition(id);
                if (!at.HasValue) continue;
                bool loose = inventory.IsLoosePickup(id);
                candidates.Offer(new InteractionCandidate(id, id, loose ? "pickup" : "open", loose ? "拾取" : "打开容器",
                    at.Value, at.Value, loose ? InteractionPriority.LoosePickup : InteractionPriority.Container,
                    current => loose ? TakeLoose(inventory, id) : OpenContainer(inventory, view, id), true));
            }
        }

        private static InteractionResult OpenContainer(InventorySession inventory, InventoryView view, string id)
        {
            if (!inventory.CanAccessContainer(id) || inventory.IsLoosePickup(id))
                return InteractionResult.Reject("容器已不可访问");
            view.OpenExternal(id);
            return view.IsOpen && view.OpenedExternal == id ? InteractionResult.Success() : InteractionResult.Reject("容器当前不可打开");
        }

        private static InteractionResult TakeLoose(InventorySession inventory, string id)
        {
            if (!inventory.CanAccessContainer(id) || !inventory.IsLoosePickup(id)) return InteractionResult.Reject("散落物已不可访问");
            var item = inventory.Ledger.Items.FirstOrDefault(value => value.Location.ContainerId == id);
            if (item == null) return InteractionResult.Reject("散落物已取走");
            var result = inventory.Move(inventory.Ledger.Plan(item.Id, "team"));
            if (!result.Ok) return InteractionResult.Reject(result.Reason);
            inventory.ReclaimEmptyGround();
            return InteractionResult.Success("已拾取 " + inventory.Definition(item.DefinitionId).displayName);
        }

        internal static void OfferCommerce(CommerceService commerce, InteractionContext context, InteractionCandidates candidates)
        {
            var merchant = commerce != null ? commerce.NearestTarget() : null;
            if (merchant == null || merchant.gameObject.scene != context.Scene) return;
            var at = merchant.transform.position;
            candidates.Offer(new InteractionCandidate(merchant, merchant.Id, "trade", merchant.displayName, at, at,
                InteractionPriority.Merchant, c => commerce.OpenRole(merchant) ? InteractionResult.Success() :
                    InteractionResult.Reject("商人当前不可交互"), true));
        }

        internal static void OfferCrafting(CraftingRoot crafting, InteractionContext context, InteractionCandidates candidates)
        {
            var station = crafting != null ? crafting.NearestTarget() : null;
            if (station == null || station.gameObject.scene != context.Scene) return;
            candidates.Offer(new InteractionCandidate(station, station.instanceId, "craft", station.definition.displayName,
                station.Anchor, station.Anchor, InteractionPriority.Station, c => crafting.Open(station) ?
                    InteractionResult.Success() : InteractionResult.Reject("工位当前不可访问"), true));
        }

        internal static void OfferCampfire(PrototypeCampfire fire, HealingBottleService healing, InteractionContext context,
            InteractionCandidates candidates)
        {
            if (fire == null || fire.gameObject.scene != context.Scene || !fire.CanRefill(healing)) return;
            var at = fire.transform.position;
            candidates.Offer(new InteractionCandidate(fire, "campfire", "refill", "篝火补给", at, at, InteractionPriority.Campfire,
                c => healing.TryRefill(fire) ? InteractionResult.Success(healing.LastResult) : InteractionResult.Reject(healing.LastResult), true));
        }
    }
}
