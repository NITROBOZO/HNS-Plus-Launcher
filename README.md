# HNS Plus Launcher

**HNS Plus is an unofficial fork of [CLF78’s HideNSeek](https://github.com/CLF78/HideNSeek).** CLF78 created the original Mario Kart Wii mod. HNS Plus is maintained independently.

[Download HNS Plus Launcher 1.3.0 for Windows x64](https://github.com/NITROBOZO/HNS-Plus-Launcher/releases/latest/download/HNS-Plus-Launcher-1.3.0.zip) · [Release manifest](https://github.com/NITROBOZO/HNS-Plus-Launcher/releases/latest/download/release.json) · [Source for 1.3.0](https://github.com/NITROBOZO/HNS-Plus-Launcher/tree/hns-1.3.0)

HNS Plus Launcher is an independent fork of [Wheel Wizard](https://github.com/TeamWheelWizard/WheelWizard) by Patchzy, WantToBeeMe and contributors. It manages Hide and Seek Plus for Dolphin and WiiCompiled, with launcher and game updates from GitHub Releases and multiplayer through BOZO WFC.

## Getting started

First boot enables My Stuff and Skin sharing even on existing saves. BOZO WFC participants can see your profile ID and selected custom race models. To opt out before connecting, choose Settings > Online > Skin sharing > Off and save.

The Dolphin mode plays HNS Plus on Pulsar, one pack for PAL, US, Japanese and Korean discs. WiiCompiled is optional and plays the same version, also for all four discs. HNS Plus 215 and older cannot join their rooms. My Stuff and Patches of an older version are copied on the first install, the old folder is left alone.

1. Extract the launcher ZIP and run `HNS-Plus-Launcher.exe`.
2. Select your own clean Mario Kart Wii disc image. Use ISO or WBFS for WiiCompiled.
3. Choose Dolphin or WiiCompiled in settings. For Dolphin, select your installed executable. For WiiCompiled, choose a short build path without spaces, such as `C:\HNSP`.
4. Install or update from Home, then press Play. The first WiiCompiled build runs locally and can take several minutes.

Compatible WiiCompiled updates are optional under Settings > WiiCompiled. See the [update policy](docs/WiiCompiled-updates.md).

## Customization

- **Patches** supports imported mods, enable switches and priority ordering. The arrow beside Browse opens the manual Patches and My Stuff folders.
- **Smaller Models**, a setting in the game, loads smaller copies of character models. The launcher makes smaller copies of character models that are over the sharing limit when you press Play. It never changes your own files. They go into `HnsLauncherPatches/small` and `mine`. `ModelShrinker.cs` drops unused textures, stores numbers compactly, and only then reduces textures and triangles.
- Manual Patches are shared. My Stuff is separate for each runtime. Restart the game through the launcher to apply changes.
- For WiiCompiled the launcher can link a compatible local Retro Rewind 4.2.6 trophy theme. Without it, HNS Plus uses fallback icons.
- Use the Miis page to manage your local Miis. Close the game before editing player data.

Game dumps, compiled game executables, NAND data, saves and server credentials are excluded from this repository.

## Development

[HNS Plus mod source and downloads](https://github.com/NITROBOZO/HNS-Plus) are maintained separately.

The default branch is `hns-plus`. It is based on [Wheel Wizard 2.6.17](https://github.com/TeamWheelWizard/WheelWizard/commit/2c8fdeaa8488b3a77c989a981c12f386cf0ee28d). The `main` branch tracks the original project separately. HNS-specific integration lives in [WheelWizard/HnsPlus](WheelWizard/HnsPlus). The Dolphin mode is in HnsPulsar.cs. Its download is the `Pulsar` entry of release.json, with `ModVersion` and `Mod`. With `Setup`, `SetupCore`, `ToolsTreeSha256` and `WiiCompiledVersion` in it WiiCompiled uses it too, else it stays with the 214 entries. Launchers before 1.3.0 ignore it and keep 214.

With `HNSPulsar` and `riivolution` beside the executable the launcher plays that pack and downloads none.

Use the .NET 10 SDK from the repository root.

```powershell
dotnet test WheelWizard.Test -c Release
dotnet publish WheelWizard/WheelWizard.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
Rename-Item publish/WheelWizard.exe HNS-Plus-Launcher.exe
```

The internal assembly name stays `WheelWizard` for Avalonia resource compatibility. Launcher releases and game builds have separate versions.

## License and credits

Distributed under [GNU GPL v3](LICENSE). See the [original Wheel Wizard README](UPSTREAM-README.md) for upstream documentation and credits. Please report HNS-specific issues to this fork.

## Release source and licensing audit

See the [source verification and licensing audit](docs/licensing/LICENSE-AUDIT.md). The [HNS Plus 208.1 release](https://github.com/NITROBOZO/HNS-Plus/releases/tag/hns-208.1) includes the matching supplemental source archive and binary hashes. The [tool source supplement](docs/licensing/TOOL-SOURCE-REMEDIATION.md) supplies the missing third-party sources and notices. Asset permissions remain separately recorded in the audit.
