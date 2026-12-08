/* 前景作者记录只保存图件标注、构图区域和手调，位置沿用地形格坐标。 */
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainForegroundPreset { Hanging, Clusters, Structure }
    public enum TerrainForegroundRole { Outline, Middle, End }

    [Flags]
    public enum TerrainForegroundUse
    {
        None = 0, Hanging = 1, Clusters = 2, Structure = 4, All = Hanging | Clusters | Structure
    }

    [Flags]
    public enum TerrainForegroundCut
    {
        None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8
    }

    [Serializable]
    public sealed class TerrainForegroundMaterial
    {
        public TerrainArt art;
        public TerrainForegroundUse use = TerrainForegroundUse.All;
        public TerrainForegroundRole role;
        public TerrainForegroundCut cutEdges;
        // 源图归一化坐标内经作者确认完全不透明、可遮住下层切口的范围。
        public Rect supportOpaque;
        public Vector2 size;
        public Vector2 pivot = new Vector2(.5f, .5f);
        public Vector2 join = new Vector2(.08f, .92f);
        // 只有同一接续组的中段和收尾件可合用。区间表示图片内的下、上连接位置。
        public string joinKey;
        public bool mirror;
    }

    [Serializable]
    public sealed class TerrainForegroundAnchor
    {
        public string id = Guid.NewGuid().ToString("N");
        public Vector2 position;
        public TerrainArt art;
        public float scale = 1;
        public bool flip;
    }

    [Serializable]
    public sealed class TerrainForegroundRegion
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label = "前景构图区";
        public TerrainForegroundPreset preset;
        public string layerId = TerrainMap.DefaultLayerId(TerrainLayerKind.Foreground);
        public bool enabled = true;
        public int seed = 1, clusterCount = 2;
        public float spacing = 5, density = .75f;
        public Vector2 scaleRange = new Vector2(.8f, 1.2f);
        public Rect bounds = new Rect(-8, -4, 16, 3);
        public Vector2 axisStart = new Vector2(-8, 7), axisEnd = new Vector2(8, 7);
        public TerrainArt supportArt;
        public Color tint = Color.white;
        public List<Rect> blanks = new List<Rect>();
        public List<TerrainForegroundAnchor> anchors = new List<TerrainForegroundAnchor>();
        public List<TerrainArt> choices = new List<TerrainArt>();
        // 重用布景手调的快照、锁定和删除记录。无独立的自动件存档。
        public List<TerrainDecorEdit> edits = new List<TerrainDecorEdit>();
    }

    [Serializable]
    public sealed class TerrainForeground
    {
        public bool enabled;
        public string id = Guid.NewGuid().ToString("N");
        public List<TerrainForegroundRegion> regions = new List<TerrainForegroundRegion>();
        public List<TerrainForegroundMaterial> materials = new List<TerrainForegroundMaterial>();
    }
}
