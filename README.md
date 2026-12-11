# Player Po

A portable, private media player and file viewer for Windows. Player Po stores your videos, music, pictures and documents in its own scrambled `.protienpo` format, so they don't show up as previews, thumbnails or file names in Windows Explorer, and plays them straight from that format without ever writing a decrypted copy to disk.

It runs from a single folder with nothing to install: no .NET runtime, no VLC, no codecs.

> **Status:** working, under active development. Version 0.6.

---

## Contents

1. [Highlights](#highlights)
2. [Getting started (users)](#getting-started-users)
3. [Building from source (developers)](#building-from-source-developers)
4. [Using Player Po](#using-player-po)
   - [Library](#library)
   - [Video and audio player](#video-and-audio-player)
   - [Watching several videos at once](#watching-several-videos-at-once)
   - [Image viewer](#image-viewer)
   - [Documents](#documents)
   - [Private space](#private-space)
   - [Themes](#themes)
5. [Keyboard shortcuts](#keyboard-shortcuts)
6. [Where your data lives](#where-your-data-lives)
7. [Privacy and security model](#privacy-and-security-model)
8. [The `.protienpo` file format](#the-protienpo-file-format)
9. [How it works](#how-it-works)
10. [Project structure](#project-structure)
11. [Custom themes](#custom-themes)
12. [Troubleshooting](#troubleshooting)
13. [Roadmap](#roadmap)
14. [Licensing notes](#licensing-notes)

---

## Highlights

- **Private by format.** Imported files get random names like `7f3a9c2e1b04.protienpo`. Their title, thumbnail and contents are scrambled, so Explorer shows nothing useful.
- **Instant playback and seeking.** Nothing is unpacked to disk. Every read un-scrambles just the requested bytes in RAM, so jumping to the middle of a 4 GB movie is immediate.
- **A real player.** It's built on libmpv (the engine behind mpv), so it plays almost every format, with a VLC-style set of features: audio and subtitle tracks, delays, a 10-band equalizer, volume boost to 200%, speed, A-B repeat, frame stepping, aspect ratio, zoom, picture adjustments and more.
- **Watch up to 9 videos at once** in grid, side-by-side, stacked or focus layouts.
- **Images, PDFs and text files** open in built-in viewers.
- **Library tools:** collections, playlists, Continue watching, sorting, search, tick-box multi-select, and bulk export or delete.
- **A hidden private space** behind a secret key sequence and a PIN, with no visible trace in the app while it's locked, plus a **panic key** that hides everything in one press.
- **9 themes,** including three based on editorial and poster style guides, plus your own themes in JSON.
- **Fast at any size:** only the cards on screen are built, and thumbnails are decoded only when shown, so libraries of tens of thousands of items open and scroll instantly.
- **Previews everywhere:** resting the pointer on a video card plays a strip of frames from it; hovering over the seek bar shows the frame at that point.
- **One-file vault backup** and a merge-only restore.
- **Portable:** one folder with `PlayerPo.exe` and `libmpv-2.dll`. Copy it anywhere and your vault comes with it.

---

## Getting started (users)

### Requirements

- Windows 10 (version 1809 or later) or Windows 11, 64-bit
- Nothing else. The .NET runtime is built into the exe.

### Run it

1. Unzip `PlayerPo-portable.zip` anywhere: a folder, a USB stick, an external drive.
2. Run `PlayerPo.exe`.
3. Click **Import files**, or drag files and folders onto the window.

The first run creates a `Vault` folder and a `PlayerPo.settings.json` file next to the exe. Keep them together with the exe when you move or back up the app.

> **Importing doesn't touch your originals.** Player Po makes a scrambled copy. Once you've checked an item plays or opens fine, you can delete the original yourself. To get a normal copy back later, right-click the item → **Export original…**.

---

## Building from source (developers)

### Prerequisites

- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- A 64-bit **libmpv** build: `libmpv-2.dll`

### Get libmpv

1. Download the newest `mpv-dev-x86_64-*.7z` (or `mpv-dev-x86_64-v3-*.7z` for CPUs from about 2015 onward) from
   <https://sourceforge.net/projects/mpv-player-windows/files/libmpv/>.
2. Extract it with 7-Zip and copy **only `libmpv-2.dll`** (about 100 MB) to `native\libmpv-2.dll` in the project folder.

`native/*.dll` is git-ignored because libmpv is larger than GitHub's 100 MB file limit. Every developer downloads it once.

### Run

```
dotnet run
```

The first build downloads the Windows runtime packs, which takes a minute or two. Later builds are quick.

### Portable build

```
powershell -ExecutionPolicy Bypass -File publish.ps1
```

This produces `publish\PlayerPo-portable.zip` containing:

| File | What it is |
|---|---|
| `PlayerPo.exe` | Self-contained single-file .NET 8 app (WPF and the Windows PDF engine bindings included) |
| `libmpv-2.dll` | The playback engine, kept next to the exe instead of packed inside it so it loads straight from disk |

### Tech stack

| Part | Choice |
|---|---|
| Language / UI | C# 12, .NET 8, WPF (`net8.0-windows10.0.19041.0`) |
| Playback | libmpv via P/Invoke, rendered into a native child window |
| Custom streaming | `mpv_stream_cb_add_ro` registers the `protienpo://` protocol |
| Thumbnails | WPF imaging (pictures), libmpv's software render API (video frames, album art, WebP/HEIC), `Windows.Data.Pdf` (PDFs) |
| PDF viewing | `Windows.Data.Pdf`, the PDF engine built into Windows |
| Packaging | `SelfContained` + `PublishSingleFile` + `IncludeNativeLibrariesForSelfExtract` |

---

## Using Player Po

### Library

The main window has three parts: a **sidebar**, the **library grid**, and a **status bar** at the bottom.

**Sidebar**
- **All items:** everything except private items.
- **Continue watching:** videos and audio you stopped partway through, most recent first.
- **Favourites:** everything you've starred.
- **Collections:** your own groups. They're unordered, and an item can be in several.
- **Playlists:** ordered lists that play one after another.
- The **+** next to Collections or Playlists creates a new one. Right-click an entry to rename or delete it. Deleting a collection or playlist never deletes the items in it.

**Duplicate detection.** Importing a file that's already in the vault skips it, and the status bar names the existing copy. Matching uses the file size plus a SHA-256 of three 1 MB samples (start, middle, end), so it's quick even for huge videos and works whatever the file is called. Items imported before this feature get their fingerprint the first time you import something.

**Top bar**
- **Type filters:** All, Videos, Images, Audio, Docs.
- **Search:** matches item names.
- **⋯ menu:** Themes, Hover previews on/off, Keyboard shortcuts, Back up vault, Restore from backup, Generate missing thumbnails, Open vault folder.
- **Import files:** you can also drop files or whole folders anywhere on the window. Importing while a collection or playlist is open adds the new items to it too.

**View header**
- **Sort:** Name, Date added, Size or Type, ascending or descending. Playlists always keep their own order.
- **Select:** shows a tick box on every card.
- **Play all / Rename / Delete:** shown for collections and playlists.

**Cards**
- Each card shows a thumbnail, a type badge (VIDEO, IMAGE, AUDIO, PDF, TXT…), the name and the size.
- A thin bar under the thumbnail shows how far you've watched.
- The **☆ star** in the top-right corner (shown on hover, always shown once starred) adds or removes a favourite. **S** does the same for the selected cards.
- Double-click a card, or press Enter, to open it.
- **Hover preview:** rest the pointer on a video card for a moment and it cycles through six frames from across the video. Frames are made in memory by a hidden mpv and kept for the 40 most recent videos only. Switch it off in **⋯ → Hover previews**.

**Selecting several items**
- Tick the **round box** in a card's top-left corner. It appears when you hover over a card. Clicking it adds the card to the selection without losing the others.
- Or press **Select** to show every box, or use Ctrl-click, Shift-click or Ctrl+A.
- With two or more items selected, a **selection bar** appears: **Play together** (2 or more videos), Add to collection, Add to playlist, Export, Delete, Select all, Done.

**Right-click menu on cards**

| Item | What it does |
|---|---|
| Open | Same as double-click |
| Rename… (F2) | Changes the display name. The random file name on disk stays the same. |
| Export original… | Saves a normal, playable copy. With several items selected, it exports them all to a folder you pick. |
| Regenerate thumbnail | Makes a fresh thumbnail from the file itself |
| Add to collection… / Add to playlist… | Pick an existing one or type a new name |
| Remove from this collection / playlist | Shown inside a collection or playlist |
| Move up / down in playlist | Reorders a playlist |
| Add to / Remove from favourites (S) | Stars or unstars every selected item |
| Remove from Continue watching | Forgets the resume point |
| Play together | Watch the selected videos side by side |
| Delete from vault… (Del) | Removes the vault copy for good, after asking first |

### Video and audio player

Double-click a video or audio card to play it.

**Control bar:** seek bar (click the total time to switch it to time remaining), volume up to **200%** with a percentage readout, previous / −10 s / play-pause / +10 s / next, speed, subtitles (CC), the settings panel (⚙) and fullscreen.

**Mouse on the video**
- Click: play / pause
- Double-click: fullscreen
- Right-click: settings panel
- Wheel: volume

**Fullscreen:** the control bar floats over the video and, together with the mouse pointer, hides after 2.5 seconds without movement. Moving the mouse brings them back.

**Seek bar preview:** hovering over the seek bar shows the frame and time under the pointer, from a second, hidden, paused mpv on the same file. Audio files show the time only.

**Resume:** reopening a video continues where you stopped (for items longer than one minute). Press **0** to start over.

**Autoplay:** when one item ends, the next video or audio in the current view starts. Turn it off in the settings panel.

**Settings panel (⚙)**

| Tab | Options |
|---|---|
| **Playback** | Speed 0.25x to 4x · chapters (when the file has them) · loop file · A-B repeat · step frame by frame · play next automatically · remember position · always on top · save current frame as PNG/JPG |
| **Audio** | Audio track / language · volume up to 200% · audio delay ±5 s · Auto / Stereo / Mono · 10-band equalizer with preamp and 18 VLC presets (Rock, Pop, Classical, Headphones, Full bass…) · normalize loudness |
| **Subtitles** | Subtitle track / language or Off · load a `.srt` / `.ass` / `.ssa` / `.vtt` / `.sub` file · delay ±10 s · size · position |
| **Video** | Aspect ratio (16:9, 4:3, 21:9, 2.35:1, 1:1, 5:4) · Fit / Fill (crop) / Stretch · zoom · rotate · brightness, contrast, saturation, gamma, hue · deinterlace · reset |
| **Info** | Container, codecs, resolution, frame rate, bitrates, sample rate, channels, hardware decoding |

Volume, subtitle size and equalizer settings are remembered between sessions.

### Watching several videos at once

Tick 2 to 9 videos and press **Play together**, or use the right-click menu.

- **Layouts:** **Grid** (even tiles), **Side by side** (one row), **Stacked** (one column) and **Focus** (the active video large, the others in a column). Press **L** to cycle through them.
- **Active video:** click a tile's title bar, or press 1 to 9 or Tab. It gets an accent-coloured border and plays the sound. The seek bar, volume, Space and arrow keys control it.
- **Controls for all videos:** **Pause all / Play all** (P), **Sync to active** (S, jumps every video to the active one's time) and **Hear all** (H, sound from every tile).
- **+ Add video** (A) adds more from the current view, up to 9. Each tile's **✕** (or Delete for the active one) closes it.
- Each tile is its own player instance. Four HD videos run fine on most laptops; nine 4K videos will be heavy.

### Image viewer

Double-click an image to open it full window. It shows the images of the current view in order.

- **← / →** previous / next · **Home / End** first / last
- **Mouse wheel** zooms where the pointer is · **drag** to pan · **double-click** switches between fit and 100%
- **0** fit to screen · **1** actual pixels · **+ / −** zoom · **R** rotate 90°
- **Space** slideshow (3 seconds per image) · **F** fullscreen · **Esc** back
- **Animated GIFs** play with motion, and **WebP / HEIC** images (which Windows' built-in decoder can't read) open, both through mpv.

### Documents

| Type | Behaviour |
|---|---|
| **PDF** | Opens in Player Po using the PDF engine built into Windows. Only the pages on screen are rendered, so big PDFs open fast. Scroll, Ctrl + wheel or + / − to zoom, 0 or **Fit width**, "Page X of Y" in the header. The card thumbnail shows the top of page 1. |
| **Text** (`.txt .md .csv .json .log`) | Shown as plain text (up to about 3 million characters). |
| **Word, Excel, PowerPoint** | Windows has no built-in offline viewer for these, so Player Po offers **Export original…** to open them in their own app. |

Password-protected PDFs can't be opened in the app; export them instead.

### Private space

A hidden section of the library behind a **secret key sequence** and a **PIN**.

**While locked there's no sign of it.** There's no button, menu item or sidebar entry, and no hint anywhere. Private items are left out of All items, search, Continue watching, collections, playlists and every count.

**Opening it**
1. On the library screen, outside the search box, type the secret code. The default is **↑ ↑ ↓ ↓ ← → ← → B A**. Keys must follow each other within about 2 seconds.
2. Enter your PIN. The first time, you choose a PIN of at least 4 characters.

**Inside**
- **Add from library…** opens a picker with tick boxes to move items in. This option exists only inside the private space, so the normal library never gives it away.
- **Move out of private:** in the right-click menu and the selection bar.
- **Secret code:** record your own sequence of 4 to 16 keys (letters, numbers, arrow keys), or go back to the default.
- **Change PIN**
- **Panic key:** choose the key (default **F12**), turn it on or off, and choose whether it also minimizes the app. See below.
- **Lock:** also locks by typing the code again, or by closing the app.
- Importing while the private space is open puts the new files straight into it.

**Wrong PINs:** after 3 wrong tries, the code does nothing for 60 seconds.

**Panic key** (default **F12**). One press, from anywhere in Player Po, including the player, multi-view, viewers and open dialogs:

1. Stops all playback (resume points are kept) and closes every viewer, dialog and panel.
2. Locks the private space.
3. Clears the search and selection, leaves fullscreen and shows All items.
4. Minimizes the window (optional).

Allowed keys are ones that don't type anything: F1-F12, ` (backtick), Pause, Scroll Lock, Insert and the Menu key. On laptops, F-keys may need the Fn key. The setting is stored scrambled in `library.idx`, not in the plain settings file. A Windows message box (such as a delete confirmation) blocks the panic key until it's closed.

See [Privacy and security model](#privacy-and-security-model) for exactly what this does and doesn't protect.

### Themes

**⋯ → Themes** opens a picker with live previews. Clicking a theme applies it instantly, and your choice is remembered.

| Theme | Look |
|---|---|
| Midnight | The original dark theme, violet accent |
| OLED Black | True black, blue accent |
| Ocean | Deep blue-green, teal accent |
| Rose | Dark plum, pink accent |
| Forest | Dark green, green accent |
| Light | Light grey, violet accent |
| **Miranda** | Broadsheet on warm parchment, ink-black text and buttons, an Ember Orange accent for badges, Georgia serif, near-square corners |
| **Flying Papers** | Risograph-poster style: violet background, Hi-Vis Yellow actions with black text, outlined yellow pill buttons, Bahnschrift headings |
| **Hungry Tiger** | Turmeric gold on rust-brown, three browns for surfaces, Chili Red badges, gold outlined pill buttons, Bahnschrift |

A theme sets colours, the interface and heading fonts, and the corner shape of cards and controls. You can also make your own: see [Custom themes](#custom-themes).

---

## Keyboard shortcuts

Press **?** or **F1** on any screen for a cheat sheet, with the current screen's keys shown first. It's also in **⋯ → Keyboard shortcuts**.

### Library

| Key | Action |
|---|---|
| Enter | Open selected |
| F2 | Rename |
| S | Add / remove favourite |
| Delete | Delete selected (asks first) |
| Ctrl+A | Select all |
| Ctrl / Shift + click | Add to selection / select a range |
| *Secret code* (default ↑↑↓↓←→←→BA) | Open / lock the private space |
| *Panic key* (default F12) | Works on every screen: stop everything, lock, back to All items, minimize |

### Player

| Key | Action |
|---|---|
| Space | Play / pause |
| ← / → | Seek 5 s |
| ↑ / ↓, mouse wheel | Volume (up to 200%) |
| 0 – 9 | Jump to 0% – 90% |
| [ / ] / = | Slower / faster / normal speed |
| , / . | Previous / next frame |
| N / P | Next / previous item |
| V / B | Cycle subtitle / audio track |
| G / H | Subtitle delay −/+ 50 ms |
| J / K | Audio delay −/+ 50 ms |
| L | Loop file |
| M | Mute |
| F | Fullscreen |
| I | Media info |
| Esc | Close panel → leave fullscreen → back to library |

### Multi-view

| Key | Action |
|---|---|
| 1 – 9, Tab | Choose active video |
| Space | Play / pause active |
| P | Pause / play all |
| S | Sync all to active |
| H | Hear all / active only |
| L | Cycle layouts |
| ← / → , ↑ / ↓ | Seek / volume (active) |
| A | Add video |
| Delete | Close active tile |
| F / Esc | Fullscreen / back |

### Image viewer

| Key | Action |
|---|---|
| ← / →, Page Up / Down | Previous / next |
| Home / End | First / last |
| + / −, mouse wheel | Zoom |
| 0 / 1 | Fit / actual pixels |
| R | Rotate |
| Space | Slideshow |
| F / Esc | Fullscreen / back |

### Documents

| Key | Action |
|---|---|
| + / −, Ctrl + wheel | Zoom (PDF) |
| 0 | Fit width (PDF) |
| Arrows, Page Up / Down, Home / End | Scroll |
| Esc | Back |

---

## Where your data lives

Everything sits next to the exe. Nothing goes to AppData, the registry or temp folders.

| Path | Contents |
|---|---|
| `Vault\*.protienpo` | Your imported media, one file each, with random names |
| `Vault\library.idx` | Collections, playlists, favourites, duplicate fingerprints, the list of private items, the PIN hash, the secret code hash and the panic key setting (scrambled) |
| `PlayerPo.settings.json` | Theme, volume, equalizer, subtitle size, sort order, resume points and last-played times (keyed by vault ID, never by title) |
| `Themes\*.json` | Your custom themes (optional) |

When developing with `dotnet run`, "next to the exe" means `bin\Debug\net8.0-windows10.0.19041.0\win-x64\`.

**Backing up:** **⋯ → Back up vault…** writes one `.ppbackup` file. It's a ZIP holding the vault files exactly as they are, so everything inside stays scrambled, plus `library.idx` and the settings file. Nothing is compressed (media doesn't shrink) and files over 4 GB are fine. The backup must go outside the vault folder.

**Restoring:** **⋯ → Restore from backup…** merges a backup into the current vault and never overwrites or deletes anything:
- Items already in the vault are skipped; missing ones are copied in.
- Collections and playlists are joined by name, and private and favourite marks are added.
- The backup's PIN and secret code are only used if this vault has none yet, so restored private items stay protected.
- Resume points are added where missing.

You can still back up by hand by copying the `Vault` folder and `PlayerPo.settings.json`. The vault is the only copy of anything whose original you've deleted, so back it up somewhere safe. The backup stays scrambled.

**Git:** `.gitignore` excludes `bin/`, `obj/`, `publish/`, `Vault/`, `*.protienpo`, `library.idx`, `PlayerPo.settings.json` and custom theme files, so personal data never ends up in the repository.

---

## Privacy and security model

Player Po is designed to keep your media **out of sight**. Here's exactly what that means.

**What it protects against**
- Browsing in Explorer: random file names, a generic icon, no thumbnails, no metadata, no recognisable file headers.
- Windows search indexing and thumbnail caches, since Windows can't read the files.
- Other media apps opening the files.
- People using your computer who look through the app: the private space has no visible trace while locked and needs the code and the PIN.
- Leftover copies on disk: playback, viewing and thumbnails all happen in RAM, with no temporary files.

**What it does not protect against**
- **Someone who knows the format and reads this code.** The scrambling is a fast XOR keystream (SplitMix64) with a random 64-bit seed stored in each file's header. It isn't encryption, and anyone with the source code can un-scramble a file.
- **The private-space PIN controls the app, not the files.** Private items are stored the same way as everything else; the PIN only decides whether Player Po shows them.

**How codes are stored**
- The PIN is a salted PBKDF2-SHA256 hash (200,000 iterations).
- The secret code is a salted SHA-256 hash plus its length.
- Neither can be read back, and both sit inside the scrambled `library.idx`.

**Other notes**
- Snapshots and **Export original** write normal files wherever you choose. That's deliberate.
- Loaded subtitle files stay where they are on disk; Player Po only reads them.

Real AES encryption for the private space, tied to the PIN, is on the [roadmap](#roadmap).

---

## The `.protienpo` file format

All integers are little-endian.

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | Magic: ASCII `PROTIENP` |
| 8 | 1 | Type: `0x01` video, `0x02` image, `0x03` audio, `0x04` document |
| 9 | 8 | Seed (uint64, random per file) |
| 17 | 2 | Title length *n* in bytes (uint16) |
| 19 | *n* | Scrambled UTF-8 title: the original file name **including** its extension |
| 19+*n* | 4 | Thumbnail length *m* (uint32, `0` = none) |
| 23+*n* | *m* | Scrambled JPEG thumbnail |
| 23+*n*+*m* | rest | Scrambled media payload (the original file, byte for byte) |

### The seekable cipher

```
Mix(z)  = SplitMix64 finalizer
key     = Mix(seed XOR domain)         // separate domains: "TITLE", "THUMB", "PAYLD"
block_i = Mix(key XOR (i * 0xD6E8FEB86659FD93))
byte p  = original[p] XOR byte (p mod 8) of block_(p / 8)
```

Each byte's keystream depends only on its position, so any range can be un-scrambled without reading anything before it. Applying the transform twice restores the original. Because positions are counted from the start of the payload, renaming an item or changing its thumbnail only rewrites the header; the payload bytes are copied as they are.

### Supported imports

| Type | Extensions |
|---|---|
| Video | mp4 m4v mkv webm avi mov wmv flv ts m2ts mpg mpeg 3gp |
| Image | jpg jpeg png gif bmp webp tif tiff heic ico |
| Audio | mp3 flac wav m4a aac ogg opus wma |
| Document | pdf txt md csv json log docx xlsx pptx |

---

## How it works

```
 Vault\7f3a…04.protienpo
        │
        ▼
 ProtienpoFile.Open()          reads header: type, seed, title, thumbnail (in RAM)
        │
        ▼
 ProtienpoPayloadStream        seekable Stream: Read(pos, n) → read n bytes at payload+pos,
        │                      un-scramble in place, return
        │
   ┌────┴─────────────┬──────────────────────┬────────────────────┐
   ▼                  ▼                      ▼                    ▼
 libmpv            WPF BitmapImage        Windows.Data.Pdf      StreamReader
 protienpo://id    (image viewer)         (PDF viewer)          (text viewer)
 read/seek/size
 callbacks
```

- **Playback.** `ProtienpoProtocol` registers `protienpo://` with `mpv_stream_cb_add_ro`. mpv calls the read, seek, size and close callbacks on its own thread, and each callback goes to a `ProtienpoPayloadStream`. The URL holds only the random vault ID; it's checked to be hex-only, so nothing outside the vault can be reached.
- **Video surface.** WPF can't host a renderer directly, so mpv draws into a native child window (`VideoHost`, an `HwndHost`, via mpv's `wid` option). Because WPF can't draw on top of that window, a transparent owned window (`VideoOverlay`) sits over the video to catch clicks and hold the floating fullscreen controls. The settings panel is a WPF `Popup`, which is its own window for the same reason.
- **Thumbnails.** A hidden, silent mpv instance (`vo=libmpv`, `ao=null`) loads the file, seeks 10% in, and renders one frame with the software render API into a byte array, which becomes the JPEG. PDFs use `Windows.Data.Pdf` to render the top of page 1.
- **State.** mpv events (time, pause, volume…) are read on a background thread into plain fields, and the UI polls them five times a second.
- **Themes.** All colours, fonts and radii are `DynamicResource`s. Switching themes swaps one merged `ResourceDictionary`. `Corners.Radius` keeps pill shapes clean by capping the radius at half the control's height.

---

## Project structure

```
PlayerPo.csproj               .NET 8 WPF, Windows 10 SDK target, single-file publish settings
publish.ps1                   builds publish\PlayerPo-portable.zip
GlobalUsings.cs               global using System.IO (WPF leaves it out)
App.xaml(.cs)                 merges theme + styles, applies the saved theme, error dialog
MainWindow.xaml(.cs)          library window: sidebar, grid, selection bar, import, menus, view switching

Core/
  ProtienpoFormat.cs          type flags, layout constants, supported extensions
  SeekableCipher.cs           position-addressable XOR keystream
  ProtienpoWriter.cs          import (pack), header rewrite (rename / thumbnail), export
  ProtienpoFile.cs            header parsing, OpenPayload()
  ProtienpoPayloadStream.cs   seekable read-only Stream that un-scrambles on read
  Vault.cs                    the Vault folder: load, import, rename, thumbnail, export, delete
  Thumbnailer.cs              picks WPF / mpv / PDF thumbnailing per type
  VaultBackup.cs              .ppbackup create / merge-restore
  Mpv/FramePreviewer.cs       hidden paused mpv for seek bar previews (newest request wins)
  Fingerprint.cs              size + sampled SHA-256 for duplicate detection
  LibraryIndex.cs             collections, playlists, private items, PIN + code hashes (library.idx)
  AppSettings.cs              PlayerPo.settings.json
  Mpv/MpvNative.cs            libmpv P/Invoke (client API + render API)
  Mpv/MpvPlayer.cs            one mpv instance: options, commands, properties, events, tracks
  Mpv/ProtienpoProtocol.cs    protienpo:// stream callbacks
  Mpv/MpvThumbnailer.cs       hidden mpv → one frame → JPEG, in memory
  Pdf/PdfThumbnailer.cs       first-page thumbnail via Windows.Data.Pdf

UI/
  LibraryItem.cs              card model: lazy thumbnail, preview frame, labels, progress, favourite
  VirtualizingWrapPanel.cs    grid panel that only creates the cards on screen
  ShortcutsDialog.cs          keyboard cheat sheet (? / F1)
  PlayerView.xaml(.cs)        player screen, control bar, settings panel, shortcuts, resume
  VideoHost.cs                native child window mpv renders into
  VideoOverlay.cs             transparent window over the video (clicks, floating controls)
  MultiView.xaml(.cs)         several videos at once in tiled layouts
  ImageViewer.xaml(.cs)       image viewer: navigate, zoom, pan, rotate, slideshow
  DocumentView.xaml(.cs)      PDF viewer (virtualized pages) and text viewer
  PdfPageItem.cs              one PDF page: size, zoom, bitmap while on screen
  ThemeManager.cs             built-in + custom themes, live switching
  ThemesDialog.cs             theme picker with previews
  Corners.cs                  corner radius capped at half the height (clean pills)
  AnyTrueToVisibility.cs      card tick-box visibility
  InputDialog.cs              rename / name prompts
  ChoiceDialog.cs             pick or create a collection / playlist
  LibraryPickerDialog.cs      tick-box picker (private space, multi-view)
  PinDialog.cs                PIN prompt / setup
  SecretCode.cs               key-sequence detector
  SecretCodeDialog.cs         record a new secret code
  PanicKeyDialog.cs           choose the panic key and options

Themes/
  Colors.xaml                 default palette, fonts and radii (replaced by the active theme)
  Styles.xaml                 control styles: buttons, chips, cards, sidebar, menus, sliders, inputs

native/libmpv-2.dll           not in git; see "Get libmpv"
```

---

## Custom themes

1. **⋯ → Themes → Open themes folder.** This creates `Themes\` next to the exe with an example file.
2. Copy `example-theme.json.txt` to a new file such as `my-theme.json` and edit it.
3. Press **Reload** in the Themes window.

```json
{
  "Name": "My theme",
  "Description": "Shown under the name in the picker",
  "UiFont": "Segoe UI",
  "DisplayFont": "Georgia, Cambria",
  "CardRadius": 10,
  "ControlRadius": 999,
  "Colors": {
    "Bg": "#0F1115",
    "Surface": "#16191F",
    "Card": "#1C2028",
    "CardHover": "#232833",
    "Input": "#1C2028",
    "Border": "#262B35",
    "Text": "#E8EAEE",
    "Muted": "#8A919E",
    "Accent": "#7C6CF2",
    "AccentHover": "#8E80F5",
    "AccentPressed": "#6656E0",
    "AccentSoft": "#2A2550",
    "ThumbPlaceholder": "#14171D",
    "Badge": "#B3000000",
    "ScrollThumb": "#3A404C",
    "OnAccent": "#FFFFFF",
    "ChipChecked": "#2A2550",
    "ChipCheckedText": "#E8EAEE",
    "PillBg": "#00000000",
    "PillBorder": "#7C6CF2",
    "PillText": "#7C6CF2"
  }
}
```

| Key | Used for |
|---|---|
| `Bg`, `Surface`, `Card`, `CardHover`, `Input` | Window background, bars and sidebar, cards, hovered cards, text boxes |
| `Border`, `ScrollThumb` | Hairlines, scrollbars and empty slider tracks |
| `Text`, `Muted` | Main text, secondary text |
| `Accent`, `AccentHover`, `AccentPressed`, `OnAccent` | Main buttons, selection, sliders, progress bars, and text on accent fills |
| `AccentSoft` | Selected sidebar item, hover on outlined buttons |
| `ChipChecked`, `ChipCheckedText` | Selected filter chips, tabs and options |
| `PillBg`, `PillBorder`, `PillText` | Secondary buttons. A transparent `PillBg` (`#00000000`) gives an outline-only button. |
| `Badge`, `ThumbPlaceholder` | Type badge on cards, empty thumbnail area |

- **Colours:** `#RRGGBB` or `#AARRGGBB`.
- **Fonts:** any installed font, with comma-separated fallbacks.
- **Radius:** `0` is square; `999` gives clean pills at any size.
- **Missing keys** fall back sensibly: the chip and pill keys use related colours, and everything else uses Midnight.

---

## Troubleshooting

| Problem | Fix |
|---|---|
| "libmpv-2.dll not found" | Put the DLL in `native\` and rebuild. For the portable build, it must sit next to `PlayerPo.exe`. |
| "libmpv-2.dll is not the 64-bit (x86_64) build" | You have the i686 (32-bit) or aarch64 build, or the wrong file from the archive. Download `mpv-dev-x86_64-*.7z` and use the roughly 100 MB `libmpv-2.dll`. Then delete the old copy from `bin\…\win-x64\`. |
| Vault looks empty after changing the target framework | The `dotnet run` output folder changed. Move the `Vault` folder (and `PlayerPo.settings.json`) from the old `bin\…\` folder to the new one. |
| A video has no thumbnail | **⋯ → Generate missing thumbnails**, or right-click → Regenerate thumbnail. Audio without cover art has no picture to use. |
| WebP / HEIC image opens in the player | Windows' built-in image decoder can't read it, so mpv shows it instead. Expected. |
| A PDF won't open | It's probably password-protected or damaged. Use **Export original** and open it in another app. |
| Word / Excel / PowerPoint won't preview | Windows has no built-in offline viewer for these. Use **Export original**. |
| Forgot the private-space PIN or code | There's no recovery, because only hashes are stored. Deleting `Vault\library.idx` resets the PIN, the code, collections and playlists, and moves private items back into the normal library. Your media files aren't affected. |
| Themes folder changes don't show | Press **Reload** in the Themes window. Check that the file ends in `.json` and is valid JSON. |

---

## Roadmap

Ideas being considered, roughly in priority order:

- **Real encryption** for the private space (AES with a key made from the PIN, still streaming and seekable)
- **Block screenshots and screen sharing** of the window; hide taskbar and Alt+Tab previews
- Tags, star ratings and smart collections
- Subtitles stored inside the vault alongside their video
- Picture-in-picture mini-player
- Password-protected backups and a vault health check
- Import cancel

---

## Licensing notes

- **Player Po source code:** no license has been chosen yet. Until one is added, all rights are reserved by the author.
- **libmpv:** distributed under the GPL v2+ (or LGPL v2.1+ for LGPL builds), depending on how it was built. Shipping `libmpv-2.dll` with the app means following that license, for example by including its license text and pointing to the mpv source. Check the license file in the libmpv archive you download.
- **Windows components** (WPF, `Windows.Data.Pdf`, Segoe/Georgia/Bahnschrift fonts) are part of Windows and .NET and are not redistributed separately.
- **Theme styles** Miranda, Flying Papers and Hungry Tiger are interpretations of style references. They use Windows fonts in place of the original custom typefaces, and none of the original fonts or artwork are included.
