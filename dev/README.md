# Development and packaging

The target is TransRoad USA 1.2.1, Steam app 494670, build 2512424. The converted player uses Unity 6000.3.19f1. Wrapper version 1.0.0 targets ARM64 on macOS 26.6 and x64 on Windows.

[inputs.json](inputs.json) pins both supported profiles and the supplied cover. The [port](port/) directory mirrors the Unity 6 changes from [PCNative dd135e5](https://github.com/ProfDrLuigi/PCNative/tree/dd135e5/ports/transroad-usa). The host build and conversion require the matching PCNative checkout and private build inputs. The wrapper build starts from a locally prepared, signed Unity 6 app. A raw Steam install alone cannot produce that app with these scripts.

## macOS wrapper

Use Python 3.11 or later with Pillow, Xcode command line tools and the local Unity 6 app. Set `SOURCE` to that app and `OUT` to a new directory outside the repository. Run from the repository root.

```sh
python3 -B dev/build_mac.py "$SOURCE" "$OUT/macOS"
APP="$OUT/macOS/TransRoad USA - Unity 6.app"
codesign --verify --deep --strict "$APP"
LAUNCHER="$APP/Contents/MacOS/TransRoadLauncher"
"$LAUNCHER" --import-only --import "$SOURCE" --state "$OUT/TestProfile"
MTL_HUD_ENABLED=1 "$LAUNCHER" --play --windowed --mute --hud --state "$OUT/TestProfile"
```

The launcher also accepts the direct `GameData` folder. It hashes staged copies, checks the import receipt and swaps the profile data only after every file passes. `--import-only` without `--import` checks the current copy. Exit code 2 reports a failed check or an occupied profile. A private full build with the same cover is available through `--full`. Keep full builds local.

## Windows x64

The native Win32 launcher uses GDI+ and BCrypt. Build with MinGW-w64 and Python with Pillow. The IDE test used w64devkit GCC 16.2.0 under CrossOver.

```sh
python3 -B dev/build_windows.py "$OUT/Windows"
```

On Windows with w64devkit on PATH, use `python dev/build_windows.py --prefix "" build`. The launcher can run from a separate directory or next to its verified game. `--game` overrides detection. `--verify` returns 0 for accepted data and 2 for an invalid folder. The interactive launcher reads the display and dispatcher settings from its INI file.

## Prepare a private Windows Unity 6 folder

This step is for a converted game. The Windows Steam profile works directly from the installed game directory. Use Python 3.11 or newer, a .NET SDK 8 or later and the pinned external Mono.Cecil library. The PCNative dependency tree supplies this library via ilspycmd 9.1.0.7988.

```sh
CECIL="$PCNATIVE_DEPS_ROOT/tools/ilspy/.store/ilspycmd/9.1.0.7988/ilspycmd/9.1.0.7988/tools/net8.0/any/Mono.Cecil.dll"
python3 -B dev/prepare_windows.py "$SOURCE" "$OUT/WindowsGame" --cecil "$CECIL"
```

The script verifies the local files, excludes the three Mac renderer DLLs and patches the local ES2 save utility. Fast saves use memory and may leave no temporary file. The patch checks for a temporary file before deleting it. It keeps low-memory cleanup intact. Use a new destination. The source can also be the prepared GameData folder. Select the resulting folder in the Windows launcher.

## Release files

```sh
python3 -B dev/distribute.py "$APP" "$OUT/Windows/TransRoad USA.exe" "$OUT/Release"
```

The distribution script verifies the Mac signature, rejects bundled GameData, tests the ZIP contents and writes SHA-256 sidecars. Keep the converted game, original installation, saved games, diagnostic logs and compiled intermediates outside the repository.
