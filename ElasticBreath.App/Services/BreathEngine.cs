using ElasticBreath.App.Domain;

namespace ElasticBreath.App.Services;

/// <summary>
/// 纯逻辑核心状态机引擎：驱动空闲/工作/休息/手动暂停四态转换与周期计时。
/// 本类无 WPF/WinForms/Win32 依赖，由调用方按固定周期驱动 <see cref="Tick"/>。
/// </summary>
public sealed class BreathEngine
{
    /// <summary>
    /// 正常单次 Tick 允许累加的最大单调时间步长；超过此值视为休眠唤醒或长时阻塞，避免把睡眠时间计入周期与今日累计。
    /// </summary>
    private static readonly TimeSpan MaxNormalTickDelta = TimeSpan.FromSeconds(10);

    private readonly ElasticBreathSettings _settings;
    private readonly IInputMonitor _inputMonitor;
    private readonly TimeProvider _timeProvider;

    private long _lastTickTimestamp;
    private DateOnly _currentDay;
    private ElasticBreathState _state = ElasticBreathState.Idle;
    private TimeSpan _workingCycleElapsed = TimeSpan.Zero;
    private TimeSpan _restingCycleElapsed = TimeSpan.Zero;
    private TimeSpan _totalWorkingToday = TimeSpan.Zero;
    private TimeSpan _totalRestingToday = TimeSpan.Zero;
    private bool _sessionLocked;

    /// <summary>空闲或休息态下共享的软衰减活动探针时长，所有状态切换入口统一清零。</summary>
    private TimeSpan _activityProbeDuration = TimeSpan.Zero;

    /// <summary>最近一次有效采样的系统空闲时长，用于构建工作态空闲探测进度。</summary>
    private TimeSpan _lastIdleDuration = TimeSpan.Zero;

    /// <summary>进入手动暂停前的状态，用于恢复及 UI 上下文按钮映射。</summary>
    private ElasticBreathState _stateBeforePause = ElasticBreathState.Idle;

    /// <summary>
    /// 进入休息前的工作时长。大于零且休息时长不足最短有效休息时，切回工作会合并该时长；
    /// 按产品约定，休息中暂停/停止/离开/锁屏会将其清零（视为本次休息已结束）。
    /// </summary>
    private TimeSpan _workingCycleElapsedBeforeRest = TimeSpan.Zero;

    public BreathEngine(
        ElasticBreathSettings settings,
        IInputMonitor inputMonitor,
        TimeProvider? timeProvider = null)
    {
        _settings = settings;
        _inputMonitor = inputMonitor;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _currentDay = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        _lastTickTimestamp = _timeProvider.GetTimestamp();
        Snapshot = BuildSnapshot();
    }

    public event EventHandler<EngineSnapshot>? SnapshotChanged;
    public EngineSnapshot Snapshot { get; private set; }

    /// <summary>同步单调时钟基线并发布当前状态快照。</summary>
    public void Start()
    {
        _lastTickTimestamp = _timeProvider.GetTimestamp();
        PublishSnapshot();
    }

    /// <summary>手动开始或恢复工作。</summary>
    public void StartWorkingManual()
    {
        _sessionLocked = false;
        _activityProbeDuration = TimeSpan.Zero;

        switch (_state)
        {
            case ElasticBreathState.Idle:
                EnterWorkingFresh();
                break;

            case ElasticBreathState.Paused:
                if (_stateBeforePause == ElasticBreathState.Working)
                {
                    _state = ElasticBreathState.Working;
                }
                else
                {
                    // 暂停来自休息或空闲：按约定暂停休息视为本次休息已结束，重新开始工作周期
                    EnterWorkingFresh();
                }
                break;

            case ElasticBreathState.Resting:
                CompleteRestToWorking(TimeSpan.Zero);
                break;

            case ElasticBreathState.Working:
                break;
        }

        _lastTickTimestamp = _timeProvider.GetTimestamp();
        PublishSnapshot();
    }

    /// <summary>手动开始或恢复休息。</summary>
    public void StartRestingManual()
    {
        _sessionLocked = false;
        _activityProbeDuration = TimeSpan.Zero;

        switch (_state)
        {
            case ElasticBreathState.Working:
                EnterResting(_workingCycleElapsed, TimeSpan.Zero);
                break;

            case ElasticBreathState.Paused:
                if (_stateBeforePause == ElasticBreathState.Resting)
                {
                    _state = ElasticBreathState.Resting;
                }
                else if (_stateBeforePause == ElasticBreathState.Working)
                {
                    EnterResting(_workingCycleElapsed, TimeSpan.Zero);
                }
                else
                {
                    EnterResting(TimeSpan.Zero, TimeSpan.Zero);
                }
                break;

            case ElasticBreathState.Idle:
                EnterResting(TimeSpan.Zero, TimeSpan.Zero);
                break;

            case ElasticBreathState.Resting:
                break;
        }

        _lastTickTimestamp = _timeProvider.GetTimestamp();
        PublishSnapshot();
    }

    /// <summary>
    /// 进入纯手动暂停态（幂等）：冻结周期计时、屏蔽全部自动切换并记录暂停前状态。
    /// 若从休息态暂停，按产品约定清零休息前工时记录（视为本次休息已有效结束）。
    /// </summary>
    public void Pause()
    {
        if (_state == ElasticBreathState.Paused)
        {
            return;
        }

        if (_state == ElasticBreathState.Resting)
        {
            _workingCycleElapsedBeforeRest = TimeSpan.Zero;
        }

        _stateBeforePause = _state;
        _activityProbeDuration = TimeSpan.Zero;
        _lastIdleDuration = TimeSpan.Zero;
        _state = ElasticBreathState.Paused;
        _lastTickTimestamp = _timeProvider.GetTimestamp();
        PublishSnapshot();
    }

    /// <summary>从手动暂停态恢复至暂停前状态。</summary>
    public void Resume()
    {
        if (_state != ElasticBreathState.Paused)
        {
            return;
        }

        _activityProbeDuration = TimeSpan.Zero;
        _lastIdleDuration = TimeSpan.Zero;
        _state = _stateBeforePause;
        _lastTickTimestamp = _timeProvider.GetTimestamp();
        PublishSnapshot();
    }

    /// <summary>停止当前周期并回到空闲状态，保留今日累计。</summary>
    public void StopToIdle()
    {
        TransitionToIdle();
        _lastTickTimestamp = _timeProvider.GetTimestamp();
        PublishSnapshot();
    }

    /// <summary>左上角悬停触发工作/休息互切。</summary>
    public ElasticBreathState TriggerCornerTransition()
    {
        _activityProbeDuration = TimeSpan.Zero;

        if (_state == ElasticBreathState.Working)
        {
            EnterResting(_workingCycleElapsed, TimeSpan.Zero);
            _lastTickTimestamp = _timeProvider.GetTimestamp();
            PublishSnapshot();
            return _state;
        }

        if (_state == ElasticBreathState.Resting)
        {
            CompleteRestToWorking(TimeSpan.Zero);
            _lastTickTimestamp = _timeProvider.GetTimestamp();
            PublishSnapshot();
        }

        return _state;
    }

    /// <summary>处理系统锁屏、会话断开与电源休眠/唤醒事件。</summary>
    public void HandleSessionEvent(SessionEventKind kind)
    {
        switch (kind)
        {
            case SessionEventKind.LockedOrDisconnected:
                _sessionLocked = true;
                TransitionToIdle();
                break;

            case SessionEventKind.UnlockedOrConnected:
                _sessionLocked = false;
                _activityProbeDuration = TimeSpan.Zero;
                _lastIdleDuration = TimeSpan.Zero;
                break;

            case SessionEventKind.SystemSuspend:
                TransitionToIdle();
                break;

            case SessionEventKind.SystemResume:
                // 唤醒时不强行解除锁屏标志（若唤醒后停留在锁屏页，待解锁事件再解除）
                _activityProbeDuration = TimeSpan.Zero;
                _lastIdleDuration = TimeSpan.Zero;
                break;
        }

        _lastTickTimestamp = _timeProvider.GetTimestamp();
        PublishSnapshot();
    }

    /// <summary>推进一次单秒节拍：计算单调时间差、采样输入、推进计时与处理自动状态流转。</summary>
    public void Tick()
    {
        var nowTimestamp = _timeProvider.GetTimestamp();
        var rawDelta = _timeProvider.GetElapsedTime(_lastTickTimestamp, nowTimestamp);
        _lastTickTimestamp = nowTimestamp;

        if (rawDelta < TimeSpan.Zero)
        {
            rawDelta = TimeSpan.Zero;
        }

        ResetDailyCountersIfNeeded();

        // 睡眠/长时冻结防线：避免把休眠期间经过的小时数加进周期或今日统计
        if (rawDelta >= _settings.AwayThreshold && _state is ElasticBreathState.Working or ElasticBreathState.Resting)
        {
            TransitionToIdle();
            PublishSnapshot();
            return;
        }

        var effectiveDelta = rawDelta > MaxNormalTickDelta ? TimeSpan.Zero : rawDelta;
        var sample = _inputMonitor.Sample();
        _lastIdleDuration = sample.IsValid ? sample.IdleDuration : TimeSpan.Zero;

        AdvanceCycleTime(effectiveDelta);
        HandleAutomaticTransitions(sample, effectiveDelta);
        PublishSnapshot();
    }

    private void ResetDailyCountersIfNeeded()
    {
        var day = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (day == _currentDay)
        {
            return;
        }

        _currentDay = day;
        _totalWorkingToday = TimeSpan.Zero;
        _totalRestingToday = TimeSpan.Zero;
    }

    private void AdvanceCycleTime(TimeSpan delta)
    {
        if (delta <= TimeSpan.Zero)
        {
            return;
        }

        switch (_state)
        {
            case ElasticBreathState.Working:
                _workingCycleElapsed += delta;
                _totalWorkingToday += delta;
                break;

            case ElasticBreathState.Resting:
                _restingCycleElapsed += delta;
                _totalRestingToday += delta;
                break;
        }
    }

    private void HandleAutomaticTransitions(InputSample sample, TimeSpan delta)
    {
        if (_sessionLocked || _state == ElasticBreathState.Paused || !sample.IsValid)
        {
            return;
        }

        switch (_state)
        {
            case ElasticBreathState.Idle:
                UpdateSoftDecayActivityProbe(sample, delta);
                if (_activityProbeDuration >= _settings.IdleToWorkDetectThreshold)
                {
                    var backdate = _settings.IdleToWorkDetectThreshold;
                    _workingCycleElapsed = backdate;
                    _totalWorkingToday += backdate;
                    _restingCycleElapsed = TimeSpan.Zero;
                    _workingCycleElapsedBeforeRest = TimeSpan.Zero;
                    _activityProbeDuration = TimeSpan.Zero;
                    _state = ElasticBreathState.Working;
                }
                break;

            case ElasticBreathState.Working:
                if (sample.IdleDuration >= _settings.AwayThreshold)
                {
                    TransitionToIdle();
                }
                else if (sample.IdleDuration >= _settings.AutoRestAfterIdleThreshold)
                {
                    // 守恒拨转：将触发自动休息的无操作时长从工时与今日工作拨转至本次休息与今日休息，避免双计
                    var backdate = Min(_settings.AutoRestAfterIdleThreshold, _workingCycleElapsed);
                    var adjustedWorkBeforeRest = _workingCycleElapsed - backdate;
                    _totalWorkingToday = Max(TimeSpan.Zero, _totalWorkingToday - backdate);
                    _totalRestingToday += backdate;
                    EnterResting(adjustedWorkBeforeRest, backdate);
                }
                break;

            case ElasticBreathState.Resting:
                if (sample.IdleDuration >= _settings.AwayThreshold)
                {
                    TransitionToIdle();
                    break;
                }

                UpdateSoftDecayActivityProbe(sample, delta);
                if (_activityProbeDuration >= _settings.RestToWorkDetectThreshold)
                {
                    CompleteRestToWorking(_settings.RestToWorkDetectThreshold);
                }
                break;
        }
    }

    /// <summary>
    /// 软衰减活动探针：检测到本地活动累加 delta，停顿超过空隙阈值时按每秒 -delta 平滑衰减，远控前台时立即清零。
    /// </summary>
    private void UpdateSoftDecayActivityProbe(InputSample sample, TimeSpan delta)
    {
        if (sample.IsRemoteControlForeground)
        {
            _activityProbeDuration = TimeSpan.Zero;
            return;
        }

        if (delta <= TimeSpan.Zero)
        {
            return;
        }

        if (sample.IdleDuration <= _settings.SmartDetectGapThreshold)
        {
            _activityProbeDuration += delta;
        }
        else if (_activityProbeDuration > TimeSpan.Zero)
        {
            _activityProbeDuration = Max(TimeSpan.Zero, _activityProbeDuration - delta);
        }
    }

    private void EnterWorkingFresh()
    {
        _workingCycleElapsed = TimeSpan.Zero;
        _restingCycleElapsed = TimeSpan.Zero;
        _workingCycleElapsedBeforeRest = TimeSpan.Zero;
        _activityProbeDuration = TimeSpan.Zero;
        _lastIdleDuration = TimeSpan.Zero;
        _state = ElasticBreathState.Working;
    }

    private void EnterResting(TimeSpan workBeforeRest, TimeSpan restBackdate)
    {
        _workingCycleElapsedBeforeRest = workBeforeRest;
        _workingCycleElapsed = TimeSpan.Zero;
        _restingCycleElapsed = restBackdate;
        _activityProbeDuration = TimeSpan.Zero;
        _state = ElasticBreathState.Resting;
    }

    private void CompleteRestToWorking(TimeSpan workBackdate)
    {
        var isInvalidShortRest = _workingCycleElapsedBeforeRest > TimeSpan.Zero
            && _restingCycleElapsed < _settings.MinEffectiveRestThreshold;

        if (isInvalidShortRest)
        {
            _workingCycleElapsed = _workingCycleElapsedBeforeRest + _restingCycleElapsed;
            if (workBackdate > TimeSpan.Zero)
            {
                var transfer = Min(workBackdate, _restingCycleElapsed);
                _totalRestingToday = Max(TimeSpan.Zero, _totalRestingToday - transfer);
                _totalWorkingToday += transfer;
            }
        }
        else
        {
            _workingCycleElapsed = workBackdate;
            if (workBackdate > TimeSpan.Zero)
            {
                var transfer = Min(workBackdate, _restingCycleElapsed);
                _totalRestingToday = Max(TimeSpan.Zero, _totalRestingToday - transfer);
                _totalWorkingToday += workBackdate;
            }
        }

        _restingCycleElapsed = TimeSpan.Zero;
        _workingCycleElapsedBeforeRest = TimeSpan.Zero;
        _activityProbeDuration = TimeSpan.Zero;
        _state = ElasticBreathState.Working;
    }

    private void TransitionToIdle()
    {
        _state = ElasticBreathState.Idle;
        _stateBeforePause = ElasticBreathState.Idle;
        _workingCycleElapsed = TimeSpan.Zero;
        _restingCycleElapsed = TimeSpan.Zero;
        _workingCycleElapsedBeforeRest = TimeSpan.Zero;
        _activityProbeDuration = TimeSpan.Zero;
        _lastIdleDuration = TimeSpan.Zero;
    }

    private WorkingPressureLevel GetWorkingPressure()
    {
        if (_workingCycleElapsed < _settings.MinWorkThreshold)
        {
            return WorkingPressureLevel.Safe;
        }

        if (_workingCycleElapsed < _settings.MaxWorkThreshold)
        {
            return WorkingPressureLevel.Warning;
        }

        return WorkingPressureLevel.Hard;
    }

    private RestPressureLevel GetRestPressure()
    {
        if (_restingCycleElapsed < _settings.DefaultRestThreshold)
        {
            return RestPressureLevel.Base;
        }

        if (_restingCycleElapsed < _settings.RestOvertimeThreshold)
        {
            return RestPressureLevel.Elastic;
        }

        return RestPressureLevel.Overtime;
    }

    private EngineSnapshot BuildSnapshot()
    {
        DetectionProbeSnapshot? probe = null;
        if (!_sessionLocked && _state != ElasticBreathState.Paused)
        {
            probe = _state switch
            {
                ElasticBreathState.Idle when _activityProbeDuration > TimeSpan.Zero
                    => new DetectionProbeSnapshot("probe.idle_to_working", _activityProbeDuration, _settings.IdleToWorkDetectThreshold),
                ElasticBreathState.Working when _lastIdleDuration > _settings.SmartDetectGapThreshold
                    => new DetectionProbeSnapshot("probe.working_to_resting", _lastIdleDuration, _settings.AutoRestAfterIdleThreshold),
                ElasticBreathState.Resting when _activityProbeDuration > TimeSpan.Zero
                    => new DetectionProbeSnapshot("probe.resting_to_working", _activityProbeDuration, _settings.RestToWorkDetectThreshold),
                _ => null
            };
        }

        return new EngineSnapshot(
            _state,
            GetWorkingPressure(),
            GetRestPressure(),
            _workingCycleElapsed,
            _restingCycleElapsed,
            _totalWorkingToday,
            _totalRestingToday,
            probe,
            _sessionLocked,
            _stateBeforePause,
            _timeProvider.GetLocalNow());
    }

    private void PublishSnapshot()
    {
        Snapshot = BuildSnapshot();
        SnapshotChanged?.Invoke(this, Snapshot);
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a <= b ? a : b;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a >= b ? a : b;
}
