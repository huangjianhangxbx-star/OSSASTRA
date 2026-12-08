using System;
using System.Collections.Generic;
using Ossastra.SideView.TerrainWorkshop;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ossastra.WorldRendering.SideView
{
    // The published logical snapshot owns the holes. This texture is derived once per terrain change in map-cell coordinates.
    internal sealed class SideViewHybridExcavationReveal : IDisposable
    {
        private static readonly int TextureId = Shader.PropertyToID("_SvHybridDigReveal");
        private static readonly int BoundsId = Shader.PropertyToID("_SvHybridDigBounds");
        private static readonly int StyleId = Shader.PropertyToID("_SvHybridDigStyle");
        private readonly SideViewHybridExcavationTopology topology = new();
        private readonly HashSet<TerrainPoint> sources = new();
        private TerrainModificationSnapshot prepared;
        private Vector4 bounds;
        private Texture2D field;
        private byte[] pixels;
        private float radius, feather;

        internal int Prepare(TerrainModificationSnapshot snapshot, TerrainInteriorStyle style)
        {
            float span = Mathf.Clamp(style?.revealCells ?? 2, 1, 10);
            float softness = Mathf.Clamp(style?.softness ?? 1, .1f, span);
            if (ReferenceEquals(prepared, snapshot) && span == radius && softness == feather) return topology.OpenHoles.Count;
            prepared = snapshot;
            radius = span;
            feather = softness;
            topology.Rebuild(snapshot?.Original, snapshot?.Current, snapshot?.DisplacedOriginals, Mathf.CeilToInt(radius));
            bounds = Vector4.zero;
            if (topology.Solids.Count == 0) return topology.OpenHoles.Count;

            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var point in topology.Solids.Keys)
            {
                minX = Mathf.Min(minX, point.x);
                minY = Mathf.Min(minY, point.y);
                maxX = Mathf.Max(maxX, point.x);
                maxY = Mathf.Max(maxY, point.y);
            }
            long widthCells = (long)maxX - minX + 1;
            long heightCells = (long)maxY - minY + 1;
            int max = SystemInfo.maxTextureSize;
            if (widthCells > max || heightCells > max || widthCells * heightCells > 4_194_304)
            {
                Debug.LogWarning("挖掘显露范围超出单张地形纹理预算，本地图继续保留黑芯。");
                return topology.OpenHoles.Count;
            }
            int width = (int)widthCells;
            int height = (int)heightCells;
            PrepareField(width, height);
            sources.Clear();
            foreach (var point in topology.OpenHoles) sources.Add(point);
            foreach (var part in topology.Solids)
                pixels[(part.Key.y - minY) * width + part.Key.x - minX] = Pack(part.Key, part.Value);
            field.SetPixelData(pixels, 0);
            field.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            bounds = new Vector4(minX, minY, width, height);
            return topology.OpenHoles.Count;
        }

        internal void Bind(CommandBuffer cmd)
        {
            bool active = bounds.z > 0 && field != null;
            cmd.SetGlobalTexture(TextureId, active ? field : Texture2D.blackTexture);
            cmd.SetGlobalVector(BoundsId, active ? bounds : Vector4.zero);
            cmd.SetGlobalVector(StyleId, active ? new Vector4(radius, feather) : Vector4.zero);
        }

        internal static void ClearBindings(CommandBuffer cmd)
        {
            cmd.SetGlobalTexture(TextureId, Texture2D.blackTexture);
            cmd.SetGlobalVector(BoundsId, Vector4.zero);
            cmd.SetGlobalVector(StyleId, Vector4.zero);
        }

        private void PrepareField(int width, int height)
        {
            if (field != null && field.width == width && field.height == height)
            {
                Array.Clear(pixels, 0, pixels.Length);
                return;
            }
            CoreUtils.Destroy(field);
            field = new Texture2D(width, height, TextureFormat.R8, mipChain: false, linear: true)
            {
                name = "Side view excavation reveal (map cells)",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            pixels = new byte[width * height];
        }

        private byte Pack(TerrainPoint point, int depth)
        {
            // Low bits carry solid depth. High bits tell the shader which face the fringe enters from.
            int sides = 0;
            if (Feeds(point.Offset(-1, 0))) sides |= 1;
            if (Feeds(point.Offset(1, 0))) sides |= 2;
            if (Feeds(point.Offset(0, -1))) sides |= 4;
            if (Feeds(point.Offset(0, 1))) sides |= 8;
            return (byte)(depth | sides << 4);

            bool Feeds(TerrainPoint side) => depth == 1 ? sources.Contains(side) :
                topology.Solids.TryGetValue(side, out int nearer) && nearer == depth - 1;
        }

        public void Dispose()
        {
            CoreUtils.Destroy(field);
            field = null;
            pixels = null;
            prepared = null;
            radius = feather = 0;
            sources.Clear();
            topology.Rebuild(null, null, null, 0);
            bounds = Vector4.zero;
        }
    }
}
