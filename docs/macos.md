# Install on macOS

Use the full native Mac version of Ski Lines. The game requires macOS 14 or later. The demo does not expose the full level editor used by this mod.

## Installation

1. Close Ski Lines. In Steam, open **Ski Lines → Properties → Installed Files → Browse**. The game folder contains `Ski Lines.app`.
2. Download [BepInEx 5.4.23.6 for macOS universal](https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_macos_universal_5.4.23.6.zip). Extract it beside `Ski Lines.app`, keeping its `BepInEx` directory, `libdoorstop.dylib`, and `run_bepinex.sh`. If a loader is already installed, check its version before replacing it.
3. Download the [Editor Real Terrain macOS ZIP](https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/releases/latest/download/SkiLines-EditorRelief-macOS.zip). Copy its `BepInEx/plugins/EditorRelief` directory into the matching `BepInEx/plugins` directory in the game folder. Do not install a Windows BepInEx loader on macOS. The Windows and macOS mod archives contain the same managed plugin DLL, with different installation notices.
4. In Terminal, give the loader script permission to run, using your actual game folder:

   ```sh
   chmod u+x "$HOME/Library/Application Support/Steam/steamapps/common/Ski Lines/run_bepinex.sh"
   ```

5. Open `run_bepinex.sh` in a text editor and set `executable_name="Ski Lines.app"`. For the tested Intel Mac, also set `archpreference="x86_64"`. Apple Silicon was not tested; the universal loader's default is `arm64,x86_64`.

6. In **Steam → Ski Lines → Properties → General → Launch Options**, enter the absolute script path in quotes followed by `%command%`. For example, replace `<username>` with your macOS account name:

   ```text
   "/Users/<username>/Library/Application Support/Steam/steamapps/common/Ski Lines/run_bepinex.sh" %command%
   ```

7. Launch through Steam. Check `BepInEx/LogOutput.log` for `Loading [Editor Real Terrain 1.16.4]` and the message confirming detection of the full game's editor. Open **Play → Workshop → Create Level**. For an existing custom level, select **Import** in the editor. Continue with the [four-screen import guide](guide.md#1-frame-the-resort).

The game app bundle does not need to be modified. To disable the loader, clear the Steam launch option. To remove only this plugin, close the game and remove `BepInEx/plugins/EditorRelief/SkiLines.EditorRelief.dll`.

## Build from source

With the full game and BepInEx installed in the default Steam library, run:

```sh
dotnet build modding/SkiLines.EditorRelief.csproj -c Release
```

The project detects the game's `Ski Lines.app/Contents/Resources/Data/Managed` directory. For a different Steam library, supply `-p:GameDir="/absolute/path/to/Ski Lines"`. `ManagedDir` and `BepInExDir` can also be overridden explicitly.

## Tested configuration

Verified on 28 November 2026 with Intel macOS 15.7.7, the native full game using Unity 6000.5.9f1, BepInEx 5.4.23.6, and the unchanged published Editor Real Terrain 1.16.3 DLL.

The test imported a 7.21 × 4.05 km area around Avoriaz, with elevations from 1,037 to 2,286 metres, 40 contour bands, generated snow, satellite-derived forests, 20 scheduled points of interest, and 73 mapped scenery objects. Search, terrain preview, difficulty overlay, POI loading, progressive scheduling, scenery import, native editor application, local saving, launching the editor's Test mode, and returning to the editor were exercised. The importer reopened with the 20 selected POIs and their schedule intact.

For release 1.16.4, the rebuilt DLL was installed directly from the generated macOS ZIP. Steam startup, loading the saved Avoriaz level in the native editor, and reopening the importer with all 20 POIs and their schedule were checked again without a plugin exception. Its assembly references match the previously tested 1.16.3 DLL. Both platform ZIPs contain this exact 1.16.4 DLL. A fresh Windows runtime test was not performed for 1.16.4.

One POI service request timed out; the fallback request succeeded. No mod exception was recorded during this workflow. Workshop publication, a complete multi-day playthrough, and Apple Silicon were not tested.
