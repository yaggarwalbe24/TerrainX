// Draws each map point as a soft, Gaussian-shaded disc facing the camera.
// This is not trained Gaussian splatting: nothing is optimised against images.
Shader "TerrainX/SoftSplat"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            struct MapPoint { float3 position; uint colour; };
            StructuredBuffer<MapPoint> _Points;
            StructuredBuffer<uint> _Order; // point indices, farthest first
            float _PointSize;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 corner : TEXCOORD0;
                float3 colour : TEXCOORD1;
            };

            Varyings Vert(uint vertex : SV_VertexID)
            {
                static const float2 corners[6] = {
                    float2(-1, -1), float2(-1, 1), float2(1, 1),
                    float2(-1, -1), float2(1, 1), float2(1, -1)
                };
                MapPoint p = _Points[_Order[vertex / 6]];
                float2 corner = corners[vertex % 6];

                // The top byte holds the capture distance. Depth pixels cover more surface
                // when farther away, so those splats are drawn larger.
                float distance = (p.colour >> 24) / 32.0;
                float radius = _PointSize * (0.6 + 0.4 * distance);

                float3 view = TransformWorldToView(p.position);
                view.xy += corner * radius;

                Varyings o;
                o.position = TransformWViewToHClip(view);
                o.corner = corner;
                float3 srgb = float3(p.colour & 255, (p.colour >> 8) & 255, (p.colour >> 16) & 255) / 255.0;
                o.colour = SRGBToLinear(srgb);
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                float r2 = dot(i.corner, i.corner);
                clip(1.0 - r2);
                return float4(i.colour, 0.95 * exp(-3.5 * r2));
            }
            ENDHLSL
        }
    }
}
