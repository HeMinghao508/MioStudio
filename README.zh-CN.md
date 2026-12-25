<h1 align="center">
  <a href="https://heminghao508.github.io/MioStudio-Website/zh.html"><img src="docs/mio.png" width="104" height="104" alt="MioStudio"></a>
  <br>
  MioStudio
</h1>

<p align="center">
  <strong>Windows 也能做出精美的演示视频</strong><br>
  Windows 开源录屏与视频编辑器。镜头跟随点击，录完再调整缩放、光标和标注。
</p>

<p align="center">
  <a href="https://github.com/HeMinghao508/MioStudio/releases/download/v0.7.70/MioStudio-0.7.70-win-x64-setup.exe"><strong>Windows 安装版</strong></a> ·
  <a href="https://github.com/HeMinghao508/MioStudio/releases/download/v0.7.70/MioStudio-0.7.70-win-x64-portable.zip"><strong>便携版 ZIP</strong></a> ·
  <a href="https://heminghao508.github.io/MioStudio-Website/zh.html">官网</a> ·
  <a href="README.md">English</a>
</p>

[![MioStudio 编辑器播放示例工程，预览中的镜头缩放和聚光灯与下方多轨时间轴同步](https://raw.githubusercontent.com/HeMinghao508/MioStudio-Website/62fa2b6a42105de771b1c077a9faf8be517e6e1d/assets/editor-loop-zh.webp)](https://heminghao508.github.io/MioStudio-Website/zh.html)

<p align="center">
  <a href="https://heminghao508.github.io/MioStudio-Website/assets/showcase.mp4?v=b68b7fdc90f3">观看 60 帧有声成片</a> · <a href="https://heminghao508.github.io/MioStudio-Website/zh.html#updates">玻璃放大镜演示</a> · <a href="https://github.com/HeMinghao508/MioStudio/releases/tag/v0.7.70">版本说明与校验文件</a>
</p>

## 0.7.70 更新日志

- **玻璃放大镜**　把两段「玻璃放大」标注首尾相接，镜片会平滑移到下一处。停留时，镜片轻轻呼吸，放大倍率保持稳定。
- **自动运镜**　镜头从首次点击处推近，光标移出安全区后再平滑跟随。
- **时间轴与录制首页**　片段时长、倍速和修剪手柄更醒目。在录制首页的标题栏就能打开工程或视频。
- **默认无留白**　新录屏从完整画面开始。点击时间轴上方的「添加自动运镜」，按录制时的点击生成镜头，支持一步撤销。
- **渲染提速**　1080p 玻璃放大转场的平均合成耗时从每帧 136.0 毫秒降至 33.0 毫秒。两段测试共 450 帧，优化前后逐像素一致。

<sub>性能数据来自同一开发版本中玻璃放大优化前后的对照，取三轮预热后每帧平均耗时的中位数，仅衡量画面合成。</sub>

## 用示例试一遍

在 MioStudio 首页点击 **打开示例工程**。这段 16.48 秒的表格操作由四个片段组成。试着把时间轴上的「聚光灯」往前拖一点，再回放。先照亮一列，稍后让矩形框出现，看看两者怎样配合。

<details>
<summary>展开聚光灯操作演示 · 16 秒</summary>

![在 MioStudio 中给表格的一列添加聚光灯，再拖动时间轴上的标注片段，让光圈先于矩形框出现](https://raw.githubusercontent.com/HeMinghao508/MioStudio-Website/baacd1e328400cd019be9eeb6f7ab37ac2a13b08/assets/spotlight-loop.webp)

<p align="center">
  <strong>用聚光灯突出表格中的一列</strong> · 16 秒 · <a href="https://heminghao508.github.io/MioStudio-Website/zh.html#editor">在官网分步观看</a>
</p>

</details>

[![MioStudio 编辑器，左侧为字幕和口播工具，中间是录屏预览，右侧为画布与背景设置，下方是多轨时间轴](https://raw.githubusercontent.com/HeMinghao508/MioStudio-Website/62fa2b6a42105de771b1c077a9faf8be517e6e1d/assets/editor-zh-1568.webp)](https://heminghao508.github.io/MioStudio-Website/zh.html)

要保留自己的版本，请先将整个 `Tour` 文件夹复制到个人目录，再打开副本编辑。更多操作见[使用指南](docs/USER_GUIDE.md)。

## 从录制到成片

- **录制屏幕或窗口**　选择 30 或 60 fps，按需同时录制系统声音、麦克风和摄像头。录制控制窗可最小化到任务栏，点击图标即可恢复。
- **引导观众视线**　按点击生成缩放镜头，手动调整倍率和时长。调节光标平滑度，用快捷键提示、箭头、聚光灯或模糊标注讲清每一步。
- **剪辑口播**　用 Silero VAD 查找停顿，试听剪口并调整保留间隔。Whisper 可在本地生成字幕。开启配乐避让，说话时背景音乐会自动降低音量。
- **调整画幅与导出**　更换背景，调整留白、小窗和阴影。预览分辨率与导出设置相互独立，降低预览分辨率不会降低成片分辨率。硬件编码支持取决于显卡和驱动。

## 安装 0.7.70

适用于 **Windows 11 x64**，支持简体中文、英文和深浅两套主题。[查看版本说明与 SHA-256 校验文件](https://github.com/HeMinghao508/MioStudio/releases/tag/v0.7.70)

| 版本 | 使用方法 | 默认数据位置 |
| --- | --- | --- |
| 安装版 | 运行 `MioStudio-0.7.70-win-x64-setup.exe`，从开始菜单启动 | 设置位于 `%APPDATA%\MioStudio`，录制位于 `%USERPROFILE%\Videos\MioStudio` |
| 便携版 | 将 `MioStudio-0.7.70-win-x64-portable.zip` 完整解压到可写目录，保留 `portable.flag`，运行 `MioStudio.exe` | 程序旁的 `UserData`，录制位于 `UserData\Videos` |

两个版本均包含 .NET 10 桌面运行时。**首次启动需要联网下载约 123 MB**。MioStudio 从 Gyan 获取 FFmpeg 9.1 和 FFprobe，从 Microsoft 获取 Visual C++ x64 运行库，逐一校验 SHA-256 后加载。下载失败时可重试。组件完整时可离线录制、编辑和导出。

安装版的组件保存在 `%LOCALAPPDATA%\MioStudio\Components`，便携版保存在 `UserData\Components`。请使用有写入权限的目录。需要 Windows 桌面、系统媒体功能和可用的显卡驱动。语音模型另行按需下载，转写和停顿检测在本机运行。

**本版文件未做发布者数字签名。** 在下载目录用 PowerShell 运行下方命令，将结果与同一版本 `SHA256SUMS.txt` 中对应文件的值逐位核对。校验值用于检查文件完整性。

```powershell
Get-FileHash -Algorithm SHA256 .\MioStudio-0.7.70-win-x64-setup.exe
Get-FileHash -Algorithm SHA256 .\MioStudio-0.7.70-win-x64-portable.zip
```

## 保存与分享

- `.miostudio` 保存剪辑参数和素材引用。请一起保留录屏、`.miopointer` 轨迹、麦克风音轨、摄像头视频和外部素材。另存工程不会复制这些文件。要分享成片，请从编辑器导出。
- **输入密码前请暂停录制。** 默认会保存常用快捷键的键名及普通按键时序。「显示所有按键」会额外记录键名，并在下次录制时沿用。隐藏按键、裁切画面或加模糊层都不会清除原始素材中的信息。
- 分享便携版时请使用原始压缩包。提交[问题反馈](https://github.com/HeMinghao508/MioStudio/issues)时，请提供应用版本、Windows 版本、复现步骤和预期结果，先移除路径、设备标识及截图中的个人信息。

## 从源码运行

在 Windows 11 x64 上准备 PowerShell 7、.NET 10 SDK、Visual C++ v14 x64 运行库及系统媒体功能。在仓库根目录执行以下命令。

```powershell
& ./build/Get-FFmpeg.ps1
dotnet restore src/MioStudio --locked-mode
dotnet build src/MioStudio -c Release --no-restore
dotnet run --project src/MioStudio -c Release --no-build -- --portable
```

开发参数 `--portable` 将设置放在程序旁，录制仍使用用户视频目录。[构建指南](docs/BUILD.md)介绍锁定依赖、运行回归测试、打包及安装卸载验证。

## 许可与素材

Copyright © 2026 He Mio。MioStudio 自有代码采用 [GNU GPL 第 3 版](LICENSE)（`GPL-3.0-only`），按现状提供，不作担保。分发受该协议约束的二进制或修改版时，请按协议提供对应源码和构建脚本。

He Mio 允许本项目及衍生版本使用和再分发 M 图标，保留 MioStudio 名称和商标权。作者原创的壁纸和操作音效允许随项目公开、修改与再分发。示例素材、第三方组件及模型的来源和分发条件见[第三方与素材声明](THIRD_PARTY.md)。
