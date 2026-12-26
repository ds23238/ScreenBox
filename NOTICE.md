# THIRD-PARTY SOFTWARE NOTICES AND INFORMATION

This repository is a cross-platform (Linux & Windows) port of **Screenbox**.
Unless otherwise noted, the source code in this repository is licensed under the
**GNU General Public License v3.0** (see [`LICENSE`](LICENSE)).

## Upstream Reference Project

### Screenbox
- **Source**: <https://github.com/huynhsontung/Screenbox>
- **Copyright**: Copyright (c) 2023–2026 Tung Huynh and Contributors
- **License**: GNU General Public License v3.0 (`GPL-3.0`)
- **`Screenbox.UI` components**: MIT License (`Screenbox.UI/LICENSE.txt` in upstream)
- **Screenbox Symbol Fonts** (`ScreenboxFluentIcons.ttf`, `ScreenboxMDL2Assets.ttf`, `.ufo` sources): SIL Open Font License, Version 1.1 (`OFL.txt`)

## Planned Cross-Platform Open-Source Dependencies

| Library | License | Purpose |
|---|---|---|
| [Avalonia UI](https://github.com/AvaloniaUI/Avalonia) (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`, `Avalonia.Headless`) | MIT | Cross-platform desktop UI framework |
| [FluentAvaloniaUI](https://github.com/amwx/FluentAvalonia) | MIT | WinUI-inspired Fluent Design controls & themes for Avalonia |
| [LibVLCSharp](https://github.com/videolan/libvlcsharp) & LibVLC (`libvlc5` / `VideoLAN.LibVLC.Windows`) | LGPL-2.1-or-later | Media playback engine & codec support |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) & `CommunityToolkit.Diagnostics` | MIT | MVVM infrastructure, messaging, source generators |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) | MIT | SQLite library cache, recent history, progress & playlists |
| [Microsoft.Extensions.DependencyInjection](https://github.com/dotnet/runtime) & `Microsoft.Extensions.Logging` | MIT | Dependency injection & structured logging |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | MIT | Playlist collage generation & image processing |
| [ATL.NET (`z440.atl.core`)](https://github.com/Zeugma440/atldotnet) | MIT | Audio tag & embedded artwork extraction (GPL-3.0-compatible replacement for `LGPL-2.1-only` TagLibSharp) |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus.Protocol) | MIT | Linux D-Bus integration (MPRIS2, ScreenSaver inhibition, FileManager1) |
| [TUnit](https://github.com/thomhurst/TUnit) | MIT | Unit testing framework |

> Note: Full license texts for vendored third-party assets and finalized NuGet dependencies will be maintained here as packages are added.
