namespace ElasticBreath.App.Services;

/// <summary>纯逻辑屏幕矩形（像素坐标），避免 Services 层引入 WPF 几何依赖。</summary>
public readonly record struct ScreenRect(int Left, int Top, int Width, int Height);

/// <summary>纯逻辑屏幕坐标点（像素坐标）。</summary>
public readonly record struct ScreenPoint(int X, int Y);

/// <summary>角落悬停的当前进度快照，供左上角指示圆使用。</summary>
public readonly record struct CornerHoverState(string? Corner, double Progress);

/// <summary>
/// 左上角悬停触发纯逻辑服务：
/// 仅响应目标屏左上角 [Left, Left+18] × [Top, Top+18] 区域，触发后必须移出才允许再次触发。
/// </summary>
public sealed class CornerTriggerService
{
    private const int CornerHitSize = 18;
    private readonly Func<DateTime> _utcNow;

    private string? _activeCorner;
    private DateTime _enteredUtc;
    private bool _mustExitCornerBeforeNextTrigger;

    public CornerTriggerService(Func<DateTime>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>重置悬停状态（在功能关闭、全屏隐藏或离开可触发状态时调用，防止恢复后瞬时误触发）。</summary>
    public void Reset()
    {
        _activeCorner = null;
        _mustExitCornerBeforeNextTrigger = false;
    }

    /// <summary>
    /// 检测光标是否满足左上角悬停触发阈值。
    /// </summary>
    public bool TryTrigger(ScreenRect bounds, ScreenPoint cursor, TimeSpan hoverDuration)
    {
        var corner = DetectCorner(bounds, cursor);
        if (corner is null)
        {
            _activeCorner = null;
            _mustExitCornerBeforeNextTrigger = false;
            return false;
        }

        if (_mustExitCornerBeforeNextTrigger)
        {
            return false;
        }

        var now = _utcNow();
        if (_activeCorner != corner)
        {
            _activeCorner = corner;
            _enteredUtc = now;
            return false;
        }

        if (now - _enteredUtc < hoverDuration)
        {
            return false;
        }

        _activeCorner = corner;
        _mustExitCornerBeforeNextTrigger = true;
        return true;
    }

    /// <summary>返回当前悬停进度（触发后保持 1.0 直到光标移出左上角）。</summary>
    public CornerHoverState GetHoverProgress(TimeSpan hoverDuration)
    {
        if (_activeCorner is null)
        {
            return new CornerHoverState(null, 0);
        }

        if (_mustExitCornerBeforeNextTrigger)
        {
            return new CornerHoverState(_activeCorner, 1.0);
        }

        var elapsed = _utcNow() - _enteredUtc;
        var progress = hoverDuration > TimeSpan.Zero
            ? Math.Clamp(elapsed.TotalSeconds / hoverDuration.TotalSeconds, 0.0, 1.0)
            : 0.0;
        return new CornerHoverState(_activeCorner, progress);
    }

    private static string? DetectCorner(ScreenRect bounds, ScreenPoint cursor)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return null;
        }

        // 同时约束下界与上界，杜绝左侧/上方副屏负坐标区域误触发主控屏左上角
        var nearLeft = cursor.X >= bounds.Left && cursor.X <= bounds.Left + CornerHitSize;
        var nearTop = cursor.Y >= bounds.Top && cursor.Y <= bounds.Top + CornerHitSize;
        return nearLeft && nearTop ? "LT" : null;
    }
}
