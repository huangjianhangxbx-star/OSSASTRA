#ifndef OSSASTRA_CONTACT_SHADOW_INCLUDED
#define OSSASTRA_CONTACT_SHADOW_INCLUDED
float4 _ContactAlong, _ContactAcross;
float ContactShadowCoverage(float3 world)
{
    float4 p = float4(world, 1);
    float distance = dot(_ContactAlong, p);
    float width = abs(dot(_ContactAcross, p));
    return step(0, distance) * saturate(1 - distance) * smoothstep(0, .18, 1 - width);
}
#endif
