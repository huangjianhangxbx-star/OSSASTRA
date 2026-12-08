/* 功能：登记明确相机的 C 配方及作者灯源，管理相机租约。
 * 边界：不切换渲染方案、不移动作者灯和角色、不持有 GPU 资源。D 方案由本组件回收地图派生灯。 */
using System;
using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.WorldRendering.SideView
{
    [DisallowMultipleComponent]
    public sealed class SideViewAceLighting : MonoBehaviour
    {
        private static readonly Dictionary<Camera, SideViewAceLighting> Owners = new Dictionary<Camera, SideViewAceLighting>();
        internal static event Action<Camera> Released;

        [SerializeField] private Camera gameplayCamera = null;
        [SerializeField] private Shader writer = null;
        [SerializeField] private SideViewAceLightMapFeature rendererFeature = null;
        [SerializeField] private SideViewAceLight[] lights = Array.Empty<SideViewAceLight>();
        [SerializeField, Range(.25f, 1f)] private float resolutionScale = .5f;
        [Sirenix.OdinInspector.LabelText("场景环境底光"), Tooltip("局部灯覆盖越强，环境底光的影响越小。")]
        [SerializeField, ColorUsage(false, true)] private Color worldAmbient = new Color(.4f, .52941179f, .50159097f, 1f);
        [Sirenix.OdinInspector.LabelText("角色环境底光"), Tooltip("局部灯覆盖越强，环境底光的影响越小。")]
        [SerializeField, ColorUsage(false, true)] private Color characterAmbient = new Color(.43075827f, .51886791f, .45895335f, 1f);
        private Camera activeCamera;
        private SideViewRenderComparison comparison;
        private SideViewAtmosphereLights atmosphereLights;

        public int LastLightMapFrame { get; private set; } = -1;
        public int LastDrawCount { get; private set; }
        public int LastEdgeDrawCount { get; private set; }
        public int LastTextureCount { get; private set; }
        public Vector2Int LastTextureSize { get; private set; }
        public Texture AmbientPreview { get; private set; }
        public Texture EdgePreview { get; private set; }
        public Texture EdgeDirectionPreview { get; private set; }
        public bool EdgeMapsReady => EdgePreview != null && EdgeDirectionPreview != null;
        public bool CanUseEdgeMaps
        {
            get
            {
                if (writer == null || !writer.isSupported || !SideViewAceLightMapFeature.SupportsLightMaps) return false;
                var lightMode = new ShaderTagId("LightMode");
                var edgePass = new ShaderTagId("SideViewAceEdgeMaps");
                for (int index = 0; index < writer.passCount; index++)
                    if (writer.FindPassTagValue(index, lightMode) == edgePass) return true;
                return false;
            }
        }
        internal Shader Writer => writer;
        internal float ResolutionScale => resolutionScale;
        // 调参时可临时独听一盏灯。作者灯表及其启用状态始终由场景持有。
        private SideViewAceLight[] previewLights;
        private Color? previewCharacterAmbient;
        private bool keepPreviewWorldLights;
        internal bool UsesAuthoredLampTable(SideViewAceLightGroups group) =>
            previewLights == null || group == SideViewAceLightGroups.World && keepPreviewWorldLights;

        internal IReadOnlyList<SideViewAceLight> LightsFor(SideViewAceLightGroups group)
        {
            var authored = lights ?? Array.Empty<SideViewAceLight>();
            var selection = group == SideViewAceLightGroups.World && keepPreviewWorldLights ? null : previewLights;
            if (comparison == null || !comparison.IsOSLightCandidate)
            {
                ReleaseAtmosphere();
                return selection ?? authored;
            }
            if (selection != null) return selection;
            atmosphereLights ??= new SideViewAtmosphereLights();
            return atmosphereLights.Compose(activeCamera, authored);
        }

        private void ReleaseAtmosphere()
        {
            atmosphereLights?.Dispose();
            atmosphereLights = null;
        }
        internal void SetPreviewLights(SideViewAceLight[] selection, Color? characterAmbient = null, bool keepWorldLights = false)
        {
            previewLights = selection;
            previewCharacterAmbient = characterAmbient;
            keepPreviewWorldLights = keepWorldLights;
        }

        // 绑定校验只接受场景显式登记的作者灯。临时诊断与地图派生灯不成为作者来源。
        public bool IsAuthoredAtmosphereSource(SideViewAceLight lamp) =>
            lamp != null && lights != null && Array.IndexOf(lights, lamp) >= 0;

        internal int CharacterLightsInRange(Vector3 center)
        {
            int count = 0;
            foreach (var lamp in LightsFor(SideViewAceLightGroups.Character))
            {
                if (!lamp || !lamp.isActiveAndEnabled || lamp.Intensity <= 0 ||
                    (lamp.Groups & SideViewAceLightGroups.Character) == 0) continue;
                var uv = lamp.Matrix.inverse.MultiplyPoint3x4(center);
                if (uv.x * uv.x + uv.y * uv.y < .25f) count++;
            }
            return count;
        }
        // ACE maps carry display-encoded color as data in a non-sRGB float RT.
#if UNITY_EDITOR
        public void CopyPreviewAmbientFrom(SideViewAceLighting source)
        {
            worldAmbient = source.worldAmbient;
            characterAmbient = source.characterAmbient;
            resolutionScale = source.resolutionScale;
        }
#endif
        public Color WorldAmbientColor => worldAmbient;
        public Color CharacterAmbientColor => characterAmbient;
        internal Color Ambient(bool character) => character ? previewCharacterAmbient ?? characterAmbient : worldAmbient;

        public bool CanActivate(Camera camera, out string reason) => CanActivate(camera, false, out reason);

        internal bool CanActivate(Camera camera, bool allowMapOnly, out string reason)
        {
            if (camera == null || camera != gameplayCamera || camera.cameraType != CameraType.Game ||
                !isActiveAndEnabled || gameObject.scene != camera.gameObject.scene)
            {
                reason = "C 的光图需要同场景的指定游戏相机。";
                return false;
            }
            if (camera.rect != new Rect(0f, 0f, 1f, 1f) || camera.allowDynamicResolution || camera.stereoEnabled)
            {
                reason = "当前 C 光图仅接受完整 viewport 的非 XR 游戏相机，分辨率由相机实际目标决定。";
                return false;
            }
            if (writer == null || !writer.isSupported || rendererFeature == null || !rendererFeature.isActive ||
                !SideViewAceLightMapFeature.SupportsLightMaps)
            {
                reason = "C 的光图写入 Shader 或四路浮点混合目标不可用。";
                return false;
            }
            var authored = lights ?? Array.Empty<SideViewAceLight>();
            if (!SideViewAceLight.Valid(resolutionScale, .25f, 1f) || !SideViewAceLight.ValidColor(worldAmbient) ||
                !SideViewAceLight.ValidColor(characterAmbient))
            {
                reason = "光图的分辨率或环境底色无效。";
                return false;
            }
            // D 可以只输出环境底色。关闭混合相机的地图氛围不切断角色光图。
            bool hybrid = SideViewHybridLighting.FindActive(camera) != null;
            if (authored.Length == 0 && (!allowMapOnly || !hybrid && TerrainAtmosphereRuntime.Find(camera) == null))
            {
                reason = "场景没有登记作者灯。";
                return false;
            }
            var registered = new HashSet<SideViewAceLight>();
            foreach (var light in authored)
            {
                if (light == null || light.gameObject.scene != camera.gameObject.scene ||
                    !registered.Add(light) || !light.HasValidSettings)
                {
                    reason = "C 的作者灯表包含缺失、重复或无效项。";
                    return false;
                }
            }
            if (Owners.TryGetValue(camera, out var owner) && owner != this)
            {
                reason = "该相机已经绑定另一套 C 光图。";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        public bool TryActivate(Camera camera, out string reason) => TryActivate(camera, false, out reason);

        internal bool TryActivate(Camera camera, bool allowMapOnly, out string reason)
        {
            if (!CanActivate(camera, allowMapOnly, out reason)) return false;
            if (activeCamera != null && activeCamera != camera) Deactivate(activeCamera);
            Owners[camera] = this;
            activeCamera = camera;
            comparison = camera.GetComponent<SideViewRenderComparison>();
            return true;
        }

        public void Deactivate(Camera camera)
        {
            if (ReferenceEquals(camera, null) || !Owners.TryGetValue(camera, out var owner) || owner != this) return;
            SetPreviewLights(null);
            ReleaseAtmosphere();
            Owners.Remove(camera);
            activeCamera = null;
            comparison = null;
            ClearFrame();
            Released?.Invoke(camera);
        }

        internal static bool TryGet(Camera camera, out SideViewAceLighting owner)
        {
            owner = null;
            return camera != null && Owners.TryGetValue(camera, out owner) && owner != null && owner.isActiveAndEnabled;
        }

        internal void RecordFrame(int draws, int edgeDraws, int width, int height, int textures, Texture ambientPreview,
            Texture edgePreview, Texture edgeDirectionPreview)
        {
            LastLightMapFrame = Time.frameCount;
            LastDrawCount = draws;
            LastEdgeDrawCount = edgeDraws;
            LastTextureCount = textures;
            LastTextureSize = new Vector2Int(width, height);
            AmbientPreview = ambientPreview;
            EdgePreview = edgePreview;
            EdgeDirectionPreview = edgeDirectionPreview;
        }

        internal void ClearFrame()
        {
            LastLightMapFrame = -1;
            LastDrawCount = LastEdgeDrawCount = LastTextureCount = 0;
            LastTextureSize = default;
            AmbientPreview = null;
            EdgePreview = EdgeDirectionPreview = null;
        }

        private void OnDisable()
        {
            SetPreviewLights(null);
            Deactivate(activeCamera);
            ReleaseAtmosphere();
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOwners() => Owners.Clear();
    }
}
