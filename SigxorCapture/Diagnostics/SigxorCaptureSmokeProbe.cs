using System;
using System.IO;

namespace SigxorCapture.Diagnostics;

/// <summary>
/// 窗口冒烟探针：逐一实例化截屏模块的原生窗口与设置窗，捕获加载期异常。
/// 用法：SigxorCapture.exe --capture-check [报告路径]
/// </summary>
public static class SigxorCaptureSmokeProbe
{
    public const string Argument = "--capture-check";

    public static int Run(string[] args)
    {
        var report = new System.Text.StringBuilder();
        int failures = 0;

        void Probe(string name, Action action)
        {
            try
            {
                action();
                report.AppendLine($"OK    {name}");
            }
            catch (Exception ex)
            {
                failures++;
                report.AppendLine($"FAIL  {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        var screens = new Services.ScreenService();
        var settings = new Services.SettingsService();

        Probe("Views.SettingsWindow", () => new Views.SettingsWindow(settings, () => { }));
        Probe("Views.UpdateProgressDialog", () => new Views.UpdateProgressDialog("0.0.0"));

        Probe("Toolkit.Capture.RegionSelectorWindow", () =>
            new Toolkit.Capture.RegionSelectorWindow(null!, default, 1.0));
        Probe("Toolkit.Capture.ScreenshotPreviewWindow", () => new Toolkit.Capture.ScreenshotPreviewWindow());
        Probe("Toolkit.Capture.ScreenshotToolbarWindow", () => new Toolkit.Capture.ScreenshotToolbarWindow(screens));
        Probe("Toolkit.Capture.LongCaptureOverlayWindow", () => new Toolkit.Capture.LongCaptureOverlayWindow(screens));
        Probe("Toolkit.Ocr.OcrResultWindow", () => new Toolkit.Ocr.OcrResultWindow(screens));

        string text = report.ToString();
        ProbeOutput.Line(text);
        ProbeOutput.Line($"失败 {failures} 项 / 共 {failures + CountOk(text)} 项");

        if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
        {
            try { File.WriteAllText(args[0], ProbeOutput.Flush()); } catch { }
        }

        return failures == 0 ? 0 : 1;
    }

    private static int CountOk(string text) =>
        text.Split('\n').Count(l => l.StartsWith("OK ", StringComparison.Ordinal));
}
