// A parked car in one mesh and one material: the colour of every part is in its vertices, and where the alpha
// is 1 it is paint, which each car has its own (_Paint, drawn instanced).
Shader "Margalla/Parked car"
{
    Properties
    {
        _Paint ("Paint", Color) = (0.8, 0.8, 0.8, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0
        #pragma multi_compile_instancing

        struct Input { fixed4 color : COLOR; };

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Paint)
        UNITY_INSTANCING_BUFFER_END(Props)

        void surf(Input i, inout SurfaceOutputStandard o)
        {
            fixed4 paint = UNITY_ACCESS_INSTANCED_PROP(Props, _Paint);
            // alpha: 1 paint, 0.5 glass and chrome (glossy), 0 the rest
            float isPaint = step(0.75, i.color.a), gloss = step(0.25, i.color.a);
            o.Albedo = lerp(i.color.rgb, paint.rgb, isPaint);
            o.Smoothness = lerp(0.25, 0.82, gloss);
            o.Metallic = 0.3 * isPaint;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
