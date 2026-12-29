using System.IO;
using System.Text.Json;
using SigCapture.Core;
using SigCapture.Infrastructure;

namespace SigCapture.Services;

/// <summary>
/// 首次启动导入旧版设置：
/// 1) DevEnv 内置截屏模块（文档\FNSoftware\SigXor\settings.json）；
/// 2) 更早的独立 SigXor 配置（文档\See.Net\config.json 或 文档\FNSoftware\SigXor\config.json）。
/// 只读源文件，不删除也不改动旧数据。
/// </summary>
public static class SettingsMigrator
{
    public static bool TryMigrate(AppSettings settings)
    {
        if (settings.LegacyMigrated) return false;

        bool migrated = TryReadDevEnvSettings(settings) || TryReadLegacyConfig(settings);
        if (!migrated) return false;

        settings.LegacyMigrated = true;
        return true;
    }

    /// <summary>读取 DevEnv 内置 SigXor 模块的 settings.json。</summary>
    private static bool TryReadDevEnvSettings(AppSettings settings)
    {
        string path = Path.Combine(AppPaths.LegacySigXorDataDirectory, "settings.json");
        if (!File.Exists(path)) return false;

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            if (root.TryGetProperty("autoStartEnabled", out JsonElement autoStart) && autoStart.ValueKind is JsonValueKind.True or JsonValueKind.False)
                settings.AutoStartEnabled = autoStart.GetBoolean();
            if (root.TryGetProperty("checkUpdatesOnStartup", out JsonElement checkUpdates) && checkUpdates.ValueKind is JsonValueKind.True or JsonValueKind.False)
                settings.CheckUpdatesOnStartup = checkUpdates.GetBoolean();

            if (root.TryGetProperty("capture", out JsonElement capture) && capture.ValueKind == JsonValueKind.Object)
            {
                settings.Capture.Enabled = ReadBool(capture, "enabled") ?? settings.Capture.Enabled;
                settings.Capture.Modifier = ShortcutDefinition.NormalizeCaptureModifier(
                    ReadString(capture, "modifier") ?? settings.Capture.Modifier);
                settings.Capture.AllowBareBacktick = ReadBool(capture, "allowBareBacktick") ?? settings.Capture.AllowBareBacktick;
            }

            if (root.TryGetProperty("ui", out JsonElement ui) && ui.ValueKind == JsonValueKind.Object)
            {
                settings.Ui.ShowNotifications = ReadBool(ui, "showNotifications") ?? settings.Ui.ShowNotifications;
                settings.Ui.MinimizeToTray = ReadBool(ui, "minimizeToTray") ?? settings.Ui.MinimizeToTray;
                settings.Ui.SilentStart = ReadBool(ui, "silentStart") ?? settings.Ui.SilentStart;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>读取更早的独立 SigXor config.json。</summary>
    private static bool TryReadLegacyConfig(AppSettings settings)
    {
        foreach (string path in new[]
                 {
                     Path.Combine(AppPaths.LegacySeeNetDataDirectory, "config.json"),
                     Path.Combine(AppPaths.LegacySigXorDataDirectory, "config.json"),
                 })
        {
            if (!File.Exists(path)) continue;
            try
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;

                settings.Capture.Enabled = ReadBool(root, "enableScreenshotShortcut") ?? settings.Capture.Enabled;
                settings.Capture.Modifier = ShortcutDefinition.NormalizeCaptureModifier(
                    ReadString(root, "screenshotShortcut") ?? settings.Capture.Modifier);
                settings.Ui.ShowNotifications = ReadBool(root, "showNotifications") ?? settings.Ui.ShowNotifications;
                settings.Ui.MinimizeToTray = ReadBool(root, "minimizeToTray") ?? settings.Ui.MinimizeToTray;
                settings.Ui.SilentStart = ReadBool(root, "silentStart") ?? settings.Ui.SilentStart;
                settings.AutoStartEnabled = ReadBool(root, "autoStartWithWindows") ?? settings.AutoStartEnabled;
                settings.CheckUpdatesOnStartup = ReadBool(root, "autoCheckUpdate") ?? settings.CheckUpdatesOnStartup;
                return true;
            }
            catch
            {
                // 配置损坏时尝试下一个路径
            }
        }
        return false;
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? ReadBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            }
            : null;
}
