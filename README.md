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
  LibraryIndex.cs            collections, playlists, private space + PIN hash (scrambled library.idx)
  AppSettings.cs             PlayerPo.settings.json (volume, EQ, resume points by vault id)
UI/
  LibraryItem.cs             grid card model, thumbnail decoded from bytes
  VideoHost.cs               Win32 child window mpv renders into
  PlayerView.xaml(.cs)       player screen: control bar, settings panel, shortcuts
  VideoOverlay.cs            transparent window over the video: clicks, floating fullscreen controls
  InputDialog.cs             small dark text dialog (rename)
  ChoiceDialog.cs            pick or create a collection / playlist
  PinDialog.cs               private space PIN
  ThemeManager.cs            built-in + custom JSON themes, live switching
  ThemesDialog.cs            theme picker with previews
  ImageViewer.xaml(.cs)      image viewer: navigate, zoom, pan, rotate, slideshow
  MultiView.xaml(.cs)        several videos at once in tiled layouts
  LibraryPickerDialog.cs     pick items with tick boxes (private space, multi-view)
  SecretCode.cs / SecretCodeDialog.cs   key sequence that opens the private space
  Corners.cs                 corner radius clamped to half the height (clean pills)
  AnyTrueToVisibility.cs     shows card tick boxes on hover / selection / select mode
  DocumentView.xaml(.cs)     PDF viewer (virtualized pages, zoom) and text viewer
  PdfPageItem.cs             one PDF page: size, zoom, bitmap rendered only while on screen
Themes/Colors.xaml           default colour palette (replaced at runtime by the chosen theme)
Themes/Styles.xaml           control styles: chips, cards, sidebar, menus, sliders (DynamicResource colours)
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

## Library

- Sidebar: All items, Continue watching, Collections, Playlists (and the private space when unlocked).
- Sort by name, date added, size or type.
- Selecting several: tick the round box on a card (shows on hover), press Select to show every box, or
  Ctrl/Shift-click. A selection bar appears with Play together, Add to collection / playlist, Export,
  Delete, Select all and Done. Right-click works on the whole selection too.
- Importing while a collection or playlist is open adds the new files to it.
- Collections, playlists and the private space are stored scrambled in `Vault\library.idx`.

## Private space

Type the secret code on the library screen (default ↑ ↑ ↓ ↓ ← → ← → B A, keys within ~2 s of each
other, not inside the search box), then enter the PIN (set on first use). Nothing in the UI shows it
exists while locked. Inside: Secret code (record your own 4-16 key sequence, stored as a salted hash),
Change PIN, Lock. Right-click items → Move to private space. Locks with the Lock button, the code again,
or when the app closes. Three wrong PINs silence the prompt for a minute. The PIN (PBKDF2-SHA256) only gates Player Po's UI; files on disk use the
same scrambling as the rest of the vault, not real encryption.

## Themes

⋯ → Themes: Midnight, OLED Black, Ocean, Rose, Forest, Light, plus three from style references:
Miranda (broadsheet on parchment, serif, near-square corners), Flying Papers (riso violet + hi-vis
yellow, pill controls) and Hungry Tiger (turmeric gold on rust, pill controls). A theme sets colours,
UI and display fonts, and card / control corner radius. Custom themes: .json files in a `Themes` folder
next to PlayerPo.exe (⋯ → Themes → Open themes folder creates an example).

## Multi-view (several videos at once)

Tick 2-9 videos → Play together. Each video gets a tile with its own mpv instance. Layouts: Grid,
Side by side, Stacked, Focus (active big, others in a column). Click a tile's title bar (or 1-9, Tab)
to make it active: it has the sound and the seek bar / volume act on it. Pause all (P), Sync to active
(S), Hear all (H), cycle layouts (L), add a video (A / + Add video), close the active tile (Delete),
Space / arrows for the active tile, F fullscreen, Esc back.

## Image viewer

Left/Right next/previous, wheel zooms at the pointer, drag to pan, double-click fit/100%, 0 fit, 1 actual
size, R rotate, Space slideshow, F fullscreen. Animated GIFs, WebP and HEIC play through mpv.

## Phases

1. **Foundation (this)**: format, cipher, packer, reader stream, vault, dark library UI, import (dialog + drag and drop), in-RAM image viewer.
2. **Playback**: libmpv P/Invoke, embedded player view, `protienpo://` via `mpv_stream_cb_add_ro` on top of `ProtienpoPayloadStream`, player controls. Video/audio thumbnails via libmpv.
3. **Polish and ship**: documents (PDF, text), delete/rename in vault, keyboard shortcuts, virtualized grid, bundling `libmpv-2.dll` into the single-file publish, testing on a clean Windows VM.
