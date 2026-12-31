using SigxorCapture.Services;

namespace SigxorCapture.Tests;

/// <summary>快捷键绑定服务的纯逻辑：修饰键换算、快捷键标识、强制占用记忆与状态文案。</summary>
public sealed class HotkeyBindingServiceTests
{
    [Theory]
    [InlineData("alt", false, 0x0001u | 0x4000u)]
    [InlineData("ctrl", false, 0x0002u | 0x4000u)]
    [InlineData("ctrl+shift", false, 0x0002u | 0x0004u | 0x4000u)]
    [InlineData("win", false, 0x0008u | 0x4000u)]
    [InlineData("unknown", false, 0x0001u | 0x4000u)]
    [InlineData("ctrl", true, 0x4000u)]
    [InlineData("alt", true, 0x4000u)]
    public void BuildModifiersMapsCaptureModifierToWin32Flags(string modifier, bool allowBare, uint expected)
    {
        Assert.Equal(expected, HotkeyBindingService.BuildModifiers(modifier, allowBare));
    }

    [Theory]
    [InlineData("alt", false, "alt")]
    [InlineData("Ctrl", false, "ctrl")]
    [InlineData("control+shift", false, "ctrl+shift")]
    [InlineData("windows", false, "win")]
    [InlineData("ctrl", true, "bare")]
    public void ShortcutKeyNormalizesModifierAndBareBacktick(string modifier, bool allowBare, string expected)
    {
        Assert.Equal(expected, HotkeyBindingService.ShortcutKey(modifier, allowBare));
    }

    [Theory]
    [InlineData("alt", "alt", true)]
    [InlineData("ctrl+shift", "ctrl+shift", true)]
    [InlineData("alt", "ctrl", false)]
    [InlineData(null, "alt", false)]
    [InlineData("", "alt", false)]
    public void ShouldSilentlyForceOnlyWhenSameShortcutWasForcedBefore(string? forcedShortcut, string key, bool expected)
    {
        Assert.Equal(expected, HotkeyBindingService.ShouldSilentlyForce(forcedShortcut, key));
    }

    [Theory]
    [InlineData(false, false, false, "Alt + `", "状态：未启用")]
    [InlineData(true, true, false, "Alt + `", "状态：已绑定（Alt + `）")]
    [InlineData(true, false, true, "Ctrl + `", "状态：已强制占用（Ctrl + `，运行期间屏蔽冲突程序）")]
    [InlineData(true, false, false, "Alt + `", "状态：尚未绑定")]
    public void DescribeBindingStatusExplainsCurrentState(
        bool enabled, bool registered, bool forced, string display, string expected)
    {
        Assert.Equal(expected, HotkeyBindingService.DescribeBindingStatus(enabled, registered, forced, display));
    }
}
