/* 横版地形工具的选用、目标格预览和正式能力适配，挖掘与摆放只由已接受的动作提交。 */
using System;
using System.Collections.Generic;
using System.Linq;
using Ossastra.CharacterCore.Abilities;
using Ossastra.Characters;
using Ossastra.Combat;
using UnityEngine;
using UnityEngine.InputSystem;
using SideViewCharacter = Ossastra.Characters.CharacterRoot;

namespace Ossastra.SideView.TerrainWorkshop
{
    [Serializable]
    public sealed class TerrainToolActorAbility
    {
        public SideViewCharacter actor;
        public AbilityDefinitionSO ability;
    }

    [DisallowMultipleComponent]
    public sealed class TerrainModificationTool : MonoBehaviour
    {
        public RuntimeTerrainStudy terrain;
        public TerrainToolDefinitionSO tool;
        public Camera viewCamera;
        public SideViewCharacter[] actors = Array.Empty<SideViewCharacter>();
        public TerrainToolActorAbility[] actorAbilities = Array.Empty<TerrainToolActorAbility>();
        public bool showControls = true;

        public bool ToolSelected { get; private set; }
        public TerrainPoint? Target { get; private set; }
        public string Status { get; private set; } = "尚未选用工具";
        public int RemainingPlacementUnits { get; private set; }
        public int SuccessfulUses { get; private set; }

        private readonly EquipmentAbilityState toolResources = new EquipmentAbilityState();
        private readonly Dictionary<SideViewCharacter, double> nextUse = new Dictionary<SideViewCharacter, double>();
        private DeviceActionSampler sampler;
        private SideViewCharacter owner;
        private CharacterInputHandler input;
        private Gamepad aimingPad;
        private Vector2 padAim = Vector2.right;
        private int contextEpoch;
        private bool initialized;

        private bool IsReady => terrain != null && terrain.isActiveAndEnabled && terrain.State?.CanModify == true &&
            tool != null && tool.toolId == terrain.State.ToolId;
        private bool ContextAvailable => owner != null && owner.HasPlayerInput && owner.CanSimulateIntent &&
            input != null && !input.InventoryCaptured;
        private Rect Panel => new Rect(Mathf.Max(8, Screen.width - 300), 118, 282, ToolSelected ? 110 : 58);

        private void OnEnable()
        {
            sampler = new DeviceActionSampler();
            InputSystem.onDeviceChange += OnDeviceChange;
            if (!initialized && tool != null)
            {
                RemainingPlacementUnits = Mathf.Max(0, tool.placementUnits);
                initialized = true;
            }
        }

        private void OnDisable()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            sampler?.Dispose();
            input?.RemovePointerRegion(this);
            input = null;
            owner = null;
            aimingPad = null;
            ToolSelected = false;
            InvalidateContext();
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected &&
                change != InputDeviceChange.Disabled) return;
            if (aimingPad == device) aimingPad = null;
            InvalidateContext();
        }

        private void InvalidateContext()
        {
            contextEpoch++;
            Target = null;
            sampler?.Suppress();
        }

        private void Update()
        {
            if (!IsReady)
            {
                input?.RemovePointerRegion(this);
                return;
            }
            var active = Array.Find(actors, actor => actor != null && actor.HasPlayerInput && actor.isActiveAndEnabled);
            if (active != owner)
            {
                input?.RemovePointerRegion(this);
                owner = active;
                input = owner != null ? owner.GetComponent<CharacterInputHandler>() : null;
                aimingPad = null;
                InvalidateContext();
            }
            if (!ContextAvailable)
            {
                InvalidateContext();
                return;
            }
            if (showControls) input.RegisterPointerRegion(this, Panel);
            else input.RemovePointerRegion(this);

            var actions = new[] { tool.select, tool.dig, tool.place, tool.gamepadAim, input.mouseAction };
            if (sampler.Synchronize(actions, input.mouseAction, input.IsPointerBlocked)) InvalidateContext();
            foreach (var device in sampler.Devices)
            {
                if (device.ConsumePress(tool.select, device.Button(tool.select))) Select(device.Device as Gamepad);
                bool dig = device.ConsumePress(tool.dig, device.Button(tool.dig));
                bool place = device.ConsumePress(tool.place, device.Button(tool.place));
                if (!ToolSelected || (!dig && !place)) continue;
                ChangeAimDevice(device.Device as Gamepad);
                UpdatePad(device);
                if (ReadTarget(out var target))
                    Request(target, place ? TerrainModifyOperation.Place : TerrainModifyOperation.Dig, device.Device);
                else Status = "没有可用的地形目标";
                break;
            }
            if (!ToolSelected) return;
            foreach (var device in sampler.Devices) UpdatePad(device);
            Target = ReadTarget(out var position) ? position : (TerrainPoint?)null;
        }

        private void Select(Gamepad pad)
        {
            if (!ContextAvailable) return;
            InvalidateContext();
            aimingPad = pad;
            ToolSelected = !ToolSelected;
            Status = ToolSelected ? "工具已选用" : "工具已收起";
        }

        private void UpdatePad(DeviceActionSampler.DeviceSample device)
        {
            if (!(device.Device is Gamepad pad)) return;
            var direction = device.Vector(tool.gamepadAim);
            if (direction.sqrMagnitude < .12f && aimingPad != pad) return;
            ChangeAimDevice(pad);
            if (direction.sqrMagnitude >= .12f) padAim = direction;
        }

        private void ChangeAimDevice(Gamepad pad)
        {
            if (aimingPad == pad) return;
            aimingPad = pad;
            contextEpoch++;
        }

        private Transform PlaneRoot => terrain.workshop != null ? terrain.workshop.transform : terrain.transform;
        private float CellSize => TerrainScale.Cell(terrain.workshop.map);

        private bool ReadTarget(out TerrainPoint target)
        {
            if (aimingPad != null)
            {
                var local = Origin(owner);
                Vector2 offset = padAim.normalized * (Mathf.Clamp(padAim.magnitude, .3f, 1f) * tool.range / CellSize * .8f);
                target = PointAt(local + offset);
                return true;
            }
            var pointer = sampler.Devices.Where(sample => sample.Device is Pointer &&
                    sample.Action(input.mouseAction)?.controls.Count > 0)
                .OrderByDescending(sample => sample.Time(input.mouseAction)).FirstOrDefault();
            target = default;
            return pointer != null && TryScreenCell(pointer.ReadPointer(), out target);
        }

        public bool TryScreenCell(Vector2 pixel, out TerrainPoint target)
        {
            target = default;
            var camera = viewCamera != null ? viewCamera : Camera.main;
            if (!IsReady || camera == null || input == null || !camera.pixelRect.Contains(pixel) || input.IsPointerBlocked(pixel))
                return false;
            var root = PlaneRoot;
            var plane = new Plane(root.forward, root.position);
            Ray ray = SideViewCameraFollow.GameplayRay(camera, pixel);
            if (!plane.Raycast(ray, out float distance)) return false;
            target = PointAt((Vector2)root.InverseTransformPoint(ray.GetPoint(distance)) / CellSize);
            return true;
        }

        private static TerrainPoint PointAt(Vector2 local) => new TerrainPoint(Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y));

        private Vector2 Origin(SideViewCharacter actor)
        {
            var body = actor.GetComponent<CharacterController>();
            var chest = body != null ? actor.transform.TransformPoint(body.center) : actor.transform.position;
            return (Vector2)PlaneRoot.InverseTransformPoint(chest) / CellSize;
        }

        private Vector3 World(TerrainPoint point) =>
            PlaneRoot.TransformPoint(new Vector3((point.x + .5f) * CellSize, (point.y + .5f) * CellSize));

        private TerrainModifyReason CheckAccess(SideViewCharacter actor, TerrainPoint point, TerrainModifyOperation operation, float range)
        {
            Vector2 origin = Origin(actor);
            if (!TerrainToolTargeting.WithinReach(origin.x, origin.y, point, range / CellSize)) return TerrainModifyReason.OutOfRange;
            if (!TerrainToolTargeting.ClearLine(terrain.State.Snapshot.Current, origin.x, origin.y, point)) return TerrainModifyReason.Obstructed;
            if (operation == TerrainModifyOperation.Place)
            {
                if (RemainingPlacementUnits <= 0) return TerrainModifyReason.NoSupply;
                if (terrain.BlocksPlacement(point)) return TerrainModifyReason.ActorOverlap;
            }
            return TerrainModifyReason.Allowed;
        }

        private void Request(TerrainPoint target, TerrainModifyOperation operation, InputDevice device)
        {
            var state = terrain.State;
            var reason = state.Check(target, operation, point => CheckAccess(owner, point, operation, tool.range));
            if (reason != TerrainModifyReason.Allowed)
            {
                Status = TerrainModificationState.Explain(reason);
                return;
            }
            if (nextUse.TryGetValue(owner, out double ready) && ready > owner.SimulationTime)
            {
                Status = "工具尚未准备好";
                return;
            }
            var ability = actorAbilities.FirstOrDefault(entry => entry != null && entry.actor == owner)?.ability ?? tool.ability;
            if (ability == null || !(ability.executor is TerrainToolExecutorSO) || !(owner.Abilities is CharacterAbilities abilities))
            {
                Status = "当前角色未配置试验工具动作";
                return;
            }
            var source = new Source(this, owner, input, device, target, operation);
            if (!abilities.TryRequestFromSource(ability, source, AbilityOperation.Contextual, CharacterActionSource.Player))
            {
                Status = abilities.LastResult;
                return;
            }
            nextUse[owner] = owner.SimulationTime + Mathf.Max(0, tool.minimumInterval);
            Status = operation == TerrainModifyOperation.Dig ? "挖掘动作进行中" : "铺放动作进行中";
        }

        // 通过已有能力端口保存本次作用的控制代际、工具、目标与地图。放置试验供给只在成功后递减。
        internal sealed class Source : IAbilitySource, IAbilityTargetSource
        {
            internal SideViewCharacter Owner { get; }
            public string OwnerId => Owner.ActorId;
            public string InstanceId { get; }
            public EquipmentAbilityState RuntimeState => port.toolResources;
            public CombatVitals Target => null;
            public Vector3? AimPoint { get; }
            public bool IsAvailable => port != null && port.isActiveAndEnabled && port.IsReady && port.ToolSelected &&
                port.owner == Owner && port.ContextAvailable && input.GestureGeneration == inputGeneration &&
                input.InputSources.AimDeviceId == characterAimDevice &&
                life == Owner.LifeGeneration && control == Owner.ActionControlRevision && port.contextEpoch == epoch &&
                port.terrain.State == state && port.tool == definition && device != null && device.added && device.enabled;

            private readonly TerrainModificationTool port;
            private readonly TerrainModificationState state;
            private readonly TerrainToolDefinitionSO definition;
            private readonly CharacterInputHandler input;
            private readonly InputDevice device;
            private readonly TerrainPoint point;
            private readonly TerrainModifyOperation operation;
            private readonly int life, control, epoch, inputGeneration, revision, characterAimDevice;
            private readonly float range;
            private bool reserved;

            internal Source(TerrainModificationTool port, SideViewCharacter owner, CharacterInputHandler input,
                InputDevice device, TerrainPoint point, TerrainModifyOperation operation)
            {
                this.port = port;
                Owner = owner;
                this.input = input;
                this.device = device;
                this.point = point;
                this.operation = operation;
                definition = port.tool;
                state = port.terrain.State;
                revision = state.Revision;
                life = owner.LifeGeneration;
                control = owner.ActionControlRevision;
                epoch = port.contextEpoch;
                inputGeneration = input.GestureGeneration;
                characterAimDevice = input.InputSources.AimDeviceId;
                range = definition.range;
                InstanceId = state.MapId + ":" + definition.toolId + ":" + owner.ActorId;
                AimPoint = port.World(point);
            }

            public bool TryReserve(Guid transactionId)
            {
                if (reserved || transactionId == Guid.Empty || !IsAvailable) return false;
                reserved = true;
                return true;
            }

            public bool CommitRelease(Guid executionId) => reserved && executionId != Guid.Empty && IsAvailable;
            public void CancelReservation() => reserved = false;

            internal void Release(Guid id, int emission)
            {
                var receipt = state.Submit(new TerrainModificationRequest
                {
                    mapId = state.MapId, toolId = definition.toolId, actionId = id.ToString("N"),
                    revision = revision, effect = emission, operation = operation, points = new[] { point }
                }, candidate => port.CheckAccess(Owner, candidate, operation, range));
                if (receipt.Success)
                {
                    port.SuccessfulUses++;
                    if (operation == TerrainModifyOperation.Place) port.RemainingPlacementUnits--;
                }
                port.Status = receipt.Success ?
                    (operation == TerrainModifyOperation.Dig ? "已挖掘" : "已铺放") + " · " + point :
                    TerrainModificationState.Explain(receipt.Reason);
            }
        }

        private void OnGUI()
        {
            if (!IsReady) return;
            if (showControls)
            {
                GUILayout.BeginArea(Panel, GUI.skin.box);
                if (GUILayout.Button(ToolSelected ? "收起地形工具" : "选用地形工具"))
                    Select(null);
                GUILayout.Label(ToolSelected ? "挖 " + tool.dig.GetBindingDisplayString(0) + " ／ 放 " +
                    tool.place.GetBindingDisplayString(0) + " · 试验余量 " + RemainingPlacementUnits :
                    "选用快捷键 " + tool.select.GetBindingDisplayString(0));
                if (ToolSelected)
                {
                    GUILayout.Label("手柄右杆选格 · " + tool.dig.GetBindingDisplayString(1) + "挖 ／ " +
                        tool.place.GetBindingDisplayString(1) + "放");
                    GUILayout.Label(Status);
                }
                GUILayout.EndArea();
            }
            if (Target.HasValue && Event.current.type == EventType.Repaint) DrawTarget(Target.Value);
        }

        private void DrawTarget(TerrainPoint point)
        {
            var camera = viewCamera != null ? viewCamera : Camera.main;
            if (camera == null) return;
            var state = terrain.State;
            var operation = state.Snapshot.Current.TryGetKit(point, out _) ? TerrainModifyOperation.Dig : TerrainModifyOperation.Place;
            var reason = state.Check(point, operation, cell => CheckAccess(owner, cell, operation, tool.range));
            var low = camera.WorldToScreenPoint(PlaneRoot.TransformPoint(new Vector3(point.x * CellSize, point.y * CellSize)));
            var high = camera.WorldToScreenPoint(PlaneRoot.TransformPoint(new Vector3((point.x + 1) * CellSize, (point.y + 1) * CellSize)));
            if (low.z <= 0 || high.z <= 0) return;
            float x = Mathf.Min(low.x, high.x), y = Screen.height - Mathf.Max(low.y, high.y);
            float width = Mathf.Abs(high.x - low.x), height = Mathf.Abs(high.y - low.y);
            Color previous = GUI.color;
            GUI.color = reason == TerrainModifyReason.Allowed ? new Color(.35f, 1, .8f) : new Color(1, .55f, .29f);
            GUI.DrawTexture(new Rect(x, y, width, 2), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x, y + height - 2, width, 2), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x, y, 2, height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x + width - 2, y, 2, height), Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
