# Meeting Radar · 会议雷达

Windows x64 本地中文关键词提醒工具，当前为 0.1.5 测试版。捕获用户选择的音频设备，流式识别中文，命中姓名或关键词时置顶提醒。无需会议平台账号或云端转写。Android 尚未实现。

## Windows 单文件测试版

[直接下载 MeetingRadar-v0.1.5-win-x64.exe](https://github.com/ChenZY-bot/mettingRadar/releases/download/v0.1.5/MeetingRadar-v0.1.5-win-x64.exe) · [发布说明](https://github.com/ChenZY-bot/mettingRadar/releases/tag/v0.1.5)

Windows 10/11 x64。仅下载 EXE，双击运行。内含 .NET 桌面运行时和中文模型。首次启动会在 %LOCALAPPDATA%\MeetingRadar\0.1.5 下准备模型与日志，原生库由 .NET 自动解压。测试版未签名，Windows 可能提示未知发布者。请从本仓库下载并核对 SHA-256。

~~~text
77087B4747C52CBE04AAE5719B057985255711469221FD5F6A36E1EEEB784956
~~~

首次使用建议先用耳机或扬声器做 8 秒自检。静默模式另需安装 [VB-CABLE](https://vb-audio.com/Cable/)，只将会议应用的播放设备切换到虚拟扬声器。模拟会议的隔离、提醒和恢复已验证，真实会议客户端兼容性待测。请勿在重要会议中仅依赖本工具。

## 编译和启动

准备模型后执行以下命令可生成单文件 dist/Radar.exe。

~~~powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist
~~~

需要 Windows 10/11 x64、.NET 9 SDK（含桌面工作负载）、Git、curl 和 tar。首次获取 NuGet 依赖和模型需要联网。在 PowerShell 中运行

~~~powershell
git clone https://github.com/ChenZY-bot/mettingRadar.git
Set-Location mettingRadar
.\Setup-Model.ps1
dotnet build -c Release
.\bin\Release\net9.0-windows\win-x64\Radar.exe
~~~

安装脚本从上游 GitHub Release 获取中文模型，核对本项目固定的 SHA-256 后解包。也可手动下载下方模型，将解压目录改名为 model，确认 model/model.int8.onnx 与 model/tokens.txt 存在。程序会从可执行文件所在目录向上寻找 model。脚本不会安装音频驱动。

## 使用

1. 选系统输出回环并选择正在播放讲话的耳机或扬声器，点自检 8 秒。自检不响铃。回环采集该设备所有应用的声音。
2. 如需隔离会议声音，可另行安装 VB-CABLE。将会议扬声器指定为 CABLE Input，雷达选虚拟声卡和对应 CABLE Output，提醒选真实耳机。不要将会议音量调零。结束后手动恢复会议输出。麦克风模式仅在选择后启动采集，不转发原声。
3. 输入姓名、别称或关键词，用逗号分隔。先试听并调节提示音量，再开始监听。轻度、标准、强烈最多响 1、3、5 轮。确认只停止提示，已恢复的会议原声需另点重新静默。
4. 默认每个关键词独立冷却 5 秒，期间计数但不重响。可关闭冷却。设备切换后停止并刷新。首次启动后台加载模型，随后复用模型并为每次监听新建识别流。

## 虚拟声卡无声排查
先暂停会议，并确保没有通话使用虚拟麦克风。点击“测试虚拟通道”会向配对的虚拟扬声器发送测试音。通过仅代表线路连通。恢复播放，在会议客户端或“打开应用音量混合器”中将该应用的输出改为界面显示的虚拟扬声器，保持应用音量开启。若客户端仍使用原设备，重新选择其扬声器或重启播放。系统默认和雷达提醒保留真实耳机。结束后还原该应用的输出设置。

## 漏报诊断
正式监听期间发现遗漏可点击“标记漏报”，不会停止监听。日志中搜索 MISS_MARK，向前查看 WINDOW、ASR_END、MATCH 和 RING。普通模式不写转写内容。FIRST_FRAME 和 FIRST_TEXT 以采集就绪为起点，包含界面调度，不能直接表示口头点名到提示的延迟。

## 隐私与限制

仅在有权处理音频的场景使用。界面不保存原声。Logs 目录默认记录本机设备名和诊断事件。详细模式额外保存关键词和转写，谨慎开启，分享前检查并按需删除。命令行文件识别会写 test.log。仓库不包含本地日志、音频、模型、驱动或编译产物。

当前采用文字匹配。近邻语音段可拼接，可能因停顿、同音字、转写修订产生漏报或误报。不能保证每次提醒成功。仅虚拟声卡模式支持命中后恢复原声。

## 回归检查

完成上述构建与模型准备后运行以下命令，无需麦克风。结果写入 regression.txt，退出码 0 表示通过。

~~~powershell
dotnet bin/Release/net9.0-windows/win-x64/Radar.dll --regression
~~~

可选参数 --audio 需要自行提供项目根目录 demo.wav（16 kHz 单声道，含“张伟”）。仅在虚拟通道空闲时使用 --verify-cable，它向 VB-Audio Cable A 播放该样本并同时验证回环与输入。

## 参考与借鉴

- [Microsoft WASAPI Loopback](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording) 与 [WPF](https://github.com/dotnet/wpf) 提供系统音频回环和桌面窗口的实现依据。
- [NAudio 2.2.1](https://github.com/naudio/NAudio) 用于设备枚举、WASAPI 采集与播放。
- [k2-fsa/sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) 使用其 .NET 包 1.12.20、流式 CTC 接口和[中文 Zipformer 小型量化模型](https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-streaming-zipformer-small-ctc-zh-int8-2025-04-01.tar.bz2)。
- [VB-Audio VB-CABLE](https://vb-audio.com/Cable/) 的虚拟音频路由用于可选静默模式。

第三方库、模型和驱动分别适用上游许可，分发前请核对各自条款。
使用 --benchmark 可在自备相同格式的 demo.wav 上对比 20 秒和 60 秒切段。样本应只含一次“张伟”且不含“李明”。结果写入 benchmark.txt。
