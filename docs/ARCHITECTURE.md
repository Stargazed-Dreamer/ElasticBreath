# ElasticBreath 架构说明

本文档面向开发者与维护者，描述 ElasticBreath 的分层结构、核心机制、Win32 互操作策略、渲染避坑红线与剩余技术债务。状态机的当前转换规则请参阅 [STATE_MACHINE.md](STATE_MACHINE.md)，产品愿景与演进状态见 [DESIGN.md](DESIGN.md)，用户手册见 [USER_GUIDE.md](USER_GUIDE.md)。

## 1. 架构总览

ElasticBreath 是一个 Windows WPF（.NET 8）单实例便携应用，采用轻量“分层 + 专职协作模块”结构，不引入重型 DI 容器或 MVVM 框架。核心业务状态经不可变快照（`EngineSnapshot`）单向流出，UI 仅负责呈现与命令下发。

```
┌─────────────────────────────────────────────────────────────────────────┐
│  App.xaml.cs  ── SingleInstanceGuard（单实例唤醒）+ 三层异常守卫与熔断器   │
│        ↓ bootstrap                                                       │
│  MainWindow.xaml.cs  ── 主窗口视图壳（订阅快照、渲染圆环与正交三按钮）     │
│        │                                                                 │
│        ├── 1s DispatcherTimer 驱动 BreathEngine.Tick()                   │
│        ├── SnapshotViewMapper     (纯逻辑：按钮/文案/进度条/颜色映射)      │
│        ├── OverlayCoordinator     (托管主副屏浮层、角落触发、250ms 轮询)   │
│        └── TrayIconController     (隔离 WinForms NotifyIcon 与句柄释放)   │
│        │                                                                 │
│        ▼  核心业务层（Services / Domain）                                 │
│  ┌─────────────────────── Services ─────────────────────────────────┐    │
│  │ BreathEngine (纯 net8.0 状态机，TimeProvider 单调时钟，零 WPF)    │    │
│  │   ├─ IInputMonitor / InputMonitor (只读空闲时长 + 远程过滤)       │    │
│  │   │    └─ RemoteInputFilterService (进程缓存 + using 安全释放)    │    │
│  │   ├─ ISessionMonitor / SessionMonitor (锁屏 + 休眠电源事件)       │    │
│  │   ├─ CornerTriggerService (纯逻辑，ScreenRect/Point + 虚拟时钟)   │    │
│  │   ├─ DisplayTargetService (静态安全屏枚举 + 排除桌面外壳全屏检测) │    │
│  │   ├─ SecondaryMonitorFlashService (按需懒建 + 主副晋升回收)       │    │
│  │   ├─ SettingsStore        (原子写 + 损坏 .bak + 旧配置迁移)       │    │
│  │   ├─ ExpressionEvaluator  (深度/长度限制的递归下降算式求值)       │    │
│  │   ├─ LocalizationService  (路径校验 + 损坏回退 + 格式异常兜底)    │    │
│  │   ├─ AppMetaService       (app.meta.json + 程序集属性回退)        │    │
│  │   └─ CrashLogger / CrashRecoveryService (滚动上限 30 份/单文件64KB)│   │
│  └──────────────────────────────────────────────────────────────────┘    │
│        │                                                                 │
│        ▼  UI 渲染与主题（UI/Themes/FlatTheme.xaml「柔雾暖纸」）            │
│  ┌──────────────────────── UI (WPF Window) ─────────────────────────┐    │
│  │ EdgeOverlayWindow      ── Win32 Layered Window（15 FPS + SCA 零重绘）│  │
│  │   (委托 ElasticBreath.Rendering.EdgeOverlayPixelRenderer)         │    │
│  │ CornerIndicatorWindow  ── 左上角悬停弹性指示圆（物理像素定位）     │    │
│  │ ToastWindow            ── 滑入式提示胶囊（TranslateTransform）     │    │
│  │ SettingsWindow / HelpWindow / AboutWindow / CrashRecoveryWindow  │    │
│  └──────────────────────────────────────────────────────────────────┘    │
│        │                                                                 │
│        ▼                                                                 │
│  Interop/Win32Native.cs ── 唯一 Win32 P/Invoke 表面                      │
└─────────────────────────────────────────────────────────────────────────┘
```

## 2. 分层职责

### 2.1 Domain/（领域模型，纯逻辑无平台依赖）

| 文件 | 职责 |
| :--- | :--- |
| `ElasticBreathSettings.cs` | 配置 POCO。所有数值以秒计；`Sanitize()` 负责边界钳位与字段间依赖约束（`MaxWork >= MinWork`、`RestOvertime >= DefaultRest`、`MinEffectiveRest <= RestOvertime`、`AwayThreshold >= Max(MinEffectiveRest, AutoRestAfterIdle + 1)`、`EnableTopProgressBarInWorkSafe` 强依赖 `EnableTopProgressBarInWork`）；`TimeSpan` 计算属性与 `RawExpressions` 均标 `[JsonIgnore]`，避免配置冗余膨胀。 |
| `ElasticBreathState.cs` | 状态枚举：`ElasticBreathState`（`Idle` / `Working` / `Resting` / `Paused`）、`WorkingPressureLevel`（`Safe` / `Warning` / `Hard`）、`RestPressureLevel`（`Base` / `Elastic` / `Overtime`）。 |
| `EngineSnapshot.cs` | 不可变快照 record（含 `DetectionProbeSnapshot?`、`StateBeforePause`、`SessionLocked` 与进度计算方法），由引擎在每次状态变更或 Tick 末发布。 |

### 2.2 Services/（业务逻辑与抽象边界）

| 文件 | 职责 |
| :--- | :--- |
| `BreathEngine.cs` | **纯逻辑状态机（无 WPF/Win32 依赖）**。接受注入的 `IInputMonitor` 与 `TimeProvider`，以单调时间戳推进计时并内建休眠跳变保护（`> 30s` 归零转 `Idle`）、软衰减活动探测、30s 自动休息时间守恒回溯、离开统一转 `Idle` 与单层受信 `Paused`。 |
| `IInputMonitor.cs` / `InputMonitor.cs` | 系统空闲时长采样抽象与 Windows 实现（无状态，封装 `Win32Native.TryGetIdleDuration` 与远程过滤）。 |
| `ISessionMonitor.cs` / `SessionMonitor.cs` | 会话与电源事件抽象（`SessionEventKind`）与 Windows 实现（订阅 `SessionSwitch` + `PowerModeChanged`）。 |
| `SnapshotViewMapper.cs` | **纯逻辑视图映射器**。统一计算正交三按钮状态、状态/压力文案键、光晕厚度、覆盖层状态、三级顶部进度条显隐、归来即隐藏休息绿晕以及「柔雾暖纸」圆环配色。 |
| `WindowBoundsHelper.cs` | **纯逻辑窗口边界恢复校验**。基于在线显示器物理工作区校验主窗口记忆位置与尺寸，若原外接显示器已拔除则安全钳位并居中回主屏。 |
| `OverlayCoordinator.cs` | 覆盖层与多屏交互协调器（`IDisposable`）。托管主控屏 `EdgeOverlayWindow`、副屏 `SecondaryMonitorFlashService`、角落触发 `CornerTriggerService`、`CornerIndicatorWindow`、`ToastWindow` 与 250ms 轮询（同时负责副屏光标跨屏 250ms 实时跟随）。 |
| `CornerTriggerService.cs` | **纯逻辑角落触发器（无 WPF 依赖）**。使用自定义 `ScreenRect`/`ScreenPoint` 与可注入时钟 `Func<DateTime>`；严格校验左上角热区上下界（消除左侧/上方副屏负坐标误触）并提供 `Reset()`。 |
| `DisplayTargetService.cs` | 静态显示器服务：`GetTargetScreen` 返回可空 `Screen?`（无显示器时不崩溃）；`IsFullscreenForeground` 排除本进程窗口以及桌面/任务栏外壳类名。 |
| `SecondaryMonitorFlashService.cs` | 副屏呼吸同步服务（`IDisposable`）。禁用时立即释放全部副屏窗口；切换主控屏或热插拔显示器时经 `ResolveStaleWindowKeys` 立即回收晋升或已拔除显示器的旧窗口；支持每个副屏独立全屏抑制。 |
| `SingleInstanceGuard.cs` | 基于命名 `Mutex` + `EventWaitHandle` 的单实例守卫：二次启动时唤醒已运行实例的主窗口后优雅退出，避免重复计时与配置写冲突。 |
| `SettingsStore.cs` | 配置持久化：支持测试路径注入、`UnsafeRelaxedJsonEscaping` 保留原始算式字符（不再把 `+` 转义为 `\u002B`）、逐字段容错解析、旧版 `enableTopProgressBar` 自动迁移、损坏文件备份 `.bak` 与 `.tmp` 原子替换写入。 |
| `ExpressionEvaluator.cs` | 递归下降算式求值器，内置最大长度（256）与最大递归深度（64）防护，规范化 `-0.0`。 |
| `LocalizationService.cs` | JSON 语言包加载器，内置 `SearchValues<char>` 路径遍历防护、损坏包自动回退 `zh-CN`、缓存 `CultureInfo` 与格式异常兜底。 |
| `RemoteInputFilterService.cs` | 前台远程控制进程过滤：按 `(hwnd, pid)` 缓存查询结果并使用 `using var process` 及时释放内核句柄。 |
| `AppMetaService.cs` | 读取 `app.meta.json` 并在缺失/损坏时回退程序集元数据。 |
| `CrashLogger.cs` / `CrashRecoveryService.cs` | 本地崩溃日志落盘（`CrashDirectory` 单一事实源、同毫秒冲突唯一后缀、最多保留 30 份）与有界恢复读取（最多 20 份、单文件上限 64KB）。 |

### 2.3 UI/（WPF 窗口与「柔雾暖纸」主题）

| 文件 | 职责 |
| :--- | :--- |
| `UI/Themes/FlatTheme.xaml` | 纯 WPF「柔雾暖纸（Calm Paper）」主题资源字典：定义色彩令牌、无边框卡片、胶囊主按钮、柔沙次按钮、扁平滑动开关（`FlatToggleSwitchStyle`）、扁平输入框/下拉框与无箭头细滚动条。 |
| `UI/TrayIconController.cs` | 系统托盘控制器（`IDisposable`）：隔离 WinForms `NotifyIcon`，妥善释放自加载图标与每次重建前的旧 `ContextMenuStrip` 句柄。 |
| `UI/EdgeOverlayWindow.xaml(.cs)` | Win32 Layered Window 覆盖层：15 FPS 驱动，主副屏共享单调 `Stopwatch` 相位纪元实现零跳变同相呼吸；复用内存 DC；纯光晕路径使用 `SourceConstantAlpha` 零像素重绘快速路径；隐藏时释放 DIB 与定时器。 |
| `UI/CornerIndicatorWindow.xaml(.cs)` | 左上角弹性指示圆：使用物理像素 `SetWindowBoundsPixels` 定位适配异 DPI，复用画刷并确保关闭时停止定时器。 |
| `UI/ToastWindow.xaml(.cs)` | 轻量深色胶囊滑入通知：物理像素定位、内层 `TranslateTransform` 动画（避免 `Left` 属性 HoldEnd 锁死）与代数防竞态单一定时器。 |
| `UI/SettingsWindow.xaml(.cs)` | 4 组无边框卡片设置窗：滑动开关、三级联动顶部进度条、离线主控显示器保留与底部内联微反馈（零模态 `MessageBox`）。 |
| `UI/HelpWindow.xaml(.cs)` | 帮助说明阅读窗，使用静态冻结画刷渲染双语 `help.body`。 |
| `UI/AboutWindow.xaml(.cs)` | 关于窗：校验 `http`/`https` 链接白名单，复制与目录提示均走内联反馈。 |
| `UI/CrashRecoveryWindow.xaml(.cs)` | 崩溃恢复窗：柔红提示条 + 单层可滚动日志框 + 全本地化字段标签 + 一键复制内联反馈。 |

### 2.4 Interop/（Win32 P/Invoke 单一表面）

[`Win32Native.cs`](../ElasticBreath.App/Interop/Win32Native.cs) 是全仓唯一允许声明 `[DllImport]` 的文件，涵盖输入/光标采样、前台窗口与桌面外壳过滤（零分配 `stackalloc char[64]` `GetClassName`）、显示器 DPI 查询、窗口定位/单步 `ForceTopmost` 以及 Layered Window 渲染（含 `UpdateLayeredWindowOpacity` 零像素上传路径）。具体隐私与只读边界见 [`SECURITY.md`](../SECURITY.md)。

### 2.5 ElasticBreath.Rendering/（纯渲染逻辑，无平台依赖）

独立 `net8.0` 类库，同时被主应用与离线工具 `ElasticBreath.DemoRenderer` 引用：

- `EdgeOverlayPixelRenderer.cs`：
  - `EdgeOverlayState` 枚举含 `Hidden` / `WorkSafe` / `Warning` / `Hard` / `RestBase` / `RestElastic` / `RestOvertime` / `Paused`。
  - `ResolveVisual(state, enableRestEdgeGlow)` 与 `ResolveProgressBarVisual(state)` 解耦边缘光晕与顶部进度条：即使在无边缘光晕的 `WorkSafe` 或关闭绿晕的 `Rest*` 状态，仍可按配置绘制恒定柔和透明度的顶部进度条。
  - `ComputeProgressBarLayout(width, height, dpiScale, ratio)` 按分辨率与 DPI 自适应裁剪，杜绝窄屏越界写。
  - `DrawEdgeGlow` 预计算 1D premultiplied BGRA LUT，严格保证上下/左右逐像素镜像对称与大厚度重叠连续性。
  - 提供安全托管 `Span<byte>` 重载，已由 `EdgeOverlayPixelRendererTests` 覆盖像素不变量、镜像对称与越界 Canary 保护。

## 3. 线程模型与节拍

应用在**单 UI 线程**上运行（仅 `SingleInstanceGuard` 使用一个轻量后台等待线程响应跨进程唤醒事件并封送回 UI 线程）：

| 定时器 | 间隔 | 用途 | 所在 |
| :--- | :--- | :--- | :--- |
| 引擎 Tick | 1 s | 调用 `BreathEngine.Tick()` 推进状态机并发布快照 | `MainWindow` |
| 覆盖层动画 | 66 ms（≈15 FPS） | 仅在可见且存在脉冲/闪烁光晕时运行；静态进度条零唤醒 | `EdgeOverlayWindow` |
| 交互与多屏轮询 | 250 ms | 左上角悬停检测、副屏光标跨屏实时同步 | `OverlayCoordinator` |
| 周期重新置顶 | 可配置（默认 5 s） | 仅在覆盖层可见且开启开关时单步重申 `HWND_TOPMOST` | `EdgeOverlayWindow` |

主窗口隐藏到托盘（`!IsVisible`）时跳过主界面圆环与文本重绘，仅保持后台状态机与覆盖层更新；从托盘恢复时立即刷新一次快照。

## 4. Win32 互操作与渲染避坑红线

### 4.1 为什么用 Layered Window + 手写像素

`EdgeOverlayWindow` 在 `SourceInitialized` 时加挂 `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`，绕过 WPF 保留模式渲染树直接向 DWM 提交 32 位 ARGB 位图，保证点击穿透、不抢焦点、不入 Alt+Tab 与极低 GPU/CPU 开销。

### 4.2 premultiplied alpha 约定（避坑，必读）

**修改 `EdgeOverlayPixelRenderer` 或新增任何 Layered Window 像素路径前必读：**

`Win32Native.RenderLayeredWindow` 使用 `AC_SRC_ALPHA`（premultiplied）模式，混合公式为 `Result.RGB = Source.RGB_premul + Dest.RGB * (1 - Source.Alpha/255)`。所有写入缓冲区的像素必须严格满足 `B, G, R <= A <= 255`：

1. **边缘光晕**：由 `PackPremultipliedBgra` 预乘后写入 1D LUT。
2. **角落与重叠混合**：`BlendPixel` 执行 premultiplied over 语义。
3. **顶部进度条**：同样经 `BlendPixel` 以 premultiplied over 叠加，不写 straight alpha。
4. **`SourceConstantAlpha` 零重绘快速路径**：当仅显示光晕且不显示顶部进度条时，先将 `alpha = 255` 的 premultiplied 模板绘制进复用 DIB 一次，后续 15 FPS 呼吸帧仅通过 `UpdateLayeredWindowOpacity`（`hdcSrc = 0`、`psize = 0`、`pptSrc = 0`）更新 DWM `SourceConstantAlpha`，实现零 CPU 像素重绘与零位图重传；若开启顶部进度条，则走完整绘制路径使进度条保持恒定透明度不随光晕脉动。
5. **与 `DemoRenderer` 一致性**：`DemoRenderer.CompositeOnto` 同步采用 premultiplied over 语义，且由 `EdgeOverlayPixelRendererTests` 在 CI 中持续守护 premultiplied 不变式。

### 4.3 多显示器、DPI 与定位约定

- 应用通过 `app.manifest` 声明 `PerMonitorV2`，`EdgeOverlayWindow`、`CornerIndicatorWindow` 与 `ToastWindow` 全部使用物理像素边界定位（`UpdateLayeredWindow` 传真实物理原点 `pptDst`，辅助窗走 `SetWindowBoundsPixels`），杜绝异 DPI 漂移。
- 主控屏目标回退链：`PreferredDisplay`（离线时在设置窗保留标记）→ 系统主屏 → 光标所在屏；若无可用显示器（如锁屏/RDP 切换瞬间）安全返回 `null` 并隐藏浮层。
- `SecondaryMonitorFlashService` 仅在开启开关且光标位于可见光晕的副屏时懒创建窗口；副屏晋升为主控屏、显示器热拔除或关闭功能时立即关闭并回收对应窗口。

## 5. 异常守卫、熔断与恢复

`App.xaml.cs` 注册三层异常守卫：

- `DispatcherUnhandledException`：记录日志，内置短窗熔断器（10 秒内连续触发 3 次未处理 UI 异常或命中 `OutOfMemoryException` / `StackOverflowException` / `AccessViolationException` 等致命异常时主动退出，防止弹窗死循环）。
- `AppDomain.CurrentDomain.UnhandledException` 与 `TaskScheduler.UnobservedTaskException`：记录崩溃日志并妥善标记观察状态。
- 启动时经 `CrashRecoveryService.ListPendingCrashes()` 扫描未处理日志并弹出 `CrashRecoveryWindow`。

## 6. 性能边界与已验证优化

- **帧率与 CPU 占用**：动画定时器固定 66 ms（≈15 FPS）；纯光晕路径走 `SourceConstantAlpha` 零像素重绘，复用内存 DC 与 DIB；静态进度条与无光晕状态零动画唤醒；隐藏即释放 DIB 与重顶定时器。
- **零编译警告门禁**：CI 与本地发布脚本均强制 `dotnet build -c Release -warnaserror` 与全量 xUnit 测试通过。

## 7. 剩余技术债务

以下早期债务已在本轮重构中核销：~~`MainWindow` god-class~~、~~未接线 `SoundService`/`FullscreenFallbackOrchestrator`/`FlashWindowEx` 与 `PendingTransition` 残留~~、~~`BreathEngine`/`CornerTriggerService` 耦合 WPF 与系统时钟~~、~~缺少自动状态机/渲染/配置/i18n 自动化测试~~、~~顶部进度条硬编码与安全期缺失~~、~~非正交按钮与 UI 观感~~、~~编译器警告~~。

当前仍保留的低优先级架构边界（按需渐进演进，不提前过度抽象）：

- **WinForms 残留隔离**：`UseWindowsForms=true` 现已严格收口在 `TrayIconController`、`DisplayTargetService`、`SecondaryMonitorFlashService`、`OverlayCoordinator` 与 `SettingsWindow` 的屏幕枚举中，未再向外扩散；未来若需跨平台移植，再抽离 `ITrayIcon` / `IDisplayTargetService` / `IOverlayWindow`。
- **`RemoteInputFilterService` 启发式匹配**：当前基于已知远程工具前台进程名过滤，不依赖底层钩子或驱动；若后续有新远程工具需要兼容，扩展只读进程名集合即可。
