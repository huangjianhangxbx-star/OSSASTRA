using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static partial class TerrainAssembly
    {
        private sealed partial class Solver
        {
            private readonly Dictionary<(TerrainSlot, int), List<(TerrainPart part, TerrainArt art)>> wallEdges =
                new Dictionary<(TerrainSlot, int), List<(TerrainPart, TerrainArt)>>();

            private void RegisterWallEdge(TerrainPart part, TerrainSlot side, int line, TerrainArt art)
            {
                if (map.Kit(part.Kit)?.joinWalls != true) return;
                if (!wallEdges.TryGetValue((side,line), out var edges))
                    wallEdges[(side,line)] = edges = new List<(TerrainPart,TerrainArt)>();
                edges.Add((part,art));
            }

            private (TerrainPart part, TerrainArt art) WallEnd(TerrainSlot side, int line, int axis, float at, int direction)
            {
                if (!wallEdges.TryGetValue((side,line), out var edges)) return default;
                float probe = at + direction * cell * .0001f;
                return edges.Where(e => e.part.Bounds.min[axis] <= probe && e.part.Bounds.max[axis] >= probe)
                    .OrderByDescending(e => e.part.Bounds.size[axis]).FirstOrDefault();
            }

            private void JoinWall(TerrainCorner corner)
            {
                var kit = map.Kit(corner.Kit);
                if (corner.Slot != TerrainSlot.Concave || kit == null || !kit.fitSolidBlocks || !kit.joinWalls ||
                    kit.blockView == TerrainKit.BlockView.Original || !map.Visible(TerrainLayerKind.Border)) return;
                int sx = corner.OutwardX, sy = corner.OutwardY;
                var point = new Vector2(corner.Point.x,corner.Point.y) * cell;
                string key = "joint:" + kit.Id + ":" + corner.Key;
                var h = WallEnd(sy > 0 ? TerrainSlot.Top : TerrainSlot.Ceiling,corner.Point.y,0,point.x,sx);
                var v = WallEnd(sx > 0 ? TerrainSlot.Right : TerrainSlot.Left,corner.Point.x,1,point.y,sy);
                if (h.part == null || v.part == null || h.part.Kit != kit.Id || v.part.Kit != kit.Id) {
                    AddIssue(key,corner.Slot,kit.Id,point,"接墙处缺少同套件的两条连续饰边。"); return;
                }
                var local = Override(key);
                int quadrant = (sx > 0 ? 1 : 0) + (sy > 0 ? 2 : 0);
                bool special = local?.art != null && !local.useStraight;
                if (special && (kit.jointCorners == null || quadrant >= kit.jointCorners.Length ||
                    local.art != kit.jointCorners[quadrant] || !HasArt(local.art))) {
                    AddIssue(key,corner.Slot,kit.Id,point,"锁定的专用角件与当前空气方向不匹配。"); return;
                }
                float length = Mathf.Clamp(local != null && local.jointLength > 0 ? local.jointLength : kit.jointLength,.1f,.49f)*cell;
                float source = Mathf.Clamp(local != null && local.jointSource > 0 ? local.jointSource : kit.jointSource,.2f,.8f);
                float Available(TerrainPart p, int axis, int direction)
                {
                    float far = direction > 0 ? p.Bounds.max[axis] : p.Bounds.min[axis];
                    // Stay inside this source slice and leave its calibrated overlap to the next slice.
                    float overlap = Mathf.Max(0, p.Rule?.overlap ?? 0) * cell;
                    return Mathf.Min(length, Mathf.Max(0, direction*(far-point[axis])-overlap-.001f*cell));
                }
                float hx = point.x + sx*Available(h.part,0,sx);
                float vy = point.y + sy*Available(v.part,1,sy);
                float wallInside = sx > 0 ? v.part.Bounds.xMin : v.part.Bounds.xMax;
                float wallStop = sy > 0 ? h.part.Bounds.yMax : h.part.Bounds.yMin;
                if (hx <= h.part.Bounds.xMin || hx >= h.part.Bounds.xMax ||
                    vy <= v.part.Bounds.yMin || vy >= v.part.Bounds.yMax ||
                    sy*(vy-wallStop) <= 0 || sx*(hx-wallInside) <= 0) {
                    AddIssue(key,corner.Slot,kit.Id,point,"端部直段不足或两端预留区相撞。"); return;
                }
                var hBounds = Interval(h.part.Bounds,0,hx,wallInside);
                var vBounds = Interval(v.part.Bounds,1,vy,wallStop);
                var horizontal = Continuation(h.part,h.art,0,hBounds,source);
                var rule = kit.Rule(sy>0?TerrainSlot.Top:TerrainSlot.Ceiling);
                var straight = StraightReplacement(rule,horizontal ?? h.part,hBounds,point.y,sy,source,cell);
                if (local?.useStraight == true && (straight == null || local.art != straight.Art)) {
                    AddIssue(key,corner.Slot,kit.Id,point,"锁定直条的图件、厚度或有效直纹区已失配。");return;
                }
                if(local?.useStraight==true || horizontal==null) horizontal=straight;
                var vertical = Continuation(v.part,v.art,1,vBounds,source);
                if (horizontal == null || vertical == null) {
                    AddIssue(key,corner.Slot,kit.Id,point,"源图的连续直纹范围不足，缩短接墙退让或调整采样中心。"); return;
                }
                TrimEnd(h.part,0,hx,sx);
                TrimEnd(v.part,1,vy,sy);
                var cover = Rect.MinMaxRect(Mathf.Min(hBounds.xMin,vBounds.xMin),Mathf.Min(hBounds.yMin,vBounds.yMin),
                    Mathf.Max(hBounds.xMax,vBounds.xMax),Mathf.Max(hBounds.yMax,vBounds.yMax));
                foreach (var p in new[]{horizontal,vertical}) {
                    p.Key=key; p.Slot=TerrainSlot.Concave; p.Start=p.End=point;
                    p.StraightCandidate=straight?.Art; p.HorizontalSource=horizontal.Art ?? h.art; p.VerticalSource=v.art; p.AirQuadrant=quadrant;
                    p.Reason=$"接墙 · 横砖延伸 {h.art.name}（{h.part.Key}），竖砖收口 {v.art.name}（{v.part.Key}）";
                    p.Rule=null; p.Locked=local?.locked == true; p.Overridden=local!=null;
                    if (special) {
                        var r = p.Bounds; var uv = local.art.UV;
                        SetBounds(p,r); p.FlipX=p.FlipY=false; p.Art=local.art;
                        p.UV=new Rect(uv.x+(r.x-cover.x)/cover.width*uv.width,uv.y+(r.y-cover.y)/cover.height*uv.height,
                            r.width/cover.width*uv.width,r.height/cover.height*uv.height);
                    }
                    if (kit.blockView == TerrainKit.BlockView.Coverage) {p.Art=null;p.Tint=Color.yellow;}
                    if (p == horizontal && !special && p.Art != null && sx*(point.x-wallInside)>.0001f) {
                        var tail=p.Copy();
                        TrimEnd(tail,0,point.x,-sx);
                        TrimEnd(p,0,point.x,sx);
                        Vector2[] vertices={tail.A,tail.B,tail.C,tail.D};
                        for(int i=0;i<vertices.Length;i++)
                            if(Mathf.Abs(vertices[i].x-wallInside)<.0001f)tail.FadeVertices |= (byte)(1<<i);
                        parts.Add(tail);
                    }
                    parts.Add(p);
                }
            }

            private static Rect Interval(Rect r,int axis,float a,float b)
            {
                if(axis==0){r.xMin=Mathf.Min(a,b);r.xMax=Mathf.Max(a,b);}
                else{r.yMin=Mathf.Min(a,b);r.yMax=Mathf.Max(a,b);}
                return r;
            }

            private static TerrainPart StraightReplacement(TerrainRule rule,TerrainPart template,Rect r,float y,int sign,float source,float cell)
            {
                if(rule==null || !HasArt(rule.art) || rule.span<=0 || rule.end<=rule.start) return null;
                bool alongU=!rule.rotate;
                var sourceSize=rule.art.PixelSize;
                float span=cell*rule.span/(rule.end-rule.start);
                float depth=rule.size.y>0 ? cell*rule.size.y : span*(alongU?sourceSize.y/sourceSize.x:sourceSize.x/sourceSize.y);
                float baseY=y+sign*rule.offset*cell-rule.anchor*depth;
                float low=(r.yMin-baseY)/depth, high=(r.yMax-baseY)/depth;
                float mid=Mathf.Lerp(rule.start,rule.end,source), half=r.width/(2*span);
                if(low<-.001f || high>1.001f || mid-half<rule.start || mid+half>rule.end)return null;
                if(rule.flip)mid=1-mid;
                var uv=rule.art.UV;var p=template.Copy();
                SetBounds(p,r);p.Art=rule.art;
                p.UV=alongU?new Rect(uv.x+(mid-half)*uv.width,uv.y+low*uv.height,2*half*uv.width,(high-low)*uv.height):
                    new Rect(uv.x+(1-high)*uv.width,uv.y+(mid-half)*uv.height,(high-low)*uv.width,2*half*uv.height);
                p.FlipX=alongU && rule.flip;p.FlipY=!alongU && rule.flip;
                if(rule.rotate)RotateCard(p,false);
                return p;
            }

            private static void SetBounds(TerrainPart p,Rect r)
            {
                p.Bounds=r; p.A=r.min;p.B=new Vector2(r.xMin,r.yMax);p.C=r.max;p.D=new Vector2(r.xMax,r.yMin);
            }

            // Keep card orientation and source pixel density when an endpoint moves.
            private static void Resize(TerrainPart p,int axis,Rect r)
            {
                Rect old=p.Bounds;
                Vector2 Move(Vector2 a) { a[axis]=Mathf.Abs(a[axis]-old.min[axis]) < Mathf.Abs(a[axis]-old.max[axis])
                    ? r.min[axis] : r.max[axis]; return a; }
                p.A=Move(p.A);p.B=Move(p.B);p.C=Move(p.C);p.D=Move(p.D);p.Bounds=r;
            }

            private static TerrainPart Continuation(TerrainPart original,TerrainArt art,int axis,Rect target,float center)
            {
                if(!HasArt(art)) return null;
                int uvAxis=Mathf.Abs((original.D-original.A)[axis])>.00001f ? 0 : 1;
                var full=art.UV;var uv=original.UV;
                float width=uv.size[uvAxis]*target.size[axis]/original.Bounds.size[axis];
                float mid=full.min[uvAxis]+center*full.size[uvAxis];
                if(mid-width*.5f<full.min[uvAxis]-.00001f || mid+width*.5f>full.max[uvAxis]+.00001f)return null;
                var p=original.Copy();p.UV=Interval(uv,uvAxis,mid-width*.5f,mid+width*.5f);
                Resize(p,axis,target);return p;
            }

            private static void TrimEnd(TerrainPart p,int axis,float cut,int direction)
            {
                var old=p.Bounds;var uv=p.UV;
                bool alongU=Mathf.Abs((p.D-p.A)[axis])>.00001f;
                int channel=alongU?0:1;
                bool reversed=((alongU?p.D:p.B)-p.A)[axis]<0;
                reversed ^= alongU?p.FlipX:p.FlipY;
                float t=(cut-old.min[axis])/old.size[axis];
                float sample=uv.min[channel]+(reversed?1-t:t)*uv.size[channel];
                bool keepHigh=(direction>0)^reversed;
                p.UV=Interval(uv,channel,sample,keepHigh?uv.max[channel]:uv.min[channel]);
                Resize(p,axis,Interval(old,axis,cut,direction>0?old.max[axis]:old.min[axis]));
            }
        }
    }
}

