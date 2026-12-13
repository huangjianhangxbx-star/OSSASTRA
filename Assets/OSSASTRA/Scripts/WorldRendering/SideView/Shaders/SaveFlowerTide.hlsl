#ifndef OSSASTRA_SAVE_FLOWER_TIDE
#define OSSASTRA_SAVE_FLOWER_TIDE

// C 版花心光环。坐标为主花原画单位，时间从交互开始计。
// 远弧被花瓣遮住，近弧越过花瓣。细环与扩散雾分开估算，远景也能亚像素抗锯齿。
float3 flowerHalo(float2 q, float dt, float cover, float aa)
{
    if (dt<=0 || dt>=1.48) return 0;
    float r = max(.001,dt*(471-42*dt)/624*_RingSpan);
    float h = r*(.283*rsqrt(1+r*r*1.39/(.05*_RingSpan*_RingSpan))+.012);
    q.y -= q.x*.022;
    float ratio = r/h;
    float2 uv = q*float2(1,ratio);
    float dx = length(uv);
    float offset = (dx-r)*dx/max(.0001,length(uv*float2(1,ratio)));
    float angle = atan2(uv.y,uv.x+.00001);
    float width = max(.0041,.61*aa);
    float rim = sfBell(offset/width);
    float halo = sfBell((offset+.006)/.047);
    float fog = sfBell(offset/.097);
    float glaze = .5+.5*cos(3*angle-4.2*dt+.57);
    float tip = pow(saturate(.5+.5*sin(2*angle+dt*3.4-.52)),12);
    float gold = saturate(_Tide.z*(.60+.69*glaze+.12*tip));
    float3 tint = lerp(float3(.12,.51,1),float3(1,.64,.20),gold);
    float k = smoothstep(0,.095,dt)*(1-smoothstep(.16,1.48,dt))*_Tide.y;
    float front = 1-smoothstep(-aa,aa,q.y);
    k *= lerp(.7*(1-cover),1.,front)*(.88+.1*glaze+.32*tip);
    return k*(tint*(.45*rim*.0041/width + .032*halo) + .008*fog*float3(.23,.47,1));
}

float3 flowerSeed(float2 v)
{
    float3 p=frac(v.xyx*float3(.1031,.1030,.0973));
    p += dot(p,p.yzx+33.33);
    return frac((p.xxy+p.yzz)*p.zyx);
}

// 粒子由格子的稳定种子决定。反向求出上升前所在格，避免每帧创建和回收对象。
float3 flowerDust(float2 p, float dt, float aa, float seed, float scale)
{
    float v = max(dt,0);
    float2 q = float2(p.x-.042*sin(p.y*4+seed+3*dt), p.y-v*(.14+.03*seed))*scale;
    float2 cell=floor(q);
    float3 rng=flowerSeed(cell+seed*19.3);
    float2 pos=cell+.16+.68*rng.xy;
    float2 d=(q-pos)/scale;
    float dist=saturate(abs(pos.x/scale)/_RingSpan);
    float age=dt-dist*1248/(471+sqrt(221841-104832*dist))-.19*rng.z;
    float life = smoothstep(-.025,.105,age)*(1-smoothstep(.18,.55+.90*rng.x,age));
    life *= smoothstep(-.26,.06,pos.y/scale)*(1-smoothstep(.66,1.14,pos.y/scale));
    float flicker = .56+.44*sin(seed+24*rng.z+dt*9.5);
    float radius = max(.0027+.008*rng.y*rng.y,aa*.62);
    float core=glow(d,radius);
    float rays=glow(d,float2(radius*.46,radius*4.4))+glow(d,float2(radius*3.2,radius*.43));
    float3 tint=lerp(float3(.08,.43,1),float3(1,.56,.13),step(rng.z,_Tide.z*.72));
    return life*(.34+.71*flicker)*(tint*(.13*glow(d,radius*2.7)+.98*core+.34*rays*step(.86,rng.y))+.23*core);
}

float3 flowerBurst(float2 p, float dt, float aa)
{
    if (dt<=0 || dt>.81) return 0;
    float u = dt/.81;
    float3 c=0;
    [unroll] for(int n=0;n<12;n++)
    {
        float a=n*2.39996;
        float2 d=p-float2(-.022,.548)-float2(cos(a),sin(a))*(.129+.185*frac(.73*n))*u*(2-u);
        d.y+=.096*u*u;
        c+=glow(d,max(.006,aa*.7));
    }
    return c*float3(1,.55,.14)*.68*sin(PI*u);
}
#endif
