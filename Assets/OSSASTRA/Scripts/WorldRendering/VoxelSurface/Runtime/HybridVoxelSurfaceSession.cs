/* 将岩洞三维输出接到既有比较会话。地编拥有实例，比较组件独占运行材质。 */
using System;
using System.Collections.Generic;
using Ossastra.EnvironmentSimulation;
using Ossastra.SideView.TerrainWorkshop;
using Ossastra.WorldRendering.SideView;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ossastra.WorldRendering.VoxelSurface
{
    [DefaultExecutionOrder(100), DisallowMultipleComponent, RequireComponent(typeof(VoxelSurfaceComparison))]
    public sealed class HybridVoxelSurfaceSession : MonoBehaviour
    {
        [SerializeField] public string managedSceneGuid;
        public VoxelSurfaceComparison comparison;
        public EnvironmentRoot environment;
        public VoxelSurfaceLookSO referenceLook;
        public VoxelSurfaceLookSO defaultTarget;
        private readonly Dictionary<MeshRenderer, VoxelSurfaceComparison.Binding> known = new();
        private readonly List<VoxelSurfaceComparison.Binding> currentBindings = new();
        private uint scannedVersion;
        private bool started;
        private string cleanState;
        private HybridVoxelLightingSettings startingEnvironment, lightSession;
        private DayCycleProfileSO dayClone, daySource;
        public static event Action<HybridVoxelSurfaceSession> Deactivated;

        public HybridVoxelLightingSettings Lighting => lightSession?.Clone();
        public string PresetLabel { get; private set; } = "等待三维图层";
        public bool HasUnsavedChanges => started && cleanState != CurrentFingerprint();
        public bool LightContextReady => LightBridge != null && LightBridge.LastLightContextFrame >= 0;
        public SideViewHybridLighting LightBridge => comparison?.lightContextCamera != null
            ? comparison.lightContextCamera.GetComponent<SideViewHybridLighting>() : null;

        public bool OwnsActiveScene => isActiveAndEnabled && gameObject.scene == SceneManager.GetActiveScene()
            && comparison != null && comparison.isActiveAndEnabled && comparison.gameObject.scene == gameObject.scene
            && comparison.lightContextCamera != null && comparison.lightContextCamera.gameObject.scene == gameObject.scene
            && environment != null && environment.gameObject.scene == gameObject.scene
            && environment.gameplayCamera == comparison.lightContextCamera && LightBridge?.OwnsActiveScene == true;

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            SceneManager.activeSceneChanged += ActiveSceneChanged;
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || !OwnsActiveScene) return;
            if (!started || TerrainMeshInstance.ActiveVersion != scannedVersion) RefreshRegisteredMeshes();
            if (started || comparison.BindingCount == 0) return;
            startingEnvironment = HybridVoxelLightingSettings.Read(environment);
            var startup = defaultTarget != null && defaultTarget.hybridIsDefault ? defaultTarget : referenceLook;
            started = true;
            if (!ApplyPreset(startup) && startup != referenceLook) ApplyPreset(referenceLook);
        }

        public bool RestoreReference() => ApplyPreset(referenceLook);

        public bool ApplyPreset(VoxelSurfaceLookSO look)
        {
            if (!Application.isPlaying || !OwnsActiveScene || look == null || look.hybridLighting?.dayCycle == null ||
                (look != referenceLook && look != defaultTarget && look != comparison.saveLookTarget)) return false;
            if (!comparison.ApplyLook(look)) return false;
            SetLighting(look.hybridLighting);
            PresetLabel = look == referenceLook ? "本场冷蓝参考预设" : look == defaultTarget ? "本场已存默认" : "本场已存候选";
            cleanState = CurrentFingerprint();
            return true;
        }

        public void SetLighting(HybridVoxelLightingSettings value)
        {
            if (!Application.isPlaying || !OwnsActiveScene || value?.dayCycle == null) return;
            if (dayClone == null || daySource != value.dayCycle)
            {
                var previous = dayClone;
                daySource = value.dayCycle;
                dayClone = Instantiate(daySource);
                dayClone.hideFlags = HideFlags.HideAndDontSave;
                if (previous != null) Destroy(previous);
            }
            lightSession = value.Clone();
            lightSession.Apply(environment, dayClone);
        }

        public VoxelSurfaceLookSnapshot CaptureLook()
        {
            var snapshot = comparison.ExportLookSession();
            if (snapshot == null && referenceLook != null)
            {
                snapshot = new VoxelSurfaceLookSnapshot { label = "本场冷蓝候选", settings = comparison.ExportSessionSettings(),
                    materials = referenceLook.materials };
            }
            if (snapshot == null || lightSession == null) return null;
            snapshot.label = "本场冷蓝候选";
            snapshot.hybridLighting = lightSession.Clone();
            return snapshot;
        }

        public void CandidateSaved()
        {
            cleanState = CurrentFingerprint();
            PresetLabel = "本场已存候选";
        }

        public void RefreshRegisteredMeshes()
        {
            if (!Application.isPlaying || !OwnsActiveScene) return;
            scannedVersion = TerrainMeshInstance.ActiveVersion;
            currentBindings.Clear();
            bool changed = false;
            foreach (var instance in TerrainMeshInstance.ActiveInstances)
            {
                if (instance == null || instance.gameObject.scene != gameObject.scene ||
                    instance.Kind == TerrainLayerKind.Atmosphere) continue;
                foreach (var renderer in instance.Renderers)
                {
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    if (!known.TryGetValue(renderer, out var binding))
                    {
                        var slots = renderer.sharedMaterials;
                        if (slots.Length == 0 || Array.Exists(slots, IsUnsupported) || !Array.Exists(slots, slot => slot != null)) continue;
                        binding = new VoxelSurfaceComparison.Binding
                        {
                            renderer = renderer, original = slots, calibrated = slots, shaped = slots,
                            lightingOnly = true
                        };
                        known.Add(renderer, binding);
                        changed = true;
                    }
                    currentBindings.Add(binding);
                }
            }
            if (!changed && known.Count == currentBindings.Count) return;
            known.Clear();
            foreach (var binding in currentBindings) known[binding.renderer as MeshRenderer] = binding;
            comparison.bindings = currentBindings.ToArray();
            comparison.RefreshParameters();
        }

        private static bool IsUnsupported(Material slot) => slot != null &&
            (slot.shader == null || slot.shader.name != "Ossastra/WorldRendering/VoxelLit");

        private string CurrentFingerprint() =>
            JsonUtility.ToJson(comparison.ExportSessionSettings()) + "|" + JsonUtility.ToJson(lightSession);

        private void ActiveSceneChanged(Scene before, Scene after)
        {
            if (before == gameObject.scene) Release();
        }

        private void OnDisable()
        {
            SceneManager.activeSceneChanged -= ActiveSceneChanged;
            if (!Application.isPlaying) return;
            Deactivated?.Invoke(this);
            Release();
        }

        private void Release()
        {
            if (comparison != null)
            {
                comparison.RestoreOriginal();
                comparison.bindings = Array.Empty<VoxelSurfaceComparison.Binding>();
            }
            if (environment != null && startingEnvironment != null && environment.dayCycle == dayClone)
            {
                environment.dayCycle = startingEnvironment.dayCycle;
                startingEnvironment.ApplyControls(environment);
            }
            if (dayClone != null) Destroy(dayClone);
            dayClone = daySource = null;
            lightSession = startingEnvironment = null;
            started = false;
            known.Clear();
            currentBindings.Clear();
        }
    }
}
