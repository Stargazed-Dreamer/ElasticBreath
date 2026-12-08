using ElasticBreath.App.Domain;
using ElasticBreath.App.Services;
using ElasticBreath.Rendering;
using Xunit;

namespace ElasticBreath.Tests;

/// <summary>
/// SnapshotViewMapper 纯逻辑测试：覆盖正交三按钮、顶部进度条三级开关、休息绿晕即时退让与格式化。
/// </summary>
public class SnapshotViewMapperTests
{
    private static EngineSnapshot MakeSnapshot(
        ElasticBreathState state,
        ElasticBreathState stateBeforePause = ElasticBreathState.Idle,
        WorkingPressureLevel workingPressure = WorkingPressureLevel.Safe,
        RestPressureLevel restPressure = RestPressureLevel.Base,
        DetectionProbeSnapshot? probe = null,
        TimeSpan workingElapsed = default,
        TimeSpan restingElapsed = default)
        => new(
            State: state,
            WorkingPressure: workingPressure,
            RestPressure: restPressure,
            WorkingCycleElapsed: workingElapsed,
            RestingCycleElapsed: restingElapsed,
            TotalWorkingToday: TimeSpan.Zero,
            TotalRestingToday: TimeSpan.Zero,
            DetectionProbe: probe,
            SessionLocked: false,
            StateBeforePause: stateBeforePause,
            UpdatedAt: new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public void ResolveActionButtons_MapsAllSixStatesOrthogonally()
    {
        // Idle：开始工作 / 开始休息 / 暂停监测
        var idle = SnapshotViewMapper.ResolveActionButtons(MakeSnapshot(ElasticBreathState.Idle));
        Assert.Equal(ActionCommand.StartWork, idle.Primary.Command);
        Assert.Equal(ActionCommand.StartRest, idle.Secondary.Command);
        Assert.Equal(ActionCommand.Pause, idle.Tertiary.Command);
        Assert.Equal("button.pause_monitoring", idle.Tertiary.LabelKey);

        // Working：开始休息 / 暂停 / 停止
        var working = SnapshotViewMapper.ResolveActionButtons(MakeSnapshot(ElasticBreathState.Working));
        Assert.Equal(ActionCommand.StartRest, working.Primary.Command);
        Assert.Equal(ActionCommand.Pause, working.Secondary.Command);
        Assert.Equal(ActionCommand.StopToIdle, working.Tertiary.Command);

        // Resting：开始工作 / 暂停 / 停止
        var resting = SnapshotViewMapper.ResolveActionButtons(MakeSnapshot(ElasticBreathState.Resting));
        Assert.Equal(ActionCommand.StartWork, resting.Primary.Command);
        Assert.Equal(ActionCommand.Pause, resting.Secondary.Command);
        Assert.Equal(ActionCommand.StopToIdle, resting.Tertiary.Command);

        // Paused(Working)：继续工作 / 开始休息 / 停止
        var pausedWork = SnapshotViewMapper.ResolveActionButtons(
            MakeSnapshot(ElasticBreathState.Paused, ElasticBreathState.Working));
        Assert.Equal(ActionCommand.Resume, pausedWork.Primary.Command);
        Assert.Equal("button.resume_work", pausedWork.Primary.LabelKey);
        Assert.Equal(ActionCommand.StartRest, pausedWork.Secondary.Command);
        Assert.Equal(ActionCommand.StopToIdle, pausedWork.Tertiary.Command);

        // Paused(Resting)：继续休息 / 开始工作 / 停止
        var pausedRest = SnapshotViewMapper.ResolveActionButtons(
            MakeSnapshot(ElasticBreathState.Paused, ElasticBreathState.Resting));
        Assert.Equal(ActionCommand.Resume, pausedRest.Primary.Command);
        Assert.Equal("button.resume_rest", pausedRest.Primary.LabelKey);
        Assert.Equal(ActionCommand.StartWork, pausedRest.Secondary.Command);
        Assert.Equal(ActionCommand.StopToIdle, pausedRest.Tertiary.Command);

        // Paused(Idle)：恢复监测 / 开始工作 / 开始休息
        var pausedIdle = SnapshotViewMapper.ResolveActionButtons(
            MakeSnapshot(ElasticBreathState.Paused, ElasticBreathState.Idle));
        Assert.Equal(ActionCommand.Resume, pausedIdle.Primary.Command);
        Assert.Equal("button.resume_monitoring", pausedIdle.Primary.LabelKey);
        Assert.Equal(ActionCommand.StartWork, pausedIdle.Secondary.Command);
        Assert.Equal(ActionCommand.StartRest, pausedIdle.Tertiary.Command);
    }

    [Fact]
    public void ResolveShowTopProgress_EnforcesThreeLevelWorkSafeDependency()
    {
        var settings = new ElasticBreathSettings
        {
            EnableTopProgressBarInWork = false,
            EnableTopProgressBarInWorkSafe = true,
            EnableTopProgressBarInRest = true
        };

        var workSafe = MakeSnapshot(ElasticBreathState.Working, workingPressure: WorkingPressureLevel.Safe);
        var workWarn = MakeSnapshot(ElasticBreathState.Working, workingPressure: WorkingPressureLevel.Warning);
        var rest = MakeSnapshot(ElasticBreathState.Resting);

        // Work 开关关闭时，即使 WorkSafe=true 也绝不显示
        Assert.False(SnapshotViewMapper.ResolveShowTopProgress(workSafe, settings));
        Assert.False(SnapshotViewMapper.ResolveShowTopProgress(workWarn, settings));
        Assert.True(SnapshotViewMapper.ResolveShowTopProgress(rest, settings));

        // 开启 Work 但关闭 WorkSafe：仅预警/超时显示，安全期不显示
        settings.EnableTopProgressBarInWork = true;
        settings.EnableTopProgressBarInWorkSafe = false;
        Assert.False(SnapshotViewMapper.ResolveShowTopProgress(workSafe, settings));
        Assert.True(SnapshotViewMapper.ResolveShowTopProgress(workWarn, settings));

        // 同时开启 Work 与 WorkSafe：安全期也显示
        settings.EnableTopProgressBarInWorkSafe = true;
        Assert.True(SnapshotViewMapper.ResolveShowTopProgress(workSafe, settings));
    }

    [Fact]
    public void ResolveEffectiveRestEdgeGlow_HidesImmediatelyWhenReturningProbeActive()
    {
        var probe = new DetectionProbeSnapshot("probe.resting_to_working", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));
        var restingWithProbe = MakeSnapshot(ElasticBreathState.Resting, probe: probe);
        var restingNoProbe = MakeSnapshot(ElasticBreathState.Resting, probe: null);

        Assert.False(SnapshotViewMapper.ResolveEffectiveRestEdgeGlow(restingWithProbe, enableRestEdgeGlow: true));
        Assert.True(SnapshotViewMapper.ResolveEffectiveRestEdgeGlow(restingNoProbe, enableRestEdgeGlow: true));
        Assert.False(SnapshotViewMapper.ResolveEffectiveRestEdgeGlow(restingNoProbe, enableRestEdgeGlow: false));
    }

    [Fact]
    public void ResolveOverlayState_MapsWorkingSafeToWorkSafe()
    {
        var safe = MakeSnapshot(ElasticBreathState.Working, workingPressure: WorkingPressureLevel.Safe);
        Assert.Equal(EdgeOverlayState.WorkSafe, SnapshotViewMapper.ResolveOverlayState(safe));
    }

    [Fact]
    public void FormatDuration_HandlesZeroNegativeShortAndLongFormats()
    {
        Assert.Equal("00:00", SnapshotViewMapper.FormatDuration(TimeSpan.FromSeconds(-5), shortStyle: true));
        Assert.Equal("65:09", SnapshotViewMapper.FormatDuration(TimeSpan.FromMinutes(65) + TimeSpan.FromSeconds(9), shortStyle: true));
        Assert.Equal("01:05:09", SnapshotViewMapper.FormatDuration(TimeSpan.FromMinutes(65) + TimeSpan.FromSeconds(9), shortStyle: false));
    }
}
