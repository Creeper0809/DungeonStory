Shader "DungeonStory/World/ProjectedSilhouette"
{
    Properties { _MainTex("Atlas",2D)="white"{} }
    SubShader
    {
        Tags { "Queue"="Transparent+9" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off
            Blend DstColor Zero
            ColorMask RGB
            // Keep the window-cutout bit intact; one silhouette contribution per pixel,
            // even when body, clothing, hair and tree crowns share that pixel.
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp NotEqual Pass Replace }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float4x4 _ShadowCellToLocal;
            float _DungeonActorLightLift;
            struct Input { float3 position:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float4 anchor:TEXCOORD1; float4 mask:TEXCOORD2; };
            struct Output { float4 position:SV_POSITION; float2 uv:TEXCOORD0; float2 foot:TEXCOORD1; float2 cell:TEXCOORD2; float3 source:TEXCOORD3; float alpha:TEXCOORD4; float4 mask:TEXCOORD5; nointerpolation float2 lampCell:TEXCOORD6; };
            Output vert(Input v)
            {
                Output o;
                float2 foot=v.anchor.xy;
                // Artwork feet sit below the logical air cell by the authored walk lip.
                float3 light=DungeonCastLight(foot+float2(0,_DungeonActorLightLift+.025),o.lampCell);
                float height=max(0,v.position.y-foot.y);
                // Foreshorten the silhouette along the ground plane. Preserve its width
                // perpendicular to the ray, even for a low lamp at the side of a figure.
                float along = -light.x * rsqrt(.34 + light.y*light.y) * height;
                float lateral = v.position.x - foot.x;
                float cast = along / (1 + .25*abs(along));
                float depth = min(.08,height*.05) + light.x*clamp(lateral*.22,-.115,.115);
                float2 projected=float2(v.position.x+cast,foot.y+depth);
                float3 local=mul(_ShadowCellToLocal,float4(projected,.095,1)).xyz;
                o.position=TransformObjectToHClip(local);o.uv=v.uv;o.foot=foot;o.cell=projected;
                o.source=TransformObjectToWorld(mul(_ShadowCellToLocal,float4(v.position.xy,0,1)).xyz);
                o.alpha=(o.lampCell.x>=0 && light.z>.005 ? 1 : light.z)*v.color.a;
                o.mask=v.mask;return o;
            }
            half4 frag(Output v):SV_Target
            {
                half alpha=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv).a;
                clip(v.mask.xy);clip(max(v.mask.z,v.mask.w));
                clip(alpha-.45);clip(v.alpha-.005);
                DungeonFloorKnowledgeClip(v.source);
                int2 start=(int2)floor(v.foot+float2(0,_DungeonActorLightLift+.025));
                int endX=(int)floor(v.cell.x);
                int2 limit=(int2)_DungeonLightSize.xy;
                if (any(start<0) || any(start>=limit) || endX<0 || endX>=limit.x) discard;
                // Test each crossed floor cell once. Never bridge an unsupported gap or a wall.
                int stride=endX>=start.x ? 1 : -1;
                uint entering=stride>0 ? 1u : 2u;
                uint leaving=stride>0 ? 2u : 1u;
                [loop] for(int i=0;i<=abs(endX-start.x);++i)
                {
                    int2 cell=int2(start.x+stride*i,start.y);
                    float4 field=LOAD_TEXTURE2D(_DungeonLightField,cell);
                    uint bits=(uint)round(field.b*255);
                    if(field.a<.5 || (i>0 && (bits&entering)!=0u) || (cell.x!=endX && (bits&leaving)!=0u))discard;
                    bool supported=(bits&4u)!=0u;
                    if(_DungeonLocalKnowledgeEnabled>.5)
                    {
                        float2 knowledge=LOAD_TEXTURE2D(_DungeonLocalKnowledge,cell).rg;
                        if(knowledge.x<.75)discard;
                        supported=supported || knowledge.y>0;
                    }
                    else if(cell.y>0) supported=supported||LOAD_TEXTURE2D(_DungeonLightField,cell-int2(0,1)).a<.01;
                    if(!supported)discard;
                }
                // Overlapping silhouettes from one lamp share the receiver's strength.
                // Different draw orders must not replace a nearby shadow with a weaker one.
                float opacity=v.alpha;
                if(v.lampCell.x>=0)
                {
                    int2 receiver=int2(endX,start.y);
                    float3 lamp=LOAD_TEXTURE2D(_DungeonDirectLight,receiver).xyz;
                    if(any(abs(receiver+lamp.xy-v.lampCell)>.5))discard;
                    opacity*=DungeonLampShadow(lamp.z);
                    clip(opacity-.005);
                }
                return half4(1-half3(.98,.94,.79)*saturate(opacity),1);
            }
            ENDHLSL
        }
    }
}
