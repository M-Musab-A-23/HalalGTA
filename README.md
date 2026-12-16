# Margalla Drive

Drive the original Kestrel S1 through Cedar Sector, a fictional Islamabad-inspired neighborhood with a 5-by-5 street grid, flat-roofed homes, market arcades, green spaces, and a Margalla-style ridgeline. The district is open to explore from the moment you start.

The courier job takes you from Cedar Nursery to Hillview Garden with a load of seedlings. The amber map marker shows the next stop. From the starting bay, drive straight north to the nursery. After pickup, continue north to the next intersection, turn right, and follow that road to the garden. Stop in each marked bay and press **E**. Once you deliver, **Tab** readies another trip. The game focuses on peaceful driving, gardening, and neighborhood service. The soundtrack consists of vehicle audio.

## Play on Windows

Share the single file `Builds/Portable/MargallaDrive.exe`. Double-click it on Windows x64 to play. The launcher unpacks the bundled Unity player into a temporary folder and removes it after normal exit. Repackage a new Windows build with `powershell -ExecutionPolicy Bypass -File Tools/PackagePortable.ps1`.

| Key | Action |
| --- | --- |
| W / S or ↑ / ↓ | Accelerate, brake into reverse |
| A / D or ← / → | Steer |
| Space | Brake |
| E | Collect or deliver when parked at the active bay |
| M | View sector map |
| V | Switch chase and bonnet cameras |
| R | Recover to the starting bay |
| N | Toggle vehicle sound |
| Esc | Pause |
| Tab | Start another job after delivery |

## Source and rebuild

- Open this folder as a Unity **6000.3.24f1** project. The playable scene is `Assets/Scenes/CedarSector.unity`.
- Open `Blender/MargallaDrive.blend` in Blender **4.5 LTS**. The original vehicle, tree, and pavilion are in separate collections. The exported FBX models are in `Assets/Art`.
- In Unity use **Margalla Drive → Build Windows x64** to regenerate the district and player. The scene generator overwrites the generated scene, so use a separate scene for manual layout changes you want to keep.
- Run `powershell -ExecutionPolicy Bypass -File Tools/BuildAndTest.ps1` to build and test using the signed-in Unity CLI. Add `-SkipBuild` to test the existing executable. The smoke test drives through the courier route using the live vehicle physics and records its results and screenshots in `Verification`.
- To regenerate the original Blender models from the script, run Blender in background mode with `--python Tools/make_art.py -- D:/HalalGTA`.

This release covers one neighborhood, one drivable vehicle, and a repeatable two-stop delivery.
