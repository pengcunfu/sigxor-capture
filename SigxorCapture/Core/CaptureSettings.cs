namespace SigxorCapture;

/// <summary>区域截屏设置（快捷键与开关）。</summary>
public sealed class CaptureSettings
{
    public bool Enabled { get; set; } = true;
    public string Modifier { get; set; } = "alt";
    public bool AllowBareBacktick { get; set; }

    /// <summary>
    /// 用户选择「强制占用」的快捷键标识（见 <c>HotkeyBindingService.ShortcutKey</c>）。
    /// 下次启动若仍是同一组合冲突则静默强制占用，不再重复弹窗；换快捷键或冲突消失后清空。
    /// </summary>
    public string? ForcedShortcut { get; set; }
}

/// <summary>界面与托盘提示设置。</summary>
public sealed class UiSettings
{
    public bool ShowNotifications { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool SilentStart { get; set; } = true;
}
