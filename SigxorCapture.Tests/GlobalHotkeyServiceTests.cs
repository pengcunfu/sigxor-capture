using SigxorCapture.Services;

namespace SigxorCapture.Tests;

/// <summary>全局热键服务的纯逻辑：重挂钩子的 1 秒防抖判定。</summary>
public sealed class GlobalHotkeyServiceTests
{
    [Theory]
    [InlineData(1000, 0, false)]
    [InlineData(1001, 0, false)]
    [InlineData(999, 0, true)]
    [InlineData(500, 0, true)]
    [InlineData(0, 0, true)]
    [InlineData(1000, 2000, true)]
    public void ShouldDeferReinstallOnlySkipsWithinOneSecondOfLastKey(long nowTick, long lastEventTick, bool expected)
    {
        Assert.Equal(expected, GlobalHotkeyService.ShouldDeferReinstall(nowTick, lastEventTick));
    }
}
