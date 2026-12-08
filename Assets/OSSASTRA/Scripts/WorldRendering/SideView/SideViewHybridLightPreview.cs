using System.Collections.Generic;
using Ossastra.EnvironmentSimulation.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.WorldRendering.SideView
{
    // The light state is borrowed only while the hybrid camera culls and renders.
    internal sealed class SideViewHybridLightPreview
    {
        private readonly SideViewHybridLighting owner;
        private readonly List<(Light light, bool enabled, LightShadows shadows, Vector3 position, Quaternion rotation)> originals = new();
        private readonly List<GameObject> sceneRoots = new();

        internal SideViewHybridLightPreview(SideViewHybridLighting owner) => this.owner = owner;

        internal void Subscribe()
        {
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        internal void Unsubscribe()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Restore();
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            var settings = owner.Diagnostics;
            if (!owner.OwnsActiveScene || camera == null || camera.gameObject != owner.gameObject || settings == null) return;
            if (!settings.key || !settings.shadows || settings.keyAngle != Vector3.zero)
                Borrow(owner.keyLight, settings.key, settings.shadows, default, settings.keyAngle);
            if (!settings.fill || !settings.shadows)
                Borrow(owner.directionalFill, settings.fill, settings.shadows, default, default);
            if (settings.local && settings.shadows && settings.localOffset == Vector3.zero) return;
            camera.gameObject.scene.GetRootGameObjects(sceneRoots);
            foreach (var root in sceneRoots)
                foreach (var sky in root.GetComponentsInChildren<EnvironmentSkyBinding>())
                {
                    if (sky.environment == null || sky.environment.gameplayCamera != camera || sky.localLights == null) continue;
                    foreach (var light in sky.localLights)
                        Borrow(light, settings.local, settings.shadows, settings.localOffset, default);
                }
        }

        private void Borrow(Light light, bool active, bool shadows, Vector3 offset, Vector3 angle)
        {
            if (light == null || light.gameObject.scene != owner.gameObject.scene) return;
            foreach (var saved in originals)
                if (saved.light == light) return;
            Transform transform = light.transform;
            originals.Add((light, light.enabled, light.shadows, transform.position, transform.rotation));
            if (!active) light.enabled = false;
            if (!shadows) light.shadows = LightShadows.None;
            if (offset != Vector3.zero) transform.position += offset;
            if (angle != Vector3.zero) transform.rotation = Quaternion.Euler(angle) * transform.rotation;
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera != null && camera.gameObject == owner.gameObject) Restore();
        }

        private void Restore()
        {
            foreach (var saved in originals)
            {
                if (saved.light == null) continue;
                saved.light.enabled = saved.enabled;
                saved.light.shadows = saved.shadows;
                saved.light.transform.SetPositionAndRotation(saved.position, saved.rotation);
            }
            originals.Clear();
            sceneRoots.Clear();
        }
    }
}
