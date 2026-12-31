using System.Drawing;
using SigxorCapture.Core;
using SigxorCapture.Infrastructure;
using SigxorCapture.Services;
using SigxorCapture.Toolkit.Ocr;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Views;

/// <summary>
/// 设置窗（原生 WinForms）：常规 / 快捷键 / OCR 模型三个页签。
/// 关闭只隐藏到托盘，AllowClose 为 true 时才真正关闭（退出程序时由 App 设置）。
/// </summary>
public sealed class SettingsWindow : Forms.Form
{
    /// <summary>当前打开的设置窗（截图前临时隐藏用）。</summary>
    public static SettingsWindow? Current { get; private set; }

    private static readonly (string Value, string Label)[] CaptureModifiers =
        ShortcutDefinition.CaptureModifierOptions;

    private readonly SettingsService _settings;
    private readonly Action _onSaved;

    private readonly Forms.CheckBox _autoStart = new() { Text = "开机自启（写入 HKCU Run，启动时静默驻留托盘）", AutoSize = true };
    private readonly Forms.CheckBox _checkUpdates = new() { Text = "启动时检查更新", AutoSize = true };
    private readonly Forms.CheckBox _notifications = new() { Text = "显示气泡通知", AutoSize = true };

    private readonly Forms.CheckBox _captureEnabled = new() { Text = "启用区域截屏", AutoSize = true };
    private readonly Forms.ComboBox _modifier = new() { DropDownStyle = Forms.ComboBoxStyle.DropDownList, Width = 220 };
    private readonly Forms.CheckBox _bareBacktick = new() { Text = "无修饰反引号（兼容笔记本 Fn + `，与其它程序单键快捷键冲突时关闭）", AutoSize = true };
    private readonly Forms.Label _shortcutHint = new() { AutoSize = true };
    private readonly Forms.Label _bindingStatus = new() { AutoSize = true };

    private readonly Forms.Label _modelStatus = new() { AutoSize = true };
    private readonly Forms.ProgressBar _modelProgress = new() { Style = Forms.ProgressBarStyle.Marquee, Visible = false, Width = 360, Height = 16 };
    private readonly Forms.Label _modelMessage = new() { AutoSize = true, ForeColor = Color.FromArgb(0x60, 0x6A, 0x78) };
    private readonly Forms.Button _downloadModel = new() { Text = "下载模型", AutoSize = true };
    private readonly Forms.Button _deleteModel = new() { Text = "删除模型", AutoSize = true };
    private readonly Forms.Button _openModelFolder = new() { Text = "打开目录", AutoSize = true };
    private readonly Forms.Button _migrateModels = new() { Text = "迁移旧版模型", AutoSize = true };

    private readonly Forms.Button _checkUpdateButton = new() { Text = "检查更新", AutoSize = true };
    private readonly Forms.Button _saveButton = new() { Text = "保存", AutoSize = true };
    private readonly Forms.Button _closeButton = new() { Text = "关闭", AutoSize = true };
    private readonly Forms.Label _statusLabel = new() { AutoSize = true, ForeColor = Color.FromArgb(0x60, 0x6A, 0x78) };

    private bool _modelBusy;

    /// <summary>为 true 时允许关闭窗体（退出程序用）；否则关闭只是隐藏到托盘。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AllowClose { get; set; }

    public SettingsWindow(SettingsService settings, Action onSaved)
    {
        _settings = settings;
        _onSaved = onSaved;
        Current = this;

        AutoScaleMode = Forms.AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = $"{AppPaths.DisplayName} 设置";
        StartPosition = Forms.FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 470);
        MinimumSize = new Size(560, 420);
        Icon = AppIcon.LoadFormIcon();
        Font = new Font("Microsoft YaHei UI", 9F);

        BuildLayout();
        LoadFromSettings();
        RefreshModelStatus();
    }

    private void BuildLayout()
    {
        var tabs = new Forms.TabControl { Dock = Forms.DockStyle.Fill };

        // ---- 常规 ----
        var general = new Forms.TableLayoutPanel
        {
            Dock = Forms.DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Forms.Padding(18, 16, 18, 16),
            AutoScroll = true,
        };
        general.Controls.Add(_autoStart);
        general.Controls.Add(_checkUpdates);
        general.Controls.Add(_notifications);
        tabs.TabPages.Add(new Forms.TabPage("常规") { Controls = { general } });

        // ---- 快捷键 ----
        var hotkeys = new Forms.TableLayoutPanel
        {
            Dock = Forms.DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Forms.Padding(18, 16, 18, 16),
            AutoScroll = true,
        };
        hotkeys.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        hotkeys.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        foreach ((string value, string label) in CaptureModifiers)
            _modifier.Items.Add(label);
        _captureEnabled.CheckedChanged += (_, _) => UpdateShortcutHint();
        _modifier.SelectedIndexChanged += (_, _) => UpdateShortcutHint();
        _bareBacktick.CheckedChanged += (_, _) => UpdateShortcutHint();

        AddRow(hotkeys, 0, _captureEnabled);
        AddRow(hotkeys, 1, new Forms.Label { Text = "截屏修饰键：", AutoSize = true, Anchor = Forms.AnchorStyles.Left }, _modifier);
        AddRow(hotkeys, 2, _bareBacktick);
        AddRow(hotkeys, 3, new Forms.Label { Text = "当前组合：", AutoSize = true }, _shortcutHint);
        AddRow(hotkeys, 4, new Forms.Label { Text = "绑定状态：", AutoSize = true }, _bindingStatus);
        tabs.TabPages.Add(new Forms.TabPage("快捷键") { Controls = { hotkeys } });

        // ---- OCR 模型 ----
        var ocr = new Forms.TableLayoutPanel
        {
            Dock = Forms.DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Forms.Padding(18, 16, 18, 16),
            AutoScroll = true,
        };
        ocr.Controls.Add(new Forms.Label { Text = "OCR 模型（用于截图后的文字识别）", AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        ocr.Controls.Add(_modelStatus);
        ocr.Controls.Add(_modelMessage);
        ocr.Controls.Add(_modelProgress);
        var modelButtons = new Forms.FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Forms.Padding(0, 8, 0, 0) };
        modelButtons.Controls.AddRange([_downloadModel, _deleteModel, _openModelFolder, _migrateModels]);
        ocr.Controls.Add(modelButtons);

        _downloadModel.Click += (_, _) => StartModelTask("正在准备 OCR 模型…", async status =>
        {
            bool ok = await OcrModelManager.EnsureReadyAsync(status);
            return ok ? "OCR 模型已就绪" : "OCR 模型下载失败";
        });
        _deleteModel.Click += (_, _) => DeleteModel();
        _openModelFolder.Click += (_, _) => OpenModelFolder();
        _migrateModels.Click += (_, _) => StartModelTask("正在迁移旧版模型…", async status =>
        {
            bool ok = await OcrModelManager.MigrateFromLegacyAsync(status);
            return ok ? "OCR 模型迁移完成" : "未找到可迁移的旧版 OCR 模型";
        });
        tabs.TabPages.Add(new Forms.TabPage("OCR 模型") { Controls = { ocr } });

        // ---- 底部按钮 ----
        var footer = new Forms.Panel { Dock = Forms.DockStyle.Bottom, Height = 48, Padding = new Forms.Padding(12, 8, 12, 8) };
        var version = new Forms.Label
        {
            Text = $"v{VersionInfo.Display}",
            AutoSize = true,
            ForeColor = Color.FromArgb(0x60, 0x6A, 0x78),
            Location = new Point(12, 16),
        };
        _statusLabel.Location = new Point(80, 16);

        _checkUpdateButton.Anchor = Forms.AnchorStyles.Top | Forms.AnchorStyles.Right;
        _checkUpdateButton.Location = new Point(footer.Width - 280, 8);
        _checkUpdateButton.Click += async (_, _) => await CheckForUpdatesAsync();
        _saveButton.Anchor = Forms.AnchorStyles.Top | Forms.AnchorStyles.Right;
        _saveButton.Location = new Point(footer.Width - 190, 8);
        _saveButton.Click += (_, _) => SaveSettings();
        _closeButton.Anchor = Forms.AnchorStyles.Top | Forms.AnchorStyles.Right;
        _closeButton.Location = new Point(footer.Width - 100, 8);
        _closeButton.Click += (_, _) => Close();

        footer.Controls.AddRange([version, _statusLabel, _checkUpdateButton, _saveButton, _closeButton]);

        Controls.Add(tabs);
        Controls.Add(footer);
    }

    private static void AddRow(Forms.TableLayoutPanel panel, int row, params Forms.Control[] controls)
    {
        for (int column = 0; column < controls.Length; column++)
            panel.Controls.Add(controls[column], column, row);
    }

    private void LoadFromSettings()
    {
        AppSettings s = _settings.Current;
        _autoStart.Checked = s.AutoStartEnabled;
        _checkUpdates.Checked = s.CheckUpdatesOnStartup;
        _notifications.Checked = s.Ui.ShowNotifications;

        _captureEnabled.Checked = s.Capture.Enabled;
        string modifier = ShortcutDefinition.NormalizeCaptureModifier(s.Capture.Modifier);
        int index = Array.FindIndex(CaptureModifiers, item => item.Value == modifier);
        _modifier.SelectedIndex = index >= 0 ? index : 0;
        _bareBacktick.Checked = s.Capture.AllowBareBacktick;
        UpdateShortcutHint();
    }

    /// <summary>按最新设置刷新快捷键页（冲突处理里改选了组合或强制占用后调用）。</summary>
    public void RefreshShortcutFromSettings()
    {
        AppSettings s = _settings.Current;
        _captureEnabled.Checked = s.Capture.Enabled;
        string modifier = ShortcutDefinition.NormalizeCaptureModifier(s.Capture.Modifier);
        int index = Array.FindIndex(CaptureModifiers, item => item.Value == modifier);
        _modifier.SelectedIndex = index >= 0 ? index : 0;
        _bareBacktick.Checked = s.Capture.AllowBareBacktick;
        UpdateShortcutHint();
    }

    /// <summary>更新快捷键绑定状态文案（由 App 在绑定 / 冲突处理后调用）。</summary>
    public void SetBindingStatus(string text) => _bindingStatus.Text = text;

    private void UpdateShortcutHint()
    {
        string value = _modifier.SelectedIndex >= 0 ? CaptureModifiers[_modifier.SelectedIndex].Value : ShortcutDefinition.CaptureAlt;
        _shortcutHint.Text = ShortcutDefinition.FormatCaptureModifier(value, _bareBacktick.Checked);
        bool enabled = _captureEnabled.Checked;
        _modifier.Enabled = enabled && !_bareBacktick.Checked;
        _bareBacktick.Enabled = enabled;
    }

    private void SaveSettings()
    {
        AppSettings s = _settings.Current;
        s.AutoStartEnabled = _autoStart.Checked;
        s.CheckUpdatesOnStartup = _checkUpdates.Checked;
        s.Ui.ShowNotifications = _notifications.Checked;

        s.Capture.Enabled = _captureEnabled.Checked;
        s.Capture.Modifier = _modifier.SelectedIndex >= 0
            ? CaptureModifiers[_modifier.SelectedIndex].Value
            : ShortcutDefinition.CaptureAlt;
        s.Capture.AllowBareBacktick = _bareBacktick.Checked;

        _onSaved();
        _statusLabel.Text = $"已保存（{DateTime.Now:HH:mm:ss}）";
    }

    private async Task CheckForUpdatesAsync()
    {
        _checkUpdateButton.Enabled = false;
        _statusLabel.Text = "正在检查更新…";
        try
        {
            if (App.Current is not null)
                await App.Current.CheckForUpdatesAsync();
        }
        finally
        {
            if (!IsDisposed)
            {
                _checkUpdateButton.Enabled = true;
                _statusLabel.Text = "";
            }
        }
    }

    private void RefreshModelStatus()
    {
        bool ready = OcrModelManager.IsReady;
        bool legacy = OcrModelManager.IsUsingLegacy;
        long size = OcrModelManager.GetSizeOnDisk();
        string sizeText = size > 0 ? OcrModelManager.FormatSize(size) : "0 B";
        _modelStatus.Text = $"状态：{OcrModelManager.StatusText} · {sizeText}" + (legacy ? "（复用旧版目录）" : "");

        _downloadModel.Enabled = !_modelBusy && !ready;
        _deleteModel.Enabled = !_modelBusy && ready && !legacy;
        _openModelFolder.Enabled = !_modelBusy;
        _migrateModels.Enabled = !_modelBusy && legacy;
    }

    private async void StartModelTask(string initialMessage, Func<Action<string>, Task<string>> work)
    {
        if (_modelBusy) return;
        _modelBusy = true;
        _modelMessage.Text = initialMessage;
        _modelProgress.Visible = true;
        RefreshModelStatus();

        try
        {
            var progress = new Progress<string>(message => _modelMessage.Text = message);
            string result = await work(message => ((IProgress<string>)progress).Report(message));
            _modelMessage.Text = result;
        }
        catch (Exception ex)
        {
            _modelMessage.Text = $"操作失败：{ex.Message}";
        }
        finally
        {
            _modelBusy = false;
            if (!IsDisposed)
            {
                _modelProgress.Visible = false;
                RefreshModelStatus();
            }
        }
    }

    private void DeleteModel()
    {
        if (_modelBusy) return;
        Forms.DialogResult confirm = Forms.MessageBox.Show(
            this,
            "删除已下载的 OCR 模型？下次使用需要重新下载。",
            AppPaths.DisplayName,
            Forms.MessageBoxButtons.OKCancel,
            Forms.MessageBoxIcon.Warning);
        if (confirm != Forms.DialogResult.OK)
            return;

        if (OcrModelManager.Delete(out string? error))
            _modelMessage.Text = "OCR 模型已删除";
        else
            _modelMessage.Text = error ?? "删除模型失败";
        RefreshModelStatus();
    }

    private void OpenModelFolder()
    {
        try
        {
            OcrModelManager.OpenFolder();
        }
        catch (Exception ex)
        {
            _modelMessage.Text = $"打开目录失败：{ex.Message}";
        }
    }

    protected override void OnFormClosing(Forms.FormClosingEventArgs e)
    {
        if (!AllowClose && e.CloseReason == Forms.CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(Forms.FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (ReferenceEquals(Current, this))
            Current = null;
    }
}
