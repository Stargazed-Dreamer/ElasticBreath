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
}
