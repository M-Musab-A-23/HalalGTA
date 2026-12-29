// Margalla Drive building surfaces, drawn procedurally so every building gets its own windows,
// doors, shopfronts and colour without textures.
//
// Per-vertex data written by Assets/Editor/BuildingDetailPostprocessor.cs:
//   uv2 (TEXCOORD1): x = metres along this wall from its start, y = metres above the building's base
//   uv3 (TEXCOORD2): x = building height (m), y = seed 0-1, z = kind (0 house, 1 apartments / offices,
//                    2 glass tower, 3 plain: parapets, stair rooms, sunshades), w = this wall's length (m)
// Walls are laid out in equal bays that fit the wall exactly, so windows sit symmetrically on it.
// _Roof = 1 draws the flat roofs (concrete or clay tiles). The global _Night (0-1, set by DayNight.cs)
// lights some windows.
Shader "Margalla/Facade"
{
    Properties
    {
        _Color ("Colour (unused; kept for the map builder)", Color) = (1, 1, 1, 1)
        _Roof ("Roof surface", Float) = 0
        _Brightness ("Brightness", Range(0.5, 1.5)) = 1
        _Signs ("Shop names (4 x 16, white on black)", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 300

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert addshadow
        #pragma target 3.5

        float _Roof, _Night, _Brightness;
        sampler2D _Signs;

        struct Input
        {
            float4 b;         // along, height above base
            float4 info;      // height, seed, kind, wall length
            float3 worldPos;
            float3 worldNormal;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.b = float4(v.texcoord1.xy, 0, 0);
            o.info = v.texcoord2;
        }

        // sine-free hash (stable at large coordinates; a sine hash sparkles there)
        float H21(float2 p) { float3 p3 = frac(float3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }
        float H11(float n) { return H21(float2(n, n * 0.37 + 11.3)); }
        float Noise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            f = f * f * (3 - 2 * f);
            return lerp(lerp(H21(i), H21(i + float2(1, 0)), f.x), lerp(H21(i + float2(0, 1)), H21(i + 1), f.x), f.y);
        }

        // Islamabad plaster palette; index 5 is exposed brick
        float3 Palette(float s)
        {
            int i = (int)floor(s * 9.0);
            if (i == 0) return float3(0.86, 0.82, 0.74);
            if (i == 1) return float3(0.92, 0.88, 0.78);
            if (i == 2) return float3(0.80, 0.72, 0.60);
            if (i == 3) return float3(0.72, 0.72, 0.70);
            if (i == 4) return float3(0.86, 0.75, 0.68);
            if (i == 5) return float3(0.60, 0.36, 0.26);
            if (i == 6) return float3(0.94, 0.93, 0.90);
            if (i == 7) return float3(0.77, 0.67, 0.53);
            return float3(0.83, 0.80, 0.70);
        }

        float3 Sign(float s)
        {
            int i = (int)floor(s * 6.0);
            if (i == 0) return float3(0.10, 0.45, 0.20);
            if (i == 1) return float3(0.10, 0.25, 0.60);
            if (i == 2) return float3(0.70, 0.12, 0.10);
            if (i == 3) return float3(0.90, 0.70, 0.10);
            if (i == 4) return float3(0.92, 0.92, 0.90);
            return float3(0.15, 0.15, 0.17);
        }

        float3 Curtain(float s)
        {
            int i = (int)floor(s * 5.0);
            if (i == 0) return float3(0.85, 0.80, 0.68);
            if (i == 1) return float3(0.50, 0.15, 0.15);
            if (i == 2) return float3(0.30, 0.40, 0.55);
            if (i == 3) return float3(0.75, 0.65, 0.40);
            return float3(0.90, 0.90, 0.88);
        }

        void Roof(Input IN, inout SurfaceOutputStandard o)
        {
            float2 p = IN.worldPos.xz;
            float seed = floor(IN.info.y * 4096.0 + 0.5) / 4096.0;
            float n = Noise(p * 0.35) * 0.6 + Noise(p * 2.7) * 0.4;
            float3 c;
            if (frac(seed * 7.13) < 0.45)
            {
                // clay tile flooring, 0.3 m squares in grout
                float2 t = frac(p / 0.3);
                float grout = step(t.x, 0.06) + step(t.y, 0.06);
                float k = H21(floor(p / 0.3)) * 0.12;
                c = lerp(float3(0.58, 0.33, 0.24) * (0.9 + k), float3(0.62, 0.60, 0.55), saturate(grout));
            }
            else
            {
                c = float3(0.60, 0.59, 0.56);
                // dark waterproofing patches and stains
                float patch = smoothstep(0.62, 0.66, Noise(p * 0.18 + seed * 31));
                c = lerp(c, float3(0.22, 0.21, 0.21), patch * 0.85);
            }
            c *= 0.82 + 0.3 * n;
            float fw = length(fwidth(p));
            c = lerp(c, float3(0.56, 0.50, 0.46), saturate((fw - 0.05) / 0.2));
            o.Albedo = c * _Brightness;
            o.Smoothness = 0.12;
            o.Metallic = 0;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            if (_Roof > 0.5 || IN.worldNormal.y > 0.6) { Roof(IN, o); return; }

            float u = IN.b.x, h = IN.b.y;
            // per-building values are the same at every vertex, but interpolation is not bit-exact: round them
            // before hashing, or each pixel hashes a slightly different number (speckle)
            float H = floor(IN.info.x * 20.0 + 0.5) / 20.0, seed = floor(IN.info.y * 4096.0 + 0.5) / 4096.0;
            float kind = floor(IN.info.z + 0.5), wl = floor(IN.info.w * 20.0 + 0.5) / 20.0;
            float2 wp = float2(u, h), dwdx = ddx(wp), dwdy = ddy(wp);

            // ---- wall colour: plaster with mottling, or exposed brick
            float3 wall = Palette(seed);
            bool brick = (int)floor(seed * 9.0) == 5;
            float mott = Noise(wp * 0.6 + seed * 50) * 0.6 + Noise(wp * 4.0) * 0.4;
            if (brick)
            {
                float row = floor(h / 0.075);
                float bxk = frac(u / 0.23 + fmod(row, 2) * 0.5);
                float mortar = step(frac(h / 0.075), 0.14) + step(bxk, 0.05);
                wall *= 0.85 + 0.3 * H21(float2(floor(u / 0.23 + fmod(row, 2) * 0.5), row));
                wall = lerp(wall, float3(0.70, 0.66, 0.60), saturate(mortar));
            }
            else wall *= 0.9 + 0.16 * mott;
            // dirt at the foot of the wall, and a darker line at the roof slab edge
            wall *= lerp(0.72, 1.0, saturate(h / 0.9));

            float3 albedo = wall;
            float smooth = 0.1, metal = 0, emit = 0;
            float3 emitCol = 0;

            bool plain = kind > 2.5 || wl < 1.6 || H < 2.5;
            float floorH = kind > 1.5 && kind < 2.5 ? 3.6 : 3.2;
            float fl = floor(h / floorH), fy = frac(h / floorH);
            float bayT = kind < 0.5 ? 3.4 : (kind < 1.5 ? 3.0 : 1.5);
            float n = max(1, floor(wl / bayT));
            float bay = wl / n;
            float bi = floor(u / bay), bx = frac(u / bay);
            float cid = H21(float2(bi + seed * 97.0, fl + seed * 13.0));
            float cid2 = H21(float2(bi * 1.7 + seed * 41.0, fl * 3.1 + 7.0));
            // the top floor needs most of its height under the roof
            bool floorFits = (fl + 1) * floorH <= H + 0.4 && h < H - 0.25;
            // slab edge / roof band
            bool band = (kind > 0.5 && kind < 1.5 && fy < 0.07) || (h > H - 0.3 && h <= H + 0.02);
            if (band) albedo = lerp(wall, float3(0.80, 0.79, 0.76), 0.6) * 0.95;
            // parapet coping above the roof
            if (h > H + 0.02) { albedo = wall * 0.97; if (h > H + 0.78) albedo = float3(0.70, 0.69, 0.66); }

            if (!plain && floorFits)
            {
                float x0, x1, y0, y1;
                bool ground = fl < 0.5;
                bool commercial = kind > 0.5 && kind < 1.5 && frac(seed * 3.7) > 0.35;
                bool shop = ground && commercial;
                bool door = ground && kind < 0.5 && bi == floor(n * frac(seed * 5.3));
                if (kind > 1.5) { x0 = 0.04; x1 = 0.96; y0 = 0.14; y1 = 0.90; }
                else if (shop) { x0 = 0.05; x1 = 0.95; y0 = 0.02; y1 = 0.70; }
                else if (door) { x0 = 0.32; x1 = 0.68; y0 = 0.0; y1 = 0.70; }
                else if (kind < 0.5) { x0 = 0.24; x1 = 0.76; y0 = 0.30; y1 = 0.80; }
                else { x0 = 0.15; x1 = 0.85; y0 = 0.28; y1 = 0.82; }

                float dxm = min(bx - x0, x1 - bx) * bay;
                float dym = min(fy - y0, y1 - fy) * floorH;
                bool inWin = dxm > 0 && dym > 0;
                float edge = min(dxm, dym);

                // sill below, lintel shadow above (the sunshade geometry adds the real shadow)
                if (!inWin && !shop && !door && kind < 1.5)
                {
                    float sx = min(bx - x0 + 0.06 / bay, x1 + 0.06 / bay - bx);
                    if (sx > 0 && fy < y0 && fy > y0 - 0.06 / floorH) albedo = float3(0.80, 0.78, 0.74);
                    if (bx > x0 && bx < x1 && fy > y1 && fy < y1 + 0.18 / floorH) albedo *= 0.78;
                    // rain streaks under each window
                    if (bx > x0 + 0.05 && bx < x1 - 0.05 && fy < y0)
                        albedo *= 1.0 - 0.10 * Noise(float2(u * 9.0, h * 0.4)) * saturate(fy / y0);
                }
                if (shop && !inWin && fy > 0.74 && fy < 0.93 && bx > 0.02 && bx < 0.98)
                {
                    float3 sc = Sign(cid);
                    // the shop's name: one of 64 (Tools/signs/shop_signs.py), 4 : 1, in the middle of the board, never
                    // stretched. The step from pixel to pixel is taken from the wall itself, so that the picture's
                    // smaller copies are chosen smoothly across the edges of the boards.
                    float tall = min(0.56, bay * 0.94 / 4.0), wide = tall * 4.0;
                    float2 at = float2((bx - 0.5) * bay / wide + 0.5, (fy - 0.835) * floorH / tall + 0.5);
                    float letters = 0;
                    if (all(at > 0.0) && all(at < 1.0))
                    {
                        float which = floor(cid2 * 63.999);
                        float2 cell = float2(fmod(which, 4.0), 15.0 - floor(which / 4.0));
                        letters = tex2Dgrad(_Signs, (cell + at) / float2(4.0, 16.0), dwdx / float2(wide * 4.0, tall * 16.0), dwdy / float2(wide * 4.0, tall * 16.0)).r;
                        letters = smoothstep(0.25, 0.75, letters);
                    }
                    albedo = lerp(sc, sc.r + sc.g + sc.b > 1.5 ? float3(0.1, 0.1, 0.1) : float3(0.95, 0.95, 0.92), letters);
                    smooth = 0.4;
                    emitCol = albedo; emit = 0.6;
                }
                if (inWin)
                {
                    float frameW = kind > 1.5 ? 0.05 : 0.06;
                    bool mull = (x1 - x0) * bay > 1.3 && abs(bx - (x0 + x1) * 0.5) * bay < 0.03;
                    bool transom = kind > 1.5 && abs(fy - 0.62) * floorH < 0.025;
                    if (edge < frameW || mull || transom)
                    {
                        albedo = kind > 1.5 ? float3(0.55, 0.57, 0.60) : (frac(seed * 13.1) < 0.5 ? float3(0.92, 0.92, 0.90) : float3(0.30, 0.20, 0.13));
                        smooth = 0.45; metal = kind > 1.5 ? 0.6 : 0;
                    }
                    else if (door)
                    {
                        // panelled steel or wooden gate
                        float3 dc = frac(seed * 17.3) < 0.5 ? float3(0.32, 0.20, 0.12) : float3(0.25, 0.30, 0.28);
                        float panel = step(0.08, frac((bx - x0) / (x1 - x0) * 2.0)) * step(0.06, frac((fy - y0) / (y1 - y0) * 3.0));
                        albedo = dc * lerp(0.75, 1.0, panel);
                        smooth = 0.35;
                    }
                    else if (shop && cid < 0.3)
                    {
                        // rolled-down shutter
                        float rib = frac(fy * floorH / 0.08);
                        albedo = float3(0.58, 0.60, 0.62) * lerp(0.8, 1.05, smoothstep(0.0, 0.5, rib));
                        smooth = 0.5; metal = 0.5;
                    }
                    else
                    {
                        // glass: dark, glossy (reflects the sky), with an interior hint and curtains
                        float ao = saturate(edge / 0.15) * 0.4 + 0.6;
                        float3 glass = kind > 1.5 ? float3(0.06, 0.10, 0.12) : float3(0.035, 0.04, 0.045);
                        float cw = cid2 > 0.4 ? (cid2 - 0.4) * 0.9 : 0;
                        float wx = (bx - x0) / (x1 - x0);
                        bool curtained = !shop && kind < 1.5 && (wx < cw || wx > 1.0 - cw * 0.7);
                        albedo = curtained ? Curtain(cid2) * 0.45 : glass;
                        if (shop) albedo = lerp(float3(0.20, 0.18, 0.15), float3(0.5, 0.45, 0.35), Noise(float2(u * 1.5, fy * 6)) * 0.6);
                        albedo *= ao;
                        smooth = 0.93; metal = kind > 1.5 ? 0.45 : 0.1;
                        // security grille on lower floors of houses
                        if (kind < 0.5 && fl < 1.5 && !shop)
                        {
                            float bar = step(frac((bx - x0) * bay / 0.12), 0.16) + step(abs(fy - (y0 + y1) * 0.5) * floorH, 0.015);
                            if (bar > 0) { albedo = float3(0.10, 0.10, 0.11); smooth = 0.4; metal = 0.6; }
                        }
                        // lit at night: a share of the rooms, warm or cool
                        float lit = step(0.45, H21(float2(cid * 31.0, cid2 * 17.0)));
                        emitCol = lerp(float3(1.0, 0.78, 0.45), float3(0.85, 0.92, 1.0), step(0.7, cid)) * (curtained ? 0.7 : 1.0);
                        emit = lit * (shop ? 1.4 : 0.9);
                    }
                }
            }

            // far away, the pattern is finer than a pixel: fade to the average look (no shimmer)
            float fw = length(fwidth(float2(u, h)));
            float far = saturate((fw - 0.12) / 0.35);
            float3 avg = plain ? wall : lerp(wall, float3(0.12, 0.13, 0.14), kind > 1.5 ? 0.65 : 0.22);
            o.Albedo = lerp(albedo, avg, far) * _Brightness;
            o.Smoothness = lerp(smooth, 0.25, far);
            o.Metallic = lerp(metal, 0, far);
            o.Emission = emitCol * emit * _Night * (1 - far * 0.5);
        }
        ENDCG
    }
    FallBack "Diffuse"
}
