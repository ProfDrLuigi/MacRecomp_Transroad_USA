# Development and packaging

The target is TransRoad USA 1.2.1, Steam app 494670, build 2512424. Wrapper version 1.0.0 targets ARM64 on macOS 26.6 and x64 on Windows.

[inputs.json](inputs.json) pins both supported profiles and the supplied cover. The [port](port/) directory contains the source for the local game conversion. The host build and conversion require the matching PCNative checkout and private build inputs. The wrapper build starts from a locally prepared, signed TransRoad USA app. Use a matching build with the startup and language path hooks in [ConvertedFleet.cs](port/ConvertedFleet.cs). A raw Steam install alone cannot produce that app with these scripts.

## macOS wrapper

Use Python 3.11 or later with Pillow, Xcode command line tools and the local TransRoad USA app. Set `SOURCE` to that app and `OUT` to a new directory outside the repository. Run from the repository root.

```sh
python3 -B dev/build_mac.py "$SOURCE" "$OUT/macOS"
APP="$OUT/macOS/TransRoad USA.app"
codesign --verify --deep --strict "$APP"
LAUNCHER="$APP/Contents/MacOS/TransRoadLauncher"
"$LAUNCHER" --import-only --import "$SOURCE" --state "$OUT/TestProfile"
MTL_HUD_ENABLED=1 "$LAUNCHER" --play --windowed --mute --hud --state "$OUT/TestProfile"
```

The launcher also accepts the direct `GameData` folder. It hashes staged copies, checks the import receipt and swaps the profile data only after every file passes. `--import-only` without `--import` checks the current copy. Exit code 2 reports a failed check or an occupied profile. A private full build with the same cover is available through `--full`. Keep full builds local.

## Windows x64

The native Win32 launcher uses GDI+, BCrypt and WinHTTP. Build with MinGW-w64 and Python with Pillow. The Windows build uses w64devkit GCC 16.2.0.

```sh
python3 -B dev/build_windows.py "$OUT/Windows"
```

On Windows with w64devkit on PATH, use `python dev/build_windows.py --prefix "" build`. The launcher can run from a separate directory or next to its verified game. `--game` overrides detection. `--verify` returns 0 for accepted data and 2 for an invalid folder. The interactive launcher reads the display, game language and dispatcher settings from its INI file.

## Prepare a private Windows game folder

Use these steps to prepare the offline edition with the automatic dispatcher. The Windows Steam profile works directly from the installed game directory. Use Python 3.11 or newer, a .NET SDK 8 or later and the pinned external Mono.Cecil library. The PCNative dependency tree supplies this library via ilspycmd 9.1.0.7988.

```sh
CECIL="$PCNATIVE_DEPS_ROOT/tools/ilspy/.store/ilspycmd/9.1.0.7988/ilspycmd/9.1.0.7988/tools/net8.0/any/Mono.Cecil.dll"
python3 -B dev/prepare_windows.py "$SOURCE" "$OUT/WindowsGame" --cecil "$CECIL"
```

The script verifies the local files, excludes the three Mac renderer DLLs and patches the local ES2 save utility. Fast saves use memory and may leave no temporary file. The patch checks for a temporary file before deleting it. It keeps low-memory cleanup intact. Use a new destination. The source can also be the prepared GameData folder. Select the resulting folder in the Windows launcher.

## Language selection

[work.zip](../work.zip) contains the seven original `.loca` files in `Localization/`. The build verifies each entry against [inputs.json](inputs.json) and generates a table of byte offsets for the stored ZIP entries. [pack.py](pack.py) checks that the bytes at each offset match the extracted bundle. The builds include the pinned GitHub path, the archive size and SHA-256 digest, and the entry table. The launchers fetch the archive over HTTPS using NSURLSession on macOS and WinHTTP on Windows.

The launchers use [languages.inc](languages.inc) for the game IDs and OS locales. [launcher_text.inc](port/launcher_text.inc) provides the UI strings in the same order. The first import or launch downloads the archive, verifies its size and digest, then installs the seven bundles in the profile. A receipt records the verified archive digest. Later launches check each local file and only download the archive again when a file needs repair or the archive digest changes.

The launcher passes `TRANSROAD_LANGUAGE` and `TRANSROAD_LOCALIZATION_DIR` to the prepared game. The startup hook selects the bundle before the first localization load. The same directory serves later in-game language changes. The Windows launcher accepts `--play --language french` for a single launch with the prepared game. The standalone Steam player uses its installed language.

## Release files

```sh
python3 -B dev/distribute.py "$APP" "$OUT/Windows/TransRoad USA.exe" "$OUT/Release"
```

The distribution script verifies the Mac signature, checks for embedded game and language files, tests the ZIP contents and writes SHA-256 sidecars. Keep the converted game, original installation, saved games, diagnostic logs and compiled intermediates outside the repository.
