using System.IO;
using ElasticBreath.App.Domain;
using ElasticBreath.App.Services;
using Xunit;

namespace ElasticBreath.Tests;

/// <summary>
/// 主窗口位置/尺寸恢复与越界安全居中逻辑测试（纯逻辑无 WPF/Win32 依赖）。
/// </summary>
public class WindowBoundsHelperTests
{
    private static readonly DipRect Primary = new(0, 0, 1920, 1040);
    private static readonly DipRect LeftSecondary = new(-1920, 0, 1920, 1040);

    [Fact]
    public void TryResolveRestoredBounds_ReturnsNull_WhenSizeNotSavedOrInvalid()
    {
        Assert.Null(WindowBoundsHelper.TryResolveRestoredBounds(
            100, 100, null, 600, false, 460, 340, Primary, [Primary]));

        Assert.Null(WindowBoundsHelper.TryResolveRestoredBounds(
            100, 100, -10, 600, false, 460, 340, Primary, [Primary]));

        Assert.Null(WindowBoundsHelper.TryResolveRestoredBounds(
            100, 100, double.NaN, 600, false, 460, 340, Primary, [Primary]));
    }

    [Fact]
    public void TryResolveRestoredBounds_PreservesExactPositionOnPrimaryOrNegativeSecondaryMonitor()
    {
        var onPrimary = WindowBoundsHelper.TryResolveRestoredBounds(
            240, 120, 900, 640, savedMaximized: false, 460, 340, Primary, [Primary, LeftSecondary]);
        Assert.NotNull(onPrimary);
        Assert.True(onPrimary.Value.HasExplicitPosition);
        Assert.Equal(240, onPrimary.Value.Left);
        Assert.Equal(120, onPrimary.Value.Top);
        Assert.Equal(900, onPrimary.Value.Width);
        Assert.Equal(640, onPrimary.Value.Height);
        Assert.False(onPrimary.Value.Maximized);

        var onLeft = WindowBoundsHelper.TryResolveRestoredBounds(
            -1600, 80, 800, 600, savedMaximized: true, 460, 340, Primary, [Primary, LeftSecondary]);
        Assert.NotNull(onLeft);
        Assert.True(onLeft.Value.HasExplicitPosition);
        Assert.Equal(-1600, onLeft.Value.Left);
        Assert.Equal(80, onLeft.Value.Top);
        Assert.True(onLeft.Value.Maximized);
    }

    [Fact]
    public void TryResolveRestoredBounds_RecentersOnPrimary_WhenSavedMonitorDisconnected()
    {
        // 上次保存在 x=2500 的外接副屏，本次仅连接主屏 1920x1040
        var resolved = WindowBoundsHelper.TryResolveRestoredBounds(
            2500, 100, 1000, 700, savedMaximized: false, 460, 340, Primary, [Primary]);

        Assert.NotNull(resolved);
        Assert.True(resolved.Value.HasExplicitPosition);
        Assert.Equal(1000, resolved.Value.Width);
        Assert.Equal(700, resolved.Value.Height);
        Assert.Equal((1920 - 1000) / 2d, resolved.Value.Left);
        Assert.Equal((1040 - 700) / 2d, resolved.Value.Top);
    }

    [Fact]
    public void TryResolveRestoredBounds_ClampsOversizedAndUndersizedDimensions()
    {
        // 小于最小尺寸 -> 提升至 minWidth/minHeight
        var tiny = WindowBoundsHelper.TryResolveRestoredBounds(
            100, 100, 200, 150, false, 460, 340, Primary, [Primary]);
        Assert.NotNull(tiny);
        Assert.Equal(460, tiny.Value.Width);
        Assert.Equal(340, tiny.Value.Height);

        // 掉出屏幕且大于主屏工作区 -> 按主屏工作区钳位并居中
        var hugeOffscreen = WindowBoundsHelper.TryResolveRestoredBounds(
            5000, 5000, 2600, 1600, false, 460, 340, Primary, [Primary]);
        Assert.NotNull(hugeOffscreen);
        Assert.Equal(1920, hugeOffscreen.Value.Width);
        Assert.Equal(1040, hugeOffscreen.Value.Height);
        Assert.Equal(0, hugeOffscreen.Value.Left);
        Assert.Equal(0, hugeOffscreen.Value.Top);
    }

    [Fact]
    public void SettingsSanitize_DropsInvalidWindowBounds_AndPreservesValidOnes()
    {
        var s = new ElasticBreathSettings
        {
            MainWindowLeft = double.NaN,
            MainWindowTop = -99999,
            MainWindowWidth = -50,
            MainWindowHeight = double.PositiveInfinity
        }.Sanitize();

        Assert.Null(s.MainWindowLeft);
        Assert.Null(s.MainWindowTop);
        Assert.Null(s.MainWindowWidth);
        Assert.Null(s.MainWindowHeight);

        var valid = new ElasticBreathSettings
        {
            MainWindowLeft = -1200,
            MainWindowTop = 100,
            MainWindowWidth = 900,
            MainWindowHeight = 620,
            MainWindowMaximized = true
        }.Sanitize();

        Assert.Equal(-1200, valid.MainWindowLeft);
        Assert.Equal(100, valid.MainWindowTop);
        Assert.Equal(900, valid.MainWindowWidth);
        Assert.Equal(620, valid.MainWindowHeight);
        Assert.True(valid.MainWindowMaximized);
    }

    [Fact]
    public void SettingsStore_RoundTripsMainWindowBounds_AndResistsCorruptBoundsFields()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"eb-bounds-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var store = new SettingsStore(path);

            var saved = new ElasticBreathSettings
            {
                MainWindowLeft = 180,
                MainWindowTop = 90,
                MainWindowWidth = 960,
                MainWindowHeight = 680,
                MainWindowMaximized = true
            };
            store.Save(saved);

            var loaded = store.Load();
            Assert.Equal(180, loaded.MainWindowLeft);
            Assert.Equal(90, loaded.MainWindowTop);
            Assert.Equal(960, loaded.MainWindowWidth);
            Assert.Equal(680, loaded.MainWindowHeight);
            Assert.True(loaded.MainWindowMaximized);

            // 损坏的窗口坐标字段不应导致整份配置丢失
            File.WriteAllText(path, """{"minWorkSeconds": "25*60", "mainWindowWidth": "bad", "mainWindowMaximized": "oops"}""");
            var recovered = store.Load();
            Assert.Equal(1500, recovered.MinWorkSeconds);
            Assert.Null(recovered.MainWindowWidth);
            Assert.False(recovered.MainWindowMaximized);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
