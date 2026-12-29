# Quiver integration

The [manifest](recomplauncher.json) describes the Apple silicon wrapper. The archive contains the app and the manifest at its root. Choose the `GameData` directory from your local Unity 6000.3.19f1 conversion of TransRoad USA 1.2.1.

- Prepare with `--import-only --import "{input:game}" --state "{data}"`.
- Start with `--play --state "{data}"`.
- The verified copy is in `{data}/GameData`. The receipt is `{data}/GameData/.pcnative-transroad-import`.
- The launcher stores preferences in `{data}/Launcher.plist`. The save directory is `{data}/users/wintomac/Documents/TransRoad/Savegames`.

The manifest passed the RecompLauncher schema check. Direct launcher tests covered import, reimport, rejection of an incompatible folder and startup using the imported profile. The Quiver application itself has yet to be tested.
