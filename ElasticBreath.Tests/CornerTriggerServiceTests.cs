using ElasticBreath.App.Services;
using Xunit;

namespace ElasticBreath.Tests;

/// <summary>
/// CornerTriggerService 纯逻辑测试（虚拟时钟驱动，无 Thread.Sleep 与平台依赖）。
/// </summary>
public class CornerTriggerServiceTests
{
    private static readonly ScreenRect Bounds = new(0, 0, 1000, 1000);
    private static readonly ScreenPoint Center = new(500, 500);

    private static (CornerTriggerService Service, Action<TimeSpan> Advance) CreateService()
    {
        var now = new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);
        var svc = new CornerTriggerService(() => now);
        return (svc, delta => now += delta);
    }

    [Fact]
    public void TryTrigger_NoTrigger_WhenCursorOutsideCorners()
    {
        var (svc, _) = CreateService();
        Assert.False(svc.TryTrigger(Bounds, Center, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TryTrigger_TriggersAfterHoverDuration_AtTopLeft()
    {
        var (svc, advance) = CreateService();
        var cursor = new ScreenPoint(0, 0);
        var hover = TimeSpan.FromSeconds(1);

        Assert.False(svc.TryTrigger(Bounds, cursor, hover));
        Assert.Equal("LT", svc.GetHoverProgress(hover).Corner);

        advance(TimeSpan.FromMilliseconds(500));
        Assert.False(svc.TryTrigger(Bounds, cursor, hover));

        advance(TimeSpan.FromMilliseconds(500));
        Assert.True(svc.TryTrigger(Bounds, cursor, hover));
    }

    [Theory]
    [InlineData(1000, 0)]
    [InlineData(0, 1000)]
    [InlineData(1000, 1000)]
    public void TryTrigger_DoesNotTrigger_AtOtherCorners(int x, int y)
    {
        var (svc, advance) = CreateService();
        var cursor = new ScreenPoint(x, y);
        var hover = TimeSpan.FromSeconds(1);

        Assert.False(svc.TryTrigger(Bounds, cursor, hover));
        advance(TimeSpan.FromSeconds(2));
        Assert.False(svc.TryTrigger(Bounds, cursor, hover));
        Assert.Null(svc.GetHoverProgress(hover).Corner);
    }

    [Theory]
    [InlineData(-500, 5)]
    [InlineData(5, -300)]
    [InlineData(-10, -10)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void TryTrigger_DoesNotFalseTrigger_WhenCursorOnLeftOrTopSecondaryMonitor(int x, int y)
    {
        var (svc, advance) = CreateService();
        var cursor = new ScreenPoint(x, y);
        var hover = TimeSpan.FromSeconds(1);

        Assert.False(svc.TryTrigger(Bounds, cursor, hover));
        advance(TimeSpan.FromSeconds(3));
        Assert.False(svc.TryTrigger(Bounds, cursor, hover));
        Assert.Null(svc.GetHoverProgress(hover).Corner);
    }

    [Fact]
    public void TryTrigger_SupportsNegativeOriginTargetScreen()
    {
        var (svc, advance) = CreateService();
        var leftScreen = new ScreenRect(-1920, 0, 1920, 1080);
        var hover = TimeSpan.FromSeconds(1);

        // 在负坐标副屏的真实左上角（-1915, 5）可以正常触发；越过左边缘（-1925, 5）不触发
        Assert.False(svc.TryTrigger(leftScreen, new ScreenPoint(-1925, 5), hover));
        Assert.Null(svc.GetHoverProgress(hover).Corner);

        Assert.False(svc.TryTrigger(leftScreen, new ScreenPoint(-1915, 5), hover));
        Assert.Equal("LT", svc.GetHoverProgress(hover).Corner);
        advance(TimeSpan.FromSeconds(1));
        Assert.True(svc.TryTrigger(leftScreen, new ScreenPoint(-1915, 5), hover));
    }

    [Fact]
    public void TryTrigger_MustLeaveCornerBeforeNextTrigger()
    {
        var (svc, advance) = CreateService();
        var cursor = new ScreenPoint(0, 0);
        var hover = TimeSpan.FromSeconds(1);

        Assert.False(svc.TryTrigger(Bounds, cursor, hover));
        advance(TimeSpan.FromSeconds(1));
        Assert.True(svc.TryTrigger(Bounds, cursor, hover));

        // 触发后停留在原地不会重复触发
        advance(TimeSpan.FromSeconds(5));
        Assert.False(svc.TryTrigger(Bounds, cursor, hover));

        // 移出左上角并再次进入后可重新触发
        Assert.False(svc.TryTrigger(Bounds, Center, hover));
        Assert.False(svc.TryTrigger(Bounds, cursor, hover));
        advance(TimeSpan.FromSeconds(1));
        Assert.True(svc.TryTrigger(Bounds, cursor, hover));
    }

    [Fact]
    public void GetHoverProgress_GrowsAndStaysFullAfterTrigger_UntilLeaveOrReset()
    {
        var (svc, advance) = CreateService();
        var cursor = new ScreenPoint(4, 4);
        var hover = TimeSpan.FromSeconds(2);

        svc.TryTrigger(Bounds, cursor, hover);
        advance(TimeSpan.FromSeconds(1));
        var mid = svc.GetHoverProgress(hover);
        Assert.Equal("LT", mid.Corner);
        Assert.Equal(0.5, mid.Progress, precision: 3);

        advance(TimeSpan.FromSeconds(1));
        Assert.True(svc.TryTrigger(Bounds, cursor, hover));
        Assert.Equal(1.0, svc.GetHoverProgress(hover).Progress);

        // Reset 应彻底清空悬停与重入锁状态
        svc.Reset();
        var afterReset = svc.GetHoverProgress(hover);
        Assert.Null(afterReset.Corner);
        Assert.Equal(0, afterReset.Progress);
    }
}
