# Windows x64 构建与发布

从源码根目录运行。建议使用 Windows 11 x64、PowerShell 7.4 或更新版本、.NET SDK 10.0.405（本次验证的桌面运行时为 10.0.16）、系统媒体功能和 `curl.exe`。WPF 与窗口采集测试需要交互式桌面。开发机应安装 Microsoft Visual C++ v14 x64 运行库。使用 Windows N 时需准备对应的媒体功能包。无需 Python、Node、系统 FFmpeg 或管理员权限。

## 干净构建

将源码包完整解压到空目录。脚本优先使用 `.tools/dotnet/dotnet.exe`，否则使用 PATH 中的 SDK。以下示例使用 PATH。首次还原需要访问 NuGet.org、Gyan 的 FFmpeg 归档，打包还需访问 Microsoft 下载服务和 Inno Setup 发布页。

```powershell
dotnet --info
& ./build/Get-FFmpeg.ps1
dotnet restore src/MioStudio --locked-mode
dotnet build src/MioStudio -c Release --no-restore -warnaserror
dotnet package list --project src/MioStudio/MioStudio.csproj --vulnerable --include-transitive --no-restore
dotnet run --project src/MioStudio -c Release --no-build -- --portable
```

开发参数 `--portable` 将设置放在程序旁，录制仍沿用用户视频目录。便携 ZIP 中的空标记 `portable.flag` 进一步将录制隔离到 `UserData/Videos`。可选开发启动器通过 `& ./build/Launcher.ps1` 生成，仅用于本地开发。仓库内的多尺寸 `MioStudio.ico` 同时用于程序、窗口和安装器。要替换图标，可以运行 `dotnet run --project build/Icon -c Release -- <PNG路径>`。

依赖版本在 `src/MioStudio/Directory.Packages.props` 维护。变更后用 `dotnet restore src/MioStudio --force-evaluate` 显式更新锁文件，审查差异、传递依赖和许可，再恢复锁定构建。不要为绕过哈希失败关闭校验。缓存损坏时在新的空目录中重新执行准备脚本。

## 验证

```powershell
& ./build/Test.ps1 -Capture -Stress -ExportTour
& ./build/Test-SpeechCut.ps1
```

第一条包含核心、时间轴、渲染、采集、媒体与 UI 回归，另会打开唯一随包示例并实际导出。录制测试只捕获生成窗口，使用合成信号。第二条需要本地简体中文桌面语音，首次下载并校验 Silero 模型，或通过 `-ModelFile` 指定已下载的模型。不要为常规回归启用真实设备开关。测试会创建临时窗口，请避免同时操作桌面或并行运行多组 UI 测试。

11 秒合成工程由 `tests/StudioTour` 在 `.tools/fixtures` 中按需生成，用于固定时序回归。测试配置、日志和导出留在 `.tools` 或 `artifacts`。实际分发的示例仅来自 `assets/Tour`。不要用录制目录、用户配置目录或已运行过的便携目录做发布输入。

```powershell
dotnet run --project tests/CoreTests -c Release
dotnet run --project tests/UiSmoke -c Release -- --sample-project
dotnet run --project tests/UiSmoke -c Release -- --feedback
dotnet run --project tests/MediaSmoke -c Release -- --stress
dotnet run --project tests/RenderingTests -c Release -- --motion-benchmark
```

## 制作候选包

版本以 `src/MioStudio/MioStudio.csproj` 为准。发版时同步更新 `app.manifest` 和 README。以下操作仅生成本地文件，不会联网发布。使用新输出目录，同名结果不会被覆盖。

```powershell
$dest = Join-Path $PWD 'artifacts/candidate'
& ./build/Export-Source.ps1 -OutputDirectory $dest
& ./build/Publish.ps1 -OutputDirectory $dest -Installer
$version = ([xml](Get-Content src/MioStudio/MioStudio.csproj -Raw)).Project.PropertyGroup.Version
$app = Join-Path $dest "MioStudio-$version-win-x64"
& ./build/Verify-Distribution.ps1 -Directory $app
& ./build/Installer/Test-Installer.ps1 -Installer "$app-setup.exe" -Directory $app -TestRoot "$PWD/.tools/setup-test"
```

- `Export-Source.ps1` 仅归档 `build/SourceFiles.txt` 中列出的文件。对新增源文件先审查内容，再按仓库相对路径更新清单。禁止纳入个人媒体、密钥、模型、开发记录或网站录屏。
- `Publish.ps1` 生成 x64 自包含目录、便携 ZIP 和 SHA-256 校验值。`-SkipZip` 跳过 ZIP，`-Installer` 使用固定哈希的 Inno Setup 7.1.1 额外生成当前用户安装器。工具在本地便携解压。安装目录没有便携标记，不能用这个目录代替便携 ZIP。
- 安装测试仅供干净的测试账户使用。它临时写入当前用户卸载项，拒绝覆盖已安装版本或非空目录，在新的中文路径安装、校验所有文件、卸载并核对三个模拟个人文件。测试过程中保持其他实例原状。
- 用 `Get-FileHash -Algorithm SHA256 -LiteralPath <文件路径>` 复核哈希。发布前在干净的 Windows 11 x64 环境中复查安装、解压、更新、打开示例、录屏、保存、导出和卸载。签名会改变哈希，签名完成后应重新打包、测试并生成摘要。

## 公开之前

核对 [许可](../LICENSE) 和 [第三方与素材声明](../THIRD_PARTY.md)。整理与二进制对应的完整源码、依赖源码及构建材料，核实 VC++ 运行库再分发资格、原生依赖的许可条件和示例内第三方内容权利。源码 ZIP 仅含本项目的源码与资源。FFmpeg 的上游链接、下载脚本和摘要不能单独证明对应源码已完整提供。

默认源码包不包含单独维护的官网、Pages 工作流、原始设计文件、个人录制、自动恢复目录或构建缓存。首次推送前请核对 Git 暂存清单和历史。公开报告只应包含汇总结果，保留带本机路径的详细日志供本地核查。
