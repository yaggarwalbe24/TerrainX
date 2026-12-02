Shader "TerrainX/PointCloud"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            struct MapPoint { float3 position; uint colour; };
            StructuredBuffer<MapPoint> _Points;
            float _PointSize;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 corner : TEXCOORD0;
                float3 colour : TEXCOORD1;
            };

            // Six vertices (two triangles) per point, turned to face the camera.
            Varyings Vert(uint vertex : SV_VertexID)
            {
                static const float2 corners[6] = {
                    float2(-1, -1), float2(-1, 1), float2(1, 1),
                    float2(-1, -1), float2(1, 1), float2(1, -1)
                };
                MapPoint p = _Points[vertex / 6];
                float2 corner = corners[vertex % 6];
                float3 view = TransformWorldToView(p.position);
                view.xy += corner * _PointSize * 0.5;

                Varyings o;
                o.position = TransformWViewToHClip(view);
                o.corner = corner;
                float3 srgb = float3(p.colour & 255, (p.colour >> 8) & 255, (p.colour >> 16) & 255) / 255.0;
                o.colour = SRGBToLinear(srgb);
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                clip(1.0 - dot(i.corner, i.corner)); // round points
                return float4(i.colour, 1);
            }
            ENDHLSL
        }
    }
}
