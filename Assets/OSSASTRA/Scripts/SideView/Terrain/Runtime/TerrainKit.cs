/* 套件保存方向槽的图件和接点。稳定 ID 由新建或复制时的资产 GUID 分配，改名和排序不会串材质。 */
using System;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public enum TerrainPlacement { Repeat, Whole, Scatter }

    [Serializable]
    public sealed class TerrainRule
    {
        public TerrainSlot slot;
        public TerrainArt art;
        public float start, end = 1, anchor = .48f, span = 1, spacing, overlap = .03f, offset, minLength = .25f, weight = 1;
        public Vector2 size;
        public bool flip, rotate;
        public TerrainPlacement placement;
    }

    public sealed class TerrainKit : ScriptableObject
    {
#if UNITY_EDITOR
        [SerializeField, HideInInspector] private TerrainRequirementReference[] requirementReferences = System.Array.Empty<TerrainRequirementReference>();
#endif
        [SerializeField] private string stableId;
        public string Id => stableId;
        public Color fill = new Color(.028f, .037f, .058f, 1);
        public TerrainRule[] rules = Array.Empty<TerrainRule>();
        [Tooltip("先放完整石块，再铺未覆盖的边段。")] public bool fitSolidBlocks;
        public enum BlockView { Exposed, Original, Coverage }
        public BlockView blockView;
        [Range(.05f,.5f)] public float exposedWidth = .38f;
        public TerrainArt blockArt;
        public bool joinWalls;
        [Range(0,.22f)] public float borderOutset;
        public bool varyRuns;
        public int sequenceSeed;
        [Range(0, 8)] public int maxConsecutive;
        [Range(.1f,.49f)] public float jointLength = .42f;
        [Range(.2f,.8f)] public float jointSource = .5f;
        // Optional corner art is authored for its specific air quadrant.
        public TerrainArt[] jointCorners = new TerrainArt[4];
        public Vector2Int blockCells = new Vector2Int(2, 2);
        public int state;
        public TerrainLibrary themeLibrary;
        public TerrainPlatformRule platformRule;
        public TerrainDecorGroup[] defaultDecor = Array.Empty<TerrainDecorGroup>();
        [HideInInspector] public bool libraryBrush;
        public bool UsesLibrary => themeLibrary != null && (libraryBrush || platformRule != null);
        public TerrainRule[] ShapeRules => UsesLibrary ? themeLibrary.shapeRules : rules;
        public TerrainRule Rule(TerrainSlot slot) => ShapeRules.FirstOrDefault(rule => rule != null && rule.slot == slot && (!UsesLibrary || rule.art != null));

#if UNITY_EDITOR
        public void SetAuthoringId(string guid) => stableId = guid;
#endif
    }
}
