using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ElasticBreath.App.Services;
using Xunit;

namespace ElasticBreath.Tests;

public sealed partial class LocalizationTests
{
    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex PlaceholderRegex();

    [Fact]
    public void LanguagePacks_AreValidUniqueJson_WithSymmetricKeysAndPlaceholders()
    {
        var i18nDir = Path.Combine(AppContext.BaseDirectory, "i18n");
        Assert.True(Directory.Exists(i18nDir), $"i18n directory missing: {i18nDir}");

        var files = Directory.GetFiles(i18nDir, "*.json");
        Assert.Contains(files, f => Path.GetFileName(f).Equals("zh-CN.json", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(files, f => Path.GetFileName(f).Equals("en-US.json", StringComparison.OrdinalIgnoreCase));

        var packs = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var dict = ParseStrictUniqueDictionary(File.ReadAllBytes(file), file);
            packs[Path.GetFileNameWithoutExtension(file)] = dict;
        }

        var baseline = packs["zh-CN"];
        foreach (var (lang, pack) in packs)
        {
            var missing = baseline.Keys.Except(pack.Keys, StringComparer.Ordinal).ToList();
            var extra = pack.Keys.Except(baseline.Keys, StringComparer.Ordinal).ToList();
            Assert.True(missing.Count == 0, $"{lang} missing keys: {string.Join(", ", missing)}");
            Assert.True(extra.Count == 0, $"{lang} extra keys: {string.Join(", ", extra)}");

            foreach (var (key, baseValue) in baseline)
            {
                var basePlaceholders = ExtractPlaceholders(baseValue);
                var targetPlaceholders = ExtractPlaceholders(pack[key]);
                Assert.True(
                    basePlaceholders.SetEquals(targetPlaceholders),
                    $"Placeholder mismatch for key '{key}' in {lang}: expected [{string.Join(",", basePlaceholders)}], got [{string.Join(",", targetPlaceholders)}]");
            }
        }
    }

    [Fact]
    public void LocalizationService_ResilientToCorruptPackBadPlaceholderAndPathTraversal()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"eb-i18n-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "zh-CN.json"), """{"ok": "你好 {0}", "broken_fmt": "坏模板 {0"}""");
            File.WriteAllText(Path.Combine(dir, "bad.json"), "{ invalid json");

            var svc = new LocalizationService(dir);

            // 损坏目标包自动回退 zh-CN
            svc.Load("bad");
            Assert.Equal("zh-CN", svc.CurrentLanguage);
            Assert.Equal("你好 世界", svc.Tf("ok", "世界"));

            // 坏占位符不抛 FormatException，安全返回原模板
            Assert.Equal("坏模板 {0", svc.Tf("broken_fmt", "x"));

            // 路径遍历被拒绝并回退 zh-CN
            svc.Load("../app.meta");
            Assert.Equal("zh-CN", svc.CurrentLanguage);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static Dictionary<string, string> ParseStrictUniqueDictionary(byte[] utf8Bytes, string filePath)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var reader = new Utf8JsonReader(utf8Bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        Assert.True(reader.Read() && reader.TokenType == JsonTokenType.StartObject, $"{filePath} must be a JSON object");

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                break;
            }

            Assert.Equal(JsonTokenType.PropertyName, reader.TokenType);
            var key = reader.GetString()!;
            Assert.True(reader.Read() && reader.TokenType == JsonTokenType.String, $"{filePath} key '{key}' must have string value");
            var val = reader.GetString()!;
            Assert.True(result.TryAdd(key, val), $"{filePath} contains duplicate key '{key}'");
        }

        return result;
    }

    private static HashSet<string> ExtractPlaceholders(string text)
        => PlaceholderRegex().Matches(text).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
}
