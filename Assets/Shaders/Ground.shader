// Margalla Drive ground surfaces (asphalt, grass, paving, earth, concrete) with procedural, world-space
// variation so large areas do not read as flat colour: patches, grain, cracks and paver joints.
// _Pattern: 0 plain, 1 asphalt, 2 grass, 3 pavers, 4 earth, 5 concrete. The detail fades out with
// distance (no shimmer), down to the material colour.
Shader "Margalla/Ground"
{
    Properties
    {
        _Color ("Colour", Color) = (0.5, 0.5, 0.5, 1)
        _Color2 ("Second colour (patches)", Color) = (0.45, 0.45, 0.45, 1)
        _Glossiness ("Smoothness", Range(0, 1)) = 0.1
        _Pattern ("Pattern", Float) = 0
        _Scale ("Patch size (m)", Float) = 12
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 300

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.5
        #pragma multi_compile_instancing

        fixed4 _Color, _Color2;
        half _Glossiness, _Pattern, _Scale;

        struct Input { float3 worldPos; };

        // sine-free hash (stable at large coordinates; a sine hash sparkles there)
        float H21(float2 p) { float3 p3 = frac(float3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }
        float H11(float n) { return H21(float2(n, n * 0.37 + 11.3)); }
        float Noise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            f = f * f * (3 - 2 * f);
            return lerp(lerp(H21(i), H21(i + float2(1, 0)), f.x), lerp(H21(i + float2(0, 1)), H21(i + 1), f.x), f.y);
        }
        float Fbm(float2 p) { return Noise(p) * 0.5 + Noise(p * 2.03 + 17.1) * 0.3 + Noise(p * 4.1 + 3.7) * 0.2; }
        // distance to the nearest cell edge of a jittered grid (crack network)
        float Cells(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            float d1 = 8, d2 = 8;
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    float2 g = float2(x, y);
                    float2 o = float2(H21(i + g), H21(i + g + 31.7));
                    float d = length(g + o - f);
                    if (d < d1) { d2 = d1; d1 = d; } else if (d < d2) d2 = d;
                }
            return d2 - d1;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 p = IN.worldPos.xz;
            float fw = length(fwidth(p));                       // metres per pixel
            float nearK = 1 - saturate((fw - 0.02) / 0.25);     // 1 close up, 0 far away
            float macro = Fbm(p / _Scale);
            float3 c = lerp(_Color.rgb, _Color2.rgb, smoothstep(0.35, 0.75, macro));
            float gloss = _Glossiness;
            int pat = (int)(_Pattern + 0.5);
            if (pat == 1)
            {
                // asphalt: aggregate grain, darker repair patches, fine cracks, tyre polish
                float grain = H21(floor(p * 40)) - 0.5;
                c *= 1 + grain * 0.18 * nearK;
                float patch = smoothstep(0.70, 0.72, Noise(p * 0.07 + 5.3));
                c = lerp(c, c * 0.72, patch);
                float crack = 1 - smoothstep(0.0, 0.035, Cells(p * 0.35));
                c *= 1 - crack * 0.35 * nearK * step(0.55, Noise(p * 0.05));
                gloss += 0.08 * Noise(p * 0.2);
            }
            else if (pat == 2)
            {
                // grass: blade-scale speckle, dry patches, clover clumps
                float blades = Noise(p * 9.0) * 0.6 + H21(floor(p * 25)) * 0.4;
                c *= 0.82 + 0.32 * lerp(0.5, blades, nearK);
                float dry = smoothstep(0.62, 0.8, Noise(p * 0.08 + 9.1));
                c = lerp(c, float3(0.55, 0.50, 0.33), dry * 0.55);
            }
            else if (pat == 3)
            {
                // interlocking pavers 0.2 x 0.1 m in a herringbone-ish running bond
                float2 q = p / float2(0.2, 0.1);
                q.x += fmod(floor(q.y), 2) * 0.5;
                float2 f = frac(q);
                float joint = max(step(f.x, 0.06), step(f.y, 0.1));
                float tint = H21(floor(q)) * 0.14;
                c *= 0.92 + tint;
                c = lerp(c, c * 0.62, joint * nearK);
            }
            else if (pat == 4)
            {
                c *= 0.85 + 0.3 * Fbm(p * 0.9);
                // small pebbles, barely lighter than the soil
                float stones = step(0.96, H21(floor(p * 14)));
                c = lerp(c, c * 1.25 + 0.03, stones * nearK * 0.35);
            }
            else if (pat == 5)
            {
                float2 f = frac(p / 3.0);
                float joint = max(step(f.x, 0.008), step(f.y, 0.008));
                c *= 0.9 + 0.2 * Fbm(p * 0.5);
                c = lerp(c, c * 0.6, joint * nearK);
            }
            o.Albedo = c;
            o.Smoothness = gloss;
            o.Metallic = 0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
