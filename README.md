# 听笺 · TingJian

Windows 离线实时语音转文字工具。X-ASR 负责边说边出字，Qwen3-ASR 0.6B 根据原始音频复听定稿。**只用 CPU 也能运行**，无需 API 密钥。

[下载 Windows x64 安装包](https://github.com/spAurora/TingJian/releases/latest) · [使用说明](docs/使用说明.txt) · [MIT 许可证](LICENSE)

## 开始使用

1. 下载 Releases 中的 `TingJian-1.1.0-Windows-x64.exe`，双击安装。无需另外安装 Python、CUDA 或模型。请不要把 GitHub 自动生成的 Source code 压缩包当成安装程序。
2. 启动听笺，选择麦克风，点击 **开始转写**。也可以直接导入本地音频。点 **停止转写** 后等待最后一句定稿。
3. TXT 默认保存在“文档 → 听笺 → 转写记录”。可以更改位置、查看历史、复制、另存和编辑。编辑完按 `Ctrl+S` 保存，`Ctrl+N` 新建转写。

## 工作方式

- **实时识别**：中英双语 X-ASR 流式 Zipformer，在 CPU 上使用 INT8 模型。可选 NVIDIA 加速用于实时稿。
- **复听定稿**：停顿或分段时，独立的 CPU 进程用 Qwen3-ASR 0.6B INT8 复听音频，更新相应段落。取消勾选“千问复听定稿”会释放该模型，保留实时稿。
- **本地保存**：已有文字变化时约每秒写入一次 UTF-8 TXT。推理过程不向服务器发送音频或文字，也不自动保存麦克风录音。保存目录若由网盘同步，请按需更改。

需要 Windows 10 2004 或更新的 x64 系统、.NET Framework 4.8，建议 8 GB 以上内存。设备性能会影响延迟。当前不区分发言人，也不直接采集系统播放声音。重要的人名、数字和专业术语请人工核对。

## 可选：NVIDIA 实时加速

**只有集显或只想离线安装？跳过本节。** 通用安装包已经包含两套 CPU 模型。加速组件仅用于 X-ASR 实时稿，千问定稿仍在 CPU 上运行。

1. 确认 NVIDIA 显卡及驱动支持 CUDA 13，已安装 [Microsoft Visual C++ x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)，安装盘建议至少留出 12 GB 临时空间。先安装通用版并退出听笺。
2. 从 [v1.1.0 发布页](https://github.com/spAurora/TingJian/releases/tag/v1.1.0) 下载 `Enable-NVIDIA.ps1`。核对发布页列出的 SHA-256，阅读[脚本源码](scripts/Enable-NVIDIA.ps1)及 [CUDA](https://docs.nvidia.com/cuda/eula/) 和 [cuDNN](https://docs.nvidia.com/deeplearning/cudnn/latest/reference/eula.html) 许可后，再决定是否运行。
3. 在脚本所在文件夹打开 64 位 PowerShell，运行下列命令。仅在确认文件可信后对这个脚本解除下载标记。若电脑有组织策略限制，请联系管理员，或继续使用 CPU 版。

```powershell
Get-FileHash .\Enable-NVIDIA.ps1 -Algorithm SHA256
# 确认哈希和脚本内容后再继续：
Unblock-File -LiteralPath .\Enable-NVIDIA.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Enable-NVIDIA.ps1
```

自定义安装目录可在最后一行追加 `-AppDir "D:\Apps\TingJian"`。脚本将从 GitHub 和 PyPI 下载约 2.1 GB 组件，逐个验证 SHA-256，自检通过后再安装到程序的 `Engine\cuda`，不改系统驱动或 PATH。重启听笺，顶部应显示显卡名称。初始化失败会自动改用 CPU；也可勾选“仅用 CPU”。要移除手工添加的加速组件，退出听笺后只需删除安装目录中的 `Engine\cuda`，卸载通用版时也请单独清理该目录。

## 从源码编译

使用 Windows x64、.NET Framework 4.8、64 位 PowerShell，以及系统的 `curl.exe` 和 `tar.exe`。在仓库根目录执行：

```powershell
.\build.ps1 -Test -Installer
```

脚本从 NuGet 和 sherpa-onnx 官方 GitHub Releases 拉取固定版本的依赖及模型，校验 SHA-256 后用系统 C# 编译器构建。`-Test` 使用模型包内的公开音频测试两个识别进程，不访问麦克风。`-Installer` 使用 Inno Setup 制作通用安装包。去掉这两个参数则只构建应用。

- 应用：`build\app\听笺.exe`。请保留整个 `app` 目录一起使用。
- 安装包：`dist\TingJian-1.1.0-Windows-x64.exe`。再次构建前请移走旧 `build` 目录，下载缓存 `.cache` 可复用。
- 已打包的应用也可在退出后通过 `Engine\Source\Build.ps1` 重新编译代码。仓库里的 `src\Build.ps1` 是这个内部编译步骤，不是完整构建入口。
- [GitHub Actions 工作流](.github/workflows/windows.yml) 可手动构建和测试；填写匹配版本的现有草稿标签才会上传附件，不会自动发布。

## 许可证

听笺的原创应用代码采用 [MIT](LICENSE) 许可证。X-ASR、Qwen3-ASR、sherpa-onnx、ONNX Runtime、NAudio 等组件沿用各自许可，详见 [licenses](licenses/)。模型、第三方运行库和用户记录不存入 Git 仓库。
