# 变更日志

本项目所有显著变更均记录于此文件。

格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/),版本号遵循 [语义化版本](https://semver.org/lang/zh-CN/)。

## [Unreleased]

### Added

- 新增单实例守卫 `SingleInstanceGuard`（命名 `Mutex` + `EventWaitHandle`）：二次启动自动唤醒已运行主窗口，避免重复计时与配置文件写冲突。
- 新增休息期绿色边缘光晕/闪烁开关（`EnableRestEdgeGlow`，默认关闭）；手动开启后检测到归来活动的首秒即刻隐藏休息绿晕，不干扰恢复工作。
- 新增三级顶部进度条独立配置开关（默认全关）：工作期显示、工作安全期也显示（强依赖工作期开关）与休息期显示；自动迁移旧配置 `enableTopProgressBar`。
- 新增纯 WPF「柔雾暖纸（Calm Paper）」极简扁平主题（`UI/Themes/FlatTheme.xaml`）：暖纸画布、无边框卡片、胶囊主按钮、扁平滑动开关、加粗易拖拽 `14px` 滚动条、放大可读字号、等宽数字计时与内联微反馈（替代模态 `MessageBox`）。
- 新增主窗口自适应缩放填满布局（进度环与文字区随窗口自由缩放，竖屏尺寸自动切换上下排布）与关闭/收起托盘时的窗口位置、尺寸及最大化状态记忆（含物理像素异 DPI 适配与外接屏拔除自动回主屏保护）。
- 新增主窗口空闲态“暂停监测”入口，看视频或演示时可一键阻止自动切入工作。
- 新增 `IInputMonitor`、`ISessionMonitor` 接口抽象以及 `SnapshotViewMapper`、`OverlayCoordinator`、`TrayIconController` 三个独立协作模块，大幅瘦身 `MainWindow.xaml.cs`。
- 扩充全套确定性单元测试覆盖：`BreathEngine` 虚拟时钟状态机、`EdgeOverlayPixelRenderer` premultiplied 像素不变量与 Canary 越界保护、`SettingsStore` 表达式往返/迁移/容错、`LocalizationTests` 键对称与占位符门禁、`CrashRecoveryTests`、`SnapshotViewMapperTests` 等。

### Changed

- 重构 `BreathEngine` 为纯 `net8.0` 无 WPF 状态机：改用 `TimeProvider` 单调时钟与休眠跳变保护（`>30s` 归零转 `Idle`）；离开判定统一为“离开转空闲（`Idle`）”（默认 `10*60`）；`Idle → Working` 与 `Resting → Working` 统一采用软衰减活动探测（`RestToWorkDetectSeconds` 默认降至 `10` 秒）；合并【暂停/继续】与【暂停提醒/恢复提醒】为单一受信 `Paused` 态，休息期暂停即标记该次休息已结束；`Working → Resting` 自动回溯 30 秒从工作时长扣减并计入休息，保持时间守恒。
- 扩展 `SessionMonitor` 同时监听 `PowerModeChanged`（休眠/唤醒）与远程会话断开事件。
- 重构边缘覆盖层渲染管线：动画帧率调整为 15 FPS（66ms）以符合低功耗红线；主副屏共享单调 `Stopwatch` 相位纪元消除每秒脉冲重置并保证同相呼吸；引入 1D premultiplied BGRA LUT 与 `SourceConstantAlpha` 零像素重绘快速路径；复用内存 DC 并在隐藏时释放 DIB 与重顶定时器。
- 优化多屏与角落交互：250ms 实时检测光标跨屏同步副屏呼吸、副屏独立全屏抑制、禁用或主控屏晋升时回收多余副屏窗口；`CornerTriggerService` 脱离 WPF 类型依赖并校验上下界消除左侧/上方副屏负坐标误触；先推进状态机再读取进度消除 1 拍滞后；`CornerIndicatorWindow` 与 `ToastWindow` 统一改用物理像素定位与 `TranslateTransform` 动画。
- 加固配置、表达式、本地化与崩溃恢复：`SettingsStore` 使用 `UnsafeRelaxedJsonEscaping` 消除 `\u002B` 转义并支持 `.tmp` 原子写与损坏 `.bak` 备份；`ExpressionEvaluator` 增加最大长度与递归深度限制；`LocalizationService` 增加路径遍历防护与格式异常兜底；`App.xaml.cs` 引入 UI 异常短窗熔断器；`CrashLogger` 滚动保留 30 份、`CrashRecoveryService` 有界读取单文件上限 64KB。
- 全解清零编译器警告并在 CI（`build.yml`、`release.yml`）与 `scripts/build-release.ps1` 中强制 `-warnaserror`、发布前单元测试、Tag 与版本元数据一致性以及便携产物洁净度门禁。
- 整理仓库文档与脚本目录结构：将 `ARCHITECTURE.md`、`STATE_MACHINE.md`、`USER_GUIDE.md`、`design.md` 统一收拢至 `docs/`（其中 `design.md` 重命名为 `docs/DESIGN.md`）；在 `AGENTS.md` 中确立文档单一事实源（SSOT）与编写规矩；新增 `scripts/build.ps1` 统一替代根目录遗留的批处理脚本；补全 `.gitignore` 对 `.workbuddy/`、`temp/` 与 `docs/screenshots/local/` 的排除规则；全量校准文档与双语 `help.body`。

### Removed

- 彻底移除未接线且不再需要的声音提醒（`SoundService`）、全屏任务栏闪烁回退（`FullscreenFallbackOrchestrator` 与 `Win32Native.FlashWindowEx`）与自动切换倒计时（`PendingTransition` / `AutoTransitionCountdownSeconds`）及其对应配置项与 22 个失效语言键。
- 退役过时的 `implementation.md` 与根目录 `#build-debug.bat`、`#build-release.bat`。

### Fixed

- 修复 `MainWindow` 进度环轨道与进度弧 30px 错位、`ApplySettings` 保存提示被立即覆盖、隐藏到托盘仍每秒重绘 UI 与托盘菜单重建句柄泄漏。
- 修复 `CrashRecoveryWindow` 双层嵌套 `ScrollViewer` 滚轮冲突与硬编码中文详情字段；修复 `SettingsWindow` 外接主控屏离线时下拉框变空；修复 `AboutWindow` 非法 URI 未校验与频繁 `MessageBox` 打断。
- 修复 `DisplayTargetService.IsFullscreenForeground` 将桌面/任务栏外壳误判为全屏应用及无显示器时越界崩溃；修复 `RemoteInputFilterService` 未释放 `Process` 句柄与高频跨进程查询。
- 修复 `Win32Native.TryGetIdleDuration` 32 位时间戳回绕与负向抖动问题；修复 `EdgeOverlayPixelRenderer` 窄屏进度条负坐标越界与上下/左右镜像 1px 不对称。
- 便携包不再混入 `ElasticBreath.Rendering.pdb`:`ElasticBreath.Rendering` 改为 `DebugType=embedded`,调试符号内嵌进程序集,发布目录不再多出一份独立的 PDB 文件。
- 修正文档中的可执行文件名:README 与 Release 说明原写作 `ElasticBreath.exe`,实际发布产物为 `ElasticBreath.App.exe`(与 USER_GUIDE 保持一致)。

## [1.1.0] - 2026-11-03

`1.0.0` 之后的体验收敛:暂停态转为无声视觉、强提醒的边缘光晕加倍,并修复多屏异 DPI 场景下的副屏定位与 DPI 感知问题。

### Added

- 项目基础设施:新增 `global.json`(锁定 SDK 版本,`rollForward` 为 `latestMajor`)、`Directory.Build.props`(启用 .NET 分析器,`AnalysisLevel` 为 `latest-recommended`)、`.editorconfig`(统一 UTF-8 / CRLF / 4 空格缩进 / `file_scoped` 命名空间 / `_camelCase` 私有字段)、可移植发布配置 `Portable` 发布配置文件、发布打包脚本 `scripts/build-release.ps1`。
- 补齐缺失模块(进行中):声音提醒、全屏回退时的任务栏闪烁与提示音、下次启动时的崩溃恢复提示。
- 新增测试项目 `ElasticBreath.Tests`(xUnit)。
- 新增 CI/CD GitHub Actions 工作流。
- 新增文档:README、LICENSE(MIT)、CONTRIBUTING、CHANGELOG、ARCHITECTURE、USER_GUIDE、SECURITY、i18n 指南。
- 新增 `ElasticBreath.DemoRenderer` 离线截图生成工具:复用渲染核心生成 README 展示用图,背景为合成渐变壁纸,无任何真实桌面/任务栏/窗口内容,零隐私风险。支持 `--bg <路径>` 指定自定义背景图测试不同壁纸下的效果,输出文件名追加 `--<basename>` 后缀避免覆盖默认版本。
- 新增 `docs/screenshots/`:六种状态 PNG、顶部进度条五联对比 PNG、Warning 脉冲 GIF,由 DemoRenderer 生成,像素级与实机一致。
- 新增 `scripts/render-demo.ps1`:展示截图生成脚本入口,封装构建与运行流程,支持 `-Bg`/`-Out`/`-NoBuild` 参数,便于多图测试。
- 新增“关于”窗口(`UI/AboutWindow.xaml` / `.xaml.cs`)与元数据读取服务 `Services/AppMetaService.cs`:版本、作者、仓库链接、许可证摘要与简介在窗口打开时从应用基目录下的 `app.meta.json` 实时读取;`app.meta.json` 通过 csproj `<Content Include>` 复制到输出目录。仓库链接以 WPF `Hyperlink` 呈现,点击通过系统 shell 委托给默认浏览器打开(程序自身不发起 HTTP 请求),旁附“复制地址”按钮;另提供“复制版本信息”(版本+作者+仓库+许可+OS+运行时,便于反馈 bug 时附上下文)与“打开崩溃日志文件夹”(指向 `%TEMP%\ElasticBreath\crash\`)两个便捷入口。元数据字段缺失时对应行自动折叠,文件不可用时全部回退为空值而不抛异常。同步新增 15 个 `about.*` i18n 键(zh-CN/en-US 对称),更新 `docs/i18n.md` 键总数与命名约定表,补充 `SECURITY.md` 关于系统浏览器边界的说明。
- 关于窗口新增应用图标显示:从输出目录下的 `Resource/icon.ico` 读取多帧图标,选取像素宽度最大(最清晰)的帧,以 `Stretch="Uniform"` + `BitmapScalingMode="HighQuality"` 缩放到 56×56 容器内,保证按比例缩放不裁切。
- `AppMetaService` 新增程序集属性回退:`app.meta.json` 缺失、为空(0 字节)或解析失败时,`version`/`copyright`/`shortDescription` 三个字段回退到程序集属性(csproj 的 `<InformationalVersion>`/`<Copyright>`/`<Description>`),保证元数据文件被破坏时关于界面仍能显示版本号而非“版本未知”。`authors`/`repository`/`license` 无对应程序集属性,缺失时由 UI 折叠对应行。同步新增 6 个测试用例覆盖回退场景。
- 关于窗口移除“简介”行(信息与 README 重复且占空间);“复制地址”按钮移至仓库链接下方一行,避免 URL 较长时与按钮并排溢出(窗口保持 480 宽)。
- 重写“功能说明”窗口内容与渲染:从单一 TextBlock 升级为 FlowDocument,小标题段(`【...】`/`[...]`开头)加粗着色,正文段常规,段落间有间距,阅读层次清晰。内容全面重写为基于 USER_GUIDE/STATE_MACHINE 真实行为:新手 30 秒上手、四种状态说明、关键设计(没有关闭按钮)、智能感知(离开/归来/锁屏/远程控制)、值得探索的特性(算式输入/多屏/全屏/推迟机制)、理想使用场景、数据与隐私。zh-CN/en-US 对称同步。

### Changed

- 抽取边缘覆盖层像素渲染逻辑到独立项目 `ElasticBreath.Rendering`(`EdgeOverlayPixelRenderer`):主应用 Layered Window 与离线截图工具共用同一份渲染代码,保证实机与截图像素级一致;`EdgeOverlayWindow.xaml.cs` 改为委托调用,删除原内联的 `FillPixels`/`DrawProgressBar`/`BlendPixel`/`ResolveVisual`。
- 暂停态移除灰色边缘光晕:`EdgeOverlayPixelRenderer.ResolveVisual` 对 `Paused` 状态改为返回 `default`(等同 `Hidden`),不再绘制灰色边框。灰色弱视觉反而显得突兀,暂停时保持无视觉干扰更自然。同步更新 design.md / USER_GUIDE.md 中暂停态视觉描述。
- 多屏行为改为"双屏同步呼吸":副屏提示不再以 700ms 硬切频闪,`SecondaryMonitorFlashService` 改为当鼠标不在主控屏时,仅在鼠标实际所在的副屏显示与主浮层一致的呼吸边框(覆盖状态与光晕厚度 `ResolveGlowThickness` 均同步);设置项 `settings.secondary_flash` 文案改为"副屏同步呼吸提醒";新增纯决策函数 `ResolveVisibleState` 并补充 xUnit 用例。同步更新 design.md §5.5/§8.3,USER_GUIDE.md §8/§9.4,ARCHITECTURE.md §2.2/§2.4/§8,i18n zh-CN/en-US 的 `settings.secondary_flash` 与 help.body 多屏段落。
- 默认最大边缘厚度由 `80px` 提高到 `160px`:强提醒(工作硬性/休息超时)的视觉冲击更明显;`ElasticBreathSettings.Sanitize` 允许范围 `12~600` 不变,离线演示图按实机一半比例改用 `thickness=80`。同步更新 design.md / USER_GUIDE.md。
- 明确框架依赖发布的运行时前提:README 与 USER_GUIDE 的"系统要求"改为直接写明需要 **.NET 8 Desktop Runtime (x64)**(Releases 中的便携版为框架依赖单文件发布,不含运行时),并补上下载地址与 `winget install Microsoft.DotNet.DesktopRuntime.8` 一行命令;同时补上 Release 说明中的中英双语运行要求。

### Fixed

- 修复多屏异 DPI 下副屏呼吸边框错位到主屏侧边的 bug(双根因,已上机复现验证):
  1. **`UpdateLayeredWindow` 的 `pptDst` 传 (0,0)**:该参数是分层窗口的"新屏幕位置",`RenderLayeredWindow` 每帧提交都会把窗口重新钉到主屏左上角。主屏 overlay 的正确位置恰好是 (0,0),因此主屏从不出错;副屏(位于负坐标或非原点)则被每帧拽回主屏原点,以全尺寸位图覆盖主屏一侧,即"副屏没有呼吸、主屏侧边多了一块呼吸边框"。现传入目标屏幕的真实物理原点(`_boundsPx.Left/Top`),位置与位图原子性提交,不再依赖 `SetWindowPos` 先行定位。
  2. **未声明 DPI 感知清单**:进程以 SystemAware 运行,WinForms `Screen.Bounds` 对非系统 DPI 的显示器返回 DPI 虚拟化坐标(副屏物理 1600x2560@150% 被压缩为 1333x2133),位图尺寸随之错误、在 150% 屏上被拉伸模糊。现新增 `ElasticBreath.App/app.manifest` 声明 `PerMonitorV2`,`Screen.Bounds`、`SetWindowPos` 与 `UpdateLayeredWindow` 位图统一使用物理像素,副屏窗口精确全屏覆盖对应显示器。
  附加修复:`ToastWindow.ShowMessage` 与 `CornerIndicatorWindow.ShowAt` 增加 `dpiScale` 参数(由 `Win32Native.GetDpiScaleForScreen` 经 `MonitorFromPoint`/`GetDpiForMonitor` 查询),把物理像素换算为 WPF DIP 后再设置 `Left`/`Top`,避免 PMv2 下这两个 WPF 窗口错位;`SecondaryMonitorFlashService` 新增 `CloseStaleWindows` 关闭已拔除显示器的残留窗口。同步补充 `SECURITY.md` 只读 DPI 查询调用的边界说明与 `ARCHITECTURE.md` §8"多屏 DPI"小节。
- 修复边缘光晕渐变失效(实机表现为"透明度一样、渐变消失"):`UpdateLayeredWindow` 使用 `AC_SRC_ALPHA`(premultiplied alpha)模式,但 `EdgeOverlayPixelRenderer.Render` 写入的是 straight alpha(RGB 未乘以 alpha),导致 alpha 变化对最终显示颜色几乎无影响。现统一输出 premultiplied BGRA,四边渐变从边缘高亮平滑过渡到背景色;同步更新 `BlendPixel`(premultiplied over 操作)与 `DemoRenderer.CompositeOnto`(premultiplied over),保证实机与离线截图一致。
- 修复"暂停提醒"按钮误切到空闲态:`BreathEngine.SetRemindersPaused(true)` 原实现调用 `StopToIdle()`,导致界面显示"空闲"且清零周期计时(而状态机中不存在"工作中无操作自动转空闲"的规则,空闲会在用户操作后自动转回工作)。现改为无论当前状态如何均进入"暂停"状态并记住暂停前状态;点击"恢复提醒"时回到暂停前状态(工作→工作、休息→休息、其余回空闲)。同步更新引擎注释与 4 个状态机测试用例。
- 功能说明窗口恢复"关键设计"中遗漏的角落悬停说明(新手误删):补齐"把鼠标移到屏幕任一角停留约 1.5 秒,出现倒计时圆环填满即切换"及"触发后需移出角落区域才能再次触发"两条,zh-CN/en-US 对称同步。
- 重新设计角落悬停触发为**仅左上角**并新增视觉指示圆 `UI/CornerIndicatorWindow.xaml(.cs)`:圆心位于屏幕左上角(用户可见右下角四分之一)的半透明实心圆,进入角落时弹性胀大到半径 20px(短暂过冲再回弹),悬停期间颜色由灰(`#7F7F7F` 55%)渐变为主题绿(`#32B265` 80%),变绿瞬间完成切换,切换后保持绿色直到鼠标移出,移出后弹性收回。窗口置顶、点击穿透、不抢焦点,由 `MainWindow` 250ms 角落轮询驱动 `ShowAt`/`Retract`。右上角(邻近关闭按钮)、右下角("显示桌面"热区)、左下角(开始菜单)一律不再触发。
- 同步清理角落相关表述:`CornerTriggerService.DetectCorner` 仅返回 "LT",`GetHoverProgress` 触发后保持进度 `1.0` 使圆保持绿色直到鼠标移开;i18n 更新 `hint.corner`、`settings.corner_hover_seconds`(左上角停留触发时长)、`settings.enable_corner_hover`(启用左上角悬停触发)与 help.body 角落说明(zh-CN/en-US 对称);更新 USER_GUIDE/STATE_MACHINE/README/ARCHITECTURE/design.md 中角落触发相关描述;`CornerTriggerServiceTests` 改为仅左上角用例并新增"其他角落不触发""触发后保持绿色直到移开"用例。
- 修复左上角指示圆不可见:`CornerIndicatorWindow` 原用 WPF Storyboard(`Begin(this, true)`)驱动动画,但动画在窗口首次 `Show()` 的同一调用栈内启动、视觉树尚未就绪时会静默失败,导致 `Opacity`/`Scale` 停留在初始 0 值,圆完全不可见。改为 `DispatcherTimer` 逐帧手动驱动(与 `EdgeOverlayWindow` 同一模式),每帧直接设置缩放与透明度,并保留弹性胀大/收回与灰→绿渐变效果。

## [1.0.0] - 2026-08-11

首个正式版本。在 0.9.0 基线之上完成功能裁剪与体验收敛。

### Added

- 主界面新增"关于"按钮入口(位于"功能说明"右侧),为后续"关于"窗口预留接入点,当前暂未实现具体行为。

### Changed

- 版本号统一升级为 `1.0.0`(`Version` / `AssemblyVersion` / `FileVersion` / `InformationalVersion`)。
- 设置窗口默认尺寸收紧至与最小尺寸一致(`600×520`),开启即为紧凑形态,不再首次开启过大。
- 更新"功能说明"文案:补充角落悬停 1.5 秒触发的具体行为说明,标注当前版本号 1.0.0。

### Removed

- 移除"推迟"功能:删除 `PostponeService`、`EngineSnapshot.Postpone` 字段、`BreathEngine.TryPostpone()`、主界面"推迟"按钮及相关 i18n 键与单元测试。自动休息触发不再受推迟冷却限制。
- 移除角落悬停倒计时圆环视觉(`CornerRingWindow`):角落悬停触发功能保留,但不再渲染进度圆环。删除 `CornerRingWindow.xaml` / `.xaml.cs` 及 `MainWindow` 中的接线。

## [0.9.0] - 2026-08-06

本次维护阶段之前的基线快照,记录已有的全部功能。

### Added

- 状态机:实现 `Idle` / `Working` / `Resting` / `Paused` 四态流转,作为"水位预警模型"的核心调度框架。
- 边缘辉光与顶部进度条:通过分层窗口(layered window)在屏幕边缘绘制水位辉光与顶部进度条,直观反映剩余可工作时长。
- 角落悬停触发:鼠标悬停在屏幕指定角落可触发休息倒计时。
- 多显示器自适应:主显示器绘制辉光,副显示器同步闪烁,适配多屏办公场景。
- 会话锁定处理:在系统锁定/解锁时正确暂停与恢复计时。
- 双语国际化:内置 `zh-CN`(简体中文)与 `en-US`(English)两套语言包,各 117 个键,对称一致。
- 算术表达式设置:数值型配置项以原始算术表达式存储(如 `35*60`),便于阅读,由 `SettingsStore` 配合 `ExpressionEvaluator` 解析。
- 设置窗口与帮助窗口:提供图形化设置入口与帮助说明窗口。
- 托盘图标:系统托盘图标支持快捷操作与状态展示。
- 崩溃日志:`CrashLogger` 将崩溃信息写入 `%TEMP%\ElasticBreath\crash\`。

[_0.9.0 作为本次维护阶段之前的基线快照保留。_]
