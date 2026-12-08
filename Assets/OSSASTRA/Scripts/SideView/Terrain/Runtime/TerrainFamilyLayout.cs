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
            private sealed partial class DecorLayout
            {
                private const float EdgeEpsilon = .0001f;

                // Low/high increase in map coordinates, regardless of the direction the loop is traversed.
                private sealed class FamilyRun
                {
                    internal TerrainBand band;
                    internal float low, high, start, end;
                    internal bool lowJoined, highJoined;
                    internal int Axis => band.Start.x == band.End.x ? 1 : 0;
                    internal float Line => Axis == 0 ? band.Start.y : band.Start.x;
                    internal Vector2 At(float along) => Axis == 0 ? new Vector2(along,Line) : new Vector2(Line,along);
                }

                private static List<Vector2> AllowedIntervals(IEnumerable<Rect> areas, int axis, float line, float low, float high)
                {
                    var ranges = new List<Vector2>();
                    foreach (var area in areas)
                    {
                        if (line < area.min[1-axis] || line > area.max[1-axis]) continue;
                        var range = new Vector2(Mathf.Max(low,area.min[axis]),Mathf.Min(high,area.max[axis]));
                        if (range.y-range.x > EdgeEpsilon) ranges.Add(range);
                    }
                    ranges.Sort((a,b) => a.x.CompareTo(b.x));
                    var merged = new List<Vector2>();
                    foreach (var range in ranges)
                    {
                        int last = merged.Count-1;
                        if (last < 0 || range.x > merged[last].y + EdgeEpsilon) merged.Add(range);
                        else merged[last] = new Vector2(merged[last].x,Mathf.Max(merged[last].y,range.y));
                    }
                    return merged;
                }

                // Loop adjacency distinguishes the two islands that may touch at a single vertex.
                private sealed class FamilyContour
                {
                    internal List<TerrainBand> bands;
                    internal Rect bounds;
                }

                // TerrainGrid replaces its loop objects when occupancy changes. Sharing these
                // derived bands across families never keeps a discarded map or loop alive.
                private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TerrainLoop,FamilyContour>
                    contours=new System.Runtime.CompilerServices.ConditionalWeakTable<TerrainLoop,FamilyContour>();

                private FamilyContour MeasureContour(TerrainLoop loop)
                {
                    var bands=FamilyBands(loop);
                    var p=loop.Points[0];
                    int left=p.x,right=p.x,bottom=p.y,top=p.y;
                    foreach(var band in bands){
                        left=Math.Min(left,band.End.x);right=Math.Max(right,band.End.x);
                        bottom=Math.Min(bottom,band.End.y);top=Math.Max(top,band.End.y);
                    }
                    return new FamilyContour{bands=bands,bounds=Rect.MinMaxRect(left,bottom,right,top)};
                }

                private List<TerrainBand> FamilyBands(TerrainLoop loop)
                {
                    var result = new List<TerrainBand>();
                    var points = loop.Points;
                    for (int i=0; i<points.Count; i++)
                    {
                        var a=points[i]; var b=points[(i+1)%points.Count];
                        var side = b.x>a.x ? TerrainSlot.Ceiling : b.x<a.x ? TerrainSlot.Top :
                            b.y>a.y ? TerrainSlot.Right : TerrainSlot.Left;
                        var support = TerrainDecorGroup.SupportAt(new Vector2((a.x+b.x)*.5f,(a.y+b.y)*.5f),side);
                        owner.grid.TryGetKit(new TerrainPoint(support.x,support.y),out var kit);
                        int last=result.Count-1;
                        if (last>=0 && result[last].Slot==side && result[last].Kit==kit)
                            result[last]=new TerrainBand(result[last].Start,b,side,kit);
                        else result.Add(new TerrainBand(a,b,side,kit));
                    }
                    if (result.Count>1)
                    {
                        int last=result.Count-1;
                        if (result[0].Kit==result[last].Kit && result[0].Slot==result[last].Slot)
                        {
                            result[0]=new TerrainBand(result[last].Start,result[0].End,result[0].Slot,result[0].Kit);
                            result.RemoveAt(last);
                        }
                    }
                    return result;
                }

                private string FamilyKey(TerrainFamilyRole role, TerrainSlot side, TerrainSlot other, string kit, Vector2 p)
                    => FormattableString.Invariant($"{group.id}:family:{role}:{side}:{other}:{group.outputLayerId}:{kit}:{p.x:R}:{p.y:R}");

                private TerrainFamilyMember PickFamily(IEnumerable<TerrainFamilyMember> pool, string key, Vector2 point)
                {
                    var choices=pool.ToArray();
                    if (choices.Length==0) return null;
                    float w=Stable01(Salt(key,point))*choices.Sum(c=>c.weight);
                    foreach (var c in choices) { w-=c.weight; if(w<=0)return c; }
                    return choices[choices.Length-1];
                }

                private List<FamilyRun> FamilyRanges(TerrainBand band, ref bool hit, ref bool wrongKit)
                {
                    var runs=new List<FamilyRun>();
                    int axis=band.Start.x==band.End.x ? 1 : 0;
                    float line=axis==0 ? band.Start.y : band.Start.x;
                    float low=axis==0 ? Mathf.Min(band.Start.x,band.End.x) : Mathf.Min(band.Start.y,band.End.y);
                    var selected=AllowedIntervals(allows,axis,line,low,low+band.Length);
                    if (selected.Count==0) return runs;
                    hit=true;
                    if (!string.IsNullOrEmpty(group.kit) && band.Kit!=group.kit) { wrongKit=true; return runs; }
                    var blocked=AllowedIntervals(excludes,axis,line,low,low+band.Length);
                    foreach (var span in selected)
                    {
                        float from=span.x;
                        foreach (var cut in blocked)
                        {
                            if (cut.y<=from) continue;
                            if (cut.x>=span.y) break;
                            Add(from,Mathf.Min(span.y,cut.x));
                            from=Mathf.Max(from,cut.y);
                        }
                        Add(from,span.y);
                    }
                    return runs;
                    void Add(float a,float b)
                    {
                        if(b-a>EdgeEpsilon)runs.Add(new FamilyRun {band=band,low=a,high=b,start=a,end=b});
                    }
                }

                private void PlaceFamily()
                {
                    if(allows.Length==0)return;
                    string prefix=group.id+":family:";
                    var members=candidates.OfType<TerrainFamilyMember>().Where(c=>TerrainFamily.Compatible(c,group.FamilyMembers) && c.span.x>=0 && c.span.y<=1 &&
                        c.span.y-c.span.x>EdgeEpsilon).ToArray();
                    if(members.Length==0){Problem(prefix,allows[0].center,"素材族缺少启用且具有有效图像、尺寸与接点的候选。");return;}
                    bool hit=false,wrongKit=false;
                    int segmentCount=0;
                    foreach(var loop in owner.grid.Loops())
                    {
                        if(!contours.TryGetValue(loop,out var contour))
                            contour=contours.GetValue(loop,MeasureContour);
                        var box=contour.bounds;
                        if(!allows.Any(r=>r.xMin<=box.xMax && r.xMax>=box.xMin && r.yMin<=box.yMax && r.yMax>=box.yMin))continue;
                        var bands=contour.bands;
                        var spans=new List<FamilyRun>[bands.Count];
                        for(int i=0;i<bands.Count;i++) {
                            spans[i]=FamilyRanges(bands[i],ref hit,ref wrongKit);
                            segmentCount+=spans[i].Count;
                        }
                        if(!group.family.sparse)
                            for(int i=0;i<bands.Count;i++)
                            {
                                int next=(i+1)%bands.Count;
                                var before=bands[i]; var after=bands[next];
                                if(before.Slot==after.Slot || before.Kit!=after.Kit)continue;
                                var v=new Vector2(before.End.x,before.End.y);
                                FamilyRun AtVertex(List<FamilyRun> pieces) => pieces.FirstOrDefault(r =>
                                    Mathf.Abs(r.low-v[r.Axis])<EdgeEpsilon || Mathf.Abs(r.high-v[r.Axis])<EdgeEpsilon);
                                var a=AtVertex(spans[i]); var b=AtVertex(spans[next]);
                                if(a!=null && b!=null)FamilyJoint(a,b,v,members);
                            }
                        foreach(var list in spans)
                            foreach(var run in list)FamilyStraight(run,members);
                    }
                    if(segmentCount==0)
                        Problem(prefix,allows[0].center,!hit ? "笔画未碰到外露地边。" :
                            wrongKit ? "笔画命中的地边与当前套件不匹配。" : "笔画命中的地边均处在留白区。");
                }

                private void FamilyJoint(FamilyRun a,FamilyRun b,Vector2 vertex,TerrainFamilyMember[] members)
                {
                    var na=Normal(a.band.Slot); var nb=Normal(b.band.Slot);
                    var role=na.x*nb.y-na.y*nb.x>0 ? TerrainFamilyRole.Convex : TerrainFamilyRole.Concave;
                    string key=FamilyKey(role,a.band.Slot,b.band.Slot,a.band.Kit,vertex);
                    bool aLow=Mathf.Abs(vertex[a.Axis]-a.low)<EdgeEpsilon, bLow=Mathf.Abs(vertex[b.Axis]-b.low)<EdgeEpsilon;
                    var qa=a.At(vertex[a.Axis]+(aLow?1:-1)*Mathf.Min(.01f,(a.high-a.low)*.5f));
                    var qb=b.At(vertex[b.Axis]+(bLow?1:-1)*Mathf.Min(.01f,(b.high-b.low)*.5f));
                    var anchor=vertex+(Contact(a.band,qa)-qa)+(Contact(b.band,qb)-qb);
                    float Endpoint(FamilyRun run,bool atLow,TerrainFamilyMember m)
                    {
                        float length=m.coverSide==run.band.Slot ? m.cornerLengths.x : m.cornerLengths.y;
                        return anchor[run.Axis]+(atLow ? length : -length);
                    }
                    bool Fits(FamilyRun run,bool atLow,TerrainFamilyMember m)
                    {
                        float end=Endpoint(run,atLow,m);
                        return end>=run.start-EdgeEpsilon && end<=run.end+EdgeEpsilon;
                    }
                    var roles=members.Where(m=>m.Matches(role,a.band.Slot,b.band.Slot)).ToArray();
                    var m=PickFamily(roles.Where(c=>c.cornerLengths.x>0 && c.cornerLengths.y>0 &&
                        Fits(a,aLow,c) && Fits(b,bLow,c)),key,vertex);
                    if(m==null){Problem(key,vertex,roles.Length==0 ? "素材族缺少此方向的"+RoleName(role)+"接件。" : "相邻边的剩余长度不足以容纳转角接点。");return;}
                    var rect=new Rect(anchor-Vector2.Scale(m.size,m.pivot),m.size);
                    if(!reservedKeys.Contains(key) && Blocked(rect)){Problem(key,vertex,"转角接点与留白或人工占位相交。");return;}
                    void Reserve(FamilyRun run,bool atLow)
                    {
                        float end=Endpoint(run,atLow,m);
                        if(atLow){run.lowJoined=true;run.start=end;}
                        else{run.highJoined=true;run.end=end;}
                    }
                    Reserve(a,aLow); Reserve(b,bLow);
                    if(reservedKeys.Contains(key))return;
                    var p=Emit(key,m.art,rect,m.art.UV,anchor,TerrainDecorGroup.SupportAt(qa,a.band.Slot),
                        a.band.Slot,a.band.Kit,true,m.flipX,0,false,m.flipY);
                    if(p!=null)p.Reason=group.family.label+" · "+RoleName(role);
                }

                private static string RoleName(TerrainFamilyRole role)
                {
                    switch(role)
                    {
                        case TerrainFamilyRole.LowEnd:return "起端";
                        case TerrainFamilyRole.HighEnd:return "末端";
                        case TerrainFamilyRole.Short:return "短段";
                        case TerrainFamilyRole.Convex:return "凸角";
                        case TerrainFamilyRole.Concave:return "凹角";
                        default:return "直段";
                    }
                }

                private static Vector2 FamilySpan(TerrainFamilyMember member)
                {
                    switch(member.role) {
                        case TerrainFamilyRole.LowEnd: return new Vector2(0,member.span.y);
                        case TerrainFamilyRole.HighEnd: return new Vector2(member.span.x,1);
                        case TerrainFamilyRole.Straight: return member.span;
                        default: return new Vector2(0,1);
                    }
                }

                private static float FamilyLength(TerrainFamilyMember m,int axis)
                {
                    var active=FamilySpan(m);
                    return (active.y-active.x)*m.size[axis];
                }

                private void FamilyStraight(FamilyRun run,TerrainFamilyMember[] members)
                {
                    float room=run.end-run.start;
                    if(room<=EdgeEpsilon)return;
                    var side=run.band.Slot;
                    var center=run.At((run.start+run.end)*.5f);
                    string key=FamilyKey(TerrainFamilyRole.Straight,side,side,run.band.Kit,center);
                    var sideParts=members.Where(m=>m.coverSide==side).ToArray();
                    var straight=sideParts.Where(m=>m.role==TerrainFamilyRole.Straight && FamilyLength(m,run.Axis)>.05f).ToArray();
                    if(straight.Length==0){Problem(key,center,"素材族没有适用于此方向的直段。");return;}
                    if(group.family.sparse){FamilyScatter(run,straight);return;}
                    TerrainFamilyMember End(TerrainFamilyRole role,float at)
                        => PickFamily(sideParts.Where(c=>c.role==role && FamilyLength(c,run.Axis)>.01f && c.support<=room+EdgeEpsilon),
                            FamilyKey(role,side,side,run.band.Kit,run.At(at)),run.At(at));
                    var low=run.lowJoined ? null : End(TerrainFamilyRole.LowEnd,run.start);
                    var high=run.highJoined ? null : End(TerrainFamilyRole.HighEnd,run.end);
                    float lowLength=low==null ? 0 : FamilyLength(low,run.Axis);
                    float highLength=high==null ? 0 : FamilyLength(high,run.Axis);
                    if(!run.lowJoined && !run.highJoined &&
                        (lowLength+highLength>room || room<straight.Min(c=>FamilyLength(c,run.Axis))))
                    {
                        var shortPart=PickFamily(sideParts.Where(c=>c.role==TerrainFamilyRole.Short &&
                            Mathf.Max(FamilyLength(c,run.Axis),c.support)<=room+EdgeEpsilon),key+"short",center);
                        if(shortPart==null){Problem(key,center,"短边不足以安放两端，素材族缺少可容纳的整丛。");return;}
                        float w=FamilyLength(shortPart,run.Axis),a=(run.start+run.end-w)*.5f;
                        FamilySlice(run,shortPart,a,a+w,a);
                        return;
                    }
                    if(lowLength+highLength>room+EdgeEpsilon){Problem(key,center,"转角预留后，余长不足以安放自然端头。");return;}
                    if(low!=null){FamilySlice(run,low,run.start,run.start+lowLength,run.start);run.start+=lowLength;}
                    if(high!=null){FamilySlice(run,high,run.end-highLength,run.end,run.end-highLength);run.end-=highLength;}
                    if(run.end-run.start<=EdgeEpsilon)return;
                    var cuts=new List<float>{run.start,run.end};
                    foreach(var region in regions)
                        if(region.kind==TerrainDecorRegionKind.Reroll && region.rect.min[1-run.Axis]<=run.Line &&
                            region.rect.max[1-run.Axis]>=run.Line)AddLimits(cuts,region.rect,run.Axis,run.start,run.end);
                    owner.decorSurface.AddCuts(run.band,run.start,run.end,cuts);
                    if((owner.map.Kit(run.band.Kit)?.Rule(side)?.offset ?? 0)!=0 && owner.blockCells.Count>0)
                        for(int x=Mathf.FloorToInt(run.start)+1;x<run.end;x++)
                            if(Mathf.Abs(Contact(run.band,run.At(x-.01f))[1-run.Axis]-
                                Contact(run.band,run.At(x+.01f))[1-run.Axis])>EdgeEpsilon)cuts.Add(x);
                    cuts.Sort();
                    for(int i=1;i<cuts.Count;i++)
                        if(cuts[i]-cuts[i-1]>EdgeEpsilon)FillFamilySpan(run,straight,cuts[i-1],cuts[i]);
                }

                private void FillFamilySpan(FamilyRun run,TerrainFamilyMember[] straight,float from,float to)
                {
                    var side=run.band.Slot;
                    // Choose variation on a repeating world-anchored rhythm. Cutting the end of a brush
                    // or rerolling one rectangle then preserves all tiles away from that rectangle.
                    var sequence=new TerrainFamilyMember[straight.Length==2 ? 12 : 13];
                    float period=0;
                    string lineKey=FamilyKey(TerrainFamilyRole.Straight,side,side,run.band.Kit,run.At(0));
                    var sample=run.At((from+to)*.5f);
                    for(int i=0;i<sequence.Length;i++)
                    {
                        var pool=straight.AsEnumerable();
                        if(straight.Length>1 && i>0)pool=pool.Where(c=>c!=sequence[i-1]);
                        if(straight.Length>2 && i==sequence.Length-1)pool=pool.Where(c=>c!=sequence[0]);
                        var selected=PickFamily(pool,lineKey+":"+i,sample);
                        sequence[i]=selected; period+=FamilyLength(selected,run.Axis);
                    }
                    // Equal-length modules can align their actual texture seam to the junction while
                    // preserving the spatial variation index. Whole grid steps keep the same phase.
                    float unit=FamilyLength(straight[0],run.Axis),phase=0;
                    if((run.lowJoined || run.highJoined) && straight.All(c=>Mathf.Abs(FamilyLength(c,run.Axis)-unit)<EdgeEpsilon))
                        phase=Mathf.Repeat(run.lowJoined ? run.start : run.end,unit);
                    int first=Mathf.FloorToInt((from-phase)/period),last=Mathf.FloorToInt((to-phase)/period);
                    for(int cycle=first;cycle<=last;cycle++){
                        float cursor=phase+cycle*period;
                        foreach(var item in sequence){
                            float width=FamilyLength(item,run.Axis),a=Mathf.Max(from,cursor),b=Mathf.Min(to,cursor+width);
                            if(b-a>EdgeEpsilon){
                                float origin=cursor;
                                if(run.lowJoined && Mathf.Abs(a-run.start)<EdgeEpsilon)origin=a;
                                if(run.highJoined && Mathf.Abs(b-run.end)<EdgeEpsilon)origin=b-width;
                                FamilySlice(run,item,a,b,origin);
                            }
                            cursor+=width;
                        }
                    }
                }

                private void FamilySlice(FamilyRun run,TerrainFamilyMember m,float low,float high,float origin)
                {
                    int axis=run.Axis;
                    var surface=run.At((low+high)*.5f); var contact=Contact(run.band,surface);
                    var pos=contact-Vector2.Scale(m.size,m.pivot); var size=m.size;
                    pos[axis]=low; size[axis]=high-low;
                    var rect=new Rect(pos,size);
                    string key=FamilyKey(m.role,run.band.Slot,run.band.Slot,run.band.Kit,run.At(low));
                    if(reservedKeys.Contains(key))return;
                    if(Blocked(rect)){Problem(key,surface,"此段与留白或人工占位相交。");return;}
                    if(FacingTerrain(run,low,high,rect)){Problem(key,surface,"相对地形挤占了图件需要的净高或净宽。");return;}
                    var uv=m.art.UV; pos=uv.position; size=uv.size;
                    float fraction=(high-low)/m.size[axis];
                    float start=FamilySpan(m).x+(low-origin)/m.size[axis];
                    // Clip in placed coordinates before looking up the corresponding interval in the atlas.
                    bool flipAlongRun=axis==0 ? m.flipX : m.flipY;
                    float sourceStart=flipAlongRun ? 1f-start-fraction : start;
                    pos[axis]+=size[axis]*sourceStart;
                    size[axis]*=fraction;
                    var p=Emit(key,m.art,rect,new Rect(pos,size),contact,TerrainDecorGroup.SupportAt(surface,run.band.Slot),
                        run.band.Slot,run.band.Kit,true,m.flipX,Mathf.Min(high-low,m.support),false,m.flipY);
                    if(p!=null)p.Reason=group.family.label+" · "+RoleName(m.role);
                }

                private bool FacingTerrain(FamilyRun run,float low,float high,Rect rect)
                {
                    int axis=run.Axis, cross=1-axis;
                    bool positive=Normal(run.band.Slot)[cross]>0;
                    float near=positive ? run.Line : rect.min[cross], far=positive ? rect.max[cross] : run.Line;
                    if(far-near<=EdgeEpsilon || high-low<=EdgeEpsilon)return false;
                    int first=Mathf.FloorToInt(low+EdgeEpsilon), last=Mathf.CeilToInt(high-EdgeEpsilon);
                    int bottom=Mathf.FloorToInt(near+EdgeEpsilon), top=Mathf.CeilToInt(far-EdgeEpsilon);
                    // An unusually large user-specified image should cost at most a scan of the occupied tiles.
                    if((long)(last-first)*(top-bottom)>owner.grid.Count)
                        return owner.grid.Tiles.Any(t=>Inside(t.point));
                    for(int x=first;x<last;x++)
                        for(int y=bottom;y<top;y++)
                            if(owner.grid.TryGetKit(axis==0 ? new TerrainPoint(x,y) : new TerrainPoint(y,x),out _))return true;
                    return false;
                    bool Inside(TerrainPoint p)
                    {
                        int along=axis==0 ? p.x : p.y, depth=axis==0 ? p.y : p.x;
                        return along>=first && along<last && depth>=bottom && depth<top;
                    }
                }

                private void FamilyScatter(FamilyRun run,TerrainFamilyMember[] straight)
                {
                    int count=0;
                    bool sampled=false,supported=false,obstructed=false;
                    float pitch=Pitch;
                    for(int i=Mathf.FloorToInt(run.start/pitch);i<=Mathf.FloorToInt(run.end/pitch);i++)
                    {
                        var gridPoint=run.At((i+.5f)*pitch);
                        var key=FamilyKey(TerrainFamilyRole.Straight,run.band.Slot,run.band.Slot,run.band.Kit,gridPoint);
                        float at=gridPoint[run.Axis]+(Stable01(key+group.seed+"jitter")-.5f)*pitch*.18f;
                        var surface=run.At(at); var salt=Salt(key,surface);
                        if(!Spawn(salt,i))continue;
                        sampled=true;
                        var m=PickFamily(straight,key,surface); var size=ScaledSize(m,salt);
                        float width=Mathf.Max(0,m.support)*size[run.Axis]/m.size[run.Axis];
                        if(at-width*.5f<run.start || at+width*.5f>run.end)continue;
                        supported=true;
                        if(reservedKeys.Contains(key)){count++;continue;}
                        var contact=Contact(run.band,surface); bool randomMirror=m.mirror && Stable01(salt+"mirror")<.5f;
                        var pivot=m.pivot; if(randomMirror)pivot.x=1-pivot.x;
                        var rect=new Rect(contact-Vector2.Scale(size,pivot),size);
                        if(Blocked(rect) || FacingTerrain(run,rect.min[run.Axis],rect.max[run.Axis],rect)){obstructed=true;continue;}
                        var p=Emit(key,m.art,rect,m.art.UV,contact,TerrainDecorGroup.SupportAt(surface,run.band.Slot),
                            run.band.Slot,run.band.Kit,true,m.flipX ^ randomMirror,width,false,m.flipY);
                        if(p!=null){p.Reason=group.family.label+" · 稀疏点缀";count++;}
                    }
                    if(count==0)Problem(group.id+":family:scatter",run.At((run.start+run.end)*.5f),
                        !sampled ? "此段按当前密度、种子与点缀间距抽中 0 件。" :
                        !supported ? "采样点可用的支撑长度放不下图件。" :
                        obstructed ? "采样图件被留白、人工占位或对面地形挡住。" : "此段未生成点缀。");
                }
            }
        }
    }
}
