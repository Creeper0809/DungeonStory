#ifndef CHARACTER_DIGESTION_INCLUDED
#define CHARACTER_DIGESTION_INCLUDED
TEXTURE2D(_DigestionMeals);
SAMPLER(sampler_DigestionMeals);
float4 _DigestionMeals_TexelSize;

float4 ReadDigestionMeal(int row,int column)
{
    return SAMPLE_TEXTURE2D_LOD(_DigestionMeals,sampler_DigestionMeals,
        float2((column+.5)*.25,(row+.5)*_DigestionMeals_TexelSize.y),0);
}

float3 CharacterDigest(float3 volume,float3 body,float2 pixel,float2 meals,float4 region,float clock,float seed)
{
    float2 radius=max(region.zw,1);
    if(meals.y<=0 || length((pixel-region.xy)/radius)>=1)return volume;
    [loop] for(int meal=0;meal<(int)meals.y;meal++)
    {
        int row=(int)meals.x+meal;
        float4 timing=ReadDigestionMeal(row,0);
        float age=max(0,clock-timing.x),progress=saturate(age/timing.y);
        if(progress>=1)continue;
        float4 primary=ReadDigestionMeal(row,1),secondary=ReadDigestionMeal(row,2),motion=ReadDigestionMeal(row,3);
        float opacity=pow(1-progress,motion.x)*primary.a;
        [loop] for(int chunk=0;chunk<(int)timing.z;chunk++)
        {
            float4 rnd=BeadRandom(float3(chunk,seed+motion.w,17));
            float2 drift=float2(sin(age*.8+chunk*2),cos(age*.6+chunk))*motion.y;
            float2 at=floor(region.xy+(rnd.xy-.5)*radius*1.2+drift-float2(0,progress*motion.z));
            float size=max(.2,(1-progress)*timing.w*lerp(.8,1.2,rnd.z));
            float2 delta=abs(pixel-at);
            float fragment=1-step(size,delta.x+delta.y*.6);
            float3 food=lerp(primary.rgb,secondary.rgb,step(.5,rnd.w));
            food=lerp(food,body,lerp(secondary.a,1,progress));
            volume=lerp(volume,food,fragment*opacity);
        }
    }
    return volume;
}
#endif
