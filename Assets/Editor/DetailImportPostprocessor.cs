using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Import-time finishing for the people and vehicle models:
///  - People (Assets/Art/People): each part has a decimated "_LOD1" twin; a LODGroup on the model root
///    shows the full figure close up and the light one further away, so every pedestrian, the player and
///    the mission figures get it wherever they are instantiated.
/// (Vehicle materials get their physically based values in VehiclePrefabBuilder, as project materials.)
/// </summary>
public class DetailImportPostprocessor : AssetPostprocessor
{
    public override uint GetVersion() => 3;

    void OnPostprocessModel(GameObject root)
    {
        if (!assetPath.StartsWith("Assets/Art/People/")) return;
        var all = root.GetComponentsInChildren<Renderer>(true);
        var lod1 = all.Where(r => r.name.Contains("_LOD1")).ToArray();
        var lod0 = all.Where(r => !r.name.Contains("_LOD1")).ToArray();
        if (lod1.Length == 0) return;
        foreach (var r in lod1) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        var group = root.GetComponent<LODGroup>();      // (not ??: a missing component is a fake null)
        if (!group) group = root.AddComponent<LODGroup>();
        // a 1.7 m figure: full detail to ~30 m, the light one to ~250 m (before the quality LOD bias)
        group.SetLODs(new[] { new LOD(0.05f, lod0), new LOD(0.006f, lod1) });
        group.RecalculateBounds();
    }
}
