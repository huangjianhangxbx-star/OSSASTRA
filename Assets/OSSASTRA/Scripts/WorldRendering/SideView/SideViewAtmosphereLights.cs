/*
 * 功能：把地图自有灯和显式绑定的场景灯接入 D 相机的 ACE 灯表。
 * 边界：派生灯随灯表租约释放；读取外部灯时保留场景原对象和作者配置，不拥有可见光域或灯图。
 */
using System;
using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.WorldRendering.SideView
{
    public sealed class SideViewAtmosphereLights : IDisposable
    {
        private TerrainWorkshopRoot owner;
        private readonly Dictionary<string, SideViewAceLight> derived = new Dictionary<string, SideViewAceLight>(StringComparer.Ordinal);
        private readonly Dictionary<string, SideViewAceLight> sceneSources = new Dictionary<string, SideViewAceLight>(StringComparer.Ordinal);
        private readonly HashSet<string> activeIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> liveIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<SideViewAceLight> replaced = new HashSet<SideViewAceLight>();
        private readonly List<string> retiredIds = new List<string>();
        private readonly List<SideViewAceLight> combined = new List<SideViewAceLight>();
        private readonly List<SideViewAceLight> output = new List<SideViewAceLight>();
        private int lastFrame = -1, nextSourceScan;
        private IReadOnlyList<SideViewAceLight> frameLights;

        internal IReadOnlyList<SideViewAceLight> Compose(Camera camera, SideViewAceLight[] authored)
        {
            if (lastFrame == Time.frameCount && frameLights != null) return frameLights;
            var root = TerrainAtmosphereRuntime.Find(camera);
            if (owner != root)
            {
                Dispose();
                owner = root;
            }

            lastFrame = Time.frameCount;
            var data = root != null ? root.EffectiveAtmosphere : null;
            if (data?.enabled != true || data.lights == null)
            {
                ClearDerived();
                return frameLights = authored;
            }

            // 外部引用按场景作者身份解析。移动相机和角色时只更新投影参数，不重建地形或全场拾取。
            bool needsSources = false;
            foreach (var light in data.lights)
                if (light?.lamp != null && !string.IsNullOrEmpty(light.lamp.externalId))
                {
                    needsSources = true;
                    break;
                }
            if (needsSources && lastFrame >= nextSourceScan)
            {
                IndexSources(root.gameObject.scene, sceneSources);
                nextSourceScan = lastFrame + 60;
            }

            replaced.Clear();
            activeIds.Clear();
            liveIds.Clear();
            combined.Clear();
            var diagnostics = SideViewAirDiagnostics.Find(camera, root);
            bool includeLinkedLamps = diagnostics?.IncludeLinkedLamps != false;
            diagnostics?.BeginLampTable();
            foreach (var effect in data.lights)
            {
                var lamp = effect?.lamp;
                if (lamp == null || lamp.kind == TerrainAtmosphereLampKind.None || string.IsNullOrEmpty(effect.id) ||
                    !activeIds.Add(effect.id)) continue;
                SideViewAceLight source = null;
                if (!string.IsNullOrEmpty(lamp.externalId))
                {
                    sceneSources.TryGetValue(lamp.externalId, out source);
                    if (!SameSource(source, lamp)) source = null;
                }

                bool external = lamp.kind == TerrainAtmosphereLampKind.External;
                if (external)
                {
                    if (source == null || replaced.Contains(source)) continue;
                    if (!lamp.enabled || !source.isActiveAndEnabled)
                    {
                        replaced.Add(source);
                        continue;
                    }
                }
                else if (lamp.kind != TerrainAtmosphereLampKind.Managed || !lamp.enabled) continue;

                Matrix4x4 world;
                if (external && !lamp.followTransform) world = source.transform.localToWorldMatrix;
                else if (!TryMapPose(root, effect, out world)) continue;
                if (!derived.TryGetValue(effect.id, out var proxy) || proxy == null)
                {
                    proxy = CreateDerived(root, effect.id);
                    derived[effect.id] = proxy;
                }
                var visible = data.ResolveLight(effect);
                proxy.ConfigureAtmosphere(effect, visible, external ? source : null, world);
                liveIds.Add(effect.id);
                if (!proxy.HasValidSettings) continue;
                diagnostics?.RecordLampArea(string.IsNullOrEmpty(effect.label) ? effect.id : effect.label, proxy);
                // 合法派生灯仅替代本相机对此源灯的绘制，原对象和其他相机保持原归属。
                if (source != null) replaced.Add(source);
                if (includeLinkedLamps) combined.Add(proxy);
            }
            diagnostics?.RecordLampTable(combined.Count);

            retiredIds.Clear();
            foreach (var pair in derived)
                if (!liveIds.Contains(pair.Key)) retiredIds.Add(pair.Key);
            foreach (var id in retiredIds)
            {
                Release(derived[id]);
                derived.Remove(id);
            }

            if (combined.Count == 0 && replaced.Count == 0) return frameLights = authored;
            output.Clear();
            foreach (var light in authored)
                if (!replaced.Contains(light)) output.Add(light);
            output.AddRange(combined);
            return frameLights = output;
        }

        private static bool TryMapPose(TerrainWorkshopRoot root, TerrainAtmosphereLight effect, out Matrix4x4 world)
        {
            var lamp = effect.lamp;
            var position = lamp.followTransform ? effect.position : lamp.localPosition;
            float rotation = lamp.followTransform ? effect.rotation : lamp.localRotation;
            world = default;
            if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(rotation)) return false;
            world = root.transform.localToWorldMatrix *
                Matrix4x4.TRS(new Vector3(position.x, position.y, 0f), Quaternion.Euler(0f, 0f, rotation), Vector3.one);
            return true;
        }

        private static SideViewAceLight CreateDerived(TerrainWorkshopRoot root, string id)
        {
            var go = new GameObject("氛围派生灯 · " + id);
            SceneManager.MoveGameObjectToScene(go, root.gameObject.scene);
            go.transform.SetParent(root.transform, false);
            go.hideFlags = HideFlags.HideAndDontSave;
            return go.AddComponent<SideViewAceLight>();
        }

        private static bool SameSource(SideViewAceLight light, TerrainAtmosphereLamp reference) => light != null &&
            (string.IsNullOrEmpty(reference.externalScenePath) || light.AtmosphereSourceScene == reference.externalScenePath);

        // 重复的作者 ID 被视为不能核验，不能用任意一个重名对象代替。
        private static void IndexSources(Scene scene, Dictionary<string, SideViewAceLight> index)
        {
            index.Clear();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var source in root.GetComponentsInChildren<SideViewAceLight>(true))
                {
                    var id = source.AtmosphereId;
                    if (!string.IsNullOrEmpty(id)) index[id] = index.ContainsKey(id) ? null : source;
                }
        }

        public static SideViewAceLight FindExternal(TerrainWorkshopRoot root, string id)
        {
            if (root == null || !root.gameObject.scene.IsValid() || string.IsNullOrEmpty(id)) return null;
            SideViewAceLight found = null;
            foreach (var top in root.gameObject.scene.GetRootGameObjects())
                foreach (var source in top.GetComponentsInChildren<SideViewAceLight>(true))
                    if (source.AtmosphereId == id)
                    {
                        if (found != null) return null;
                        found = source;
                    }
            return found;
        }

        public static SideViewAceLight FindExternal(TerrainWorkshopRoot root, TerrainAtmosphereLamp reference)
        {
            if (reference == null) return null;
            var light = FindExternal(root, reference.externalId);
            return SameSource(light, reference) ? light : null;
        }

        public static TerrainAtmosphereLamp Capture(SideViewAceLight light, TerrainWorkshopRoot root = null)
        {
            if (light == null) return null;
            var shape = light.Shape;
            var basis = light.transform.localToWorldMatrix;
            if (root != null) basis = root.transform.worldToLocalMatrix * basis;
            var position = basis.GetColumn(3);
            var horizontal = basis.GetColumn(0);
            return new TerrainAtmosphereLamp
            {
                kind = TerrainAtmosphereLampKind.Managed,
                enabled = light.isActiveAndEnabled,
                externalId = light.AtmosphereId,
                externalScenePath = light.AtmosphereSourceScene,
                groups = light.Groups,
                size = light.Size,
                intensity = light.Intensity,
                falloff = shape.x,
                innerScale = shape.y,
                edgeOffset = shape.z,
                emission = shape.w,
                ambient = light.Ambient,
                bright = light.Bright,
                highlight = light.Highlight,
                mask = light.AuthoredMask,
                localPosition = new Vector2(position.x, position.y),
                localRotation = Mathf.Atan2(horizontal.y, horizontal.x) * Mathf.Rad2Deg
            };
        }

        public static float ResolveBaseIntensity(TerrainWorkshopRoot root, TerrainAtmosphereLight effect)
        {
            var lamp = effect?.lamp;
            if (lamp == null || !lamp.enabled || lamp.kind == TerrainAtmosphereLampKind.None) return 0f;
            if (lamp.kind != TerrainAtmosphereLampKind.External) return lamp.intensity;
            var source = FindExternal(root, lamp);
            return source != null && source.isActiveAndEnabled ? source.Intensity : 0f;
        }

        public static float VisibilityMultiplier(TerrainWorkshopRoot root, TerrainAtmosphereLight effect)
        {
            var lamp = effect?.lamp;
            if (lamp == null || lamp.kind == TerrainAtmosphereLampKind.None || !(lamp.modulationWeight > 0f)) return 1f;
            float ceiling = float.IsFinite(lamp.modulationLimit) ? Mathf.Max(0f, lamp.modulationLimit) : 1f;
            float intensity = ResolveBaseIntensity(root, effect);
            if (!float.IsFinite(intensity)) intensity = 0f;
            // 可见强度读关联灯的原始强度，未使用由光域不透明度派生的灯强，避免反馈。
            return Mathf.Lerp(1f, Mathf.Clamp(intensity, 0f, ceiling), Mathf.Clamp01(lamp.modulationWeight));
        }

        private static void Release(SideViewAceLight light)
        {
            if (light == null) return;
            var go = light.gameObject;
            go.SetActive(false);
            if (Application.isPlaying) Object.Destroy(go);
            else Object.DestroyImmediate(go);
        }

        private void ClearDerived()
        {
            foreach (var light in derived.Values) Release(light);
            derived.Clear();
        }

        public void Dispose()
        {
            ClearDerived();
            lastFrame = -1;
            nextSourceScan = 0;
            frameLights = null;
            owner = null;
            sceneSources.Clear();
            activeIds.Clear();
            liveIds.Clear();
            replaced.Clear();
            retiredIds.Clear();
            output.Clear();
            combined.Clear();
        }
    }
}
