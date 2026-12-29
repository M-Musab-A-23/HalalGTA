using UnityEngine;

/// <summary>Small drawing helpers shared by the on-screen parts (job board, missions, prayers, menus).</summary>
public static class Hud
{
    /// <summary>A menu or the full map covers the screen: the game's own lines are not drawn.</summary>
    public static bool Hidden => GameMenu.IsOpen || MapHud.FullOpen;

    /// <summary>The dark backing behind the game's own lines, so they read over a bright sky or road.</summary>
    public static readonly Color Backing = new(0.02f, 0.03f, 0.04f, 0.58f);

    /// <summary>A font size for this screen: its height over the given number, not below the least, times the text size from the settings.</summary>
    public static int FontSize(int least, int perHeight) => FontSize(least, perHeight, Screen.height, GameSettings.Current.textSize);
    public static int FontSize(int least, int perHeight, float height, int percent) => Mathf.RoundToInt(Mathf.Max(least, height / perHeight) * percent / 100f);

    /// <summary>Text with a dark outline.</summary>
    public static void Label(GUIStyle style, Rect r, string text, TextAnchor anchor, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        style.alignment = anchor;
        style.normal.textColor = new Color(0f, 0f, 0f, 0.8f * color.a);
        float o = Mathf.Max(1f, style.fontSize / 18f);
        for (int i = 0; i < 4; i++)
            style.Draw(new Rect(r.x + (i < 2 ? -o : o), r.y + (i % 2 == 0 ? -o : o), r.width, r.height), text, false, false, false, false);
        style.normal.textColor = color;
        style.Draw(r, text, false, false, false, false);
    }

    public static void Box(Rect r, Color color)
    {
        var old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    /// <summary>A dark box in the upper middle of the screen with the given lines, the first one highlighted.</summary>
    public static void Panel(GUIStyle style, string[] lines, float line)
    {
        float w = Mathf.Min(Screen.width - 32f, style.fontSize * 44f), h = 20f;
        style.wordWrap = true;
        var tall = new float[lines.Length];
        for (int i = 0; i < lines.Length; i++) h += tall[i] = Mathf.Max(line, style.CalcHeight(new GUIContent(lines[i]), w - 24f) + line * 0.3f);
        var box = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.2f, w, h);
        Box(box, new Color(0.05f, 0.07f, 0.09f, 0.72f));
        float y = box.y + 10f;
        for (int i = 0; i < lines.Length; y += tall[i], i++)
            Label(style, new Rect(box.x + 12f, y, box.width - 24f, tall[i]), lines[i], TextAnchor.MiddleCenter, i == 0 ? new Color(1f, 0.92f, 0.6f) : Color.white);
        style.wordWrap = false;
    }

    /// <summary>A small square over a point in the world with a caption, kept at the screen edge when out of view.</summary>
    public static void Marker(GUIStyle style, Vector3 world, string caption, Color col, float line)
    {
        var cam = Camera.main;
        if (!cam) return;
        Vector3 s = cam.WorldToScreenPoint(world);
        bool behind = s.z < 0f;
        if (behind) s = -s;
        float x = s.x, y = Screen.height - s.y;
        float m = 40f, bottom = HudText.MessageArea(Screen.width, Screen.height).yMin - line * 2f;       // clear of the messages
        if (behind || x < m || x > Screen.width - m || y < m + line * 2f || y > bottom)
        {
            Vector2 c = new(Screen.width * 0.5f, Screen.height * 0.5f), d = new Vector2(x, y) - c;
            if (behind) d = d.sqrMagnitude > 1f ? d : Vector2.down;
            float k = Mathf.Min((Screen.width * 0.5f - m) / Mathf.Max(1f, Mathf.Abs(d.x)), (Screen.height * 0.5f - m - line) / Mathf.Max(1f, Mathf.Abs(d.y)));
            x = c.x + d.x * k; y = Mathf.Min(c.y + d.y * k, bottom);
        }
        // not over the minimap either: beside it
        var map = MapHud.RadarRect(Screen.width, Screen.height);
        if (x < map.xMax + 45f && y > map.yMin - line * 1.6f) x = map.xMax + 45f;
        Box(new Rect(x - 7f, y - 7f, 14f, 14f), new Color(0f, 0f, 0f, 0.6f));
        Box(new Rect(x - 5f, y - 5f, 10f, 10f), col);
        Label(style, new Rect(x - 100f, y + 8f, 200f, line), caption, TextAnchor.UpperCenter, col);
    }

    /// <summary>Beacons are clearest from afar: near the camera they fade, and are gone before they could fill the view.</summary>
    public const float BeaconWidth = 0.9f, BeaconFull = 25f, BeaconGone = 6f;
    /// <summary>How much of a beacon shows from this far away (flat metres): 0 close by, 1 from 25 m.</summary>
    public static float BeaconShare(float metres) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BeaconGone, BeaconFull, metres));
    const float BeaconAlpha = 0.38f;

    /// <summary>A tall, thin see-through column that marks a place from across the sector (no collider, no shadow).</summary>
    public static GameObject Beacon(Transform parent, string name, Color color, Material material)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
        go.transform.SetParent(parent, false);
        var col = go.GetComponent<Collider>();
        if (Application.isPlaying) Object.Destroy(col); else Object.DestroyImmediate(col);
        go.transform.localScale = new Vector3(BeaconWidth, 40f, BeaconWidth);                 // 80 m high, seen over the houses
        var r = go.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (material) r.sharedMaterial = new Material(material) { color = color, name = name };
        go.SetActive(false);
        return go;
    }

    public static void Put(GameObject beacon, Vector3? at)
    {
        if (!beacon) return;
        if (beacon.activeSelf != at.HasValue) beacon.SetActive(at.HasValue);
        if (!at.HasValue) return;
        beacon.transform.position = at.Value + Vector3.up * 39.5f;
        var cam = Camera.main;
        var m = beacon.GetComponent<MeshRenderer>().sharedMaterial;
        if (!cam || !m) return;
        Vector3 d = cam.transform.position - at.Value;
        d.y = 0f;
        var c = m.color;
        c.a = BeaconAlpha * BeaconShare(d.magnitude);
        m.color = c;
    }
}
