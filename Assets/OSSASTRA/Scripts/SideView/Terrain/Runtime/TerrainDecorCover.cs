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
                private void NaturalCover(TerrainBand band,float low,float high)
                {
                    var eligible=candidates.Where(c=>c.coverSide==group.side && !string.IsNullOrEmpty(c.coverJoin)).ToArray();
                    if(eligible.Length==0){Problem(group.id,OnEdge(band,low),"本方向缺少已标定接点的覆盖件。");return;}
                    int axis=Vertical?1:0, cross=1-axis;
                    var cuts=new List<float>{low,high};
                    owner.decorSurface.AddCuts(band,low,high,cuts);
                    var edge=OnEdge(band,low);
                    foreach(var region in regions){
                        var area=region.rect;
                        if(area.min[cross]<=edge[cross] && area.max[cross]>=edge[cross])AddLimits(cuts,area,axis,low,high);
                    }
                    var blockers=excludes.Concat(occupied).ToArray();
                    foreach(var area in blockers)AddLimits(cuts,area,axis,low,high);
                    for(int k=Mathf.FloorToInt(low)+1;k<high;k++)cuts.Add(k);
                    cuts.Sort();
                    float start=low,end=low,contactLine=0;
                    string runSeed=null;
                    for(int i=1;i<cuts.Count;i++){
                        float a=cuts[i-1],b=cuts[i];if(b-a<.0001f)continue;
                        var point=OnEdge(band,(a+b)*.5f);
                        var contact=Contact(band,point);
                        float inner=eligible.Min(c=>contact[cross]-c.size[cross]*c.pivot[cross]);
                        float outer=eligible.Max(c=>contact[cross]+c.size[cross]*(1-c.pivot[cross]));
                        bool open=Allowed(point) && !blockers.Any(r=>r.min[axis]<b && r.max[axis]>a && r.min[cross]<outer && r.max[cross]>inner);
                        string seed=Salt(EdgeKey(band,0),point);
                        if(end>start && (!open || runSeed!=seed || Mathf.Abs(contact[cross]-contactLine)>.001f)){
                            NaturalRun(band,start,end,eligible,axis);start=end=b;
                        }
                        if(!open){start=end=b;continue;}
                        if(end<=start)start=a;
                        end=b;contactLine=contact[cross];runSeed=seed;
                    }
                    if(end>start)NaturalRun(band,start,end,eligible,axis);
                }

                private static Vector2 CoverUvRange(TerrainDecorCandidate c)
                {
                    switch(c.coverRole){
                        case TerrainCoverRole.LeftEnd:return new Vector2(0,c.span.y);
                        case TerrainCoverRole.RightEnd:return new Vector2(c.span.x,1);
                        case TerrainCoverRole.Middle:return c.span;
                        default:return new Vector2(0,1);
                    }
                }

                private void NaturalRun(TerrainBand band,float low,float high,TerrainDecorCandidate[] eligible,int axis)
                {
                    float Width(TerrainDecorCandidate c){var uv=CoverUvRange(c);return c.size[axis]*(uv.y-uv.x);}
                    string slot=EdgeKey(band,Mathf.RoundToInt(low*1000)) + ":cover";
                    string salt=Salt(slot,OnEdge(band,low+.001f));
                    TerrainDecorCandidate previousMiddle=null;
                    TerrainDecorCandidate Pick(TerrainCoverRole role,string joint,float available,string sample)
                    {
                        var pool=eligible.Where(c=>c.coverRole==role && (joint==null || c.coverJoin==joint) &&
                            Width(c)>.05f && Width(c)<=available+.0001f && c.support<=available+.0001f &&
                            (role!=TerrainCoverRole.LeftEnd || eligible.Any(r=>r.coverRole==TerrainCoverRole.RightEnd &&
                                r.coverJoin==c.coverJoin && Mathf.Max(Width(r),r.support)<=available-Width(c)+.0001f))).ToArray();
                        if(pool.Length==0)return null;
                        if(role==TerrainCoverRole.Middle && pool.Length>1 && previousMiddle!=null)
                            pool=pool.Where(c=>c!=previousMiddle).ToArray();
                        float weight=Stable01(sample)*pool.Sum(c=>c.weight);
                        foreach(var c in pool){weight-=c.weight;if(weight<=0)return c;}
                        return pool[pool.Length-1];
                    }

                    var sequence=new List<TerrainDecorCandidate>();
                    var starts=new List<float>();
                    float room=high-low, cursor=low;
                    var left=Pick(TerrainCoverRole.LeftEnd,null,room,salt+"L");
                    var right=left==null?null:Pick(TerrainCoverRole.RightEnd,left.coverJoin,room-Width(left),salt+"R");
                    if(left!=null && right!=null){
                        sequence.Add(left);
                        // Keep complete middle tiles on a world-anchored rhythm. Subtracting a hole or
                        // extending the left endpoint then changes only the two pieces by that endpoint.
                        string rhythm=Salt(EdgeKey(band,0),OnEdge(band,(low+high)*.5f));
                        var repeat=new List<TerrainDecorCandidate>();
                        for(int i=0;i<19;i++){
                            var mid=Pick(TerrainCoverRole.Middle,left.coverJoin,float.PositiveInfinity,rhythm+":rhythm:"+i+":art");
                            if(mid==null)break;
                            previousMiddle=mid;repeat.Add(mid);
                        }
                        if(repeat.Count>1 && repeat[repeat.Count-1]==repeat[0])repeat.RemoveAt(repeat.Count-1);
                        float cycle=repeat.Sum(Width),minimum=low+Width(left),maximum=high-Width(right);
                        cursor=low+(room-Width(left)-Width(right))*.5f;
                        starts.Add(cursor);
                        if(cycle>.05f){
                            int first=Mathf.FloorToInt(minimum/cycle),last=Mathf.FloorToInt(maximum/cycle);
                            for(int index=first;index<=last;index++){
                                float anchor=index*cycle;
                                foreach(var mid in repeat){
                                    float w=Width(mid);
                                    if(anchor>=minimum-.0001f && anchor+w<=maximum+.0001f){
                                        if(sequence.Count==1)starts[0]=anchor-Width(left);
                                        sequence.Add(mid);starts.Add(anchor);
                                    }
                                    anchor+=w;
                                }
                            }
                        }
                        starts.Add(starts[starts.Count-1]+Width(sequence[sequence.Count-1]));
                        sequence.Add(right);
                    }else{
                        var tuft=Pick(TerrainCoverRole.ShortClump,null,room,salt+"short");
                        if(tuft==null){Problem(slot,OnEdge(band,low),"覆盖范围容不下整丛，保留裸面。");return;}
                        sequence.Add(tuft);starts.Add((low+high-Width(tuft))*.5f);
                    }

                    for(int i=0;i<sequence.Count;i++){
                        var c=sequence[i];cursor=starts[i];
                        float width=Width(c);
                        var surface=OnEdge(band,cursor+width*.5f);
                        var anchor=Contact(band,surface);
                        var rect=new Rect(anchor-Vector2.Scale(c.size,c.pivot),c.size);
                        var pos=rect.position;pos[axis]=cursor;var size=rect.size;size[axis]=width;
                        rect=new Rect(pos,size);
                        var uv=c.art.UV;var range=CoverUvRange(c);pos=uv.position;size=uv.size;
                        pos[axis]+=range.x*size[axis];size[axis]*=range.y-range.x;
                        string key=EdgeKey(band,Mathf.RoundToInt(cursor*10000))+":natural";
                        if(!reservedKeys.Contains(key) && !Blocked(rect))
                            Emit(key,c.art,rect,new Rect(pos,size),anchor,TerrainDecorGroup.SupportAt(surface,group.side),
                                group.side,band.Kit,true,false,Mathf.Min(c.support,width),false);

                    }
                }
            }
        }
    }
}
