using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    [Serializable]
    public sealed class TerrainPieceFragment
    {
        public TerrainArt art;
        public Rect uv;
        public Vector2 a,b,c,d;
        public Color tint;
        public bool flipX,flipY;
        public byte fade;

        internal TerrainPieceFragment(TerrainPart p,float cell)
        {
            art=p.Art; uv=p.UV; a=p.A/cell; b=p.B/cell; c=p.C/cell; d=p.D/cell;
            tint=p.Tint; flipX=p.FlipX; flipY=p.FlipY; fade=p.FadeVertices;
        }
    }

    // The snapshot is stored in map cells. The source interval and the destination interval
    // survive changes in strip-packing phase. Only generated border art consumes these records.
    [Serializable]
    public sealed class TerrainPieceEdit
    {
        public string key,kit,reason;
        public TerrainSlot slot;
        public Vector2 start,end,pivot;
        public float slide,scale=1;
        public bool locked,deleted;
        public TerrainArt replacement;
        public TerrainRule rule;
        public TerrainArt horizontalSource,verticalSource,straightCandidate;
        public int airQuadrant;
        public int localSeed;
        public List<TerrainPieceFragment> fragments=new List<TerrainPieceFragment>();

        public bool Linear => (slot==TerrainSlot.Top || slot==TerrainSlot.Ceiling || slot==TerrainSlot.Left || slot==TerrainSlot.Right)
                              && (end-start).sqrMagnitude>.00001f;
        internal int Axis => slot==TerrainSlot.Left || slot==TerrainSlot.Right ? 1 : 0;
        internal Vector2 Direction => Linear ? (Axis==0?Vector2.right:Vector2.up) : Vector2.zero;
        internal Vector2 TransformPoint(Vector2 p) => pivot+(p-pivot)*Mathf.Clamp(scale,.5f,2f)+Direction*slide;
        public TerrainPieceEdit Copy() => (TerrainPieceEdit)MemberwiseClone();

        public static TerrainPieceEdit Capture(TerrainSolution solution,TerrainPart picked,float cell)
        {
            if(picked.Layer!=TerrainLayerKind.Border)throw new ArgumentException("Only generated borders can be captured.");
            var group=solution.Parts.Where(p=>p.Layer==picked.Layer && p.Key==picked.Key && p.Kit==picked.Kit)
                .Select(p=>p.BeforeOutset??p).Distinct().ToList();
            var first=group[0];
            Rect bounds=first.Bounds;
            foreach(var p in group) bounds=Rect.MinMaxRect(Mathf.Min(bounds.xMin,p.Bounds.xMin),Mathf.Min(bounds.yMin,p.Bounds.yMin),
                Mathf.Max(bounds.xMax,p.Bounds.xMax),Mathf.Max(bounds.yMax,p.Bounds.yMax));
            var edit=new TerrainPieceEdit{key=picked.Key,kit=picked.Kit,slot=picked.Slot,start=first.Start/cell,end=first.End/cell,
                pivot=bounds.center/cell,rule=first.Rule==null?null:JsonUtility.FromJson<TerrainRule>(JsonUtility.ToJson(first.Rule)),
                reason=first.Reason,horizontalSource=first.HorizontalSource,verticalSource=first.VerticalSource,
                straightCandidate=first.StraightCandidate,airQuadrant=first.AirQuadrant};
            if(edit.Linear || first.HorizontalSource!=null) edit.pivot=(edit.start+edit.end)*.5f;
            foreach(var p in group) edit.fragments.Add(new TerrainPieceFragment(p,cell));
            return edit;
        }

        internal TerrainPart Render(TerrainPieceFragment f,float cell)
        {
            var p=new TerrainPart{Key=key,Kit=kit,Slot=slot,Layer=TerrainLayerKind.Border,Art=replacement!=null?replacement:f.art,
                Rule=rule,Locked=locked,Overridden=true,Reason="本图单件 · "+reason,UV=f.uv,Tint=f.tint,
                FlipX=f.flipX,FlipY=f.flipY,FadeVertices=f.fade,HorizontalSource=horizontalSource,VerticalSource=verticalSource,
                StraightCandidate=straightCandidate,AirQuadrant=airQuadrant,
                A=TransformPoint(f.a)*cell,B=TransformPoint(f.b)*cell,C=TransformPoint(f.c)*cell,D=TransformPoint(f.d)*cell,
                Start=TransformPoint(start)*cell,End=TransformPoint(end)*cell};
            if(replacement!=null && f.art!=null && f.art.UV.width>0 && f.art.UV.height>0) {
                Rect old=f.art.UV, cur=replacement.UV;
                Vector2 lo=Rect.PointToNormalized(old,f.uv.min),hi=Rect.PointToNormalized(old,f.uv.max);
                var min=Rect.NormalizedToPoint(cur,lo);var max=Rect.NormalizedToPoint(cur,hi);
                p.UV=Rect.MinMaxRect(min.x,min.y,max.x,max.y);
            }
            var low=Vector2.Min(Vector2.Min(p.A,p.B),Vector2.Min(p.C,p.D));
            var high=Vector2.Max(Vector2.Max(p.A,p.B),Vector2.Max(p.C,p.D));
            p.Bounds=Rect.MinMaxRect(low.x,low.y,high.x,high.y);
            return p;
        }
    }

    public static partial class TerrainAssembly
    {
        private sealed partial class Solver
        {
            private bool SupportedInterval(TerrainPieceEdit edit,Vector2 a,Vector2 b)
            {
                int axis=edit.Axis;
                int line=Mathf.RoundToInt(edit.start[1-axis]);
                int low=Mathf.FloorToInt(Mathf.Min(a[axis],b[axis])+.0001f);
                int high=Mathf.CeilToInt(Mathf.Max(a[axis],b[axis])-.0001f);
                for(int i=low;i<high;i++) {
                    var contact=axis==0?new Vector2(i+.5f,line):new Vector2(line,i+.5f);
                    Vector2Int support=TerrainDecorGroup.SupportAt(contact,edit.slot);
                    var point=new TerrainPoint(support.x,support.y);
                    int dx=edit.slot==TerrainSlot.Left?-1:edit.slot==TerrainSlot.Right?1:0;
                    int dy=edit.slot==TerrainSlot.Top?1:edit.slot==TerrainSlot.Ceiling?-1:0;
                    if(!grid.TryGetKit(point,out var owner) || owner!=edit.kit || grid.TryGetKit(point.Offset(dx,dy),out _))return false;
                }
                return true;
            }

            // Clip only the consumed stretch of a straight automatic edge. Adjacent images
            // keep both their uncropped source UVs and their authored overlap elsewhere.
            private void Reserve(TerrainPieceEdit edit,Vector2 a,Vector2 b,List<TerrainPart> automatic)
            {
                int axis=edit.Axis;
                float low=Mathf.Min(a[axis],b[axis])*cell,high=Mathf.Max(a[axis],b[axis])*cell;
                for(int i=automatic.Count-1;i>=0;i--) {
                    var p=automatic[i];
                    if(p.Layer!=TerrainLayerKind.Border || p.Kit!=edit.kit || p.Slot!=edit.slot ||
                        Mathf.Abs(p.Start[1-axis]-edit.start[1-axis]*cell)>cell*.001f)continue;
                    float l=p.Bounds.min[axis],h=p.Bounds.max[axis];
                    float epsilon=cell*.0001f;
                    if(Mathf.Min(h,high)-Mathf.Max(l,low)<=epsilon)continue;
                    // Keep intentional end-seam overlap on a neighboring instance. Only
                    // coverage inside the reserved interval beyond its seam needs cutting.
                    float seam=cell*Mathf.Max(0,Mathf.Max(p.Rule?.overlap??0,edit.rule?.overlap??0))+epsilon;
                    if(p.Key!=edit.key && ((l<low-epsilon && h<=low+seam) ||
                        (h>high+epsilon && l>=high-seam)))continue;
                    automatic.RemoveAt(i);
                    if(l<low-cell*.0001f) {
                        var left=p.Copy();TrimEnd(left,axis,low,-1);left.End[axis]=low;
                        if(left.Key==edit.key)left.Key=FormattableString.Invariant($"{p.Key}:before:{low/cell:F4}");
                        automatic.Insert(i,left);
                    }
                    if(h>high+cell*.0001f) {
                        var right=p.Copy();TrimEnd(right,axis,high,1);right.Start[axis]=high;
                        if(right.Key==edit.key)right.Key=FormattableString.Invariant($"{p.Key}:after:{high/cell:F4}");
                        automatic.Insert(i,right);
                    }
                }
            }

            private void ApplyPieceEdits()
            {
                if(map.pieceEdits==null || map.pieceEdits.Count==0 || !map.Visible(TerrainLayerKind.Border))return;
                var generated=new HashSet<(string,string)>(parts.Where(p=>p.Layer==TerrainLayerKind.Border).Select(p=>(p.Kit,p.Key)));
                var manual=new List<TerrainPart>();
                var occupied=new List<(TerrainPieceEdit edit,float low,float high)>();
                foreach(var edit in map.pieceEdits) {
                    if(edit==null || string.IsNullOrEmpty(edit.key) || edit.fragments==null || edit.fragments.Count==0)continue;
                    bool same=generated.Contains((edit.kit,edit.key));
                    var destinationA=edit.TransformPoint(edit.start);
                    var destinationB=edit.TransformPoint(edit.end);
                    bool valid=edit.Linear ? SupportedInterval(edit,edit.start,edit.end) && SupportedInterval(edit,destinationA,destinationB) : same;
                    // Coordinate-based interval also reserves the original location when the theme picks a different span.
                    if(edit.Linear) {
                        Reserve(edit,edit.start,edit.end,parts);
                        if(valid && (destinationA!=edit.start || destinationB!=edit.end))Reserve(edit,destinationA,destinationB,parts);
                    } else parts.RemoveAll(p=>p.Layer==TerrainLayerKind.Border && p.Kit==edit.kit && p.Key==edit.key);
                    if(!valid) {
                        AddIssue(edit.key,edit.slot,edit.kit,edit.TransformPoint(edit.pivot)*cell,
                            "单件原支撑或目标支撑已变化，记录仍可恢复。");continue;
                    }
                    if(edit.Linear && !edit.deleted) {
                        int axis=edit.Axis;
                        float low=Mathf.Min(destinationA[axis],destinationB[axis]),high=Mathf.Max(destinationA[axis],destinationB[axis]);
                        foreach(var other in occupied) {
                            if(other.edit.slot!=edit.slot || other.edit.kit!=edit.kit ||
                               Mathf.Abs(other.edit.start[1-axis]-edit.start[1-axis])>.001f)continue;
                            float permitted=Mathf.Max(edit.rule?.overlap??0,other.edit.rule?.overlap??0);
                            if(Mathf.Min(high,other.high)-Mathf.Max(low,other.low)>permitted+.005f)
                                AddIssue(edit.key,edit.slot,edit.kit,(destinationA+destinationB)*(.5f*cell),
                                    "两件人工石边的接点范围重叠，已保留两件，请移动或恢复其中一件。");
                        }
                        occupied.Add((edit,low,high));
                    }
                    if(!edit.deleted)foreach(var f in edit.fragments)manual.Add(edit.Render(f,cell));
                }
                parts.AddRange(manual);
            }
        }
    }
}
