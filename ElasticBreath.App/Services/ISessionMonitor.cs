namespace ElasticBreath.App.Services;

/// <summary>
/// 操作系统会话与电源状态变化事件类型。
/// </summary>
public enum SessionEventKind
{
    LockedOrDisconnected,
    UnlockedOrConnected,
    SystemSuspend,
    SystemResume
}

/// <summary>
/// 系统会话与电源事件监听抽象接口。
/// </summary>
public interface ISessionMonitor : IDisposable
{
    event EventHandler<SessionEventKind>? SessionEventOccurred;
}
