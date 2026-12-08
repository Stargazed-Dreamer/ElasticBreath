using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using ElasticBreath.App.Services;

namespace ElasticBreath.App;

/// <summary>
/// 应用入口：提供三层全局异常守卫（带 UI 短窗熔断保护）以及单实例启动与唤起既有主窗口能力。
/// </summary>
public partial class App : System.Windows.Application, IDisposable
{
    private const int CircuitBreakerWindowSeconds = 10;
    private const int CircuitBreakerMaxExceptions = 3;

    private readonly Queue<DateTime> _recentUiExceptionUtc = new();
    private SingleInstanceGuard? _singleInstanceGuard;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                CrashLogger.Write("AppDomainUnhandledException", ex);
            }
            else
            {
                CrashLogger.WriteMessage(
                    "AppDomainUnhandledException",
                    $"Unknown exception object: {e.ExceptionObject?.GetType().FullName ?? "null"}",
                    e.ExceptionObject?.ToString());
            }
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLogger.Write("TaskSchedulerUnobservedTaskException", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceGuard = new SingleInstanceGuard();
        if (!_singleInstanceGuard.IsPrimaryInstance)
        {
            _singleInstanceGuard.SignalExistingInstance();
            _singleInstanceGuard.Dispose();
            _singleInstanceGuard = null;
            Shutdown();
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        _singleInstanceGuard.StartListening(() =>
        {
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (MainWindow is MainWindow mw)
                {
                    mw.RestoreFromTray();
                }
            });
        });

        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

    public void Dispose()
    {
        _singleInstanceGuard?.Dispose();
        _singleInstanceGuard = null;
        GC.SuppressFinalize(this);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        CrashLogger.Write("DispatcherUnhandledException", e.Exception);

        if (IsFatalException(e.Exception) || ShouldTripCircuitBreaker(DateTime.UtcNow))
        {
            CrashLogger.WriteMessage(
                "DispatcherCircuitBreaker",
                "Repeated or fatal UI exception detected; terminating process to avoid crash-log loop.",
                e.Exception.ToString());
            e.Handled = false;
            return;
        }

        e.Handled = true;
    }

    private bool ShouldTripCircuitBreaker(DateTime nowUtc)
    {
        var cutoff = nowUtc.AddSeconds(-CircuitBreakerWindowSeconds);
        while (_recentUiExceptionUtc.Count > 0 && _recentUiExceptionUtc.Peek() < cutoff)
        {
            _recentUiExceptionUtc.Dequeue();
        }

        _recentUiExceptionUtc.Enqueue(nowUtc);
        return _recentUiExceptionUtc.Count >= CircuitBreakerMaxExceptions;
    }

    private static bool IsFatalException(Exception ex)
        => ex is OutOfMemoryException or BadImageFormatException or SEHException;
}
