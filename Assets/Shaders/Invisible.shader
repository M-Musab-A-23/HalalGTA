// Draws nothing and casts no shadow. Put on the rider's parts of a parked motorbike, rickshaw or bus.
Shader "Margalla/Invisible"
{
    SubShader
    {
        Tags { "Queue" = "Geometry" "IgnoreProjector" = "True" }
        Pass
        {
            ColorMask 0
            ZWrite Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert() : SV_POSITION { return float4(2, 2, 2, 1); }    // outside the picture
            fixed4 frag() : SV_Target { discard; return 0; }
            ENDCG
        }
    }
}