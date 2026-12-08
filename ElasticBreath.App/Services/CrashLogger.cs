using System.Globalization;
using System.IO;
using System.Text;

namespace ElasticBreath.App.Services;

/// <summary>
/// 本地崩溃日志写入器：输出到 %TEMP%\ElasticBreath\crash\，内置同毫秒防覆写与文件数量上限清理。
/// </summary>
public static class CrashLogger
{
    public const int MaxRetainedLogs = 30;

    /// <summary>崩溃日志默认目录（全仓唯一路径源）。</summary>
    public static string CrashDirectory => Path.Combine(Path.GetTempPath(), "ElasticBreath", "crash");

    public static void Write(string source, Exception exception)
        => WriteToDirectory(CrashDirectory, source, exception.Message, exception.ToString());

    public static void WriteMessage(string source, string message, string? detail = null)
        => WriteToDirectory(CrashDirectory, source, message, detail ?? message);

    internal static void WriteToDirectory(string dir, string source, string message, string detail)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var now = DateTime.Now;
            var file = ResolveUniqueLogPath(dir, now);

            var sb = new StringBuilder();
            sb.Append("time=").AppendLine(now.ToString("O", CultureInfo.InvariantCulture));
            sb.Append("source=").AppendLine(source);
            sb.Append("os=").AppendLine(Environment.OSVersion.ToString());
            sb.Append("framework=").AppendLine(Environment.Version.ToString());
            sb.Append("message=").AppendLine(message);
            sb.AppendLine("stack:");
            sb.AppendLine(detail);

            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            PruneOldLogs(dir);
        }
        catch
        {
            // 日志器自身异常静默吞掉，避免二次崩溃
        }
    }

    private static string ResolveUniqueLogPath(string dir, DateTime now)
    {
        var baseName = string.Format(CultureInfo.InvariantCulture, "crash-{0:yyyyMMdd-HHmmss-fff}", now);
        var path = Path.Combine(dir, $"{baseName}.log");
        if (!File.Exists(path))
        {
            return path;
        }

        for (var i = 1; i <= 999; i++)
        {
            var candidate = Path.Combine(dir, string.Format(CultureInfo.InvariantCulture, "{0}-{1:D3}.log", baseName, i));
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(dir, $"{baseName}-{Guid.NewGuid():N}.log");
    }

    private static void PruneOldLogs(string dir)
    {
        try
        {
            var files = Directory.GetFiles(dir, "crash-*.log")
                .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
                .Skip(MaxRetainedLogs);

            foreach (var old in files)
            {
                try
                {
                    File.Delete(old);
                }
                catch
                {
                    // 忽略单文件清理失败
                }
            }
        }
        catch
        {
            // 忽略目录枚举失败
        }
    }
}
