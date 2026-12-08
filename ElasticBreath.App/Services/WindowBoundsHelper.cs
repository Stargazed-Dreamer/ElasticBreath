namespace ElasticBreath.App.Services;

/// <summary>
/// 与平台无关的窗口边界矩形（同一坐标系下的物理像素或逻辑像素），用于主窗口位置恢复与屏幕可见性校验。
/// </summary>
public readonly record struct DipRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>
/// 经过可见性校验后可直接应用到主窗口的恢复结果。
/// </summary>
public readonly record struct RestoredWindowBounds(
    double Left,
    double Top,
    double Width,
    double Height,
    bool HasExplicitPosition,
    bool Maximized);

/// <summary>
/// 主窗口尺寸与位置恢复纯逻辑（零 WPF/WinForms 依赖）：
/// 防止外接显示器拔除、分辨率降低或非法配置导致窗口落在屏幕外不可见。
/// </summary>
public static class WindowBoundsHelper
{
    private const double MinVisibleOverlapWidth = 80d;
    private const double MinVisibleOverlapHeight = 40d;
    private const double TopEdgeTolerance = 16d;
    private const double MinTitleBarClearanceFromBottom = 40d;

    public static RestoredWindowBounds? TryResolveRestoredBounds(
        double? savedLeft,
        double? savedTop,
        double? savedWidth,
        double? savedHeight,
        bool savedMaximized,
        double minWidth,
        double minHeight,
        DipRect primaryWorkArea,
        IReadOnlyList<DipRect> visibleWorkAreas)
    {
        if (savedWidth is not double rawWidth || savedHeight is not double rawHeight
            || !double.IsFinite(rawWidth) || !double.IsFinite(rawHeight)
            || rawWidth <= 0 || rawHeight <= 0)
        {
            return null;
        }

        var maxAllowedWidth = primaryWorkArea.Width > 0 ? Math.Max(minWidth, primaryWorkArea.Width) : 16000d;
        var maxAllowedHeight = primaryWorkArea.Height > 0 ? Math.Max(minHeight, primaryWorkArea.Height) : 16000d;
        var width = Math.Max(minWidth, rawWidth);
        var height = Math.Max(minHeight, rawHeight);

        if (savedLeft is double left && savedTop is double top
            && double.IsFinite(left) && double.IsFinite(top))
        {
            var candidate = new DipRect(left, top, width, height);
            if (IsReachableOnAnyScreen(candidate, visibleWorkAreas))
            {
                return new RestoredWindowBounds(left, top, width, height, HasExplicitPosition: true, Maximized: savedMaximized);
            }

            // 原位置已掉出当前全部显示器（例如外接屏已拔除）：保留记忆尺寸（按主屏上限钳位）并安全居中到主屏
            var safeW = Math.Clamp(width, minWidth, maxAllowedWidth);
            var safeH = Math.Clamp(height, minHeight, maxAllowedHeight);
            var centeredLeft = primaryWorkArea.Left + ((primaryWorkArea.Width - safeW) / 2d);
            var centeredTop = primaryWorkArea.Top + ((primaryWorkArea.Height - safeH) / 2d);
            return new RestoredWindowBounds(centeredLeft, centeredTop, safeW, safeH, HasExplicitPosition: true, Maximized: savedMaximized);
        }

        var fallbackW = Math.Clamp(width, minWidth, maxAllowedWidth);
        var fallbackH = Math.Clamp(height, minHeight, maxAllowedHeight);
        return new RestoredWindowBounds(0, 0, fallbackW, fallbackH, HasExplicitPosition: false, Maximized: savedMaximized);
    }

    private static bool IsReachableOnAnyScreen(DipRect window, IReadOnlyList<DipRect> workAreas)
    {
        for (var i = 0; i < workAreas.Count; i++)
        {
            var area = workAreas[i];
            if (area.Width <= 0 || area.Height <= 0)
            {
                continue;
            }

            var overlapWidth = Math.Min(window.Right, area.Right) - Math.Max(window.Left, area.Left);
            var overlapHeight = Math.Min(window.Bottom, area.Bottom) - Math.Max(window.Top, area.Top);
            var titleBarReachable = window.Top >= area.Top - TopEdgeTolerance
                && window.Top <= area.Bottom - MinTitleBarClearanceFromBottom;

            if (overlapWidth >= MinVisibleOverlapWidth
                && overlapHeight >= MinVisibleOverlapHeight
                && titleBarReachable)
            {
                return true;
            }
        }

        return false;
    }
}
