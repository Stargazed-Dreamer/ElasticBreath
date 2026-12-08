using ElasticBreath.App.Domain;
using Xunit;

namespace ElasticBreath.Tests;

public sealed class SettingsSanitizeTests
{
    [Fact]
    public void Sanitize_DefaultValuesAreSelfConsistentAndInRange()
    {
        var raw = new ElasticBreathSettings();
        var s = new ElasticBreathSettings().Sanitize();

        Assert.Equal(raw.MinWorkSeconds, s.MinWorkSeconds);
        Assert.Equal(raw.MaxWorkSeconds, s.MaxWorkSeconds);
        Assert.Equal(raw.DefaultRestSeconds, s.DefaultRestSeconds);
        Assert.Equal(raw.RestOvertimeSeconds, s.RestOvertimeSeconds);
        Assert.Equal(raw.MinEffectiveRestSeconds, s.MinEffectiveRestSeconds);
        Assert.Equal(10 * 60, s.AwayThresholdSeconds);
        Assert.Equal(10, s.RestToWorkDetectSeconds);
        Assert.Equal(160, s.GlowMaxThicknessPixels);
        Assert.False(s.EnableRestEdgeGlow);
        Assert.False(s.EnableTopProgressBarInWork);
        Assert.False(s.EnableTopProgressBarInWorkSafe);
        Assert.False(s.EnableTopProgressBarInRest);
        Assert.Equal("zh-CN", s.Language);
        Assert.Equal("auto", s.PreferredDisplay);
    }

    [Fact]
    public void Sanitize_ClampsMinWorkSecondsToBounds()
    {
        var low = new ElasticBreathSettings { MinWorkSeconds = -5 }.Sanitize();
        Assert.Equal(ElasticBreathSettings.MinWorkSecondsMin, low.MinWorkSeconds);

        var high = new ElasticBreathSettings { MinWorkSeconds = 999999 }.Sanitize();
        Assert.Equal(ElasticBreathSettings.MinWorkSecondsMax, high.MinWorkSeconds);
    }

    [Fact]
    public void Sanitize_MaxWorkSecondsAtLeastMinWorkSeconds()
    {
        var s = new ElasticBreathSettings { MinWorkSeconds = 3000, MaxWorkSeconds = 100 }.Sanitize();
        Assert.Equal(3000, s.MinWorkSeconds);
        Assert.Equal(3000, s.MaxWorkSeconds);
    }

    [Fact]
    public void Sanitize_RestOvertimeAtLeastDefaultRest()
    {
        var s = new ElasticBreathSettings { DefaultRestSeconds = 300, RestOvertimeSeconds = 100 }.Sanitize();
        Assert.Equal(300, s.RestOvertimeSeconds);
    }

    [Fact]
    public void Sanitize_MinEffectiveRestAtMostRestOvertime()
    {
        var s = new ElasticBreathSettings { RestOvertimeSeconds = 480, MinEffectiveRestSeconds = 1000 }.Sanitize();
        Assert.Equal(480, s.MinEffectiveRestSeconds);
    }

    [Fact]
    public void Sanitize_AwayThreshold_DecoupledFromRestOvertime_AndNeverThrowsAtMaxOvertime()
    {
        // 允许 AwayThreshold 等于或小于 RestOvertime（只要 >= Max(MinEffectiveRest, AutoRestAfterIdle + 1)）
        var s1 = new ElasticBreathSettings
        {
            RestOvertimeSeconds = 8 * 60,
            MinEffectiveRestSeconds = 3 * 60,
            AutoRestAfterIdleSeconds = 30,
            AwayThresholdSeconds = 5 * 60
        }.Sanitize();
        Assert.Equal(5 * 60, s1.AwayThresholdSeconds);

        // 当 RestOvertime 达到上限 14400 时，不会触发 Math.Clamp(min > max) 异常
        var s2 = new ElasticBreathSettings
        {
            RestOvertimeSeconds = ElasticBreathSettings.RestOvertimeSecondsMax,
            AwayThresholdSeconds = 100
        }.Sanitize();
        Assert.Equal(s2.MinEffectiveRestSeconds, s2.AwayThresholdSeconds);
    }

    [Fact]
    public void Sanitize_AwayThreshold_AtLeastAutoRestAfterIdlePlusOne()
    {
        var s = new ElasticBreathSettings
        {
            MinEffectiveRestSeconds = 60,
            AutoRestAfterIdleSeconds = 120,
            AwayThresholdSeconds = 100
        }.Sanitize();
        Assert.Equal(121, s.AwayThresholdSeconds);
    }

    [Fact]
    public void Sanitize_WorkSafeProgressBar_RequiresWorkProgressBarEnabled()
    {
        var disabled = new ElasticBreathSettings
        {
            EnableTopProgressBarInWork = false,
            EnableTopProgressBarInWorkSafe = true
        }.Sanitize();
        Assert.False(disabled.EnableTopProgressBarInWorkSafe);

        var enabled = new ElasticBreathSettings
        {
            EnableTopProgressBarInWork = true,
            EnableTopProgressBarInWorkSafe = true
        }.Sanitize();
        Assert.True(enabled.EnableTopProgressBarInWorkSafe);
    }

    [Fact]
    public void Sanitize_VisualBoundsAndFallbackStrings()
    {
        var s = new ElasticBreathSettings
        {
            GlowMaxThicknessPixels = 9999,
            OverlayOpacity = 2.0,
            Language = "   ",
            PreferredDisplay = null!
        }.Sanitize();

        Assert.Equal(ElasticBreathSettings.GlowMaxThicknessPixelsMax, s.GlowMaxThicknessPixels);
        Assert.Equal(ElasticBreathSettings.OverlayOpacityMax, s.OverlayOpacity);
        Assert.Equal("zh-CN", s.Language);
        Assert.Equal("auto", s.PreferredDisplay);
    }
}
