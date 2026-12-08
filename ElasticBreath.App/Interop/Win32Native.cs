using System.Drawing;
using System.Runtime.InteropServices;

namespace ElasticBreath.App.Interop;

/// <summary>
/// 唯一 Win32 P/Invoke 封装表面（AGENTS.md §2.1）。
/// <para>P/Invoke 登记表（同步维护于 SECURITY.md）：</para>
/// <list type="bullet">
/// <item>输入检测：GetLastInputInfo / GetCursorPos（只读时间戳与光标坐标）</item>
/// <item>前台窗口检测：GetForegroundWindow / GetWindowRect / GetWindowThreadProcessId / GetShellWindow / GetDesktopWindow / GetClassName（只读句柄、矩形、PID 与桌面外壳类名过滤）</item>
/// <item>显示器 DPI 查询：MonitorFromPoint / GetDpiForMonitor（只读显示器 DPI，用于物理像素与 WPF DIP 换算）</item>
/// <item>窗口样式与定位：GetWindowLongPtr / SetWindowLongPtr / SetWindowPos</item>
/// <item>Layered Window 渲染：CreateDIBSection / UpdateLayeredWindow / CreateCompatibleDC / SelectObject / DeleteObject / DeleteDC</item>
/// </list>
/// </summary>
internal static class Win32Native
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExLayered = 0x80000;
    private const int WsExNoActivate = 0x08000000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoOwnerZOrder = 0x0200;

    private static readonly IntPtr HwndTopmost = new(-1);

    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;
    private const uint UlwAlpha = 0x02;

    /// <summary>系统最后一次输入事件结构体。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    /// <summary>二维屏幕像素坐标点。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    /// <summary>屏幕像素矩形（左、上、右、下）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>Layered Window Alpha 混合函数结构体。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    /// <summary>DIB 位图信息头结构体。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfoHeader
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    /// <summary>二维尺寸（像素）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Size
    {
        public int cx;
        public int cy;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern unsafe int GetClassName(IntPtr hWnd, char* lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd,
        IntPtr hdcDst,
        ref Point pptDst,
        ref Size psize,
        IntPtr hdcSrc,
        ref Point pptSrc,
        int crKey,
        ref BlendFunction pblend,
        uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd,
        IntPtr hdcDst,
        ref Point pptDst,
        IntPtr psize,
        IntPtr hdcSrc,
        IntPtr pptSrc,
        int crKey,
        ref BlendFunction pblend,
        uint dwFlags);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        ref BitmapInfoHeader pbmi,
        uint iUsage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    public static bool TryGetLastInputTick(out uint lastTick)
    {
        var info = new LastInputInfo
        {
            cbSize = (uint)Marshal.SizeOf<LastInputInfo>()
        };

        if (!GetLastInputInfo(ref info))
        {
            lastTick = 0;
            return false;
        }

        lastTick = info.dwTime;
        return true;
    }

    public static bool TryGetCursorPosition(out Point point) => GetCursorPos(out point);

    /// <summary>
    /// 使用有符号 32 位补码差值计算空闲时长，兼顾 49.7 天回绕与毫秒级负向抖动钳位。
    /// </summary>
    internal static TimeSpan ComputeIdleDurationFromTicks(uint nowTick, uint lastTick)
    {
        var diffMs = unchecked((int)(nowTick - lastTick));
        return diffMs <= 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(diffMs);
    }

    public static bool TryGetIdleDuration(out TimeSpan idleDuration)
    {
        if (!TryGetLastInputTick(out var lastTick))
        {
            idleDuration = TimeSpan.Zero;
            return false;
        }

        var nowTick = unchecked((uint)Environment.TickCount);
        idleDuration = ComputeIdleDurationFromTicks(nowTick, lastTick);
        return true;
    }

    /// <summary>
    /// 判断指定窗口是否属于 Windows 桌面背景或任务栏外壳（防止点击桌面/Win+D 被误判为全屏应用）。
    /// </summary>
    public static bool IsDesktopOrShellWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() || hwnd == GetDesktopWindow())
        {
            return true;
        }

        unsafe
        {
            char* buffer = stackalloc char[64];
            var len = GetClassName(hwnd, buffer, 64);
            if (len <= 0)
            {
                return false;
            }

            var className = new ReadOnlySpan<char>(buffer, len);
            return className.Equals("Progman", StringComparison.OrdinalIgnoreCase)
                || className.Equals("WorkerW", StringComparison.OrdinalIgnoreCase)
                || className.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
                || className.Equals("Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 获取指定显示器物理矩形所在显示器的有效 DPI 缩放系数（96 DPI 为 1.0）。
    /// </summary>
    public static double GetDpiScaleForScreen(Rectangle screenBoundsPx)
    {
        var center = new Point
        {
            X = screenBoundsPx.Left + (screenBoundsPx.Width / 2),
            Y = screenBoundsPx.Top + (screenBoundsPx.Height / 2)
        };
        var monitor = MonitorFromPoint(center, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return 1.0;
        }

        if (GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpiX, out _) != 0 || dpiX == 0)
        {
            return 1.0;
        }

        return dpiX / 96.0;
    }

    public static void SetClickThroughNoActivate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        style |= WsExTransparent | WsExToolWindow | WsExNoActivate;
        _ = SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
    }

    public static void SetLayered(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        style |= WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate;
        _ = SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
    }

    public static void SetWindowBoundsPixels(IntPtr hwnd, Rectangle bounds, bool showWindow = false)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var flags = SwpNoZOrder | SwpNoActivate | (showWindow ? SwpShowWindow : 0u);
        _ = SetWindowPos(hwnd, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height, flags);
    }

    /// <summary>
    /// 单步重申 TOPMOST（不降级至 NOTOPMOST），避免周期性置顶产生 1 帧闪烁与输入法/任务栏 Z 序抖动。
    /// </summary>
    public static void ForceTopmost(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        _ = SetWindowPos(
            hwnd,
            HwndTopmost,
            0, 0, 0, 0,
            SwpNoSize | SwpNoMove | SwpNoActivate | SwpNoOwnerZOrder);
    }

    public static IntPtr CreateArgbBitmap(int width, int height, out IntPtr pixels)
    {
        var bmi = new BitmapInfoHeader
        {
            biSize = Marshal.SizeOf<BitmapInfoHeader>(),
            biWidth = width,
            biHeight = -height, // 负值表示自顶向下行序
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        };
        return CreateDIBSection(IntPtr.Zero, ref bmi, 0, out pixels, IntPtr.Zero, 0);
    }

    public static IntPtr CreateMemoryDc() => CreateCompatibleDC(IntPtr.Zero);

    public static IntPtr SelectGdiObject(IntPtr hdc, IntPtr hObject) => SelectObject(hdc, hObject);

    public static void DestroyMemoryDc(IntPtr hdc)
    {
        if (hdc != IntPtr.Zero)
        {
            _ = DeleteDC(hdc);
        }
    }

    public static void DestroyGdiObject(IntPtr hObject)
    {
        if (hObject != IntPtr.Zero)
        {
            _ = DeleteObject(hObject);
        }
    }

    /// <summary>
    /// 使用复用的内存 DC 提交 premultiplied BGRA 位图到 Layered Window，原子更新位置、尺寸与全局透明度系数。
    /// </summary>
    public static bool RenderLayeredWindow(IntPtr hwnd, IntPtr hdcSrc, int width, int height, int x, int y, byte sourceConstantAlpha = 255)
    {
        if (hwnd == IntPtr.Zero || hdcSrc == IntPtr.Zero)
        {
            return false;
        }

        var ptDst = new Point { X = x, Y = y };
        var size = new Size { cx = width, cy = height };
        var ptSrc = new Point { X = 0, Y = 0 };
        var blend = new BlendFunction
        {
            BlendOp = 0,
            BlendFlags = 0,
            SourceConstantAlpha = sourceConstantAlpha,
            AlphaFormat = 1 // AC_SRC_ALPHA (premultiplied)
        };

        return UpdateLayeredWindow(hwnd, IntPtr.Zero, ref ptDst, ref size, hdcSrc, ref ptSrc, 0, ref blend, UlwAlpha);
    }

    /// <summary>
    /// 零像素上传模式：不重传位图内容，仅通过 DWM 更新 Layered Window 的 SourceConstantAlpha 与屏幕原点。
    /// 注：Win32 要求 hdcSrc 为 NULL 时 psize 与 pptSrc 均须为 NULL，否则返回 ERROR_INVALID_PARAMETER。
    /// </summary>
    public static bool UpdateLayeredWindowOpacity(IntPtr hwnd, int x, int y, byte sourceConstantAlpha)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var ptDst = new Point { X = x, Y = y };
        var blend = new BlendFunction
        {
            BlendOp = 0,
            BlendFlags = 0,
            SourceConstantAlpha = sourceConstantAlpha,
            AlphaFormat = 1
        };

        return UpdateLayeredWindow(hwnd, IntPtr.Zero, ref ptDst, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, UlwAlpha);
    }
}
