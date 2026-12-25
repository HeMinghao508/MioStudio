<h1 align="center">
  <a href="https://heminghao508.github.io/MioStudio-Website/"><img src="docs/mio.png" width="104" height="104" alt="MioStudio"></a>
  <br>
  MioStudio
</h1>

<p align="center">
  <strong>Create beautiful demo videos on Windows, too.</strong><br>
  An open-source screen recorder and video editor for Windows.<br>
  Zoom in on clicks automatically, then fine-tune the zooms, cursor and annotations.
</p>

<p align="center">
  <a href="https://github.com/HeMinghao508/MioStudio/releases/download/v0.7.70/MioStudio-0.7.70-win-x64-setup.exe"><strong>Windows installer</strong></a> ·
  <a href="https://github.com/HeMinghao508/MioStudio/releases/download/v0.7.70/MioStudio-0.7.70-win-x64-portable.zip"><strong>Portable ZIP</strong></a> ·
  <a href="https://heminghao508.github.io/MioStudio-Website/">Website</a> ·
  <a href="README.zh-CN.md">简体中文</a>
</p>

[![MioStudio plays the sample project with zooms and a spotlight in sync with the multitrack timeline](https://raw.githubusercontent.com/HeMinghao508/MioStudio-Website/62fa2b6a42105de771b1c077a9faf8be517e6e1d/assets/editor-loop-en.webp)](https://heminghao508.github.io/MioStudio-Website/)

<p align="center">
  <a href="https://heminghao508.github.io/MioStudio-Website/assets/showcase.mp4?v=b68b7fdc90f3">Watch the 60 fps export with sound</a> · <a href="https://heminghao508.github.io/MioStudio-Website/#updates">Glass Loupe demo</a> · <a href="https://github.com/HeMinghao508/MioStudio/releases/tag/v0.7.70">Release notes and checksums</a>
</p>

## What’s new in 0.7.70

- **Glass Loupe** glides between adjacent animated loupe clips. At rest, the lens gently breathes while the magnification stays steady.
- **Smoother auto zoom** starts at the first click and follows the cursor once it leaves the safe area.
- **Redesigned timeline and recording home** make clip duration, speed and trim handles easier to see. Open a project or video directly from the home screen’s title bar.
- **No padding by default** keeps the full frame in new recordings. Select **Add auto zoom** above the timeline to turn recorded clicks into camera moves. Undo them in one step.
- **Faster rendering** cuts 1080p loupe transition compositing time from 136.0 to 33.0 ms per frame. All 450 frames across two test sequences matched pixel for pixel.

<sub>The benchmark compares the same feature before and after optimization. Figures are the median of three warmed-up runs, measuring compositing time only.</sub>

## Try the sample

Select **Open sample** on the home screen. The 16.48-second spreadsheet walkthrough has four clips. Drag the spotlight a little earlier on the timeline and play it back. Watch the column light up just before the rectangle appears.

<details>
<summary>Watch the spotlight walkthrough · 16 seconds</summary>

![Adding a spotlight to a spreadsheet column in MioStudio, then moving the annotation on the timeline so the column lights up before the rectangle appears](https://raw.githubusercontent.com/HeMinghao508/MioStudio-Website/baacd1e328400cd019be9eeb6f7ab37ac2a13b08/assets/spotlight-loop.webp)

<p align="center">
  <strong>Spotlight a spreadsheet column</strong> · 16 seconds · <a href="https://heminghao508.github.io/MioStudio-Website/#editor">Watch step by step</a>
</p>

</details>

[![MioStudio with a screen recording in the preview, caption and speech tools, canvas settings and a multitrack timeline](docs/editor.png)](https://heminghao508.github.io/MioStudio-Website/)

To keep your own version, copy the entire `Tour` folder to a personal directory and edit the copy. See the [user guide (Chinese)](docs/USER_GUIDE.md) for more editing tips.

## From recording to export

- **Capture a display or window** at 30 or 60 fps with optional system audio, microphone and webcam. Minimize the recording controls to the taskbar and click the icon to bring them back.
- **Guide the viewer’s attention.** Generate zooms from clicks and adjust their timing and magnification. Smooth the pointer, show shortcuts or add arrows, spotlights and blur annotations.
- **Edit narration.** Find pauses with Silero VAD, preview the cuts and set how much space to leave between phrases. Generate captions locally with Whisper. Enable music ducking to lower the soundtrack while you speak.
- **Frame and export.** Change the aspect ratio, background, padding, camera inset and shadows. Lower the preview resolution without changing export resolution. Hardware encoding depends on the GPU and driver.

## Install 0.7.70

For **Windows 11 x64**. The interface supports English and Simplified Chinese, with light and dark themes. [Release notes and SHA-256 checksums](https://github.com/HeMinghao508/MioStudio/releases/tag/v0.7.70)

| Package | How to run | Default storage |
| --- | --- | --- |
| Installer | Run `MioStudio-0.7.70-win-x64-setup.exe` and launch MioStudio from the Start menu. | Settings in `%APPDATA%\MioStudio` and recordings in `%USERPROFILE%\Videos\MioStudio` |
| Portable | Extract all of `MioStudio-0.7.70-win-x64-portable.zip` to a writable folder. Keep `portable.flag` and run `MioStudio.exe`. | `UserData` next to the app, with recordings in `UserData\Videos` |

Both packages include the .NET 10 Desktop Runtime. **The first launch needs an internet connection for about 123 MB of components.** MioStudio fetches FFmpeg 9.1 and FFprobe from Gyan and the Visual C++ x64 runtime from Microsoft. It checks the SHA-256 hashes before loading the files. If the download fails, choose Retry. Once the components are verified, recording, editing and export work offline.

The installer edition caches these files in `%LOCALAPPDATA%\MioStudio\Components`. The portable edition uses `UserData\Components`. Choose a writable location. Windows media features and a working graphics driver are required. Speech models download separately on demand. Transcription and pause detection run locally.

**These builds are unsigned.** To check file integrity, run the command for your download in PowerShell and compare the full hash with the matching entry in `SHA256SUMS.txt` from the same release.

```powershell
Get-FileHash -Algorithm SHA256 .\MioStudio-0.7.70-win-x64-setup.exe
Get-FileHash -Algorithm SHA256 .\MioStudio-0.7.70-win-x64-portable.zip
```

## Saving and sharing

- A `.miostudio` project stores edits and references to media. Keep the recording, `.miopointer` track, microphone audio, webcam video and imported assets together. **Save As** does not copy these files. Export from the editor to share the finished video.
- **Pause recording before entering passwords.** By default, MioStudio stores the names of common shortcuts and the timing of ordinary keystrokes. Showing all keys records additional key names and stays enabled across sessions until you turn it off. Hiding the overlay, trimming or blurring a clip leaves the source files intact.
- Share the original portable ZIP to keep your own data private. When [reporting an issue](https://github.com/HeMinghao508/MioStudio/issues), include the app and Windows versions, steps to reproduce and the expected result. Remove personal paths, device identifiers and sensitive details from screenshots.

## Build from source

On Windows 11 x64, install PowerShell 7, the .NET 10 SDK and the Visual C++ v14 x64 runtime. Enable Windows media features. Run these commands from the repository root.

```powershell
& ./build/Get-FFmpeg.ps1
dotnet restore src/MioStudio --locked-mode
dotnet build src/MioStudio -c Release --no-restore
dotnet run --project src/MioStudio -c Release --no-build -- --portable
```

The development flag `--portable` keeps settings next to the app. Recordings still go to your Videos folder. Run `& ./build/Test.ps1 -Stress` for regression and stress tests. See the [build guide (Chinese)](docs/BUILD.md) for packaging and installation checks.

## License and assets

Copyright © 2026 He Mio. MioStudio’s own code is licensed under the [GNU General Public License, version 3 only](LICENSE) (`GPL-3.0-only`), without warranty. When distributing covered binaries or modified versions, provide the corresponding source and build scripts as required by the license.

He Mio permits use and redistribution of the M icon with this project and its derivatives and retains rights to the MioStudio name and trademarks. The author’s original wallpapers and interface sounds may be published, modified and redistributed with the project. See [third-party and asset notices](THIRD_PARTY.md) for the sample media, dependencies and models.
