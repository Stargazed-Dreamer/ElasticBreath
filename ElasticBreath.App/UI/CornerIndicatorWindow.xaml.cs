using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ElasticBreath.App.Interop;
using MediaColor = System.Windows.Media.Color;

namespace ElasticBreath.App.UI;

/// <summary>
/// 左上角悬停触发的视觉指示器：物理像素定位适配异 DPI 多屏，复用单一笔刷避免轮询堆分配。
/// </summary>
public partial class CornerIndicatorWindow : Window
{
    private static readonly MediaColor Gray = MediaColor.FromArgb((byte)(255 * 0.55), 0x7F, 0x7F, 0x7F);
    private static readonly MediaColor ThemeGreen = MediaColor.FromArgb((byte)(255 * 0.85), 0x2F, 0x7D, 0x5B);

    private const double OvershootScale = 1.2;
    private const double AppearOvershootMs = 90;
    private const double AppearSettleMs = 150;
    private const double RetractBounce1Ms = 30;
    private const double RetractBounce2Ms = 30;
    private const double RetractShrinkMs = 140;

    private readonly SolidColorBrush _circleBrush = new(Gray);
    private readonly DispatcherTimer _animTimer;
    private IntPtr _hwnd;
    private DateTime _animStartUtc;
    private bool _appearing;
    private bool _retracting;
    private bool _visible;
    private Rectangle _lastBoundsPx;

    public CornerIndicatorWindow()
    {
        InitializeComponent();
        Circle.Fill = _circleBrush;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.SetClickThroughNoActivate(_hwnd);
        };

        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _animTimer.Tick += OnAnimTick;
    }

    /// <summary>
    /// 在目标屏左上角物理坐标显示指示圆并更新灰→绿进度。
    /// </summary>
    public void ShowAt(int leftPx, int topPx, double progress, double dpiScale)
    {
        var scale = dpiScale > 0 ? dpiScale : 1.0;
        var sizePx = Math.Max(16, (int)Math.Round(64 * scale));
        var targetRect = new Rectangle(leftPx, topPx, sizePx, sizePx);

        if (!_visible)
        {
            _visible = true;
            if (!IsVisible)
            {
                Show();
            }

            ApplyPhysicalBounds(targetRect);
            StartAppearAnimation();
        }
        else if (targetRect != _lastBoundsPx)
        {
            ApplyPhysicalBounds(targetRect);
        }

        var nextColor = Lerp(Gray, ThemeGreen, progress);
        if (_circleBrush.Color != nextColor)
        {
            _circleBrush.Color = nextColor;
        }
    }

    /// <summary>鼠标移出左上角区域时弹性收回并隐藏。</summary>
    public void Retract()
    {
        if (!_visible)
        {
            return;
        }

        _visible = false;
        StartRetractAnimation();
    }

    private void ApplyPhysicalBounds(Rectangle boundsPx)
    {
        _lastBoundsPx = boundsPx;
        if (_hwnd != IntPtr.Zero)
        {
            Win32Native.SetWindowBoundsPixels(_hwnd, boundsPx);
        }
    }

    private void StartAppearAnimation()
    {
        _appearing = true;
        _retracting = false;
        Circle.Opacity = 0;
        SetScale(0);
        _animStartUtc = DateTime.UtcNow;
        if (!_animTimer.IsEnabled)
        {
            _animTimer.Start();
        }
    }

    private void StartRetractAnimation()
    {
        _retracting = true;
        _appearing = false;
        _animStartUtc = DateTime.UtcNow;
        if (!_animTimer.IsEnabled)
        {
            _animTimer.Start();
        }
    }

    private void OnAnimTick(object? sender, EventArgs e)
    {
        var ms = (DateTime.UtcNow - _animStartUtc).TotalMilliseconds;

        if (_appearing)
        {
            double scale, opacity;
            if (ms < AppearOvershootMs)
            {
                var t = ms / AppearOvershootMs;
                scale = OvershootScale * EaseOutCubic(t);
                opacity = Math.Min(1, t * 1.5);
            }
            else if (ms < AppearOvershootMs + AppearSettleMs)
            {
                var t = (ms - AppearOvershootMs) / AppearSettleMs;
                scale = OvershootScale + ((1 - OvershootScale) * EaseOutCubic(t));
                opacity = 1;
            }
            else
            {
                scale = 1;
                opacity = 1;
                _appearing = false;
                _animTimer.Stop();
            }

            SetScale(scale);
            Circle.Opacity = opacity;
        }
        else if (_retracting)
        {
            double scale, opacity;
            if (ms < RetractBounce1Ms)
            {
                scale = 1 + ((0.9 - 1) * (ms / RetractBounce1Ms));
                opacity = 1;
            }
            else if (ms < RetractBounce1Ms + RetractBounce2Ms)
            {
                scale = 0.9 + ((1.05 - 0.9) * ((ms - RetractBounce1Ms) / RetractBounce2Ms));
                opacity = 1;
            }
            else if (ms < RetractBounce1Ms + RetractBounce2Ms + RetractShrinkMs)
            {
                var t = (ms - RetractBounce1Ms - RetractBounce2Ms) / RetractShrinkMs;
                scale = 1.05 * (1 - t);
                opacity = 1 - t;
            }
            else
            {
                scale = 0;
                opacity = 0;
                _retracting = false;
                _animTimer.Stop();
                Hide();
            }

            SetScale(scale);
            Circle.Opacity = opacity;
        }
        else
        {
            _animTimer.Stop();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _animTimer.Stop();
        base.OnClosed(e);
    }

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);

    private void SetScale(double s)
    {
        CircleScale.ScaleX = s;
        CircleScale.ScaleY = s;
    }

    private static MediaColor Lerp(MediaColor from, MediaColor to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return MediaColor.FromArgb(
            (byte)(from.A + ((to.A - from.A) * t)),
            (byte)(from.R + ((to.R - from.R) * t)),
            (byte)(from.G + ((to.G - from.G) * t)),
            (byte)(from.B + ((to.B - from.B) * t)));
    }
}
