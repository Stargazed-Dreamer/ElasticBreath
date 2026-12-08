using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ElasticBreath.App.Domain;
using ElasticBreath.App.Services;
using ElasticBreath.App.UI;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;

namespace ElasticBreath.App;

/// <summary>
/// 应用程序主窗口：负责状态呈现与用户交互，将覆盖层、托盘与状态映射分别委托给独立协作模块。
/// </summary>
public partial class MainWindow : Window, IDisposable
{
    private const double RingCenter = 112d;
    private const double RingRadius = 97d;

    private readonly SettingsStore _settingsStore;
    private readonly ElasticBreathSettings _settings;
    private readonly LocalizationService _localization;
    private readonly BreathEngine _engine;
    private readonly SessionMonitor _sessionMonitor;
    private readonly OverlayCoordinator _overlayCoordinator;
    private readonly TrayIconController _trayIcon;
    private readonly DispatcherTimer _engineTickTimer;
    private readonly SolidColorBrush _progressBrush = new(MediaColor.FromRgb(206, 201, 190));

    private bool _exitRequested;
    private bool _disposed;
    private IntPtr _mainWindowHandle;
    private string? _targetDisplayName;
    private string? _transientStatusMessage;
    private DateTime _transientStatusUntilUtc;

    public MainWindow()
    {
        InitializeComponent();
        ProgressArc.Stroke = _progressBrush;

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        _localization = new LocalizationService();
        _localization.Load(_settings.Language);

        var remoteFilter = new RemoteInputFilterService();
        _engine = new BreathEngine(_settings, new InputMonitor(remoteFilter));
        _sessionMonitor = new SessionMonitor();
        _trayIcon = new TrayIconController();
        _overlayCoordinator = new OverlayCoordinator(
            _settings,
            _localization,
            () => _engine.Snapshot,
            () => _engine.TriggerCornerTransition(),
            () => _mainWindowHandle,
            displayName => _targetDisplayName = displayName);

        _engineTickTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };

        _engine.SnapshotChanged += OnSnapshotChanged;
        _engineTickTimer.Tick += (_, _) => _engine.Tick();
        _sessionMonitor.SessionEventOccurred += OnSessionEventOccurred;
        _trayIcon.OpenRequested += (_, _) => RestoreFromTray();
        _trayIcon.ExitRequested += (_, _) => ExitFromTray();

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

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _mainWindowHandle = new WindowInteropHelper(this).Handle;
        _trayIcon.Initialize(
            _localization.T("tray.tip"),
            _localization.T("tray.open"),
            _localization.T("tray.exit"));

        ApplyLocalization();
        _engine.Start();
        _engineTickTimer.Start();
        _overlayCoordinator.Start();
        _overlayCoordinator.Update(_engine.Snapshot);
        RenderSnapshot(_engine.Snapshot);

        ShowCrashRecoveryIfNeeded();
    }

    private void ShowCrashRecoveryIfNeeded()
    {
        try
        {
            var entries = CrashRecoveryService.ListPendingCrashes();
            if (entries.Count == 0)
            {
                return;
            }

            var window = new CrashRecoveryWindow(_localization, entries)
            {
                Owner = this
            };
            window.Show();
        }
        catch
        {
            // 崩溃恢复窗口自身异常不得阻断主程序启动
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_exitRequested)
        {
            return;
        }

        if (_settings.CloseBehaviorOnMainWindowClose == CloseBehavior.Exit)
        {
            _exitRequested = true;
            return;
        }

        e.Cancel = true;
        Hide();
    }

    private void OnClosed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _engineTickTimer.Stop();
        _overlayCoordinator.Dispose();
        _sessionMonitor.Dispose();
        _trayIcon.Dispose();
        GC.SuppressFinalize(this);
    }

    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        RenderSnapshot(_engine.Snapshot);
    }

    private void ExitFromTray()
    {
        _exitRequested = true;
        Close();
    }

    private void OnSnapshotChanged(object? sender, EngineSnapshot snapshot)
    {
        _overlayCoordinator.Update(snapshot);
        if (IsVisible)
        {
            RenderSnapshot(snapshot);
        }
    }

    private void ApplyLocalization()
    {
        Title = _localization.T("app.title");
        AppNameText.Text = _localization.T("app.name");
        AppSubtitleText.Text = _localization.T("app.subtitle");
        TodayTitleText.Text = _localization.T("today.title");
        CornerHintText.Text = _localization.T("hint.corner");
        TrayHintText.Text = _localization.T("hint.tray");

        OpenSettingsButton.Content = _localization.T("button.open_settings");
        OpenHelpButton.Content = _localization.T("button.open_help");
        OpenAboutButton.Content = _localization.T("button.open_about");

        _trayIcon.UpdateLocalization(
            _localization.T("tray.tip"),
            _localization.T("tray.open"),
            _localization.T("tray.exit"));

        RenderSnapshot(_engine.Snapshot);
    }

    private void RenderSnapshot(EngineSnapshot snapshot)
    {
        var stateText = _localization.T(SnapshotViewMapper.ResolveStateTextKey(snapshot.State));
        StateText.Text = _localization.Tf("state.prefix", stateText);
        PressureText.Text = _localization.Tf("pressure.prefix", _localization.T(SnapshotViewMapper.ResolvePressureTextKey(snapshot)));
        CenterStateText.Text = _localization.T(SnapshotViewMapper.ResolveCenterStateTextKey(snapshot.State));

        TodayWorkText.Text = _localization.Tf("today.work", SnapshotViewMapper.FormatDuration(snapshot.TotalWorkingToday, shortStyle: false));
        TodayRestText.Text = _localization.Tf("today.rest", SnapshotViewMapper.FormatDuration(snapshot.TotalRestingToday, shortStyle: false));
        MonitorText.Text = string.IsNullOrEmpty(_targetDisplayName)
            ? string.Empty
            : _localization.Tf("monitor.target", _targetDisplayName);

        var elapsed = SnapshotViewMapper.ResolveDisplayedCycleElapsed(snapshot);
        TimerText.Text = SnapshotViewMapper.FormatDuration(elapsed, shortStyle: true);

        var rgb = SnapshotViewMapper.ResolveProgressRgb(snapshot);
        _progressBrush.Color = MediaColor.FromRgb(rgb.R, rgb.G, rgb.B);
        var ringProgress = SnapshotViewMapper.ResolveRingProgressRatio(snapshot, _settings);
        ProgressArc.Data = BuildArcGeometry(new System.Windows.Point(RingCenter, RingCenter), RingRadius, ringProgress);

        ApplyActionButtons(SnapshotViewMapper.ResolveActionButtons(snapshot));
        UpdateStatusBanner(snapshot);
        CornerHintText.Visibility = _settings.EnableCornerHover ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyActionButtons(ActionBarState actions)
    {
        BindActionButton(PrimaryActionButton, actions.Primary);
        BindActionButton(SecondaryActionButton, actions.Secondary);
        BindActionButton(TertiaryActionButton, actions.Tertiary);
    }

    private void BindActionButton(WpfButton button, ActionButtonSpec spec)
    {
        button.Tag = spec.Command;
        button.Content = string.IsNullOrEmpty(spec.LabelKey) ? string.Empty : _localization.T(spec.LabelKey);
        button.Visibility = spec.IsVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateStatusBanner(EngineSnapshot snapshot)
    {
        string? message = null;
        var isPositiveFeedback = false;

        if (snapshot.SessionLocked)
        {
            message = _localization.T("status.session_locked");
        }
        else if (snapshot.DetectionProbe is not null)
        {
            var probeElapsed = (int)Math.Floor(snapshot.DetectionProbe.Elapsed.TotalSeconds);
            var probeRequired = (int)Math.Ceiling(snapshot.DetectionProbe.Required.TotalSeconds);
            message = _localization.Tf(snapshot.DetectionProbe.MessageKey, probeElapsed, probeRequired);
        }
        else if (!string.IsNullOrEmpty(_transientStatusMessage) && DateTime.UtcNow <= _transientStatusUntilUtc)
        {
            message = _transientStatusMessage;
            isPositiveFeedback = true;
        }
        else
        {
            _transientStatusMessage = null;
        }

        if (string.IsNullOrEmpty(message))
        {
            StatusBanner.Visibility = Visibility.Collapsed;
            PendingText.Text = string.Empty;
            return;
        }

        StatusBanner.Background = (System.Windows.Media.Brush)FindResource(isPositiveFeedback ? "AccentSoftBrush" : "WarningBgBrush");
        PendingText.Foreground = (System.Windows.Media.Brush)FindResource(isPositiveFeedback ? "AccentBrush" : "WarningTextBrush");
        PendingText.Text = message;
        StatusBanner.Visibility = Visibility.Visible;
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not WpfButton { Tag: ActionCommand command })
        {
            return;
        }

        switch (command)
        {
            case ActionCommand.StartWork:
                _engine.StartWorkingManual();
                break;
            case ActionCommand.StartRest:
                _engine.StartRestingManual();
                break;
            case ActionCommand.Pause:
                _engine.Pause();
                break;
            case ActionCommand.Resume:
                _engine.Resume();
                break;
            case ActionCommand.StopToIdle:
                _engine.StopToIdle();
                break;
        }
    }

    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_settings, _localization) { Owner = this };
        dialog.SettingsApplied += (_, _) => ApplySettings();
        _ = dialog.ShowDialog();
    }

    private void ApplySettings()
    {
        _settingsStore.Save(_settings);
        _localization.Load(_settings.Language);
        _transientStatusMessage = _localization.T("status.settings_saved");
        _transientStatusUntilUtc = DateTime.UtcNow.AddSeconds(3);
        _overlayCoordinator.Update(_engine.Snapshot);
        ApplyLocalization();
    }

    private void OpenHelpButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new HelpWindow(_localization) { Owner = this };
        _ = dialog.ShowDialog();
    }

    private void OpenAboutButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AboutWindow(_localization, new AppMetaService()) { Owner = this };
        _ = dialog.ShowDialog();
    }

    private static Geometry BuildArcGeometry(System.Windows.Point center, double radius, double progressRatio)
    {
        progressRatio = Math.Clamp(progressRatio, 0, 1);
        if (progressRatio <= 0)
        {
            return Geometry.Empty;
        }

        if (progressRatio >= 0.9999)
        {
            return new EllipseGeometry(center, radius, radius);
        }

        const double startAngle = -90d;
        var endAngle = startAngle + (360d * progressRatio);
        var start = PointOnCircle(center, radius, startAngle);
        var end = PointOnCircle(center, radius, endAngle);
        var largeArc = progressRatio > 0.5;

        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new System.Windows.Size(radius, radius), 0, largeArc, SweepDirection.Clockwise, true));
        return new PathGeometry([figure]);
    }

    private static System.Windows.Point PointOnCircle(System.Windows.Point center, double radius, double angleDegrees)
    {
        var rad = angleDegrees * Math.PI / 180d;
        return new System.Windows.Point(center.X + (radius * Math.Cos(rad)), center.Y + (radius * Math.Sin(rad)));
    }
}
