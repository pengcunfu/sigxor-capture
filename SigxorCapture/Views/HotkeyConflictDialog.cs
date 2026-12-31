using System.Drawing;
using SigxorCapture.Core;
using SigxorCapture.Infrastructure;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Views;

/// <summary>冲突处理对话框的结果：强制占用，或切换到所选的新快捷键。</summary>
public sealed record HotkeyConflictChoice(bool ForceTakeOver, string Modifier, bool AllowBareBacktick)
{
    public static HotkeyConflictChoice Force { get; } =
        new(true, ShortcutDefinition.CaptureAlt, false);

    public static HotkeyConflictChoice Alternative(string modifier, bool allowBareBacktick) =>
        new(false, modifier, allowBareBacktick);
}

/// <summary>
/// 截屏快捷键被其它程序占用时的处理对话框（原生 WinForms）：
/// 要么「强制占用」（本程序运行期间屏蔽其它程序的该快捷键），要么改选另一个可用组合。
/// 关闭对话框不会取消绑定，按「强制占用」处理。
/// </summary>
public sealed class HotkeyConflictDialog : Forms.Form
{
    private readonly (string? Modifier, bool AllowBareBacktick, string Label)[] _options;
    private readonly Func<string?, bool, bool> _isAvailable;

    private readonly Forms.ComboBox _shortcut = new() { DropDownStyle = Forms.ComboBoxStyle.DropDownList, Width = 240 };
    private readonly Forms.Label _availability = new() { AutoSize = true, ForeColor = Color.FromArgb(0x60, 0x6A, 0x78) };
    private readonly Forms.Button _useSelected = new() { Text = "使用所选快捷键", AutoSize = true };
    private readonly Forms.Button _force = new() { Text = "强制占用", AutoSize = true };

    public HotkeyConflictChoice Choice { get; private set; } = HotkeyConflictChoice.Force;

    public HotkeyConflictDialog(
        string conflictedDisplay,
        int errorCode,
        string? initialModifier,
        bool initialAllowBareBacktick,
        Func<string?, bool, bool> isAvailable)
    {
        _isAvailable = isAvailable;
        _options = BuildOptions();

        AutoScaleMode = Forms.AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = $"{AppPaths.DisplayName} 快捷键冲突";
        Font = new Font("Microsoft YaHei UI", 9F);
        Icon = AppIcon.LoadFormIcon();
        FormBorderStyle = Forms.FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ControlBox = false;
        ShowInTaskbar = false;
        StartPosition = Forms.FormStartPosition.CenterParent;
        ClientSize = new Size(500, 250);

        var intro = new Forms.Label
        {
            AutoSize = true,
            Location = new Point(18, 16),
            Text = errorCode == Services.HotkeyBindingService.ErrorHotkeyAlreadyRegistered
                ? $"截屏快捷键 {conflictedDisplay} 已被其他程序占用，无法注册。"
                : $"截屏快捷键 {conflictedDisplay} 无法注册（错误码 {errorCode}）。",
        };
        var chooseLabel = new Forms.Label
        {
            AutoSize = true,
            Location = new Point(18, 48),
            Text = "处理方式：",
        };
        var shortcutLabel = new Forms.Label
        {
            AutoSize = true,
            Location = new Point(18, 86),
            Text = "改用快捷键：",
        };
        _shortcut.Location = new Point(120, 82);
        _availability.Location = new Point(120, 116);
        var hint = new Forms.Label
        {
            AutoSize = true,
            MaximumSize = new Size(464, 0),
            Location = new Point(18, 144),
            ForeColor = Color.FromArgb(0x60, 0x6A, 0x78),
            Text = "「强制占用」会在本程序运行期间屏蔽冲突程序的该快捷键，下次启动不再询问；" +
                   "也可以改选一个空闲的组合。",
        };

        foreach (var option in _options)
            _shortcut.Items.Add(option.Label);
        _shortcut.SelectedIndexChanged += (_, _) => UpdateAvailability();
        Load += (_, _) => UpdateAvailability();

        _force.Location = new Point(ClientSize.Width - 130, ClientSize.Height - 44);
        _force.Click += (_, _) => Accept(HotkeyConflictChoice.Force);
        _useSelected.Location = new Point(ClientSize.Width - 290, ClientSize.Height - 44);
        _useSelected.Click += (_, _) => Accept(SelectedChoice());
        AcceptButton = _force;

        Controls.AddRange([intro, chooseLabel, shortcutLabel, _shortcut, _availability, hint, _useSelected, _force]);

        int initialIndex = Array.FindIndex(
            _options,
            o => o.AllowBareBacktick == initialAllowBareBacktick
                 && (initialAllowBareBacktick
                     || ShortcutDefinition.NormalizeCaptureModifier(o.Modifier)
                        == ShortcutDefinition.NormalizeCaptureModifier(initialModifier)));
        _shortcut.SelectedIndex = initialIndex >= 0 ? initialIndex : 0;
    }

    private static (string? Modifier, bool AllowBareBacktick, string Label)[] BuildOptions()
    {
        var options = new (string? Modifier, bool AllowBareBacktick, string Label)[
            ShortcutDefinition.CaptureModifierOptions.Length + 1];
        for (int i = 0; i < ShortcutDefinition.CaptureModifierOptions.Length; i++)
        {
            var (value, label) = ShortcutDefinition.CaptureModifierOptions[i];
            options[i] = (value, false, label);
        }
        options[^1] = (null, true, "`（无修饰）");
        return options;
    }

    private HotkeyConflictChoice SelectedChoice()
    {
        if (_shortcut.SelectedIndex < 0) return HotkeyConflictChoice.Force;
        var option = _options[_shortcut.SelectedIndex];
        return HotkeyConflictChoice.Alternative(
            option.Modifier ?? ShortcutDefinition.CaptureAlt, option.AllowBareBacktick);
    }

    private void UpdateAvailability()
    {
        if (_shortcut.SelectedIndex < 0)
        {
            _availability.Text = "";
            _useSelected.Enabled = false;
            return;
        }

        var option = _options[_shortcut.SelectedIndex];
        bool available = _isAvailable(option.Modifier, option.AllowBareBacktick);
        _useSelected.Enabled = available;
        _availability.Text = available ? $"{option.Label} 当前可用" : $"{option.Label} 已被其他程序占用，请另选";
    }

    private void Accept(HotkeyConflictChoice choice)
    {
        Choice = choice;
        DialogResult = Forms.DialogResult.OK;
        Close();
    }

    protected override void OnFormClosing(Forms.FormClosingEventArgs e)
    {
        // 对话框不可取消：Alt+F4 等关闭路径一律按「强制占用」处理，保证快捷键最终能绑定。
        if (DialogResult != Forms.DialogResult.OK)
            Choice = HotkeyConflictChoice.Force;
        base.OnFormClosing(e);
    }
}
