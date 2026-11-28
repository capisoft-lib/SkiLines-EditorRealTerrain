# Editor Real Terrain for Ski Lines

Turn a real ski area into a playable **Ski Lines** Workshop map. Draw a rectangle around a resort, bring its terrain into the level editor, then choose where skiers start and which destinations open over the following days. Only the map creator needs the mod. Players can play the finished map in the base game.

**[Windows ZIP](https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/releases/latest/download/SkiLines-EditorRelief-Windows.zip)** · **[macOS ZIP](https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/releases/latest/download/SkiLines-EditorRelief-macOS.zip)** · [Illustrated guide](docs/guide.md) · [Release notes](https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/releases/latest)

Windows x64 uses BepInEx 5 for Windows. The native Mac game uses BepInEx 5 for macOS: see [macOS installation and tested configuration](docs/macos.md). Mac Intel is tested; Apple Silicon is not yet validated.

![English import review showing 45 POIs in the Portes du Soleil, with two open at the start](docs/images/review.png)

### Build from source

Install the full game, BepInEx 5 for your platform (Windows x64 or macOS universal), and a .NET SDK. The project reads its assembly references from your local game installation and detects the standard Steam library on Windows and macOS. From the repository root, run:

```sh
dotnet build modding/SkiLines.EditorRelief.csproj -c Release
```

For a different Steam library, pass the game directory, for example `"-p:GameDir=D:/SteamLibrary/steamapps/common/Ski Lines"`. The plugin is `modding/bin/Release/netstandard2.1/SkiLines.EditorRelief.dll`.

Editor Real Terrain is an unofficial community mod. See the [guide and geographic data credits](docs/guide.md#geographic-data).

### Publishing a new version

Build the Release DLL against the full game and validate that exact DLL in the game. Then package it with:

```sh
python3 tools/package_release.py --dll modding/bin/Release/netstandard2.1/SkiLines.EditorRelief.dll
```

The command creates and verifies Windows and macOS ZIPs in `dist/`, with English and French installation notices, an internal DLL checksum, stable filenames, versioned filenames, and an archive-level `SHA256SUMS.txt`. Both platform ZIPs contain the same plugin DLL; download BepInEx separately for the target OS. Game assemblies and BepInEx binaries are not redistributed.

Tag the reviewed source commit, upload all five files from `dist/` to the matching GitHub release and mark it **Latest**. Preserve both stable asset names so existing download links keep working. Record which platforms were actually tested in the release notes; do not infer Apple Silicon support from an Intel test.
