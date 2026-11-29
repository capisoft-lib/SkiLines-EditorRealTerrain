# Import your first ski area

This guide follows **Portes du Soleil** through the four screens of the import wizard. Click any screenshot to inspect the controls at full size. For a first map, try framing a single village, its valley lift and a nearby summit. That gives you a short first route to test.

## Install on Windows

For the native Mac game, follow the [macOS installation guide](macos.md), then continue with [1. Frame the resort](#1-frame-the-resort).

1. Close Ski Lines. In Steam, open **Ski Lines → Manage → Browse local files**. Keep the folder containing `Ski Lines.exe` open.
2. If BepInEx 5 is already installed, go to step 3. Otherwise, extract **BepInEx 5.4.23.6 for Windows x64** into the game folder. Launch Ski Lines once, then close it. [Download BepInEx](https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip)
3. Download the mod ZIP from **Assets** on the latest release. Extract its `BepInEx` folder into the same game folder, merging the folders. The plugin should be at `BepInEx/plugins/EditorRelief/SkiLines.EditorRelief.dll`. Use the same steps to update. [Latest Windows release](https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/releases/latest)
4. Launch the full game and open **Workshop → New Map**. On an existing custom map, use **Import** below **Regenerate** in the level editor.

## 1. Frame the resort

Search for a resort or enter GPS coordinates. Left-drag to draw the 16:9 frame. Drag inside it to move it. Right-drag to pan and scroll to zoom. Use the rotation slider or Alt-drag to align a valley. **North** restores north-up.

The dimensions below the map describe the real area. **Auto** recommends a playable game size from the frame width. You can choose Small, Medium or Large yourself. Palette and playable size are separate choices.

[![English area selection showing the rotated 44 × 24.75 km Portes du Soleil frame](images/selection.png)](images/selection.png)

## 2. Shape the terrain

Start with the measured minimum and maximum elevations. Change either value to stretch or compress the vertical scale. **Auto** beside the elevation fields restores the measured range. Choose 20, 40, 60, 80 or 100 contour bands. In the example below, 2,774 m of relief divided into 40 bands gives **69.35 m per band**.

Move **Band spacing** to set the vertical gap in whole metres. With 100 bands, **5 m** gives 500 m of total relief. The two altitude fields update as you move the slider. The new range stays centred on your current range where possible, within the game's 0–10,000 m bounds. Ski Lines reads the exported altitudes and band count directly from the Workshop map.

- **Fall-line difficulty** colours the estimated difficulty of skiing straight downhill. A route drawn across that slope can be easier.
- **Generate snow** enables snow. Move **Snowline** to a specific altitude or leave it on Auto for the region setting. To change snow already painted on a draft, select **Replace existing snow**.
- **Import mapped forests** uses satellite tree cover. **Tree density** adjusts the preview from 0% to 200%, with 100% as the baseline. With mapped forests off, it scales the trees already on the draft.

[![English terrain preview showing elevation, contour bands, snowline and tree density](images/terrain.png)](images/terrain.png)

## 3. Choose destinations and scenery

Click **Load pistes and places**. The blue piste lines help identify suitable locations. You build the playable runs yourself. The red rectangle marks the area eligible for new suggestions.

Set **Optional POIs** to the number of suggestions you want. **Gold** icons are suggestions. Click **Add these … POIs** to turn them **white** and include them in the import. The map shows the entire schedule. Each badge gives the opening day and hovering reveals the exact time. The screenshot shows a reopened draft with all 45 places already selected.

For new suggestions, choose **Vanilla** for the default arrival pace. **Progressive** leaves the opening station and first available destination together on day one, then schedules morning arrivals through day five. From day six, places can open in the morning and at noon. The editor lets you adjust the schedule afterwards.

**Add real scenery** is optional. It places native buildings, water and rocks from mapped features. A cliff needs both a mapped edge and a matching downhill face. You can remove scenery additions independently. **Delete all POIs** clears every selected point, including the starting station.

[![English points-of-interest page showing the 45 selected destinations and their opening days](images/poi.png)](images/poi.png)

## 4. Check what will open on day one

Compare **POIs to import** with **at start**. This map has **45** scheduled places, **two** open at 06:00 on day one, and a final arrival on day 25. If your expected destinations are missing from the total, click **Previous** and add the gold suggestions. Confirm with **Import** when the total matches your plan.

[![English review showing 45 places to import, two at opening and the last arrival on day 25](images/review.png)](images/review.png)

Test the opening route in the level editor, then save or publish using the game's Workshop controls. Players who download your map can play it with the base game. To adjust an imported map, click **Import** again. It reopens at the POI screen. Use **Previous** twice to return to the geographic frame.

## If something looks unexpected

- **Only one station after import?** The slider controls gold suggestions. Add them on page 3 and check the total on page 4 before confirming.
- **No places loaded?** Check your network connection and try loading again. Suggestions depend on the mapped features inside your frame. Previously downloaded place and scenery data can be reused for up to 30 days.
- **Removing the mod?** Close Ski Lines and remove `BepInEx/plugins/EditorRelief/SkiLines.EditorRelief.dll`. Saved Workshop maps keep the imported terrain and their schedule.

## Geographic data

The selection map uses Esri World Topographic Map. Search uses Photon. Elevation comes from Mapzen Terrain Tiles. Pistes, lifts, places and scenery use OpenStreetMap. [Esri and contributors](https://www.arcgis.com/home/item.html?id=6e850093c837475e8c23d905ac43b7d0) · [Photon](https://github.com/komoot/photon) · [Mapzen regional credits](https://github.com/tilezen/joerd/blob/master/docs/attribution.md) · [© OpenStreetMap contributors, ODbL](https://www.openstreetmap.org/copyright)

Mapped forests use 2024 Sentinel-2 Land Cover by Impact Observatory, Microsoft and Esri. [Dataset](https://www.arcgis.com/home/item.html?id=cfcb7609de5f478eb7666240902d4d3d) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)
