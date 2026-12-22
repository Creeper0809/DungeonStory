Shader "DungeonStory/World/LitTerrain"
{
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        _SurfaceShade ("Surface shade", Range(0,1)) = 1
        [HideInInspector] _WallSurface ("Boundary wall face", Float) = 0
        [HideInInspector] _HorizontalSurface ("Horizontal boundary face", Float) = 0
        [HideInInspector] _EarthSurface ("Earth cross-section", Float) = 0
        [MaterialToggle] _ZWrite("ZWrite", Float) = 0
        [HideInInspector] _StencilRef ("Stencil Ref", Float) = 0
        [HideInInspector] _StencilComp ("Stencil Comp", Float) = 8

        // Legacy properties. They're here so that materials using this shader can gracefully fallback to the legacy sprite shader.
        [HideInInspector] _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] PixelSnap ("Pixel snap", Float) = 0
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _AlphaTex ("External Alpha", 2D) = "white" {}
        [HideInInspector] _EnableExternalAlpha ("Enable External Alpha", Float) = 0
    }

    SubShader
    {
        Tags {"Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite [_ZWrite]
        Stencil
        {
            Ref [_StencilRef]
            Comp [_StencilComp]
        }

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "LocalExploration.hlsl"

            #pragma vertex UnlitVertex
            #pragma fragment UnlitFragment

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                float3 lightPosition : TEXCOORD7;
                COMMON_2D_OUTPUTS
                half4 color : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"
          
            #include "DungeonLighting.hlsl"
            #include "DungeonGiAndStains.hlsl"

            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY SKINNED_SPRITE

            // NOTE: Do not ifdef the properties here as SRP batcher can not handle different layouts.
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _SurfaceShade;
                half _WallSurface;
                half _HorizontalSurface, _EarthSurface;
            CBUFFER_END

            Varyings UnlitVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);

                Varyings o = CommonUnlitVertex(input);
                o.lightPosition = TransformObjectToWorld(input.positionOS);
                o.color = input.color *_Color * unity_SpriteColor;
                return o;
            }

            half4 UnlitFragment(Varyings input) : SV_Target
            {
                if(_HorizontalSurface>.5)DungeonFloorKnowledgeClip(input.lightPosition);
                half3 incident=0;
                if(_HorizontalSurface<.5)
                {
                    float visibility=DungeonSurfaceVisibility(mul(_DungeonLocalWorldToCell,float4(input.lightPosition,1)).xy,incident);
                    clip(visibility-.001);
                }
                half4 color = CommonUnlitFragment(input, input.color);
                if (_EarthSurface > .5 && _EarthSurface < 1.5)
                {
                    float2 cellP = mul(_DungeonWorldToCell, float4(input.lightPosition, 1)).xy;
                    color.rgb = DungeonSeasonalFoliage(color.rgb, cellP, false);
                }
                // Apply persistent GPU world-space surface stains (blood/soot/acid/frost) BEFORE lighting
                // so battle scars & scorch marks receive real Radiance Cascades shadows & colored GI!
                color.rgb = DungeonApplySurfaceStains(color.rgb, input.lightPosition);
                half3 albedo=color.rgb;
                float2 floorOwner=0;
                bool frontFace=_HorizontalSurface>.5 && DungeonSurfaceOwner(
                    mul(_DungeonLocalWorldToCell,float4(input.lightPosition,1)).xy,floorOwner);
                float4 floorResponse = 0;
                bool isWallpaper = _EarthSurface < .5 && _HorizontalSurface < .5 && _WallSurface < .5;
                color.rgb = (_EarthSurface > .5 ? DungeonEarthLight(color.rgb, input.lightPosition)
                    : frontFace ? DungeonLightAtCell(color.rgb,floorOwner,floorResponse)
                    : _HorizontalSurface > .5 ? DungeonBoundaryLight(color.rgb, input.lightPosition, true)
                    : _WallSurface > .5 ? DungeonWallLight(color.rgb, input.lightPosition)
                    : DungeonLight(color.rgb, input.lightPosition, floorResponse)) * _SurfaceShade;
                color.rgb = DungeonApplyGi(color.rgb, albedo * _SurfaceShade, input.lightPosition, _EarthSurface > .5, floorResponse.w, floorResponse.z);
                color.rgb=max(color.rgb,albedo*incident*_SurfaceShade);
                if (isWallpaper)
                {
                    float2 wp = mul(_DungeonWorldToCell, float4(input.lightPosition, 1)).xy;
                    float indoorMask, rawLevel;
                    half ao = DungeonRoomAO(wp, indoorMask, rawLevel);
                    color.rgb *= ao;
                    // Subtle warm candlelight warmth right around indoor light sources on the backwall
                    float pool = pow(saturate((floorResponse.z - .58) / .42), 1.85) * indoorMask;
                    color.rgb += albedo * half3(.12, .07, .02) * pool * _SurfaceShade;
                }
                color.rgb = DungeonWetSurface(color.rgb,input.lightPosition);
                return color;
            }
            ENDHLSL
        }
    }
}
