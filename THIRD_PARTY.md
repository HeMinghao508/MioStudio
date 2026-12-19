# MioStudio 第三方组件说明

本清单对应 Windows x64 构建。MioStudio 自有代码适用 [GPL-3.0-only](LICENSE)。第三方组件保留各自的许可和版权声明。品牌图标、壁纸和操作音效的独立授权见文末。

应用的 NuGet 直接依赖、传递依赖、解析版本和内容哈希记录在 `src/MioStudio/packages.lock.json`。下表涵盖其中 9 个直接依赖和 7 个传递依赖，同一包在不同目标下仅计一次。随构建保留 `licenses/` 中的原文与声明，包括 [MIT 条款](https://opensource.org/license/mit)要求保留的版权及许可声明。

## NuGet 与原生组件

| 组件 | 版本 | 用途 | 许可证及随附声明 |
| --- | --- | --- | --- |
| [ScreenRecorderLib](https://www.nuget.org/packages/ScreenRecorderLib/7.0.1) | 7.0.1 | Windows 屏幕与窗口录制 | MIT · [原文](licenses/ScreenRecorderLib.txt) · [fifo_map 与着色器声明](licenses/ScreenRecorderLib-THIRD-PARTY-NOTICES.txt) |
| [TerraFX.Interop.Windows](https://github.com/terrafx/terrafx.interop.windows/tree/7d3e679e74be9da3584b4d4c4689e10422cc485f) | 10.0.26100.6 | DXGI、Direct3D 11 和 Windows 系统着色器编译器的托管绑定 | MIT · [原文](licenses/TerraFX.txt) |
| [SkiaSharp](https://github.com/mono/SkiaSharp/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5)、SkiaSharp.NativeAssets.Win32、SkiaSharp.NativeAssets.macOS | 3.119.4 | 预览与导出的图形合成 | MIT · [原文](licenses/SkiaSharp.txt) · [原生组件声明](licenses/SkiaSharp-THIRD-PARTY-NOTICES.txt) |
| [NAudio.WinMM、NAudio.Wasapi、NAudio.Core](https://github.com/naudio/NAudio/tree/v2.2.1) | 2.2.1 | Windows 音频输出、电平监测与麦克风分轨采集 | MIT · [原文](licenses/NAudio.txt) |
| [NWaves](https://www.nuget.org/packages/NWaves/0.9.6) | 0.9.6 | 本地人声美化的均衡滤波与包络检测 | MIT · [原文](licenses/NWaves.txt) |
| [Microsoft.ML.OnnxRuntime、Microsoft.ML.OnnxRuntime.Managed](https://github.com/microsoft/onnxruntime/tree/fab30a46491a40f5e4c968b80e8a59acbbb91b53) | 1.32.0 | 智能口播剪辑的本地 CPU 推理 | MIT · [原文](licenses/ONNXRuntime.txt) · [第三方声明](licenses/ONNXRuntime-THIRD-PARTY-NOTICES.txt) |
| [System.Numerics.Tensors](https://www.nuget.org/packages/System.Numerics.Tensors/9.0.0) | 9.0.0 | ONNX Runtime 托管接口的传递依赖 | MIT · [原文](licenses/System.Numerics.Tensors.txt) · [第三方声明](licenses/System.Numerics.Tensors-THIRD-PARTY-NOTICES.txt) |
| [Whisper.net、Whisper.net.Runtime、Whisper.net.Runtime.Metal](https://github.com/sandrohanea/whisper.net/tree/98278acc38ae23590cdfa9859f78f089abae52a7) | 1.9.1 | 本地语音识别接口与运行库 | MIT · [原文](licenses/Whisper.net.txt) |
| [whisper.cpp 与 ggml](https://github.com/ggml-org/whisper.cpp/tree/f24588a272ae8e23280d9c220536437164e6ed28) | Whisper.net 1.9.1 对应源版本 | 本地 CPU 推理 | MIT · [原文](licenses/whisper.cpp.txt) |
| [YaRN](https://github.com/jquesnelle/yarn/blob/995db5b575e75230b3384d658f8b944c9662f775/LICENSE) | [ggml CPU 源文件](https://github.com/ggml-org/whisper.cpp/blob/f24588a272ae8e23280d9c220536437164e6ed28/ggml/src/ggml-cpu/ops.cpp#L5280-L5282)标注的上游实现 | ggml 中的旋转位置编码 | MIT · [原文](licenses/YaRN.txt) |
| [Microsoft.Extensions.AI.Abstractions](https://github.com/dotnet/extensions/tree/7c82ecb60925d76e53b65e290a33bef46f285cae) | 10.2.0 | Whisper.net 传递依赖 | MIT · [原文](licenses/Microsoft.Extensions.txt) |

锁文件列出了上游包自动引入的 macOS 和 Metal 依赖。Windows x64 使用 Win32 图形库和 CPU 推理库。Whisper.net 绑定的原生版本可通过[其子模块记录](https://github.com/sandrohanea/whisper.net/tree/98278acc38ae23590cdfa9859f78f089abae52a7)核对。ScreenRecorderLib 还依赖 Windows Media Foundation 和 Microsoft Visual C++ x64 运行库，详见[上游环境要求](https://github.com/sskodje/ScreenRecorderLib#readme)。

ScreenRecorderLib 的原生代码还使用 [Niels Lohmann 的 fifo_map](https://github.com/sskodje/ScreenRecorderLib/blob/646383234187efd3854e6b1069612b80c3ab9981/ScreenRecorderLibNative/fifo_map.h)。随附声明摘自 7.0.1 对应源码，保留其完整 MIT 条款以及 [PixelShader](https://github.com/sskodje/ScreenRecorderLib/blob/646383234187efd3854e6b1069612b80c3ab9981/ScreenRecorderLibNative/PixelShader.hlsl) 和 [VertexShader](https://github.com/sskodje/ScreenRecorderLib/blob/646383234187efd3854e6b1069612b80c3ab9981/ScreenRecorderLibNative/VertexShader.hlsl) 文件头中的微软版权和免责说明。

### 发布二进制前的兼容性核对

16 个 NuGet 包的顶层许可均为 MIT。保留其许可和版权声明符合 [GPLv3 第 7(b) 项](https://opensource.org/license/gpl-3.0)允许的声明要求。原生库内部组件各有条款，核对应以实际发布的 Windows x64 构建为准。

- **SkiaSharp 与 Adobe DNG SDK**。上游 [Windows 构建配置](https://github.com/mono/SkiaSharp/blob/f568ac94dd768ef9a2f593537cfde2dd0d348ef5/native/windows/build.cake)启用了 `skia_use_dng_sdk`。[Skia 依赖记录](https://github.com/mono/skia/blob/7dbfc07dd33181f84e0958afb7ee805c6c769f0b/DEPS)固定了 [DNG SDK 源码及许可](https://android.googlesource.com/platform/external/dng_sdk/+/c8d0c9b1d16bfda56f15165d39e0ffa360a11123/)。随附的 SkiaSharp 声明中，DNG SDK 协议第 5 条对商业产品分发提出赔偿要求，范围与 GPLv3 第 7(f) 项的表述有差异。公开提供二进制前应核实兼容性或取得适用授权。若改为自行构建无该依赖的原生库，应重新验证图像导入、预览和导出。
- **ONNX Runtime 与 Eigen**。获取 Eigen 源码时，使用上游[版本清单](https://github.com/microsoft/onnxruntime/blob/fab30a46491a40f5e4c968b80e8a59acbbb91b53/cmake/deps.txt)指定的 [Eigen 5.0.1 源码](https://github.com/eigen-mirror/eigen/tree/bc3b39870ecb690a623a3f49149a358b95c5781d)，按[构建配置](https://github.com/microsoft/onnxruntime/blob/fab30a46491a40f5e4c968b80e8a59acbbb91b53/cmake/external/eigen.cmake)依次应用 [s390x 补丁](https://github.com/microsoft/onnxruntime/blob/fab30a46491a40f5e4c968b80e8a59acbbb91b53/cmake/patches/eigen/s390x-build-werror.patch)及 [SSE2 补丁](https://github.com/microsoft/onnxruntime/blob/fab30a46491a40f5e4c968b80e8a59acbbb91b53/cmake/patches/eigen/sse2-pcmp-lt-int64-sign.patch)。分发者应确保 [MPL 2.0 第 3 节](https://www.mozilla.org/en-US/MPL/2.0/)涵盖的源码可获得，并告知接收者获取方式。
- **对应源码**。发布 GPLv3 程序的二进制时，按第 1、6 节准备与其匹配的源码、构建和安装脚本、所需非系统依赖的源码及修改。应按实际用途核对系统库例外。NuGet 锁文件、包哈希和上游首页链接本身不足以证明对应源码完整。

## 按需下载的模型

安装版和便携版均不内置权重。应用仅在需要时下载模型，在用户配置的 `Models` 目录中保存，并按 `src/MioStudio/Transcription/SpeechModel.cs` 中的长度与 SHA-256 校验。语音处理在本机运行。

| 模型及固定来源 | 用途 | 字节数 | SHA-256 |
| --- | --- | ---: | --- |
| [Whisper Tiny](https://huggingface.co/ggerganov/whisper.cpp/blob/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-tiny.bin) | 本地字幕 | 77,691,713 | `be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21` |
| [Whisper Small](https://huggingface.co/ggerganov/whisper.cpp/blob/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-small.bin) | 本地字幕 | 487,601,967 | `1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b` |
| [Silero VAD v6.3，16 kHz ONNX](https://github.com/snakers4/silero-vad/blob/63d4a2a7bfce8cd9bb39ed8fa0afcb5236d73e01/src/silero_vad/data/silero_vad_16k_op15.onnx) | 智能口播剪辑、配乐自动避让人声 | 1,250,932 | `59892301a48e373121ff29ef512598b4e5ff7ebba1a461e05d490fb3c21b354b` |

[Whisper 模型仓库](https://huggingface.co/ggerganov/whisper.cpp)标注 MIT。保留 [OpenAI Whisper 许可原文](licenses/OpenAI-Whisper.txt)（[上游版本](https://github.com/openai/whisper/blob/86098128c0b4f24f0e2aa2994de830614b474227/LICENSE)）和 [Silero Team 的 MIT 许可](licenses/Silero-VAD.txt)。自行导入的模型以相应来源条款为准。若改为镜像或随包分发，请重新核对实际权重版本及随附声明。

## Windows 桌面运行时

应用以 [Microsoft .NET 10 Windows Desktop](https://dotnet.microsoft.com/download/dotnet/10.0) 为目标。本次核对的工具链为 SDK 10.0.405，Windows x64 运行时为 10.0.16。

- 自包含发布使用 [Microsoft.NETCore.App.Runtime.win-x64](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.win-x64/10.0.16) 和 [Microsoft.WindowsDesktop.App.Runtime.win-x64](https://www.nuget.org/packages/Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16)。两包中的 MIT 条款正文相同，随附[运行时许可原文](licenses/dotnet-runtime.txt)及 [Microsoft.NETCore.App 的第三方声明](licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt)。
- 本地 SDK 根目录中的 [Microsoft .NET Library 条款](licenses/dotnet.txt)和[第三方声明](licenses/dotnet-THIRD-PARTY-NOTICES.txt)单独保留。公开发布时无需附上完整开发工具目录。更新运行时后，请从实际使用的包重新核对许可证和第三方声明。

### Visual C++ 运行库

安装版和便携版均在首次运行时直接从 Microsoft 下载并校验 Microsoft Visual C++ 14.53.37101.0 x64 Release 运行库，来源为 Visual Studio 2026 18.13.2 stable 的 `Microsoft.VC.14.53.CRT.Redist.X64.base.vsix`。仅向版本化的用户组件缓存解出 `concrt140.dll`、`msvcp140.dll`、`msvcp140_1.dll`、`vcruntime140.dll`、`vcruntime140_1.dll` 和 `vcomp140.dll`。下载地址与压缩包和成员 SHA-256 见 `src/MioStudio/Media/RuntimeComponents.cs` 及开发用 `build/Get-VCRuntime.ps1`。采用[应用本地部署](https://learn.microsoft.com/en-us/cpp/windows/choosing-a-deployment-method?view=msvc-170)，更新时需一并维护。

**发行包不附带上述六个文件。** 如果自行改为对外提供含这些运行库的安装包或便携包，发布者应按实际获得的 [Visual Studio 许可](https://visualstudio.microsoft.com/license-terms/)及 [Visual Studio 2026 可分发文件清单](https://learn.microsoft.com/en-us/visualstudio/releases/2026/redistribution)确认授权资格，逐项核对未修改的 `VC/Redist` 运行库文件，并核实 GPLv3 第 1 节系统库例外的适用性。文件签名和哈希只能帮助验证来源与完整性。不要从系统目录复制 DLL 或分发调试运行库。

### 安装器

安装版使用 Jordan Russell 和 Martijn Laan 的 [Inno Setup 7.1.1](https://jrsoftware.org/inno-setup/downloads) 制作。保留安装器内的版权和网址，附上 [Inno Setup 许可原文](licenses/Inno-Setup.txt)（[上游版本](https://github.com/jrsoftware/issrc/blob/is-7_1_1/license.txt)）。编译器仅供构建使用，便携版不运行安装器。

## FFmpeg 与 FFprobe

首次运行发行版或开发时执行 `build/Get-FFmpeg.ps1`，从 [Gyan Windows builds](https://www.gyan.dev/ffmpeg/builds/) 获取 [FFmpeg 9.1 essentials 配套压缩包](https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip)，校验以下 SHA-256 后，仅解出未修改的 `ffmpeg.exe`、`ffprobe.exe`、`LICENSE`、`README.txt`，并写入 `SOURCE.txt`。

```text
b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd
```

开发用文件位于 `.tools/ffmpeg/`。发行版首次启动时将工具与许可存入用户组件缓存，安装版和便携版均不含这些文件。这两个工具作为独立命令行进程运行，经标准流传递帧、音频和元数据。应用不加载 FFmpeg 动态库。Gyan 将该静态构建标为 GPLv3，启用 libx264、libx265、libvpx 和 librubberband 等组件。完整许可证见本地组件缓存的 `ffmpeg/LICENSE`，编译选项、所含组件与来源见 `ffmpeg/README.txt`、`ffmpeg/SOURCE.txt` 和 [FFmpeg 对应源版本](https://github.com/FFmpeg/FFmpeg/commit/74e4393595)。

**如需另行分发 FFmpeg 二进制，请先核实对应源码。** 经检查，上述 ZIP 与本地构建均未提供完整对应源码。按 [GPLv3 第 1、6 节](https://opensource.org/license/gpl-3.0)，公开下载前需核对与二进制实际匹配的 FFmpeg 和相关非系统依赖源码、补丁、构建与安装脚本及各组件声明。采用第 6(d) 项时，应在二进制下载处清楚标明对应源码的等效免费获取方式，并确保其持续可用。仅附主仓库链接、编译配置或上游二进制下载地址无法覆盖这些材料。另请核对[上游对编解码器和专利的说明](https://ffmpeg.org/legal.html)与目标地区的要求。

源项目中的 `build/Verify-Distribution.ps1` 可用 `-FFmpegOnly` 检查工具的 SHA-256、来源记录和声明。默认模式会拒绝内含此组件的发行目录。它只检查文件完整性，不能证明对应源码已提供或素材已获公开授权。

## 素材与公开范围

以下品牌和素材授权依据项目作者 He Mio 的声明。壁纸、缩略图和操作音效嵌入程序，清点发行文件时也要核对程序集中的资源。

| 项目 | 来源和使用方式 | 授权及使用范围 |
| --- | --- | --- |
| 品牌图标 | 程序和安装器使用 `src/MioStudio/MioStudio.ico`，由作者提供的图像生成。构建无需原始 PNG。 | 作者允许 M 图标随本项目及衍生版本使用和再分发，保留名称及商标权。 |
| 内置壁纸 | He Mio 原创。`src/MioStudio/Assets/Wallpapers/` 中的 10 张 JPEG 和 `Thumbs/` 下的 10 张对应缩略图一并嵌入。 | 作者确认拥有完整权利，允许随项目公开、修改和再分发。 |
| 操作音效 | He Mio 原创。`assets/Sounds/` 中包含 classic、mechanical 两组鼠标按下与释放声，以及 keyboard-1 至 keyboard-4。共 8 个 48 kHz 单声道 16 位小端 PCM 文件。 | 作者确认拥有完整权利，允许随项目公开、修改和再分发。 |
| 快捷键及光标 | 快捷键显示与动效按作者原有设计适配。内置光标和工具图形由本项目绘制。 | 用户单独导入的图像和录制时捕获的应用光标应随工程另行核对。 |
| 可编辑示例 | 作者授权随源码和应用提供一个示例。`assets/Tour/` 仅收录 `示例工程.miostudio`、`示例工程.mp4`、`示例工程.miopointer`、`camera.png`、`cover.jpg`。保留成片所用画中画及编辑效果，排除个人路径、录制的键名和无关素材。 | 授权限于随项目提供演示所需内容。公开前还需核实画面内第三方应用界面、摄像头替代图及封面所涉权利。旧合成示例仅按需生成供测试使用，不随应用分发。 |
| 官网演示 | 官网使用单独的作者录制视频、导出画幅、倍速音视频、截图与品牌图。桌面应用无需这些内容。 | 单独核对录音、画面中出现的第三方界面、图标、壁纸、肖像和其他素材的授权与隐私。允许展示的内容也需确认能否随源码再分发。 |
| 字体 | 程序通过系统按名称使用 Microsoft YaHei UI、Segoe UI、Segoe Fluent Icons、Arial 和 Consolas 等字体。 | 当前资源目录不附带字体文件。将来若嵌入或捆绑字体，需另行核对字体条款。 |
