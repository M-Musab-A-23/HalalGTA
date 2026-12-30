# HalalGTA

An open-world 3D driving game set in a real-scale **Islamabad**, built with **Unity** and **Blender**. In the game it is called **Margalla Drive**.

HalalGTA takes everything players love about classic open-world games (free roam, cars, missions, a living city) and reimagines every action in a halal way. No crime, no violence, no gambling: just driving, earning, helping people and exploring the capital.

## The idea

| Classic open-world | HalalGTA |
| --- | --- |
| Stealing cars | Drive your own car, or one you are lent for a job |
| Weapons and shootouts | Deliveries, ambulance runs, rescues and community work |
| Heists | Rescue operations and charity work |
| Police chases | Ambulance runs with a siren, and traffic gives way |
| Wanted level | Trust rating that drops with red lights and careless driving |
| Stolen money | Earned fares, with zakat and sadaqah |
| Hitting pedestrians | Pedestrians step clear, and hitting anyone costs trust |
| "Wasted" | Never trapped: the car is set back on its wheels |

## What is in the game

- **Islamabad from OpenStreetMap:** F-6, F-7, G-6, G-7 and the Blue Area, west to Faisal Masjid and south to the Pakistan Monument (about 11 km2), on real elevation data, with 7th Avenue sunk under its real bridges.
- **A detailed city:** every building gets its own windows sized to its walls, curtains, grilles, doors, shopfronts with 64 made-up shop names in Urdu and English, plaster or brick colours, parapets, stair rooms, water tanks, AC units and concrete sunshades. Road markings and zebra crossings, more than 17,000 trees of five local kinds (sheesham, amaltas, safeda, chir pine, shrubs), about 1,450 street lamps and parked cars in the car parks. The Margalla Hills stand along the north.
- **Day and night:** the sun stands where it really is over Islamabad for the game's date and time, so Fajr comes at first light and Maghrib at sunset. After dark, windows and shop signs light up, street lamps come on and traffic drives with headlights.
- **Ten vehicles** with fictional names (hatchbacks, sedans, an SUV, a pickup, a carry van, a rickshaw, a 70cc bike and a Metro bus), with glossy paint, chrome, reflections and drivers at the wheel. Every vehicle has a made-up number of its own on its plates.
- **A living city:** 40 AI vehicles that follow the lanes and signals of left-hand traffic, and 60 pedestrians in everyday dress who wait for gaps at crossings. They keep to the streets near you, and are only ever moved out of sight. Traffic gives way before turning across you.
- **On foot or at the wheel:** walk, run, and get in and out of any vehicle you may use.
- **Minimap and city map:** a round minimap with the way to your goal along the roads, and a full map (G) with zoom, road names, masjids and your own waypoint.
- **Work:** six delivery routes (fares in rupees, early and late, tips), two ambulance runs, a rescue and two community jobs.
- **Halal systems:** a game clock with real prayer times and reminders, praying at a masjid with the congregation (facing the qibla, with the standing, bowing and prostrating shown), Jumu'ah on Fridays, zakat and sadaqah (nisab: the official 2026 figure, asked before anything is paid), a trust rating, and saving with a backup of the last good save.
- **Landmarks:** Faisal Masjid and the Pakistan Monument, modelled to their real footprints, and ten neighbourhood masjids on theirs, with worshippers around the prayer times.
- **Sound:** engines, tyres, horn, knocks, footsteps, the hum of the city, birds by day and crickets by night, all made in code. No music.

## Controls

| On foot | In a vehicle | Anywhere |
| --- | --- | --- |
| WASD walk, Left Shift run, mouse look | WASD drive, Space brake, Left Shift handbrake | Esc menu, G map, M missions |
| F get in | F get out (when stopped) | J take a parcel |
| P pray | L headlights, Q/E indicators, X hazards |  |
| E (hold) help or pick up in a mission | B horn, H siren on an ambulance run |  |

The arrow keys walk and drive too. All keys except Esc and the arrows can be changed on the **Controls** page of the menu; the hints on screen show the keys you chose. J away from a pickup tells you how far it is. In a vehicle that lies on its side or hangs on a slope with its wheels in the air, F gets you out and F again sets it upright.

## Settings

Graphics quality, full screen, three volumes (everything, effects, surroundings), text size (100, 125 or 150 %), mouse speed and direction, prayer reminders and the Asr rule, reminders for the real prayer times, the length of a game day, and the nisab. They are kept in `margalla_settings.json` beside the save.

## Performance

The target is the usual PC standard on the minimum-spec laptop (Intel i5-1135G7, 8 GB RAM, GeForce MX350): at least 60 fps on average and a 1% low of at least 30 fps at 1920x1080, on the default Ultra settings. The built-in benchmark (`-margalla-bench <folder>`) drives five routes by day, one by night and two overviews, and writes the result to `MapBenchmark.txt` in that folder.

## Building and testing

- Unity 6000.3, built-in render pipeline, Windows x64. Blender 5 for the models (`Tools/vehicles`, `Tools/people`, `Tools/trees`, `Tools/landmarks`, `Tools/map`); `Tools/signs` draws the lettering of shops, masjids and number plates (fonts: Inter and Noto Sans Arabic, SIL Open Font License).
- All automated tests: `Unity.exe -batchmode -quit -projectPath . -executeMethod SliceTrafficBuilder.RunAllTests` (report in `Verification/AllTests.txt`).
- Game build: menu **Margalla Drive > Build Game** (`Builds/MargallaDrive`). A single-file copy for players: `powershell -File Tools/PackagePortable.ps1` (`Builds/Portable/MargallaDrive.exe`).

## Map data

Map data (c) OpenStreetMap contributors, available under the Open Database License (ODbL). The credit is shown in the game.

## Disclaimer

HalalGTA is an independent fan project. It is not affiliated with Rockstar Games or Take-Two Interactive. All vehicle brands, businesses and names of people in the game are fictional.

## Author

**Muhammad Musab Abdullah** ([@M-Musab-A-23](https://github.com/M-Musab-A-23))
