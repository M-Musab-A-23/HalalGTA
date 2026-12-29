// The Margalla Hills along the north, drawn round the camera (Hills.cs). They stand at the end of the
// view: the far plane would cut real ones off, and the haze would hide them. The vertices are directions,
// so the ridge moves with the camera but never turns with it. Drawn after the sky, at the very back of the depth
// range, so everything in the city covers it; it writes no depth and takes no fog, only the haze colour.
Shader "Margalla/Hills"
{
    Properties
    {
        _Forest ("Forest", Color) = (0.17, 0.25, 0.13, 1)
        _Rock ("Grass and rock", Color) = (0.40, 0.37, 0.25, 1)
        _Haze ("Haze of the nearest and farthest ridge", Vector) = (0.24, 0.62, 0, 0)
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+501" "RenderType" = "Background" "IgnoreProjector" = "True" }
        Cull Off ZWrite Off ZTest LEqual Fog { Mode Off }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _Forest, _Rock;
            float4 _Haze;
            float4 _HillLight;      // colour of the light on the slopes (DayNight)
            float4 _HillSun;        // xy: the way to the sun, east and north; z: how low it stands

            struct v2f { float4 pos : SV_POSITION; float3 uv : TEXCOORD0; };

            // vertex: direction (x east, y up, z north); uv: degrees along the ridge, share of its height; uv2.x: ridge 0 near, 1 far
            v2f vert(appdata_full v)
            {
                v2f o;
                o.pos = UnityWorldToClipPos(_WorldSpaceCameraPos + v.vertex.xyz * _ProjectionParams.z * 0.8);
                #if defined(UNITY_REVERSED_Z)
                o.pos.z = o.pos.w * 1e-7;
                #else
                o.pos.z = o.pos.w * (1 - 1e-6);
                #endif
                o.uv = float3(v.texcoord.xy, v.texcoord1.x);
                return o;
            }

            float H(float2 p) { float3 p3 = frac(float3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }
            float N(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(H(i), H(i + float2(1, 0)), f.x), lerp(H(i + float2(0, 1)), H(i + 1), f.x), f.y);
            }
            // spurs running down from the crest, wandering a little
            float Spurs(float a, float h, float s)
            {
                float w = a + (N(float2(a * 0.35 + s, h * 2.0)) - 0.5) * 2.4 * (1 - h);
                return N(float2(w * 0.55 + s, h * 0.7)) * 0.65 + N(float2(w * 1.7 + s * 3, h * 1.6)) * 0.35;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float a = i.uv.x + 200, h = saturate(i.uv.y), s = i.uv.z * 40 + 7;
                float left = Spurs(a - 0.12, h, s), right = Spurs(a + 0.12, h, s), here = (left + right) * 0.5;
                // the side of each spur that looks to the sun is lighter
                float r = radians(i.uv.x);
                float across = _HillSun.x * cos(r) - _HillSun.y * sin(r);
                float shade = 0.86 + here * 0.28 + clamp((left - right) * 2.6, -0.5, 0.5) * across;
                float open = smoothstep(0.52, 0.72, N(float2(a * 1.3 + s, h * 5.0)) * 0.7 + here * 0.45);
                float trees = 0.9 + 0.2 * N(float2(a * 14, h * 60));
                float3 c = lerp(_Forest.rgb * trees, _Rock.rgb, open * 0.65) * shade * _HillLight.rgb;
                float haze = lerp(_Haze.x, _Haze.y, i.uv.z) + (1 - h) * 0.24;
                return fixed4(lerp(c, unity_FogColor.rgb, saturate(haze)), 1);
            }
            ENDCG
        }
    }
}
