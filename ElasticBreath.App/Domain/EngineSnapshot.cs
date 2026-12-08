namespace ElasticBreath.App.Domain;

/// <summary>
/// 智能检测的探测进度，用于 UI 显示“还需持续 X 秒触发切换”。
/// </summary>
public sealed record DetectionProbeSnapshot(
    string MessageKey,
    TimeSpan Elapsed,
    TimeSpan Required);

/// <summary>
/// 弹性呼吸引擎的不可变状态快照，供 UI 与渲染层单向消费。
/// </summary>
public sealed record EngineSnapshot(
    ElasticBreathState State,
    WorkingPressureLevel WorkingPressure,
    RestPressureLevel RestPressure,
    TimeSpan WorkingCycleElapsed,
    TimeSpan RestingCycleElapsed,
    TimeSpan TotalWorkingToday,
    TimeSpan TotalRestingToday,
    DetectionProbeSnapshot? DetectionProbe,
    bool SessionLocked,
    ElasticBreathState StateBeforePause,
    DateTimeOffset UpdatedAt)
{
    /// <summary>
    /// 计算当前工作周期的进度比率（0~1）。
    /// </summary>
    public double WorkingProgressRatio(TimeSpan maxWork)
        => maxWork <= TimeSpan.Zero ? 0 : Math.Clamp(WorkingCycleElapsed.TotalSeconds / maxWork.TotalSeconds, 0, 1);

    /// <summary>
    /// 计算当前休息周期的进度比率（0~1）。
    /// </summary>
    public double RestingProgressRatio(TimeSpan overtime)
        => overtime <= TimeSpan.Zero ? 0 : Math.Clamp(RestingCycleElapsed.TotalSeconds / overtime.TotalSeconds, 0, 1);
}
