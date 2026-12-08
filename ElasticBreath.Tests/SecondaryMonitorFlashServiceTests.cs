using ElasticBreath.App.Services;
using ElasticBreath.Rendering;
using Xunit;

namespace ElasticBreath.Tests;

/// <summary>
/// SecondaryMonitorFlashService 纯决策测试：
/// 校验副屏可见性判定（含休息光晕开关、WorkSafe/Paused 无光晕收敛）与陈旧副屏窗口回收列表。
/// </summary>
public class SecondaryMonitorFlashServiceTests
{
    [Fact]
    public void ShowsBreathing_OnCursorScreen_WhenEnabledAndVisible()
    {
        var resolved = SecondaryMonitorFlashService.ResolveVisibleState(
            enabled: true,
            suppressAll: false,
            state: EdgeOverlayState.Warning,
            isCursorScreen: true);

        Assert.Equal(EdgeOverlayState.Warning, resolved);
    }

    [Fact]
    public void Hidden_OnNonCursorSecondaryScreens()
    {
        var resolved = SecondaryMonitorFlashService.ResolveVisibleState(
            enabled: true,
            suppressAll: false,
            state: EdgeOverlayState.Warning,
            isCursorScreen: false);

        Assert.Equal(EdgeOverlayState.Hidden, resolved);
    }

    [Theory]
    [InlineData(false, false, true)]  // 功能关闭
    [InlineData(true, true, true)]    // 全屏抑制
    [InlineData(true, false, false)]  // 非鼠标所在屏
    public void Hidden_WhenDisabledSuppressedOrNotCursorScreen(bool enabled, bool suppressAll, bool isCursorScreen)
    {
        var resolved = SecondaryMonitorFlashService.ResolveVisibleState(
            enabled,
            suppressAll,
            EdgeOverlayState.RestBase,
            isCursorScreen,
            enableRestEdgeGlow: true);

        Assert.Equal(EdgeOverlayState.Hidden, resolved);
    }

    [Theory]
    [InlineData(EdgeOverlayState.Hidden)]
    [InlineData(EdgeOverlayState.WorkSafe)]
    [InlineData(EdgeOverlayState.Paused)]
    public void Hidden_WhenStateHasNoEdgeGlow(EdgeOverlayState state)
    {
        var resolved = SecondaryMonitorFlashService.ResolveVisibleState(
            enabled: true,
            suppressAll: false,
            state: state,
            isCursorScreen: true,
            enableRestEdgeGlow: true);

        Assert.Equal(EdgeOverlayState.Hidden, resolved);
    }

    [Theory]
    [InlineData(EdgeOverlayState.RestBase)]
    [InlineData(EdgeOverlayState.RestElastic)]
    [InlineData(EdgeOverlayState.RestOvertime)]
    public void RestStates_RespectEnableRestEdgeGlowSwitch(EdgeOverlayState restState)
    {
        Assert.Equal(
            EdgeOverlayState.Hidden,
            SecondaryMonitorFlashService.ResolveVisibleState(true, false, restState, true, enableRestEdgeGlow: false));

        Assert.Equal(
            restState,
            SecondaryMonitorFlashService.ResolveVisibleState(true, false, restState, true, enableRestEdgeGlow: true));
    }

    [Fact]
    public void ResolveStaleWindowKeys_ReturnsDisconnectedAndNewlyPromotedPrimaryScreens()
    {
        var cached = new[] { @"\\.\DISPLAY1", @"\\.\DISPLAY2", @"\\.\DISPLAY3" };
        var active = new[] { @"\\.\DISPLAY1", @"\\.\DISPLAY2" };

        // DISPLAY2 晋升为主控屏，DISPLAY3 已拔除，均须回收；仅 DISPLAY1 保留
        var stale = SecondaryMonitorFlashService.ResolveStaleWindowKeys(cached, active, @"\\.\DISPLAY2");

        Assert.Equal(2, stale.Count);
        Assert.Contains(@"\\.\DISPLAY2", stale);
        Assert.Contains(@"\\.\DISPLAY3", stale);
        Assert.DoesNotContain(@"\\.\DISPLAY1", stale);
    }
}
