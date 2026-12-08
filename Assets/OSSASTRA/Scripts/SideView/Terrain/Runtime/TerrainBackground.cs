using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainBackgroundPreset { Corridor, Hall, Shaft }

    [Serializable]
    public sealed class TerrainBackgroundRegion
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label;
        public Rect bounds;
        public TerrainBackgroundPreset preset;
        public int seed;
        public List<Rect> openings = new List<Rect>();
        public List<Rect> allowed = new List<Rect>();
        public List<Rect> blanks = new List<Rect>();
        public List<string> landmarkIds = new List<string>();
    }

    [Serializable]
    public sealed class TerrainBackgroundLandmark
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label;
        public TerrainArt art;
        public Rect bounds;
        public bool locked;
    }

    [Serializable]
    public sealed class TerrainBackgroundEdit
    {
        public string key, regionId;
        public TerrainLayerKind layer;
        public TerrainArt originalArt;
        public Vector2 offset;
        // Size in cells. Zero keeps the generated size.
        public Vector2 sizeOverride;
        public TerrainArt replacement;
        public bool locked, hidden;
        public Rect capturedBounds;
        public TerrainArt capturedArt;

        public void Capture(TerrainPart part)
        {
            if (part == null || key != part.Key) return;
            capturedArt = part.Art;
            capturedBounds = part.BackgroundFullBounds;
            capturedBounds.position -= offset;
            locked = true;
        }
    }

    [Serializable]
    public sealed class TerrainBackground
    {
        public bool enabled;
        public string id = Guid.NewGuid().ToString("N");
        public TerrainBackgroundTheme theme;
        // Earlier regions own overlaps. Reordering is an explicit change of ownership.
        public List<TerrainBackgroundRegion> regions = new List<TerrainBackgroundRegion>();
        public List<TerrainBackgroundLandmark> landmarks = new List<TerrainBackgroundLandmark>();
        public List<TerrainBackgroundEdit> edits = new List<TerrainBackgroundEdit>();

        public TerrainBackgroundEdit Edit(TerrainPart part)
        {
            if (part == null || string.IsNullOrEmpty(part.BackgroundRegionId) || part.Art == null)
                throw new ArgumentException("请选择构图范围内的普通背景图件。", nameof(part));
            var existing = edits.FirstOrDefault(item => item != null && item.key == part.Key);
            if (existing != null) return existing;
            var edit = new TerrainBackgroundEdit { key = part.Key, regionId = part.BackgroundRegionId,
                layer = part.Layer, originalArt = part.Art, capturedBounds = part.BackgroundFullBounds };
            edits.Add(edit);
            return edit;
        }

        internal bool OwnsLegacyLayer(TerrainLayer layer) => enabled && theme != null &&
            (layer.kind == TerrainLayerKind.Near || layer.kind == TerrainLayerKind.Middle ||
             layer.kind == TerrainLayerKind.Far) &&
            layer.Id == TerrainMap.DefaultLayerId(layer.kind);
    }
}
