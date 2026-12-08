using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ElasticBreath.App.Domain;

namespace ElasticBreath.App.Services;

/// <summary>
/// 配置持久化存储服务：支持 JSON 中以算术表达式（如 "35*60"）保存数值字段、
/// 单字段容错降级、损坏文件备份、旧版配置平滑迁移以及临时文件原子替换落盘。
/// </summary>
public sealed class SettingsStore
{
    private const int MaxCorruptBackups = 5;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>数值字段名及是否为整型（true = int，false = double）。</summary>
    private static readonly Dictionary<string, bool> NumericFieldIsInt = new(StringComparer.Ordinal)
    {
        { "minWorkSeconds", true },
        { "maxWorkSeconds", true },
        { "defaultRestSeconds", true },
        { "restOvertimeSeconds", true },
        { "minEffectiveRestSeconds", true },
        { "awayThresholdSeconds", true },
        { "autoRestAfterIdleSeconds", true },
        { "idleToWorkDetectSeconds", true },
        { "restToWorkDetectSeconds", true },
        { "smartDetectGapSeconds", true },
        { "cornerHoverSeconds", false },
        { "glowMaxThicknessPixels", true },
        { "overlayOpacity", false },
        { "reTopmostIntervalSeconds", true }
    };

    private readonly string _settingsPath;

    /// <summary>使用默认配置路径（应用目录下 config/settings.json）。</summary>
    public SettingsStore()
        : this(Path.Combine(AppContext.BaseDirectory, "config", "settings.json"))
    {
    }

    /// <summary>指定配置文件路径（便于测试隔离或自定义部署）。</summary>
    public SettingsStore(string settingsPath)
    {
        _settingsPath = settingsPath;
    }

    /// <summary>
    /// 加载配置文件。文件缺失时写入默认配置；单字段非法时仅回退该字段默认值；
    /// 若顶层 JSON 语法彻底损坏则先备份原文件再回退默认配置。
    /// </summary>
    public ElasticBreathSettings Load()
    {
        if (!File.Exists(_settingsPath))
        {
            var defaults = new ElasticBreathSettings().Sanitize();
            try
            {
                Save(defaults);
            }
            catch
            {
                // 首次写入失败不应阻断应用启动
            }
            return defaults;
        }

        string json;
        try
        {
            json = File.ReadAllText(_settingsPath, Utf8NoBom);
        }
        catch
        {
            return new ElasticBreathSettings().Sanitize();
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            BackupCorruptFile();
            return new ElasticBreathSettings().Sanitize();
        }

        JsonNode? rootNode;
        try
        {
            rootNode = JsonNode.Parse(json, documentOptions: ParseOptions);
        }
        catch
        {
            BackupCorruptFile();
            return new ElasticBreathSettings().Sanitize();
        }

        if (rootNode is not JsonObject obj)
        {
            BackupCorruptFile();
            return new ElasticBreathSettings().Sanitize();
        }

        var rawExprs = new Dictionary<string, string>(StringComparer.Ordinal);
        MigrateLegacyFields(obj);
        NormalizeNumericFields(obj, rawExprs);
        NormalizeOptionalWindowBounds(obj);

        try
        {
            var normalizedJson = obj.ToJsonString();
            var settings = JsonSerializer.Deserialize<ElasticBreathSettings>(normalizedJson, SerializerOptions)
                ?? new ElasticBreathSettings();
            settings.RawExpressions = rawExprs;
            return settings.Sanitize();
        }
        catch
        {
            BackupCorruptFile();
            return new ElasticBreathSettings().Sanitize();
        }
    }

    /// <summary>
    /// 校验并原子保存配置。仅当算术表达式求值与 <see cref="ElasticBreathSettings.Sanitize"/> 后的实际值一致时才写回原算式。
    /// </summary>
    public void Save(ElasticBreathSettings settings)
    {
        var normalized = settings.Sanitize();
        var json = JsonSerializer.Serialize(normalized, SerializerOptions);

        if (normalized.RawExpressions.Count > 0)
        {
            var node = JsonNode.Parse(json);
            if (node is JsonObject obj)
            {
                foreach (var (fieldName, _) in NumericFieldIsInt)
                {
                    if (!normalized.RawExpressions.TryGetValue(fieldName, out var rawExpr))
                    {
                        continue;
                    }

                    var trimmed = rawExpr?.Trim();
                    if (string.IsNullOrWhiteSpace(trimmed) || IsPlainNumber(trimmed))
                    {
                        normalized.RawExpressions.Remove(fieldName);
                        continue;
                    }

                    if (!obj.TryGetPropertyValue(fieldName, out var numNode)
                        || numNode is not JsonValue numVal
                        || !numVal.TryGetValue(out double actualValue))
                    {
                        normalized.RawExpressions.Remove(fieldName);
                        continue;
                    }

                    // 防止 Sanitize 修正字段后仍把冲突的旧表达式写回磁盘
                    if (ExpressionEvaluator.TryEvaluate(trimmed, out var evaluated, out _)
                        && Math.Abs(evaluated - actualValue) <= 1e-9)
                    {
                        obj[fieldName] = trimmed;
                        normalized.RawExpressions[fieldName] = trimmed;
                    }
                    else
                    {
                        normalized.RawExpressions.Remove(fieldName);
                    }
                }

                json = obj.ToJsonString(SerializerOptions);
            }
        }

        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = Path.Combine(
            string.IsNullOrEmpty(dir) ? AppContext.BaseDirectory : dir,
            $"{Path.GetFileName(_settingsPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllText(tmpPath, json, Utf8NoBom);
            File.Move(tmpPath, _settingsPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
                // 忽略临时文件清理失败
            }
        }
    }

    /// <summary>
    /// 向下兼容旧版单开关 enableTopProgressBar：仅在新版工作/休息开关均未配置时自动迁移。
    /// </summary>
    private static void MigrateLegacyFields(JsonObject obj)
    {
        if (obj.TryGetPropertyValue("enableTopProgressBar", out var legacyNode)
            && legacyNode is JsonValue legacyVal
            && legacyVal.TryGetValue(out bool legacyEnabled)
            && legacyEnabled
            && !obj.ContainsKey("enableTopProgressBarInWork")
            && !obj.ContainsKey("enableTopProgressBarInRest"))
        {
            obj["enableTopProgressBarInWork"] = true;
            obj["enableTopProgressBarInRest"] = true;
        }
    }

    private static void NormalizeNumericFields(JsonObject obj, Dictionary<string, string> rawExprs)
    {
        foreach (var (fieldName, isInt) in NumericFieldIsInt)
        {
            if (!obj.TryGetPropertyValue(fieldName, out var valueNode))
            {
                continue;
            }

            if (valueNode is not JsonValue jv)
            {
                obj.Remove(fieldName);
                continue;
            }

            // 字符串形态（支持纯数字字符串 "2100" 与算术表达式 "35*60"）
            if (jv.TryGetValue(out string? strVal))
            {
                var trimmed = strVal?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)
                    || !ExpressionEvaluator.TryEvaluate(trimmed, out var evaluated, out _))
                {
                    obj.Remove(fieldName);
                    continue;
                }

                if (isInt)
                {
                    if (!TryConvertExactInt(evaluated, out var intVal))
                    {
                        obj.Remove(fieldName);
                        continue;
                    }

                    obj[fieldName] = intVal;
                }
                else
                {
                    obj[fieldName] = evaluated;
                }

                if (!IsPlainNumber(trimmed))
                {
                    rawExprs[fieldName] = trimmed;
                }

                continue;
            }

            // 非字符串形态：校验是否为合法数字，避免 bool/溢出数字导致整份反序列化失败
            if (jv.TryGetValue(out double numericValue))
            {
                if (double.IsNaN(numericValue) || double.IsInfinity(numericValue))
                {
                    obj.Remove(fieldName);
                    continue;
                }

                if (isInt)
                {
                    if (!TryConvertExactInt(numericValue, out var intVal))
                    {
                        obj.Remove(fieldName);
                        continue;
                    }

                    obj[fieldName] = intVal;
                }
            }
            else
            {
                obj.Remove(fieldName);
            }
        }
    }

    private static readonly string[] OptionalWindowBoundsFields =
    [
        "mainWindowLeft",
        "mainWindowTop",
        "mainWindowWidth",
        "mainWindowHeight"
    ];

    private static void NormalizeOptionalWindowBounds(JsonObject obj)
    {
        foreach (var field in OptionalWindowBoundsFields)
        {
            if (!obj.TryGetPropertyValue(field, out var node) || node is null)
            {
                continue;
            }

            if (node is not JsonValue jv || !jv.TryGetValue(out double value) || !double.IsFinite(value))
            {
                obj.Remove(field);
            }
        }

        if (obj.TryGetPropertyValue("mainWindowMaximized", out var maxNode)
            && (maxNode is not JsonValue maxVal || !maxVal.TryGetValue(out bool _)))
        {
            obj.Remove("mainWindowMaximized");
        }
    }

    private static bool TryConvertExactInt(double value, out int result)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < int.MinValue || value > int.MaxValue)
        {
            result = 0;
            return false;
        }

        var rounded = Math.Round(value);
        if (Math.Abs(value - rounded) > 1e-9 || rounded < int.MinValue || rounded > int.MaxValue)
        {
            result = 0;
            return false;
        }

        result = (int)rounded;
        return true;
    }

    private static bool IsPlainNumber(string text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private void BackupCorruptFile()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return;
            }

            var dir = Path.GetDirectoryName(_settingsPath);
            var fileName = Path.GetFileName(_settingsPath);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            var backupPath = Path.Combine(
                string.IsNullOrEmpty(dir) ? AppContext.BaseDirectory : dir,
                $"{fileName}.corrupt.{stamp}.bak");

            File.Copy(_settingsPath, backupPath, overwrite: true);

            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                var backups = Directory.GetFiles(dir, $"{fileName}.corrupt.*.bak")
                    .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
                    .Skip(MaxCorruptBackups);

                foreach (var old in backups)
                {
                    try
                    {
                        File.Delete(old);
                    }
                    catch
                    {
                        // 忽略单个旧备份删除失败
                    }
                }
            }
        }
        catch
        {
            // 备份失败不应阻断配置回退
        }
    }
}
