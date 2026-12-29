# TransRoad USA for macOS and Windows

These launchers support **TransRoad USA 1.2.1**. The wrapper version is **1.0.0**. Both editions use the player's own game files. The macOS build requires a prepared Unity 6 conversion. Windows also accepts the original Steam installation.

## Downloads

| Platform | Wrapper | Checksum |
| --- | --- | --- |
| macOS 26.6 or later · Apple silicon · Metal 4 | [macOS ARM64 ZIP](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-macos-arm64.zip) | [SHA-256](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-macos-arm64.zip.sha256) |
| Windows 10 or 11 · x64 · Direct3D 11 | [Windows x64 ZIP](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-windows-x64.zip) | [SHA-256](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-windows-x64.zip.sha256) |

[Release notes](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/tag/v1.0.0) · [Build instructions](dev/README.md) · [Quiver integration](QUIVER.md)

## macOS

1. Extract the ZIP and open **TransRoad USA - Unity 6.app**.
2. Select your own prepared **TransRoad USA - Unity 6.app** or its `Contents/Resources/GameData` folder. This release expects the converted Unity 6000.3.19f1 data. A standard Steam installation alone cannot supply that input.
3. Allow about 4.3 GB of free space for the first import. The launcher checks 373 files against SHA-256 digests before activating the private copy.
4. Choose a window size or fullscreen, optionally enable the Metal HUD and the automatic dispatcher, then select **Play**.

The launcher keeps the import, `Launcher.plist` and game data in `~/Library/Application Support/PCNative/TransRoad USA - Unity 6`. Open **Saves** to reach the game's save folder. The app has an ad-hoc signature.

[![Mac launcher with the TransRoad cover, display settings and automatic dispatcher](screenshots/launcher-macos.png)](screenshots/launcher-macos.png)

## Windows

1. Extract the Windows ZIP and run **TransRoad USA.exe**. The launcher detects a supported game beside it or in the default Steam library. Use **Browse** for another location.
2. Select the folder containing `TransRoadUSA.exe` and `TransRoadUSA_Data`. The Steam profile supports the German Windows build 2512424. Keep Steam running for the Steam edition.
3. For the Unity 6 features, use a prepared Windows folder from your own local conversion. [Preparation instructions](dev/README.md#prepare-a-private-windows-unity-6-folder)
4. Set the display mode and press **Play**. The launcher verifies the files and starts the Windows player. The automatic dispatcher is available with the converted Unity 6 data.

The game uses `Documents/TransRoad/Savegames`. Launcher preferences live in `%LOCALAPPDATA%/TransRoad USA Wrapper/Launcher.ini`.

[![Windows launcher with the TransRoad cover and window size selection](screenshots/launcher-windows.png)](screenshots/launcher-windows.png)

## Unity 6 features

- The optional dispatcher considers profitable return loads for eligible single-contract schedules.
- Trucks and trailers use both company paint colors. The loading-zone logic restores cargo visibility when a second truck is waiting and aligns each vehicle with the approach road.
- The converted models retain their original skinning data for articulated trailer parts. Vehicle shadows are approximations. Lighting, cargo colors and the transparency of loading cranes still differ from the Windows Steam game.

## Screenshots

| macOS · Unity 6 | Windows x64 · Unity 6 under CrossOver |
| --- | --- |
| [![Mac main menu at 1400 × 900](screenshots/menu-macos.jpg)](screenshots/menu-macos.jpg) | [![Windows main menu at 1400 × 900](screenshots/menu-windows.jpg)](screenshots/menu-windows.jpg) |

| Car carrier leaving Seattle | Refrigerated trailer at New York airport |
| --- | --- |
| [![Six cars on a two-level carrier](screenshots/seattle.jpg)](screenshots/seattle.jpg) | [![Refrigerated trailer aligned under the crane](screenshots/airport.jpg)](screenshots/airport.jpg) |

[Flatbed with steel coils](screenshots/flatbed.jpg) · [Livestock trailer](screenshots/livestock.jpg)

## Verification

The macOS wrapper reached the main menu on an M4 Max running macOS 27.3. The Windows wrapper was built and run in the CrossOver IDE bottle. It verified the Steam folder and reached the menu with the prepared Unity 6 folder. Both menu tests used 1400 × 900, muted audio and the Metal HUD. Native Windows hardware and a Steam playthrough through the new launcher remain untested.

The fleet screenshots come from the earlier local Unity 6 road tests described in the [PCNative port notes](https://github.com/ProfDrLuigi/PCNative/blob/dd135e5/ports/transroad-usa/README.md).

## Credits

This independent project uses PCNative, wintomac and the libraries listed in the Mac app's `Contents/Resources/Licenses`. TransRoad USA and its artwork belong to their respective rights holders. The [MIT license](LICENSE) covers the project code. The release archives contain the launchers and their support files. Game data, Steam files and personal saves stay with the player.
