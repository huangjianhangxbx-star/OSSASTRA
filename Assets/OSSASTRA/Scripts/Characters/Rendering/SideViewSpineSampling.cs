using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Ossastra.Characters.Rendering
{
    // Owns exact mip-zero copies for one actor. Source texture data and import settings are read-only.
    internal sealed class SideViewSpineSampling
    {
        private const int LevelCount = 3;
        private const long BudgetBytes = 48L * 1024 * 1024;
        private readonly Dictionary<Texture2D, Page> pages = new Dictionary<Texture2D, Page>();
        private readonly List<Texture2D> stale = new List<Texture2D>();
        private float bias;
        private long bytes;

        public bool Enabled { get; private set; }
        public int ActiveCount { get; private set; }
        public float Bias => bias;

        public void Configure(bool enabled, float lodBias)
        {
            Enabled = enabled;
            bias = float.IsNaN(lodBias) ? -.5f : Mathf.Clamp(lodBias, -1f, 0f);
        }

        public void Begin()
        {
            ActiveCount = 0;
            foreach (var page in pages.Values) page.used = false;
        }

        public Texture Resolve(Texture source)
        {
            if (!Enabled || !(source is Texture2D atlas) || !atlas) return source;
            if (!pages.TryGetValue(atlas, out var page) || page.updateCount != atlas.updateCount ||
                page.output && !page.output.IsCreated())
            {
                if (page != null) Release(page);
                page = new Page { updateCount = atlas.updateCount };
                pages[atlas] = page;
                page.output = Create(atlas, out page.bytes);
                bytes += page.bytes;
            }
            if (!page.used && page.output) ++ActiveCount;
            page.used = true;
            if (!page.output) return source;
            if (page.output.mipMapBias != bias) page.output.mipMapBias = bias;
            return page.output;
        }

        private RenderTexture Create(Texture2D atlas, out long allocatedBytes)
        {
            allocatedBytes = 0;
            GraphicsFormat format = atlas.graphicsFormat;
            var copySupport = SystemInfo.copyTextureSupport;
            // Filtering unknown/compressed pages can change channel or alpha conventions.
            if (format != GraphicsFormat.R8G8B8A8_SRGB && format != GraphicsFormat.R8G8B8A8_UNorm ||
                !SystemInfo.IsFormatSupported(format, FormatUsage.Render) ||
                (copySupport & CopyTextureSupport.TextureToRT) == 0 || atlas.activeMipmapLimit != 0 ||
                atlas.width < 4 || atlas.height < 4 ||
                atlas.wrapModeU != TextureWrapMode.Clamp || atlas.wrapModeV != TextureWrapMode.Clamp) return null;

            long pageBytes = 4L * ((long)atlas.width * atlas.height +
                (long)(atlas.width >> 1) * (atlas.height >> 1) + (long)(atlas.width >> 2) * (atlas.height >> 2));
            if (bytes + pageBytes > BudgetBytes) return null;

            var descriptor = new RenderTextureDescriptor(atlas.width, atlas.height, format, 0, LevelCount)
            {
                useMipMap = true,
                autoGenerateMips = false
            };
            var output = new RenderTexture(descriptor)
            {
                name = "OSLight Spine sampling " + atlas.name,
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                mipMapBias = bias
            };
            if (output.Create() && output.graphicsFormat == format && output.mipmapCount == LevelCount)
            {
                try
                {
                    Graphics.CopyTexture(atlas, 0, 0, output, 0, 0);
                    output.GenerateMips();
                    allocatedBytes = pageBytes;
                    return output;
                }
                catch (UnityException)
                {
                    // Keep the original texture when copying is not supported by the current driver.
                }
            }
            Destroy(output);
            return null;
        }

        public void End()
        {
            stale.Clear();
            foreach (var pair in pages)
                if (!pair.Key || !pair.Value.used) stale.Add(pair.Key);
            foreach (var atlas in stale)
            {
                Release(pages[atlas]);
                pages.Remove(atlas);
            }
        }

        public void Clear()
        {
            foreach (var page in pages.Values) Release(page);
            pages.Clear();
            stale.Clear();
            ActiveCount = 0;
        }

        private void Release(Page page)
        {
            bytes -= page.bytes;
            if (page.output) Destroy(page.output);
        }

        private static void Destroy(RenderTexture output)
        {
            output.Release();
            if (Application.isPlaying) Object.Destroy(output);
            else Object.DestroyImmediate(output);
        }

        private sealed class Page
        {
            public RenderTexture output;
            public uint updateCount;
            public bool used;
            public long bytes;
        }
    }
}
