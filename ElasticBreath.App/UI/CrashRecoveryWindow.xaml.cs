using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using ElasticBreath.App.Services;

namespace ElasticBreath.App.UI;

/// <summary>
/// 崩溃恢复提示窗口：启动时发现未处理崩溃日志后展示详情，支持一键复制（带内联已复制反馈）或确认清除。
/// </summary>
public partial class CrashRecoveryWindow : Window
{
    private readonly LocalizationService _localization;
    private readonly IReadOnlyList<CrashLogEntry> _entries;
    private readonly DispatcherTimer _copyResetTimer;
    private readonly string _detailText;

    public CrashRecoveryWindow(LocalizationService localization, IReadOnlyList<CrashLogEntry> entries)
    {
        InitializeComponent();
        _localization = localization;
        _entries = entries;

        _copyResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer.Stop();
            CopyButton.Content = _localization.T("crash.copy");
        };

        Title = localization.T("crash.title");
        HeadingText.Text = localization.T("crash.heading");
        DescriptionText.Text = localization.Tf("crash.description", entries.Count);
        CopyButton.Content = localization.T("crash.copy");
        DismissButton.Content = localization.T("crash.dismiss");

        _detailText = BuildDetailText();
        DetailTextBox.Text = _detailText;
    }

    private string BuildDetailText()
    {
        var sb = new StringBuilder();
        var fileLabel = _localization.T("crash.detail.file");
        var timeLabel = _localization.T("crash.detail.time");
        var unknownTime = _localization.T("crash.detail.unknown_time");
        var sourceLabel = _localization.T("crash.detail.source");
        var messageLabel = _localization.T("crash.detail.message");

        for (var i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (i > 0)
            {
                sb.AppendLine();
                sb.AppendLine("────────────────────────────────────────");
                sb.AppendLine();
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"# {i + 1}/{_entries.Count}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"{fileLabel}: {e.FilePath}");
            var formattedTime = e.Timestamp == DateTime.MinValue
                ? unknownTime
                : e.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            sb.AppendLine(CultureInfo.InvariantCulture, $"{timeLabel}: {formattedTime}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"{sourceLabel}: {e.Source}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"{messageLabel}: {e.Message}");
            sb.AppendLine();
            sb.AppendLine(e.FullContent);
        }

        return sb.ToString();
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(_detailText);
            _copyResetTimer.Stop();
            CopyButton.Content = _localization.T("status.copied");
            _copyResetTimer.Start();
        }
        catch
        {
            // 某些环境剪贴板不可用时静默忽略
        }
    }

    private void DismissButton_Click(object sender, RoutedEventArgs e)
    {
        CrashRecoveryService.DeleteAll();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _copyResetTimer.Stop();
        base.OnClosed(e);
    }
}
