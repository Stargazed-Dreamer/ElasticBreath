using System.Globalization;
using ElasticBreath.App.Domain;
using ElasticBreath.Rendering;

namespace ElasticBreath.App.Services;

/// <summary>
/// 主界面底部操作栏支持的正交控制命令。
/// </summary>
public enum ActionCommand
{
    None,
    StartWork,
    StartRest,
    Pause,
    Resume,
    StopToIdle
}

/// <summary>
/// 单个底部操作按钮的声明式状态（命令、本地化文案键与可见性）。
/// </summary>
public readonly record struct ActionButtonSpec(ActionCommand Command, string LabelKey, bool IsVisible);

/// <summary>
/// 主界面三按钮操作栏在某状态下的完整映射（主操作 / 次操作 / 第三操作）。
/// </summary>
public readonly record struct ActionBarState(
    ActionButtonSpec Primary,
    ActionButtonSpec Secondary,
    ActionButtonSpec Tertiary);

/// <summary>
/// 无平台依赖的 RGB 颜色值。
/// </summary>
public readonly record struct RgbColor(byte R, byte G, byte B);

/// <summary>
/// 纯逻辑快照视图映射器（零 WPF/WinForms/Win32 依赖）：
/// 统一收口状态文案键、正交三按钮映射、覆盖层状态/进度条判定、光晕厚度与配色。
/// </summary>
public static class SnapshotViewMapper
{
    public static int ResolveGlowThickness(EngineSnapshot snapshot, ElasticBreathSettings settings)
    {
        var max = settings.GlowMaxThicknessPixels;
        var baseThickness = Math.Clamp(max / 3, 12, max);

        if (snapshot.State == ElasticBreathState.Working && snapshot.WorkingPressure == WorkingPressureLevel.Hard)
        {
            var overtime = snapshot.WorkingCycleElapsed - settings.MaxWorkThreshold;
            var ratio = Math.Clamp(overtime.TotalSeconds / 120d, 0, 1);
            return (int)Math.Round(baseThickness + ((max - baseThickness) * ratio));
        }

        if (snapshot.State == ElasticBreathState.Resting && snapshot.RestPressure == RestPressureLevel.Overtime)
        {
            var overtime = snapshot.RestingCycleElapsed - settings.RestOvertimeThreshold;
            var ratio = Math.Clamp(overtime.TotalSeconds / 120d, 0, 1);
            return (int)Math.Round(baseThickness + ((max - baseThickness) * ratio));
        }

        return baseThickness;
    }

    public static EdgeOverlayState ResolveOverlayState(EngineSnapshot snapshot)
        => snapshot.State switch
        {
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe => EdgeOverlayState.WorkSafe,
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Warning => EdgeOverlayState.Warning,
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Hard => EdgeOverlayState.Hard,
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Base => EdgeOverlayState.RestBase,
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Elastic => EdgeOverlayState.RestElastic,
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Overtime => EdgeOverlayState.RestOvertime,
            ElasticBreathState.Paused => EdgeOverlayState.Paused,
            _ => EdgeOverlayState.Hidden
        };

    public static bool ResolveEffectiveRestEdgeGlow(EngineSnapshot snapshot, bool enableRestEdgeGlow)
    {
        // 手动开启休息绿晕后，检测到归来活动的首秒即刻隐藏休息绿晕（顶部进度条独立受配置控制）
        if (snapshot.State == ElasticBreathState.Resting && snapshot.DetectionProbe is not null)
        {
            return false;
        }

        return enableRestEdgeGlow;
    }

    public static bool ResolveShowTopProgress(EngineSnapshot snapshot, ElasticBreathSettings settings)
        => snapshot.State switch
        {
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe
                => settings.EnableTopProgressBarInWork && settings.EnableTopProgressBarInWorkSafe,
            ElasticBreathState.Working => settings.EnableTopProgressBarInWork,
            ElasticBreathState.Resting => settings.EnableTopProgressBarInRest,
            _ => false
        };

    public static double ResolveTopProgressRatio(EngineSnapshot snapshot, ElasticBreathSettings settings)
        => snapshot.State switch
        {
            ElasticBreathState.Working => snapshot.WorkingProgressRatio(settings.MaxWorkThreshold),
            ElasticBreathState.Resting => snapshot.RestingProgressRatio(settings.RestOvertimeThreshold),
            _ => 0
        };

    public static double ResolveRingProgressRatio(EngineSnapshot snapshot, ElasticBreathSettings settings)
        => snapshot.State switch
        {
            ElasticBreathState.Working => snapshot.WorkingProgressRatio(settings.MaxWorkThreshold),
            ElasticBreathState.Resting => snapshot.RestingProgressRatio(settings.RestOvertimeThreshold),
            ElasticBreathState.Paused when snapshot.StateBeforePause == ElasticBreathState.Working
                => snapshot.WorkingProgressRatio(settings.MaxWorkThreshold),
            ElasticBreathState.Paused when snapshot.StateBeforePause == ElasticBreathState.Resting
                => snapshot.RestingProgressRatio(settings.RestOvertimeThreshold),
            _ => 0
        };

    public static TimeSpan ResolveDisplayedCycleElapsed(EngineSnapshot snapshot)
    {
        var showRestElapsed = snapshot.State == ElasticBreathState.Resting
            || (snapshot.State == ElasticBreathState.Paused && snapshot.StateBeforePause == ElasticBreathState.Resting);
        return showRestElapsed ? snapshot.RestingCycleElapsed : snapshot.WorkingCycleElapsed;
    }

    /// <summary>
    /// 按当前状态（含暂停前状态）映射正交三按钮，消除暂停/暂停提醒功能重叠。
    /// </summary>
    public static ActionBarState ResolveActionButtons(EngineSnapshot snapshot)
        => snapshot.State switch
        {
            ElasticBreathState.Idle => new ActionBarState(
                new ActionButtonSpec(ActionCommand.StartWork, "button.start_work", true),
                new ActionButtonSpec(ActionCommand.StartRest, "button.start_rest", true),
                new ActionButtonSpec(ActionCommand.Pause, "button.pause_monitoring", true)),

            ElasticBreathState.Working => new ActionBarState(
                new ActionButtonSpec(ActionCommand.StartRest, "button.start_rest", true),
                new ActionButtonSpec(ActionCommand.Pause, "button.pause", true),
                new ActionButtonSpec(ActionCommand.StopToIdle, "button.stop", true)),

            ElasticBreathState.Resting => new ActionBarState(
                new ActionButtonSpec(ActionCommand.StartWork, "button.start_work", true),
                new ActionButtonSpec(ActionCommand.Pause, "button.pause", true),
                new ActionButtonSpec(ActionCommand.StopToIdle, "button.stop", true)),

            ElasticBreathState.Paused when snapshot.StateBeforePause == ElasticBreathState.Working => new ActionBarState(
                new ActionButtonSpec(ActionCommand.Resume, "button.resume_work", true),
                new ActionButtonSpec(ActionCommand.StartRest, "button.start_rest", true),
                new ActionButtonSpec(ActionCommand.StopToIdle, "button.stop", true)),

            ElasticBreathState.Paused when snapshot.StateBeforePause == ElasticBreathState.Resting => new ActionBarState(
                new ActionButtonSpec(ActionCommand.Resume, "button.resume_rest", true),
                new ActionButtonSpec(ActionCommand.StartWork, "button.start_work", true),
                new ActionButtonSpec(ActionCommand.StopToIdle, "button.stop", true)),

            ElasticBreathState.Paused => new ActionBarState(
                new ActionButtonSpec(ActionCommand.Resume, "button.resume_monitoring", true),
                new ActionButtonSpec(ActionCommand.StartWork, "button.start_work", true),
                new ActionButtonSpec(ActionCommand.StartRest, "button.start_rest", true)),

            _ => new ActionBarState(
                new ActionButtonSpec(ActionCommand.StartWork, "button.start_work", true),
                new ActionButtonSpec(ActionCommand.StartRest, "button.start_rest", true),
                new ActionButtonSpec(ActionCommand.None, string.Empty, false))
        };

    public static string ResolveStateTextKey(ElasticBreathState state)
        => state switch
        {
            ElasticBreathState.Idle => "state.idle",
            ElasticBreathState.Working => "state.working",
            ElasticBreathState.Paused => "state.paused",
            ElasticBreathState.Resting => "state.resting",
            _ => "state.idle"
        };

    public static string ResolveCenterStateTextKey(ElasticBreathState state)
        => state switch
        {
            ElasticBreathState.Idle => "center.state.idle",
            ElasticBreathState.Working => "center.state.working",
            ElasticBreathState.Paused => "center.state.paused",
            ElasticBreathState.Resting => "center.state.resting",
            _ => "center.state.idle"
        };

    public static string ResolvePressureTextKey(EngineSnapshot snapshot)
        => snapshot.State switch
        {
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe => "pressure.safe",
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Warning => "pressure.warning",
            ElasticBreathState.Working => "pressure.hard",
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Base => "pressure.base",
            ElasticBreathState.Resting when snapshot.RestPressure == RestPressureLevel.Elastic => "pressure.elastic",
            ElasticBreathState.Resting => "pressure.overtime",
            ElasticBreathState.Paused => "pressure.paused",
            _ => "pressure.idle"
        };

    /// <summary>
    /// 柔雾暖纸（Calm Paper）状态圆环语义配色。
    /// </summary>
    public static RgbColor ResolveProgressRgb(EngineSnapshot snapshot)
        => snapshot.State switch
        {
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Safe => new RgbColor(58, 143, 105),
            ElasticBreathState.Working when snapshot.WorkingPressure == WorkingPressureLevel.Warning => new RgbColor(217, 119, 36),
            ElasticBreathState.Working => new RgbColor(201, 64, 56),
            ElasticBreathState.Resting => new RgbColor(45, 143, 135),
            ElasticBreathState.Paused => new RgbColor(138, 142, 136),
            _ => new RgbColor(206, 201, 190)
        };

    public static string FormatDuration(TimeSpan span, bool shortStyle)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return shortStyle
            ? string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", (int)span.TotalMinutes, span.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", (int)span.TotalHours, span.Minutes, span.Seconds);
    }
}
