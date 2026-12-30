using System.IO;

namespace SigxorCapture.Infrastructure;

/// <summary>应用数据目录：文档\FNSoftware\SigxorCapture（与 DevEnv / SigXor 同一提供商根目录）。</summary>
public static class AppPaths
{
    public const string VendorName = "FNSoftware";
    public const string ProductName = "SigxorCapture";
    public const string DisplayName = "燧岚截屏";
    public const string AssemblyFileName = ProductName + ".dll";

    private static readonly string DocumentsDirectory =
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public static string DataDirectory { get; } = Path.Combine(DocumentsDirectory, VendorName, ProductName);

    /// <summary>上一轮改名前的数据目录（原 SigXorCapture）：首次启动只读导入设置与 OCR 模型，不改动其中文件。</summary>
    public static string LegacySigXorCaptureDataDirectory { get; } =
        Path.Combine(DocumentsDirectory, VendorName, "SigXorCapture");

    /// <summary>更早改名前的数据目录（原 SigCapture）：只读导入设置与 OCR 模型，不改动其中文件。</summary>
    public static string LegacySigCaptureDataDirectory { get; } =
        Path.Combine(DocumentsDirectory, VendorName, "SigCapture");

    /// <summary>旧版 SigXor 数据目录（原 DevEnv 内置截屏模块）：只读导入设置与 OCR 模型，不改动其中文件。</summary>
    public static string LegacySigXorDataDirectory { get; } =
        Path.Combine(DocumentsDirectory, VendorName, "SigXor");

    /// <summary>旧版 SigXor 更早的 config.json 所在目录（Documents\See.Net）。</summary>
    public static string LegacySeeNetDataDirectory { get; } =
        Path.Combine(DocumentsDirectory, "See.Net");

    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public static string CrashLogPath => Path.Combine(DataDirectory, "crash.log");
    public static string LogDirectory => Path.Combine(DataDirectory, "Logs");
    public static string ModelsDirectory => Path.Combine(DataDirectory, "Models");
    public static string OcrModelsDirectory => Path.Combine(ModelsDirectory, "Ocr");
    public static string ScreenshotsDirectory => Path.Combine(DataDirectory, "Screenshots");

    private static readonly object Sync = new();
    private static bool _ensured;

    public static void EnsureCreated()
    {
        lock (Sync)
        {
            if (_ensured)
                return;
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(LogDirectory);
            Directory.CreateDirectory(ModelsDirectory);
            Directory.CreateDirectory(OcrModelsDirectory);
            Directory.CreateDirectory(ScreenshotsDirectory);
            _ensured = true;
        }
    }
}
