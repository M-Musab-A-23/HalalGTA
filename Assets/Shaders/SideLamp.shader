// An indicator lamp (VehicleLights.cs). A vehicle's left and right lamps are one mesh with one material;
// this shader lights them by side: _Side is the car's "across" axis in mesh space (negative = left), and
// _Lit holds the brightness of the left (x) and right (y) lamps.
Shader "Margalla/Side lamp"
{
    Properties
    {
        _Color ("Colour", Color) = (0.95, 0.66, 0.15, 1)
        _Glossiness ("Smoothness", Range(0, 1)) = 0.8
        _Metallic ("Metallic", Range(0, 1)) = 0
        [HDR] _EmissionColor ("Light colour", Color) = (1, 0.45, 0, 1)
        _Side ("Across the car (mesh space)", Vector) = (1, 0, 0, 0)
        _Lit ("Brightness left, right", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SrcBlend ("", Float) = 1
        [HideInInspector] _DstBlend ("", Float) = 0
        [HideInInspector] _ZWrite ("", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Blend [_SrcBlend] [_DstBlend]
        ZWrite [_ZWrite]
        CGPROGRAM
        #pragma surface surf Standard keepalpha vertex:vert
        #pragma shader_feature_local _ALPHAPREMULTIPLY_ON
        #pragma target 3.0

        fixed4 _Color;
        half _Glossiness, _Metallic;
        half4 _EmissionColor, _Lit;
        float4 _Side;

        struct Input { float across; };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.across = dot(v.vertex.xyz, _Side.xyz) + _Side.w;
        }

        void surf(Input i, inout SurfaceOutputStandard o)
        {
            o.Albedo = _Color.rgb;
            o.Alpha = _Color.a;
            o.Smoothness = _Glossiness;
            o.Metallic = _Metallic;
            o.Emission = _EmissionColor.rgb * (i.across < 0 ? _Lit.x : _Lit.y);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
