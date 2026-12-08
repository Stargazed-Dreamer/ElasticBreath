using Microsoft.Win32;

namespace ElasticBreath.App.Services;

/// <summary>
/// Windows 会话与电源事件监听器：统一捕获锁屏、切换用户、远程断开以及系统挂起/唤醒事件。
/// </summary>
public sealed class SessionMonitor : ISessionMonitor
{
    private bool _disposed;

    public SessionMonitor()
    {
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    /// <inheritdoc />
    public event EventHandler<SessionEventKind>? SessionEventOccurred;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
            case SessionSwitchReason.SessionLogoff:
                SessionEventOccurred?.Invoke(this, SessionEventKind.LockedOrDisconnected);
                break;

            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                SessionEventOccurred?.Invoke(this, SessionEventKind.UnlockedOrConnected);
                break;
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        switch (e.Mode)
        {
            case PowerModes.Suspend:
                SessionEventOccurred?.Invoke(this, SessionEventKind.SystemSuspend);
                break;

            case PowerModes.Resume:
                SessionEventOccurred?.Invoke(this, SessionEventKind.SystemResume);
                break;
        }
    }
}
