# TransRoad USA for macOS and Windows

These launchers support **TransRoad USA 1.2.1**. The wrapper version is **1.0.0**. Both editions use the player's own game files. The macOS app uses a prepared local game folder. The Windows launcher also accepts the original Steam build 2512424.

## Downloads

| Platform | Wrapper | Checksum |
| --- | --- | --- |
| macOS 26.6 or later · Apple silicon · Metal 4 | [macOS ARM64 ZIP](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-macos-arm64.zip) | [SHA-256](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-macos-arm64.zip.sha256) |
| Windows 10 or 11 · x64 · Direct3D 11 | [Windows x64 ZIP](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-windows-x64.zip) | [SHA-256](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/download/v1.0.0/TransRoad-USA-1.0.0-windows-x64.zip.sha256) |

[Release notes](https://github.com/ProfDrLuigi/MacRecomp_Transroad_USA/releases/tag/v1.0.0) · [Build instructions](dev/README.md) · [Quiver integration](QUIVER.md)

## macOS

1. Extract the ZIP and open **TransRoad USA.app**.
2. Select your own prepared **TransRoad USA.app** or its `Contents/Resources/GameData` folder. The macOS import requires the prepared files from a local PCNative build.
3. Allow about 4.3 GB of free space for the first import. The launcher checks 371 game files against SHA-256 digests before activating the private copy.
4. Choose the display mode and game language. You can also enable the Metal HUD and the automatic dispatcher. Select **Play**.

The launcher keeps the import, `Launcher.plist` and game data in `~/Library/Application Support/PCNative/TransRoad USA/Current`. Select **Open saves** to reach the game's save folder. The app has an ad-hoc signature.

[![Mac launcher with the TransRoad cover, display settings and automatic dispatcher](screenshots/launcher-macos.png)](screenshots/launcher-macos.png)

## Windows

1. Extract the Windows ZIP and run **TransRoad USA.exe**. The launcher detects a supported game beside it or in the default Steam library. Use **Browse** for another location.
2. Select the folder containing `TransRoadUSA.exe` and `TransRoadUSA_Data`. The original Steam profile uses the language installed by Steam.
3. To choose the game language in the launcher and use the automatic dispatcher, select a prepared Windows game folder. [Preparation instructions](dev/README.md#prepare-a-private-windows-game-folder)
4. Set the display mode, choose the language for the prepared game and press **Play**. The launcher verifies the files and starts the Windows player. The prepared edition runs offline.

The game uses `Documents/TransRoad/Savegames`. Launcher preferences live in `%LOCALAPPDATA%/TransRoad USA Wrapper/Launcher.ini`.

[![Windows launcher with the TransRoad cover and window size selection](screenshots/launcher-windows.png)](screenshots/launcher-windows.png)

## Language

Both launchers support English, German, French, Spanish, Polish, Russian and Czech. The interface follows the operating system language and uses English for other locales.

In the prepared game, choose **System** under **Game language** to follow the host language or select one of the seven languages. The launcher remembers the choice. The game loads the selected text and fonts before the main menu opens. English and German have voice recordings. The other five languages use English audio.

On first use of the prepared game, both launchers download [work.zip](work.zip) directly from GitHub. This requires an internet connection. The launcher checks the archive's size and SHA-256 digest before extracting the seven language files into your profile. Later launches use the verified local files offline. If a language file is missing or damaged, the launcher downloads the archive again to repair it.

- **macOS** stores the packs under `~/Library/Application Support/PCNative/TransRoad USA/Current/users/wintomac/AppData/Local/TransRoad/Localization`.
- **Windows** stores them under `%LOCALAPPDATA%/TransRoad USA Wrapper/Localization`. When running directly from Steam, the launcher displays the installed language. Steam controls that setting.

## Fixes in the prepared game

These fixes apply to the prepared game on macOS and Windows. Selecting the Steam installation directly in the Windows launcher starts the original game with its own settings. [Windows preparation](dev/README.md#prepare-a-private-windows-game-folder)

### Trucks, trailers and loading

- **Trailer alignment.** Some trailer bodies turned sideways while their wheels and logos followed the road. Restoring the original bone weights and indices keeps the body aligned with the chassis at each level of detail. The repair covers 19 meshes, including loading cranes, doors and forklift arms. [Mesh repair](dev/port/converted_skinning.py)
- **Stops at loading bays.** At high simulation speeds a truck could overshoot the final waypoint. The game now aligns the cab with the final stretch of road and stops it at the bay before positioning the trailer. At New York airport this puts the truck back under the gantry.
- **Shared loading bays.** When a second truck was waiting, the first truck could leave with its cargo still hidden. The departing trailer's cargo now becomes visible again as the next truck enters. Only background cars that overlap the stopped truck are temporarily hidden.
- **Paint and shadows.** Cabs and trailers use both company colors and transparent logos. Separate ground shadows follow the cab and trailer through turns. The company preview adds chrome highlights, lit headlamps and a projected shadow under the parked rig. [Vehicle rendering](dev/port/ConvertedPresentation.cs)

### World and lighting

- **Coasts and terrain.** The game blends grass, sand, desert rock and granite using the original terrain masks. A 72-frame animation built from two foam textures follows the shoreline. Large boulders appear at the default detail setting with their granite surface textures. [Shoreline generation](dev/port/coast.py)
- **Cities and roads.** Brickwork has warmer red tones. Nearby buildings and trees cast projected shadows on the ground. Road markings retain their transparency, and raised road surfaces reduce flicker where asphalt meets terrain. [Facade colors](dev/port/facades.py)
- **Airports and aircraft.** A moving pulse runs along both rows of runway lights. Aircraft animations run again and crop dusters emit spray from both nozzles.
- **Animation and materials.** Preparation checks the controller assignments and shader references across 82 scene and resource files. It repairs animation layers on 73 controllers and adapts 30 shaders. Ground shadows and preview reflections are approximations. The legacy bloom, ambient occlusion, tone mapping and cloud shadow filters are bypassed. [Controller and material checks](dev/port/align_converted.py) · [Shader replacements](dev/port/converted_shaders.py)

### Starting a game, menus and saves

- **New game.** Choose **New Game** to open the campaign, quest and sandbox selector. The campaign introduction displays its dialogue and Continue button over the game scene. The progress bar stays visible while traffic routes load.
- **Headquarters and ranks.** Construction finishes with the building upright on its plot, aligned with the access road. The rank screen shows the new rank, rewards and confirmation button. Loading a save restores the finished office without triggering construction rewards again.
- **Interface.** Menu signs stay out of the way while options are open. The truck window closes correctly, locked driver licenses are easier to read, and the staff list rebuilds missing rows if a truck event interrupts it. On macOS, the graphics menu offers the display sizes reported by the launcher.
- **Saving and quitting.** The game now saves sprite data with the correct field types and finishes pending writes before quitting. Windows preparation also checks that a temporary save file exists before deleting it. [Game patches](dev/port/ConvertedFleet.cs) · [Windows save fix](dev/WindowsFix.cs)

### Large fleets

Truck movement reuses curve calculations between waypoints and avoids repeated collision checks on clear roads. The dashboard clock redraws only when the displayed minute changes.

On the first visit to a city, the game refreshes offers for local clients. The daily refresh still covers the full network. Grouping offers by origin speeds up contract generation. During weekly billing the game calculates the value of the fleet and depots once per player for each batch of charges. Each charge still updates the balance and finance history.

With at least eight trucks on active jobs at high simulation speed, the game keeps city discoveries, profit reports, driver applications and fuel price changes in the news ticker. When the ticker is closed, these notices update the unread count without opening pop-ups. [Simulation and interface fixes](dev/port/GameplayFixes.cs)

## Optional automatic dispatcher

Enable **Automatic dispatcher** in either launcher. It is off by default. After a delivery, the dispatcher looks for a return contract between the same two cities. It only considers schedules with one contract, remaining outbound loads and no active edits.

It checks drivers, trailers, permits and client access, then picks the eligible offer with the highest positive estimated margin after fuel, wages and running costs. Both deadlines must allow for loading, local transfers and a 10% time reserve.

A truck taking three loads from San Francisco to Los Angeles can fill both return trips with a matching two-load contract. If no offer qualifies, the truck follows its existing schedule. Turning the option off stops new bookings. Accepted contracts stay on the schedule. [Dispatcher logic](dev/port/ConvertedDispatcher.cs)

## Screenshots

[![Car carrier leaving Seattle](screenshots/seattle.jpg)](screenshots/seattle.jpg)

| New York airport | Flatbed carrying steel coils | Livestock trailer |
| --- | --- | --- |
| [![Refrigerated trailer at the airport](screenshots/airport.jpg)](screenshots/airport.jpg) | [![Loaded flatbed](screenshots/flatbed.jpg)](screenshots/flatbed.jpg) | [![Truck carrying cattle](screenshots/livestock.jpg)](screenshots/livestock.jpg) |

## Credits

This independent project uses PCNative, wintomac and the libraries listed in the Mac app's `Contents/Resources/Licenses`. TransRoad USA and its artwork belong to their respective rights holders. The [MIT license](LICENSE) covers the project code. The release archives contain the launchers and their support files. The language packs are downloaded separately from GitHub. The game installation and saves stay with the player.
