# 媒体回归

在 Windows x64 仓库根目录用 PowerShell 运行，要求 .NET 10 SDK。首次运行先准备 FFmpeg。

```powershell
& .\build\Get-FFmpeg.ps1
dotnet run -c Release --project .\tests\MediaSmoke\MediaSmoke.csproj
dotnet run -c Release --project .\tests\MediaSmoke\MediaSmoke.csproj -- --stress
```

如果使用仓库内的开发 SDK，将 `dotnet` 换成 `& .\.tools\dotnet\dotnet.exe`。每条测试命令独立运行，退出码 0 表示通过。

用 `--speech-audio` 单独验证语音输入、混音进度、分段进度与取消。可选的 `--speech-progress <本地模型路径> <中文口播视频路径>` 使用本地 Whisper 模型和一段超过 3 秒的合成中文口播，在临时目录混出中间间隔 3 秒的双段音频，验证识别进度、取消和纯静音输入。此项不下载模型，不修改输入文件。

通过 `--video-pipe` 可单独运行视频管道的读写比对、取消、像素所有权和小窗缓存回归。`--decode-benchmark` 测量 4K60 解码首帧、之后 89 帧的耗时和重新读取的全帧哈希。`--studio-benchmark` 连续导出同一段带音频和动画的 3 秒成片三次，默认 1080p 软件编码，可加 `--uhd` 切换到 4K 源及 4K 输出，加 `--hardware` 以硬件优先。预览实测使用独立的 `UiSmoke --preview-4k`，详见[治理记录](../../docs/GOVERNANCE.md)。

测试在独立临时目录生成合成视频与正弦波，结束时清理。普通模式覆盖探测、缩略图、波形、连续播放与反向跳播的帧哈希、可变帧率、剪切变速、混音、语音输入、MP4、GIF、取消和原片保护。预览与导出的一致性采用相同时间点的合成图与解码后的 H.264 图像计算 RGB 通道平均绝对误差，阈值为 9/255。自动编码可在硬件不可用时回退到软件。

`--stress` 额外验证 1080p60 素材按 1280 像素宽度连续读取与跳播，并以软件编码导出 5 分钟的 640 × 360、30 fps 视频。控制台报告的解码耗时不含 WPF 呈现，峰值工作集仅统计测试宿主，不含 FFmpeg 子进程或 GPU 显存。
