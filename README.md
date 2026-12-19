# EVA · Windows 语音助手

[**下载安装程序**](https://github.com/FallGuy102/EVA/releases/latest/download/EVA-Setup.exe)　·　[版本与 SHA-256](https://github.com/FallGuy102/EVA/releases/latest)　·　[观看 72 秒演示](https://github.com/FallGuy102/EVA/releases/latest/download/EVA-4K.mp4)

[![EVA 的声波图标与下载入口](promo/poster.jpg)](https://github.com/FallGuy102/EVA/releases/latest/download/EVA-4K.mp4)

喊一声「伊娃」，用中文操作 Windows。打开已有窗口、按名称点按钮、执行个人模式。遇到陌生说法，可以让自己账号里的 Codex 教 EVA 新的表达方式。

**本地识别和本地执行消耗 0 个云端大模型 Token。** Astra 教学、项目转交后的推理以及目标应用自身的 AI 服务可能消耗额度。可以把 EVA 理解成「Skydive 的低配版」。它是独立开发的 Windows 语音助手，专注日常操作，不提供任意屏幕理解或自主操作。没有对两款应用做同任务计费对照。

## 安装

1. 使用 Windows 10 2004 以上或 Windows 11 x64，建议预留 7 GB 可用空间。下载上方的 **EVA-Setup.exe**，不要把 GitHub 自动生成的 Source code 压缩包当成安装包。应用已包含 .NET 10 Desktop 运行时。
2. 这是未签名的首个公开版本。先用 PowerShell 执行 `Get-FileHash .\EVA-Setup.exe`，和同一版本的 SHA256SUMS.txt 核对。不一致请停止安装。
3. 双击安装程序，选择语音后端。NVIDIA 新驱动可选 CUDA 12.6，兼容 Vulkan 的显卡可试 Vulkan。不确定时先选 CPU，处理速度取决于电脑。CPU 模式也让 Qwen 使用 CPU。
4. 安装期间需要访问 GitHub Releases 和 Hugging Face，首次下载约 2.3–2.9 GB。下载会保留未完成的数据，重试可续传，安装前核对每项 SHA-256。请允许系统的 tar.exe 解压关键词模型。安装到当前用户的 `%LOCALAPPDATA%\Programs\EVA`。内部程序名保留为 Luma.exe。
5. 启动默认关麦。点圆标打开面板，使用麦克风按钮或默认快捷键 **Ctrl + Alt + 空格** 开关收音。绿色等待唤醒，紫色可以说指令，琥珀色等待回答或确认。热键占用时查看麦克风按钮提示。

## 第一次试用

先在面板输入「现在几点」，再单喊「伊娃」，等紫圈亮起说「打开浏览器」。也可以连说「嘿，伊娃，打开浏览器」。首次启动需要等待模型加载。设置中有纯听写、实时字幕、录入声纹、个人唤醒校准、外放补录和唤醒诊断。纯听写只转写。

| 想做的事 | 试着说 |
| --- | --- |
| 切换到现有窗口 | 切换到谷歌浏览器 |
| 点击当前软件按钮 | 点击第二个播放按钮 |
| 在 Codex 开始听写 | 点击 Codex 的语音按钮 |
| 查资料 | 在 B 站搜索摄影教程 |
| 访问指定直播间 | 用 Chrome 打开 Kick 上 xQc 的直播间 |
| 快速操作 | 截取浏览器窗口、下一首、把音量调到百分之三十 |
| 组合操作 | 打开记事本，然后把记事本靠左 |
| 天气搜索 | 明天东京天气怎么样 |
| 继续已有任务 | 让 Codex 继续优化游戏原型里的光照 |

每次只说一个点击请求。先让目标按钮可见。EVA 用 Windows UI Automation 的名称和调用接口，不按坐标盲点。没有可访问名称、程序权限不匹配、同名且未说序号时可能无法操作。普通按钮直接点击，按名称识别到的发送、付款、删除等敏感操作先确认。名称无法覆盖所有风险。Codex 听写需要已打开的桌面会话，EVA 只启动听写，正文由你发送。

在「我的模式」里新建「开工」，依次填入「把浏览器靠左」「把微信靠右」「如果音量高于50%就调到30%」。先打开两个软件，检查步骤并保存，之后用模式名调用。直播间直达无需平台密钥。若要**按开播状态**选择 Kick 或 Twitch，需要在「我的模式 → 直播设置」里填各自开发者应用的 Client ID 和 Client Secret。不要填登录密码。

## 连接自己的 Codex

安装并登录支持 [app-server](https://developers.openai.com/codex/app-server/) 的 [Codex](https://developers.openai.com/codex/cli/)。EVA 会查找桌面版附带的 codex.exe、常见 npm 安装位置及 PATH，读取当前登录账号的可用会话，以所在目录识别项目。把鼠标悬停在面板底部的状态文字上可以查看连接状态。若先装了 EVA，再登录 Codex，退出托盘并重启 EVA 即可。没有现成开发会话时，先在 Codex 打开项目并创建一条。

- 初次遇到需要教学的指令时，EVA 在当前账号下查找或创建「EVA · 分流与教学」，使用 GPT-6.3 Astra low。账号需有对应模型权限和可用额度。无需把密钥填给 EVA，不附带任何账号。
- Astra 根据受限动作表生成指令、正例和反例。EVA 会核对目标、动作和参数，成功执行后才将符合要求的规则保存到本机。相似说法匹配规则时直接复用。学习不修改模型权重，也不会自动获得新的系统权限。
- 开发任务会匹配已有会话，确认后再转交。需要支持 queue 的兼容 Codex CLI。没有 Codex 时，本地语音、窗口、媒体、基础点击和已保存规则仍可使用。

## 数据与控制

默认开启 Astra 教学。无法本地处理时，指令文字、相关候选项目名、会话标题及匹配所需的提示可能发给 Codex，并出现在该账号的历史记录中。可在「设置 → 自动学习」关闭 Astra。明确委托给 Codex 的任务仍需确认。启动时本地连接 Codex 以发现可用会话。网页搜索和直播 API 会访问目标服务。

麦克风和外放参考音在本地处理，EVA 不上传原声或声纹。个人特征、学习规则和平台凭据由当前 Windows 账户加密保存。诊断日志位于安装目录的 logs，个人配置位于 preferences，请勿公开这两个目录。默认关麦 10 分钟后卸载本地模型，可在设置中调整。声纹与唤醒词可能误判，不可用作身份认证。共用电脑请关麦或使用严格模式。

## 维护与验证

- 更新或切换后端前从托盘退出。运行安装器会保留配置和日志，旧版程序保存在同级 EVA.previous-时间戳 文件夹。确认无需旧版后可以手动清理。卸载时退出 EVA，移除安装目录、旧版备份、残留下载缓存及对应快捷方式。Codex 中的会话由你单独管理。
- 若模型未就绪，检查 Windows 麦克风权限、显卡驱动及可用内存。缺少原生运行库时安装微软 [Visual C++ x64 运行库](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)。可改用 CPU 后端。
- 在安装目录用 PowerShell 执行 `Start-Process .\Luma.exe -ArgumentList --verify-release -Wait` 后查看 verification.txt。验证会加载模型，只点击测试窗口的第二个播放按钮，查询 Codex 连接和模型列表，不录音、不发送任务。
- 从源码构建使用 Windows x64、PowerShell 7 与 .NET 10 SDK，运行 `./build.ps1`，结果位于 dist。安装依赖见 [清单](installer/assets.json) 和 [第三方说明](NOTICE.md)。宣传片的动效和配乐源文件在 [promo](promo/)。
