# Player Po

Standalone, portable Windows media player and private file viewer for `.protienpo` files. C# (.NET 8) + WPF, with libmpv for playback (Phase 2).

## Build and run

Needs the .NET 8 SDK on your dev machine only (users need nothing installed).

```
dotnet run
```

Portable build (needs `native\libmpv-2.dll`):

```
powershell -ExecutionPolicy Bypass -File publish.ps1
```

Output: `publish\PlayerPo-portable.zip` containing `PlayerPo.exe` (self-contained .NET 8, no install needed)
and `libmpv-2.dll`. Unzip anywhere and run. It creates a `Vault` folder and `PlayerPo.settings.json` next to itself.

## libmpv

Download a 64-bit libmpv build (e.g. `mpv-dev-x86_64-*.7z` from sourceforge.net/projects/mpv-player-windows/files/libmpv/)
and put `libmpv-2.dll` in `native\`. The build copies it next to `PlayerPo.exe`.
It is git-ignored because it is larger than GitHub's 100 MB file limit.

## Layout

```
Core/
  ProtienpoFormat.cs         file type flags, layout, supported extensions
  SeekableCipher.cs          position-addressable XOR keystream (SplitMix64)
  ProtienpoWriter.cs         packs a normal file into a random-named .protienpo
  ProtienpoFile.cs           parses the header (title + thumbnail in RAM)
  ProtienpoPayloadStream.cs  seekable read-only Stream over the un-scrambled payload
  Thumbnailer.cs             in-memory JPEG thumbnails at import
  Vault.cs                   the Vault folder: load all, import
  Mpv/MpvNative.cs           libmpv P/Invoke declarations
  Mpv/MpvPlayer.cs           one mpv instance: options, commands, event thread, state
  Mpv/ProtienpoProtocol.cs   protienpo:// stream callbacks (read/seek/size/close in RAM)
  Pdf/PdfThumbnailer.cs      first-page thumbnail via Windows.Data.Pdf (in memory)
  Mpv/MpvThumbnailer.cs      hidden mpv, software render API, one frame to JPEG in memory
  AppSettings.cs             PlayerPo.settings.json (volume, EQ, resume points by vault id)
UI/
  LibraryItem.cs             grid card model, thumbnail decoded from bytes
  VideoHost.cs               Win32 child window mpv renders into
  PlayerView.xaml(.cs)       player screen: control bar, settings panel, shortcuts
  VideoOverlay.cs            transparent window over the video: clicks, floating fullscreen controls
  InputDialog.cs             small dark text dialog (rename)
  DocumentView.xaml(.cs)     PDF viewer (virtualized pages, zoom) and text viewer
  PdfPageItem.cs             one PDF page: size, zoom, bitmap rendered only while on screen
Themes/Dark.xaml             dark theme, chips, cards, slim scrollbars
MainWindow.xaml(.cs)         library grid, filters, search, import, drag and drop, image viewer
```

## .protienpo format (little-endian)

| Bytes | Field |
|---|---|
| 8 | Magic `PROTIENP` |
| 1 | Type: `01` video, `02` image, `03` audio, `04` document |
| 8 | Seed (uint64) |
| 2 | Title length (uint16) |
| n | Scrambled UTF-8 title (original file name incl. extension) |
| 4 | Thumbnail length (uint32, 0 = none) |
| n | Scrambled JPEG thumbnail |
| rest | Scrambled media payload |

Title, thumbnail and payload each use their own key derived from the seed.
Keystream byte at position `p` = byte `p % 8` of `SplitMix64(key ^ (p / 8) * C)`, so any range decodes on its own.
This hides files from casual browsing; it is not strong encryption.

## Player shortcuts

| Key | Action |
|---|---|
| Space | Play / pause |
| Left / Right | Seek 5 s |
| Up / Down, mouse wheel | Volume (up to 200%) |
| 0 to 9 | Jump to 0% to 90% |
| [ / ] / = | Slower / faster / normal speed |
| , / . | Previous / next frame |
| N / P | Next / previous item |
| V / B | Cycle subtitle / audio track |
| G / H | Subtitle delay -/+ 50 ms |
| J / K | Audio delay -/+ 50 ms |
| L | Loop file |
| M | Mute |
| F | Fullscreen |
| I | Media info |
| Esc | Close panel, leave fullscreen, back to library |
| Click video | Play / pause |
| Double-click video | Fullscreen |
| Right-click video | Settings panel |

Settings panel (gear button): speed, chapters, loop and A-B repeat, frame stepping, autoplay next,
resume position, always on top, snapshot; audio track, volume boost, audio delay, channels,
10-band equalizer with VLC presets and preamp, loudness normalization; subtitle track, load .srt/.ass, delay, size, position;
aspect ratio, fit/fill/stretch, zoom, rotate, brightness/contrast/saturation/gamma/hue, deinterlace;
media info. Settings live in `PlayerPo.settings.json` next to the exe (resume points are keyed by
vault id, never by title).

## Documents

PDFs open in-app with Windows' built-in PDF engine (Windows.Data.Pdf), reading straight from RAM:
scroll, Ctrl+wheel or +/- to zoom, 0 to fit width. Text files (.txt .md .csv .json .log) open as text.
Word, Excel and PowerPoint files offer "Export original", since Windows has no offline viewer for them.

## Phases

1. **Foundation (this)**: format, cipher, packer, reader stream, vault, dark library UI, import (dialog + drag and drop), in-RAM image viewer.
2. **Playback**: libmpv P/Invoke, embedded player view, `protienpo://` via `mpv_stream_cb_add_ro` on top of `ProtienpoPayloadStream`, player controls. Video/audio thumbnails via libmpv.
3. **Polish and ship**: documents (PDF, text), delete/rename in vault, keyboard shortcuts, virtualized grid, bundling `libmpv-2.dll` into the single-file publish, testing on a clean Windows VM.
