# TransRoad USA for macOS and Windows

These launchers support **TransRoad USA 1.2.1**. The wrapper version is **1.0.0**. Both editions use the player's own game files. The macOS app uses a prepared local game folder. The Windows launcher also supports the installed German Steam build.

## Downloads

| Platform | Wrapper | Checksum |
| --- | --- | --- |
| macOS 26.6 or later · Apple silicon · Metal 4 | [macOS ARM64 ZIP](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-macos-arm64.zip) | [SHA-256](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-macos-arm64.zip.sha256) |
| Windows 10 or 11 · x64 · Direct3D 11 | [Windows x64 ZIP](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-windows-x64.zip) | [SHA-256](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-windows-x64.zip.sha256) |

[Release notes](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/tag/v1.0.0) · [Build instructions](dev/README.md) · [Quiver integration](QUIVER.md)

## macOS

1. Extract the ZIP and open **TransRoad USA.app**.
2. Select your own prepared **TransRoad USA.app** or its `Contents/Resources/GameData` folder. The macOS import requires the prepared files from a local PCNative build.
3. Allow about 4.3 GB of free space for the first import. The launcher checks 373 files against SHA-256 digests before activating the private copy.
4. Choose a window size or fullscreen, optionally enable the Metal HUD and the automatic dispatcher, then select **Play**.

The launcher keeps the import, `Launcher.plist` and game data in `~/Library/Application Support/PCNative/TransRoad USA/Current`. Select **Open saves** to reach the game's save folder. The app has an ad-hoc signature.

[![Mac launcher with the TransRoad cover, display settings and automatic dispatcher](screenshots/launcher-macos.png)](screenshots/launcher-macos.png)

## Windows

1. Extract the Windows ZIP and run **TransRoad USA.exe**. The launcher detects a supported game beside it or in the default Steam library. Use **Browse** for another location.
2. Select the folder containing `TransRoadUSA.exe` and `TransRoadUSA_Data`. The Steam profile supports the German Windows build 2512424.
3. To use the automatic dispatcher, select a prepared Windows game folder. [Preparation instructions](dev/README.md#prepare-a-private-windows-game-folder)
4. Set the display mode and press **Play**. The launcher verifies the files and starts the Windows player. The prepared edition runs offline.

The game uses `Documents/TransRoad/Savegames`. Launcher preferences live in `%LOCALAPPDATA%/TransRoad USA Wrapper/Launcher.ini`.

[![Windows launcher with the TransRoad cover and window size selection](screenshots/launcher-windows.png)](screenshots/launcher-windows.png)

## Language

The launcher follows the operating system's interface language. It uses German on German systems and English as the fallback. **Game language** lists the installed language files. Choose **System** for automatic selection or select a language explicitly. The launcher remembers the choice.

For the prepared game, automatic selection tries the system language, then English when installed, then an available language. The supplied German Steam build includes German game text. A different game language requires the corresponding local language file.

## Features

- The optional dispatcher considers profitable return loads for eligible single-contract schedules.
- Trucks and trailers use both company paint colors. The loading-zone logic restores cargo visibility when a second truck is waiting and aligns each vehicle with the approach road.
- Articulated trailer parts follow the vehicle through turns. Cab and trailer shadows are approximated separately.

## Screenshots

[![Car carrier leaving Seattle](screenshots/seattle.jpg)](screenshots/seattle.jpg)

| New York airport | Flatbed carrying steel coils | Livestock trailer |
| --- | --- | --- |
| [![Refrigerated trailer at the airport](screenshots/airport.jpg)](screenshots/airport.jpg) | [![Loaded flatbed](screenshots/flatbed.jpg)](screenshots/flatbed.jpg) | [![Truck carrying cattle](screenshots/livestock.jpg)](screenshots/livestock.jpg) |

## Credits

This independent project uses PCNative, wintomac and the libraries listed in the Mac app's `Contents/Resources/Licenses`. TransRoad USA and its artwork belong to their respective rights holders. The [MIT license](LICENSE) covers the project code. The archives contain the launchers and their support files. Game data and saved games stay with the player.
