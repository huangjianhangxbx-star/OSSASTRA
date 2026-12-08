/* 地图自己的布置规则、留白区与人工修整。数值使用地形格坐标，UV 使用原图集坐标。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    // Only border variants whose authored attachment line differs from the kit default need an entry.
    internal sealed class TerrainDecorSurface
    {
        private readonly Dictionary<(string kit, TerrainSlot side, int line), List<(float low,float high,float offset)>> strips =
            new Dictionary<(string,TerrainSlot,int),List<(float,float,float)>>();

        internal void Add(TerrainBand band, float low, float high, float offset)
        {
            bool vertical = band.Start.x == band.End.x;
            var key = (band.Kit,band.Slot,vertical ? band.Start.x : band.Start.y);
            if (!strips.TryGetValue(key,out var ranges)) strips.Add(key,ranges=new List<(float,float,float)>());
            ranges.Add((low,high,offset));
        }

        internal float? OffsetAt(TerrainKit kit, TerrainSlot side, Vector2 point)
        {
            if (kit == null || strips.Count == 0) return null;
            bool vertical = side == TerrainSlot.Left || side == TerrainSlot.Right;
            var key = (kit.Id,side,Mathf.RoundToInt(vertical ? point.x : point.y));
            if (!strips.TryGetValue(key,out var ranges)) return null;
            float along = vertical ? point.y : point.x;
            foreach (var span in ranges)
                if (along >= span.low && along < span.high) return span.offset;
            return null;
        }

        internal void AddCuts(TerrainBand band, float low, float high, List<float> cuts)
        {
            if (strips.Count == 0) return;
            bool vertical = band.Start.x == band.End.x;
            if (!strips.TryGetValue((band.Kit,band.Slot,vertical?band.Start.x:band.Start.y),out var ranges)) return;
            foreach (var span in ranges)
            {
                if (span.low > low && span.low < high) cuts.Add(span.low);
                if (span.high > low && span.high < high) cuts.Add(span.high);
            }
        }
    }

    public enum TerrainDecorMode { Scatter, Cover, MiddleForeground, NearForeground }
    public enum TerrainDecorRegionKind { Allow, Exclude, Reroll }
    public enum TerrainDecorStatus { Ready, Pending, ManualOnly, Unsuitable }

    public enum TerrainCoverRole { Middle, LeftEnd, RightEnd, ShortClump }

    [Serializable]
    public class TerrainDecorCandidate
    {
        public TerrainArt art;
        public TerrainCoverRole coverRole;
        public TerrainSlot coverSide = TerrainSlot.Top;
        public string coverJoin;
        [HideInInspector] public TerrainDecorStatus status = TerrainDecorStatus.Ready;
        public bool enabled = true, mirror;
        public float weight = 1, support = .35f;
        public Vector2 size = Vector2.one, pivot = new Vector2(.5f,.08f), span = new Vector2(0,1);

        internal TerrainDecorCandidate Copy() => (TerrainDecorCandidate)MemberwiseClone();
    }

    [Serializable]
    public sealed class TerrainDecorRegion
    {
        public Rect rect;
        public TerrainDecorRegionKind kind;
        public int seed;
    }

    [Serializable]
    public sealed class TerrainDecorEdit
    {
        public string key;
        public TerrainArt art;
        public Vector2 position, size = Vector2.one, pivot = new Vector2(.5f,.08f);
        public Vector2Int support;
        public bool attached, locked, deleted, flip, flipY;
        // An explicit move/reattach can survive the loss of its original automatic slot.
        public bool rebound;
        public TerrainSlot side = TerrainSlot.Top;
        public Rect uv, footprint;
        public string kit;
        public float supportWidth;

        public TerrainDecorEdit Copy() => (TerrainDecorEdit)MemberwiseClone();

        public static TerrainDecorEdit From(TerrainPart part, float cellSize)
        {
            float cell = Mathf.Max(.05f, cellSize);
            var rect = new Rect(part.Bounds.position/cell, part.Bounds.size/cell);
            return new TerrainDecorEdit {
                key=part.Key, kit=part.Kit, art=part.Art, position=part.DecorAnchor, size=rect.size,
                pivot=new Vector2((part.DecorAnchor.x-rect.x)/rect.width,(part.DecorAnchor.y-rect.y)/rect.height),
                support=part.DecorSupport, attached=part.DecorAttached, locked=part.Locked, flip=part.FlipX, flipY=part.FlipY,
                side=part.DecorSide, uv=part.UV, footprint=rect, supportWidth=part.DecorSupportWidth
            };
        }
    }

    [Serializable]
    public sealed class TerrainDecorGroup
    {
        public TerrainFamily family;
        public string outputLayerId;
        public bool useLocalFamilyMembers;
        public List<TerrainFamilyMember> localFamilyMembers = new List<TerrainFamilyMember>();
        public List<TerrainFamilyMember> FamilyMembers => useLocalFamilyMembers ? localFamilyMembers : family?.members;

        public void UseLocalFamilyMembers()
        {
            if (useLocalFamilyMembers || family == null) return;
            localFamilyMembers = family.members?.Select(m => m?.CopyMember()).ToList() ?? new List<TerrainFamilyMember>();
            useLocalFamilyMembers = true;
        }

        public IEnumerable<TerrainDecorCandidate> ArtCandidates => family == null
            ? candidates ?? Enumerable.Empty<TerrainDecorCandidate>()
            : FamilyMembers ?? Enumerable.Empty<TerrainFamilyMember>();
        public string id=Guid.NewGuid().ToString("N"), label="新布置组", kit;
        public TerrainDecorMode mode;
        public TerrainSlot side=TerrainSlot.Top;
        public bool enabled=true, locked, clustered, attached;
        public bool naturalCover, requireCoverRegion, draftForeground;
        public List<TerrainDecorEdit> accepted = new List<TerrainDecorEdit>();
        public int seed=1, order=-18;
        public float density=.7f, spacing=1.5f, cornerClearance=.2f, offset, parallax, light=.85f;
        public Vector2 scaleRange=new Vector2(.9f,1.1f);
        public Color tint=Color.white;
        public List<TerrainDecorCandidate> candidates=new List<TerrainDecorCandidate>();
        public List<TerrainDecorRegion> regions=new List<TerrainDecorRegion>();
        public List<TerrainDecorEdit> edits=new List<TerrainDecorEdit>();

        public bool Foreground => mode==TerrainDecorMode.MiddleForeground || mode==TerrainDecorMode.NearForeground;

        public TerrainDecorGroup ForNewMap()
        {
            var copy = (TerrainDecorGroup)MemberwiseClone();
            copy.id = Guid.NewGuid().ToString("N");
            copy.regions = new List<TerrainDecorRegion>();
            copy.accepted = new List<TerrainDecorEdit>();
            copy.edits = new List<TerrainDecorEdit>();
            copy.candidates = new List<TerrainDecorCandidate>();
            copy.localFamilyMembers = localFamilyMembers?.Select(m => m?.CopyMember()).ToList() ?? new List<TerrainFamilyMember>();
            if (candidates != null)
                foreach (var candidate in candidates)
                    if (candidate != null) copy.candidates.Add(candidate.Copy());
            return copy;
        }

        public static float ContactOffset(TerrainKit kit, TerrainSlot side, bool onBlock, float groupOffset, float? stripOverride = null)
        {
            if (kit == null) return groupOffset;
            float outset = kit.blockView == TerrainKit.BlockView.Original ? 0 : Mathf.Clamp(kit.borderOutset,0,.22f);
            float stripOffset = onBlock ? 0 : stripOverride ?? kit.Rule(side)?.offset ?? 0;
            return outset + stripOffset + groupOffset;
        }

        public static Vector2Int SupportAt(Vector2 gridPoint, TerrainSlot side)
        {
            // Use the nearest contact line so visible stone outset does not move the support into the air cell.
            if(side==TerrainSlot.Top || side==TerrainSlot.Ceiling)
                return new Vector2Int(Mathf.FloorToInt(gridPoint.x),Mathf.RoundToInt(gridPoint.y)-(side==TerrainSlot.Top?1:0));
            return new Vector2Int(Mathf.RoundToInt(gridPoint.x)-(side==TerrainSlot.Right?1:0),Mathf.FloorToInt(gridPoint.y));
        }
    }
}
