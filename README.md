# CodexLink

**为 Windows 11 商店版 ChatGPT / Codex 添加一个专用代理快捷方式。** 从这个入口启动时，CodexLink 会查找本机已有的 HTTP 代理，并把代理设置传给新进程。原来的快捷方式和 Windows 代理设置保持不变。

An unofficial Windows launcher that starts the Microsoft Store app with per-process proxy settings. It requires an existing local HTTP proxy.

## 使用前

- Windows 11 x64 和 .NET Framework 4.8 或更高版本。
- 安装包家族为 `OpenAI.Codex_2p2nqsd0c76g0`、带有 `chatgpt-desktop.exe` 执行别名的商店应用。仅安装 CLI 或使用网页版时不适用。
- 先启动你信任的代理客户端。支持从 Clash Verge Rev 默认配置读取混合端口，或使用 Windows 当前启用的本机 HTTP 代理。启动器会核对 IPv4 监听端口及进程名，具体名单见 [Proxy.cs](src/Proxy.cs)。

**1.0.0 状态** · 已编译并完成文件静态核对。EXE 未签名，安装、启动和联网效果尚未实测。请遵守设备安全策略。

## 从源码构建

构建需要 PowerShell 7、.NET SDK **10.0.401** 和 .NET Framework 4.8 Targeting Pack。脚本按默认安装路径查找指定版本的 Roslyn 编译器。运行成品无需这些开发工具。

下载源码并解压，在仓库根目录打开 PowerShell，执行以下命令。

```powershell
pwsh -NoProfile -File .\Build.ps1 -OutputDirectory .\dist
```

输出为 `dist\CodexLink-1.0.0.exe`。如果目标文件已存在，请指定新的输出目录。构建脚本会生成图标并编译程序，不会自动运行它。

## 第一次使用

1. 双击 `CodexLink-1.0.0.exe`。安装器在当前用户的桌面创建 **Codex - 专用代理**，首次安装不会启动应用。如果同名快捷方式已存在，请以安装提示中的名称为准。
2. 保存工作并从系统托盘完全退出已运行的 ChatGPT / Codex。
3. 双击新快捷方式。启动器每次都会重新检查代理，启动应用后退出。想恢复原来的启动方式，完全退出应用后从原图标打开即可。

## 代理范围与排障

[启动代码](src/Program.cs) 为新进程设置 `HTTP_PROXY`、`HTTPS_PROXY`、`ALL_PROXY`，并将本机地址合并到 `NO_PROXY`。应用启动的终端或工具也可能继承这些变量。程序不写入系统代理、永久环境变量或 TUN 设置。

| 现象 | 处理方式 |
| --- | --- |
| 未找到应用 | 检查商店包与应用执行别名是否匹配 |
| 提示应用正在运行 | 从系统托盘退出，关闭窗口可能仍会保留后台进程 |
| 找不到代理或存在冲突 | 确认客户端正在监听本机 HTTP 或混合端口，检查 Windows 代理与客户端设置是否一致 |
| 启动后仍然重连 | 应用是否使用代理取决于客户端及网络环境，启动器不检测远端连通性 |

仅有 PAC、SOCKS、远程地址、IPv6 监听或需要认证的代理不在支持范围。进程名不能证明代理客户端的来源，请只使用可信软件。

## 卸载

删除安装提示中指定的专用快捷方式，再打开 `%LOCALAPPDATA%\Programs\CodexLink`，移除本工具的版本目录与 `shortcut-v1.txt`。安装逻辑见 [Installer.cs](src/Installer.cs)。

## 许可

本项目按 [MIT License](LICENSE) 开源。可修改、分发和商用，请保留版权及许可声明。CodexLink 是独立社区项目，与 OpenAI 及代理客户端开发者无隶属关系。
