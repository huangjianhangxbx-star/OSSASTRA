using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;

namespace Ossastra.WorldRendering.SideView
{
    public sealed partial class SideViewOSLightControls
    {
        private SideViewAirDiagnostics airDiagnostics;
        private bool airDiagnosticsExpanded;
        private readonly List<SideViewAirDiagnostics.LocalArea> opticalAreas = new();
        private bool showAirOutline, airCameraFocused, airOwnsCameraHold, airWasInspecting;
        private Vector3 airOriginalCameraPosition;

        public bool SetLocalAtmosphereComparison(bool showAirCards, bool includeLinkedLamps)
        {
            var state = FindLocalAtmosphereDiagnostics();
            if (state == null) return false;
            state.SetChannels(showAirCards, includeLinkedLamps);
            return true;
        }

        private void RestoreLocalAtmosphereComparison()
        {
            if (airDiagnostics != null) airDiagnostics.Restore();
            showAirOutline = false;
            RestoreAirCamera();
        }

        private SideViewAirDiagnostics FindLocalAtmosphereDiagnostics()
        {
            if (!Application.isPlaying || !comparison || !comparison.IsOSLightCandidate) return null;
            var camera = comparison.GetComponent<Camera>();
            var root = comparison.FindAtmosphereRoot(camera);
            if (camera == null || root == null) return null;
            if (airDiagnostics == null && !camera.TryGetComponent(out airDiagnostics))
            {
                airDiagnostics = camera.gameObject.AddComponent<SideViewAirDiagnostics>();
                airDiagnostics.hideFlags = HideFlags.DontSave;
            }
            if (airDiagnostics.Root != root) RestoreLocalAtmosphereComparison();
            airDiagnostics.Bind(root);
            return airDiagnostics;
        }

        private void DrawLook03AirDiagnostics()
        {
            if (GUILayout.Button(airDiagnosticsExpanded ? "▾ 局部氛围对照" : "▸ 局部氛围对照"))
            {
                airDiagnosticsExpanded = !airDiagnosticsExpanded;
                if (!airDiagnosticsExpanded) RestoreLocalAtmosphereComparison();
            }
            if (!airDiagnosticsExpanded) return;
            var state = FindLocalAtmosphereDiagnostics();
            if (state == null)
            {
                GUILayout.Label("这个场景没有启用工坊氛围。");
                return;
            }

            var view = comparison.GetComponent<Camera>();
            var actor = Available ? characters.actors[slot] : null;
            Vector3 foot = actor ? SideViewRenderComparison.PresentedPosition(actor) + Vector3.up * .05f :
                view.transform.position;
            var owner = comparison.LightMapOwner;
            bool worldLamps = owner && owner.UsesAuthoredLampTable(SideViewAceLightGroups.World);
            bool actorLamps = owner && owner.UsesAuthoredLampTable(SideViewAceLightGroups.Character);
            if (airCameraFocused && !held) airCameraFocused = false;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("场景原样"))
            {
                state.SetChannels(true, true);
                state.AirOpacityScale = 1;
            }
            if (GUILayout.Button("只关空气"))
            {
                state.AirOpacityScale = 1;
                state.SetChannels(false, true);
            }
            if (GUILayout.Button("只关联动灯"))
            {
                state.AirOpacityScale = 1;
                state.SetChannels(true, false);
            }
            GUILayout.EndHorizontal();

            bool showAir = GUILayout.Toggle(state.ShowAirCards, "空气画片");
            bool linkedLamps = GUILayout.Toggle(state.IncludeLinkedLamps, "氛围联动灯");
            if (showAir != state.ShowAirCards || linkedLamps != state.IncludeLinkedLamps)
                state.SetChannels(showAir, linkedLamps);

            CollectOpticalAreas(state.Root, view);
            DescribeAirAreas(view, foot, actor != null, opticalAreas, out int airVisible, out int airAtFeet, out var air);
            DescribeAirAreas(view, foot, actor != null, state.LampAreas, out int lampsVisible, out int lampsAtFeet, out var lamp);

            GUILayout.Label($"空气画片 · 视野内 {airVisible} 区" +
                (actor ? $" · 角色脚边 {airAtFeet} 区" : ""));
            if (showAir && airVisible > 0)
                state.AirOpacityScale = Field("空气强度比例", state.AirOpacityScale, 0f, 1f);
            if (airVisible == 0 && air.HasValue)
                GUILayout.Label("当前机位看不到空气画片，可定位最近的作者区域。");

            if (!worldLamps || !actorLamps)
            {
                GUILayout.Label(!worldLamps && !actorLamps ? "当前试灯替代了场景灯。" :
                    !actorLamps ? "当前角色使用试灯，世界仍使用场景灯。" : "当前世界使用试灯，角色仍使用场景灯。");
                if (GUILayout.Button("切回场景灯做对照")) SetLightMode(0);
            }
            else if (!state.HasLampSample)
                GUILayout.Label("等待当前相机的场景灯表。");
            else
                GUILayout.Label($"联动灯 · 视野内 {lampsVisible} 盏 · 本帧灯表 {state.LinkedLamps} 盏" +
                    (actor ? $" · 角色脚边 {lampsAtFeet} 盏" : ""));

            SideViewAirDiagnostics.LocalArea? outlined = null;
            GUILayout.BeginHorizontal();
            using (new GUIEnabledScope(air.HasValue && follow))
            {
                if (GUILayout.Button("定位空气区") && air.HasValue)
                {
                    FocusAirCamera(view, air.Value.Center);
                    showAirOutline = true;
                    outlined = air;
                }
            }
            using (new GUIEnabledScope(lamp.HasValue && follow))
            {
                if (GUILayout.Button("定位联动灯") && lamp.HasValue)
                {
                    FocusAirCamera(view, lamp.Value.Center);
                    showAirOutline = true;
                    outlined = lamp;
                }
            }
            GUILayout.EndHorizontal();
            if (outlined.HasValue) outlineLampArea = outlined.Value.lamp;
            using (new GUIEnabledScope(air.HasValue || lamp.HasValue))
                showAirOutline = GUILayout.Toggle(showAirOutline, "标出影响范围");
            state.ShowArea(showAirOutline ? outlineLampArea ? lamp ?? air : air ?? lamp : null);
            if (showAirOutline)
            {
                var area = outlineLampArea ? lamp ?? air : air ?? lamp;
                if (area.HasValue)
                    GUILayout.Label($"「{area.Value.name}」投影范围，实际强度受透明度和遮挡影响。");
            }

            if (airCameraFocused && GUILayout.Button("回到原机位")) RestoreAirCamera();
            if (GUILayout.Button("恢复场景氛围")) RestoreLocalAtmosphereComparison();
        }

        private bool outlineLampArea;

        private void CollectOpticalAreas(TerrainWorkshopRoot root, Camera view)
        {
            opticalAreas.Clear();
            var atmosphere = root.EffectiveAtmosphere;
            if (atmosphere?.lights == null) return;
            foreach (var light in atmosphere.lights)
            {
                if (light == null || !light.visible || light.shape != TerrainAtmosphereShape.Air ||
                    !(light.size.x > 0 && light.size.y > 0) || !float.IsFinite(light.rotation) ||
                    !float.IsFinite(light.position.x) || !float.IsFinite(light.position.y) ||
                    !float.IsFinite(light.size.x) || !float.IsFinite(light.size.y) ||
                    !SideViewRenderComparison.IsAtmosphereSpaceVisible(root, light.space)) continue;
                float opacity = atmosphere.ResolveLight(light).opacity * SideViewAtmosphereLights.VisibilityMultiplier(root, light);
                if (!(opacity > 0) || !float.IsFinite(opacity)) continue;
                var projection = TerrainAtmosphereRuntime.Plane(root, light.space, view);
                var shape = Matrix4x4.TRS(light.position, Quaternion.Euler(0, 0, light.rotation),
                    new Vector3(light.size.x, light.size.y, 1));
                opticalAreas.Add(new SideViewAirDiagnostics.LocalArea(
                    string.IsNullOrEmpty(light.label) ? light.id : light.label, projection * shape, false, true));
            }
        }

        private static void DescribeAirAreas(Camera view, Vector3 foot, bool hasActor,
            IReadOnlyList<SideViewAirDiagnostics.LocalArea> areas, out int visible, out int atFeet,
            out SideViewAirDiagnostics.LocalArea? nearest)
        {
            visible = atFeet = 0;
            nearest = null;
            float best = float.PositiveInfinity;
            foreach (var area in areas)
            {
                if (area.IsOnScreen(view)) visible++;
                if (hasActor && area.affectsCharacters && area.ContainsProjection(view, foot)) atFeet++;
                float distance = ((Vector2)(area.Center - foot)).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                nearest = area;
            }
        }

        private void FocusAirCamera(Camera view, Vector3 point)
        {
            if (!airCameraFocused)
            {
                airOwnsCameraHold = !held;
                airWasInspecting = inspectingActor;
                airOriginalCameraPosition = view.transform.position;
                HoldCamera();
                if (!held) return;
                airCameraFocused = true;
            }
            inspectingActor = false;
            view.transform.position += Vector3.ProjectOnPlane(point - view.transform.position, view.transform.forward);
        }

        private void RestoreAirCamera()
        {
            if (!airCameraFocused) return;
            airCameraFocused = false;
            if (!held || !follow) return;

            if (airOwnsCameraHold && !comparisonFrozen)
            {
                ReleaseCamera();
                return;
            }

            // A pose comparison started while previewing can finish later and release the same hold.
            if (airOwnsCameraHold) freezeOwnsCamera = true;
            follow.transform.position = airOriginalCameraPosition;
            inspectingActor = airWasInspecting;
        }
    }
}
