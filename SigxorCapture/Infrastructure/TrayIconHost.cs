using Forms = System.Windows.Forms;

namespace SigxorCapture.Infrastructure;

/// <summary>
/// 托盘图标（WinForms NotifyIcon）：常驻托盘，右键菜单提供区域截图 / 设置 / 检查更新 / 退出，
/// 单击托盘图标打开设置窗。
/// </summary>
internal sealed class TrayIconHost : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu = new();

    public event Action? SettingsRequested;
    public event Action? ScreenshotRequested;
    public event Action? CheckUpdateRequested;
    public event Action? ExitRequested;

    public TrayIconHost(string text, System.Drawing.Icon? icon)
    {
        _notifyIcon = new Forms.NotifyIcon
        {
            Text = text,
            Icon = icon ?? System.Drawing.SystemIcons.Application,
            Visible = true,
        };

        _menu.Items.Add("区域截图", null, (_, _) => Raise(ScreenshotRequested));
        _menu.Items.Add("设置…", null, (_, _) => Raise(SettingsRequested));
        _menu.Items.Add("检查更新…", null, (_, _) => Raise(CheckUpdateRequested));
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => Raise(ExitRequested));
        _notifyIcon.ContextMenuStrip = _menu;

        _notifyIcon.MouseClick += OnMouseClick;
    }

    private void OnMouseClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button != Forms.MouseButtons.Left)
            return;
        Raise(SettingsRequested);
    }

    public void ShowBalloon(string title, string message, Forms.ToolTipIcon icon = Forms.ToolTipIcon.Info)
    {
        if (!_notifyIcon.Visible)
            return;
        try
        {
            _notifyIcon.ShowBalloonTip(3000, title, message, icon);
        }
        catch
        {
            // 图标已被释放时忽略
        }
    }

    private static void Raise(Action? handler)
    {
        try { handler?.Invoke(); }
        catch
        {
            // 托盘事件不能把异常抛回 WinForms 消息循环
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }
}
