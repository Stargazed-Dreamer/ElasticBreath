namespace ElasticBreath.App.Domain;

/// <summary>
/// 表示弹性呼吸引擎的四个正交运行状态。
/// </summary>
public enum ElasticBreathState
{
    /// <summary>空闲状态：未处于工作或休息周期，持续活动达到阈值后自动进入工作。</summary>
    Idle,

    /// <summary>工作状态：工作计时进行中，按时长划分安全/预警/硬性三档压力。</summary>
    Working,

    /// <summary>手动暂停状态：冻结周期计时、隐藏边缘视觉并屏蔽所有自动切换，直至手动恢复或锁屏。</summary>
    Paused,

    /// <summary>休息状态：休息计时进行中，按时长划分基础/弹性/超时三档压力。</summary>
    Resting
}

/// <summary>
/// 表示工作阶段的压力等级。
/// </summary>
public enum WorkingPressureLevel
{
    Safe,
    Warning,
    Hard
}

/// <summary>
/// 表示休息阶段的压力等级。
/// </summary>
public enum RestPressureLevel
{
    Base,
    Elastic,
    Overtime
}
