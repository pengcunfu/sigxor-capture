using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using SigxorCapture.Core;
using SigxorCapture.Services;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Toolkit.Capture;

/// <summary>
/// 滚动长截图期间的悬浮提示条：不抢焦点、置顶，显示滚动提示与已拼接帧数，
/// 点击或右键请求结束（Esc 由截图服务统一处理）。
/// </summary>
public sealed class LongCaptureOverlayWindow : Forms.Form
{
    private static readonly Color SurfaceColor = Color.FromArgb(0x1A, 0x1B, 0x22);
    private static readonly Color HoverColor = Color.FromArgb(0x24, 0x26, 0x30);
    private static readonly Color BorderColor = Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF);
    private static readonly Color PrimaryColor = Color.FromArgb(0xFF, 0x82, 0xF6);
    private static readonly Color TextColor = Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF);
    private static readonly Color MutedColor = Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF);

    private readonly ScreenService _screenService;
    private readonly Forms.Timer _pulseTimer;
    private Font? _mainFont;
    private Font? _subFont;
    private PixelRect _anchor;
    private PixelRect _physicalBounds;
    private float _scale = 1f;
    private string _mainText = "滚动截图中… 向下滚动页面";
    private string _subText = "Esc 或右键结束";
    private int _pulsePhase;
    private bool _hover;

    public LongCaptureOverlayWindow(ScreenService screens)
    {
        _screenService = screens;

        AutoScaleMode = Forms.AutoScaleMode.None;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        Cursor = Forms.Cursors.Hand;
        BackColor = SurfaceColor;
        Text = "滚动长截图";
        DoubleBuffered = true;
        SetStyle(
            Forms.ControlStyles.OptimizedDoubleBuffer
            | Forms.ControlStyles.AllPaintingInWmPaint
            | Forms.ControlStyles.UserPaint
            | Forms.ControlStyles.ResizeRedraw,
            true);

        _pulseTimer = new Forms.Timer { Interval = 70 };
        _pulseTimer.Tick += (_, _) =>
        {
            _pulsePhase = (_pulsePhase + 1) % 20;
            InvalidatePulse();
        };
    }

    public event EventHandler? StopRequested;

    /// <summary>当前提示条所在的物理像素矩形，截图服务据此判断是否需要隐藏它。</summary>
    public new PixelRect Bounds => _physicalBounds;

    protected override bool ShowWithoutActivation => true;

    protected override Forms.CreateParams CreateParams
    {
        get
        {
            Forms.CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }

    public void ShowAt(PixelRect anchor)
    {
        _anchor = anchor;
        _hover = false;
        UpdateScale(anchor);
        ApplyLayout();
        if (!Visible)
            Show();
        Reposition();
        _pulseTimer.Start();
    }

    public void MoveTo(PixelRect anchor)
    {
        _anchor = anchor;
        if (!Visible) return;
        UpdateScale(anchor);
        if (ApplyLayout())
            Reposition();
    }

    public void SetStatus(string mainText, string subText)
    {
        _mainText = mainText;
        _subText = subText;
        if (!Visible) return;
        UpdateScale(_anchor);
        if (ApplyLayout())
            Reposition();
        Invalidate();
    }

    /// <summary>临时隐藏（提示条落在截取区域内时，逐帧取图前隐藏避免把自己拍进去）。</summary>
    public void SuspendOverlay()
    {
        if (Visible)
            Hide();
    }

    public void ResumeOverlay()
    {
        if (!Visible && !IsDisposed)
        {
            Show();
            Reposition();
        }
    }

    private void UpdateScale(PixelRect anchor)
    {
        double scale = _scale;
        if (!anchor.IsEmpty)
        {
            try
            {
                scale = _screenService.GetScaleForPoint(
                    anchor.X + anchor.Width / 2,
                    anchor.Y + anchor.Height / 2);
            }
            catch
            {
                scale = 1.0;
            }
        }
        if (scale <= 0)
            scale = 1.0;
        _scale = (float)scale;
    }

    private void EnsureFonts(float scale)
    {
        if (_mainFont != null && Math.Abs(_mainFont.Size - 11.5f * scale) < 0.01f)
            return;
        _mainFont?.Dispose();
        _subFont?.Dispose();
        _mainFont = new Font("Microsoft YaHei UI", 11.5f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _subFont = new Font("Microsoft YaHei UI", 10.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    /// <summary>按当前文字计算胶囊尺寸并应用圆角区域，返回尺寸是否变化。</summary>
    private bool ApplyLayout()
    {
        float s = _scale <= 0 ? 1f : _scale;
        EnsureFonts(s);

        const Forms.TextFormatFlags flags =
            Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.SingleLine;

        Size mainSize = Forms.TextRenderer.MeasureText(_mainText, _mainFont!, Size.Empty, flags);
        Size subSize = Forms.TextRenderer.MeasureText(_subText, _subFont!, Size.Empty, flags);

        float pad = 14f * s;
        float dot = 10f * s;
        float gap = 9f * s;
        float innerGap = 12f * s;
        float textHeight = Math.Max(mainSize.Height, subSize.Height);
        int width = (int)Math.Ceiling(pad * 2 + dot + gap + mainSize.Width + innerGap + subSize.Width);
        int height = (int)Math.Ceiling(pad * 1.2f + textHeight + pad * 1.2f);
        height = Math.Max(height, (int)Math.Ceiling(38f * s));

        if (ClientSize.Width == width && ClientSize.Height == height)
            return false;

        ClientSize = new Size(width, height);
        using GraphicsPath path = RegionSelectorWindow.RoundedRect(
            new RectangleF(0, 0, width, height), Math.Min(width, height) / 2f);
        Region?.Dispose();
        Region = new Region(path);
        return true;
    }

    private void Reposition()
    {
        if (_anchor.IsEmpty)
            return;

        double scale = _scale <= 0 ? 1.0 : _scale;
        Forms.Screen? screen = _screenService.GetScreenForRect(_anchor);
        PixelRect area = screen is null
            ? _screenService.VirtualBounds
            : _screenService.GetWorkingArea(screen);

        PixelRect placed = PixelRect.PlaceNear(
            _anchor, area, ClientSize.Width, ClientSize.Height, gap: (int)Math.Round(12 * scale));
        _physicalBounds = placed;
        if (IsHandleCreated)
            WindowPlacement.SetPhysicalBounds(Handle, placed);
    }

    private void InvalidatePulse()
    {
        if (!Visible) return;
        Invalidate();
    }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float s = _scale <= 0 ? 1f : _scale;

        using (SolidBrush bg = new(_hover ? HoverColor : SurfaceColor))
            g.FillRectangle(bg, ClientRectangle);

        using (Pen border = new(BorderColor, Math.Max(1f, s)))
        {
            RectangleF r = new(0.5f * s, 0.5f * s, ClientSize.Width - s, ClientSize.Height - s);
            using GraphicsPath path = RegionSelectorWindow.RoundedRect(r, Math.Min(r.Width, r.Height) / 2f);
            g.DrawPath(border, path);
        }

        // 呼吸圆点：相位 0..19 映射到 0..1..0 的透明度。
        float t = _pulsePhase <= 10 ? _pulsePhase / 10f : (20 - _pulsePhase) / 10f;
        int alpha = (int)(110 + 145 * t);
        float pad = 14f * s;
        float dot = 10f * s;
        float gap = 9f * s;
        float innerGap = 12f * s;
        float cy = ClientSize.Height / 2f;

        using (SolidBrush dotBrush = new(Color.FromArgb(alpha, PrimaryColor)))
            g.FillEllipse(dotBrush, pad, cy - dot / 2f, dot, dot);

        const Forms.TextFormatFlags flags =
            Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.SingleLine
            | Forms.TextFormatFlags.VerticalCenter;

        int mainX = (int)Math.Round(pad + dot + gap);
        Size mainSize = Forms.TextRenderer.MeasureText(_mainText, _mainFont!, Size.Empty,
            Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.SingleLine);
        var mainRect = new Rectangle(mainX, 0, mainSize.Width + 2, ClientSize.Height);
        Forms.TextRenderer.DrawText(g, _mainText, _mainFont!, mainRect, TextColor, flags);

        int subX = (int)Math.Round(mainX + mainSize.Width + innerGap);
        var subRect = new Rectangle(subX, 0, Math.Max(0, ClientSize.Width - subX - (int)Math.Round(pad)), ClientSize.Height);
        Forms.TextRenderer.DrawText(g, _subText, _subFont!, subRect, MutedColor, flags);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnMouseDown(Forms.MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button is Forms.MouseButtons.Left or Forms.MouseButtons.Right)
            StopRequested?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnFormClosed(Forms.FormClosedEventArgs e)
    {
        _pulseTimer.Stop();
        _pulseTimer.Dispose();
        _mainFont?.Dispose();
        _subFont?.Dispose();
        _mainFont = null;
        _subFont = null;
        StopRequested = null;
        Region?.Dispose();
        Region = null;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _pulseTimer.Dispose();
        base.Dispose(disposing);
    }
}
