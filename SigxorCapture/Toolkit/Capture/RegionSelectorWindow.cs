using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SigxorCapture.Core;
using SigxorCapture.Services;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Toolkit.Capture;

/// <summary>
/// 全屏选区遮罩窗口：普通无边框 WinForms 窗体 + 截图底图，选区外压暗靠 GDI+ 半透明矩形绘制。
/// 不是分层透明窗口，避免整屏合成拖慢拖选。
/// 悬停时自动检测光标下的窗口 / 控件并高亮（蓝色虚线 + 尺寸标签），单击直接截取该窗口 / 控件，
/// 拖动则自由框选；同时跟随光标显示放大镜与像素颜色卡片（C 复制颜色，Shift 切换 RGB / HEX）。
/// </summary>
public sealed class RegionSelectorWindow : Forms.Form
{
    private static readonly Color DimColor = Color.FromArgb(0x6B, 0x00, 0x00, 0x00);
    private static readonly Color BorderColor = Color.FromArgb(0x33, 0xA6, 0xFF);
    private static readonly Color HoverBorderColor = Color.FromArgb(0x3D, 0xA6, 0xFF);

    private const int DragThreshold = 4;
    private const int SampleRadius = 7;
    private const int GridSize = SampleRadius * 2 + 1;

    private readonly PixelRect _virtualBounds;
    private readonly Bitmap? _screenshot;
    private readonly Forms.Timer _flashTimer;
    private readonly byte[] _magnifierPixels = new byte[GridSize * GridSize * 4];

    private PointF _start;
    private PointF _end;
    private bool _dragging;
    private bool _longDrag;
    private bool _settled;

    private bool _pressed;
    private Point _pressPoint;
    private PixelRect? _pressHoverRect;

    private PixelRect? _hoverRect;
    private Point _lastDetectPoint;
    private bool _hasLastDetectPoint;

    private Point _cursor;
    private bool _cursorInside;
    private byte _red;
    private byte _green;
    private byte _blue;
    private bool _useHex = true;
    private bool _copiedFlash;

    public RegionSelectorWindow(Bitmap? screenshot, PixelRect virtualBounds, double scale)
    {
        _screenshot = screenshot;
        _virtualBounds = virtualBounds;

        AutoScaleMode = Forms.AutoScaleMode.None;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        BackColor = Color.Black;
        Text = "区域截图";
        Cursor = Forms.Cursors.Cross;
        DoubleBuffered = true;
        SetStyle(
            Forms.ControlStyles.OptimizedDoubleBuffer
            | Forms.ControlStyles.AllPaintingInWmPaint
            | Forms.ControlStyles.UserPaint
            | Forms.ControlStyles.ResizeRedraw,
            true);

        if (virtualBounds.Width > 0 && virtualBounds.Height > 0)
        {
            Bounds = new Rectangle(virtualBounds.X, virtualBounds.Y, virtualBounds.Width, virtualBounds.Height);
        }

        _flashTimer = new Forms.Timer { Interval = 1200 };
        _flashTimer.Tick += (_, _) =>
        {
            _flashTimer.Stop();
            _copiedFlash = false;
            Invalidate();
        };
    }

    public event EventHandler<PixelRect>? SelectionConfirmed;
    public event EventHandler? SelectionCancelled;

    /// <summary>本次确认是否由「按住 Shift 拖动」触发，用于进入滚动长截图流程。</summary>
    public bool LongScreenshotRequested { get; private set; }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        WindowPlacement.SetPhysicalBounds(Handle, _virtualBounds, activate: true);
        Activate();
        Focus();
        SyncCursorFromScreen();
        Invalidate();
    }

    protected override void OnMouseDown(Forms.MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_settled)
            return;

        if (e.Button == Forms.MouseButtons.Right)
        {
            Cancel();
            return;
        }

        if (e.Button != Forms.MouseButtons.Left)
            return;

        if (e.Clicks >= 2)
        {
            Confirm(new PixelRect(0, 0, _virtualBounds.Width, _virtualBounds.Height));
            return;
        }

        // 先记下按下位置与当时高亮的窗口 / 控件：抬起前移动超过阈值才算拖动框选，
        // 否则按单击处理，直接截取高亮的窗口 / 控件。
        _pressed = true;
        _pressPoint = e.Location;
        _pressHoverRect = _hoverRect;
        _cursor = e.Location;
        UpdateColorSample();
        Invalidate();
    }

    protected override void OnMouseMove(Forms.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_settled)
            return;

        _cursor = e.Location;
        UpdateColorSample();

        if (_pressed && !_dragging)
        {
            int dx = e.X - _pressPoint.X;
            int dy = e.Y - _pressPoint.Y;
            if (dx * dx + dy * dy >= DragThreshold * DragThreshold)
            {
                _dragging = true;
                _start = _pressPoint;
                _end = e.Location;
                Capture = true;
            }
        }

        if (_dragging)
        {
            bool longDrag = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
            if (longDrag != _longDrag)
                _longDrag = longDrag;
            _end = e.Location;
            Invalidate();
            return;
        }

        UpdateHover(e.Location, force: false);
        Invalidate();
    }

    protected override void OnMouseUp(Forms.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_settled || e.Button != Forms.MouseButtons.Left)
            return;

        bool wasDragging = _dragging;
        bool wasPressed = _pressed;
        _dragging = false;
        _pressed = false;
        if (wasDragging)
            Capture = false;
        if (!wasDragging && !wasPressed)
            return;

        _end = e.Location;

        if (wasDragging)
        {
            Invalidate();
            PixelRect rect = GetSelectionPhysical();
            if (rect.Width >= 4 && rect.Height >= 4)
            {
                _longDrag = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
                LongScreenshotRequested = _longDrag;
                Confirm(rect);
            }
            else
            {
                _start = _end = PointF.Empty;
                UpdateHover(e.Location, force: true);
                Invalidate();
            }
            return;
        }

        PixelRect? hovered = _pressHoverRect;
        _pressHoverRect = null;
        if (hovered is PixelRect screenRect && !screenRect.IsEmpty)
        {
            Confirm(new PixelRect(
                screenRect.X - _virtualBounds.X,
                screenRect.Y - _virtualBounds.Y,
                screenRect.Width,
                screenRect.Height));
            return;
        }

        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragging || _pressed)
            return;
        _hoverRect = null;
        _hasLastDetectPoint = false;
        _cursorInside = false;
        Invalidate();
    }

    protected override void OnKeyDown(Forms.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Forms.Keys.Escape)
        {
            Cancel();
            e.Handled = true;
            return;
        }

        if (_dragging)
        {
            if (e.KeyCode is Forms.Keys.ShiftKey or Forms.Keys.LShiftKey or Forms.Keys.RShiftKey)
            {
                bool longDrag = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
                if (longDrag != _longDrag)
                {
                    _longDrag = longDrag;
                    Invalidate();
                }
                e.Handled = true;
                return;
            }
        }
        else if (!_settled && _screenshot is not null)
        {
            if (e.KeyCode == Forms.Keys.C && _cursorInside)
            {
                CopyCurrentColor();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            if (e.KeyCode is Forms.Keys.ShiftKey or Forms.Keys.LShiftKey or Forms.Keys.RShiftKey)
            {
                _useHex = !_useHex;
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
        }

        if (e.KeyCode is Forms.Keys.Enter or Forms.Keys.Return && !_dragging)
        {
            PixelRect rect = GetSelectionPhysical();
            if (rect.Width >= 4 && rect.Height >= 4)
            {
                Confirm(rect);
                e.Handled = true;
            }
        }
    }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_screenshot is not null)
            g.DrawImageUnscaled(_screenshot, 0, 0);

        int bw = ClientSize.Width;
        int bh = ClientSize.Height;
        double scale = GetScale();

        bool hoverMode = false;
        float left = 0f, top = 0f, width = 0f, height = 0f;
        PixelRect activeRect = default;

        if (_dragging)
        {
            left = Math.Min(_start.X, _end.X);
            top = Math.Min(_start.Y, _end.Y);
            width = Math.Abs(_end.X - _start.X);
            height = Math.Abs(_end.Y - _start.Y);
        }
        else if (!_settled && _hoverRect is PixelRect hover && !hover.IsEmpty)
        {
            hoverMode = true;
            activeRect = hover;
            left = hover.X - _virtualBounds.X;
            top = hover.Y - _virtualBounds.Y;
            width = hover.Width;
            height = hover.Height;
        }

        if (width >= 1f && height >= 1f)
        {
            using (var dim = new SolidBrush(DimColor))
            {
                g.FillRectangle(dim, 0, 0, bw, top);
                g.FillRectangle(dim, 0, top + height, bw, bh - top - height);
                g.FillRectangle(dim, 0, top, left, height);
                g.FillRectangle(dim, left + width, top, bw - left - width, height);
            }

            if (hoverMode)
            {
                using var hoverPen = new Pen(HoverBorderColor, Math.Max(2f, 2f * (float)scale));
                hoverPen.DashPattern = new[] { 4f, 3f };
                g.DrawRectangle(hoverPen, left, top, width, height);
                DrawSizeLabel(g, bw, scale, left, top, width, height,
                    $"{activeRect.Width} x {activeRect.Height} px");
            }
            else
            {
                using (var borderPen = new Pen(BorderColor, Math.Max(1f, 1.5f * (float)scale)))
                {
                    g.DrawRectangle(borderPen, left, top, width, height);
                }

                PixelRect physical = GetSelectionPhysical();
                string sizeLabel = _longDrag
                    ? $"{physical.Width} × {physical.Height} · 长截图（松开开始滚动）"
                    : $"{physical.Width} × {physical.Height}";
                DrawSizeLabel(g, bw, scale, left, top, width, height, sizeLabel);
            }
        }

        DrawHint(g, bw, scale);

        if (!_dragging && !_settled && _cursorInside && _screenshot is not null)
            DrawColorCard(g, scale);
    }

    private void DrawSizeLabel(
        Graphics g, int clientWidth, double scale,
        float left, float top, float width, float height, string label)
    {
        float s = (float)scale;
        using var labelFont = new Font("Consolas", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
        SizeF textSize = g.MeasureString(label, labelFont);
        float padX = 7f * s;
        float padY = 3f * s;
        float labelW = textSize.Width + padX * 2;
        float labelH = textSize.Height + padY * 2;

        float labelTop = top - labelH - 6f * s;
        if (labelTop < 4f * s)
            labelTop = top + 4f * s;

        float labelLeft = left;
        if (labelLeft + labelW > clientWidth - 4f * s)
            labelLeft = Math.Max(4f * s, clientWidth - labelW - 4f * s);

        var labelRect = new RectangleF(labelLeft, labelTop, labelW, labelH);
        using (var path = RoundedRect(labelRect, 5f * s))
        using (var bg = new SolidBrush(Color.FromArgb(0xE0, 0x1B, 0x1C, 0x22)))
        using (var border = new Pen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }
        using (var textBrush = new SolidBrush(Color.White))
        {
            g.DrawString(label, labelFont, textBrush, labelRect.X + padX, labelRect.Y + padY);
        }
    }

    private void DrawHint(Graphics g, int clientWidth, double scale)
    {
        const string hint = "悬停高亮窗口 / 控件，单击直接截取 · 拖动自由框选 · 按住 Shift 拖动滚动长截图 · 双击截全屏 · Esc/右键取消";
        using var font = new Font("Microsoft YaHei UI", 13f * (float)scale, FontStyle.Regular, GraphicsUnit.Pixel);
        SizeF textSize = g.MeasureString(hint, font);
        float padX = 12f * (float)scale;
        float padY = 6f * (float)scale;
        float width = textSize.Width + padX * 2;
        float height = textSize.Height + padY * 2;
        float x = Math.Max(8f * (float)scale, (clientWidth - width) / 2);
        float y = 16f * (float)scale;
        var rect = new RectangleF(x, y, width, height);

        using var path = RoundedRect(rect, 10f * (float)scale);
        using var bg = new SolidBrush(Color.FromArgb(0x99, 0x1B, 0x1C, 0x22));
        using var border = new Pen(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF), 1f);
        g.FillPath(bg, path);
        g.DrawPath(border, path);
        using var textBrush = new SolidBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
        g.DrawString(hint, font, textBrush, x + padX, y + padY);
    }

    private void DrawColorCard(Graphics g, double scale)
    {
        if (_screenshot is null)
            return;

        float s = (float)scale;
        float cardW = 184f * s;
        float cardH = 232f * s;
        float magSize = 136f * s;
        float cursorX = _cursor.X;
        float cursorY = _cursor.Y;
        float x = cursorX + 22f * s;
        float y = cursorY + 22f * s;
        if (x + cardW > ClientSize.Width - 8f * s)
            x = cursorX - cardW - 22f * s;
        if (y + cardH > ClientSize.Height - 8f * s)
            y = cursorY - cardH - 22f * s;
        x = Math.Clamp(x, 8f * s, Math.Max(8f * s, ClientSize.Width - cardW - 8f * s));
        y = Math.Clamp(y, 8f * s, Math.Max(8f * s, ClientSize.Height - cardH - 8f * s));

        var cardRect = new RectangleF(x, y, cardW, cardH);
        using (var shadowPath = RoundedRect(new RectangleF(x + 3f * s, y + 4f * s, cardW, cardH), 12f * s))
        using (var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
        {
            g.FillPath(shadow, shadowPath);
        }
        using (var cardPath = RoundedRect(cardRect, 12f * s))
        using (var cardBg = new SolidBrush(Color.FromArgb(0xF2, 0x14, 0x14, 0x18)))
        using (var cardBorder = new Pen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.FillPath(cardBg, cardPath);
            g.DrawPath(cardBorder, cardPath);
        }

        float pad = 8f * s;
        float magX = x + (cardW - magSize) / 2f;
        float magY = y + pad;
        var magRect = new RectangleF(magX, magY, magSize, magSize);
        using (var magPath = RoundedRect(magRect, 8f * s))
        using (var magBg = new SolidBrush(Color.FromArgb(0xFF, 0x0A, 0x0A, 0x0A)))
        using (var magBorder = new Pen(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.FillPath(magBg, magPath);
            g.DrawPath(magBorder, magPath);
        }

        DrawMagnifier(g, magRect);

        using (var linePen = new Pen(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.DrawLine(linePen, magRect.X + magRect.Width / 2f, magRect.Y, magRect.X + magRect.Width / 2f, magRect.Bottom);
            g.DrawLine(linePen, magRect.X, magRect.Y + magRect.Height / 2f, magRect.Right, magRect.Y + magRect.Height / 2f);
        }
        float cell = magSize / GridSize;
        var centerRect = new RectangleF(magRect.X + SampleRadius * cell, magRect.Y + SampleRadius * cell, cell, cell);
        using (var centerPen = new Pen(Color.FromArgb(0xFF, 0xFF, 0xD1, 0x66), 1.5f * s))
        {
            g.DrawRectangle(centerPen, centerRect.X, centerRect.Y, centerRect.Width, centerRect.Height);
        }

        int screenX = _virtualBounds.X + _cursor.X;
        int screenY = _virtualBounds.Y + _cursor.Y;
        string coordinates = $"({screenX}, {screenY})";
        using (var coordFont = new Font("Consolas", 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var coordBrush = new SolidBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)))
        using (var centered = new StringFormat { Alignment = StringAlignment.Center })
        {
            float coordY = magRect.Bottom + 4f * s;
            g.DrawString(coordinates, coordFont, coordBrush, new RectangleF(x, coordY, cardW, 16f * s), centered);
        }

        float contentX = x + pad;
        float contentW = cardW - pad * 2;
        float rowTop = magRect.Bottom + 22f * s;
        float swatchSize = 22f * s;
        var swatchRect = new RectangleF(contentX, rowTop + 1f * s, swatchSize, swatchSize);
        using (var swatchPath = RoundedRect(swatchRect, 6f * s))
        using (var swatchBrush = new SolidBrush(Color.FromArgb(_red, _green, _blue)))
        using (var swatchBorder = new Pen(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.FillPath(swatchBrush, swatchPath);
            g.DrawPath(swatchBorder, swatchPath);
        }

        string colorText = _copiedFlash
            ? $"已复制 {FormatColor(_red, _green, _blue, _useHex)}"
            : FormatColor(_red, _green, _blue, _useHex);
        float textX = contentX + 28f * s;
        float textW = Math.Max(1f, contentW - 28f * s);
        using (var valueFont = new Font("Consolas", 13.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var valueBrush = new SolidBrush(Color.White))
        {
            g.DrawString(colorText, valueFont, valueBrush,
                new RectangleF(textX, rowTop + 2f * s, textW, 22f * s),
                new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
        }

        float hintTop = rowTop + 28f * s;
        using (var hintFont = new Font("Microsoft YaHei UI", 10f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var hintBrush = new SolidBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)))
        {
            g.DrawString("按 C 复制颜色", hintFont, hintBrush, contentX, hintTop);
            g.DrawString("按 Shift 切换 RGB/HEX", hintFont, hintBrush, contentX, hintTop + 15f * s);
        }
    }

    private void DrawMagnifier(Graphics g, RectangleF magRect)
    {
        if (_screenshot is null)
            return;

        int sourceWidth = _screenshot.Width;
        int sourceHeight = _screenshot.Height;
        int cx = Math.Clamp(_cursor.X, 0, Math.Max(0, sourceWidth - 1));
        int cy = Math.Clamp(_cursor.Y, 0, Math.Max(0, sourceHeight - 1));
        int left = Math.Clamp(cx - SampleRadius, 0, Math.Max(0, sourceWidth - GridSize));
        int top = Math.Clamp(cy - SampleRadius, 0, Math.Max(0, sourceHeight - GridSize));
        int readW = Math.Min(GridSize, sourceWidth - left);
        int readH = Math.Min(GridSize, sourceHeight - top);
        if (readW <= 0 || readH <= 0)
            return;

        Array.Clear(_magnifierPixels);
        try
        {
            var rect = new Rectangle(left, top, readW, readH);
            BitmapData data = _screenshot.LockBits(rect, ImageLockMode.ReadOnly, _screenshot.PixelFormat);
            try
            {
                int rowBytes = readW * 4;
                var row = new byte[rowBytes];
                for (int rowIndex = 0; rowIndex < readH; rowIndex++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, rowIndex * data.Stride), row, 0, rowBytes);
                    Buffer.BlockCopy(row, 0, _magnifierPixels, rowIndex * GridSize * 4, rowBytes);
                }
            }
            finally
            {
                _screenshot.UnlockBits(data);
            }
        }
        catch
        {
            return;
        }

        float cell = magRect.Width / GridSize;
        using var brush = new SolidBrush(Color.Black);
        for (int gy = 0; gy < GridSize; gy++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                int offset = (gy * GridSize + gx) * 4;
                byte b = _magnifierPixels[offset];
                byte green = _magnifierPixels[offset + 1];
                byte r = _magnifierPixels[offset + 2];
                brush.Color = Color.FromArgb(r, green, b);
                g.FillRectangle(brush, magRect.X + gx * cell, magRect.Y + gy * cell, cell + 1f, cell + 1f);
            }
        }

        using var gridPen = new Pen(Color.FromArgb(36, 0, 0, 0), 1f);
        for (int i = 1; i < GridSize; i++)
        {
            float pos = magRect.X + i * cell;
            g.DrawLine(gridPen, pos, magRect.Y, pos, magRect.Bottom);
            pos = magRect.Y + i * cell;
            g.DrawLine(gridPen, magRect.X, pos, magRect.Right, pos);
        }
    }

    private void SyncCursorFromScreen()
    {
        if (!GetCursorPos(out NativePoint point))
            return;
        var local = new Point(point.X - _virtualBounds.X, point.Y - _virtualBounds.Y);
        _cursor = local;
        _cursorInside = local.X >= 0 && local.Y >= 0 && local.X < ClientSize.Width && local.Y < ClientSize.Height;
        UpdateColorSample();
        UpdateHover(local, force: true);
    }

    private void UpdateHover(Point local, bool force)
    {
        if (!force && _hasLastDetectPoint && _lastDetectPoint == local)
            return;

        _lastDetectPoint = local;
        _hasLastDetectPoint = true;
        int screenX = _virtualBounds.X + local.X;
        int screenY = _virtualBounds.Y + local.Y;
        _hoverRect = WindowDetector.DetectAtPoint(screenX, screenY, _virtualBounds);
    }

    private void UpdateColorSample()
    {
        if (_screenshot is null)
            return;

        _cursorInside = _cursor.X >= 0 && _cursor.Y >= 0
            && _cursor.X < _screenshot.Width && _cursor.Y < _screenshot.Height;
        if (!_cursorInside)
            return;

        Color color = _screenshot.GetPixel(_cursor.X, _cursor.Y);
        _red = color.R;
        _green = color.G;
        _blue = color.B;
    }

    private void CopyCurrentColor()
    {
        if (!_cursorInside)
            return;

        string value = FormatColor(_red, _green, _blue, _useHex);
        try
        {
            Forms.Clipboard.SetText(value);
        }
        catch
        {
            return;
        }

        _copiedFlash = true;
        _flashTimer.Stop();
        _flashTimer.Start();
        Invalidate();
    }

    private static string FormatColor(byte r, byte g, byte b, bool hex) =>
        hex ? $"#{r:X2}{g:X2}{b:X2}" : $"RGB({r}, {g}, {b})";

    private double GetScale() => DeviceDpi > 0 ? DeviceDpi / 96.0 : 1.0;

    private PixelRect GetSelectionPhysical()
    {
        int x0 = (int)Math.Round(Math.Min(_start.X, _end.X));
        int y0 = (int)Math.Round(Math.Min(_start.Y, _end.Y));
        int x1 = (int)Math.Round(Math.Max(_start.X, _end.X));
        int y1 = (int)Math.Round(Math.Max(_start.Y, _end.Y));
        return PixelRect.Normalize(x0, y0, x1, y1);
    }

    private void Confirm(PixelRect rect)
    {
        if (_settled)
            return;
        _settled = true;
        SelectionConfirmed?.Invoke(this, rect);
    }

    private void Cancel()
    {
        if (_settled)
            return;
        _settled = true;
        SelectionCancelled?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnFormClosed(Forms.FormClosedEventArgs e)
    {
        _flashTimer.Stop();
        _flashTimer.Dispose();
        if (!_settled)
        {
            _settled = true;
            SelectionCancelled?.Invoke(this, EventArgs.Empty);
        }
        base.OnFormClosed(e);
    }

    internal static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        float r = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        if (r <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        path.AddArc(bounds.X, bounds.Y, r * 2, r * 2, 180, 90);
        path.AddArc(bounds.Right - r * 2, bounds.Y, r * 2, r * 2, 270, 90);
        path.AddArc(bounds.Right - r * 2, bounds.Bottom - r * 2, r * 2, r * 2, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - r * 2, r * 2, r * 2, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}
