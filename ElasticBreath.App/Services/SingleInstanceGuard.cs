using System.Threading;

namespace ElasticBreath.App.Services;

/// <summary>
/// 纯 .NET 单实例守卫：通过命名 Mutex 阻止重复启动，并在二次启动时经 EventWaitHandle 唤醒已有实例的主窗口。
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activateEvent;
    private readonly EventWaitHandle _shutdownEvent;
    private readonly bool _ownsMutex;
    private Thread? _listenerThread;
    private bool _disposed;

    public SingleInstanceGuard(string appId = "ElasticBreath")
    {
        _mutex = new Mutex(initiallyOwned: true, name: $@"Local\{appId}_SingleInstance", out _ownsMutex);
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{appId}_Activate");
        _shutdownEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
    }

    /// <summary>当前进程是否为首个持有锁的实例。</summary>
    public bool IsPrimaryInstance => _ownsMutex;

    /// <summary>向已运行的主实例发送“唤起主窗口”信号。</summary>
    public void SignalExistingInstance()
    {
        try
        {
            _activateEvent.Set();
        }
        catch
        {
            // 忽略信号发送失败
        }
    }

    /// <summary>在主实例上启动后台线程，监听二次启动唤起信号。</summary>
    public void StartListening(Action onActivateRequested)
    {
        if (!_ownsMutex || _listenerThread is not null)
        {
            return;
        }

        _listenerThread = new Thread(() =>
        {
            var handles = new WaitHandle[] { _shutdownEvent, _activateEvent };
            while (!_disposed)
            {
                try
                {
                    var signaled = WaitHandle.WaitAny(handles);
                    if (signaled == 0)
                    {
                        break;
                    }

                    if (signaled == 1)
                    {
                        onActivateRequested();
                    }
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "ElasticBreath.SingleInstanceListener"
        };
        _listenerThread.Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _shutdownEvent.Set();
        }
        catch
        {
            // 忽略
        }

        _listenerThread?.Join(TimeSpan.FromMilliseconds(300));
        _activateEvent.Dispose();
        _shutdownEvent.Dispose();

        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // 忽略
            }
        }

        _mutex.Dispose();
    }
}
