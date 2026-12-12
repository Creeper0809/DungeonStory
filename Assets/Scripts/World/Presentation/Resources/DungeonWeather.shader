Shader "DungeonStory/World/DungeonWeather"
{
    SubShader
    {
        Tags { "Queue"="Transparent+20" "RenderType"="Transparent" }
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
            CBUFFER_START(UnityPerMaterial)
                float _WeatherTime;
                float _MistPixelsPerCell;
                float _MistHeight;
                float _WindOffset;
                float _MistDensity;
            CBUFFER_END
            struct Input { float4 vertex : POSITION; float4 color : COLOR; float3 shape : TEXCOORD0; float4 field : TEXCOORD1; };
            struct Output { float4 vertex : SV_POSITION; half4 color : COLOR; float3 shape : TEXCOORD0; float4 field : TEXCOORD1; float3 world:TEXCOORD2; };
            Output vert(Input v)
            {
                Output o; o.world=TransformObjectToWorld(v.vertex.xyz); o.vertex = TransformObjectToHClip(v.vertex.xyz);
                if (v.shape.z < .5 || v.shape.z > 1.5)
                {
                    // Snap after the render camera's final projection, including render scale.
                    float2 screen = (o.vertex.xy / o.vertex.w * .5 + .5) * _ScaledScreenParams.xy;
                    o.vertex.xy = (round(screen) / _ScaledScreenParams.xy * 2 - 1) * o.vertex.w;
                }
                o.color = v.color; o.shape = v.shape; o.field = v.field; return o;
            }
            float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float noise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f*f*(3-2*f);
                return lerp(lerp(hash(i), hash(i+float2(1,0)), f.x),
                    lerp(hash(i+float2(0,1)), hash(i+1), f.x), f.y);
            }
            float flake(float2 at, float2 size)
            {
                float inside = step(0,at.x)*step(0,at.y)*(1-step(size.x,at.x))*(1-step(size.y,at.y));
                float2 edge = min(at,size-1-at);
                return inside * (min(size.x,size.y) < 3 ? 1 : step(1,max(edge.x,edge.y)));
            }
            half4 frag(Output v) : SV_Target
            { DungeonKnowledgeClip(v.world);
                float2 p = v.shape.xy * 2 - 1;
                float alpha;
                if (v.shape.z > .5 && v.shape.z < 1.5)
                {
                    // Sample on the rendered backdrop's pixel grid, with a short opacity ramp.
                    // No dither: drifting checkerboard noise would compete with the falling flakes.
                    float2 cell = (floor(v.field.xy * _MistPixelsPerCell) + .5) / _MistPixelsPerCell;
                    float2 field = cell * float2(.18, .85) - float2(_WindOffset * .18, 0);
                    float cloud = noise(field) * .72 + noise(field * 1.73 + float2(13, _WeatherTime*.05)) * .28;
                    float height = (cell.y - v.field.z) / max(.0001, _MistHeight);
                    float veil = exp2(-max(0, height)) * (1-smoothstep(2, 3, height));
                    float density = veil * smoothstep(.24, .78, cloud);
                    alpha = min(.75, floor(saturate(density) * 5) * (.28 / 5) * _MistDensity);
                }
                else if (v.shape.z > 2.5)
                {
                    float2 uv = (floor(v.shape.xy * v.field.xy) + .5) / v.field.xy;
                    p = uv * 2 - 1;
                    float arch = 1 - p.x*p.x;
                    alpha = step(abs(uv.y-arch), .18);
                }
                else if (v.shape.z > 1.5)
                {
                    // Fixed-size pixel heads and three discrete, fading wake samples. No blur.
                    float2 extent = v.field.xy + abs(v.field.zw);
                    float2 at = min(extent-1, floor(v.shape.xy*extent)) - max(0,-v.field.zw);
                    alpha = flake(at,v.field.xy);
                    alpha = max(alpha, .55*flake(at-round(v.field.zw/3),v.field.xy));
                    alpha = max(alpha, .28*flake(at-round(v.field.zw*2/3),v.field.xy));
                    alpha = max(alpha, .12*flake(at-v.field.zw,v.field.xy));
                }
                else
                    alpha = 1 - .4 * step(.66, v.shape.y);
                return half4(v.color.rgb, v.color.a * alpha);
            }
            ENDHLSL
        }
    }
}
