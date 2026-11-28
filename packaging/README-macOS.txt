Editor Real Terrain {version} for Ski Lines — macOS

Tested on Intel macOS 15.7.7 with the full native Mac game and BepInEx
5.4.23.6. Apple Silicon has not been validated. The mod DLL is shared
with the Windows package; the BepInEx loader must match your OS.

Installation

1. Close Ski Lines. In Steam, open Properties > Installed Files > Browse.
   Keep the folder containing Ski Lines.app open.
2. Install BepInEx 5.4.23.6 for macOS universal beside Ski Lines.app.
   Do not install Windows BepInEx on the native Mac game. If a loader is
   already installed, check its version before replacing it.
   https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_macos_universal_5.4.23.6.zip
3. Copy the BepInEx folder from this ZIP into the same game folder.
   The mod DLL must be at:
   BepInEx/plugins/EditorRelief/SkiLines.EditorRelief.dll
4. Make run_bepinex.sh executable in Terminal. For the default library:
   chmod u+x "$HOME/Library/Application Support/Steam/steamapps/common/Ski Lines/run_bepinex.sh"
   Open run_bepinex.sh in a text editor and set executable_name="Ski Lines.app".
   On Intel, set archpreference="x86_64" in run_bepinex.sh.
5. In Steam > Properties > General > Launch Options, enter the absolute
   script path in quotes, followed by %command%. Replace <username>:
   "/Users/<username>/Library/Application Support/Steam/steamapps/common/Ski Lines/run_bepinex.sh" %command%
6. Launch through Steam. Check BepInEx/LogOutput.log for:
   Loading [Editor Real Terrain {version}]
   Open Play, scroll to Workshop and choose Create Level. For an existing
   custom level, use Import in the level editor.

Map creation guide

https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/blob/v{version}/docs/guide.md
Mac setup and test scope:
https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/blob/v{version}/docs/macos.md

Draw a frame, preview the terrain, load pistes and places, then select the
suggested points of interest before confirming the import. The geographic
data downloads require an internet connection. Saved levels use the native
game format. The mod is needed for importing, not for playing those levels.

Uninstall

Close the game and remove only the mod DLL listed in step 3. To disable
BepInEx itself, also clear the Steam launch option. Do not modify the app
bundle or disable macOS security protections to install this mod.

Data credits

Esri World Topographic Map — https://www.arcgis.com/home/item.html?id=6e850093c837475e8c23d905ac43b7d0
Mapzen Terrain Tiles — https://github.com/tilezen/joerd/blob/master/docs/attribution.md
Photon geocoder — https://github.com/komoot/photon
OpenStreetMap data — https://www.openstreetmap.org/copyright
Sentinel-2 Land Cover 2024 © Impact Observatory, Microsoft, Esri — CC BY 4.0
https://www.arcgis.com/home/item.html?id=cfcb7609de5f478eb7666240902d4d3d
https://creativecommons.org/licenses/by/4.0/
