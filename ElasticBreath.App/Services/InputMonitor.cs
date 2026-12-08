using ElasticBreath.App.Interop;

namespace ElasticBreath.App.Services;

/// <summary>
/// Windows 平台无状态输入采样器：读取系统空闲时长与远程控制前台状态。
/// </summary>
public sealed class InputMonitor : IInputMonitor
{
    private readonly RemoteInputFilterService _remoteInputFilterService;

    public InputMonitor(RemoteInputFilterService remoteInputFilterService)
    {
        _remoteInputFilterService = remoteInputFilterService;
    }

    /// <inheritdoc />
    public InputSample Sample()
    {
        var valid = Win32Native.TryGetIdleDuration(out var idleDuration);
        var remoteForeground = _remoteInputFilterService.IsLikelyRemoteControlForeground();
        return new InputSample(idleDuration, remoteForeground, valid);
    }
}
