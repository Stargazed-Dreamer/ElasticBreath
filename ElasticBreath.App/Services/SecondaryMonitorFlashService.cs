using System.Drawing;
using ElasticBreath.App.Domain;
using ElasticBreath.App.Interop;
using ElasticBreath.App.UI;
using ElasticBreath.Rendering;
using Forms = System.Windows.Forms;

namespace ElasticBreath.App.Services;

/// <summary>
/// 副屏同步呼吸提醒服务：
/// 仅在功能开启、有可见光晕、未被全屏抑制且鼠标位于该副屏时懒创建并显示副屏呼吸窗口；
/// 禁用或切换主控屏时立即关闭并回收多余副屏窗口。
/// </summary>
public sealed class SecondaryMonitorFlashService : IDisposable
{
    private readonly Dictionary<string, EdgeOverlayWindow> _windows = new(StringComparer.OrdinalIgnoreCase);

    public void Update(
        ElasticBreathSettings settings,
        Forms.Screen primaryScreen,
        EdgeOverlayState state,
        bool suppressAll,
        int glowThickness,
        IntPtr ignoredWindowHandle,
        bool effectiveEnableRestEdgeGlow)
    {
        if (!settings.EnableSecondaryMonitorFlash)
        {
            Dispose();
            return;
        }

        var allScreens = Forms.Screen.AllScreens;
        var cursorScreen = GetCursorScreen();

        // 先回收已拔除显示器及“刚晋升为主控屏”的旧副屏窗口，杜绝主副双层重叠残留
        CloseStaleWindows(allScreens, primaryScreen.DeviceName);

        foreach (var screen in allScreens)
        {
            if (string.Equals(screen.DeviceName, primaryScreen.DeviceName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isCursorScreen = cursorScreen is not null
                && string.Equals(screen.DeviceName, cursorScreen.DeviceName, StringComparison.OrdinalIgnoreCase);

            var visibleState = ResolveVisibleState(
                settings.EnableSecondaryMonitorFlash,
                suppressAll,
                state,
                isCursorScreen,
                effectiveEnableRestEdgeGlow);

            // 副屏独立全屏抑制（仅当本副屏将要亮起时再查询，避免多余 P/Invoke）
            if (visibleState != EdgeOverlayState.Hidden
                && settings.FullscreenHideMode
                && DisplayTargetService.IsFullscreenForeground(screen, ignoredWindowHandle))
            {
                visibleState = EdgeOverlayState.Hidden;
            }

            if (visibleState == EdgeOverlayState.Hidden)
            {
                if (_windows.TryGetValue(screen.DeviceName, out var existing))
                {
                    existing.UpdateOverlay(
                        EdgeOverlayState.Hidden,
                        enableEdgeGlow: false,
                        showTopProgress: false,
                        topProgressRatio: 0,
                        glowThickness: glowThickness,
                        baseOpacity: settings.OverlayOpacity,
                        hideAll: true,
                        enableRestEdgeGlow: effectiveEnableRestEdgeGlow);
                }
                continue;
            }

            var window = GetOrCreate(screen.DeviceName);
            var dpiScale = Win32Native.GetDpiScaleForScreen(screen.Bounds);
            window.SetBounds(screen.Bounds, dpiScale);
            window.ConfigureReTopmost(settings.EnablePeriodicReTopmost, settings.ReTopmostIntervalSeconds);
            window.UpdateOverlay(
                visibleState,
                enableEdgeGlow: true,
                showTopProgress: false,
                topProgressRatio: 0,
                glowThickness: glowThickness,
                baseOpacity: settings.OverlayOpacity,
                hideAll: false,
                enableRestEdgeGlow: effectiveEnableRestEdgeGlow);
        }
    }

    /// <summary>
    /// 纯决策：返回某副屏当前应显示的覆盖层状态。
    /// 无可见光晕（如 Hidden / Paused / WorkSafe / 关闭休息绿光时的 Rest*）统一收敛为 Hidden。
    /// </summary>
    public static EdgeOverlayState ResolveVisibleState(
        bool enabled,
        bool suppressAll,
        EdgeOverlayState state,
        bool isCursorScreen,
        bool enableRestEdgeGlow = false)
    {
        if (!enabled || suppressAll || !isCursorScreen)
        {
            return EdgeOverlayState.Hidden;
        }

        var visual = EdgeOverlayPixelRenderer.ResolveVisual(state, enableRestEdgeGlow);
        return visual.AlphaFactor > 0 ? state : EdgeOverlayState.Hidden;
    }

    /// <summary>纯决策：计算需要关闭回收的陈旧副屏设备键（已拔除显示器或已升为主控屏的显示器）。</summary>
    public static IReadOnlyList<string> ResolveStaleWindowKeys(
        IEnumerable<string> cachedKeys,
        IEnumerable<string> activeDeviceNames,
        string primaryDeviceName)
    {
        var active = activeDeviceNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cachedKeys
            .Where(key => !active.Contains(key)
                || string.Equals(key, primaryDeviceName, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public void Dispose()
    {
        foreach (var window in _windows.Values)
        {
            window.Close();
        }
        _windows.Clear();
    }

    private void CloseStaleWindows(Forms.Screen[] allScreens, string primaryDeviceName)
    {
        if (_windows.Count == 0)
        {
            return;
        }

        var staleKeys = ResolveStaleWindowKeys(
            _windows.Keys,
            allScreens.Select(s => s.DeviceName),
            primaryDeviceName);

        foreach (var key in staleKeys)
        {
            _windows[key].Close();
            _windows.Remove(key);
        }
    }

    private EdgeOverlayWindow GetOrCreate(string key)
    {
        if (_windows.TryGetValue(key, out var window))
        {
            return window;
        }

        window = new EdgeOverlayWindow();
        _windows[key] = window;
        return window;
    }

    private static Forms.Screen? GetCursorScreen()
    {
        if (Win32Native.TryGetCursorPosition(out var pt))
        {
            return Forms.Screen.FromPoint(new Point(pt.X, pt.Y));
        }

        return null;
    }
}
