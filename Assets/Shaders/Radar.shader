// The round minimap (MapHud.cs): a window onto the baked map texture, centred on the player and turned
// with the camera, inside a dark ring. Drawn with Graphics.DrawTexture in OnGUI.
Shader "Hidden/Margalla/Radar"
{
    Properties
    {
        _MainTex ("Map", 2D) = "black" {}
        _Center ("Centre (map uv)", Vector) = (0.5, 0.5, 0, 0)
        _Span ("Radius in map uv (x, y)", Vector) = (0.05, 0.05, 0, 0)
        _Angle ("Heading (radians)", Float) = 0
        _Round ("Round (1) or square full map (0)", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" }
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Center, _Span;
            float _Angle, _Round;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = (i.uv - 0.5) * 2.0;           // -1..1, y up
                float r = length(p);
                if (_Round > 0.5 && r > 1.0) discard;
                float s = sin(_Angle), c = cos(_Angle);
                // screen right/up -> world east/north for a camera facing _Angle (0 = north)
                float2 w = float2(p.x * c + p.y * s, -p.x * s + p.y * c);
                float2 uv = _Center.xy + w * _Span.xy;
                fixed4 col = tex2D(_MainTex, uv);
                if (any(uv < 0) || any(uv > 1)) col = fixed4(0.07, 0.08, 0.09, 1);
                col.a = _Round > 0.5 ? 0.93 : 1.0;
                if (_Round > 0.5)
                {
                    col.rgb *= lerp(1.0, 0.75, smoothstep(0.75, 0.97, r));          // soft vignette
                    float ring = smoothstep(0.925, 0.94, r);
                    col.rgb = lerp(col.rgb, fixed3(0.06, 0.07, 0.08), ring);
                    col.a = lerp(col.a, 0.95, ring);
                    col.a *= 1 - smoothstep(0.985, 1.0, r);
                }
                return col;
            }
            ENDCG
        }
    }
}
