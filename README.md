<p align="center">
  <img width="64" alt="ElasticBreath" src="docs/screenshots/icon.png" />
</p>

<h1 align="center">弹性呼吸 (ElasticBreath)</h1>

<p align="center">
  用边缘视觉与弹性时间窗口提供“不可习惯化”的休息引导，绝不强制打断关键操作
</p>

<p align="center">
  <img alt="License" src="https://img.shields.io/badge/license-MIT-blue.svg" />
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows-lightgrey.svg" />
  <img alt=".NET" src="https://img.shields.io/badge/.NET-8-blue.svg" />
  <img alt="Language" src="https://img.shields.io/badge/language-C%23%20%2F%20WPF-blue.svg" />
</p>

---

**弹性呼吸（ElasticBreath）** 摒弃传统“定时强硬停止”设计，采用**渐进水位预警模型**：

工作时长分为安全 / 预警 / 硬性三档，视觉强度随水位渐进；智能感知基于软衰减活动探测与时间守恒回溯平滑切换状态，不强制打断关键操作。

核心原则是**永不阻断中心视野**——无模态打断弹窗、不抢焦点、不黑屏。

<img width="932" height="766" alt="超时" src="https://github.com/user-attachments/assets/5d92b5b3-7a6f-4ef9-aad1-f0befde088df" />
<img width="1920" height="1080" alt="state-hard--ggg2" src="https://github.com/user-attachments/assets/5d1eceef-b2ff-4eed-a9ac-35618f2b00c9" />
<p align="center">
 仅实际效果演示，感谢鹰角网络的剧情图片，侵删
</p>

## 核心特性

- **渐进水位预警**：工作分为平稳 / 预警（暖橙 3s 呼吸）/ 超时（警示红 1s 呼吸并渐宽）三档；休息期绿色边缘光晕默认关闭以免干扰（可在设置中手动开启，开启后检测到归来首秒即隐藏）。
- **可控顶部细进度条**：支持分别开关工作预警/超时期、工作安全期与休息期顶部细长进度条，默认全关，按需开启。
- **双向智能感知与时间守恒**：工作中无操作达 30 秒自动转休息并回溯扣减工时不重复统计；离开超阈值（默认 10 分钟）或锁屏/休眠统一转空闲；归来采用软衰减探测防误触；未达最短有效休息时长则延续上次工时防刷零。
- **极简扁平「柔雾暖纸」界面与正交操作**：纯 WPF 零三方依赖的主题设计，同心圆环与等宽数字计时，底部 3 按钮按状态正交映射（含空闲期“暂停监测”，看视频/演示免误触）。
- **左上角悬停触发与多屏同步呼吸**：悬停主控屏左上角即可在工作与休息间静默切换；多屏下鼠标移至副屏可在 250ms 内同步同相呼吸，支持各屏独立全屏隐藏。
- **低功耗分层渲染**：15 FPS + `SourceConstantAlpha` 零像素重绘快速路径，隐藏即释放位图与定时器。
- **单实例便携免安装 / 零遥测**：单文件便携版，解压即用、不写注册表、零网络请求，配置文件保留原始算式（如 `"35*60"`），卸载只需删文件夹。

## 截图

### 三种边缘光晕状态

| 状态 | 说明 | 截图 |
|---|---|---|
| Warning | 工作预警：暖橙边缘光晕，3 秒慢脉冲 | ![Warning](docs/screenshots/state-warning.png) |
| Hard | 工作硬性：警示红边缘光晕，1 秒快脉冲 | ![Hard](docs/screenshots/state-hard.png) |
| RestBase | 休息基础：绿色边缘光晕（默认关闭，可在设置中手动开启） | ![RestBase](docs/screenshots/state-rest-base.png) |

## 系统要求

- 操作系统：Windows 10 / 11 64-bit（x64）
- 运行时：**.NET 8 Desktop Runtime (x64)**。Releases 中的便携版是框架依赖（framework-dependent）单文件发布，**不含运行时**，首次运行前需先安装：
  - 下载：<https://dotnet.microsoft.com/download/dotnet/8.0>（选 “.NET Desktop Runtime 8.x” 的 Windows x64 安装包）
  - 或命令行：`winget install Microsoft.DotNet.DesktopRuntime.8`
  - 若从源码构建运行，则只需 .NET 8 SDK（更高版本 SDK 也可，`global.json` 的 `rollForward` 为 `latestMajor`）

## 快速开始

**方式一：从源码构建运行**

```bash
git clone <repo-url> ElasticBreath
cd ElasticBreath
dotnet build ElasticBreath.sln
dotnet run --project ElasticBreath.App/ElasticBreath.App.csproj
```

**方式二：下载便携版**

从 Releases 页面下载便携版 zip，解压后直接运行 `ElasticBreath.App.exe`，无需安装（运行前需已装好上面的 .NET 8 Desktop Runtime）。

## 配置说明

配置文件位于 `config/settings.json`，所有时长字段均支持可读的算术表达式（如 `"35*60"` 表示 35 分钟），并保留原文便于审阅。常用配置项可通过应用内设置界面修改并即时应用，详细说明见 [用户指南](docs/USER_GUIDE.md)。

## 文档导航

| 文档 | 说明 |
|---|---|
| [用户指南](docs/USER_GUIDE.md) | 安装、主界面说明、设置项详解与常见问题 |
| [状态机说明](docs/STATE_MACHINE.md) | 当前实现的四态转换规则与会话处理 |
| [架构说明](docs/ARCHITECTURE.md) | 分层结构、渲染/DPI 避坑约定与技术债 |
| [产品设计与路线图](docs/DESIGN.md) | 设计原则、目标规格与演进状态 |
| [国际化指南](docs/i18n.md) | 语言包结构与新增语言指引 |
| [变更日志](CHANGELOG.md) | 各版本显著变更记录 |
| [安全策略](SECURITY.md) | 隐私边界、Win32 调用说明与漏洞上报 |
| [贡献指南](CONTRIBUTING.md) | 开发环境、提交规范与 PR 流程 |

## 贡献

本项目由 [@Stargazed-Dreamer](https://github.com/Stargazed-Dreamer) 独立开发与维护，欢迎参与贡献。

## 许可证

本项目基于 [MIT License](LICENSE) 开源。

Copyright (c) 2026 Stargazed-Dreamer
