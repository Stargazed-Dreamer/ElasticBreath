using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ElasticBreath.App.UI;

/// <summary>
/// 系统托盘图标控制器：
/// 隔离 WinForms NotifyIcon 依赖，妥善管理自加载图标与右键菜单句柄生命周期，避免切换语言或退出时句柄泄漏。
/// </summary>
internal sealed class TrayIconController : IDisposable
{
    private Forms.NotifyIcon? _trayIcon;
    private Drawing.Icon? _ownedIcon;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? ExitRequested;

    public void Initialize(string tipText, string openText, string exitText)
    {
        if (_disposed || _trayIcon is not null)
        {
            return;
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Resource", "icon.ico");
        Drawing.Icon icon;
        if (File.Exists(iconPath))
        {
            _ownedIcon = new Drawing.Icon(iconPath);
            icon = _ownedIcon;
        }
        else
        {
            icon = Drawing.SystemIcons.Application;
        }

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = icon,
            Visible = true
        };

        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };

        UpdateLocalization(tipText, openText, exitText);
    }

    public void UpdateLocalization(string tipText, string openText, string exitText)
    {
        if (_disposed || _trayIcon is null)
        {
            return;
        }

        var oldMenu = _trayIcon.ContextMenuStrip;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(openText, null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(exitText, null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _trayIcon.Text = tipText.Length > 63 ? tipText[..63] : tipText;
        _trayIcon.ContextMenuStrip = menu;
        oldMenu?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_trayIcon is not null)
        {
            var menu = _trayIcon.ContextMenuStrip;
            _trayIcon.ContextMenuStrip = null;
            try
            {
                _trayIcon.Visible = false;
            }
            finally
            {
                menu?.Dispose();
                _trayIcon.Dispose();
                _trayIcon = null;
            }
        }

        _ownedIcon?.Dispose();
        _ownedIcon = null;
    }
}
