namespace ElasticBreath.App.Services;

/// <summary>
/// 单次无状态输入采样结果。
/// </summary>
/// <param name="IdleDuration">系统距上次用户输入经过的空闲时长。</param>
/// <param name="IsRemoteControlForeground">当前前台窗口是否属于已知远程控制工具。</param>
/// <param name="IsValid">本次采样是否有效（例如 UAC 安全桌面导致 API 失败时为 false）。</param>
public readonly record struct InputSample(
    TimeSpan IdleDuration,
    bool IsRemoteControlForeground,
    bool IsValid = true);

/// <summary>
/// 系统输入采样抽象接口，便于将状态机与平台 API 解耦及离线测试。
/// </summary>
public interface IInputMonitor
{
    InputSample Sample();
}
