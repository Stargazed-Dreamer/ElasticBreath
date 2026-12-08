using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ElasticBreath.App.Domain;
using ElasticBreath.App.Interop;
using ElasticBreath.App.Services;
using ElasticBreath.App.UI;
using ElasticBreath.Rendering;
using Drawing = System.Drawing;
using MediaColor = System.Windows.Media.Color;
using Forms = System.Windows.Forms;

namespace ElasticBreath.App;

/// <summary>
/// 应用程序的主窗口类，负责管理界面显示、系统托盘交互、引擎状态监控以及各种用户操作的处理。
/// </summary>
public partial class MainWindow : Window
{
    private readonly SettingsStore _settingsStore;
    private readonly ElasticBreathSettings _settings;
    private readonly LocalizationService _localization;
    private readonly BreathEngine _engine;
    private readonly CornerTriggerService _cornerTrigger;
    private readonly SecondaryMonitorFlashService _secondaryFlashService;
    private readonly SessionMonitor _sessionMonitor;
    private readonly EdgeOverlayWindow _overlayWindow;
    private readonly ToastWindow _toastWindow;
    private readonly CornerIndicatorWindow _cornerIndicator;
    private readonly System.Windows.Threading.DispatcherTimer _engineTickTimer;
    private readonly System.Windows.Threading.DispatcherTimer _cornerPollTimer;

    private Forms.NotifyIcon? _trayIcon;
    private bool _exitRequested;
    private IntPtr _mainWindowHandle;
    private string? _lastCursorScreenName;

    /// <summary>
    /// 主窗口构造函数，负责初始化应用程序所需的核心服务、引擎、UI组件和事件订阅。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        // 初始化并加载应用程序设置
        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        // 根据设置加载对应语言包，实现界面本地化
        _localization = new LocalizationService();
        _localization.Load(_settings.Language);

        // 创建远程输入过滤服务
        var remoteFilter = new RemoteInputFilterService();
        // 初始化呼吸检测引擎，关联设置和输入监控器（包含远程过滤）
        _engine = new BreathEngine(_settings, new InputMonitor(remoteFilter));
        // 初始化屏幕角落触发服务
        _cornerTrigger = new CornerTriggerService();
        // 初始化副屏闪烁提醒服务
        _secondaryFlashService = new SecondaryMonitorFlashService();
        // 初始化用户会话监控，跟踪系统锁定/解锁状态
        _sessionMonitor = new SessionMonitor();
        // 初始化屏幕边缘覆盖层窗口
        _overlayWindow = new EdgeOverlayWindow();
        // 初始化提示消息窗口
        _toastWindow = new ToastWindow();
        _cornerIndicator = new CornerIndicatorWindow();
        _engineTickTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _cornerPollTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };

        _engine.SnapshotChanged += OnSnapshotChanged;
        _engineTickTimer.Tick += (_, _) => _engine.Tick();
        _cornerPollTimer.Tick += OnCornerPollTimerTick;
        _sessionMonitor.SessionEventOccurred += OnSessionEventOccurred;

        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    private void OnSessionEventOccurred(object? sender, SessionEventKind kind)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => _engine.HandleSessionEvent(kind));
            return;
        }

        _engine.HandleSessionEvent(kind);
    }

    /// <summary>
    /// 当窗口加载完成时调用的事件处理方法。用于初始化窗口相关组件、启动必要服务并设置初始状态。
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 获取当前窗口的句柄，用于后续系统级交互
        _mainWindowHandle = new WindowInteropHelper(this).Handle;
        // 初始化系统托盘图标
        InitializeTrayIcon();
        // 应用本地化设置，根据当前区域调整界面语言
        ApplyLocalization();
        _engine.Start();
        _engineTickTimer.Start();
        _cornerPollTimer.Start();
        // 使用引擎的快照数据渲染初始界面状态
        RenderSnapshot(_engine.Snapshot);
        // 根据引擎快照更新覆盖层和通知信息
        UpdateOverlayAndNotifications(_engine.Snapshot);

        // 崩溃恢复：扫描上次未处理的崩溃日志，若有则弹出提示窗口
        ShowCrashRecoveryIfNeeded();
    }

    /// <summary>
    /// 扫描崩溃日志目录，若存在未处理的崩溃记录则弹出 <see cref="CrashRecoveryWindow"/>。
    /// 设计参考：design.md §7（"下次启动提示"）。
    /// </summary>
    private void ShowCrashRecoveryIfNeeded()
    {
        try
        {
            var entries = CrashRecoveryService.ListPendingCrashes();
            if (entries.Count == 0)
                return;
            var window = new CrashRecoveryWindow(_localization, entries);
            window.Owner = this;
            window.Show();
        }
        catch
        {
            // 崩溃恢复提示本身失败不应影响主程序启动
        }
    }

    /// <summary>
    /// 处理窗口关闭事件，根据设置决定是否退出或最小化到系统托盘。
    /// </summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // 如果已经请求退出，则直接返回，避免重复处理
        if (_exitRequested)
        {
            return;
        }

        // 如果设置为关闭时退出，则设置退出标志并返回
        if (_settings.CloseBehaviorOnMainWindowClose == CloseBehavior.Exit)
        {
            _exitRequested = true;
            return;
        }

        // 取消关闭操作，静默隐藏到托盘（不弹气泡通知）
        e.Cancel = true;
        Hide();
    }

    /// <summary>
    /// 窗口关闭时执行的清理操作
    /// 停止计时器、释放资源、关闭所有子窗口并清理系统托盘图标
    /// </summary>
    private void OnClosed(object? sender, EventArgs e)
    {
        _engineTickTimer.Stop();
        _cornerPollTimer.Stop();
        _overlayWindow.Close();
        // 关闭提示窗口
        _toastWindow.Close();
        // 关闭左上角指示圆窗口
        _cornerIndicator.Close();
        // 释放二级闪烁服务资源
        _secondaryFlashService.Dispose();
        // 释放会话监控器资源
        _sessionMonitor.Dispose();

        // 如果系统托盘图标存在则进行清理
        if (_trayIcon is not null)
        {
            // 隐藏托盘图标
            _trayIcon.Visible = false;
            // 释放托盘图标资源
            _trayIcon.Dispose();
            // 将引用置空以协助垃圾回收
            _trayIcon = null;
        }
    }

    /// <summary>
    /// 初始化系统托盘图标，包括图标加载、事件绑定和菜单重建
    /// </summary>
    private void InitializeTrayIcon()
    {
        // 防止重复初始化，如果托盘图标已存在则直接返回
        if (_trayIcon is not null)
        {
            return;
        }

        // 获取图标文件路径：程序目录下Resource文件夹中的icon.ico
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Resource", "icon.ico");
        // 如果图标文件存在则加载，否则使用系统默认应用程序图标
        var icon = System.IO.File.Exists(iconPath) ? new Drawing.Icon(iconPath) : Drawing.SystemIcons.Application;

        // 创建NotifyIcon实例并设置基本属性
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = icon,    // 设置托盘图标
            Visible = true  // 使图标在系统托盘中可见
        };

        // 为托盘图标绑定鼠标点击事件处理
        _trayIcon.MouseClick += (_, args) =>
        {
            // 当用户左键单击托盘图标时恢复主窗口
            if (args.Button == Forms.MouseButtons.Left)
            {
                RestoreFromTray();
            }
        };

        // 重建托盘图标的右键菜单
        RebuildTrayMenu();
    }

    /// <summary>
    /// 重建系统托盘菜单，包括创建菜单、添加菜单项和设置托盘图标属性。
    /// </summary>
    private void RebuildTrayMenu()
    {
        // 检查托盘图标是否为空，如果是则直接返回
        if (_trayIcon is null)
        {
            return;
        }

        // 创建新的上下文菜单
        var menu = new Forms.ContextMenuStrip();
        // 添加打开菜单项，点击时恢复窗口
        menu.Items.Add(_localization.T("tray.open"), null, (_, _) => RestoreFromTray());
        // 添加退出菜单项，点击时退出应用
        menu.Items.Add(_localization.T("tray.exit"), null, (_, _) => ExitFromTray());

        // 设置托盘图标提示文本
        _trayIcon.Text = _localization.T("tray.tip");
        // 将上下文菜单关联到托盘图标
        _trayIcon.ContextMenuStrip = menu;
    }

    /// <summary>
    /// 从系统托盘恢复窗口并激活它。
    /// </summary>
    public void RestoreFromTray()
    {
        // 显示窗口
        Show();
        // 检查窗口状态是否为最小化
        if (WindowState == WindowState.Minimized)
        {
            // 如果是，将窗口状态设置为正常
            WindowState = WindowState.Normal;
        }
        // 激活窗口以获取焦点
        Activate();
    }

    /// <summary>
    /// 从系统托盘退出应用程序，设置退出请求标志并关闭窗口。
    /// </summary>
    private void ExitFromTray()
    {
        // 设置退出请求标志为真，表示应用请求退出
        _exitRequested = true;
        // 关闭当前窗口，触发退出流程
        Close();
    }

    /// <summary>
    /// 处理引擎快照变化事件的方法。
    /// 当快照数据发生更新时调用此方法，负责渲染新的快照并更新界面相关元素。
    /// </summary>
    /// <param name="sender">事件发送者对象，可能为空</param>
    /// <param name="snapshot">包含最新数据的引擎快照对象</param>
    private void OnSnapshotChanged(object? sender, EngineSnapshot snapshot)
    {
        // 当引擎快照发生变化时触发此事件处理方法
        // 渲染接收到的快照数据
        RenderSnapshot(snapshot);
        // 根据快照状态更新界面覆盖层和系统通知
        UpdateOverlayAndNotifications(snapshot);
    }

    /// <summary>
    /// 250ms 轮询：同步副屏鼠标跨屏跟随，并检测主控屏左上角悬停触发。
    /// </summary>
    private void OnCornerPollTimerTick(object? sender, EventArgs e)
    {
        var snapshot = _engine.Snapshot;
        var targetScreen = DisplayTargetService.GetTargetScreen(_settings.PreferredDisplay);
        if (targetScreen is null)
        {
            _cornerTrigger.Reset();
            _cornerIndicator.Retract();
            return;
        }

        // 250ms 检测鼠标跨屏：当副屏跟随开启且光标切换到另一块屏时，立即同步副屏光晕而非等待下一秒引擎 Tick
        if (_settings.EnableSecondaryMonitorFlash && Win32Native.TryGetCursorPosition(out var cursorPt))
        {
            var cursorScreenName = Forms.Screen.FromPoint(new Drawing.Point(cursorPt.X, cursorPt.Y)).DeviceName;
            if (!string.Equals(cursorScreenName, _lastCursorScreenName, StringComparison.OrdinalIgnoreCase))
            {
                _lastCursorScreenName = cursorScreenName;
                var overlayState = ResolveOverlayState(snapshot);
                var effectiveRestGlow = ResolveEffectiveRestEdgeGlow(snapshot, _settings.EnableRestEdgeGlow);
                var hideForFullscreen = _settings.FullscreenHideMode
                    && DisplayTargetService.IsFullscreenForeground(targetScreen, _mainWindowHandle);
                _secondaryFlashService.Update(
                    _settings,
                    targetScreen,
                    overlayState,
                    hideForFullscreen || !_settings.EnableEdgeGlow,
                    ResolveGlowThickness(snapshot),
                    _mainWindowHandle,
                    effectiveRestGlow);
            }
        }

        // 仅在启用角落悬停、处于工作/休息态且未被全屏隐身抑制时检测左上角触发
        if (!_settings.EnableCornerHover
            || snapshot.State is not (ElasticBreathState.Working or ElasticBreathState.Resting)
            || (_settings.FullscreenHideMode && DisplayTargetService.IsFullscreenForeground(targetScreen, _mainWindowHandle)))
        {
            _cornerTrigger.Reset();
            _cornerIndicator.Retract();
            return;
        }

        var b = targetScreen.Bounds;
        var bounds = new ScreenRect(b.Left, b.Top, b.Width, b.Height);
        var dpiScale = Win32Native.GetDpiScaleForScreen(b);
        var cursor = Forms.Cursor.Position;

        // 先推进角落状态机，再读取同拍进度，消除进入/离开 1 拍（250ms）视觉滞后
        var triggered = _cornerTrigger.TryTrigger(
            bounds,
            new ScreenPoint(cursor.X, cursor.Y),
            _settings.CornerHoverDuration);

        if (triggered)
        {
            var state = _engine.TriggerCornerTransition();
            _cornerIndicator.ShowAt(b.Left, b.Top, 1.0, dpiScale);
            _toastWindow.ShowMessage(
                _localization.Tf("notify.corner_switched", ResolveStateText(state)),
                b,
                dpiScale);
            return;
        }

        var hover = _cornerTrigger.GetHoverProgress(_settings.CornerHoverDuration);
        if (hover.Corner is not null)
        {
            _cornerIndicator.ShowAt(b.Left, b.Top, hover.Progress, dpiScale);
        }
        else
        {
            _cornerIndicator.Retract();
        }
    }

    /// <summary>
    /// 应用本地化设置，更新界面中所有文本元素的语言显示。
    /// </summary>
    private void ApplyLocalization()
    {
        Title = _localization.T("app.title");
        AppNameText.Text = _localization.T("app.name");
        AppSubtitleText.Text = _localization.T("app.subtitle");
        TodayTitleText.Text = _localization.T("today.title");
        CornerHintText.Text = _localization.T("hint.corner");
        TrayHintText.Text = _localization.T("hint.tray");

        StartWorkButton.Content = _localization.T("button.start_work");
        StartRestButton.Content = _localization.T("button.start_rest");
        StopButton.Content = _localization.T("button.stop_idle");
        OpenSettingsButton.Content = _localization.T("button.open_settings");
        OpenHelpButton.Content = _localization.T("button.open_help");
        OpenAboutButton.Content = _localization.T("button.open_about");
        RebuildTrayMenu();

        /* 重新渲染以更新动态按钮文本 */
        RenderSnapshot(_engine.Snapshot);
    }

    /// <summary>
    /// 根据提供的引擎快照对象，渲染并更新UI界面的状态信息。
    /// </summary>
    /// <param name="snapshot">引擎快照对象，包含当前状态、计时器、待处理事件等数据。</param>
    private void RenderSnapshot(EngineSnapshot snapshot)
    {
        // 解析状态文本并设置到UI元素
        var stateText = ResolveStateText(snapshot.State);
        StateText.Text = _localization.Tf("state.prefix", stateText);
        CenterStateText.Text = ResolveCenterStateText(snapshot.State);
        // 设置今日工作和休息时间
        TodayWorkText.Text = _localization.Tf("today.work", FormatDuration(snapshot.TotalWorkingToday, false));
        TodayRestText.Text = _localization.Tf("today.rest", FormatDuration(snapshot.TotalRestingToday, false));
        PauseRemindersButton.Content = snapshot.State == ElasticBreathState.Paused
            ? _localization.T("button.resume_work")
            : _localization.T("button.pause_work");

        if (snapshot.State == ElasticBreathState.Paused)
        {
            StartWorkButton.Content = snapshot.StateBeforePause == ElasticBreathState.Working
                ? _localization.T("button.resume_work")
                : _localization.T("button.start_work");
            StartRestButton.Content = snapshot.StateBeforePause == ElasticBreathState.Resting
                ? _localization.T("button.resume_rest")
                : _localization.T("button.start_rest");
        }
        else
        {
            StartWorkButton.Content = snapshot.State == ElasticBreathState.Working
                ? _localization.T("button.pause_work")
                : _localization.T("button.start_work");
            StartRestButton.Content = snapshot.State == ElasticBreathState.Resting
                ? _localization.T("button.pause_rest")
                : _localization.T("button.start_rest");
        }

        PendingText.Text = string.Empty;
        if (snapshot.DetectionProbe is not null)
        {
            var probeElapsed = (int)Math.Floor(snapshot.DetectionProbe.Elapsed.TotalSeconds);
            var probeRequired = (int)Math.Ceiling(snapshot.DetectionProbe.Required.TotalSeconds);
            PendingText.Text = _localization.Tf(snapshot.DetectionProbe.MessageKey, probeElapsed, probeRequired);
        }

        if (snapshot.SessionLocked)
        {
            PendingText.Text = _localization.T("status.session_locked");
        }

        var showRestElapsed = snapshot.State == ElasticBreathState.Resting
            || (snapshot.State == ElasticBreathState.Paused && snapshot.StateBeforePause == ElasticBreathState.Resting);
        var elapsed = showRestElapsed ? snapshot.RestingCycleElapsed : snapshot.WorkingCycleElapsed;
        TimerText.Text = FormatDuration(elapsed, true);
        PressureText.Text = _localization.Tf("pressure.prefix", ResolvePressureText(snapshot));

        var progress = snapshot.State switch
        {
            ElasticBreathState.Working => snapshot.WorkingProgressRatio(_settings.MaxWorkThreshold),
            ElasticBreathState.Resting => snapshot.RestingProgressRatio(_settings.RestOvertimeThreshold),
            ElasticBreathState.Paused when snapshot.StateBeforePause == ElasticBreathState.Working => snapshot.WorkingProgressRatio(_settings.MaxWorkThreshold),
            ElasticBreathState.Paused when snapshot.StateBeforePause == ElasticBreathState.Resting => snapshot.RestingProgressRatio(_settings.RestOvertimeThreshold),
            _ => 0
        };
        ProgressArc.Stroke = new SolidColorBrush(ResolveProgressColor(snapshot));
        ProgressArc.Data = BuildArcGeometry(new System.Windows.Point(140, 140), 106, progress);
    }

    private void UpdateOverlayAndNotifications(EngineSnapshot snapshot)
    {
        var targetScreen = DisplayTargetService.GetTargetScreen(_settings.PreferredDisplay);
        if (targetScreen is null)
        {
            MonitorText.Text = string.Empty;
            _overlayWindow.UpdateOverlay(
                EdgeOverlayState.Hidden,
                enableEdgeGlow: false,
                showTopProgress: false,
                topProgressRatio: 0,
                glowThickness: 0,
                baseOpacity: _settings.OverlayOpacity,
                hideAll: true,
                enableRestEdgeGlow: false);
            _secondaryFlashService.Dispose();
            return;
        }

        MonitorText.Text = _localization.Tf("monitor.target", targetScreen.DeviceName);

        var dpiScale = Win32Native.GetDpiScaleForScreen(targetScreen.Bounds);
        _overlayWindow.SetBounds(targetScreen.Bounds, dpiScale);
        _overlayWindow.ConfigureReTopmost(_settings.EnablePeriodicReTopmost, _settings.ReTopmostIntervalSeconds);

        var hideForFullscreen = _settings.FullscreenHideMode && DisplayTargetService.IsFullscreenForeground(targetScreen, _mainWindowHandle);
        var overlayState = ResolveOverlayState(snapshot);
        var effectiveRestGlow = ResolveEffectiveRestEdgeGlow(snapshot, _settings.EnableRestEdgeGlow);
        var showTopProgress = ResolveShowTopProgress(snapshot, _settings);
        var topProgressRatio = snapshot.State switch
        {
            ElasticBreathState.Working => snapshot.WorkingProgressRatio(_settings.MaxWorkThreshold),
            ElasticBreathState.Resting => snapshot.RestingProgressRatio(_settings.RestOvertimeThreshold),
            _ => 0
        };
        var glowThickness = ResolveGlowThickness(snapshot);

        _overlayWindow.UpdateOverlay(
            overlayState,
            _settings.EnableEdgeGlow,
            showTopProgress,
            topProgressRatio,
            glowThickness,
            _settings.OverlayOpacity,
            hideForFullscreen,
            effectiveRestGlow);

        _secondaryFlashService.Update(
            _settings,
            targetScreen,
            overlayState,
            hideForFullscreen || !_settings.EnableEdgeGlow,
            glowThickness,
            _mainWindowHandle,
            effectiveRestGlow);
    }

    /// <summary>
    /// 计算并返回光晕的厚度值（像素）。
    /// 该方法根据引擎快照的当前状态和工作/休息压力级别，
    /// 动态决定光晕厚度。当处于工作超限或休息超时状态时，
    /// 厚度会根据超时程度逐渐增长至最大值。
    /// </summary>
    /// <param name="snapshot">包含当前引擎状态、工作/休息时间等信息的快照对象</param>
    /// <returns>光晕厚度（像素），范围从基础值到最大值</returns>
    private int ResolveGlowThickness(EngineSnapshot snapshot)
    {
        // 获取配置的最大光晕厚度
        var max = _settings.GlowMaxThicknessPixels;
        // 计算基础厚度：最大值的三分之一，但介于12和最大值之间
        var baseThickness = Math.Clamp(max / 3, 12, max);

        /* Hard 警示：工作超过最大阈值后，渗透宽度逐步增长到上限 */
        // 当处于工作状态且工作压力等级为Hard时，根据超时时间增加厚度
        if (snapshot.State == ElasticBreathState.Working && snapshot.WorkingPressure == WorkingPressureLevel.Hard)
        {
            // 计算已超过最大工作阈值的时间
            var overtime = snapshot.WorkingCycleElapsed - _settings.MaxWorkThreshold;
            // 将超时秒数映射到0-1的比例，每120秒达到最大比例
            var ratio = Math.Clamp(overtime.TotalSeconds / 120d, 0, 1);
            // 基础厚度加上按比例增长的额外厚度
            return (int)Math.Round(baseThickness + ((max - baseThickness) * ratio));
        }

        /* 休息超时：渗透宽度逐步增长到上限 */
        // 当处于休息状态且休息压力等级为Overtime时，根据超时时间增加厚度
        if (snapshot.State == ElasticBreathState.Resting && snapshot.RestPressure == RestPressureLevel.Overtime)
        {
            // 计算已超过休息超时阈值的时间
            var overtime = snapshot.RestingCycleElapsed - _settings.RestOvertimeThreshold;
            // 将超时秒数映射到0-1的比例，每120秒达到最大比例
            var ratio = Math.Clamp(overtime.TotalSeconds / 120d, 0, 1);
            // 基础厚度加上按比例增长的额外厚度
            return (int)Math.Round(baseThickness + ((max - baseThickness) * ratio));
        }

        // 非超时状态，返回基础厚度
        return baseThickness;
    }

    /// <summary>
    /// 根据 ElasticBreathState 枚举值，返回对应的本地化状态文本。
    /// </summary>
    /// <param name="state">要解析的状态枚举值。</param>
    /// <returns>本地化文本字符串；若状态未定义，则返回状态名称的字符串表示。</returns>
    private string ResolveStateText(ElasticBreathState state)
        // 使用 switch 表达式根据状态枚举返回相应的本地化文本
        => state switch
        {
            ElasticBreathState.Idle => _localization.T("state.idle"), // 空闲状态
            ElasticBreathState.Working => _localization.T("state.working"), // 工作状态
            ElasticBreathState.Paused => _localization.T("state.paused"), // 暂停状态
            ElasticBreathState.Resting => _localization.T("state.resting"), // 休息状态
            _ => state.ToString() // 兜底处理：对于未定义的状态，返回状态名称
        };

    /// <summary>
    /// 根据弹性呼吸状态获取对应的本地化中心状态显示文本。
    /// </summary>
    /// <param name="state">弹性呼吸状态枚举值。</param>
    /// <returns>对应状态的本地化显示文本。</returns>
    private string ResolveCenterStateText(ElasticBreathState state)
        // 使用 switch 表达式匹配不同的状态枚举值
        => state switch
        {
            // 当状态为空闲时，返回空闲的本地化文本
            ElasticBreathState.Idle => _localization.T("center.state.idle"),
            // 当状态为工作中时，返回工作中的本地化文本
            ElasticBreathState.Working => _localization.T("center.state.working"),
            // 当状态为暂停时，返回暂停的本地化文本
            ElasticBreathState.Paused => _localization.T("center.state.paused"),
            // 当状态为休息中时，返回休息中的本地化文本
            ElasticBreathState.Resting => _localization.T("center.state.resting"),
            // 对于其他未明确处理的状态，将状态名转为大写字符串返回作为后备
            _ => state.ToString().ToUpperInvariant()
        };

    /// <summary>
    /// 根据引擎快照的状态和压力级别，返回对应的本地化压力文本。
    /// </summary>
    /// <param name="snapshot">包含当前状态和压力级别信息的引擎快照。</param>
    /// <returns>对应状态和压力级别的本地化压力文本。</returns>
    private string ResolvePressureText(EngineSnapshot snapshot)
        => snapshot.State switch
        {
            // 当状态为工作且压力为安全级别时，返回安全压力文本
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe => _localization.T("pressure.safe"),
            // 当状态为工作且压力为警告级别时，返回警告压力文本
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Warning => _localization.T("pressure.warning"),
            // 当状态为工作且压力为其他级别时，返回困难压力文本
            ElasticBreathState.Working => _localization.T("pressure.hard"),
            // 当状态为休息且压力为基本级别时，返回基本压力文本
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Base => _localization.T("pressure.base"),
            // 当状态为休息且压力为弹性级别时，返回弹性压力文本
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Elastic => _localization.T("pressure.elastic"),
            // 当状态为休息且压力为其他级别时，返回超时压力文本
            ElasticBreathState.Resting => _localization.T("pressure.overtime"),
            // 当状态为暂停时，返回暂停压力文本
            ElasticBreathState.Paused => _localization.T("pressure.paused"),
            // 其他未匹配的状态，默认返回空闲压力文本
            _ => _localization.T("pressure.idle")
        };

    private static bool ResolveShowTopProgress(EngineSnapshot snapshot, ElasticBreathSettings settings)
        => snapshot.State switch
        {
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe
                => settings.EnableTopProgressBarInWork && settings.EnableTopProgressBarInWorkSafe,
            ElasticBreathState.Working => settings.EnableTopProgressBarInWork,
            ElasticBreathState.Resting => settings.EnableTopProgressBarInRest,
            _ => false
        };

    private static bool ResolveEffectiveRestEdgeGlow(EngineSnapshot snapshot, bool enableRestEdgeGlow)
    {
        // Q4: 手动开启休息绿晕后，检测到归来活动的首秒即刻隐藏休息绿晕（顶部进度条仍按配置独立控制）
        if (snapshot.State == ElasticBreathState.Resting && snapshot.DetectionProbe is not null)
        {
            return false;
        }

        return enableRestEdgeGlow;
    }

    private static EdgeOverlayState ResolveOverlayState(EngineSnapshot snapshot)
        => snapshot.State switch
        {
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe => EdgeOverlayState.WorkSafe,
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Warning => EdgeOverlayState.Warning,
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Hard => EdgeOverlayState.Hard,
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Base => EdgeOverlayState.RestBase,
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Elastic => EdgeOverlayState.RestElastic,
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Overtime => EdgeOverlayState.RestOvertime,
            ElasticBreathState.Paused => EdgeOverlayState.Paused,
            _ => EdgeOverlayState.Hidden
        };

    /// <summary>
    /// 根据弹性呼吸引擎的快照信息，解析并返回相应的进度条颜色。
    /// </summary>
    /// <param name="snapshot">弹性呼吸引擎的快照，包含状态和压力等级信息。</param>
    /// <returns>一个表示对应状态的颜色值（MediaColor）。</returns>
    private static MediaColor ResolveProgressColor(EngineSnapshot snapshot)
        // 使用 switch 表达式，根据快照中的状态和压力等级组合，匹配并返回对应颜色。
        => snapshot.State switch
        {
            // 工作状态 (Working) 下，根据工作压力等级细分
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe => MediaColor.FromRgb(50, 178, 101), // 工作状态 & 压力安全：绿色
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Warning => MediaColor.FromRgb(237, 144, 57), // 工作状态 & 压力警告：橙色
            ElasticBreathState.Working => MediaColor.FromRgb(224, 64, 64), // 工作状态 & 其他压力（如危险）：红色
            // 休息状态 (Resting) 下，根据静息压力等级细分
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Base => MediaColor.FromRgb(54, 179, 102), // 休息状态 & 基础压力：绿色
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Elastic => MediaColor.FromRgb(41, 201, 105), // 休息状态 & 弹性压力：绿色
            ElasticBreathState.Resting => MediaColor.FromRgb(35, 169, 94), // 休息状态 & 其他压力等级：绿色
            // 暂停状态 (Paused)
            ElasticBreathState.Paused => MediaColor.FromRgb(130, 130, 130), // 暂停状态：灰色
            // 默认情况（兜底）
            _ => MediaColor.FromRgb(120, 160, 140) // 未匹配到其他条件：浅绿色
        };

    /// <summary>
    /// 格式化时间跨度为可读字符串。
    /// </summary>
    /// <param name="span">要格式化的时间跨度。</param>
    /// <param name="shortStyle">指示是否使用短格式。短格式为"分:秒"，长格式为"时:分:秒"。</param>
    /// <returns>格式化后的时间字符串。</returns>
    private static string FormatDuration(TimeSpan span, bool shortStyle)
        // 根据 shortStyle 参数选择不同的格式化方式
        => shortStyle
            // 短格式：显示总分钟数和秒数，例如 "05:30"
            ? $"{(int)span.TotalMinutes:00}:{span.Seconds:00}"
            // 长格式：显示总小时数、分钟和秒数，例如 "01:05:30"
            : $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";

    /// <summary>
    /// 根据给定的中心点、半径和进度比例，构建表示进度弧的几何图形。
    /// </summary>
    /// <param name="center">圆弧的中心点。</param>
    /// <param name="radius">圆弧的半径。</param>
    /// <param name="progressRatio">进度比例，范围从0到1。</param>
    /// <returns>表示进度弧的几何图形对象。</returns>
    private static Geometry BuildArcGeometry(System.Windows.Point center, double radius, double progressRatio)
    {
        // 将进度比例限制在0到1之间
        progressRatio = Math.Clamp(progressRatio, 0, 1);

        // 进度比例为0或负数时，返回空几何图形
        if (progressRatio <= 0)
        {
            return Geometry.Empty;
        }

        // 进度比例非常接近1时，使用完整的椭圆几何图形以提高性能和显示平滑度
        if (progressRatio >= 0.9999)
        {
            return new EllipseGeometry(center, radius, radius);
        }

        // 起始角固定为-90度（即12点钟方向）
        var startAngle = -90d;
        // 根据进度比例计算结束角度
        var endAngle = startAngle + (360d * progressRatio);

        // 根据角度计算圆弧的起点和终点坐标
        var start = PointOnCircle(center, radius, startAngle);
        var end = PointOnCircle(center, radius, endAngle);

        // 判断是否为大弧：当进度比例大于0.5时，弧线超过半圆，需要标记为大弧
        var largeArc = progressRatio > 0.5;

        // 创建路径图形，设置起点，并明确不闭合路径
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        // 添加弧线段，参数依次为：终点、尺寸（x半径，y半径）、旋转角、大弧标志、扫描方向（顺时针）、是否立即绘制
        figure.Segments.Add(new ArcSegment(end, new System.Windows.Size(radius, radius), 0, largeArc, SweepDirection.Clockwise, true));

        // 将路径图形封装为几何图形并返回
        return new PathGeometry(new[] { figure });
    }

    /// <summary>
    /// 计算圆上指定角度对应的点坐标。
    /// </summary>
    /// <param name="center">圆的中心点坐标。</param>
    /// <param name="radius">圆的半径。</param>
    /// <param name="angleDegrees">角度值（以度为单位）。</param>
    /// <returns>圆上对应角度的点坐标。</returns>
    private static System.Windows.Point PointOnCircle(System.Windows.Point center, double radius, double angleDegrees)
    {
        // 将角度转换为弧度
        var rad = angleDegrees * Math.PI / 180d;
        // 使用三角函数计算圆上点的坐标并返回
        return new System.Windows.Point(center.X + (radius * Math.Cos(rad)), center.Y + (radius * Math.Sin(rad)));
    }

    private void StartWorkButton_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.Snapshot.State == ElasticBreathState.Working)
        {
            _engine.Pause();
        }
        else
        {
            _engine.StartWorkingManual();
        }
    }

    private void StartRestButton_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.Snapshot.State == ElasticBreathState.Resting)
        {
            _engine.Pause();
        }
        else
        {
            _engine.StartRestingManual();
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => _engine.StopToIdle();

    private void PauseRemindersButton_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.Snapshot.State == ElasticBreathState.Paused)
        {
            _engine.Resume();
        }
        else
        {
            _engine.Pause();
        }
    }

    /// <summary>
    /// 处理打开设置按钮点击事件，显示设置窗口并应用设置。
    /// </summary>
    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        // 创建设置窗口实例，并设置所有者为当前窗口
        var dialog = new SettingsWindow(_settings, _localization) { Owner = this };
        // 订阅设置应用事件，当设置应用时调用 ApplySettings 方法
        dialog.SettingsApplied += (_, _) => ApplySettings();
        // 显示设置对话框，并忽略返回值
        _ = dialog.ShowDialog();
    }

    /// <summary>
    /// 应用设置，包括保存当前设置、加载本地化资源、更新界面文本、渲染快照和更新覆盖与通知。
    /// </summary>
    private void ApplySettings()
    {
        // 保存当前设置到设置存储
        _settingsStore.Save(_settings);
        // 加载指定语言的本地化资源
        _localization.Load(_settings.Language);
        // 应用本地化更改到界面
        ApplyLocalization();
        // 更新待处理文本显示设置已保存的消息
        PendingText.Text = _localization.T("status.settings_saved");
        // 渲染引擎的当前快照
        RenderSnapshot(_engine.Snapshot);
        // 更新覆盖层和通知基于引擎快照
        UpdateOverlayAndNotifications(_engine.Snapshot);
    }

    /// <summary>
    /// 当帮助按钮被点击时调用此方法，用于打开帮助窗口。
    /// </summary>
    /// <param name="sender">事件的发送者</param>
    /// <param name="e">路由事件参数</param>
    private void OpenHelpButton_Click(object sender, RoutedEventArgs e)
    {
        // 创建帮助窗口实例，设置本地化参数和所有者为当前窗口
        var dialog = new HelpWindow(_localization) { Owner = this };
        // 显示帮助窗口对话框
        _ = dialog.ShowDialog();
    }

    /// <summary>
    /// 关于按钮点击事件：打开关于窗口，展示版本、作者、仓库链接、许可证与简介。
    /// 所有元数据在窗口构造时从 <c>app.meta.json</c> 实时读取。
    /// </summary>
    private void OpenAboutButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AboutWindow(_localization, new AppMetaService()) { Owner = this };
        _ = dialog.ShowDialog();
    }
}
