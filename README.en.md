# MioStudio

[简体中文](README.md) · **English**　|　[Website](https://heminghao508.github.io/MioStudio-Website/en/) · [Windows releases](https://github.com/HeMinghao508/MioStudio/releases) · [User guide (Chinese)](docs/USER_GUIDE.md) · [Build guide (Chinese)](docs/BUILD.md)

MioStudio is a screen recorder and video editor for **Windows 11 x64**. Record a walkthrough, then decide where to zoom, how the pointer moves and how long to pause between sentences. Export the finished walkthrough as an MP4 or GIF. The interface supports English and Simplified Chinese, with light and dark themes.

[![MioStudio with a screen recording in the preview, caption and speech tools, canvas settings and a multitrack timeline](docs/editor.png)](https://heminghao508.github.io/MioStudio-Website/en/)

## Try the sample

Select **Open sample** on the home screen. The 16.48-second spreadsheet walkthrough has four clips. Drag the edge of a zoom on the timeline to keep the menu in view longer. Select the spotlight, resize the highlighted area, then play the sequence to see how the two edits work together. To keep your own version, copy the entire `Tour` folder to a personal directory and edit the copy.

## From recording to export

- **Capture a display or window** at 30 or 60 fps with optional system audio, microphone and webcam. Minimize the recording controls to the taskbar and click the icon to bring them back.
- **Guide the viewer’s attention.** Generate zooms from clicks and adjust their timing and magnification. Smooth the pointer, show shortcuts or add arrows, spotlights and blur annotations.
- **Edit narration.** Find pauses with Silero VAD, preview the cuts and set how much space to leave between phrases. Generate captions locally with Whisper. Enable music ducking to lower the soundtrack while you speak.
- **Frame and export.** Change the aspect ratio, background, padding, camera inset and shadows. Lower the preview resolution without changing export resolution. Hardware encoding depends on the GPU and driver.

## Install 0.7.69

| Package | How to run | Default storage |
| --- | --- | --- |
| Installer | Run `MioStudio-0.7.69-win-x64-setup.exe` and launch MioStudio from the Start menu. | Settings in `%APPDATA%\MioStudio` and recordings in `%USERPROFILE%\Videos\MioStudio` |
| Portable | Extract all of `MioStudio-0.7.69-win-x64-portable.zip` to a writable folder. Keep `portable.flag` and run `MioStudio.exe`. | `UserData` next to the app, with recordings in `UserData\Videos` |

Both packages include the .NET 10 Desktop Runtime. **The first launch needs an internet connection for about 123 MB of components.** MioStudio fetches FFmpeg 9.1 and FFprobe from Gyan and the Visual C++ x64 runtime from Microsoft. It checks the SHA-256 hashes before loading the files. If the download fails, choose Retry. Once the components are verified, recording, editing and export work offline.

The installer edition caches these files in `%LOCALAPPDATA%\MioStudio\Components`. The portable edition uses `UserData\Components`. Choose a writable location. Windows media features and a working graphics driver are required. Speech models download separately on demand. Transcription and pause detection run locally.

**These builds are unsigned.** To check file integrity, run the command for your download in PowerShell and compare the full hash with the matching entry in `SHA256SUMS.txt` from the same release.

```powershell
Get-FileHash -Algorithm SHA256 .\MioStudio-0.7.69-win-x64-setup.exe
Get-FileHash -Algorithm SHA256 .\MioStudio-0.7.69-win-x64-portable.zip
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
