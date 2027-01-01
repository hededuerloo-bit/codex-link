# CodexLink

## [⬇ 下载最新版 · CodexLink 1.5.1 · Windows 11 x64](https://github.com/hededuerloo-bit/codex-link/releases/download/v1.5.1/CodexLink-1.5.1.exe)

[校验文件 SHA256.txt](https://github.com/hededuerloo-bit/codex-link/releases/download/v1.5.1/SHA256.txt)　·　[最新发行说明](https://github.com/hededuerloo-bit/codex-link/releases/latest)　·　[所有版本](https://github.com/hededuerloo-bit/codex-link/releases)

通过桌面快捷方式，让 Microsoft Store 版 ChatGPT / Codex 使用本机已有的 HTTP 代理。CodexLink 不修改 Windows 系统代理、TUN 或节点设置。

## 三步开始使用

1. **双击下载的 EXE**。核对 SHA256 后运行，看到「桌面快捷方式已就绪」即可删除下载文件。安装过程不会启动 Codex。
2. **开启代理软件**。启用本机 HTTP 或混合端口。保存工作，从托盘完全退出原来的 ChatGPT / Codex。
3. **双击桌面「Codex - 专用代理 1.5」**。以后直接从这个图标启动。若提示清理后台进程，请先确认没有任务在运行，不确定时请选择取消。

> [!TIP]
> **升级**　再次双击新版 EXE 即可。安装程序会更新自己创建且内容未变的快捷方式。若同名图标被手动改过，将保留原件，请以安装完成时提示的图标名为准。按住 **Shift** 双击新版图标即可打开连接助手。

**1.5.1 已通过安装、升级、重装及快捷方式检查，测试中未发现问题。** 实际连接效果取决于本机代理和网络环境。EXE 未签名，Windows 可能提示发布者未知，请遵守设备安全策略。

## English quick start

CodexLink launches the Microsoft Store version of ChatGPT / Codex through an existing local HTTP proxy without changing system proxy settings. It requires Windows 11 x64, .NET Framework 4.8 and a writable D: drive.

[Download the EXE](https://github.com/hededuerloo-bit/codex-link/releases/download/v1.5.1/CodexLink-1.5.1.exe), verify its SHA-256 and double-click it to create or update the desktop shortcut. Once setup confirms success, you can delete the downloaded installer. Start your proxy client, save your work, quit ChatGPT / Codex from the tray and open **Codex - 专用代理 1.5**. Hold **Shift** while opening the shortcut to access diagnostics. Only approve cleanup if all background work has finished.

Version 1.5.1 passed installation, upgrade, reinstallation and shortcut checks. The executable is unsigned.


## 排查断线

| 你想知道什么 | 怎么做 |
| --- | --- |
| 当前代理能否连接 | 选择 **故障诊断**，分别查看当前连接、最近 30 分钟的传输警告及网络或唤醒事件。历史警告可能来自其他会话。 |
| 为什么偶尔断线 | 选 5、15 或 30 分钟，点击 **开始断线监测**。监测期间照常使用，只有状态变化才会新增一行。 |
| 如何查看上次结果 | 打开 **历史记录**。需要保留报告时手动导出，**清除记录** 不会删除已导出的文件。 |
| 未捕获代理连接 | 短连接可能落在采样间隔内。未捕获不能单独证明代理失效，握手成功也不保证后续一直在线。 |

## 环境与隐私

- Windows 11 x64、.NET Framework 4.8 或更高版本。需商店应用包 `OpenAI.Codex_2p2nqsd0c76g0` 和 `chatgpt-desktop.exe` 执行别名。仅安装 CLI 或使用网页版不适用。
- 支持本机 IPv4 回环、无需认证的 HTTP 或混合端口。可从 Windows 代理、Clash Verge Rev 配置和部分已知代理进程的监听信息发现入口。仅 SOCKS、PAC、IPv6 或远程代理不在支持范围内。
- [代理检测](src/Proxy.cs) 会尝试通过本地代理向 `chatgpt.com:443` 建立 CONNECT 隧道。[网络预检](src/NetworkProbe.cs) 在可用时调用商店包自带的网络诊断。新进程及其子进程可能继承代理环境变量。
- [本地诊断](src/Journal.cs) 可只读查询 Codex 日志库及 Windows 事件。安装副本位于 D 盘 Codex\CodexLink\V1.5 下的当前用户目录。1.4 和 1.5 共用 V1.4 目录中的历史记录。报告不会自动上传，分享前请检查其中的时间、端口等信息。

## 移除与回退

关闭连接助手，移除本工具创建的快捷方式和当前用户 V1.5 目录中的 launcher。请先备份需要的旧图标，保留其他版本依赖的历史和程序。可从[历史版本](https://github.com/hededuerloo-bit/codex-link/releases)获取旧版。原版应用和代理软件不受影响。

## 从源码构建

在 Windows 上安装 PowerShell 7、.NET SDK **10.0.401** 和 .NET Framework 4.8 Targeting Pack。构建脚本使用默认安装路径下的指定版本编译器。在仓库根目录运行以下命令，显式指定输出目录。

```powershell
pwsh -NoProfile -File .\Build.ps1 -OutputDirectory .\dist
```

输出为 `dist\CodexLink-1.5.1.exe`。目标文件已存在时请换用新目录。运行成品无需安装 SDK。

## 许可

按 [MIT License](LICENSE) 开源。CodexLink 是独立社区项目，与 OpenAI 及代理客户端开发者无隶属关系。
