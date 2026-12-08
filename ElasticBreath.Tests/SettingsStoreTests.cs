using System.IO;
using System.Text.Json;
using ElasticBreath.App.Domain;
using ElasticBreath.App.Services;
using Xunit;

namespace ElasticBreath.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public SettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"eb-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // 忽略临时目录清理失败
        }
    }

    [Fact]
    public void SaveAndLoad_PreservesExpressionsWithoutEscapingPlus_AndOmitsRedundantProperties()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new ElasticBreathSettings
        {
            MinWorkSeconds = 35 * 60,
            AwayThresholdSeconds = 8 * 60 + 1,
            EnableTopProgressBarInWork = true,
            EnableTopProgressBarInWorkSafe = true,
            EnableRestEdgeGlow = false
        };
        settings.RawExpressions["minWorkSeconds"] = "35*60";
        settings.RawExpressions["awayThresholdSeconds"] = "8*60+1";

        store.Save(settings);

        var rawJson = File.ReadAllText(_settingsPath);
        Assert.Contains("\"8*60+1\"", rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u002B", rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"rawExpressions\"", rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"minWorkThreshold\"", rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"cornerHoverDuration\"", rawJson, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        var loaded = store.Load();
        Assert.Equal(35 * 60, loaded.MinWorkSeconds);
        Assert.Equal(8 * 60 + 1, loaded.AwayThresholdSeconds);
        Assert.Equal("35*60", loaded.RawExpressions["minWorkSeconds"]);
        Assert.Equal("8*60+1", loaded.RawExpressions["awayThresholdSeconds"]);
        Assert.True(loaded.EnableTopProgressBarInWork);
        Assert.True(loaded.EnableTopProgressBarInWorkSafe);
    }

    [Fact]
    public void Save_DropsStaleExpressionWhenSanitizeClampsValue()
    {
        var store = new SettingsStore(_settingsPath);
        var settings = new ElasticBreathSettings
        {
            MinWorkSeconds = 99999
        };
        settings.RawExpressions["minWorkSeconds"] = "99999*1";

        store.Save(settings);

        var rawJson = File.ReadAllText(_settingsPath);
        Assert.DoesNotContain("99999*1", rawJson, StringComparison.Ordinal);
        Assert.Contains($"{ElasticBreathSettings.MinWorkSecondsMax}", rawJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_SingleInvalidField_FallsBackOnlyThatFieldAndPreservesOthers()
    {
        File.WriteAllText(_settingsPath,
            """
            {
              "language": "en-US",
              "minWorkSeconds": "2100",
              "maxWorkSeconds": "45*60a",
              "defaultRestSeconds": "5/2",
              "restOvertimeSeconds": "1/0",
              "glowMaxThicknessPixels": 120,
              "enableCornerHover": false,
            }
            """);

        var store = new SettingsStore(_settingsPath);
        var loaded = store.Load();

        Assert.Equal("en-US", loaded.Language);
        Assert.Equal(2100, loaded.MinWorkSeconds); // 纯数字字符串不再导致反序列化崩溃
        Assert.Equal(45 * 60, loaded.MaxWorkSeconds); // 非法算式仅回退本字段默认值
        Assert.Equal(5 * 60, loaded.DefaultRestSeconds); // 小数赋整型仅回退本字段默认值
        Assert.Equal(8 * 60, loaded.RestOvertimeSeconds); // 除零仅回退本字段默认值
        Assert.Equal(120, loaded.GlowMaxThicknessPixels);
        Assert.False(loaded.EnableCornerHover);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.bak"));
    }

    [Fact]
    public void Load_CorruptJson_CreatesBackupAndReturnsDefaults()
    {
        File.WriteAllText(_settingsPath, "{ broken json [");

        var store = new SettingsStore(_settingsPath);
        var loaded = store.Load();

        Assert.Equal("zh-CN", loaded.Language);
        Assert.Single(Directory.GetFiles(_tempDir, "settings.json.corrupt.*.bak"));
    }

    [Fact]
    public void Load_LegacySettingsWithDeletedFieldsAndOldTopProgressBar_MigratesCleanly()
    {
        File.WriteAllText(_settingsPath,
            """
            {
              "language": "zh-CN",
              "enableTopProgressBar": true,
              "enableSound": false,
              "reminderVolumePercent": "25*2",
              "enableFullscreenFallbackBeep": false,
              "autoTransitionCountdownSeconds": 5,
              "glowMaxThicknessPixels": 120,
              "rawExpressions": { "reminderVolumePercent": "25*2" },
              "minWorkThreshold": "00:35:00"
            }
            """);

        var store = new SettingsStore(_settingsPath);
        var loaded = store.Load();

        Assert.True(loaded.EnableTopProgressBarInWork);
        Assert.False(loaded.EnableTopProgressBarInWorkSafe);
        Assert.True(loaded.EnableTopProgressBarInRest);
        Assert.Equal(120, loaded.GlowMaxThicknessPixels);
        Assert.False(loaded.RawExpressions.ContainsKey("reminderVolumePercent"));

        // 再次保存后，已删除的旧字段与旧垃圾属性彻底消失
        store.Save(loaded);
        using var doc = JsonDocument.Parse(File.ReadAllText(_settingsPath));
        Assert.False(doc.RootElement.TryGetProperty("enableSound", out _));
        Assert.False(doc.RootElement.TryGetProperty("reminderVolumePercent", out _));
        Assert.False(doc.RootElement.TryGetProperty("autoTransitionCountdownSeconds", out _));
        Assert.False(doc.RootElement.TryGetProperty("enableTopProgressBar", out _));
        Assert.False(doc.RootElement.TryGetProperty("rawExpressions", out _));
    }
}
