Editor Real Terrain {version} for Ski Lines

Installation

1. Use the full Windows x64 version of Ski Lines. The mod uses BepInEx 5.4.23.6.
2. In Steam, open Ski Lines > Manage > Browse local files.
   This folder contains Ski Lines.exe.
3. If BepInEx is already active, skip to step 4. Otherwise, download
   BepInEx Windows x64, extract it into the game folder, launch the game
   once, then exit.
   https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip
4. With the game closed, extract the BepInEx folder from this ZIP into
   the game folder and merge it with the existing BepInEx folder.
   The DLL should be located at
   BepInEx/plugins/EditorRelief/SkiLines.EditorRelief.dll
5. Launch the game, open Play and scroll down to Workshop > Create Level.
   For an existing custom level, click Import in the level editor.

The basemap, elevation data, and place-name search use an internet
connection.

Map selection

Draw a frame to see its width and recommended game size. On a new map, Auto follows the frame. Choose a size yourself to keep it when you reframe. An existing draft keeps its saved size.

Terrain preview

In step 2, click Fall-line difficulty to show or hide the overlay. Its four
colours estimate the difficulty of skiing straight downhill between contours.
Turn it off to compare the same terrain. A traverse can be easier.

Choose 20, 40, 60, 80 or 100 bands. Move Band spacing to choose the gap in whole metres. For example, 100 bands at 5 m give 500 m of total relief. The slider updates both altitude fields. Auto restores the measured minimum and maximum.

In step 3, use the slider to choose how many suggestions appear in gold. Click Add to keep them in white. Each marker shows its opening day. Hover over it for the exact time. Up to four valley stations can be selected, including the starting station, depending on mapped public access and spacing.

After the first import, Import reopens the draft at the points of interest step. Step 4 shows the palette, terrain, how many POIs open at the start and how many will be imported in total. The game opens destinations progressively using the schedule saved with the map. Return to step 3 to add any pending suggestions.

Uninstall

Close the game and delete the mod DLL listed in step 4.

Data credits

Esri World Topographic Map — https://www.arcgis.com/home/item.html?id=6e850093c837475e8c23d905ac43b7d0
Mapzen Terrain Tiles — https://github.com/tilezen/joerd/blob/master/docs/attribution.md
Photon geocoder — https://github.com/komoot/photon
OpenStreetMap data — https://www.openstreetmap.org/copyright
Sentinel-2 Land Cover 2024 © Impact Observatory, Microsoft, Esri — CC BY 4.0
https://www.arcgis.com/home/item.html?id=cfcb7609de5f478eb7666240902d4d3d
https://creativecommons.org/licenses/by/4.0/
