using System.Diagnostics;
using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ElasticBreath.App.Interop;
using ElasticBreath.Rendering;

namespace ElasticBreath.App.UI;

/// <summary>
/// 边缘光晕与顶部进度条覆盖层窗口，使用 Win32 UpdateLayeredWindow 直接渲染 premultiplied BGRA 像素。
/// 主副屏共享单调相位纪元实现同相呼吸，纯光晕路径使用 SourceConstantAlpha 实现零像素重绘动画。
/// </summary>
public partial class EdgeOverlayWindow : Window
{
    /// <summary>主副屏共享的单调动画基准时间戳，保证呼吸相位连续不每秒重置，且多屏严格同相。</summary>
    private static readonly long SharedAnimationEpochTimestamp = Stopwatch.GetTimestamp();

    private readonly record struct RenderCacheKey(
        byte R,
        byte G,
        byte B,
        byte A,
        byte BarR,
        byte BarG,
        byte BarB,
        byte BarA,
        int GlowThickness,
        bool EnableEdgeGlow,
        bool ShowTopProgress,
        int FillWidthPx,
        int Left,
        int Top,
        int Width,
        int Height,
        int DpiKey);

    private readonly record struct StaticGlowPatternKey(
        byte R,
        byte G,
        byte B,
        int GlowThickness,
        int Width,
        int Height);

    private readonly DispatcherTimer _animationTimer;
    private readonly DispatcherTimer _reTopmostTimer;
    private bool _reTopmostEnabled;
    private int _reTopmostIntervalSeconds = 5;

    private double _baseOpacity = 0.35;
    private int _glowThickness = 80;
    private EdgeOverlayState _state = EdgeOverlayState.Hidden;
    private bool _enableEdgeGlow = true;
    private bool _enableRestEdgeGlow;
    private bool _showTopProgress;
    private Rectangle _boundsPx = new(0, 0, 1, 1);
    private double _topProgressRatio;
    private double _dpiScale = 1.0;

    private IntPtr _hwnd;
    private IntPtr _hdcMem;
    private IntPtr _hBitmap;
    private IntPtr _oldBitmap;
    private IntPtr _pixels;
    private int _bitmapWidth;
    private int _bitmapHeight;

    private bool _hasLastFrame;
    private RenderCacheKey _lastFrameKey;
    private bool _hasStaticGlowPattern;
    private StaticGlowPatternKey _staticGlowKey;

    public EdgeOverlayWindow()
    {
        InitializeComponent();

        // 15 FPS（~66ms）满足 <= 15 FPS 低功耗红线且保证 1~3 秒正弦呼吸平滑
        _animationTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(66)
        };
        _animationTimer.Tick += (_, _) => RenderFrame();

        _reTopmostTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _reTopmostTimer.Tick += (_, _) =>
        {
            if (_hwnd != IntPtr.Zero && IsVisible)
            {
                Win32Native.ForceTopmost(_hwnd);
            }
        };

        SourceInitialized += OnSourceInitialized;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        Win32Native.SetLayered(_hwnd);
    }

    /// <summary>配置周期性重新置顶；仅在窗口可见时真正启动定时器。</summary>
    public void ConfigureReTopmost(bool enabled, int intervalSeconds)
    {
        intervalSeconds = Math.Max(1, intervalSeconds);
        if (_reTopmostEnabled == enabled && _reTopmostIntervalSeconds == intervalSeconds)
        {
            SyncReTopmostTimer();
            return;
        }

        _reTopmostEnabled = enabled;
        _reTopmostIntervalSeconds = intervalSeconds;
        _reTopmostTimer.Stop();
        _reTopmostTimer.Interval = TimeSpan.FromSeconds(intervalSeconds);
        SyncReTopmostTimer();
    }

    /// <summary>设置覆盖层目标屏幕物理边界；仅尺寸变化时才重建 DIB，同尺寸换屏不重分配内存。</summary>
    public void SetBounds(Rectangle bounds, double dpiScale = 1.0)
    {
        _dpiScale = dpiScale > 0 ? dpiScale : 1.0;
        if (_boundsPx != bounds)
        {
            _boundsPx = bounds;
        }
    }

    /// <summary>根据最新状态、开关与进度更新覆盖层显隐、动画与帧渲染。</summary>
    public void UpdateOverlay(
        EdgeOverlayState state,
        bool enableEdgeGlow,
        bool showTopProgress,
        double topProgressRatio,
        int glowThickness,
        double baseOpacity,
        bool hideAll,
        bool enableRestEdgeGlow = false)
    {
        _state = state;
        _enableEdgeGlow = enableEdgeGlow;
        _enableRestEdgeGlow = enableRestEdgeGlow;
        _showTopProgress = showTopProgress;
        _glowThickness = glowThickness;
        _baseOpacity = baseOpacity;
        _topProgressRatio = topProgressRatio;

        var visual = EdgeOverlayPixelRenderer.ResolveVisual(state, enableRestEdgeGlow);
        var barVisual = showTopProgress ? EdgeOverlayPixelRenderer.ResolveProgressBarVisual(state) : default;
        var hasGlow = enableEdgeGlow && visual.AlphaFactor > 0 && glowThickness > 0;
        var hasBar = showTopProgress && barVisual.Alpha > 0;
        var shouldShowWindow = !hideAll && (hasGlow || hasBar);

        if (!shouldShowWindow)
        {
            HideAndReleaseResources();
            return;
        }

        var needsAnimation = hasGlow && (visual.PulsePeriod > 0 || visual.Blink);
        if (needsAnimation && !_animationTimer.IsEnabled)
        {
            _animationTimer.Start();
        }
        else if (!needsAnimation && _animationTimer.IsEnabled)
        {
            _animationTimer.Stop();
        }

        if (!IsVisible)
        {
            // 若句柄已存在，先刷好新帧再 Show，避免 1 帧旧图残影
            if (_hwnd != IntPtr.Zero)
            {
                RenderFrame(allowWhileHidden: true);
            }

            Show();
            SyncReTopmostTimer();
        }

        RenderFrame();
    }

    private void HideAndReleaseResources()
    {
        _animationTimer.Stop();
        _reTopmostTimer.Stop();

        if (IsVisible)
        {
            Hide();
        }

        _hasLastFrame = false;
        ReleaseGdiResources();
    }

    private void SyncReTopmostTimer()
    {
        if (_reTopmostEnabled && IsVisible)
        {
            if (!_reTopmostTimer.IsEnabled)
            {
                _reTopmostTimer.Start();
            }
        }
        else if (_reTopmostTimer.IsEnabled)
        {
            _reTopmostTimer.Stop();
        }
    }

    private void RenderFrame(bool allowWhileHidden = false)
    {
        if (_hwnd == IntPtr.Zero || (!IsVisible && !allowWhileHidden))
        {
            return;
        }

        var w = _boundsPx.Width;
        var h = _boundsPx.Height;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var visual = EdgeOverlayPixelRenderer.ResolveVisual(_state, _enableRestEdgeGlow);
        var hasGlow = _enableEdgeGlow && visual.AlphaFactor > 0 && _glowThickness > 0;
        byte finalAlpha = 0;

        if (hasGlow)
        {
            var elapsed = Stopwatch.GetElapsedTime(SharedAnimationEpochTimestamp);
            var opacityFactor = EdgeOverlayPixelRenderer.ComputeOpacityFactor(
                visual.AlphaFactor, visual.PulsePeriod, visual.Blink, elapsed);
            finalAlpha = (byte)Math.Clamp(_baseOpacity * opacityFactor * 255, 0, 255);
        }

        var barVisual = _showTopProgress ? EdgeOverlayPixelRenderer.ResolveProgressBarVisual(_state) : default;
        var hasBar = _showTopProgress && barVisual.Alpha > 0;
        var barLayout = hasBar
            ? EdgeOverlayPixelRenderer.ComputeProgressBarLayout(w, h, _dpiScale, _topProgressRatio)
            : default;

        var frameKey = new RenderCacheKey(
            hasGlow ? visual.R : (byte)0,
            hasGlow ? visual.G : (byte)0,
            hasGlow ? visual.B : (byte)0,
            finalAlpha,
            hasBar ? barVisual.R : (byte)0,
            hasBar ? barVisual.G : (byte)0,
            hasBar ? barVisual.B : (byte)0,
            hasBar ? barVisual.Alpha : (byte)0,
            hasGlow ? _glowThickness : 0,
            hasGlow,
            hasBar,
            barLayout.FillWidth,
            _boundsPx.Left,
            _boundsPx.Top,
            w,
            h,
            (int)Math.Round(_dpiScale * 100));

        if (_hasLastFrame && frameKey == _lastFrameKey)
        {
            return;
        }

        EnsureGdiResources(w, h);
        if (_hBitmap == IntPtr.Zero || _hdcMem == IntPtr.Zero || _pixels == IntPtr.Zero)
        {
            return;
        }

        if (hasGlow && !hasBar)
        {
            // 纯光晕零重绘快速路径：将 alpha=255 模板预绘到 DIB 一次，后续呼吸帧仅通过 SourceConstantAlpha 由 DWM 调制
            var patternKey = new StaticGlowPatternKey(visual.R, visual.G, visual.B, _glowThickness, w, h);
            if (!_hasStaticGlowPattern || patternKey != _staticGlowKey)
            {
                unsafe
                {
                    EdgeOverlayPixelRenderer.Render(
                        (byte*)_pixels, w, h,
                        visual.R, visual.G, visual.B, 255,
                        _glowThickness, enableEdgeGlow: true,
                        showTopProgress: false, topProgressRatio: 0,
                        barVisual: default, dpiScale: _dpiScale, clearFullBuffer: true);
                }

                _staticGlowKey = patternKey;
                _hasStaticGlowPattern = true;
                Win32Native.RenderLayeredWindow(_hwnd, _hdcMem, w, h, _boundsPx.Left, _boundsPx.Top, finalAlpha);
            }
            else if (!Win32Native.UpdateLayeredWindowOpacity(_hwnd, _boundsPx.Left, _boundsPx.Top, finalAlpha))
            {
                Win32Native.RenderLayeredWindow(_hwnd, _hdcMem, w, h, _boundsPx.Left, _boundsPx.Top, finalAlpha);
            }
        }
        else
        {
            // 含独立顶部进度条路径：进度条保持恒定 alpha，不随光晕脉动变暗
            _hasStaticGlowPattern = false;
            unsafe
            {
                EdgeOverlayPixelRenderer.Render(
                    (byte*)_pixels, w, h,
                    visual.R, visual.G, visual.B, finalAlpha,
                    _glowThickness, enableEdgeGlow: hasGlow,
                    showTopProgress: hasBar, topProgressRatio: _topProgressRatio,
                    barVisual: barVisual, dpiScale: _dpiScale, clearFullBuffer: true);
            }

            Win32Native.RenderLayeredWindow(_hwnd, _hdcMem, w, h, _boundsPx.Left, _boundsPx.Top, 255);
        }

        _lastFrameKey = frameKey;
        _hasLastFrame = true;
    }

    private void EnsureGdiResources(int width, int height)
    {
        if (_hBitmap != IntPtr.Zero && _hdcMem != IntPtr.Zero && _bitmapWidth == width && _bitmapHeight == height)
        {
            return;
        }

        ReleaseGdiResources();

        var hdc = Win32Native.CreateMemoryDc();
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        var hBmp = Win32Native.CreateArgbBitmap(width, height, out var pixels);
        if (hBmp == IntPtr.Zero || pixels == IntPtr.Zero)
        {
            Win32Native.DestroyGdiObject(hBmp);
            Win32Native.DestroyMemoryDc(hdc);
            return;
        }

        _oldBitmap = Win32Native.SelectGdiObject(hdc, hBmp);
        _hdcMem = hdc;
        _hBitmap = hBmp;
        _pixels = pixels;
        _bitmapWidth = width;
        _bitmapHeight = height;
        _hasStaticGlowPattern = false;
        _hasLastFrame = false;
    }

    private void ReleaseGdiResources()
    {
        if (_hdcMem != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero)
            {
                _ = Win32Native.SelectGdiObject(_hdcMem, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }

            Win32Native.DestroyMemoryDc(_hdcMem);
            _hdcMem = IntPtr.Zero;
        }

        if (_hBitmap != IntPtr.Zero)
        {
            Win32Native.DestroyGdiObject(_hBitmap);
            _hBitmap = IntPtr.Zero;
        }

        _pixels = IntPtr.Zero;
        _bitmapWidth = 0;
        _bitmapHeight = 0;
        _hasStaticGlowPattern = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        _animationTimer.Stop();
        _reTopmostTimer.Stop();
        ReleaseGdiResources();
        base.OnClosed(e);
    }
}
