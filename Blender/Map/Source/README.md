# Map source data

`slice_F6_F7_BlueArea.osm` - OpenStreetMap extract of a 2.0 x 2.0 km slice of Islamabad
covering the east half of F-7 (incl. Jinnah Super), the west edge of F-6 (east of 7th Avenue)
and the Blue Area frontage along Jinnah Avenue.

- Box (WGS84): south 33.7105, west 73.05454, north 33.72854, east 73.07614
- Downloaded 2026-12-22 from api.openstreetmap.org (`/api/0.6/map`, six tiles) and merged with
  `Tools/map/merge_osm.py` (dedupe by id, clip to the box, edge-crossing features kept whole).

Map data (c) OpenStreetMap contributors, available under the Open Database License (ODbL) 1.0:
https://www.openstreetmap.org/copyright. The game's credits must carry this attribution.

`islamabad_area.osm` is the source of the current map: the corrected slice above plus the areas west to
Faisal Masjid and south to the Pakistan Monument (Tools/map/area.py), merged by Tools/map/merge_area.py
and fix_elevated.py. Same source and licence.
