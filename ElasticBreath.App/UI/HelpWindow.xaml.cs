using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using ElasticBreath.App.Services;
using MediaColor = System.Windows.Media.Color;

namespace ElasticBreath.App.UI;

/// <summary>
/// 帮助窗口：以 FlowDocument 渲染双语使用说明，使用冻结画刷区分鼠尾草绿小标题与正文段落。
/// </summary>
public partial class HelpWindow : Window
{
    private static readonly SolidColorBrush HeadingBrush = CreateFrozenBrush(MediaColor.FromRgb(47, 125, 91));
    private static readonly SolidColorBrush BodyBrush = CreateFrozenBrush(MediaColor.FromRgb(48, 54, 50));

    public HelpWindow(LocalizationService localization)
    {
        InitializeComponent();
        Title = localization.T("help.title");
        HeadingText.Text = localization.T("help.heading");
        CloseButton.Content = localization.T("help.close");

        RenderBody(localization.T("help.body"));
    }

    private void RenderBody(string body)
    {
        Doc.Blocks.Clear();
        var lines = body.Split('\n');
        var isFirstBlock = true;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd('\r');
            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            var p = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 8),
                LineHeight = 26
            };

            if (IsHeading(line))
            {
                p.Inlines.Add(new Run(line)
                {
                    FontSize = 16.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = HeadingBrush
                });
                p.Margin = new Thickness(0, isFirstBlock ? 0 : 14, 0, 6);
            }
            else
            {
                p.Inlines.Add(new Run(line)
                {
                    Foreground = BodyBrush
                });
            }

            Doc.Blocks.Add(p);
            isFirstBlock = false;
        }
    }

    /// <summary>判断一行是否为小标题（以【...】或 [...] 开头）。</summary>
    private static bool IsHeading(string line)
    {
        var t = line.TrimStart();
        return t.StartsWith('【') || t.StartsWith('[');
    }

    private static SolidColorBrush CreateFrozenBrush(MediaColor color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
