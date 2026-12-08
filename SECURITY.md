# 安全策略

## 安全策略概述

弹性呼吸（ElasticBreath）是一款本地运行的休息引导工具，高度重视用户隐私与系统安全。本文件说明项目的安全策略、漏洞报告流程，以及与安全相关的设计说明，帮助用户和贡献者了解应用在安全方面的边界与承诺。

## 报告漏洞

请按问题类型选择合适的渠道：

- **安全漏洞**：请**不要**通过公开 Issue 报告，以免漏洞在修复前被公开利用。请使用 GitHub 仓库的 "Report a vulnerability"（私密 Security Advisory）私下报告。
- **普通 Bug / 功能建议**：欢迎直接提公开 Issue。

报告时请尽可能包含：受影响版本、复现步骤、潜在影响，以及建议的修复方向（如有）。

**预期响应时间**：

- 收到报告后：3 个工作日内确认收到。
- 初步评估：7 个工作日内反馈评估结果与修复计划。
- 修复发布：视严重程度，通常在确认后 30 天内发布修复版本。

请在漏洞修复并发布新版本之前，不要公开披露漏洞细节。我们会在致谢列表中感谢负责任的报告者（除非您要求匿名）。

## 安全相关设计说明

本应用通过单一表面 [`Win32Native.cs`](ElasticBreath.App/Interop/Win32Native.cs) 中的 Win32 P/Invoke 与 Windows 系统交互，相关只读系统调用及其边界如下：

- **`GetLastInputInfo` / `GetCursorPos`**：用于空闲检测、左上角悬停触发与多屏鼠标跟随，仅读取系统最后一次输入的时间戳与光标屏幕坐标，**不记录**任何按键内容或点击内容。
- **`GetForegroundWindow` / `GetWindowRect` / `GetWindowThreadProcessId`**：用于全屏前台隐藏判定与远程控制工具（如向日葵、ToDesk、RayLink、TeamViewer、AnyDesk、RustDesk 等）活动过滤。仅读取窗口矩形与所属进程标识，**不读取**窗口标题、控件文本或进程内存。
- **`GetShellWindow` / `GetDesktopWindow` / `GetClassName`**：用于全屏判定时排除 Windows 桌面与任务栏外壳类名（`Progman` / `WorkerW` / `Shell_TrayWnd` / `Shell_SecondaryTrayWnd`），避免点击桌面或 `Win+D` 被误判为全屏应用。仅读取窗口类名，**不读取**窗口标题或内容。
- **`MonitorFromPoint` / `GetDpiForMonitor`**：用于查询显示器 DPI 缩放系数，将屏幕物理像素坐标换算为 WPF 设备无关单位，保证多屏异 DPI 下悬浮覆盖层与通知窗口精确定位。仅读取显示器 DPI 数值，**不读取**任何用户数据。
- **窗口样式与分层绘制**（`GetWindowLongPtr` / `SetWindowLongPtr` / `SetWindowPos` / `CreateDIBSection` / `UpdateLayeredWindow` / `CreateCompatibleDC` / `SelectObject` / `DeleteObject` / `DeleteDC`）：仅操作应用自身创建的悬浮覆盖层窗口，实现点击穿透、不抢焦点与 premultiplied BGRA 绘制，绝不修改外部进程窗口。

应用**不会**进行以下操作：

- 记录键盘按键或鼠标点击的内容；
- 截取屏幕内容并外发；
- 注入输入或修改其他进程的行为；
- 访问网络。

> 关于“访问网络”的边界说明：关于窗口中的仓库链接仅接受 `http://` / `https://` 绝对 URI，并以 WPF `Hyperlink` 形式呈现，点击后通过 `Process.Start` 以 `UseShellExecute = true` 委托给系统默认浏览器打开，由浏览器自身完成网络访问，**程序进程不发起任何 HTTP 请求**，也不引入 `HttpClient` / WebSocket 等网络客户端。

设置与状态数据均存储在本地 `config/settings.json`，文件权限由用户账户控制。

## 数据收集声明

弹性呼吸**不收集任何用户数据**：

- 无遥测（Telemetry）；
- 无崩溃数据自动上报（崩溃日志仅写入 `%TEMP%\ElasticBreath\crash\` 并自动滚动保留最新 30 份，由用户自行决定是否复制提交）；
- 无网络请求；
- 无第三方分析或广告 SDK。

所有配置与运行数据均保存在用户本地文件系统中。

## 支持版本

安全修复仅针对**当前最新正式版本**提供。旧版本不再接收安全更新，请始终使用最新发布版本。

如需查看当前版本，请参阅应用内“关于”窗口、`ElasticBreath.App/app.meta.json` 或 Releases 页面。
