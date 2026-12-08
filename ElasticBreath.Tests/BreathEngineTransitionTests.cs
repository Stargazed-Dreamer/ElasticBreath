using ElasticBreath.App.Domain;
using ElasticBreath.App.Interop;
using ElasticBreath.App.Services;
using Xunit;

namespace ElasticBreath.Tests;

public sealed class BreathEngineTransitionTests
{
    private sealed class FakeTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 8, 12, 9, 0, 0, TimeSpan.Zero);
        private long _timestampTicks = TimeSpan.FromHours(1).Ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => _utcNow;
        public override long GetTimestamp() => _timestampTicks;

        public void Advance(TimeSpan delta)
        {
            _utcNow += delta;
            _timestampTicks += delta.Ticks;
        }

        public void AdvanceMonotonicOnly(TimeSpan delta)
        {
            _timestampTicks += delta.Ticks;
        }

        public void JumpWallClock(TimeSpan offset)
        {
            _utcNow += offset;
        }
    }

    private sealed class FakeInputMonitor : IInputMonitor
    {
        public InputSample NextSample { get; set; } = new(TimeSpan.Zero, false, IsValid: true);
        public InputSample Sample() => NextSample;
    }

    private readonly FakeTimeProvider _clock = new();
    private readonly FakeInputMonitor _input = new();
    private readonly ElasticBreathSettings _settings;
    private readonly BreathEngine _engine;

    public BreathEngineTransitionTests()
    {
        _settings = new ElasticBreathSettings().Sanitize();
        _engine = new BreathEngine(_settings, _input, _clock);
    }

    private void StepSeconds(int count, TimeSpan idleDuration, bool remote = false, bool valid = true)
    {
        _input.NextSample = new InputSample(idleDuration, remote, valid);
        for (var i = 0; i < count; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            _engine.Tick();
        }
    }

    [Fact]
    public void InitialState_IsIdle()
    {
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
    }

    [Fact]
    public void StartWorkingManual_FromIdle_TransitionsToWorking()
    {
        _engine.StartWorkingManual();
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.Zero, _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void StartRestingManual_ZeroesWorkingCycleElapsed()
    {
        _engine.StartWorkingManual();
        StepSeconds(60, TimeSpan.Zero);

        _engine.StartRestingManual();

        Assert.Equal(ElasticBreathState.Resting, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.Zero, _engine.Snapshot.WorkingCycleElapsed);
        Assert.Equal(WorkingPressureLevel.Safe, _engine.Snapshot.WorkingPressure);
        Assert.Equal(TimeSpan.Zero, _engine.Snapshot.RestingCycleElapsed);
    }

    [Fact]
    public void StartRestingManual_AfterContinuousWorkingInput_DoesNotBounceBackInOneSecond()
    {
        _engine.StartWorkingManual();
        StepSeconds(25, TimeSpan.Zero);

        _engine.StartRestingManual();
        StepSeconds(1, TimeSpan.Zero);

        Assert.Equal(ElasticBreathState.Resting, _engine.Snapshot.State);
        Assert.NotNull(_engine.Snapshot.DetectionProbe);
        Assert.Equal(TimeSpan.FromSeconds(1), _engine.Snapshot.DetectionProbe!.Elapsed);
    }

    [Fact]
    public void Pause_IsIdempotent_NeverAutoWakesOnMouseInput_AndResumesExactState()
    {
        _engine.StartWorkingManual();
        StepSeconds(120, TimeSpan.Zero);

        _engine.Pause();
        _engine.Pause(); // 幂等：不覆写 StateBeforePause
        Assert.Equal(ElasticBreathState.Paused, _engine.Snapshot.State);
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.StateBeforePause);

        // 暂停态下持续有本地输入，绝不自动恢复，且计时冻结
        StepSeconds(30, TimeSpan.Zero);
        Assert.Equal(ElasticBreathState.Paused, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(120), _engine.Snapshot.WorkingCycleElapsed);

        _engine.Resume();
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(120), _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void Pause_FromIdle_BlocksAutoWork_AndResumeRestoresIdle()
    {
        _engine.Pause();
        Assert.Equal(ElasticBreathState.Paused, _engine.Snapshot.State);
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.StateBeforePause);

        StepSeconds(20, TimeSpan.Zero);
        Assert.Equal(ElasticBreathState.Paused, _engine.Snapshot.State);

        _engine.Resume();
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
    }

    [Fact]
    public void Pause_FromShortRest_MarksRestEffectivePerQ1B()
    {
        _engine.StartWorkingManual();
        StepSeconds(600, TimeSpan.Zero);

        _engine.StartRestingManual();
        StepSeconds(5, TimeSpan.FromSeconds(5)); // 远低于 3 分钟最短有效休息

        // Q1=B: 休息中点击暂停视为本次休息已结束/有效
        _engine.Pause();
        Assert.Equal(ElasticBreathState.Paused, _engine.Snapshot.State);
        Assert.Equal(ElasticBreathState.Resting, _engine.Snapshot.StateBeforePause);

        // 路径1：恢复休息后再切回工作，工时从 0 开始
        _engine.Resume();
        _engine.StartWorkingManual();
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.Zero, _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void Pause_FromShortRest_DirectStartWorking_StartsFreshWorkPerQ1B()
    {
        _engine.StartWorkingManual();
        StepSeconds(600, TimeSpan.Zero);

        _engine.StartRestingManual();
        StepSeconds(5, TimeSpan.FromSeconds(5));
        _engine.Pause();

        _engine.StartWorkingManual();
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.Zero, _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void ShortRestWithoutPause_ManualReturn_MergesPreviousWorkAndRest()
    {
        _engine.StartWorkingManual();
        StepSeconds(600, TimeSpan.Zero);

        _engine.StartRestingManual();
        StepSeconds(40, TimeSpan.FromSeconds(40));

        _engine.StartWorkingManual();
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(640), _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void Idle_AutoWorkWithSoftDecay_TriggersWithoutCountdown()
    {
        // IdleToWorkDetectSeconds = 4, SmartDetectGap = 2
        StepSeconds(3, TimeSpan.Zero); // probe = 3s
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);

        // 停顿 1s（> gap=2s）：软衰减 3s -> 2s，而不是清零
        StepSeconds(1, TimeSpan.FromSeconds(3));
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(2), _engine.Snapshot.DetectionProbe!.Elapsed);

        // 再持续活动 2s：2s -> 4s 直接进入 Working（无倒计时）
        StepSeconds(2, TimeSpan.Zero);
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(4), _engine.Snapshot.WorkingCycleElapsed);
        Assert.Equal(TimeSpan.FromSeconds(4), _engine.Snapshot.TotalWorkingToday);
    }

    [Fact]
    public void Working_AutoRestBackdateConservesTimers_AndInvalidReturnDoesNotDoubleCount()
    {
        _engine.StartWorkingManual();
        StepSeconds(600, TimeSpan.Zero);

        // 模拟连续 30s 无操作：前 29s 还在 Working，第 30s 达到 AutoRestAfterIdleSeconds=30 切入 Resting
        for (var idle = 1; idle <= 30; idle++)
        {
            _input.NextSample = new InputSample(TimeSpan.FromSeconds(idle), false);
            _clock.Advance(TimeSpan.FromSeconds(1));
            _engine.Tick();
        }

        Assert.Equal(ElasticBreathState.Resting, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(30), _engine.Snapshot.RestingCycleElapsed);
        Assert.Equal(TimeSpan.FromSeconds(600), _engine.Snapshot.TotalWorkingToday);
        Assert.Equal(TimeSpan.FromSeconds(30), _engine.Snapshot.TotalRestingToday);

        // 再休息 20s 后手动回工作（总休 50s < 180s 无效休息），应精准等于真实流逝 650s 而非 680s
        StepSeconds(20, TimeSpan.FromSeconds(50));
        _engine.StartWorkingManual();

        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(650), _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void Resting_WhenIdleReachesAwayThreshold_TransitionsToIdleAndStopsRestAccumulation()
    {
        _engine.StartWorkingManual();
        _engine.StartRestingManual();
        StepSeconds(100, TimeSpan.FromSeconds(100));

        // 达到默认离开阈值 600s -> 直接回 Idle，保留今日累计且不再增长
        StepSeconds(1, TimeSpan.FromSeconds(600));
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
        var restTodayAfterAway = _engine.Snapshot.TotalRestingToday;

        StepSeconds(60, TimeSpan.FromSeconds(660));
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
        Assert.Equal(restTodayAfterAway, _engine.Snapshot.TotalRestingToday);
    }

    [Fact]
    public void Working_WhenIdleJumpsPastAwayThreshold_TransitionsDirectlyToIdle()
    {
        _engine.StartWorkingManual();
        StepSeconds(300, TimeSpan.Zero);

        StepSeconds(1, TimeSpan.FromSeconds(600));
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.Zero, _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void Resting_SoftDecayReturn_ToleratesBriefPause_AndRejectsSingleBump()
    {
        _engine.StartRestingManual();

        // 误碰鼠标 1s 后走开 2s -> 衰减回 0，不触发
        StepSeconds(1, TimeSpan.Zero);
        StepSeconds(2, TimeSpan.FromSeconds(5));
        Assert.Equal(ElasticBreathState.Resting, _engine.Snapshot.State);
        Assert.Null(_engine.Snapshot.DetectionProbe);

        // 真实归来：持续操作 4s -> 阅读停顿 2s（>gap 2s，衰减到 2s）-> 再操作 8s（2+8=10s 达标直切）
        StepSeconds(4, TimeSpan.Zero);
        StepSeconds(2, TimeSpan.FromSeconds(4));
        Assert.Equal(ElasticBreathState.Resting, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(2), _engine.Snapshot.DetectionProbe!.Elapsed);

        StepSeconds(8, TimeSpan.Zero);
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(10), _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void RemoteControlForeground_BlocksIdleAndRestingAutoWork_ButAllowsWorking()
    {
        // Idle 下远控前台不进工作
        StepSeconds(10, TimeSpan.Zero, remote: true);
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);

        // Working 下远控前台照常推进工时
        _engine.StartWorkingManual();
        StepSeconds(15, TimeSpan.Zero, remote: true);
        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(15), _engine.Snapshot.WorkingCycleElapsed);

        // Resting 下远控前台不触发归来工作
        _engine.StartRestingManual();
        StepSeconds(15, TimeSpan.Zero, remote: true);
        Assert.Equal(ElasticBreathState.Resting, _engine.Snapshot.State);
    }

    [Fact]
    public void SessionEvents_LockAndSuspend_TransitionToIdleAndPreserveTodayTotals()
    {
        _engine.StartWorkingManual();
        StepSeconds(120, TimeSpan.Zero);

        _engine.HandleSessionEvent(SessionEventKind.LockedOrDisconnected);
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
        Assert.True(_engine.Snapshot.SessionLocked);
        Assert.Equal(TimeSpan.FromSeconds(120), _engine.Snapshot.TotalWorkingToday);

        // 锁屏期间屏蔽自动进工作
        StepSeconds(10, TimeSpan.Zero);
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);

        // 唤醒不解除锁屏标志，直到解锁事件才解除
        _engine.HandleSessionEvent(SessionEventKind.SystemResume);
        Assert.True(_engine.Snapshot.SessionLocked);

        _engine.HandleSessionEvent(SessionEventKind.UnlockedOrConnected);
        Assert.False(_engine.Snapshot.SessionLocked);

        // 挂起也直接转 Idle 并保留今日累计
        _engine.StartWorkingManual();
        StepSeconds(30, TimeSpan.Zero);
        _engine.HandleSessionEvent(SessionEventKind.SystemSuspend);
        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(150), _engine.Snapshot.TotalWorkingToday);
    }

    [Fact]
    public void Tick_WallClockBackwardJump_DoesNotFreezeMonotonicEngine()
    {
        _engine.StartWorkingManual();
        StepSeconds(10, TimeSpan.Zero);

        // 模拟 NTP 回拨墙钟 15 分钟，但单调时钟正常走 5 秒
        _clock.JumpWallClock(TimeSpan.FromMinutes(-15));
        StepSeconds(5, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromSeconds(15), _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void Tick_SleepDeltaExceedsAwayThreshold_TransitionsToIdleWithoutPollutingTotals()
    {
        _engine.StartWorkingManual();
        StepSeconds(600, TimeSpan.Zero);

        // 模拟电脑合盖休眠 2 小时后突然唤醒 Tick
        _clock.Advance(TimeSpan.FromHours(2));
        _input.NextSample = new InputSample(TimeSpan.Zero, false);
        _engine.Tick();

        Assert.Equal(ElasticBreathState.Idle, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(600), _engine.Snapshot.TotalWorkingToday);
    }

    [Fact]
    public void Tick_MediumFreezeBetween10sAndAway_DoesNotPolluteCycleOrProbe()
    {
        _engine.StartWorkingManual();
        StepSeconds(60, TimeSpan.Zero);

        _clock.Advance(TimeSpan.FromSeconds(25));
        _input.NextSample = new InputSample(TimeSpan.Zero, false);
        _engine.Tick();

        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(60), _engine.Snapshot.WorkingCycleElapsed);
    }

    [Fact]
    public void Tick_InvalidInputSample_DoesNotTriggerAutoRestOrAway()
    {
        _engine.StartWorkingManual();
        StepSeconds(10, TimeSpan.FromHours(5), valid: false);

        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
    }

    [Fact]
    public void Tick_MidnightRollover_ResetsTodayTotalsOnly()
    {
        _engine.StartWorkingManual();
        StepSeconds(60, TimeSpan.Zero);

        // 推进墙钟至次日（单调时钟仅走 1 秒模拟自然跨午夜）
        _clock.JumpWallClock(TimeSpan.FromHours(16));
        StepSeconds(1, TimeSpan.Zero);

        Assert.Equal(ElasticBreathState.Working, _engine.Snapshot.State);
        Assert.Equal(TimeSpan.FromSeconds(61), _engine.Snapshot.WorkingCycleElapsed);
        Assert.Equal(TimeSpan.FromSeconds(1), _engine.Snapshot.TotalWorkingToday);
    }

    [Fact]
    public void Working_TypingIdleBelowSmartDetectGap_HidesWorkingToRestingProbe()
    {
        _engine.StartWorkingManual();
        StepSeconds(1, TimeSpan.FromMilliseconds(500));
        Assert.Null(_engine.Snapshot.DetectionProbe);

        StepSeconds(1, TimeSpan.FromSeconds(5));
        Assert.NotNull(_engine.Snapshot.DetectionProbe);
        Assert.Equal("probe.working_to_resting", _engine.Snapshot.DetectionProbe!.MessageKey);
    }

    [Fact]
    public void TriggerCornerTransition_TogglesWorkingAndResting()
    {
        _engine.StartWorkingManual();
        Assert.Equal(ElasticBreathState.Resting, _engine.TriggerCornerTransition());
        Assert.Equal(ElasticBreathState.Working, _engine.TriggerCornerTransition());
    }

    [Fact]
    public void Win32Native_ComputeIdleDurationFromTicks_HandlesWrapAroundAndNegativeJitter()
    {
        // 正常差值
        Assert.Equal(TimeSpan.FromMilliseconds(2500), Win32Native.ComputeIdleDurationFromTicks(10_000, 7_500));
        // 49.7 天回绕边界
        Assert.Equal(TimeSpan.FromMilliseconds(300), Win32Native.ComputeIdleDurationFromTicks(200, uint.MaxValue - 99));
        // 15ms 负向抖动钳位为 0（不溢出成 49.7 天）
        Assert.Equal(TimeSpan.Zero, Win32Native.ComputeIdleDurationFromTicks(1_000, 1_015));
    }
}
