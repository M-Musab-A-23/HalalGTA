// Margalla Drive trees and shrubs, drawn by GPU instancing (Greenery.cs). Vertex colour from
// Tools/trees/build_trees.py: rgb = canopy light/shade, a = sway (0 at the trunk base, 1 at the top).
// Each instance gets its own tint and wind phase from its position.
Shader "Margalla/Foliage"
{
    Properties
    {
        _Color ("Colour", Color) = (0.25, 0.38, 0.15, 1)
        _Tint ("Tint spread", Range(0, 0.5)) = 0.18
        _Sway ("Sway (m)", Float) = 0.25
        _Glossiness ("Smoothness", Range(0, 1)) = 0.15
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 300
        Cull Off

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert addshadow
        #pragma target 3.5
        #pragma multi_compile_instancing

        fixed4 _Color;
        half _Tint, _Sway, _Glossiness;

        struct Input { float4 color : COLOR; float tint; };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float3 origin = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
            float ph = dot(origin.xz, float2(0.13, 0.071));
            float t = _Time.y;
            float w = sin(t * 1.3 + ph) * 0.6 + sin(t * 2.9 + ph * 1.7) * 0.25 + sin(t * 6.1 + v.vertex.y * 2 + ph) * 0.15;
            float k = v.color.a * _Sway;
            // sway along the ground in world space (the mesh keeps the modelling tool's axes)
            float3 worldOffset = float3(w, 0, w * 0.6) * k;
            v.vertex.xyz += mul((float3x3)unity_WorldToObject, worldOffset);
            o.tint = frac(sin(ph * 91.7) * 43758.5);
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float3 c = _Color.rgb * IN.color.rgb;
            c *= 1 + (IN.tint - 0.5) * 2 * _Tint;
            c.r *= 1 + (IN.tint - 0.5) * _Tint;          // some trees a little more olive
            o.Albedo = c;
            o.Smoothness = _Glossiness;
            o.Metallic = 0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
