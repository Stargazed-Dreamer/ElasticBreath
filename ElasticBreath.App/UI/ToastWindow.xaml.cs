using System.Drawing;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ElasticBreath.App.Interop;

namespace ElasticBreath.App.UI;

/// <summary>
/// 点击穿透、不抢焦点的轻量滑入式 Toast 窗口：
/// 使用物理像素定位适配异 DPI 多屏，使用内层 TranslateTransform 驱动动画防 HoldEnd 锁死坐标，
/// 并复用单一定时器与代数标记防连发竞态。
/// </summary>
public partial class ToastWindow : Window
{
    private readonly Duration _inDuration = new(TimeSpan.FromMilliseconds(240));
    private readonly Duration _outDuration = new(TimeSpan.FromMilliseconds(200));
    private readonly DispatcherTimer _holdTimer;
    private IntPtr _hwnd;
    private int _showGeneration;

    public ToastWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.SetClickThroughNoActivate(_hwnd);
        };

        _holdTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1400)
        };
        _holdTimer.Tick += OnHoldTimerTick;
    }

    /// <summary>
    /// 在目标显示器右下角（物理像素矩形）弹出滑入提示。
    /// </summary>
    public void ShowMessage(string message, Rectangle targetBoundsPx, double dpiScale)
    {
        _holdTimer.Stop();
        _showGeneration++;

        ToastText.Text = message;

        var scale = dpiScale > 0 ? dpiScale : 1.0;
        var widthPx = (int)Math.Round(Width * scale);
        var heightPx = (int)Math.Round(Height * scale);
        var marginPx = (int)Math.Round(24 * scale);

        var leftPx = targetBoundsPx.Right - widthPx - marginPx;
        var topPx = targetBoundsPx.Bottom - heightPx - marginPx;

        if (!IsVisible)
        {
            Show();
        }

        if (_hwnd != IntPtr.Zero)
        {
            Win32Native.SetWindowBoundsPixels(_hwnd, new Rectangle(leftPx, topPx, widthPx, heightPx));
        }

        var inSlide = new DoubleAnimation
        {
            From = 44,
            To = 0,
            Duration = _inDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var inOpacity = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = _inDuration
        };

        SlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, inSlide);
        ToastCard.BeginAnimation(OpacityProperty, inOpacity);

        _holdTimer.Start();
    }

    private void OnHoldTimerTick(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        var generation = _showGeneration;

        var outSlide = new DoubleAnimation
        {
            From = 0,
            To = 48,
            Duration = _outDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        var outOpacity = new DoubleAnimation
        {
            From = 1,
            To = 0,
            Duration = _outDuration
        };
        outSlide.Completed += (_, _) =>
        {
            if (generation == _showGeneration)
            {
                Hide();
            }
        };

        SlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, outSlide);
        ToastCard.BeginAnimation(OpacityProperty, outOpacity);
    }

    protected override void OnClosed(EventArgs e)
    {
        _holdTimer.Stop();
        base.OnClosed(e);
    }
}
