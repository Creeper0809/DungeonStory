Shader "DungeonStory/World/AmbientLightHalo"
{
    Properties
    {
        _Color ("Glow Color", Color) = (1, 0.72, 0.30, 0.25)
        _PixelSteps ("Pixel Quantization Steps", Float) = 24
    }
    SubShader
    {
        Tags { "Queue"="Transparent+15" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha One
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "LocalExploration.hlsl"

            float _DungeonAmbientTime;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 anim : TEXCOORD1; // x = phase, y = style (0=candle,1=fire,2=crystal,3=slime,4=electric,5=steam)
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 world : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _PixelSteps;
            CBUFFER_END

            float EvaluateHaloBreath(float t, float phase, float style)
            {
                if (style < 0.5)
                {
                    // Warm candle/lantern gentle organic breath
                    float s = 0.62 * sin(t * 2.8 + phase) + 0.38 * sin(t * 6.3 + phase * 2.1);
                    return 0.88 + 0.12 * s;
                }
                if (style < 1.5)
                {
                    // Fiery hearth / smelter living ember flicker
                    float s = 0.50 * sin(t * 5.2 + phase)
                            + 0.35 * sin(t * 10.7 + phase * 1.7)
                            + 0.15 * sin(t * 17.3 + phase * 3.1);
                    return 0.80 + 0.20 * s;
                }
                if (style < 2.5)
                {
                    // Mystic Dungeon Stone / crystal slow serene pulse
                    return 0.78 + 0.22 * sin(t * 1.65 + phase);
                }
                if (style < 3.5)
                {
                    // Slime tank slow bubbling luminescence
                    return 0.84 + 0.16 * sin(t * 2.4 + phase);
                }
                if (style < 4.5)
                {
                    // Electric magnet intermittent crackle surge
                    float surge = pow(0.5 + 0.5 * sin(t * 11.5 + phase), 5.0);
                    float hum = 0.5 + 0.5 * sin(t * 4.1 + phase * 1.9);
                    return 0.68 + 0.14 * hum + 0.34 * surge;
                }
                // Hot spring thermal mist slow shimmer
                return 0.84 + 0.16 * sin(t * 1.15 + phase);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.world = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.world);
                o.uv = v.uv;
                half breath = (half)EvaluateHaloBreath(_DungeonAmbientTime, v.anim.x, v.anim.y);
                o.color = v.color * _Color;
                o.color.a *= breath;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                DungeonKnowledgeClip(i.world);
                // Smooth silky radial falloff — subtle ambient glow with zero concentric ring banding.
                float2 d = i.uv * 2.0 - 1.0;
                float r = length(d);
                if (r >= 1.0) discard;
                float falloff = pow(saturate(1.0 - r), 2.5);
                half alpha = (half)(falloff * i.color.a);
                return half4(i.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
