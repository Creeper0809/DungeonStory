Shader "DungeonStory/World/DungeonSubsurface"
{
    Properties { _MainTex("Soil", 2D) = "white" {} _BankTex("Landscape edge", 2D) = "black" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_BankTex); SAMPLER(sampler_BankTex);
            CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_TexelSize, _Style, _BankRect;
            half4 _Tint, _BankTint;
            float _WaterClock, _Pixels, _Aspect;
            CBUFFER_END
            struct Input { float4 vertex : POSITION; float4 uv : TEXCOORD0; float4 rect : TEXCOORD1; float4 water : TEXCOORD2; };
            struct Output { float4 vertex : SV_POSITION; float4 uv : TEXCOORD0; float4 rect : TEXCOORD1; float4 water : TEXCOORD2; float3 world : TEXCOORD3; };
            Output vert(Input v)
            {
                Output o; o.vertex = TransformObjectToHClip(v.vertex.xyz); o.world = TransformObjectToWorld(v.vertex.xyz);
                o.uv = v.uv; o.rect = v.rect; o.water = v.water; return o;
            }
            float hash(float p) { return frac(sin(p*127.1)*43758.5453); }
            half4 frag(Output i) : SV_Target
            {
                DungeonFloorKnowledgeClip(i.world);
                float pixelX = floor(i.uv.z*_Pixels);
                float depthPixels = floor(i.water.w/max(.001,_Aspect)*_Pixels);
                float clump = floor(pixelX/7);
                // Cut the skyline on the same world pixel grid as the roots.
                float tips = floor(hash(clump)*4 + hash(pixelX)*3);
                float wet = step(.001, i.water.y) * step(i.water.z, i.water.x);
                clip(max(depthPixels - tips * _BankRect.w, wet - .5));
                float2 texel = _MainTex_TexelSize.xy;
                float2 uv = i.rect.xy + i.uv.xy * i.rect.zw;
                float t = floor(_WaterClock * 12) / 12 * _Style.y;
                float2 wave = float2(sin(i.uv.w * 6.7 + t * 1.8) + sin(i.uv.z * 3.3 - t),
                    sin(i.uv.z * 5.1 + t * 1.3)) * .5;
                // Integer source-pixel displacement. Clamp inside each sprite's atlas rectangle.
                uv += round(wave * _Style.x) * texel * wet;
                uv = clamp(uv, i.rect.xy + texel * .5, i.rect.xy + i.rect.zw - texel * .5);
                half4 soil = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                half luminance = dot(soil.rgb, half3(.2126,.7152,.0722));
                soil.rgb = lerp(soil.rgb, luminance.xxx, .25) * _Tint.rgb;
                soil.rgb *= lerp(1, .56, saturate(i.water.w / max(.1, _Style.w)));
                float2 p = floor(i.uv.zw * _Pixels) / _Pixels;
                float interference = sin(p.x * 14 + sin(p.y * 8 + t) + t) * sin(p.y * 11 - t * .7 + sin(p.x * 5));
                float caustic = step(.80, interference) * wet * _Style.z;
                soil.rgb += half3(.28,.40,.35) * caustic;
                half3 earth = DungeonLight(soil.rgb, i.world);
                // Continue the actual nearest landscape palette into a broken turf/root edge.
                // No new collision silhouette: this is behind the playable bank.
                half3 bank = SAMPLE_TEXTURE2D(_BankTex,sampler_BankTex,
                    float2(_BankRect.x + frac(i.uv.z*.03125)*_BankRect.z,_BankRect.y)).rgb;
                float hem = 7 + floor(hash(clump)*12) + floor(sin(pixelX*.4)*2);
                float soilMix = smoothstep(hem,hem+22,depthPixels);
                soilMix = floor(soilMix*5+.5)/5;
                earth = lerp(earth,bank*_BankTint.rgb*.46,.18*(1-wet)*_BankRect.w);
                float root = step(.77,hash(floor((pixelX+floor(depthPixels*.17))/4))) *
                    step(hem,depthPixels) * (1-smoothstep(hem+5,hem+26,depthPixels));
                half3 edge = bank*_BankTint.rgb * (1-root*.32);
                earth = lerp(earth,edge,(1-soilMix)*(1-wet)*_BankRect.w);
                return half4(earth, soil.a);
            }
            ENDHLSL
        }
    }
}
