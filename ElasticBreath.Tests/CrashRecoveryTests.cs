using System.IO;
using ElasticBreath.App.Services;
using Xunit;

namespace ElasticBreath.Tests;

public sealed class CrashRecoveryTests : IDisposable
{
    private readonly string _tempDir;

    public CrashRecoveryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"eb-crash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void CrashLogger_WritesUniqueFilesAndPrunesBeyondRetentionLimit()
    {
        for (var i = 0; i < CrashLogger.MaxRetainedLogs + 5; i++)
        {
            CrashLogger.WriteToDirectory(_tempDir, "TestSource", $"Error {i}", $"Stack {i}");
        }

        var files = Directory.GetFiles(_tempDir, "crash-*.log");
        Assert.Equal(CrashLogger.MaxRetainedLogs, files.Length);

        var loaded = CrashRecoveryService.ListPendingCrashes(_tempDir);
        Assert.Equal(CrashRecoveryService.MaxEntriesToLoad, loaded.Count);
        Assert.All(loaded, e =>
        {
            Assert.Equal("TestSource", e.Source);
            Assert.NotEqual(DateTime.MinValue, e.Timestamp);
        });
    }

    [Fact]
    public void CrashRecoveryService_TruncatesOversizedLogAndDeletesAll()
    {
        var hugeFile = Path.Combine(_tempDir, "crash-20260812-120000-123.log");
        var hugeBody = "source=Huge\r\nmessage=Big\r\n" + new string('A', CrashRecoveryService.MaxContentBytesPerFile + 4096);
        File.WriteAllText(hugeFile, hugeBody);

        var loaded = CrashRecoveryService.ListPendingCrashes(_tempDir);
        var entry = Assert.Single(loaded);
        Assert.Equal("Huge", entry.Source);
        Assert.Equal("Big", entry.Message);
        Assert.Contains("[truncated]", entry.FullContent, StringComparison.Ordinal);

        CrashRecoveryService.DeleteAll(_tempDir);
        Assert.False(Directory.Exists(_tempDir));
    }
}
