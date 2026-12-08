using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using Controls = System.Windows.Controls;
using ElasticBreath.App.Domain;
using ElasticBreath.App.Services;
using Forms = System.Windows.Forms;

namespace ElasticBreath.App.UI;

/// <summary>
/// 设置窗口：提供 4 张无边框卡片分组、滑动开关、实时算式校验、离线主控屏保留与内联应用反馈。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly ElasticBreathSettings _settings;
    private readonly LocalizationService _localization;
    private readonly Dictionary<Controls.TextBox, Controls.TextBlock> _errors = new();
    private readonly DispatcherTimer _feedbackTimer;
    private bool _isLoading;

    public SettingsWindow(ElasticBreathSettings settings, LocalizationService localization)
    {
        InitializeComponent();
        _settings = settings;
        _localization = localization;

        _feedbackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(2400)
        };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Visibility = Visibility.Collapsed;
        };

        BindErrorBlocks();
        ApplyLocalization();
        PopulateCombos(_settings.PreferredDisplay);
        LoadValues();
        ValidateAll();
    }

    public event EventHandler? SettingsApplied;

    private void BindErrorBlocks()
    {
        _errors[MinWorkBox] = MinWorkError;
        _errors[MaxWorkBox] = MaxWorkError;
        _errors[DefaultRestBox] = DefaultRestError;
        _errors[OvertimeRestBox] = OvertimeRestError;
        _errors[MinEffectiveRestBox] = MinEffectiveRestError;
        _errors[AwayThresholdBox] = AwayThresholdError;
        _errors[AutoRestIdleBox] = AutoRestIdleError;
        _errors[IdleToWorkDetectBox] = IdleToWorkDetectError;
        _errors[RestToWorkDetectBox] = RestToWorkDetectError;
        _errors[SmartDetectGapBox] = SmartDetectGapError;
        _errors[CornerHoverSecondsBox] = CornerHoverSecondsError;
        _errors[GlowMaxPxBox] = GlowMaxPxError;
        _errors[OverlayOpacityBox] = OverlayOpacityError;
        _errors[ReTopmostIntervalBox] = ReTopmostIntervalError;
    }

    private void ApplyLocalization()
    {
        Title = _localization.T("settings.title");
        TimeGroupTitle.Text = _localization.T("settings.group.time");
        InteractionGroupTitle.Text = _localization.T("settings.group.interaction");
        VisualGroupTitle.Text = _localization.T("settings.group.visual");
        GeneralGroupTitle.Text = _localization.T("settings.group.general");

        MinWorkLabel.Text = LabeledRange("settings.min_work", ElasticBreathSettings.MinWorkSecondsMin, ElasticBreathSettings.MinWorkSecondsMax);
        MaxWorkLabel.Text = LabeledRange("settings.max_work", ElasticBreathSettings.MaxWorkSecondsMin, ElasticBreathSettings.MaxWorkSecondsMax);
        DefaultRestLabel.Text = LabeledRange("settings.default_rest", ElasticBreathSettings.DefaultRestSecondsMin, ElasticBreathSettings.DefaultRestSecondsMax);
        OvertimeRestLabel.Text = LabeledRange("settings.overtime_rest", ElasticBreathSettings.RestOvertimeSecondsMin, ElasticBreathSettings.RestOvertimeSecondsMax);
        MinEffectiveRestLabel.Text = LabeledRange("settings.min_effective_rest", ElasticBreathSettings.MinEffectiveRestSecondsMin, ElasticBreathSettings.MinEffectiveRestSecondsMax);
        AwayThresholdLabel.Text = LabeledRange("settings.away_threshold", ElasticBreathSettings.AwayThresholdSecondsMin, ElasticBreathSettings.AwayThresholdSecondsMax);
        AutoRestIdleLabel.Text = LabeledRange("settings.auto_rest_idle", ElasticBreathSettings.AutoRestAfterIdleSecondsMin, ElasticBreathSettings.AutoRestAfterIdleSecondsMax);
        IdleToWorkDetectLabel.Text = LabeledRange("settings.idle_to_work_detect", ElasticBreathSettings.IdleToWorkDetectSecondsMin, ElasticBreathSettings.IdleToWorkDetectSecondsMax);
        RestToWorkDetectLabel.Text = LabeledRange("settings.rest_to_work_detect", ElasticBreathSettings.RestToWorkDetectSecondsMin, ElasticBreathSettings.RestToWorkDetectSecondsMax);
        SmartDetectGapLabel.Text = LabeledRange("settings.smart_detect_gap", ElasticBreathSettings.SmartDetectGapSecondsMin, ElasticBreathSettings.SmartDetectGapSecondsMax);
        CornerHoverSecondsLabel.Text = _localization.Tf("settings.label_with_range_float", _localization.T("settings.corner_hover_seconds"), ElasticBreathSettings.CornerHoverSecondsMin, ElasticBreathSettings.CornerHoverSecondsMax);
        GlowMaxPxLabel.Text = _localization.T("settings.glow_max_px");
        OverlayOpacityLabel.Text = _localization.T("settings.overlay_opacity");
        ReTopmostIntervalLabel.Text = LabeledRange("settings.re_topmost_interval", ElasticBreathSettings.ReTopmostIntervalSecondsMin, ElasticBreathSettings.ReTopmostIntervalSecondsMax);
        PreferredDisplayLabel.Text = _localization.T("settings.preferred_display");
        LanguageLabel.Text = _localization.T("settings.language");
        CloseBehaviorLabel.Text = _localization.T("settings.close_behavior");

        TopBarWorkToggle.Content = _localization.T("settings.enable_top_bar_work");
        TopBarWorkSafeToggle.Content = _localization.T("settings.enable_top_bar_work_safe");
        TopBarRestToggle.Content = _localization.T("settings.enable_top_bar_rest");
        EdgeGlowToggle.Content = _localization.T("settings.enable_edge_glow");
        RestEdgeGlowToggle.Content = _localization.T("settings.enable_rest_edge_glow");
        CornerHoverToggle.Content = _localization.T("settings.enable_corner_hover");
        FullscreenHideToggle.Content = _localization.T("settings.fullscreen_hide");
        ReTopmostToggle.Content = _localization.T("settings.enable_re_topmost");
        SecondaryFlashToggle.Content = _localization.T("settings.secondary_flash");

        ApplyButton.Content = _localization.T("settings.apply");
        SaveButton.Content = _localization.T("settings.save");
        CancelButton.Content = _localization.T("settings.cancel");
    }

    private string LabeledRange(string labelKey, int min, int max)
        => _localization.Tf("settings.label_with_range", _localization.T(labelKey), min, max);

    private string GetRawOrValue(string key, double value)
    {
        if (_settings.RawExpressions.TryGetValue(key, out var raw) && !string.IsNullOrWhiteSpace(raw))
        {
            return raw;
        }
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private void PopulateCombos(string? configuredDisplay)
    {
        var languages = _localization.AvailableLanguages;
        LanguageBox.ItemsSource = languages.Count > 0 ? languages : new[] { "zh-CN", "en-US" };

        PreferredDisplayBox.Items.Clear();
        PreferredDisplayBox.Items.Add(new DisplayItem("auto", _localization.T("settings.display.auto")));

        var screens = Forms.Screen.AllScreens;
        var hasConfiguredOnline = false;
        foreach (var screen in screens)
        {
            if (string.Equals(screen.DeviceName, configuredDisplay, StringComparison.OrdinalIgnoreCase))
            {
                hasConfiguredOnline = true;
            }
            PreferredDisplayBox.Items.Add(new DisplayItem(
                screen.DeviceName,
                $"{screen.DeviceName} ({screen.Bounds.Width}×{screen.Bounds.Height})"));
        }

        // 若用户此前指定的外接显示器当前已拔除，仍保留该离线选项，避免下拉框变空白覆盖配置
        if (!string.IsNullOrWhiteSpace(configuredDisplay)
            && !string.Equals(configuredDisplay, "auto", StringComparison.OrdinalIgnoreCase)
            && !hasConfiguredOnline)
        {
            PreferredDisplayBox.Items.Add(new DisplayItem(
                configuredDisplay,
                _localization.Tf("settings.display.offline", configuredDisplay)));
        }

        PreferredDisplayBox.DisplayMemberPath = nameof(DisplayItem.Label);
        PreferredDisplayBox.SelectedValuePath = nameof(DisplayItem.Value);

        CloseBehaviorBox.Items.Clear();
        CloseBehaviorBox.Items.Add(new CloseBehaviorItem(CloseBehavior.Exit, _localization.T("settings.close_behavior.exit")));
        CloseBehaviorBox.Items.Add(new CloseBehaviorItem(CloseBehavior.MinimizeToTray, _localization.T("settings.close_behavior.tray")));
        CloseBehaviorBox.DisplayMemberPath = nameof(CloseBehaviorItem.Label);
        CloseBehaviorBox.SelectedValuePath = nameof(CloseBehaviorItem.Value);
    }

    private void LoadValues()
    {
        _isLoading = true;
        MinWorkBox.Text = GetRawOrValue("minWorkSeconds", _settings.MinWorkSeconds);
        MaxWorkBox.Text = GetRawOrValue("maxWorkSeconds", _settings.MaxWorkSeconds);
        DefaultRestBox.Text = GetRawOrValue("defaultRestSeconds", _settings.DefaultRestSeconds);
        OvertimeRestBox.Text = GetRawOrValue("restOvertimeSeconds", _settings.RestOvertimeSeconds);
        MinEffectiveRestBox.Text = GetRawOrValue("minEffectiveRestSeconds", _settings.MinEffectiveRestSeconds);
        AwayThresholdBox.Text = GetRawOrValue("awayThresholdSeconds", _settings.AwayThresholdSeconds);
        AutoRestIdleBox.Text = GetRawOrValue("autoRestAfterIdleSeconds", _settings.AutoRestAfterIdleSeconds);
        IdleToWorkDetectBox.Text = GetRawOrValue("idleToWorkDetectSeconds", _settings.IdleToWorkDetectSeconds);
        RestToWorkDetectBox.Text = GetRawOrValue("restToWorkDetectSeconds", _settings.RestToWorkDetectSeconds);
        SmartDetectGapBox.Text = GetRawOrValue("smartDetectGapSeconds", _settings.SmartDetectGapSeconds);
        CornerHoverSecondsBox.Text = GetRawOrValue("cornerHoverSeconds", _settings.CornerHoverSeconds);
        GlowMaxPxBox.Text = GetRawOrValue("glowMaxThicknessPixels", _settings.GlowMaxThicknessPixels);
        OverlayOpacityBox.Text = GetRawOrValue("overlayOpacity", _settings.OverlayOpacity);
        ReTopmostIntervalBox.Text = GetRawOrValue("reTopmostIntervalSeconds", _settings.ReTopmostIntervalSeconds);

        TopBarWorkToggle.IsChecked = _settings.EnableTopProgressBarInWork;
        TopBarWorkSafeToggle.IsChecked = _settings.EnableTopProgressBarInWork && _settings.EnableTopProgressBarInWorkSafe;
        TopBarRestToggle.IsChecked = _settings.EnableTopProgressBarInRest;
        UpdateTopBarSafeToggleState();
        EdgeGlowToggle.IsChecked = _settings.EnableEdgeGlow;
        RestEdgeGlowToggle.IsChecked = _settings.EnableRestEdgeGlow;
        CornerHoverToggle.IsChecked = _settings.EnableCornerHover;
        FullscreenHideToggle.IsChecked = _settings.FullscreenHideMode;
        ReTopmostToggle.IsChecked = _settings.EnablePeriodicReTopmost;
        SecondaryFlashToggle.IsChecked = _settings.EnableSecondaryMonitorFlash;

        LanguageBox.SelectedItem = _settings.Language;
        PreferredDisplayBox.SelectedValue = string.IsNullOrWhiteSpace(_settings.PreferredDisplay) ? "auto" : _settings.PreferredDisplay;
        CloseBehaviorBox.SelectedValue = _settings.CloseBehaviorOnMainWindowClose;
        _isLoading = false;
    }

    private void TopBarWorkToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }
        UpdateTopBarSafeToggleState();
    }

    private void UpdateTopBarSafeToggleState()
    {
        var workEnabled = TopBarWorkToggle.IsChecked == true;
        TopBarWorkSafeToggle.IsEnabled = workEnabled;
        if (!workEnabled)
        {
            TopBarWorkSafeToggle.IsChecked = false;
        }
    }

    private void AnyInputChanged(object sender, Controls.TextChangedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }
        ValidateAll();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyValues())
        {
            ShowInlineFeedback(_localization.T("status.invalid_settings"), isError: true);
            return;
        }

        SettingsApplied?.Invoke(this, EventArgs.Empty);

        // 语言可能在应用时切换，立即刷新当前设置窗文案并保留选项
        var selectedDisplay = _settings.PreferredDisplay;
        var selectedClose = _settings.CloseBehaviorOnMainWindowClose;
        var selectedLanguage = _settings.Language;
        ApplyLocalization();
        PopulateCombos(selectedDisplay);
        LanguageBox.SelectedItem = selectedLanguage;
        PreferredDisplayBox.SelectedValue = string.IsNullOrWhiteSpace(selectedDisplay) ? "auto" : selectedDisplay;
        CloseBehaviorBox.SelectedValue = selectedClose;

        ShowInlineFeedback(_localization.T("status.applied"), isError: false);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyValues())
        {
            ShowInlineFeedback(_localization.T("status.invalid_settings"), isError: true);
            return;
        }

        SettingsApplied?.Invoke(this, EventArgs.Empty);
        DialogResult = true;
        Close();
    }

    private void ShowInlineFeedback(string message, bool isError)
    {
        _feedbackTimer.Stop();
        FeedbackText.Text = message;
        FeedbackText.Foreground = (System.Windows.Media.Brush)FindResource(isError ? "DangerTextBrush" : "AccentBrush");
        FeedbackText.Visibility = Visibility.Visible;
        if (!isError)
        {
            _feedbackTimer.Start();
        }
    }

    private bool TryApplyValues()
    {
        if (!ValidateAll())
        {
            return false;
        }

        _settings.MinWorkSeconds = ReadInt(MinWorkBox);
        _settings.MaxWorkSeconds = ReadInt(MaxWorkBox);
        _settings.DefaultRestSeconds = ReadInt(DefaultRestBox);
        _settings.RestOvertimeSeconds = ReadInt(OvertimeRestBox);
        _settings.MinEffectiveRestSeconds = ReadInt(MinEffectiveRestBox);
        _settings.AwayThresholdSeconds = ReadInt(AwayThresholdBox);
        _settings.AutoRestAfterIdleSeconds = ReadInt(AutoRestIdleBox);
        _settings.IdleToWorkDetectSeconds = ReadInt(IdleToWorkDetectBox);
        _settings.RestToWorkDetectSeconds = ReadInt(RestToWorkDetectBox);
        _settings.SmartDetectGapSeconds = ReadInt(SmartDetectGapBox);
        _settings.CornerHoverSeconds = ReadDouble(CornerHoverSecondsBox);
        _settings.GlowMaxThicknessPixels = ReadInt(GlowMaxPxBox);
        _settings.OverlayOpacity = ReadDouble(OverlayOpacityBox);
        _settings.ReTopmostIntervalSeconds = ReadInt(ReTopmostIntervalBox);

        SaveRawExpression("minWorkSeconds", MinWorkBox.Text);
        SaveRawExpression("maxWorkSeconds", MaxWorkBox.Text);
        SaveRawExpression("defaultRestSeconds", DefaultRestBox.Text);
        SaveRawExpression("restOvertimeSeconds", OvertimeRestBox.Text);
        SaveRawExpression("minEffectiveRestSeconds", MinEffectiveRestBox.Text);
        SaveRawExpression("awayThresholdSeconds", AwayThresholdBox.Text);
        SaveRawExpression("autoRestAfterIdleSeconds", AutoRestIdleBox.Text);
        SaveRawExpression("idleToWorkDetectSeconds", IdleToWorkDetectBox.Text);
        SaveRawExpression("restToWorkDetectSeconds", RestToWorkDetectBox.Text);
        SaveRawExpression("smartDetectGapSeconds", SmartDetectGapBox.Text);
        SaveRawExpression("cornerHoverSeconds", CornerHoverSecondsBox.Text);
        SaveRawExpression("glowMaxThicknessPixels", GlowMaxPxBox.Text);
        SaveRawExpression("overlayOpacity", OverlayOpacityBox.Text);
        SaveRawExpression("reTopmostIntervalSeconds", ReTopmostIntervalBox.Text);

        _settings.Language = LanguageBox.SelectedItem?.ToString() ?? "zh-CN";
        _settings.PreferredDisplay = (PreferredDisplayBox.SelectedValue?.ToString() ?? "auto").Trim();
        _settings.CloseBehaviorOnMainWindowClose = CloseBehaviorBox.SelectedValue is CloseBehavior b ? b : CloseBehavior.MinimizeToTray;

        _settings.EnableTopProgressBarInWork = TopBarWorkToggle.IsChecked == true;
        _settings.EnableTopProgressBarInWorkSafe = _settings.EnableTopProgressBarInWork && TopBarWorkSafeToggle.IsChecked == true;
        _settings.EnableTopProgressBarInRest = TopBarRestToggle.IsChecked == true;
        _settings.EnableEdgeGlow = EdgeGlowToggle.IsChecked == true;
        _settings.EnableRestEdgeGlow = RestEdgeGlowToggle.IsChecked == true;
        _settings.EnableCornerHover = CornerHoverToggle.IsChecked == true;
        _settings.FullscreenHideMode = FullscreenHideToggle.IsChecked == true;
        _settings.EnablePeriodicReTopmost = ReTopmostToggle.IsChecked == true;
        _settings.EnableSecondaryMonitorFlash = SecondaryFlashToggle.IsChecked == true;
        _settings.Sanitize();
        return true;
    }

    private bool ValidateAll()
    {
        var ok = true;
        ClearErrors();

        ok &= ValidateInt(MinWorkBox, ElasticBreathSettings.MinWorkSecondsMin, ElasticBreathSettings.MinWorkSecondsMax);
        ok &= ValidateInt(MaxWorkBox, ElasticBreathSettings.MaxWorkSecondsMin, ElasticBreathSettings.MaxWorkSecondsMax);
        ok &= ValidateInt(DefaultRestBox, ElasticBreathSettings.DefaultRestSecondsMin, ElasticBreathSettings.DefaultRestSecondsMax);
        ok &= ValidateInt(OvertimeRestBox, ElasticBreathSettings.RestOvertimeSecondsMin, ElasticBreathSettings.RestOvertimeSecondsMax);
        ok &= ValidateInt(MinEffectiveRestBox, ElasticBreathSettings.MinEffectiveRestSecondsMin, ElasticBreathSettings.MinEffectiveRestSecondsMax);
        ok &= ValidateInt(AwayThresholdBox, ElasticBreathSettings.AwayThresholdSecondsMin, ElasticBreathSettings.AwayThresholdSecondsMax);
        ok &= ValidateInt(AutoRestIdleBox, ElasticBreathSettings.AutoRestAfterIdleSecondsMin, ElasticBreathSettings.AutoRestAfterIdleSecondsMax);
        ok &= ValidateInt(IdleToWorkDetectBox, ElasticBreathSettings.IdleToWorkDetectSecondsMin, ElasticBreathSettings.IdleToWorkDetectSecondsMax);
        ok &= ValidateInt(RestToWorkDetectBox, ElasticBreathSettings.RestToWorkDetectSecondsMin, ElasticBreathSettings.RestToWorkDetectSecondsMax);
        ok &= ValidateInt(SmartDetectGapBox, ElasticBreathSettings.SmartDetectGapSecondsMin, ElasticBreathSettings.SmartDetectGapSecondsMax);
        ok &= ValidateDouble(CornerHoverSecondsBox, ElasticBreathSettings.CornerHoverSecondsMin, ElasticBreathSettings.CornerHoverSecondsMax);
        ok &= ValidateInt(GlowMaxPxBox, ElasticBreathSettings.GlowMaxThicknessPixelsMin, ElasticBreathSettings.GlowMaxThicknessPixelsMax);
        ok &= ValidateDouble(OverlayOpacityBox, ElasticBreathSettings.OverlayOpacityMin, ElasticBreathSettings.OverlayOpacityMax);

        if (ok)
        {
            var minWork = ReadInt(MinWorkBox);
            var maxWork = ReadInt(MaxWorkBox);
            var rest = ReadInt(DefaultRestBox);
            var restOvertime = ReadInt(OvertimeRestBox);
            var minRest = ReadInt(MinEffectiveRestBox);
            var awayThreshold = ReadInt(AwayThresholdBox);
            var autoRestIdle = ReadInt(AutoRestIdleBox);

            if (maxWork < minWork)
            {
                SetError(MaxWorkBox, _localization.T("settings.err.max_ge_min_work"));
                ok = false;
            }
            if (restOvertime < rest)
            {
                SetError(OvertimeRestBox, _localization.T("settings.err.overtime_ge_default_rest"));
                ok = false;
            }
            if (minRest > restOvertime)
            {
                SetError(MinEffectiveRestBox, _localization.T("settings.err.min_effective_le_overtime"));
                ok = false;
            }
            var minAway = Math.Max(minRest, autoRestIdle + 1);
            if (awayThreshold < minAway)
            {
                SetError(AwayThresholdBox, _localization.Tf("settings.err.away_ge_min", minAway));
                ok = false;
            }
        }

        if (!ValidateInt(ReTopmostIntervalBox,
            ElasticBreathSettings.ReTopmostIntervalSecondsMin, ElasticBreathSettings.ReTopmostIntervalSecondsMax))
        {
            ok = false;
        }

        ApplyButton.IsEnabled = ok;
        SaveButton.IsEnabled = ok;
        return ok;
    }

    private bool ValidateInt(Controls.TextBox box, int min, int max)
    {
        if (!ExpressionEvaluator.TryEvaluate(box.Text, out var value, out _))
        {
            SetError(box, _localization.T("settings.err.expr"));
            return false;
        }

        if (Math.Abs(value - Math.Round(value)) > 1e-9)
        {
            SetError(box, _localization.T("settings.err.integer"));
            return false;
        }

        if (value < min || value > max)
        {
            SetError(box, _localization.Tf("settings.err.range", min, max));
            return false;
        }

        return true;
    }

    private bool ValidateDouble(Controls.TextBox box, double min, double max)
    {
        if (!ExpressionEvaluator.TryEvaluate(box.Text, out var value, out _))
        {
            SetError(box, _localization.T("settings.err.expr"));
            return false;
        }

        if (value < min || value > max)
        {
            SetError(box, _localization.Tf("settings.err.range_float", min, max));
            return false;
        }

        return true;
    }

    private void SaveRawExpression(string key, string rawText)
    {
        var trimmed = rawText.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)
            || double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            _settings.RawExpressions.Remove(key);
        }
        else
        {
            _settings.RawExpressions[key] = trimmed;
        }
    }

    private static int ReadInt(Controls.TextBox box)
    {
        _ = ExpressionEvaluator.TryEvaluate(box.Text, out var value, out _);
        return (int)Math.Round(value);
    }

    private static double ReadDouble(Controls.TextBox box)
    {
        _ = ExpressionEvaluator.TryEvaluate(box.Text, out var value, out _);
        return value;
    }

    private void ClearErrors()
    {
        foreach (var entry in _errors.Values)
        {
            entry.Text = string.Empty;
            entry.Visibility = Visibility.Collapsed;
        }
    }

    private void SetError(Controls.TextBox box, string message)
    {
        if (_errors.TryGetValue(box, out var block))
        {
            block.Text = message;
            block.Visibility = Visibility.Visible;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _feedbackTimer.Stop();
        base.OnClosed(e);
    }

    private sealed record DisplayItem(string Value, string Label);
    private sealed record CloseBehaviorItem(CloseBehavior Value, string Label);
}
