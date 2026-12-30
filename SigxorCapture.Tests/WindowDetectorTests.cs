using SigxorCapture.Core;
using SigxorCapture.Toolkit.Capture;

namespace SigxorCapture.Tests;

/// <summary>窗口 / 控件检测的纯逻辑：矩形裁剪与桌面根窗口判定。</summary>
public sealed class WindowDetectorTests
{
    [Fact]
    public void ClampToBoundsClipsNativeRectToVirtualDesktop()
    {
        var bounds = new PixelRect(-1920, 0, 3840, 1080);

        PixelRect rect = WindowDetector.ClampToBounds(-2000, -20, 100, 1100, bounds);

        Assert.Equal(new PixelRect(-1920, 0, 2020, 1080), rect);
    }

    [Fact]
    public void ClampToBoundsReturnsEmptyWhenOutsideBounds()
    {
        var bounds = new PixelRect(0, 0, 1920, 1080);

        Assert.Equal(default, WindowDetector.ClampToBounds(2000, 10, 2200, 200, bounds));
        Assert.Equal(default, WindowDetector.ClampToBounds(10, 1200, 200, 1400, bounds));
    }

    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("Shell_TrayWnd", false)]
    [InlineData("Notepad", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsDesktopRootClassOnlyMatchesDesktopHosts(string? className, bool expected)
    {
        Assert.Equal(expected, WindowDetector.IsDesktopRootClass(className));
    }
}
