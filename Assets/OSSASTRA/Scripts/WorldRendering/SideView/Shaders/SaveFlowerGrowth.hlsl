#ifndef OSSASTRA_SAVE_FLOWER_GROWTH
#define OSSASTRA_SAVE_FLOWER_GROWTH

// 绘制坐标沿用原图像素，正 Y 朝上。所有图层均为预乘透明度。
half4 sfOver(half4 top, half4 under)
{
    return top + under * (1 - top.a);
}

float sfBell(float u)
{
    return exp2(-1.442695 * u * u);
}

float3 sfSpark(float2 q, float radius, float3 tint, float aa)
{
    float thin = max(aa * .78, .054 * radius);
    float core = max(aa, .17 * radius);
    return tint * (.18 * glow(q, radius * 1.24)
        + .72 * glow(q, float2(.69*radius,thin)) + .94 * glow(q, float2(thin,.97*radius)))
        + float3(1,1,.91) * (1.32 * glow(q, core));
}

float sfJoin(float s, float t)
{
    float delay = .29 * (1-s);
    return smoothstep(2.14,3.22,t-delay);
}

// 同一条曲线同时定位茎、枝叶与前端光点。z 决定两藤在交点的遮挡顺序。
float2 sfCurve(float s, float hand, float t)
{
    float env = pow(max(0., sin(3.141593*s)),.73);
    float angle = 9.04779*s - .85 + .2*sin(6.2*s);
    float width = (53-19*s)*(.78+.29*env)*(.95+.21*sin(13*s+1.5*(1-hand)));
    float arc = hand*width*cos(angle)*smoothstep(0,.17,s)*(1-smoothstep(.83,1,s));
    arc += env*(hand*4+12*sin(5*s+.59)+3*cos(8*s)+4.5*sin(5*t-6*s));
    float spine = -29*sin(3.32*s)-9*s-3*s-5*s*s;
    return float2(spine,0) + float2(arc,hand*sin(angle))*(1-sfJoin(s,t));
}

half4 sfBlade(float2 d, float size, float angle, float growth, float tint, float aa)
{
    float len = max(1., size*growth);
    float a = angle + .59*(1-growth) - .19;
    float2 axis = float2(cos(a),sin(a));
    float u = saturate(dot(d,axis)/len);
    float y = dot(d,float2(-axis.y,axis.x)) - len*u*(1-u)*(.19+.39*u);
    float w = len*(.48+.52*growth)*.15*sin(3.14159*u*(.84+.16*u));
    float coverage = saturate(.5+(w-abs(y))/aa)*smoothstep(0,.06,u)*(1-smoothstep(.94,1,u));
    float rib = sfBell((y-.12*w)/max(.9,aa*.58));
    float3 shade = lerp(float3(.007,.046,.094),float3(.032,.071,.29),tint);
    float3 vein = lerp(float3(.065,.35,.36),float3(.12,.23,.85),tint);
    float3 rgb = shade*(.8+.7*saturate(y/max(1.,w)+.5)) + vein*(.45*rib+.28*sfBell((y-.73*w)/max(1.,aa*.6)));
    return half4(rgb,1)*coverage;
}

half4 sfTendril(float2 d, float age, float aa)
{
    // 叶腋抽出的细卷须，根部接在叶脉侧。
    float2 q = d/max(.04,age);
    float u = saturate(q.x/50);
    float2 v = (q-float2(43,25))/float2(13,11);
    float arc = 11*abs(length(v)-1);
    float hook = length(q-float2(50*u, u*(30-19*u)));
    float dist = min(hook, arc + 24*saturate(-v.x-v.y-.5));
    float cover = saturate(.5+(1.45-dist*age)/aa)*age;
    return half4(.022,.21,.29,1)*cover;
}

half4 sfVines(float2 q, float t, float aa, inout float3 emission)
{
    float s = saturate(q.y/274);
    float join = sfJoin(s,t);
    float flash = sfBell((t-2.25)/.26);
    half4 first = 0, second = 0;
    float front = 0;
    [loop] for(int id=0; id<2; ++id)
    {
        float hand = 1-2*id;
        float h = saturate((t-.29-.15*id)/(1.81-.075*id));
        float head = lerp(h,h*h*(3-2*h),.54);
        float age = head-s;
        float2 curve = sfCurve(s,hand,t);
        float gradient = (sfCurve(saturate(s+.008),hand,t).x-curve.x)/2.192;
        float dx = (q.x-curve.x)*rsqrt(1+gradient*gradient);
        float ready = smoothstep(.003,.087,age+smoothstep(1.92,2.23,t)*.075);
        float w = lerp(1.85,9.6,ready)*(1.11-.35*s)*(1-.45*join)*(.9-.11*id);
        float cover = saturate(.5+(w-abs(dx))/aa)*saturate(.5+(head*274-q.y)/aa);
        cover *= smoothstep(-4,7,q.y)*(1-smoothstep(.71,1,join))*smoothstep(.001,.061,head);
        float depth = smoothstep(-.81,.81,curve.y);
        float x = dx/w;
        float pulse = .43*sfBell((age-.028)/.06)+.32*sfBell((t-.56-1.62*s)/.15);
        float rim = .57*sfBell((x+.32)/.38)+.51*sfBell((x+.72)/.17);
        float3 ink = lerp(float3(.006,.046,.07),float3(.011,.04,.13),id);
        float3 cool = lerp(float3(.049,.35,.4),float3(.058,.21,.73),id);
        float3 rgb = ink*(.51+.63*saturate(1-x*x)-.15*x)+cool*(rim*.65+pulse+.14*flash);
        half4 layer = half4(rgb*(.59+.55*depth)*(.9+.11*sin(14*s)),1)*cover;

        float2 tip = q-float2(sfCurve(head,hand,t).x,274*head);
        float hot = smoothstep(.008,.082,head)*(1-smoothstep(2.07,2.49,t));
        float3 blue = float3(.13,.75,1.35);
        emission += hot*(blue*(.19*glow(tip,46)+.64*glow(tip,16))+sfSpark(tip,22,blue,aa));

        [loop] for(int j=0; j<5; ++j)
        {
            float site = .122+.179*j+.04*id;
            float dy = q.y-274*site;
            if (j==1 || head<site || dy < -9 || dy>77) continue;
            float grow = smoothstep(site-.021,site+.11,head);
            float stay = 1-smoothstep(2.14+.22*(1-site),2.97+.24*(1-site),t);
            float offset = sfCurve(site,hand,t).x;
            float dir = j==2 ? -hand : hand;
            float2 d = float2((q.x-offset)*dir,dy);
            float angle = .83+.21*sin(j*2.73+id*1.59)-.17*sfJoin(site,t)+.047*sin(4.5*t+j+17*id);
            float len = 70*(1-.38*site)*(.96+.24*frac(.637*j+.451*id));
            float tint = .082+.498*frac((j+id)*.5)*2;
            half4 leaf = sfBlade(d,len,angle,grow*(.48+.52*stay),tint,aa);
            if (j==0 || j==2)
                leaf = sfOver(leaf,sfBlade(d,len*.66,angle+.58,smoothstep(.16,.97,grow)*(.42+.58*stay),.23,aa));
            if (j==2)
                leaf = sfOver(leaf,sfTendril(d,smoothstep(.08,1,grow)*stay,aa));
            layer = sfOver(leaf*stay,layer);
        }
        if(id==0) { first=layer; front=depth; }
        else second=layer;
    }
    return lerp(sfOver(second,first),sfOver(first,second),front);
}

float sfDropX(float k)
{
    return 58*sin(5.2*k-.72)*sin(3.141593*k)-11;
}

float3 sfDew(float2 q, float t, float aa)
{
    float life = smoothstep(.12,.68,t)*(1-smoothstep(2.06,2.39,t));
    float k = smoothstep(.42,2.15,t);
    float2 d = q-float2(sfDropX(k),595-321*k);
    float3 gold = float3(1,.73,.28);
    float3 light = sfSpark(d,46,gold,aa)*1.12+gold*(.18*glow(d,55)+.8*glow(d,9));
    float tail = 321*(k-smoothstep(.42,2.15,t-.44));
    float trail = saturate(1-d.y/max(1.,tail))*smoothstep(0,8,d.y);
    float dx = q.x - sfDropX(saturate((595-q.y)/321));
    light += gold*.52*trail*trail*sfBell(dx/(2+4*trail));
    float2 hit = q-float2(-11,274);
    return light*life + (gold*.42*glow(hit,92)+sfSpark(hit,102,gold,aa))*sfBell((t-2.125)/.11);
}

half4 GrowFlower(float2 p, float seconds, out float3 additive)
{
    const float2 root = float2(932,1157);
    float2 q = p*500;
    float aa = clamp(max(fwidth(q.x),fwidth(q.y)),1.,10.);
    float t = seconds-.7;
    additive = 0;
    if (t<=.12) return 0;
    if (t>=3.35) return plant(p,root);
    if (t<2.5) additive = sfDew(q,t,aa);
    if (t<.29 || q.y < -7) return 0;

    half4 body = 0;
    if (t<3.35 && q.y<332 && abs(q.x)<176)
        body = sfVines(q,t,aa,additive);

    // 地表两侧分别抽叶。只移动底部叶片，花茎与花冠均从该区域剔除。
    if(q.y<180)
    {
        float right = step(0,q.x);
        float k = smoothstep(.31+.19*right,1.41+.24*right,t);
        float a = (1-k)*(.78-.22*saturate(abs(q.x)/177));
        float2 uv = float2(q.x/(.29+.71*k),(q.y-abs(q.x)*sin(a))/(.18+.82*k));
        float cut = smoothstep(59,87,uv.y)*(1-smoothstep(15,22,abs(uv.x+29)));
        half4 leaves = plant(uv/500,root)*smoothstep(.01,.3,k)*(1-cut)*(1-smoothstep(130,135,uv.y));
        leaves.rgb *= .71+.29*k;
        body = sfOver(leaves,body);
    }

    // 花托先与两藤相接，随着双藤归拢露出原画茎秆。
    float age = t-2.48;
    float open = smoothstep(.039,.215,age);
    float join = sfJoin(saturate(q.y/275),t);
    if(t>2.28 && abs(q.x+21)<56 && q.y<299)
    {
        float stem = smoothstep(.24,.83,join)*smoothstep(59,78,q.y)*(1-smoothstep(269,293,q.y));
        body = sfOver(body,plant(p,root)*stem);
    }

    float kick = exp(-2.9*max(0.,age))*sin(10.33*max(0.,age));
    if (t>2.1 && age<.45)
    {
        float k = smoothstep(2.1,2.545,t);
        float spread = smoothstep(-.07,.48,age);
        float pitch = .22-.205*k+.06*spread;
        float2 b = (q-float2(-11,274+9*kick))/max(.015,k);
        b.x /= .85+.15*k+.16*spread;
        float2 axis = float2(cos(pitch),sin(pitch));
        float2 uv = float2(dot(b,axis),dot(b,float2(-axis.y,axis.x)));
        float lift = smoothstep(.02,.18,k)*(1-smoothstep(.29,.76,spread));
        // 保留萼下 17 像素短梗，抵消 plant 的根部渐隐和开花时的向上回弹。
        half4 bud = plant((uv+float2(0,17))/500,float2(926,259))*lift;
        float lum = sfBell((age-.03)/.23);
        bud.rgb *= .76+.23*k+.17*lum;
        body = sfOver(bud,body);
        additive += float3(.009,.045,.25)*glow(uv-float2(16,85),92)*lift;
        additive += sfSpark(uv-float2(24,137),29,float3(1,.71,.25),aa)*(.46+.67*lum)*k*(1-spread);
    }
    if (age>.039)
    {
        // 按花瓣到花心的距离与上下层分别延迟展开。反解局部卷曲，花萼保持贴在茎上。
        float2 d = q-float2(13,314);
        float side = smoothstep(8,168,abs(d.x));
        float low = 1-smoothstep(-48,65,d.y);
        float delay = .047+side*(.052+.021*sign(d.x))+.067*low;
        float cup = 1-smoothstep(delay,delay+.94*(.71+.055*low),age);
        float settle = 1-smoothstep(.68,.87,age);
        d.x = (d.x+5*cup+.059*kick*d.y*settle)/((.74+.26*smoothstep(0,.35,age))*cos((1.08+.097*side)*cup));
        float travel = sqrt(d.x*d.x+500)-22.36068;
        d.y = (d.y-12*kick*settle)/(.9+.1*smoothstep(0,.28,age));
        d.y = (d.y-sin((.64+.021*low)*cup)*travel*(.78+.21*low))/(1-.32*cup);
        float sepal = (1-smoothstep(281,335,q.y))*(1-smoothstep(39,89,abs(q.x+10)));
        float2 uv = lerp(d+float2(13,314),q,sepal);
        half4 petals = plant(uv/500,root)*open*smoothstep(223,270,uv.y);
        petals.rgb *= 1-.15*cup;
        body = sfOver(petals,body);
    }
    return lerp(body,plant(p,root),smoothstep(3.11,3.35,t));
}
#endif
