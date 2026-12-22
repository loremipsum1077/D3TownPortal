# Third-party notices

The source code in this repository is under the [MIT license](LICENSE). A released `D3TownPortal.exe` is a single self-contained file that also carries the components below. Each stays under its own license.

| Component | License | Source |
| --- | --- | --- |
| D3Sanctuary server (`d3sanctuary.exe`, embedded and installed as a separate program) | [GPL-3.0-or-later](https://github.com/loremipsum1077/D3Sanctuary/blob/main/LICENSE) | [D3Sanctuary](https://github.com/loremipsum1077/D3Sanctuary). The release notes name the commit it was built from. |
| D3Sanctuary source and guarded launcher (`d3-local-launch.exe`, `loopback_guard.dll`, embedded and unpacked as separate programs) | GPL-3.0-or-later | The same D3Sanctuary commit. |
| Avalonia (`Avalonia.Desktop`, `Avalonia.Themes.Fluent`) and its dependencies | MIT | [AvaloniaUI/Avalonia](https://github.com/AvaloniaUI/Avalonia) |
| SkiaSharp and HarfBuzzSharp, used by Avalonia | MIT | [mono/SkiaSharp](https://github.com/mono/SkiaSharp) |
| Figtree typeface | [SIL Open Font License 1.1](src/Assets/Fonts/OFL.txt) | [erikdkennedy/figtree](https://github.com/erikdkennedy/figtree) |
| .NET runtime | MIT | [dotnet/runtime](https://github.com/dotnet/runtime) |

The D3Sanctuary server is embedded as its own executable and runs as a separate process. TownPortal talks to it only through its command line and output. Anyone who passes on a released `D3TownPortal.exe` passes on that server too, and must offer its source under GPL-3.0-or-later, for example by linking the D3Sanctuary commit it was built from.

TownPortal downloads Python, protoc and the build script's SIMDe and SQLite from their own publishers when a player builds the game server. They are not part of the released file.

No Diablo III files, data, assets or keys are included.
