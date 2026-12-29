// Lettering laid on a surface (number plates): lit, see-through between the letters, drawn a hair in front.
Shader "Margalla/Plate text"
{
    Properties
    {
        _MainTex ("Letters", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0, 1)) = 0.4
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+10" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" }
        Offset -1, -1
        ZWrite Off
        CGPROGRAM
        #pragma surface surf Standard alpha:fade noshadow nolightmap nofog
        #pragma target 3.0
        sampler2D _MainTex;
        half _Glossiness;
        struct Input { float2 uv_MainTex; };
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, i.uv_MainTex);
            o.Albedo = c.rgb;
            o.Alpha = c.a;
            o.Smoothness = _Glossiness;
        }
        ENDCG
    }
}
