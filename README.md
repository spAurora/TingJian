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

## 许可证

听笺的原创应用代码采用 [MIT](LICENSE) 许可证。X-ASR、Qwen3-ASR、sherpa-onnx、ONNX Runtime、NAudio 等组件沿用各自许可，详见 [licenses](licenses/)。模型、第三方运行库和用户记录不存入 Git 仓库。
