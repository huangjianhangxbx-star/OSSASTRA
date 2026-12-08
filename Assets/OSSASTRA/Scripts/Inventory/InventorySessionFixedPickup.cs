using System;
using System.Collections.Generic;
using System.Linq;
using Ossastra.CharacterCore;
using UnityEngine;

namespace Ossastra.Inventory
{
    using CharacterRoot = Ossastra.Characters.CharacterRoot;
    using ItemDefinitionSO = Ossastra.Characters.ItemDefinitionSO;

    public sealed partial class InventorySession
    {
        private static bool ValidPickupInstance(string id) =>
            !string.IsNullOrWhiteSpace(id) && id.Length <= 128 && id.Trim() == id && id.IndexOf(':') < 0;

        private static string PickupId(string mapId, string stableId) => "pickup:" + mapId + ":" + stableId;

        // 保存空来源的初始配置，用来拒绝误用同一身份的另一个奖励。是否已取只查账本。
        private bool ValidFixedPickupSnapshot(InventoryWorldContainerState row, InventoryLedgerSnapshot ledger)
        {
            var prefix = "pickup:" + row.mapId + ":";
            var definition = Ledger?.Definition(row.rewardDefinitionId);
            if (!row.id.StartsWith(prefix, StringComparison.Ordinal) || !ValidPickupInstance(row.id.Substring(prefix.Length)) ||
                definition == null || row.width != definition.Width || row.height != definition.Height ||
                row.rewardQuantity < 1 || row.rewardQuantity > definition.MaxStack) return false;
            return ledger.items.Where(i => i != null && i.containerId == row.id).All(i =>
                i.definitionId == definition.Id && i.quantity == row.rewardQuantity && i.x == 0 && i.y == 0);
        }

        /// <summary>恢复完成后重连已存在的来源。新实例一次提交来源元数据和一份合法堆叠。</summary>
        public InventoryResult RegisterFixedPickup(string mapId, string stableId, Vector3 contact, string displayName,
            ItemDefinitionSO definition, int quantity)
        {
            if (!Ready || string.IsNullOrWhiteSpace(mapId) || CurrentMapId != mapId || !ValidPickupInstance(stableId) ||
                string.IsNullOrWhiteSpace(displayName) || !Finite(contact.x) || !Finite(contact.y) || !Finite(contact.z))
                return InventoryResult.Reject("固定拾取的地图、实例身份、位置或库存尚未就绪");
            if (definition == null || Definition(definition.definitionId) != definition)
                return InventoryResult.Reject("固定拾取物品未在当前库存目录登记");
            var spec = Ledger.Definition(definition.definitionId);
            if (spec == null || quantity < 1 || quantity > spec.MaxStack)
                return InventoryResult.Reject("固定拾取数量必须为一份合法堆叠");

            string id = PickupId(mapId, stableId);
            if (worldContainers.TryGetValue(id, out var existing))
            {
                if (existing.kind != InventoryWorldContainerKind.FixedPickup || existing.mapId != mapId ||
                    existing.rewardDefinitionId != spec.Id || existing.rewardQuantity != quantity ||
                    existing.width != spec.Width || existing.height != spec.Height)
                    return InventoryResult.Reject("固定拾取身份与已有记录冲突，未重新授予");
                // 作者可移动接触点或改名。两者均不构成新来源。
                if (existing.x != contact.x || existing.y != contact.y || existing.z != contact.z || existing.displayName != displayName)
                {
                    if (!CanEditInventory) return InventoryResult.Reject("库存保存门禁止更新拾取位置");
                    existing.x = contact.x; existing.y = contact.y; existing.z = contact.z; existing.displayName = displayName;
                    NotifyRuntimeChanged();
                }
                return InventoryResult.Success(id);
            }
            if (!CanEditInventory) return InventoryResult.Reject("库存保存门禁止创建固定拾取来源");
            var record = Record(id, mapId, contact, spec.Width, spec.Height, displayName, false);
            record.kind = InventoryWorldContainerKind.FixedPickup;
            record.rewardDefinitionId = spec.Id;
            record.rewardQuantity = quantity;
            var next = new Dictionary<string, InventoryWorldContainerState>(worldContainers, StringComparer.Ordinal) { [id] = record };
            var equipment = definition.equipment == null ? null : new EquipmentItemState(Guid.NewGuid().ToString("N"),
                spec.Id, definition.equipment.offhandKind, 100);
            var result = Ledger.CreateContainerWithItems(new InventoryContainer(id, spec.Width, spec.Height),
                new[] { new InventoryContainerGrant(spec.Id, quantity, equipment) }, () => worldContainers = next);
            if (result.Ok) NotifyRuntimeChanged();
            return result;
        }

        public bool HasFixedPickup(string mapId, string stableId)
        {
            if (!Ready || CurrentMapId != mapId) return false;
            string id = PickupId(mapId, stableId);
            return worldContainers.TryGetValue(id, out var row) && row.kind == InventoryWorldContainerKind.FixedPickup &&
                row.mapId == mapId && Ledger.HasItemsIn(id);
        }

        /// <summary>唯一的固定拾取出口。交互点复验自身资格，库存复验本体、原访问范围及保存门。</summary>
        public InventoryResult TakeFixedPickup(string mapId, string stableId, CharacterRoot actor, int controlRevision)
        {
            if (!HasFixedPickup(mapId, stableId)) return InventoryResult.Reject("此来源不可用或物品已取走");
            string id = PickupId(mapId, stableId);
            var row = worldContainers[id];
            var item = Ledger.Items.First(i => i.Location.ContainerId == id);
            if (item.DefinitionId != row.rewardDefinitionId || item.Quantity != row.rewardQuantity)
                return InventoryResult.Reject("固定拾取内容与登记不一致");
            var result = Ledger.Transfer(Ledger.Plan(item.Id, "team"), move =>
            {
                if (!CanEditInventory) return "库存未就绪或保存故障，暂不可拾取";
                if (actor == null || coordinator.Current != actor || coordinator.ControlRevision != controlRevision ||
                    !actor.CanSimulateIntent || !CanAccessContainer("team")) return "本体或控制权已变化";
                if (CurrentMapId != mapId || !InReach(actor, new Vector3(row.x, row.y, row.z))) return "拾取来源已超距、跨层或受阻";
                return null;
            });
            LastResult = result.Ok ? "已拾取 " + Definition(row.rewardDefinitionId).displayName : result.Reason;
            OnChanged();
            return result;
        }
    }
}
