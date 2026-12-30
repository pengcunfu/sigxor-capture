namespace SigxorCapture;

/// <summary>区域截屏设置（快捷键与开关）。</summary>
public sealed class CaptureSettings
{
    public bool Enabled { get; set; } = true;
    public string Modifier { get; set; } = "alt";
    public bool AllowBareBacktick { get; set; }
}

/// <summary>界面与托盘提示设置。</summary>
public sealed class UiSettings
{
    public bool ShowNotifications { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool SilentStart { get; set; } = true;
}
