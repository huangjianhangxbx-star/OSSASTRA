using System;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [Serializable]
    public sealed class TerrainBackgroundLandmarkPiece
    {
        public TerrainArt art;
        public Rect normalizedBounds = new Rect(0, 0, 1, 1);
    }

    [CreateAssetMenu(menuName = "OSSASTRA/地图/背景主题")]
    public sealed class TerrainBackgroundTheme : ScriptableObject
    {
        [InspectorName("近背景推荐纵深（地图局部 Z）")] public float nearDepth = 3f;
        [InspectorName("远背景推荐纵深（地图局部 Z）")] public float farDepth = 12f;
        public bool HasUsableDepths => float.IsFinite(nearDepth) && float.IsFinite(farDepth) && farDepth > nearDepth;

        internal void ApplyRecommendedDepths(TerrainLayer near, TerrainLayer far)
        {
            if (!HasUsableDepths || near == null || far == null || near.locked || far.locked) return;
            near.spaceMode = far.spaceMode = TerrainSpaceMode.TrueDepth;
            near.localDepth = nearDepth;
            far.localDepth = farDepth;
        }

        public TerrainArt[] walls = Array.Empty<TerrainArt>();
        public TerrainArt[] columns = Array.Empty<TerrainArt>();
        public TerrainArt[] distant = Array.Empty<TerrainArt>();
        public TerrainArt landmark;
        public Rect landmarkArtBounds = new Rect(0, 0, 1, 1);
        public TerrainBackgroundLandmarkPiece[] landmarkParts = Array.Empty<TerrainBackgroundLandmarkPiece>();
        public Vector2 wallSize = new Vector2(12, 8);
        public Vector2 columnSize = new Vector2(3, 10);
        [Range(0, .45f)] public float columnFootEnd = .12f;
        [Range(.55f, 1)] public float columnHeadStart = .86f;
        public Vector2 distantSize = new Vector2(18, 16);
        public Color airColor = new Color(.12f, .21f, .32f, 1f);
        public Color wallTint = Color.white;
        public Color columnTint = Color.white;
        public Color distantTint = new Color(.66f, .78f, .89f, 1f);
    }
}
