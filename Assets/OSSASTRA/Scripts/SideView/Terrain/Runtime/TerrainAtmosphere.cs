/* 氛围作者数据与区域解析。世界坐标由工坊根负责，不保存当前镜头或角色状态。 */
using System;
using System.Collections.Generic;
using Ossastra.WorldRendering.SideView;
using UnityEngine;
using UnityEngine.Pool;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainAtmosphereShape { Spot, Beam, Air }
    public enum TerrainAtmosphereSpace { Far, Behind, Front }
    public enum TerrainAtmosphereLampKind { None, Managed, External }

    [Flags]
    public enum TerrainAtmosphereFields
    {
        None = 0, Enabled = 1, Tint = 2, Opacity = 4, Size = 8, Offset = 16, Texture = 32,
        All = Enabled | Tint | Opacity | Size | Offset | Texture
    }

    [Serializable]
    public struct TerrainAtmosphereCompensation
    {
        public bool enabled;
        public Color tint;
        [Range(0, 1)] public float opacity;
        public Vector2 size, offset;
        public Texture2D texture;

        public static TerrainAtmosphereCompensation Default => new TerrainAtmosphereCompensation
        {
            enabled = true, tint = new Color(.850522f, .860294f, .816014f, 1), opacity = .722f,
            size = new Vector2(18.52f, 17.53f), offset = new Vector2(0, -.6f)
        };

        public void Apply(TerrainAtmosphereCompensation from, TerrainAtmosphereFields fields)
        {
            if ((fields & TerrainAtmosphereFields.Enabled) != 0) enabled = from.enabled;
            if ((fields & TerrainAtmosphereFields.Tint) != 0) tint = from.tint;
            if ((fields & TerrainAtmosphereFields.Opacity) != 0) opacity = from.opacity;
            if ((fields & TerrainAtmosphereFields.Size) != 0) size = from.size;
            if ((fields & TerrainAtmosphereFields.Offset) != 0) offset = from.offset;
            if ((fields & TerrainAtmosphereFields.Texture) != 0) texture = from.texture;
        }
    }

    [Serializable]
    public sealed class TerrainAtmosphereRegion
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label = "局部氛围";
        public bool controlsBaseLight;
        public TerrainAtmosphereTheme baseLightPreset;
        [ColorUsage(false,true)] public Color worldBase = Color.white, characterBase = Color.white;
        public Rect bounds = new Rect(-3, -2, 6, 4);
        [Min(0)] public float feather = 1;
        public int priority;
        public TerrainAtmosphereFields overrides = TerrainAtmosphereFields.Tint | TerrainAtmosphereFields.Opacity;
        public TerrainAtmosphereCompensation compensation = TerrainAtmosphereCompensation.Default;

        public float Weight(Vector2 position)
        {
            if (!bounds.Contains(position)) return 0;
            if (feather <= 0) return 1;
            float edge = Mathf.Min(Mathf.Min(position.x - bounds.xMin, bounds.xMax - position.x),
                Mathf.Min(position.y - bounds.yMin, bounds.yMax - position.y));
            return Mathf.SmoothStep(0, 1, edge / feather);
        }

        public TerrainAtmosphereRegion CopyAsNew()
        {
            var copy = (TerrainAtmosphereRegion)MemberwiseClone();
            copy.id = Guid.NewGuid().ToString("N");
            return copy;
        }
    }

    [Serializable]
    public sealed class TerrainAtmosphereLamp
    {
        public TerrainAtmosphereLampKind kind;
        public bool enabled = true;
        public string externalId, externalScenePath;
        public SideViewAceLightGroups groups = SideViewAceLightGroups.Both;
        public Vector2 localPosition;
        public float localRotation;
        public Vector2 size = new Vector2(10, 8);
        [Range(0, 4)] public float intensity = 1;
        public float falloff = 2, innerScale = 1, edgeOffset = 1, emission;
        [ColorUsage(true, true)] public Color ambient = new Color(.95f, .75f, .55f, .8f);
        [ColorUsage(true, true)] public Color bright = new Color(.75f, .47f, .24f, .7f);
        [ColorUsage(true, true)] public Color highlight = new Color(1, .91f, .72f, .85f);
        public Texture2D mask;
        public bool followTransform = true, linkTint, linkSize, linkOpacity;
        [Range(0, 1)] public float modulationWeight;
        [Min(0)] public float modulationLimit = 1;
    }

    [Serializable]
    public sealed class TerrainAtmosphereLight
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label = "世界光斑";
        public string regionId;
        public TerrainAtmosphereFields regionFields = TerrainAtmosphereFields.Tint | TerrainAtmosphereFields.Opacity;
        public TerrainAtmosphereShape shape;
        public TerrainAtmosphereSpace space = TerrainAtmosphereSpace.Behind;
        public Vector2 position, size = new Vector2(8, 6);
        public float rotation;
        [Range(0, 1)] public float opacity = .45f, softness = .65f;
        public Color tint = new Color(.55f, .8f, 1, 1);
        public Texture2D texture, mask;
        public bool visible = true, locked, useCrop;
        public Rect crop;
        public TerrainAtmosphereLamp lamp = new TerrainAtmosphereLamp();

        public TerrainAtmosphereLight CopyAsNew()
        {
            var copy = JsonUtility.FromJson<TerrainAtmosphereLight>(JsonUtility.ToJson(this));
            copy.id = Guid.NewGuid().ToString("N");
            // 复制可见效果时，绑定到原场景灯的实例由作者明确选择，避免两个实例同时控制它。
            if (copy.lamp != null)
            {
                if (copy.lamp.kind == TerrainAtmosphereLampKind.External) copy.lamp.kind = TerrainAtmosphereLampKind.None;
                copy.lamp.externalId = copy.lamp.externalScenePath = null;
            }
            return copy;
        }
    }

    [Serializable]
    public sealed class TerrainAtmosphere
    {
        public bool enabled;
        public int startupRecipe = 4;
        public TerrainAtmosphereTheme theme;
        public TerrainAtmosphereFields overrides;
        public TerrainAtmosphereCompensation compensation = TerrainAtmosphereCompensation.Default;
        public List<TerrainAtmosphereRegion> regions = new List<TerrainAtmosphereRegion>();
        public List<TerrainAtmosphereLight> lights = new List<TerrainAtmosphereLight>();

        private static readonly TerrainAtmosphereFields[] Channels =
        {
            TerrainAtmosphereFields.Enabled, TerrainAtmosphereFields.Tint, TerrainAtmosphereFields.Opacity,
            TerrainAtmosphereFields.Size, TerrainAtmosphereFields.Offset, TerrainAtmosphereFields.Texture
        };

        public TerrainAtmosphere Copy() => JsonUtility.FromJson<TerrainAtmosphere>(JsonUtility.ToJson(this));

        public TerrainAtmosphereCompensation DefaultCompensation()
        {
            var result = theme != null ? theme.compensation : TerrainAtmosphereCompensation.Default;
            result.Apply(compensation, overrides);
            return result;
        }

        public TerrainAtmosphereCompensation Resolve(Vector2 point)
        {
            var result = DefaultCompensation();
            var hits = ListPool<(TerrainAtmosphereRegion region, float weight)>.Get();
            try
            {
                foreach (var region in regions)
                {
                    float weight = region?.Weight(point) ?? 0;
                    if (weight > 0) hits.Add((region, weight));
                }
                hits.Sort((a, b) =>
                {
                    int order = a.region.priority.CompareTo(b.region.priority);
                    return order == 0 ? string.CompareOrdinal(a.region.id, b.region.id) : order;
                });
                for (int first = 0, past = 0; first < hits.Count; first = past)
                {
                    int priority = hits[first].region.priority;
                    while (past < hits.Count && hits[past].region.priority == priority) past++;
                    foreach (var channel in Channels)
                    {
                        Vector4 sum = Vector4.zero;
                        float weight = 0, remaining = 1, strongest = 0;
                        Texture2D texture = null;
                        for (int i = first; i < past; i++)
                        {
                            var hit = hits[i];
                            if ((hit.region.overrides & channel) == 0) continue;
                            weight += hit.weight;
                            remaining *= 1 - hit.weight;
                            sum += Channel(hit.region.compensation, channel) * hit.weight;
                            if (hit.weight <= strongest) continue;
                            strongest = hit.weight;
                            texture = hit.region.compensation.texture;
                        }
                        if (weight > 0) BlendChannel(ref result, channel, sum / weight, 1 - remaining, texture);
                    }
                }
                return result;
            }
            finally { ListPool<(TerrainAtmosphereRegion region, float weight)>.Release(hits); }
        }

        public string SourceAt(Vector2 point, TerrainAtmosphereFields channel)
        {
            int priority = int.MinValue;
            string result = null;
            foreach (var region in regions)
            {
                if (region == null || (region.overrides & channel) == 0 || region.Weight(point) <= 0 || region.priority < priority)
                    continue;
                result = region.priority == priority && result != null ? result + " / " + region.label : region.label;
                priority = region.priority;
            }
            return result ?? ((overrides & channel) != 0 ? "当前地图" : theme != null ? theme.name : "默认值");
        }

        public TerrainAtmosphereCompensation ResolveLight(TerrainAtmosphereLight light)
        {
            var result = new TerrainAtmosphereCompensation
            {
                enabled = light.visible, tint = light.tint, opacity = light.opacity, texture = light.texture,
                size = light.size, offset = light.position
            };
            if (!string.IsNullOrEmpty(light.regionId))
            {
                var region = regions.Find(item => item != null && item.id == light.regionId);
                if (region != null)
                    result.Apply(region.compensation, region.overrides & light.regionFields &
                        (TerrainAtmosphereFields.Tint | TerrainAtmosphereFields.Opacity));
            }
            return result;
        }

        private static Vector4 Channel(TerrainAtmosphereCompensation value, TerrainAtmosphereFields channel) => channel switch
        {
            TerrainAtmosphereFields.Enabled => new Vector4(value.enabled ? 1 : 0, 0, 0, 0),
            TerrainAtmosphereFields.Tint => value.tint,
            TerrainAtmosphereFields.Opacity => new Vector4(value.opacity, 0, 0, 0),
            TerrainAtmosphereFields.Size => value.size,
            TerrainAtmosphereFields.Offset => value.offset,
            _ => Vector4.zero
        };

        private static void BlendChannel(ref TerrainAtmosphereCompensation value, TerrainAtmosphereFields channel,
            Vector4 target, float fade, Texture2D texture)
        {
            switch (channel)
            {
                case TerrainAtmosphereFields.Enabled:
                    value.enabled = Mathf.Lerp(value.enabled ? 1 : 0, target.x, fade) >= .5f; break;
                case TerrainAtmosphereFields.Tint: value.tint = Color.Lerp(value.tint, target, fade); break;
                case TerrainAtmosphereFields.Opacity: value.opacity = Mathf.Lerp(value.opacity, target.x, fade); break;
                case TerrainAtmosphereFields.Size: value.size = Vector2.Lerp(value.size, target, fade); break;
                case TerrainAtmosphereFields.Offset: value.offset = Vector2.Lerp(value.offset, target, fade); break;
                case TerrainAtmosphereFields.Texture: if (fade >= .5f) value.texture = texture; break;
            }
        }
    }
}
