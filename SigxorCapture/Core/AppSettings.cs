namespace SigxorCapture;

/// <summary>应用设置（持久化到 文档\FNSoftware\SigxorCapture\settings.json）。</summary>
public sealed class AppSettings
{
    public bool AutoStartEnabled { get; set; } = true;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool TrayHintShown { get; set; }

    public CaptureSettings Capture { get; set; } = new();
    public UiSettings Ui { get; set; } = new();

    /// <summary>是否已从旧版 DevEnv / SigXor 数据目录导入过设置。</summary>
    public bool LegacyMigrated { get; set; }
}
