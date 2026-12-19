# EVA for Windows

EVA 是独立应用，与 OpenAI、Apple 及示例中提到的平台没有隶属关系。产品名用于说明兼容性。程序图标为 EVA 自有声波图形。EVA 唤醒检测器随应用提供，训练使用合成样本，不含个人声纹。

## 应用中包含的组件

- [.NET Runtime](https://github.com/dotnet/runtime)、[WPF](https://github.com/dotnet/wpf) 和 System.Speech，见 notices/Dotnet.txt、notices/WindowsDesktop.txt 及 notices/Dotnet-ThirdParty.txt。
- [NAudio 2.2.1](https://github.com/naudio/NAudio)，见 notices/NAudio.txt。
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 2.0.4，Copyright 2019–2023 Xiaomi Corporation，见 notices/Sherpa.txt。[ONNX Runtime](https://github.com/microsoft/onnxruntime) 见 notices/ONNXRuntime.txt。

## 安装时直接从上游获取

下列依赖适用各自的许可证和使用条款。下载来源、大小和校验值见 [安装清单](https://github.com/FallGuy102/EVA/blob/main/installer/assets.json)。

- [HaoLive.cpp v0.1.1](https://github.com/minghe36/HaoLive.cpp/releases/tag/v0.1.1) 和 [Confucius4-R2T2 Q4_K](https://huggingface.co/cstr/confucius4-r2t2-GGUF)，[原始模型](https://huggingface.co/netease-youdao/Confucius4-R2T2)。CUDA 版本的第三方许可保留在 runtime/haolive/CUDA-LICENSE.txt。
- [llama.cpp b13433](https://github.com/ggml-org/llama.cpp/releases/tag/b13433) 和 [Qwen3.5-0.8B Q4_K_M](https://huggingface.co/unsloth/Qwen3.5-0.8B-GGUF)。
- [sherpa-onnx 模型](https://github.com/k2-fsa/sherpa-onnx/releases) 包括 Zipformer 中英关键词、3D-Speaker CAM++ 和 ERes2NetV2、GTCRN 及 [Silero VAD](https://github.com/snakers4/silero-vad)。

可选的 Codex 由用户单独安装并登录。直播状态查询使用用户自行配置的 Kick 或 Twitch 应用凭据。
