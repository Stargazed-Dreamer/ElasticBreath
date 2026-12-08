using System.Drawing;
using ElasticBreath.App.Interop;
using Forms = System.Windows.Forms;

namespace ElasticBreath.App.Services;

/// <summary>
/// 显示目标与全屏前台检测服务。
/// </summary>
public sealed class DisplayTargetService
{
    /// <summary>
    /// 按首选显示器 → 系统主屏 → 光标所在屏的优先级返回目标屏幕；显示器瞬断为空时安全返回 null。
    /// </summary>
    public static Forms.Screen? GetTargetScreen(string preferredDisplayId)
    {
        var screens = Forms.Screen.AllScreens;
        if (screens.Length == 0)
        {
            return Forms.Screen.PrimaryScreen;
        }

        if (!string.Equals(preferredDisplayId, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var matched = screens.FirstOrDefault(x =>
                string.Equals(x.DeviceName, preferredDisplayId, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                return matched;
            }
        }

        var primary = screens.FirstOrDefault(x => x.Primary);
        if (primary is not null)
        {
            return primary;
        }

        if (Win32Native.TryGetCursorPosition(out var cursor))
        {
            return Forms.Screen.FromPoint(new Point(cursor.X, cursor.Y)) ?? screens[0];
        }

        return screens[0];
    }

    /// <summary>
    /// 判断指定屏幕当前是否被其他进程的全屏前台应用覆盖（排除桌面背景、任务栏及本进程窗口）。
    /// </summary>
    public static bool IsFullscreenForeground(Forms.Screen targetScreen, IntPtr ignoredWindow)
    {
        var hwnd = Win32Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || hwnd == ignoredWindow || Win32Native.IsDesktopOrShellWindow(hwnd))
        {
            return false;
        }

        _ = Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        if (!Win32Native.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var fgRect = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        var screenRect = targetScreen.Bounds;
        const int tolerance = 2;

        return fgRect.Left <= screenRect.Left + tolerance
            && fgRect.Top <= screenRect.Top + tolerance
            && fgRect.Right >= screenRect.Right - tolerance
            && fgRect.Bottom >= screenRect.Bottom - tolerance;
    }

    /// <summary>
    /// 返回所有在线显示器的物理像素工作区（排除任务栏）与主屏工作区，供主窗口位置恢复做越界校验。
    /// </summary>
    public static (DipRect Primary, IReadOnlyList<DipRect> All) GetWorkAreasInPixels()
    {
        var screens = Forms.Screen.AllScreens;
        if (screens.Length == 0)
        {
            var fallback = new DipRect(0, 0, 1920, 1040);
            return (fallback, [fallback]);
        }

        var list = new List<DipRect>(screens.Length);
        DipRect? primaryArea = null;
        foreach (var screen in screens)
        {
            var wa = screen.WorkingArea;
            var rect = new DipRect(wa.Left, wa.Top, wa.Width, wa.Height);
            list.Add(rect);
            if (screen.Primary)
            {
                primaryArea = rect;
            }
        }

        return (primaryArea ?? list[0], list);
    }

    /// <summary>获取给定物理像素矩形所在显示器的有效 DPI 缩放系数。</summary>
    public static double GetDpiScaleForBounds(DipRect boundsPx)
    {
        var rect = new Rectangle(
            (int)Math.Round(boundsPx.Left),
            (int)Math.Round(boundsPx.Top),
            Math.Max(1, (int)Math.Round(boundsPx.Width)),
            Math.Max(1, (int)Math.Round(boundsPx.Height)));
        return Win32Native.GetDpiScaleForScreen(rect);
    }

    /// <summary>读取指定窗口当前的物理像素矩形。</summary>
    public static bool TryCaptureWindowBoundsPx(IntPtr hwnd, out DipRect boundsPx)
    {
        if (hwnd != IntPtr.Zero && Win32Native.GetWindowRect(hwnd, out var rect))
        {
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width > 0 && height > 0)
            {
                boundsPx = new DipRect(rect.Left, rect.Top, width, height);
                return true;
            }
        }

        boundsPx = default;
        return false;
    }

    /// <summary>将窗口定位到指定物理像素矩形（适配异 DPI 多屏，避免 DIP 换算偏移）。</summary>
    public static void ApplyWindowBoundsPx(IntPtr hwnd, DipRect boundsPx)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var rect = new Rectangle(
            (int)Math.Round(boundsPx.Left),
            (int)Math.Round(boundsPx.Top),
            Math.Max(1, (int)Math.Round(boundsPx.Width)),
            Math.Max(1, (int)Math.Round(boundsPx.Height)));
        Win32Native.SetWindowBoundsPixels(hwnd, rect);
    }
}
