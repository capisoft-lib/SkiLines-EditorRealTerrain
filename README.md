# Editor Real Terrain for Ski Lines

Turn a real ski area into a playable **Ski Lines** Workshop map. Draw a rectangle around a resort, bring its terrain into the level editor, then choose where skiers start and which destinations open over the following days. Only the map creator needs the mod. Players can play the finished map in the base game.

**[Download the latest Windows ZIP](https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/releases/latest/download/SkiLines-EditorRelief-Windows.zip)** · [Installation and illustrated guide](docs/guide.md) · [Release notes](https://github.com/capisoft-lib/SkiLines-EditorRealTerrain/releases/latest)

![English import review showing 45 POIs in the Portes du Soleil, with two open at the start](docs/images/review.png)

### Build from source

Install the full Windows game, BepInEx 5 for Windows x64, and a .NET SDK. The project reads its assembly references from your local game installation. From the repository root, run:

```powershell
dotnet build modding/SkiLines.EditorRelief.csproj -c Release
```

For a different Steam library, pass the game directory, for example `"-p:GameDir=D:/SteamLibrary/steamapps/common/Ski Lines"`. The plugin is `modding/bin/Release/netstandard2.1/SkiLines.EditorRelief.dll`.

Editor Real Terrain is an unofficial community mod. See the [guide and geographic data credits](docs/guide.md#geographic-data).

### Publishing a new version

Run the project's `valider-editor-relief` checks on the exact release DLL, then pack and verify the Windows ZIP. Tag the corresponding source commit, upload the verified archive as `SkiLines-EditorRelief-Windows.zip` and mark that release **Latest**. Keeping the asset name the same preserves the download link shared with players.
