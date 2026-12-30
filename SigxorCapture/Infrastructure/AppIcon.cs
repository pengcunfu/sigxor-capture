using System.Drawing;
using System.IO;

namespace SigxorCapture.Infrastructure;

/// <summary>读取内嵌应用图标（窗体 / 托盘），失败时回退到 exe 关联图标。</summary>
public static class AppIcon
{
    private const string ResourceName = "SigxorCapture.Resources.icon.ico";

    public static Icon? LoadFormIcon()
    {
        try
        {
            using Stream? stream = OpenResource();
            if (stream is not null)
                return new Icon(stream);
        }
        catch
        {
            // 读取资源失败时回退到 exe 图标
        }
        return ExtractAssociatedIcon();
    }

    private static Stream? OpenResource()
        => typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName);

    private static Icon? ExtractAssociatedIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                return Icon.ExtractAssociatedIcon(exe);
        }
        catch
        {
            // 回退到系统默认图标
        }
        return null;
    }
}
