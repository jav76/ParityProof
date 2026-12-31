# ParityProof

> **Peace of mind before you format.** Instant, reliable backup verification for photographers, videographers, and creators.

---

## Why ParityProof?

Every photographer knows the anxiety of formatting a memory card after a shoot.

- Did every photo from that 3,000-shot wedding actually transfer?
- Did your operating system silently skip a corrupt video clip during drag-and-drop?
- Did your assistant copy the card to the primary SSD, but forget the secondary backup drive?
- Did you rename files during import (for example, `2026_Smith_Wedding_001.CR3`) or organize them into date folders, making normal folder comparison impossible?

**ParityProof eliminates the guesswork.** It inspects the actual image and video data on your memory card and confirms whether every file safely exists across one or more backup destinations.

---

## The "Safe to Format" Verdict

After a check, the top of the window answers one question: can you format this card?

- 🟢 **This card is safe to format**: Every photo, video and recording on the card has a match on all your selected backups.
- 🟡 **Not every file on this card was checked**: Every checked file has a match on all your selected backups, but the file filter left out photos, videos or recordings. Choose a wider filter and check again.
- 🟡 **Not every backup was checked**: Every file has a match on the backups that were checked, but you left out a backup that was not connected. Connect it and check again.
- 🟡 **Some backups are missing files**: Every file is on at least one backup (e.g., your laptop SSD), but not on all of them (e.g., your external backup drive).
- 🔴 **Do not format this card**: One or more files are missing from every backup or have a corrupt copy, or a folder on the card could not be read.
- 🔵 **Check this card again before you format it**: The card, backups or settings changed after the last verification, so its result no longer applies.

It also names the backups that were checked and the ones that were not, for example "Checked 1 of 2 backups: Field SSD. Studio NAS was not connected." The reports say the same.

Below the verdict, one strip per backup shows where on the card files are missing or damaged. Click or drag on a strip to list only those files.

While an operation runs, its progress takes the place of the verdict. While a check runs, the strips fill up with the results so far, and files with a problem are listed as soon as they are found. Both say that the check is not finished, and there is no verdict before its end. **Details** shows the speed of each drive and the current file. Errors, drive events and other messages appear below it and do not replace the verdict.

---

## Features Designed for Photographers

### 1. Smart Matching (Renamed & Reorganized Files)
Many photographers rename files during import or use Lightroom / Capture One to sort photos into `YYYY/MM/DD` folder structures. ParityProof uses content-based signatures rather than rigid folder paths. Even if your photos were renamed or moved into nested subfolders on your backup drives, ParityProof locates and verifies them automatically. (Super-Fast mode compares only names and sizes, so it reports renamed copies as missing.)

### 2. Multi-Destination Backup Verification
Professional workflows follow the 3-2-1 backup rule. ParityProof allows you to check your memory card against multiple destinations simultaneously (e.g., your internal editing drive, a portable field SSD, and a studio NAS). If the card folder lies inside a backup folder, its own files do not count as a backup: each photo needs another copy. A backup folder cannot lie on the card or inside another backup, because that would not be a second copy. Choose the card and its backups through the same drive, because ParityProof cannot tell that a second drive letter or mount shows the same files.

### 3. One-Click Missing File Transfer
If a scan reveals that a handful of files were missed during ingest, you do not need to manually find them or re-copy the entire card. Click **Copy files** next to the verdict (the button says how many, for example **Copy 177 files**) to transfer only the missing files directly to your destination drives with built-in disk space validation.

### 4. Automatic Card Detection
Plug in your SD, CFexpress, CFast, or microSD card. ParityProof automatically detects the newly inserted card and prompts you to verify it immediately.

### 5. Media & EXIF Inspector
Select any photo or video in the list to view its details directly inside ParityProof:
- Embedded camera metadata: Camera make and model, lens, focal length, aperture, shutter speed, and ISO.
- File dimensions, size, and category.
- The result and checksums on every backup, with problems listed first.

### 6. Duplicate Detection
Find duplicate photos and videos across your card or backup storage. Reclaim disk space and clean up accidental double-imports before archiving.

### 7. Filter Presets for Camera Workflows
Focus on what matters without clutter from system files:
- **Photos Only** (default): RAW formats and standard images. Videos and recordings are not checked.
- **Photos and Videos**: Includes high-bitrate video clips, RAW video, and voice memos and other `.wav` recordings.
- **All Camera Media (with Sidecars)**: Also includes develop sidecars, thumbnails, subtitles and low-resolution proxy files.

The verdict and the reports say how many files the filter left out, and of which types. Hidden files and system folders are not counted.

### 8. Shareable Verification Reports
Generate professional, timestamped audit reports in **HTML**, **CSV**, or **JSON**. Perfect for Digital Imaging Technicians (DITs), studio archives, or delivering proof of backup to production clients.

The HTML report opens with the same verdict as the app. One strip per backup shows where on the card files are missing or damaged. It is a single file that works offline and can be printed in black and white.

---

## Verification Modes: Speed vs. Thoroughness

Choose the right balance of speed and depth for your shoot:

| Mode | How It Works | Best For | Typical Speed |
| :--- | :--- | :--- | :--- |
| **Super-Fast** | Checks that each backup has a file with the same name and exact byte count. Does not read the files. | Quick sanity checks when you are in a rush. Run Quick or deeper before formatting. | Sub-second for thousands of files |
| **Quick (Recommended)** | Checks file size plus 64 KB header and trailer signatures. Detects incomplete file copies or truncated files. | Everyday post-shoot checks for cards and drives. | ~3 seconds for a 128 GB card |
| **Deep Probe** | Samples multiple slices across the file (header, interior sections, and trailer). | High-resolution RAW bursts and large video files where interior integrity matters. | Seconds to tens of seconds |
| **Full** | Reads every single byte sequentially to guarantee bit-for-bit parity. | Archival workflows, mission-critical commercial projects, or suspect memory cards. | Limited only by card reader read speed |

### Checking what is really on the drive

Two things can keep a check from reading a file from the drive itself:

- **Memory**: your operating system keeps recently copied or opened files in memory, and a check may read them from there.
- **Stored hashes**: ParityProof saves the hash of each file it reads. A later check in the same mode reuses it if the file's size and modified time are unchanged.

To make a Full check read the drive, eject and reconnect the drive **before the first Full check** of those files.

---

## Your Settings

ParityProof remembers your backups, the check mode, the file filter, the duplicate option, the text size, the columns, the panel widths and the window size and position. It never saves the card or a verdict: check the card again after each start.

- **Backups:** each one comes back with its name and whether it is turned on. Click the pencil to rename it. **Reset all preferences** keeps the backups. Click **✕** on a backup to forget it.
- **A backup is not connected:** its card says so. If you start a check or a copy, ParityProof asks first: connect it, or turn it off for this run.
- **Another drive is at the same path:** ParityProof asks before it uses it. It cannot tell for drives without an ID, such as network shares, and not in the Flatpak version. The tooltip of the path says so.

They are in `preferences.json` in the app's data folder: `%LOCALAPPDATA%\ParityProof` on Windows, `~/Library/Application Support/ParityProof` on macOS and `~/.local/share/ParityProof` on Linux. To go back to the defaults, click **Aa** at the top of the window, then **Reset all preferences**.

---

## Quick Start: 3 Simple Steps

1. **Select Source**: Choose your camera card or card reader drive. (ParityProof auto-detects newly inserted cards).
2. **Add Backup Destination(s)**: Select the folder(s) or external drive(s) where you transferred your photos.
3. **Check**: Click **Check backups** and read the verdict at the top. If a Quick or deeper check is green, you are safe to format!

---

## Supported Camera & Media Formats

ParityProof knows these formats. The file filter decides which of them are checked:

- **RAW Photos**: Canon (`.cr2`, `.cr3`, `.crw`), Sony (`.arw`, `.sr2`, `.srf`), Nikon (`.nef`, `.nrw`), Fujifilm (`.raf`), Adobe DNG (`.dng`), Panasonic Lumix (`.rw2`, `.raw`), Leica (`.rwl`), Olympus/OM System (`.orf`, `.ori`), Pentax (`.pef`), Samsung (`.srw`), GoPro (`.gpr`), Phase One (`.iiq`), Hasselblad (`.3fr`, `.fff`), Sigma (`.x3f`), Minolta (`.mrw`), Mamiya (`.mef`), Leaf (`.mos`), Epson (`.erf`), Kodak (`.dcr`, `.kdc`, `.k25`).
- **Standard Images**: JPEG (`.jpg`, `.jpeg`, `.jpe`), HEIC/HEIF (`.heic`, `.heif`, `.hif`), AVIF (`.avif`), TIFF (`.tif`, `.tiff`), PNG (`.png`), WebP (`.webp`), GIF (`.gif`), BMP (`.bmp`), 3D (`.mpo`), Insta360 (`.insp`).
- **Video Media**: MP4 (`.mp4`, `.m4v`), QuickTime (`.mov`), MXF (`.mxf`), Blackmagic RAW (`.braw`), RED RAW (`.r3d`), Canon Cinema RAW (`.crm`, `.rmf`), Nikon N-RAW (`.nev`), ARRI RAW (`.ari`, `.arx`), Z CAM (`.zraw`), Kinefinity (`.krw`), Phantom (`.cine`), Magic Lantern (`.mlv`), AVCHD and transport streams (`.mts`, `.m2ts`, `.m2t`, `.ts`), DV (`.dv`), MPEG (`.mpg`, `.mpeg`, `.mod`, `.tod`, `.vob`), 3GP (`.3gp`, `.3g2`), AVI (`.avi`), Windows Media (`.wmv`), Insta360 (`.insv`), GoPro (`.360`).
- **Audio**: Voice memos and separate sound tracks (`.wav`).
- **Workflow Sidecars**: Lightroom/Capture One metadata sidecars (`.xmp`), iPhone edits (`.aae`), camera thumbnails (`.thm`), camera proxies (`.lrv`, `.lrf`), and subtitles or flight data (`.srt`).

---

## Screenshots

![ParityProof User Interface](resources/screenshots/UI_screenshots_1.png)

## Technical Highlights (Under the Hood)

For DITs, systems engineers, and technical creators who want to know how ParityProof delivers its speed:

- **NativeAOT Compiled**: Built with C# (.NET 10) and compiled ahead-of-time into a standalone native binary. Starts up in under 50 ms with a memory footprint under 50 MB.
- **Hardware-Accelerated Hashing**: Uses SIMD-accelerated `XxHash3` with 128-bit instructions (SSE on Intel and AMD, Neon on ARM). One core of an Intel Core i7-13700KF hashes about 35 GB/s, so the drive sets the pace, not the processor.
- **Read-Back After Copying**: After ParityProof copies a file, it flushes the file to the drive, then reads its first and last 64 KB back and compares them with the original. This read bypasses or clears the operating system's file cache where the drive allows it (`FILE_FLAG_NO_BUFFERING` on Windows, `posix_fadvise` on Linux, `msync` on macOS). Verification runs can use the cache: see [Checking what is really on the drive](#checking-what-is-really-on-the-drive).
- **Persistent SQLite Index**: Caches backup directory file signatures so repeat scans against multi-terabyte drives execute almost instantly.
- **Dark and Light Themes**: Built with Avalonia UI in neutral gray, like professional creative suites such as DaVinci Resolve and Lightroom. The app follows the theme of your system, or you choose one in the `Aa` menu.

---

## Downloads & Platforms

ParityProof is available as a standalone desktop application for **macOS**, **Windows**, and **Linux**:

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

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to build, test and add window tests.

---

## License

ParityProof is open source under the [MIT License](LICENSE).
