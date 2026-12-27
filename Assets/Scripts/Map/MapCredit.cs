using UnityEngine;

/// <summary>Shows the map data credit that the OpenStreetMap licence (ODbL) asks for, in the bottom right corner.</summary>
public class MapCredit : MonoBehaviour
{
    public const string Text = "Map data \u00A9 OpenStreetMap contributors";
    GUIStyle style;

    void Awake() => useGUILayout = false;

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerRight };
        style.fontSize = Mathf.Max(11, Screen.height / 68);
        var r = new Rect(0f, 0f, Screen.width - 12f, Screen.height - 8f);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.7f);
        style.Draw(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), Text, false, false, false, false);
        style.normal.textColor = new Color(1f, 1f, 1f, 0.9f);
        style.Draw(r, Text, false, false, false, false);
    }
}