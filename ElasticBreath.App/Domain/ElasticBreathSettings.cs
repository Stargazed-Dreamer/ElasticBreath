using System.Text.Json.Serialization;

namespace ElasticBreath.App.Domain;

/// <summary>
/// 主窗口关闭时的行为。
/// </summary>
public enum CloseBehavior
{
    Exit = 0,
    MinimizeToTray = 1
}

/// <summary>
/// 弹性呼吸配置模型。所有时长类数值统一以秒存储，并支持通过 <see cref="RawExpressions"/> 保留原始算术表达式文本。
/// </summary>
public sealed class ElasticBreathSettings
{
    public const int MinWorkSecondsMin = 1;
    public const int MinWorkSecondsMax = 7200;

    public const int MaxWorkSecondsMin = 1;
    public const int MaxWorkSecondsMax = 14400;

    public const int DefaultRestSecondsMin = 1;
    public const int DefaultRestSecondsMax = 7200;

    public const int RestOvertimeSecondsMin = 1;
    public const int RestOvertimeSecondsMax = 14400;

    public const int MinEffectiveRestSecondsMin = 1;
    public const int MinEffectiveRestSecondsMax = 7200;

    public const int AwayThresholdSecondsMin = 11;
    public const int AwayThresholdSecondsMax = 14400;

    public const int AutoRestAfterIdleSecondsMin = 10;
    public const int AutoRestAfterIdleSecondsMax = 3600;

    public const int IdleToWorkDetectSecondsMin = 1;
    public const int IdleToWorkDetectSecondsMax = 600;

    public const int RestToWorkDetectSecondsMin = 1;
    public const int RestToWorkDetectSecondsMax = 600;

    public const int SmartDetectGapSecondsMin = 1;
    public const int SmartDetectGapSecondsMax = 15;

    public const double CornerHoverSecondsMin = 0.5;
    public const double CornerHoverSecondsMax = 10;

    public const int GlowMaxThicknessPixelsMin = 12;
    public const int GlowMaxThicknessPixelsMax = 600;

    public const double OverlayOpacityMin = 0.1;
    public const double OverlayOpacityMax = 0.9;

    public const int ReTopmostIntervalSecondsMin = 1;
    public const int ReTopmostIntervalSecondsMax = 60;

    public string Language { get; set; } = "zh-CN";
    public CloseBehavior CloseBehaviorOnMainWindowClose { get; set; } = CloseBehavior.MinimizeToTray;

    public int MinWorkSeconds { get; set; } = 35 * 60;
    public int MaxWorkSeconds { get; set; } = 45 * 60;
    public int DefaultRestSeconds { get; set; } = 5 * 60;
    public int RestOvertimeSeconds { get; set; } = 8 * 60;
    public int MinEffectiveRestSeconds { get; set; } = 3 * 60;
    public int AwayThresholdSeconds { get; set; } = 10 * 60;
    public int AutoRestAfterIdleSeconds { get; set; } = 30;
    public int IdleToWorkDetectSeconds { get; set; } = 4;
    public int RestToWorkDetectSeconds { get; set; } = 10;
    public int SmartDetectGapSeconds { get; set; } = 2;
    public double CornerHoverSeconds { get; set; } = 1.5;

    /// <summary>工作状态下（预警/硬性区）是否显示顶部进度条，默认关闭。</summary>
    public bool EnableTopProgressBarInWork { get; set; }

    /// <summary>工作安全期（低于预警阈值）是否显示顶部进度条；仅在开启 <see cref="EnableTopProgressBarInWork"/> 时有效，默认关闭。</summary>
    public bool EnableTopProgressBarInWorkSafe { get; set; }

    /// <summary>休息状态下是否显示顶部进度条，默认关闭。</summary>
    public bool EnableTopProgressBarInRest { get; set; }

    public bool EnableEdgeGlow { get; set; } = true;

    /// <summary>休息期是否显示绿色边缘光晕/闪烁，默认关闭。</summary>
    public bool EnableRestEdgeGlow { get; set; }

    public bool EnableCornerHover { get; set; } = true;
    public int GlowMaxThicknessPixels { get; set; } = 160;
    public double OverlayOpacity { get; set; } = 0.35;
    public bool FullscreenHideMode { get; set; }
    public bool EnableSecondaryMonitorFlash { get; set; } = true;

    /// <summary>是否启用周期性重新置顶，防止 Win+D 等操作将悬浮层推到后面。</summary>
    public bool EnablePeriodicReTopmost { get; set; }
    public int ReTopmostIntervalSeconds { get; set; } = 5;

    public string PreferredDisplay { get; set; } = "auto";

    /// <summary>上次关闭主窗口时的左边缘坐标（物理像素；未记录时为 null，居中显示）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MainWindowLeft { get; set; }

    /// <summary>上次关闭主窗口时的顶边缘坐标（物理像素）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MainWindowTop { get; set; }

    /// <summary>上次关闭主窗口时的正常宽度（物理像素）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MainWindowWidth { get; set; }

    /// <summary>上次关闭主窗口时的正常高度（物理像素）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MainWindowHeight { get; set; }

    /// <summary>上次关闭主窗口时是否处于最大化状态。</summary>
    public bool MainWindowMaximized { get; set; }

    /// <summary>用户在设置界面输入的原始表达式文本（如 "35*60"），仅用于保存时替换回对应数值字段。</summary>
    [JsonIgnore]
    public Dictionary<string, string> RawExpressions { get; set; } = new();

    [JsonIgnore]
    public TimeSpan MinWorkThreshold => TimeSpan.FromSeconds(MinWorkSeconds);

    [JsonIgnore]
    public TimeSpan MaxWorkThreshold => TimeSpan.FromSeconds(MaxWorkSeconds);

    [JsonIgnore]
    public TimeSpan DefaultRestThreshold => TimeSpan.FromSeconds(DefaultRestSeconds);

    [JsonIgnore]
    public TimeSpan RestOvertimeThreshold => TimeSpan.FromSeconds(RestOvertimeSeconds);

    [JsonIgnore]
    public TimeSpan MinEffectiveRestThreshold => TimeSpan.FromSeconds(MinEffectiveRestSeconds);

    [JsonIgnore]
    public TimeSpan AwayThreshold => TimeSpan.FromSeconds(AwayThresholdSeconds);

    [JsonIgnore]
    public TimeSpan AutoRestAfterIdleThreshold => TimeSpan.FromSeconds(AutoRestAfterIdleSeconds);

    [JsonIgnore]
    public TimeSpan IdleToWorkDetectThreshold => TimeSpan.FromSeconds(IdleToWorkDetectSeconds);

    [JsonIgnore]
    public TimeSpan RestToWorkDetectThreshold => TimeSpan.FromSeconds(RestToWorkDetectSeconds);

    [JsonIgnore]
    public TimeSpan SmartDetectGapThreshold => TimeSpan.FromSeconds(SmartDetectGapSeconds);

    [JsonIgnore]
    public TimeSpan CornerHoverDuration => TimeSpan.FromSeconds(CornerHoverSeconds);

    /// <summary>
    /// 钳位所有字段至合法范围，并保证跨字段依赖一致性。
    /// </summary>
    public ElasticBreathSettings Sanitize()
    {
        MinWorkSeconds = Math.Clamp(MinWorkSeconds, MinWorkSecondsMin, MinWorkSecondsMax);
        MaxWorkSeconds = Math.Clamp(MaxWorkSeconds, Math.Max(MinWorkSeconds, MaxWorkSecondsMin), MaxWorkSecondsMax);
        DefaultRestSeconds = Math.Clamp(DefaultRestSeconds, DefaultRestSecondsMin, DefaultRestSecondsMax);
        RestOvertimeSeconds = Math.Clamp(RestOvertimeSeconds, Math.Max(DefaultRestSeconds, RestOvertimeSecondsMin), RestOvertimeSecondsMax);
        MinEffectiveRestSeconds = Math.Clamp(MinEffectiveRestSeconds, MinEffectiveRestSecondsMin, Math.Min(MinEffectiveRestSecondsMax, RestOvertimeSeconds));
        AutoRestAfterIdleSeconds = Math.Clamp(AutoRestAfterIdleSeconds, AutoRestAfterIdleSecondsMin, AutoRestAfterIdleSecondsMax);

        // 离开判定至少需大于无操作自动转休息阈值，且不低于最短有效休息时长（防止自动离开转空闲绕过有效休息判定）
        var minAway = Math.Max(Math.Max(MinEffectiveRestSeconds, AutoRestAfterIdleSeconds + 1), AwayThresholdSecondsMin);
        AwayThresholdSeconds = Math.Clamp(AwayThresholdSeconds, minAway, AwayThresholdSecondsMax);

        IdleToWorkDetectSeconds = Math.Clamp(IdleToWorkDetectSeconds, IdleToWorkDetectSecondsMin, IdleToWorkDetectSecondsMax);
        RestToWorkDetectSeconds = Math.Clamp(RestToWorkDetectSeconds, RestToWorkDetectSecondsMin, RestToWorkDetectSecondsMax);
        SmartDetectGapSeconds = Math.Clamp(SmartDetectGapSeconds, SmartDetectGapSecondsMin, SmartDetectGapSecondsMax);
        CornerHoverSeconds = Math.Clamp(CornerHoverSeconds, CornerHoverSecondsMin, CornerHoverSecondsMax);
        GlowMaxThicknessPixels = Math.Clamp(GlowMaxThicknessPixels, GlowMaxThicknessPixelsMin, GlowMaxThicknessPixelsMax);
        OverlayOpacity = Math.Clamp(OverlayOpacity, OverlayOpacityMin, OverlayOpacityMax);
        ReTopmostIntervalSeconds = Math.Clamp(ReTopmostIntervalSeconds, ReTopmostIntervalSecondsMin, ReTopmostIntervalSecondsMax);

        if (!EnableTopProgressBarInWork)
        {
            EnableTopProgressBarInWorkSafe = false;
        }

        PreferredDisplay = string.IsNullOrWhiteSpace(PreferredDisplay) ? "auto" : PreferredDisplay.Trim();
        Language = string.IsNullOrWhiteSpace(Language) ? "zh-CN" : Language.Trim();

        MainWindowLeft = SanitizeOptionalCoordinate(MainWindowLeft);
        MainWindowTop = SanitizeOptionalCoordinate(MainWindowTop);
        MainWindowWidth = SanitizeOptionalDimension(MainWindowWidth);
        MainWindowHeight = SanitizeOptionalDimension(MainWindowHeight);
        return this;
    }

    private static double? SanitizeOptionalCoordinate(double? value)
        => value is double v && double.IsFinite(v) && v >= -32000 && v <= 32000 ? v : null;

    private static double? SanitizeOptionalDimension(double? value)
        => value is double v && double.IsFinite(v) && v > 0 && v <= 16000 ? v : null;
}
