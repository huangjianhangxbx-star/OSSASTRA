/* 修饰与前景的派生布局。局部种子和支撑位置都在地图坐标系，不使用镜头或遍历序号。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public static partial class TerrainAssembly
    {
        private sealed partial class Solver
        {
            private void PlaceDecorGroups()
            {
                if(map.decorGroups==null || map.decorGroups.Count==0) return;
                var identities=new HashSet<string>();
                foreach(var group in map.decorGroups)
                {
                    if(group==null || !group.enabled) continue;
                    if(string.IsNullOrWhiteSpace(group.id) || !identities.Add(group.id)) {
                        AddIssue(group.id,TerrainSlot.Attached,group.kit,Vector2.zero,"布置组缺少独立身份，请复制为独立组。");
                        issues[issues.Count-1].DecorGroup=group;
                        continue;
                    }
                    PlaceDecorGroup(group);
                }
            }

            public TerrainSolution BuildFamily(TerrainDecorGroup group)
            {
                if(group.enabled)PlaceDecorGroup(group);
                return new TerrainSolution(parts,issues,blockCells,decorSurface,grid,map);
            }

            private void PlaceDecorGroup(TerrainDecorGroup group)
            {
                int start=issues.Count;
                var layer=map.DecorLayer(group);
                if(layer==null)AddIssue(group.id,TerrainSlot.Attached,group.kit,Vector2.zero,"布置组的输出层不存在。");
                else if(map.Visible(layer))new DecorLayout(this,group,layer.kind).Build();
                for(int i=start;i<issues.Count;i++)issues[i].DecorGroup=group;
            }

            private sealed partial class DecorLayout
            {
                private readonly Solver owner;
                private readonly TerrainDecorGroup group;
                private readonly TerrainLayerKind layer;
                private readonly TerrainDecorCandidate[] candidates;
                private readonly TerrainDecorRegion[] regions;
                private readonly Rect[] allows, excludes;
                private readonly HashSet<string> reservedKeys=new HashSet<string>();
                private readonly List<Rect> occupied=new List<Rect>();
                private HashSet<string> familySourceKeys;
                private bool collectingFamilySources;
                private bool Vertical => group.side==TerrainSlot.Left || group.side==TerrainSlot.Right;
                private float Pitch => Mathf.Max(.25f,group.spacing)*1.25f;

                public DecorLayout(Solver solver,TerrainDecorGroup group,TerrainLayerKind layer)
                {
                    owner=solver; this.group=group; this.layer=layer;
                    regions=group.regions.Where(r=>r!=null && r.rect.width>0 && r.rect.height>0).ToArray();
                    allows=regions.Where(r=>r.kind==TerrainDecorRegionKind.Allow).Select(r=>r.rect).ToArray();
                    excludes=regions.Where(r=>r.kind==TerrainDecorRegionKind.Exclude).Select(r=>r.rect).ToArray();
                    candidates=group.ArtCandidates.Where(c=>c!=null && c.enabled && (group.family!=null || c.status==TerrainDecorStatus.Ready) &&
                        c.weight>0 && HasArt(c.art) && c.size.x>.01f && c.size.y>.01f &&
                        (group.family!=null || group.mode!=TerrainDecorMode.Cover || (c.span.x>=0 && c.span.y<=1 && c.span.y-c.span.x>.001f))).ToArray();
                }

                private void Problem(string key,Vector2 p,string message)
                {
                    if (!collectingFamilySources)
                        owner.AddIssue(key,TerrainSlot.Attached,group.kit,p*owner.cell,group.label+" · "+message);
                }

                public void Build()
                {
                    string familyPrefix=group.id+":family:";
                    if(group.family!=null && group.edits.Any(e=>e?.key!=null && e.key.StartsWith(familyPrefix,StringComparison.Ordinal)))
                    {
                        // Re-evaluate authored supports before applying overrides. An end replaced by a
                        // corner keeps its old edit record, but cannot leave a floating cap in the scene.
                        collectingFamilySources=true;
                        familySourceKeys=new HashSet<string>();
                        PlaceFamily();
                        collectingFamilySources=false;
                    }
                    foreach(var edit in group.edits.Concat(group.draftForeground && group.Foreground && group.accepted!=null
                        ? group.accepted : Enumerable.Empty<TerrainDecorEdit>()))
                    {
                        if(edit==null || string.IsNullOrEmpty(edit.key))continue;
                        bool adopted=group.draftForeground && group.Foreground && group.accepted!=null && group.accepted.Contains(edit);
                        if(!reservedKeys.Add(edit.key)){if(!adopted)Problem(edit.key,edit.position,"单件身份重复。");continue;}
                        bool missingSource=familySourceKeys!=null && edit.key.StartsWith(familyPrefix,StringComparison.Ordinal) &&
                            !familySourceKeys.Contains(edit.key);
                        if(missingSource && edit.attached && !edit.rebound)
                        {Problem(edit.key,edit.position,"原素材族位置已消失或已改为转接，人工记录保留，等待重附着。");continue;}
                        if(adopted && occupied.Any(r=>r.Overlaps(edit.footprint)))continue;
                        bool hasFootprint=!missingSource && edit.footprint.width>0 && edit.footprint.height>0;
                        if(hasFootprint && !adopted) occupied.Add(edit.footprint);
                        var rect=new Rect(edit.position-Vector2.Scale(edit.size,edit.pivot),edit.size);
                        if(!adopted && rect.width>0 && rect.height>0 && (!hasFootprint || edit.footprint!=rect)) occupied.Add(rect);
                        if(edit.deleted)continue;
                        if(!HasArt(edit.art) || edit.size.x<=0 || edit.size.y<=0){Problem(edit.key,edit.position,"人工画片缺少有效图件或尺寸。");continue;}
                        if(edit.attached && !HasSupport(edit)){Problem(edit.key,edit.position,"附着支撑已失效，保留人工记录，可重附着或转为构图物。");continue;}
                        if(excludes.Any(r=>r.Overlaps(rect)))Problem(edit.key,edit.position,"留白区与人工画片重叠。");
                        var made=Emit(edit.key,edit.art,rect,edit.uv.width>0 && edit.uv.height>0 ? edit.uv:edit.art.UV,
                            edit.position,edit.support,edit.side,edit.kit,edit.attached,edit.flip,edit.supportWidth,!adopted,edit.flipY);
                        if(made!=null)made.Locked=edit.locked;
                    }
                    if(group.family!=null){PlaceFamily();return;}
                    if(group.Foreground && group.draftForeground)return;
                    if(group.naturalCover && group.requireCoverRegion && allows.Length==0)return;
                    if(candidates.Length==0){Problem(group.id,Vector2.zero,"没有已启用、通过标定且适合此铺法的候选图件。");return;}
                    if(group.Foreground && allows.Length==0){Problem(group.id,Vector2.zero,"请先绘制前景允许区。");return;}
                    if(group.Foreground && !group.attached){FreeForeground();return;}
                    if(group.side!=TerrainSlot.Top && group.side!=TerrainSlot.Ceiling && !Vertical){
                        Problem(group.id,Vector2.zero,"请选择顶面、侧墙或顶棚作为支撑。");return;
                    }
                    foreach(var band in owner.grid.Bands())
                    {
                        if(band.Slot!=group.side || (!string.IsNullOrEmpty(group.kit) && band.Kit!=group.kit))continue;
                        float low=Vertical?Mathf.Min(band.Start.y,band.End.y):Mathf.Min(band.Start.x,band.End.x);
                        float margin=Mathf.Max(0,group.cornerClearance);
                        float high=low+band.Length-margin;
                        low+=margin;
                        if(high<=low)continue;
                        if(group.mode==TerrainDecorMode.Cover && group.naturalCover) NaturalCover(band,low,high);
                        else if(group.mode==TerrainDecorMode.Cover) Cover(band,low,high);
                        else Scatter(band,low,high);
                    }
                }

                private bool HasSupport(TerrainDecorEdit edit)
                {
                    var p=new TerrainPoint(edit.support.x,edit.support.y);
                    var normal=Normal(edit.side);
                    bool Surface(TerrainPoint t) =>owner.grid.TryGetKit(t,out string kit) &&
                        (string.IsNullOrEmpty(edit.kit) || kit==edit.kit) &&
                        !owner.grid.TryGetKit(t.Offset((int)normal.x,(int)normal.y),out _);
                    if(!Surface(p))return false;
                    if(edit.supportWidth<=0)return true;
                    int axis=normal.x==0?0:1;
                    float half=Mathf.Clamp(edit.supportWidth*.5f,0,128);
                    int min=Mathf.FloorToInt(edit.position[axis]-half+.0001f);
                    int max=Mathf.FloorToInt(edit.position[axis]+half-.0001f);
                    for(int i=min;i<=max;i++)
                        if(!Surface(axis==0?new TerrainPoint(i,p.y):new TerrainPoint(p.x,i)))return false;
                    return true;
                }

                private static Vector2 Normal(TerrainSlot side)
                {
                    switch(side){case TerrainSlot.Left:return Vector2.left;case TerrainSlot.Right:return Vector2.right;
                        case TerrainSlot.Ceiling:return Vector2.down;default:return Vector2.up;}
                }
                private Vector2 OnEdge(TerrainBand band,float along)
                    =>Vertical?new Vector2(band.Start.x,along):new Vector2(along,band.Start.y);

                private Vector2 Contact(TerrainBand band,Vector2 onEdge)
                {
                    var kit=owner.map.Kit(band.Kit);
                    var support=TerrainDecorGroup.SupportAt(onEdge,band.Slot);
                    bool onBlock=owner.blockCells.Contains(new TerrainPoint(support.x,support.y));
                    return onEdge+Normal(band.Slot)*TerrainDecorGroup.ContactOffset(kit,band.Slot,onBlock,group.offset,
                        owner.decorSurface.OffsetAt(kit,band.Slot,onEdge));
                }

                private string Salt(string key,Vector2 p)
                {
                    int seed=group.seed;
                    foreach(var region in regions)
                        if(region.kind==TerrainDecorRegionKind.Reroll && region.rect.Contains(p)) seed=unchecked(397*seed+region.seed);
                    return FormattableString.Invariant($"{key}:{seed}");
                }

                private Vector2 RerollPosition(string key, Vector2 point, Vector2 center, Vector2 jitter)
                {
                    if (!regions.Any(r=>r.kind==TerrainDecorRegionKind.Reroll && r.rect.Contains(point))) return point;
                    var salt = Salt(key,point);
                    var shift = new Vector2(Stable01(salt+"posX")-.5f,Stable01(salt+"posY")-.5f);
                    var next = center + Vector2.Scale(jitter,shift);
                    // Keep slots in their original local reroll region, including overlapping regions.
                    foreach(var r in regions)
                        if(r.kind==TerrainDecorRegionKind.Reroll && r.rect.Contains(point)!=r.rect.Contains(next)) return point;
                    return next;
                }

                private string EdgeKey(TerrainBand band,int index)
                    =>FormattableString.Invariant($"decor:{group.id}:{band.Kit}:{(int)group.side}:{(Vertical?band.Start.x:band.Start.y)}:{index}");

                private TerrainDecorCandidate ChooseArt(string salt)
                {
                    float choice=Stable01(salt+"art")*candidates.Sum(c=>c.weight);
                    foreach(var c in candidates){choice-=c.weight;if(choice<=0)return c;}
                    return candidates[candidates.Length-1];
                }

                private Vector2 ScaledSize(TerrainDecorCandidate c,string salt)
                {
                    float low=Mathf.Clamp(Mathf.Min(group.scaleRange.x,group.scaleRange.y),.05f,16);
                    float high=Mathf.Clamp(Mathf.Max(group.scaleRange.x,group.scaleRange.y),low,16);
                    return c.size*Mathf.Lerp(low,high,Stable01(salt+"size"));
                }

                private bool Spawn(string salt,int index)
                {
                    float density=Mathf.Clamp01(group.density);
                    if(group.clustered) {
                        // Neighbouring lattice sites share a broad cluster envelope.
                        int cluster=Mathf.FloorToInt(index/4f);
                        density*=Mathf.Lerp(.35f,1.4f,Stable01(group.id+":"+group.seed+":"+cluster));
                    }
                    return density>0 && Stable01(salt+"density")<density;
                }

                private bool Allowed(Vector2 p)
                    => allows.Length==0 || allows.Any(r=>p.x>=r.xMin && p.x<=r.xMax && p.y>=r.yMin && p.y<=r.yMax);

                private bool Blocked(Rect rect) => excludes.Any(r=>r.Overlaps(rect)) || occupied.Any(r=>r.Overlaps(rect));

                private bool CrossesJoinedWall(TerrainBand band, Rect bounds)
                {
                    int axis = Vertical ? 1 : 0;
                    int start = Vertical ? Mathf.Min(band.Start.y, band.End.y) : Mathf.Min(band.Start.x, band.End.x);
                    int end = start + band.Length;
                    if (bounds.min[axis] >= start && bounds.max[axis] <= end) return false;

                    // Directly beyond a concave join the adjacent wall occupies the air side of this band.
                    bool HasWallAt(float along)
                    {
                        var support = TerrainDecorGroup.SupportAt(OnEdge(band, along), group.side);
                        var air = support + new Vector2Int(band.OutwardX, band.OutwardY);
                        return owner.grid.TryGetKit(new TerrainPoint(air.x, air.y), out _);
                    }
                    return (bounds.min[axis] < start && HasWallAt(start - .5f)) ||
                           (bounds.max[axis] > end && HasWallAt(end + .5f));
                }

                private void Scatter(TerrainBand band,float low,float high)
                {
                    var placed=new List<float>();
                    float pitch=Pitch;
                    for(int i=Mathf.FloorToInt(low/pitch);i<=Mathf.FloorToInt(high/pitch);i++)
                    {
                        var key=EdgeKey(band,i);
                        if(reservedKeys.Contains(key))continue;
                        float baseAlong=(i+.5f)*pitch;
                        float along=baseAlong+(Stable01(key+":"+group.seed+"position")-.5f)*pitch*.18f;
                        var onEdge=RerollPosition(key,OnEdge(band,along),OnEdge(band,baseAlong),
                            (Vertical?Vector2.up:Vector2.right)*(pitch*.18f));
                        along=Vertical?onEdge.y:onEdge.x;
                        string salt=Salt(key,onEdge);
                        if(!Spawn(salt,i))continue;
                        if(TryPlace(key,salt,along,onEdge)) placed.Add(along);
                    }
                    if(group.mode!=TerrainDecorMode.Scatter || group.density<=0)return;
                    int axis=Vertical?1:0;
                    float line=OnEdge(band,low)[1-axis];
                    foreach(var interval in AllowedIntervals(allows,axis,line,low,high)){
                        float start=interval.x, end=interval.y;
                        if(end<=start || placed.Any(x=>x>=start && x<=end))continue;
                        float along=(start+end)*.5f;
                        if(placed.Any(x=>Mathf.Abs(x-along)<group.spacing))continue;
                        var point=OnEdge(band,along);
                        string key=FormattableString.Invariant($"decor:area:{group.id}:{band.Kit}:{group.side}:{point.x:R}:{point.y:R}");
                        if(!reservedKeys.Contains(key) && TryPlace(key,Salt(key,point),along,point))placed.Add(along);
                    }

                    bool TryPlace(string key,string salt,float along,Vector2 onEdge){
                        var c=ChooseArt(salt); var size=ScaledSize(c,salt);
                        float support=Mathf.Max(0,c.support)*size.x/c.size.x;
                        if(along-support*.5f<low || along+support*.5f>high)return false;
                        if(!Allowed(onEdge))return false;
                        var point=Contact(band,onEdge);
                        bool flip=c.mirror && Stable01(salt+"mirror")<.5f;
                        var pivot=c.pivot;if(flip)pivot.x=1-pivot.x;
                        var rect=new Rect(point-Vector2.Scale(size,pivot),size);
                        if(Blocked(rect) || CrossesJoinedWall(band,rect))return false;
                        return Emit(key,c.art,rect,c.art.UV,point,TerrainDecorGroup.SupportAt(onEdge,group.side),group.side,band.Kit,true,flip,support,false)!=null;
                    }
                }

                private void FreeForeground()
                {
                    var visited=new HashSet<Vector2Int>();
                    float pitch=Pitch;
                    foreach(var area in allows)
                    {
                        int x0=Mathf.FloorToInt(area.xMin/pitch),x1=Mathf.CeilToInt(area.xMax/pitch);
                        int y0=Mathf.FloorToInt(area.yMin/pitch),y1=Mathf.CeilToInt(area.yMax/pitch);
                        if(((long)x1-x0)*((long)y1-y0)>16000){Problem(group.id,area.center,"布置区过大，请缩小区域或增大间距。");continue;}
                        for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++)
                        {
                            if(!visited.Add(new Vector2Int(x,y)))continue;
                            string key=FormattableString.Invariant($"decor:{group.id}:area:{x}:{y}");
                            if(reservedKeys.Contains(key))continue;
                            var center=new Vector2((x+.5f)*pitch,(y+.5f)*pitch);string placement=key+":"+group.seed;
                            var point=center+(new Vector2(Stable01(placement+"x"),Stable01(placement+"y"))-Vector2.one*.5f)*(pitch*.18f);
                            point=RerollPosition(key,point,center,Vector2.one*(pitch*.18f));
                            string salt=Salt(key,point);
                            if(!Spawn(salt,x+17*y))continue;
                            if(!Allowed(point))continue;
                            var c=ChooseArt(salt);var size=ScaledSize(c,salt);
                            bool flip=c.mirror && Stable01(salt+"mirror")<.5f;
                            var pivot=c.pivot;if(flip)pivot.x=1-pivot.x;
                            var rect=new Rect(point-Vector2.Scale(size,pivot),size);
                            if(!Blocked(rect))Emit(key,c.art,rect,c.art.UV,point,default,group.side,null,false,flip,0,false);
                        }
                    }
                }

                private void Cover(TerrainBand band,float low,float high)
                {
                    int axis=Vertical?1:0;
                    float step=candidates.Min(c=>c.size[axis]*(c.span.y-c.span.x));
                    if(step<.10f){Problem(group.id,OnEdge(band,low),"连续纹理的有效跨度不足 0.1 格。");return;}
                    for(int i=Mathf.FloorToInt(low/step);i<Mathf.CeilToInt(high/step);i++)
                    {
                        float a=Mathf.Max(low,i*step),b=Mathf.Min(high,(i+1)*step);
                        if(b-a<.0001f)continue;
                        var key=EdgeKey(band,i);
                        var onEdge=OnEdge(band,(a+b)*.5f);
                        var segments = new List<float>{a,b};
                        int cross = 1-axis;
                        owner.decorSurface.AddCuts(band,a,b,segments);
                        if (owner.blockCells.Count>0 && (owner.map.Kit(band.Kit)?.Rule(group.side)?.offset ?? 0)!=0)
                            for (int at=Mathf.FloorToInt(a)+1; at<b; at++)
                                if (Contact(band,OnEdge(band,at-.5f))[cross]!=Contact(band,OnEdge(band,at+.5f))[cross])
                                    segments.Add(at);
                        foreach(var zone in regions)
                            if(zone.kind != TerrainDecorRegionKind.Exclude &&
                                zone.rect.min[cross] <= onEdge[cross] && zone.rect.max[cross] >= onEdge[cross])
                                AddLimits(segments,zone.rect,axis,a,b);
                        segments.Sort();
                        for(int n=1;n<segments.Count;n++)
                        {
                            float start=segments[n-1],end=segments[n];
                            if(end-start < .0001f) continue;
                            var surface = OnEdge(band,(start+end)*.5f);
                            if(Allowed(surface))
                                CoverInterval(band,key,Salt(key,surface),axis,i*step,Contact(band,surface),start,end);
                        }
                    }
                }

                private static void AddLimits(List<float> cuts,Rect rect,int axis,float low,float high)
                {
                    float a=rect.min[axis], b=rect.max[axis];
                    if(a>low && a<high) cuts.Add(a);
                    if(b>low && b<high) cuts.Add(b);
                }

                private void CoverInterval(TerrainBand band,string key,string salt,int axis,float origin,
                    Vector2 contact,float low,float high)
                {
                    var candidate=ChooseArt(salt);
                    bool flip=candidate.mirror && !Vertical && Stable01(salt+"mirror")<.5f;
                    var rect=new Rect(contact-Vector2.Scale(candidate.size,candidate.pivot),candidate.size);
                    var cuts=new List<float>{low,high};
                    int cross=1-axis;
                    void Subtract(Rect blocker)
                    {
                        if(blocker.min[cross]<rect.max[cross] && blocker.max[cross]>rect.min[cross])
                            AddLimits(cuts,blocker,axis,low,high);
                    }
                    foreach(var zone in excludes) Subtract(zone);
                    foreach(var zone in occupied) Subtract(zone);
                    cuts.Sort();

                    for(int n=1;n<cuts.Count;n++)
                    {
                        float start=cuts[n-1],end=cuts[n];
                        if(end-start<.0001f)continue;
                        if(Vertical){rect.yMin=start; rect.yMax=end;}
                        else{rect.xMin=start; rect.xMax=end;}
                        if(Blocked(rect)) continue;
                        string pieceKey=key+FormattableString.Invariant($":{Mathf.RoundToInt(start*10000)}");
                        if(reservedKeys.Contains(pieceKey))continue;

                        float span=candidate.size[axis];
                        float u0=flip ? candidate.span.y-(end-origin)/span : candidate.span.x+(start-origin)/span;
                        var atlas=candidate.art.UV;
                        var pos=atlas.position;
                        var size=atlas.size;
                        pos[axis]+=size[axis]*u0;
                        size[axis]*=(end-start)/span;
                        var surface=OnEdge(band,(start+end)*.5f);
                        Emit(pieceKey,candidate.art,rect,new Rect(pos,size),Contact(band,surface),
                            TerrainDecorGroup.SupportAt(surface,group.side),group.side,band.Kit,true,flip,end-start,false);
                    }
                }

                private TerrainPart Emit(string key,TerrainArt art,Rect rect,Rect uv,Vector2 point,
                    Vector2Int support,TerrainSlot side,string kit,bool attached,bool flip,float supportWidth,bool manual,bool flipY=false)
                {
                    if (collectingFamilySources) { familySourceKeys.Add(key); return new TerrainPart(); }
                    var p=owner.AddRectangle(key,kit,TerrainSlot.Attached,layer,art,null,rect,group.tint,null,
                        manual?"地图中的人工修整。":group.label+" · 地图坐标规则生成。",layerId:group.outputLayerId);
                    if(p==null)return null;
                    p.DecorGroup=group;p.DecorAttached=attached;p.DecorAnchor=point;p.DecorSupport=support;
                    p.DecorSide=side;p.DecorSupportWidth=supportWidth;
                    p.UV=uv;p.FlipX=flip;p.FlipY=flipY;p.Overridden=manual;p.Start=p.End=point*owner.cell;
                    return p;
                }
            }
        }
    }
}
