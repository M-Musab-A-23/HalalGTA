using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes the picture the minimap and the full map draw (Assets/Art/Map/MapAtlas.png, 1 m per pixel) from
/// the map chunks: ground, green, water, paths, roads and buildings in a dark, clear map style, with
/// the main roads in a warm colour on top. Run by IslamabadSliceBuilder when it builds the scene.
/// </summary>
public static class MapAtlasBuilder
{
    public const string AtlasPath = "Assets/Art/Map/MapAtlas.png";

    static readonly Dictionary<string, Color32> LayerColour = new()
    {
        ["_Ground"] = new Color32(48, 56, 50, 255),
        ["_Green"] = new Color32(46, 82, 48, 255),
        ["_Water"] = new Color32(44, 84, 120, 255),
        ["_Paths"] = new Color32(92, 92, 86, 255),
        ["_Roads"] = new Color32(168, 170, 168, 255),
        ["_Bridges"] = new Color32(168, 170, 168, 255),
        ["_Buildings"] = new Color32(104, 108, 116, 255),
    };
    static readonly string[] Order = { "_Ground", "_Green", "_Water", "_Paths", "_Roads", "_Bridges", "_Buildings" };
    static readonly Color32 Outside = new(18, 20, 23, 255), Edge = new(66, 70, 78, 255),
                            Main = new(226, 196, 120, 255), Secondary = new(214, 210, 196, 255);

    /// <summary>World area (x min, z min, width, depth) the atlas covers, from the road data's cells.</summary>
    public static Vector4 Area(SliceRoadData data)
    {
        var cols = data.cells.Where((_, i) => i % 2 == 1).ToList();
        var rows = data.cells.Where((_, i) => i % 2 == 0).ToList();
        float x0 = cols.Min() * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        float x1 = (cols.Max() + 1) * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        float z0 = rows.Min() * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        float z1 = (rows.Max() + 1) * SliceRoadData.CellSize + SliceRoadData.CellOrigin;
        return new Vector4(x0, z0, x1 - x0, z1 - z0);
    }

    public static Texture2D Bake(SliceRoadData data, IEnumerable<GameObject> chunkModels, System.Text.StringBuilder log)
    {
        var area = Area(data);
        int W = Mathf.RoundToInt(area.z), H = Mathf.RoundToInt(area.w);
        var px = new Color32[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = Outside;
        var layer = new byte[W * H];     // index+1 of the layer drawn last (for building outlines)
        var models = chunkModels.ToList();
        for (int li = 0; li < Order.Length; li++)
        {
            string suffix = Order[li];
            var col = LayerColour[suffix];
            foreach (var model in models)
                foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name.EndsWith(suffix) && f.sharedMesh))
                {
                    var m = mf.transform.localToWorldMatrix;
                    var mesh = mf.sharedMesh;
                    var v = mesh.vertices.Select(p => m.MultiplyPoint3x4(p)).ToArray();
                    for (int s = 0; s < mesh.subMeshCount; s++)
                    {
                        var t = mesh.GetTriangles(s);
                        for (int i = 0; i < t.Length; i += 3)
                        {
                            Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                            // walls add nothing seen from above; roofs and surfaces do
                            var n = Vector3.Cross(b - a, c - a);
                            if (Mathf.Abs(n.normalized.y) < 0.3f) continue;
                            Fill(px, layer, W, H, area, a, b, c, col, (byte)(li + 1));
                        }
                    }
                }
        }
        // building outlines: a building pixel next to a non-building one
        byte bl = (byte)(Order.Length);
        var copy = (Color32[])px.Clone();
        for (int y = 1; y < H - 1; y++)
            for (int x = 1; x < W - 1; x++)
            {
                int i = y * W + x;
                if (layer[i] != bl) continue;
                if (layer[i - 1] != bl || layer[i + 1] != bl || layer[i - W] != bl || layer[i + W] != bl) copy[i] = Edge;
            }
        px = copy;
        // main roads on top, by class
        int lines = 0;
        foreach (var r in data.roads)
        {
            bool main = r.highway is "trunk" or "primary" or "trunk_link" or "primary_link";
            bool second = r.highway is "secondary" or "secondary_link" or "tertiary";
            if (!main && !second) continue;
            float w = SliceLanes.Classes.TryGetValue(r.highway, out var cls) ? cls.width : 7f;
            var pts = SliceRoadData.Points(r);
            for (int i = 1; i < pts.Count; i++) { Thick(px, W, H, area, pts[i - 1], pts[i], w * 0.5f + (main ? 1.5f : 0.5f), main ? Main : Secondary); lines++; }
        }
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        tex.SetPixels32(px);
        tex.Apply();
        Directory.CreateDirectory(Path.GetDirectoryName(AtlasPath));
        File.WriteAllBytes(AtlasPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(AtlasPath);
        var imp = (TextureImporter)AssetImporter.GetAtPath(AtlasPath);
        imp.textureType = TextureImporterType.Default;
        imp.npotScale = TextureImporterNPOTScale.None;
        imp.mipmapEnabled = true;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.filterMode = FilterMode.Trilinear;
        imp.anisoLevel = 2;
        imp.maxTextureSize = 8192;
        imp.sRGBTexture = true;
        imp.alphaSource = TextureImporterAlphaSource.None;
        imp.textureCompression = TextureImporterCompression.Compressed;
        imp.SaveAndReimport();
        log?.AppendLine($"INFO  map atlas {W} x {H} px (1 m per pixel), {lines} main road segments drawn on top");
        return AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
    }

    static void Fill(Color32[] px, byte[] layer, int W, int H, Vector4 area, Vector3 a, Vector3 b, Vector3 c, Color32 col, byte li)
    {
        Vector2 A = new(a.x - area.x, a.z - area.y), B = new(b.x - area.x, b.z - area.y), C = new(c.x - area.x, c.z - area.y);
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.x, Mathf.Min(B.x, C.x))));
        int x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(A.x, Mathf.Max(B.x, C.x))));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.y, Mathf.Min(B.y, C.y))));
        int y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(A.y, Mathf.Max(B.y, C.y))));
        float area2 = (B.x - A.x) * (C.y - A.y) - (B.y - A.y) * (C.x - A.x);
        if (Mathf.Abs(area2) < 1e-6f) return;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float w0 = (B.x - p.x) * (C.y - p.y) - (B.y - p.y) * (C.x - p.x);
                float w1 = (C.x - p.x) * (A.y - p.y) - (C.y - p.y) * (A.x - p.x);
                float w2 = (A.x - p.x) * (B.y - p.y) - (A.y - p.y) * (B.x - p.x);
                bool inside = area2 > 0 ? (w0 >= 0 && w1 >= 0 && w2 >= 0) : (w0 <= 0 && w1 <= 0 && w2 <= 0);
                if (!inside) continue;
                int i = y * W + x;
                px[i] = col; layer[i] = li;
            }
    }

    static void Thick(Color32[] px, int W, int H, Vector4 area, Vector3 a, Vector3 b, float half, Color32 col)
    {
        Vector2 A = new(a.x - area.x, a.z - area.y), B = new(b.x - area.x, b.z - area.y);
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.x, B.x) - half)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(A.x, B.x) + half));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.y, B.y) - half)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(A.y, B.y) + half));
        var d = B - A;
        float L2 = Mathf.Max(1e-4f, d.sqrMagnitude);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float t = Mathf.Clamp01(Vector2.Dot(p - A, d) / L2);
                if ((A + d * t - p).sqrMagnitude <= half * half) px[y * W + x] = col;
            }
    }
}
