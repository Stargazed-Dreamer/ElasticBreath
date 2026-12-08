using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Threading;
using ElasticBreath.App.Services;
using Clipboard = System.Windows.Clipboard;
using WpfButton = System.Windows.Controls.Button;

namespace ElasticBreath.App.UI;

/// <summary>
/// 关于窗口：展示版本、作者、仓库链接与开源协议，所有复制与目录提示均采用柔和内联微反馈，不弹出模态弹窗。
/// </summary>
public partial class AboutWindow : Window
{
    private readonly LocalizationService _localization;
    private readonly AppMeta _meta;
    private readonly DispatcherTimer _copyResetTimer;
    private readonly DispatcherTimer _feedbackResetTimer;
    private WpfButton? _feedbackButton;
    private string? _feedbackOriginalLabel;

    public AboutWindow(LocalizationService localization, AppMetaService metaService)
    {
        InitializeComponent();
        _localization = localization;
        _meta = metaService.Load();

        _copyResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _copyResetTimer.Tick += (_, _) => ResetCopyButtonFeedback();

        _feedbackResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3500) };
        _feedbackResetTimer.Tick += (_, _) =>
        {
            _feedbackResetTimer.Stop();
            FeedbackText.Visibility = Visibility.Collapsed;
        };

        Title = _localization.T("about.title");
        AppNameText.Text = _localization.T("app.name");
        VersionText.Text = string.IsNullOrEmpty(_meta.Version)
            ? _localization.T("about.version_unknown")
            : _localization.Tf("about.version_format", _meta.Version);

        AuthorLabel.Text = _localization.T("about.author");
        if (string.IsNullOrEmpty(_meta.Authors))
        {
            AuthorRow.Visibility = Visibility.Collapsed;
        }
        else
        {
            AuthorValue.Text = _meta.Authors;
        }

        // 仅接受合法 http/https 绝对 URI，非法链接自动折叠防异常与非 HTTP Shell 执行
        RepoLabel.Text = _localization.T("about.repository");
        if (!TryCreateSafeHttpUri(_meta.Repository, out var repoUri))
        {
            RepoRow.Visibility = Visibility.Collapsed;
        }
        else
        {
            RepoLink.NavigateUri = repoUri;
            RepoLink.Inlines.Add(_meta.Repository);
            CopyRepoButton.Content = _localization.T("about.copy_repo");
        }

        LicenseLabel.Text = _localization.T("about.license");
        if (string.IsNullOrEmpty(_meta.License))
        {
            LicenseRow.Visibility = Visibility.Collapsed;
        }
        else
        {
            LicenseValue.Text = _meta.License;
        }

        CopyVersionButton.Content = _localization.T("about.copy_version");
        OpenCrashLogButton.Content = _localization.T("about.open_crash_log");
        CloseButton.Content = _localization.T("about.close");

        LoadAppIcon();
    }

    private void LoadAppIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Resource", "icon.ico");
        if (!File.Exists(iconPath))
        {
            return;
        }

        try
        {
            var decoder = BitmapDecoder.Create(
                new Uri(iconPath),
                BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.OnLoad);

            BitmapFrame? best = null;
            foreach (var frame in decoder.Frames)
            {
                if (best is null || frame.PixelWidth > best.PixelWidth)
                {
                    best = frame;
                }
            }

            if (best is not null)
            {
                AppIcon.Source = best;
            }
        }
        catch
        {
            // 图标加载失败不影响窗口其他功能
        }
    }

    internal static bool TryCreateSafeHttpUri(string? raw, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private void RepoLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (e.Uri is not null
            && (e.Uri.Scheme == Uri.UriSchemeHttp || e.Uri.Scheme == Uri.UriSchemeHttps))
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch
            {
                // 启动浏览器失败时静默；用户可改用“复制链接”手动打开
            }
        }
        e.Handled = true;
    }

    private void CopyRepoButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_meta.Repository))
        {
            return;
        }

        try
        {
            Clipboard.SetText(_meta.Repository);
            FlashCopiedOnButton(CopyRepoButton, _localization.T("about.copy_repo"));
        }
        catch
        {
            // 剪贴板被其他进程独占时静默
        }
    }

    private void CopyVersionButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(BuildVersionInfoText());
            FlashCopiedOnButton(CopyVersionButton, _localization.T("about.copy_version"));
        }
        catch
        {
            // 同上静默
        }
    }

    private void FlashCopiedOnButton(WpfButton button, string originalLabel)
    {
        ResetCopyButtonFeedback();
        _feedbackButton = button;
        _feedbackOriginalLabel = originalLabel;
        button.Content = _localization.T("status.copied");
        _copyResetTimer.Start();
    }

    private void ResetCopyButtonFeedback()
    {
        _copyResetTimer.Stop();
        if (_feedbackButton is not null && _feedbackOriginalLabel is not null)
        {
            _feedbackButton.Content = _feedbackOriginalLabel;
        }
        _feedbackButton = null;
        _feedbackOriginalLabel = null;
    }

    private void OpenCrashLogButton_Click(object sender, RoutedEventArgs e)
    {
        var dir = AppMetaService.CrashLogDirectory;
        if (!Directory.Exists(dir))
        {
            ShowInlineFeedback(_localization.T("about.crash_log_missing"), isWarning: false);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch
        {
            ShowInlineFeedback(_localization.T("about.crash_log_open_failed"), isWarning: true);
        }
    }

    private void ShowInlineFeedback(string message, bool isWarning)
    {
        _feedbackResetTimer.Stop();
        FeedbackText.Text = message;
        FeedbackText.Foreground = (System.Windows.Media.Brush)FindResource(isWarning ? "DangerTextBrush" : "TextSecondaryBrush");
        FeedbackText.Visibility = Visibility.Visible;
        _feedbackResetTimer.Start();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private string BuildVersionInfoText()
    {
        var sb = new StringBuilder();
        sb.Append(_localization.T("app.name")).Append(' ').AppendLine(_meta.Version);
        if (!string.IsNullOrEmpty(_meta.Authors))
        {
            sb.Append(_localization.T("about.author")).Append(": ").AppendLine(_meta.Authors);
        }
        if (!string.IsNullOrEmpty(_meta.Repository))
        {
            sb.Append(_localization.T("about.repository")).Append(": ").AppendLine(_meta.Repository);
        }
        if (!string.IsNullOrEmpty(_meta.License))
        {
            sb.Append(_localization.T("about.license")).Append(": ").AppendLine(_meta.License);
        }
        sb.Append("OS: ").AppendLine(Environment.OSVersion.ToString());
        sb.Append("Runtime: .NET ").AppendLine(Environment.Version.ToString());
        return sb.ToString();
    }

    protected override void OnClosed(EventArgs e)
    {
        _copyResetTimer.Stop();
        _feedbackResetTimer.Stop();
        base.OnClosed(e);
    }
}
