using System.Diagnostics;
using ElasticBreath.App.Interop;

namespace ElasticBreath.App.Services;

/// <summary>
/// 远程输入过滤服务：检测当前前台窗口是否属于已知远程控制软件，并缓存上次前台句柄以减少进程查询开销。
/// </summary>
public sealed class RemoteInputFilterService
{
    private static readonly HashSet<string> KnownRemoteTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "todesk",
        "raylink",
        "sunloginclient",
        "sunlogin",
        "teamviewer",
        "anydesk",
        "rustdesk"
    };

    private IntPtr _lastHwnd;
    private uint _lastPid;
    private bool _lastIsRemote;

    /// <summary>
    /// 判断当前前台窗口是否属于已知远程控制工具。
    /// </summary>
    public bool IsLikelyRemoteControlForeground()
    {
        var hwnd = Win32Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            _lastHwnd = IntPtr.Zero;
            _lastPid = 0;
            _lastIsRemote = false;
            return false;
        }

        _ = Win32Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            _lastHwnd = IntPtr.Zero;
            _lastPid = 0;
            _lastIsRemote = false;
            return false;
        }

        if (hwnd == _lastHwnd && pid == _lastPid)
        {
            return _lastIsRemote;
        }

        bool isRemote;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            isRemote = KnownRemoteTools.Contains(process.ProcessName);
        }
        catch
        {
            isRemote = false;
        }

        _lastHwnd = hwnd;
        _lastPid = pid;
        _lastIsRemote = isRemote;
        return isRemote;
    }
}
