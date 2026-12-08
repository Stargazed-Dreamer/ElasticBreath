using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace ElasticBreath.App.Services;

/// <summary>
/// 轻量 JSON 国际化服务：自动发现语言包，支持损坏回退、路径安全校验与格式化异常兜底。
/// </summary>
public sealed class LocalizationService
{
    private const string DefaultLanguage = "zh-CN";
    private static readonly SearchValues<char> DisallowedLanguageChars = SearchValues.Create(
        Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':' }).Distinct().ToArray());

    private readonly Dictionary<string, string> _messages = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _resourceDir;
    private CultureInfo _culture = CultureInfo.GetCultureInfo(DefaultLanguage);

    public LocalizationService()
        : this(Path.Combine(AppContext.BaseDirectory, "i18n"))
    {
    }

    public LocalizationService(string resourceDir)
    {
        _resourceDir = resourceDir;
    }

    public string CurrentLanguage { get; private set; } = DefaultLanguage;

    /// <summary>
    /// 返回资源目录下全部可用语言代码（按不区分大小写升序排列）。
    /// </summary>
    public IReadOnlyList<string> AvailableLanguages
        => Directory.Exists(_resourceDir)
            ? Directory.GetFiles(_resourceDir, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Cast<string>()
                .ToArray()
            : Array.Empty<string>();

    /// <summary>
    /// 加载指定语言包；若语言名非法、文件缺失或 JSON 损坏则自动回退到默认语言（zh-CN），仍失败则以键名兜底。
    /// </summary>
    /// <param name="language">语言代码，如 zh-CN 或 en-US。</param>
    public void Load(string language)
    {
        var resolved = IsSafeLanguageCode(language) ? language.Trim() : DefaultLanguage;
        if (TryLoadFile(resolved))
        {
            return;
        }

        if (!string.Equals(resolved, DefaultLanguage, StringComparison.OrdinalIgnoreCase)
            && TryLoadFile(DefaultLanguage))
        {
            return;
        }

        _messages.Clear();
        SetLanguageMetadata(DefaultLanguage);
    }

    /// <summary>
    /// 获取译文；键缺失时返回键名本身。
    /// </summary>
    /// <param name="key">翻译键。</param>
    public string T(string key)
        => _messages.TryGetValue(key, out var value) ? value : key;

    /// <summary>
    /// 获取译文并按当前语言文化格式化；若模板占位符损坏则返回原模板而非抛出异常。
    /// </summary>
    /// <param name="key">翻译键。</param>
    /// <param name="args">格式化参数。</param>
    public string Tf(string key, params object[] args)
    {
        var template = T(key);
        try
        {
            return string.Format(_culture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    private bool TryLoadFile(string languageCode)
    {
        var path = Path.Combine(_resourceDir, $"{languageCode}.json");
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (dict is null)
            {
                return false;
            }

            _messages.Clear();
            foreach (var pair in dict)
            {
                _messages[pair.Key] = pair.Value;
            }

            SetLanguageMetadata(languageCode);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void SetLanguageMetadata(string languageCode)
    {
        CurrentLanguage = languageCode;
        try
        {
            _culture = CultureInfo.GetCultureInfo(languageCode);
        }
        catch (CultureNotFoundException)
        {
            _culture = CultureInfo.InvariantCulture;
        }
    }

    private static bool IsSafeLanguageCode(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return false;
        }

        var trimmed = language.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.AsSpan().IndexOfAny(DisallowedLanguageChars) >= 0)
        {
            return false;
        }

        return true;
    }
}
