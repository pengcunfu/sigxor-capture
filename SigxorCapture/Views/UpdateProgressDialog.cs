using System.Drawing;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Views;

/// <summary>更新下载进度对话框（原生 WinForms）：下载期间不允许用户关闭，完成后由调用方关闭。</summary>
public sealed class UpdateProgressDialog : Forms.Form
{
    private readonly string _version;
    private readonly Forms.Label _title = new();
    private readonly Forms.ProgressBar _bar = new();
    private readonly Forms.Label _percentLabel = new();
    private bool _canClose;
    private int _percent;

    public UpdateProgressDialog(string version)
    {
        _version = version;
        Text = "正在更新";
        ClientSize = new Size(380, 140);
        FormBorderStyle = Forms.FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = Forms.FormStartPosition.CenterParent;
        BackColor = Color.White;
        Icon = Infrastructure.AppIcon.LoadFormIcon();

        _title.Text = $"正在下载 v{version}…";
        _title.AutoSize = true;
        _title.Location = new Point(20, 20);

        _bar.Minimum = 0;
        _bar.Maximum = 100;
        _bar.Location = new Point(20, 56);
        _bar.Size = new Size(340, 18);
        _bar.Style = Forms.ProgressBarStyle.Continuous;

        _percentLabel.Text = "0%";
        _percentLabel.AutoSize = true;
        _percentLabel.Location = new Point(20, 86);

        Controls.Add(_title);
        Controls.Add(_bar);
        Controls.Add(_percentLabel);
    }

    public void Report(int percent)
    {
        _percent = Math.Clamp(percent, 0, 100);
        if (IsDisposed) return;
        _bar.Value = _percent;
        _percentLabel.Text = $"{_percent}%";
    }

    /// <summary>标记下载完成，允许对话框关闭。</summary>
    public void Complete()
    {
        _canClose = true;
        Report(100);
    }

    protected override void OnFormClosing(Forms.FormClosingEventArgs e)
    {
        if (!_canClose)
            e.Cancel = true;
        base.OnFormClosing(e);
    }
}
