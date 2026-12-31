# ParityProof

ParityProof tells you whether you can format a camera card. It compares the photos, videos and recordings on the card with one or more backups, and finds copies that are missing or damaged, even if they were renamed or moved.

![ParityProof with the verdict "Do not format this card". It says that 20 files are missing from every backup, 1 file has a corrupt copy and 159 files are on only some of the backups. Below it, one strip per backup shows where on the card these files are, and a list starts with the problems. The highlighted button is "Copy 180 files".](resources/screenshots/unsafe.png)

---

## Quick start

1. **Choose the card**: browse to the card or its folder. When you plug in a card and none is chosen yet, ParityProof chooses it for you.
2. **Add your backups**: click **Add backup** and choose the folder on each drive that should hold the same files.
3. **Check the backups**: click **Check backups** and read the verdict. This only reads: nothing changes on the card or the backups.

Format the card only after a green verdict from a **Quick** check or a deeper one. If the verdict says that files were left out, look at those files first.

---

## The verdict

The top of the window answers one question: can you format this card? The edge beside the answer has a color, and the words always say the same.

| Verdict | Edge | What it means |
| :--- | :--- | :--- |
| **This card is safe to format** | Green | Every photo, video and recording in a [format that ParityProof knows](#supported-camera--media-formats) has a match on every backup that is turned on, and the card holds no files of an unknown type. |
| **Some backups are missing files** | Yellow | Every checked file is on at least one backup, but some are not on all of them. |
| **Not every file on this card was checked** | Yellow | Every checked file has a match, but **Files to include** left out photos, videos or recordings in a known format, or the card holds files of an unknown type. |
| **Not every backup was checked** | Yellow | Every checked file has a match on the checked backups, but you left out a backup that was not connected. |
| **Not everything was checked** | Yellow | Both of the two above. |
| **Do not format this card** | Red | A file is missing from every backup or has a corrupt copy, or a folder on the card could not be read. |
| **No photos or videos found** | Gray | Nothing was checked. If **Files to include** left out every file, it says **No files match the file filter**. |
| **Check this card again before you format it** | Gray | The card, the backups or the settings changed, so the last result no longer applies. |

ParityProof cannot check files of an unknown type. It names those types, and the verdict stays yellow even after you copy the files yourself. Small files that cameras write for their own use do not count: see [Files that are not checked](#files-that-are-not-checked).

After a **Super-Fast** check, a match only means a file with the same name and size.

The verdict also names the backups that were checked and the ones that were not, for example "Checked 1 of 2 backups: Studio SSD. Travel drive was not connected." The reports say the same.

![ParityProof in the light theme with the verdict "This card is safe to format" and a green edge. All 1,169 files have a good copy on both backups, and every cell of both strips is verified. No button is highlighted.](resources/screenshots/safe.png)

### How to read the strips

Each strip is one backup. It shows the files of the card in frame order. A cell can stand for several files and shows the worst status among them:

- **Verified** is a full green cell: the backup has the file.
- **Missing** is an empty cell with a red base: no file on the backup matches.
- **Corrupt** is a taller purple cell with a crack: the copy is damaged or unreadable.
- **Not checked** is a dash: there is no result yet.

Click a cell, or drag over several, to list only those files. **Clear** lists all files again.

### While a check runs

The progress takes the place of the verdict. The strips fill up with the results so far, and problems are listed as soon as they are found. There is no verdict before the check ends. **Details** shows the speed of each drive and the current file.

![ParityProof during a check, with the headline "Checking 412 of 1,169 files" and a gray edge. The first third of both strips has results, the rest is not checked. The legend starts with "Check not finished, results so far". The list shows 1 corrupt file and files that are missing on one backup.](resources/screenshots/running.png)

---

## Check depth

| Check depth | What it does | What it cannot find |
| :--- | :--- | :--- |
| **Super-Fast** | Compares names and sizes only. Does not read the files. | Any damage, or another photo with the same name and size. Renamed copies show as missing. Use it as a quick look, never before you format a card. |
| **Quick** (default) | Compares the size and the checksums of the first and last 64 KB. Finds copies that were cut off. | Damage in the middle of a file. |
| **Deep Probe** | Also compares samples in between. Reads files under 4 MB completely. | Damage between two samples. |
| **Full** | Reads every file from start to end and compares the checksums. | Nothing in the files is left out, so it takes the longest. |

### Checking what is really on the drive

Two things can keep a check from reading a file from the drive itself:

- **Memory**: your operating system keeps recently copied or opened files in memory, and a check may read them from there.
- **Saved checksums**: ParityProof saves the checksums of each file it reads. A later check of the same depth reuses them if the file's size and modified time are unchanged.

To make a **Full** check read the drive, eject and reconnect the drive before the first Full check of those files.

---

## What else it does

- **Finds renamed and moved files:** every check depth except **Super-Fast** also recognizes a copy that has another name or is in another folder.
- **Checks several backups at once:** each one has its own strip and its own column in the list. If the card folder lies inside a backup folder, its own files do not count as a backup. A backup folder cannot lie on the card or inside another backup, because that would not be a second copy. Choose the card and its backups through the same drive, because ParityProof cannot tell that a second drive letter or mount shows the same files.
- **Copies what is missing:** the button next to the verdict says how many files, for example **Copy 180 files**. It copies them to every backup that needs them and then checks again. It never replaces a file that is already on a backup. A damaged copy stays where it is, and the good one is put next to it with a number in its name, for example `IMG_0001_1.CR3`. A message names the damaged file after the copy, and the **Inspector** shows it after every check that finds the difference. Look at it before you delete it: it can also be another photo with the same name and size.
- **Lists files your way:** the tabs **All**, **Verified**, **Missing**, **Partial** and **Corrupt** show how many files have each status. "Partial" means that only some backups have the file. Search by name or folder, sort the list by a column, and choose which **Columns** to show.
- **Shows the details of a file:** select it and open the **Inspector** for its result and checksums on every backup, camera data and a preview if there is one.
- **Finds duplicates:** the **Duplicates** tab lists files with more than one copy, and how much space the extra copies on a drive take. Turn on **Also look for duplicates** to look for them with every check. ParityProof never deletes them.
- **Saves reports:** **Export report** saves the result as HTML, CSV or JSON. The HTML report has the same verdict and strips, is a single file that works offline, and can be printed in black and white.

**Files to include** has three choices. The verdict and the reports say how many files it left out, and of which types. Hidden files and system folders are not counted.

| Choice | What is checked |
| :--- | :--- |
| **Photos Only** (default) | RAW formats and standard images. Videos and recordings are not checked. |
| **Photos and Videos** | Also video clips, RAW video, voice memos and other sound recordings. |
| **All Camera Media (with Sidecars)** | Also develop sidecars, thumbnails, subtitles and low-resolution proxy files. |

---

## Your settings

ParityProof remembers your backups, the check depth, the files to include, the duplicate option, the text size, the theme, the columns, the panel widths and the window size and position. It never saves the card or a verdict: check the card again after each start.

- **Theme and text size:** click **Aa** at the top. The app follows the theme of your system until you choose **Light** or **Dark**.
- **Backups:** each one comes back with its name and whether it is turned on. The pencil renames it, and the cross forgets it.
- **A backup is not connected:** it says **Not connected**. A check or a copy never skips it silently: ParityProof asks you to connect it. If you have another backup, you can also choose **Turn off for this run**.
- **Another drive is at the same path:** ParityProof asks before it uses it. It cannot tell for drives without an ID, such as network shares, and not in the Flatpak version. The tooltip of the path says so.

The settings are in `preferences.json` in the app's data folder: `%LOCALAPPDATA%\ParityProof` on Windows, `~/Library/Application Support/ParityProof` on macOS and `~/.local/share/ParityProof` on Linux. The Flatpak version has it in `~/.var/app/io.github.jav76.ParityProof/data/ParityProof`. To go back to the defaults, click **Aa**, then **Reset all preferences**. This keeps your backups.

### Shortcuts

| Action | Keys |
| :--- | :--- |
| Check the backups | `Ctrl+R` or `F5` |
| Copy files to the backups | `Ctrl+Shift+C` |
| Pause or resume | `Ctrl+P` |
| Search files | `Ctrl+F` |
| Show missing files | `Ctrl+3` |
| Larger text | `Ctrl++` |

The info button next to **Aa** lists all of them.

---

## Supported Camera & Media Formats

ParityProof knows these formats. **Files to include** decides which of them are checked. Files of any other type are not checked, whatever you choose.

- **RAW Photos**: Canon (`.cr2`, `.cr3`, `.crw`), Sony (`.arw`, `.sr2`, `.srf`, `.arq`), Nikon (`.nef`, `.nrw`), Fujifilm (`.raf`), Adobe DNG (`.dng`), Panasonic Lumix (`.rw2`, `.raw`), Leica (`.rwl`), Olympus/OM System (`.orf`, `.ori`), Pentax (`.pef`, `.ptx`), Samsung (`.srw`), GoPro (`.gpr`), Phase One and Capture One (`.iiq`, `.cap`, `.eip`), Hasselblad (`.3fr`, `.fff`), Sigma (`.x3f`), Minolta (`.mrw`, `.mdc`), Mamiya (`.mef`), Leaf (`.mos`), Epson (`.erf`), Kodak (`.dcr`, `.kdc`, `.k25`, `.dcs`, `.drf`), Casio (`.bay`), Sinar (`.cs1`).
- **Standard Images**: JPEG (`.jpg`, `.jpeg`, `.jpe`, `.jfif`), JPEG XL (`.jxl`), JPEG 2000 (`.jp2`, `.j2k`), HEIC/HEIF (`.heic`, `.heif`, `.hif`), AVIF (`.avif`), TIFF (`.tif`, `.tiff`), PNG (`.png`), WebP (`.webp`), GIF (`.gif`), BMP (`.bmp`), 3D (`.mpo`, `.jps`), Insta360 (`.insp`).
- **Video Media**: MP4 (`.mp4`, `.m4v`), QuickTime (`.mov`, `.qt`, `.mqv`), MXF (`.mxf`), Blackmagic RAW (`.braw`), RED RAW (`.r3d`), Canon Cinema RAW (`.crm`, `.rmf`), Nikon N-RAW (`.nev`), ARRI RAW (`.ari`, `.arx`), Z CAM (`.zraw`), Kinefinity (`.krw`), Panasonic V-RAW (`.vrw`), DPX frames (`.dpx`), Phantom (`.cine`), Magic Lantern (`.mlv`), AVCHD and transport streams (`.mts`, `.m2ts`, `.m2t`, `.ts`), DV (`.dv`), MPEG (`.mpg`, `.mpeg`, `.m2v`, `.mod`, `.tod`, `.vob`, `.vro`), 3GP (`.3gp`, `.3gpp`, `.3g2`), AVI (`.avi`, `.divx`), Windows Media (`.wmv`, `.asf`), Matroska and WebM (`.mkv`, `.webm`), Flash (`.flv`), plain H.264 and H.265 (`.264`, `.h264`, `.265`, `.h265`, `.hevc`), Insta360 (`.insv`), GoPro (`.360`), DJI (`.osv`), Kandao (`.kvar`), Dahua (`.dav`), and interrupted recordings from Sony (`.rsv`) and GoPro (`.trec`).
- **Audio**: WAV and Broadcast Wave (`.wav`, `.bwf`, `.rf64`, `.w64`), AIFF (`.aif`, `.aiff`, `.aifc`), Core Audio (`.caf`), FLAC (`.flac`), DSD (`.dsf`, `.dff`), MP3 (`.mp3`, `.mp2`), AAC and phone voice memos (`.m4a`, `.aac`, `.qta`, `.3ga`, `.amr`, `.awb`), Ogg and Opus (`.ogg`, `.oga`, `.opus`), Matroska (`.mka`), Windows Media (`.wma`), dictation recorders (`.dss`, `.ds2`, `.dvf`, `.msv`).
- **Workflow Sidecars**: Lightroom/Capture One metadata sidecars (`.xmp`), iPhone edits (`.aae`), camera thumbnails (`.thm`), camera proxies (`.lrv`, `.lrf`), and subtitles or flight data (`.srt`).

---

## Files that are not checked

The verdict says how many files on the card were not checked. What that means depends on the type:

- **Ignored if small**: indexes, settings and notes that cameras write for their own use (`.ctg`, `.csd`, `.cif`, `.cpf`, `.mif`, `.sif`, `.bdm`, `.cpi`, `.mpl`, `.tdt`, `.tid`, `.bdt`, `.bnp`, `.inp`, `.int`, `.ind`, `.bim`, `.smi`, `.ppn`, `.xml`, `.bin`, `.dat`, `.dsc`, `.moi`, `.pgi`, `.tpl`, `.ifo`, `.bup`, `.rmd`, `.rtn`, `.mrk`, `.list`, `.txt`, `.url`). They do not change the verdict up to 1 MB. A larger one counts as unknown, because Canon cameras can keep an interrupted video as a DAT file.
- **Left out by your choice**: known photos, videos and recordings make the verdict yellow until you include them. Sidecars do not change it.
- **Unknown**: every other type makes the verdict yellow. Look at these files yourself and copy what you need.

---

## Under the hood

- **Native app**: C# (.NET 10) and Avalonia, compiled ahead of time. You do not need to install .NET.
- **Fast checksums**: `XxHash3` with 128-bit SIMD instructions (SSE on Intel and AMD, Neon on ARM). One core of an Intel Core i7-13700KF hashes about 35 GB/s, so the drive sets the pace, not the processor.
- **Copies are read back**: after ParityProof copies a file, it flushes the file to the drive, then reads its first and last 64 KB back and compares them with the original. If the copy is for a file that a **Deep Probe** or **Full** check found damaged, all of it is read back. This read bypasses or clears the operating system's file cache where the drive allows it (`FILE_FLAG_NO_BUFFERING` on Windows, `posix_fadvise` on Linux, `msync` on macOS). A check can use the cache: see [Checking what is really on the drive](#checking-what-is-really-on-the-drive).
- **Saved checksums**: a SQLite database keeps the checksums, so that a later check of the same depth does not read unchanged files again.

---

## Downloads

ParityProof is a desktop app for macOS, Windows and Linux:

- **macOS**: Apple Silicon (`osx-arm64`) and Intel (`osx-x64`) DMG packages.
- **Windows**: Windows 64-bit (`win-x64`), ARM64 (`win-arm64`), and 32-bit (`win-x86`) installers and portable archives.
- **Linux**: Ubuntu/Debian `.deb` packages, `.flatpak` bundles for other distributions and portable `.tar.gz` archives, for x64 and ARM64.

Check the [Releases](https://github.com/jav76/ParityProof/releases) page to download the latest build.

### Flatpak

Install the downloaded file with `flatpak install --user ./<file>.flatpak`.

When you switch between a beta and a stable version, remove the old one first. With both installed, every folder you pick is blocked:
```bash
flatpak uninstall --user io.github.jav76.ParityProof
```

The app runs in a sandbox. It can read and write your home folder, `/media`, `/run/media` and `/mnt`, and has no network access.

- **A new card does not show up**: Restart ParityProof. On Fedora and Arch, this can happen with the first card after you start the computer.
- **A card or backup is in another folder**: ParityProof refuses it, because it cannot check it reliably there. Allow the folder, then restart ParityProof:
  ```bash
  flatpak override --user --filesystem=<folder> io.github.jav76.ParityProof
  ```

For build automation and versioning details, refer to [docs/VERSIONING_AND_RELEASES.md](docs/VERSIONING_AND_RELEASES.md).

---

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to build, test, add window tests and update the pictures on this page.

---

## License

ParityProof is open source under the [MIT License](LICENSE).
