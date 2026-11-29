# Changelog

## 1.16.5

- Restore the **Band spacing** slider in the terrain preview, including 5 m spacing.
- Recalculate and display the minimum and maximum altitudes as spacing changes. **Auto** restores the measured range.
- Save the resulting altitudes and band count in the native Workshop format so players can open the map in the base game.

## 1.16.4

- Document and package installation for the native Mac game using BepInEx 5.4.23.6 for macOS.
- Detect the default Mac Steam library and the app bundle's managed assembly directory when building from source. Preserve Windows paths and explicit directory overrides.
- Add separate Windows and macOS ZIPs with English and French installation notices, stable download links, versioned copies, and SHA-256 checksums.
- Keep one shared plugin DLL for both platforms; the import behavior is unchanged.

Validated on Intel macOS 15.7.7 with Unity 6000.5.9f1. The import workflow was exercised with an Avoriaz map, generated snow, mapped forests, 20 scheduled POIs and 73 scenery objects, including local saving, Test mode and reopening the editor. Apple Silicon has not been validated. Workshop publication and a complete multi-day playthrough were not tested.

The 1.16.4 DLL extracted from the macOS ZIP was retested through Steam, the native editor and the importer. Its assembly references match 1.16.3. A fresh Windows runtime test was not performed for this release.

## 1.16.3

First public Windows release of Editor Real Terrain, with the four-screen import guide.
