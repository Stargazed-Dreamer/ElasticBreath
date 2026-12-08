using System.Drawing;
using System.Windows.Threading;
using ElasticBreath.App.Domain;
using ElasticBreath.App.Interop;
using ElasticBreath.App.UI;
using ElasticBreath.Rendering;
using Forms = System.Windows.Forms;

namespace ElasticBreath.App.Services;

/// <summary>
/// 覆盖层与多屏交互协调器：
/// 统一托管主控屏边缘覆盖层、副屏呼吸同步、左上角悬停触发/指示圆与 Toast 通知，
/// 将所有屏幕定位、DPI 换算与 250ms 轮询从 MainWindow 中剥离。
/// </summary>
internal sealed class OverlayCoordinator : IDisposable
{
    private readonly ElasticBreathSettings _settings;
    private readonly LocalizationService _localization;
    private readonly Func<EngineSnapshot> _getSnapshot;
    private readonly Func<ElasticBreathState> _triggerCornerTransition;
    private readonly Func<IntPtr> _getIgnoredWindowHandle;
    private readonly Action<string?> _onTargetDisplayChanged;

    private readonly CornerTriggerService _cornerTrigger = new();
    private readonly SecondaryMonitorFlashService _secondaryFlashService = new();
    private readonly EdgeOverlayWindow _overlayWindow = new();
    private readonly ToastWindow _toastWindow = new();
    private readonly CornerIndicatorWindow _cornerIndicator = new();
    private readonly DispatcherTimer _pollTimer;

    private string? _lastCursorScreenName;
    private bool _disposed;

    public OverlayCoordinator(
        ElasticBreathSettings settings,
        LocalizationService localization,
        Func<EngineSnapshot> getSnapshot,
        Func<ElasticBreathState> triggerCornerTransition,
        Func<IntPtr> getIgnoredWindowHandle,
        Action<string?> onTargetDisplayChanged)
    {
        _settings = settings;
        _localization = localization;
        _getSnapshot = getSnapshot;
        _triggerCornerTransition = triggerCornerTransition;
        _getIgnoredWindowHandle = getIgnoredWindowHandle;
        _onTargetDisplayChanged = onTargetDisplayChanged;

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _pollTimer.Tick += OnPollTimerTick;
    }

    public void Start() => _pollTimer.Start();

    public void Update(EngineSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        var targetScreen = DisplayTargetService.GetTargetScreen(_settings.PreferredDisplay);
        if (targetScreen is null)
        {
            _onTargetDisplayChanged(null);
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

        _onTargetDisplayChanged(targetScreen.DeviceName);

        var dpiScale = Win32Native.GetDpiScaleForScreen(targetScreen.Bounds);
        _overlayWindow.SetBounds(targetScreen.Bounds, dpiScale);
        _overlayWindow.ConfigureReTopmost(_settings.EnablePeriodicReTopmost, _settings.ReTopmostIntervalSeconds);

        var ignoredHwnd = _getIgnoredWindowHandle();
        var hideForFullscreen = _settings.FullscreenHideMode
            && DisplayTargetService.IsFullscreenForeground(targetScreen, ignoredHwnd);
        var overlayState = SnapshotViewMapper.ResolveOverlayState(snapshot);
        var effectiveRestGlow = SnapshotViewMapper.ResolveEffectiveRestEdgeGlow(snapshot, _settings.EnableRestEdgeGlow);
        var showTopProgress = SnapshotViewMapper.ResolveShowTopProgress(snapshot, _settings);
        var topProgressRatio = SnapshotViewMapper.ResolveTopProgressRatio(snapshot, _settings);
        var glowThickness = SnapshotViewMapper.ResolveGlowThickness(snapshot, _settings);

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
            ignoredHwnd,
            effectiveRestGlow);
    }

    private void OnPollTimerTick(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = _getSnapshot();
        var targetScreen = DisplayTargetService.GetTargetScreen(_settings.PreferredDisplay);
        if (targetScreen is null)
        {
            _cornerTrigger.Reset();
            _cornerIndicator.Retract();
            return;
        }

        var ignoredHwnd = _getIgnoredWindowHandle();

        // 250ms 检测鼠标跨屏：光标切到另一块屏时立即同步副屏呼吸，而非等待下一秒引擎 Tick
        if (_settings.EnableSecondaryMonitorFlash && Win32Native.TryGetCursorPosition(out var cursorPt))
        {
            var cursorScreenName = Forms.Screen.FromPoint(new Point(cursorPt.X, cursorPt.Y)).DeviceName;
            if (!string.Equals(cursorScreenName, _lastCursorScreenName, StringComparison.OrdinalIgnoreCase))
            {
                _lastCursorScreenName = cursorScreenName;
                var overlayState = SnapshotViewMapper.ResolveOverlayState(snapshot);
                var effectiveRestGlow = SnapshotViewMapper.ResolveEffectiveRestEdgeGlow(snapshot, _settings.EnableRestEdgeGlow);
                var hideForFullscreen = _settings.FullscreenHideMode
                    && DisplayTargetService.IsFullscreenForeground(targetScreen, ignoredHwnd);
                _secondaryFlashService.Update(
                    _settings,
                    targetScreen,
                    overlayState,
                    hideForFullscreen || !_settings.EnableEdgeGlow,
                    SnapshotViewMapper.ResolveGlowThickness(snapshot, _settings),
                    ignoredHwnd,
                    effectiveRestGlow);
            }
        }

        // 仅在启用角落悬停、处于工作/休息态且未被全屏隐身抑制时检测左上角触发
        if (!_settings.EnableCornerHover
            || snapshot.State is not (ElasticBreathState.Working or ElasticBreathState.Resting)
            || (_settings.FullscreenHideMode && DisplayTargetService.IsFullscreenForeground(targetScreen, ignoredHwnd)))
        {
            _cornerTrigger.Reset();
            _cornerIndicator.Retract();
            return;
        }

        var b = targetScreen.Bounds;
        var bounds = new ScreenRect(b.Left, b.Top, b.Width, b.Height);
        var dpiScale = Win32Native.GetDpiScaleForScreen(b);
        var cursor = Forms.Cursor.Position;

        // 先推进角落状态机，再读取同拍进度，消除进入/离开 1 拍视觉滞后
        var triggered = _cornerTrigger.TryTrigger(
            bounds,
            new ScreenPoint(cursor.X, cursor.Y),
            _settings.CornerHoverDuration);

        if (triggered)
        {
            var state = _triggerCornerTransition();
            _cornerIndicator.ShowAt(b.Left, b.Top, 1.0, dpiScale);
            var stateText = _localization.T(SnapshotViewMapper.ResolveStateTextKey(state));
            _toastWindow.ShowMessage(
                _localization.Tf("notify.corner_switched", stateText),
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pollTimer.Stop();
        _overlayWindow.Close();
        _toastWindow.Close();
        _cornerIndicator.Close();
        _secondaryFlashService.Dispose();
    }
}
