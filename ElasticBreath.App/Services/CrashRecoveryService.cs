using System.Globalization;
using System.IO;
using System.Text;

namespace ElasticBreath.App.Services;

/// <summary>
/// 崩溃日志条目，对应崩溃目录下的一份日志文件。
/// </summary>
public sealed class CrashLogEntry
{
    public string FilePath { get; init; }
    public DateTime Timestamp { get; init; }
    public string Source { get; init; }
    public string Message { get; init; }
    public string FullContent { get; init; }

    public CrashLogEntry(string filePath, DateTime timestamp, string source, string message, string fullContent)
    {
        FilePath = filePath;
        Timestamp = timestamp;
        Source = source;
        Message = message;
        FullContent = fullContent;
    }
}

/// <summary>
/// 启动期崩溃日志扫描与清理服务，带数量与单文件大小上限防止历史日志引发 OOM。
/// </summary>
public static class CrashRecoveryService
{
    public const int MaxEntriesToLoad = 20;
    public const int MaxContentBytesPerFile = 64 * 1024;

    public static bool HasCrashDir => Directory.Exists(CrashLogger.CrashDirectory);

    public static IReadOnlyList<CrashLogEntry> ListPendingCrashes()
        => ListPendingCrashes(CrashLogger.CrashDirectory);

    internal static IReadOnlyList<CrashLogEntry> ListPendingCrashes(string crashDir)
    {
        var result = new List<CrashLogEntry>();
        if (!Directory.Exists(crashDir))
        {
            return result;
        }

        var newestFiles = Directory.EnumerateFiles(crashDir, "crash-*.log")
            .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
            .Take(MaxEntriesToLoad)
            .ToList();

        foreach (var file in newestFiles)
        {
            try
            {
                var content = ReadBoundedText(file, MaxContentBytesPerFile);
                result.Add(ParseEntry(file, content));
            }
            catch
            {
                // 单份日志读取失败不影响其他日志
            }
        }

        result.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return result;
    }

    public static void Delete(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch
        {
            // 忽略删除失败
        }
    }

    public static void DeleteAll() => DeleteAll(CrashLogger.CrashDirectory);

    internal static void DeleteAll(string crashDir)
    {
        if (!Directory.Exists(crashDir))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(crashDir, "*.log"))
            {
                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // 忽略单个文件删除失败
                }
            }

            if (!Directory.EnumerateFileSystemEntries(crashDir).Any())
            {
                Directory.Delete(crashDir);
            }
        }
        catch
        {
            // 忽略目录删除失败
        }
    }

    private static string ReadBoundedText(string filePath, int maxBytes)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length <= maxBytes)
        {
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        var buffer = new byte[maxBytes];
        var read = fs.Read(buffer, 0, maxBytes);
        return Encoding.UTF8.GetString(buffer, 0, read) + "\r\n... [truncated]";
    }

    private static CrashLogEntry ParseEntry(string filePath, string content)
    {
        var name = Path.GetFileNameWithoutExtension(filePath);
        var timestamp = TryParseTimestampFromName(name) ?? DateTime.MinValue;
        var source = ExtractField(content, "source=");
        var message = ExtractField(content, "message=");
        return new CrashLogEntry(filePath, timestamp, source, message, content);
    }

    private static DateTime? TryParseTimestampFromName(string name)
    {
        const string prefix = "crash-";
        const int timestampLength = 19; // yyyyMMdd-HHmmss-fff

        if (!name.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = name[prefix.Length..];
        if (rest.Length < timestampLength)
        {
            return null;
        }

        var tsPart = rest[..timestampLength];
        if (DateTime.TryParseExact(
                tsPart,
                "yyyyMMdd-HHmmss-fff",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out var dt))
        {
            return dt;
        }

        return null;
    }

    private static string ExtractField(string content, string fieldName)
    {
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.StartsWith(fieldName, StringComparison.Ordinal))
            {
                return trimmed[fieldName.Length..];
            }
        }

        return string.Empty;
    }
}
