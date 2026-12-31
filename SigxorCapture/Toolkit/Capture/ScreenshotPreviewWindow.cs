using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SigxorCapture.Core;
using SigxorCapture.Services;
using SigxorCapture.Toolkit.Annotation;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Toolkit.Capture;

/// <summary>
/// 截图预览窗：按物理像素 1:1 显示选区，可拖动；支持取色、全部图形标注，
/// 以及长截图拼接结果超过屏幕高度时的滚轮上下浏览。
/// 全部用 GDI+ 自绘（含放大镜卡片）与原生 TextBox（文字输入），不依赖 WPF。
/// </summary>
public sealed class ScreenshotPreviewWindow : Forms.Form
{
    private const int SampleRadius = 7;
    private const int GridSize = SampleRadius * 2 + 1;
    private const float HandleHalf = 3.5f;
    private const float HandleHitTolerance = 7f;

    private enum Interaction
    {
        None,
        Draw,
        Polyline,
        Move,
        Resize,
    }

    private readonly Forms.Timer _flashTimer;
    private readonly AnnotationEditor _editor = new();

    private Bitmap? _image;
    private PixelRect _screenRect;
    private double _scale = 1.0;
    private int _scrollY;

    // 拖动窗口
    private bool _dragging;
    private NativePoint _dragStartCursor;
    private PixelRect _dragStartRect;

    // 取色
    private bool _colorPicking;
    private bool _cursorInside;
    private int _cursorX;
    private int _cursorY;
    private int _cursorScreenX;
    private int _cursorScreenY;
    private byte _red;
    private byte _green;
    private byte _blue;
    private bool _useHex = true;
    private bool _copiedFlash;

    // 标注
    private AnnotationTool _tool = AnnotationTool.Select;
    private Interaction _interaction;
    private AnnotationShape? _liveShape;
    private AnnotationShape? _editBefore;
    private int _resizeHandle = -1;
    private RectangleF _resizeStartBounds;
    private PointF _resizeStartPoint;
    private PointF _lastImagePoint;
    private PointF _drawStart;
    private PointF _lastStrokePoint;
    private DateTime _lastHighlighterTime;
    private float _highlighterBaseWidth;

    // 文字输入
    private Forms.TextBox? _textBox;
    private Font? _textFont;
    private AnnotationStyle? _textStyle;
    private PointF _textOrigin;
    private int _textWidth;
    private bool _committingText;

    // 右键菜单与 Esc 去重
    private Forms.ContextMenuStrip? _contextMenu;
    private long _suppressGlobalEscapeUntil;

    public ScreenshotPreviewWindow()
    {
        AutoScaleMode = Forms.AutoScaleMode.None;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;
        BackColor = Color.Black;
        Cursor = Forms.Cursors.SizeAll;
        DoubleBuffered = true;
        SetStyle(
            Forms.ControlStyles.OptimizedDoubleBuffer
            | Forms.ControlStyles.AllPaintingInWmPaint
            | Forms.ControlStyles.UserPaint
            | Forms.ControlStyles.ResizeRedraw,
            true);

        _flashTimer = new Forms.Timer { Interval = 1200 };
        _flashTimer.Tick += (_, _) =>
        {
            _flashTimer.Stop();
            _copiedFlash = false;
            Invalidate();
        };
    }

    public event EventHandler<PixelRect>? DragPositionChanged;
    public event EventHandler<string>? ColorCopied;
    public event EventHandler? ColorPickEnded;
    public event EventHandler? StateChanged;

    public bool IsColorPicking => _colorPicking;

    public AnnotationTool Tool => _tool;

    public AnnotationStyle CurrentStyle => _editor.Style;

    /// <summary>工具栏显示用样式：选择工具下选中图形时取该图形样式，否则取新建图形样式。</summary>
    public AnnotationStyle ActiveStyle =>
        _tool == AnnotationTool.Select && _editor.Selected is { } selected
            ? selected.Style
            : _editor.Style;

    public AnnotationShape? SelectedShape => _editor.Selected;

    public bool CanUndo => _editor.CanUndo;

    public bool CanRedo => _editor.CanRedo;

    public bool HasShapes => _editor.HasShapes;

    public bool IsContextMenuOpen => _contextMenu?.Visible == true;

    public bool IsEscapeSuppressed => Environment.TickCount64 <= _suppressGlobalEscapeUntil;

    public bool HasPendingInteraction =>
        _textBox != null
        || _interaction != Interaction.None
        || _dragging
        || _editor.Selected != null
        || IsContextMenuOpen;

    protected override bool ShowWithoutActivation => true;

    public void ShowAt(Bitmap image, PixelRect screenRect, double scale)
    {
        CommitText();
        CancelInteraction();

        _image = image;
        _editor.SetSource(image);
        _scrollY = 0;
        _scale = scale > 0 ? scale : 1.0;

        PixelRect visible = screenRect;
        // 长截图拼接结果可能远高于屏幕：限制窗口高度，用滚轮上下滚动查看。
        Rectangle work = Forms.Screen.FromRectangle(new Rectangle(
            screenRect.X, screenRect.Y, Math.Max(1, screenRect.Width), Math.Max(1, screenRect.Height))).WorkingArea;
        int maxHeight = Math.Max(120, work.Height - 16);
        if (visible.Height > maxHeight)
        {
            int top = Math.Max(work.Top, Math.Min(visible.Y, work.Bottom - maxHeight));
            visible = new PixelRect(visible.X, top, visible.Width, maxHeight);
        }

        _screenRect = visible;
        Bounds = new Rectangle(visible.X, visible.Y, visible.Width, visible.Height);
        if (!Visible)
            Show();
        WindowPlacement.SetPhysicalBounds(Handle, visible);
        UpdateCursor();
        NotifyStateChanged();
        Invalidate();
    }

    /// <summary>进入取色模式：预览保持可见，在图片像素上直接取样。</summary>
    public void StartColorPick()
    {
        if (_image is null || _colorPicking)
            return;

        CommitText();
        CancelInteraction();
        CloseContextMenu();

        _colorPicking = true;
        _dragging = false;
        Capture = false;
        Cursor = Forms.Cursors.Cross;
        Activate();
        Focus();
        Capture = true;

        GetCursorPos(out NativePoint point);
        UpdateSampleFromScreen(point.X, point.Y);
        Invalidate();
    }

    /// <summary>退出取色模式，恢复拖动。</summary>
    public void StopColorPick()
    {
        if (!_colorPicking)
            return;

        _colorPicking = false;
        _flashTimer.Stop();
        _copiedFlash = false;
        UpdateCursor();
        Capture = false;
        Invalidate();
        ColorPickEnded?.Invoke(this, EventArgs.Empty);
    }

    public void SetTool(AnnotationTool tool)
    {
        if (_tool == tool)
            return;

        CommitText();
        CancelInteraction();
        CloseContextMenu();
        _tool = tool;
        UpdateCursor();
        NotifyStateChanged();
        Invalidate();
    }

    /// <summary>应用当前样式：更新新建图形样式；选择工具且选中图形时同步修改选中图形。</summary>
    public void ApplyStyle(AnnotationStyle style)
    {
        CopyStyle(style, _editor.Style);
        if (_tool == AnnotationTool.Select && _editor.Selected is { } selected)
        {
            float oldFont = selected.Style.FontSize;
            ChangeSelected(s =>
            {
                CopyStyle(style, s.Style);
                if (s is TextShape ts && Math.Abs(ts.Style.FontSize - oldFont) > 0.01f)
                    ResizeTextShape(ts);
            });
        }
        NotifyStateChanged();
        Invalidate();
    }

    public bool Undo()
    {
        CommitText();
        CancelInteraction();
        CloseContextMenu();
        if (!_editor.Undo())
            return false;
        NotifyStateChanged();
        Invalidate();
        return true;
    }

    public bool Redo()
    {
        CommitText();
        CancelInteraction();
        CloseContextMenu();
        if (!_editor.Redo())
            return false;
        NotifyStateChanged();
        Invalidate();
        return true;
    }

    /// <summary>结束文字输入并返回带全部标注的独立位图副本（调用方负责释放）。</summary>
    public Bitmap? CommitAndRender()
    {
        CommitText();
        CancelInteraction();
        CloseContextMenu();
        return _editor.CreateOutput();
    }

    /// <summary>
    /// 处理 Esc：优先关闭右键菜单 / 结束文字输入 / 取消当前绘制 / 取消选中。
    /// 没有可撤销的交互时返回 false，由上层决定是否结束截图。
    /// </summary>
    public bool HandleEscape()
    {
        if (IsEscapeSuppressed)
            return true;
        if (_colorPicking)
        {
            StopColorPick();
            SuppressGlobalEscape();
            return true;
        }
        if (IsContextMenuOpen)
        {
            CloseContextMenu();
            return true;
        }
        if (_textBox != null)
        {
            CommitText();
            return true;
        }
        if (_interaction != Interaction.None)
        {
            CancelInteraction();
            NotifyStateChanged();
            Invalidate();
            return true;
        }
        if (_dragging)
        {
            EndDrag();
            return true;
        }
        if (_editor.Selected != null)
        {
            _editor.Select(null);
            NotifyStateChanged();
            Invalidate();
            return true;
        }
        return false;
    }

    private void SuppressGlobalEscape() => _suppressGlobalEscapeUntil = Environment.TickCount64 + 250;

    protected override void OnMouseDown(Forms.MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (_colorPicking)
        {
            if (e.Button == Forms.MouseButtons.Left)
                CopyCurrentColor();
            else if (e.Button == Forms.MouseButtons.Right)
                StopColorPick();
            return;
        }

        if (e.Button == Forms.MouseButtons.Right)
        {
            HandleRightClick(e.Location);
            return;
        }

        if (e.Button != Forms.MouseButtons.Left)
            return;

        // 点击文字框外区域：结束文字输入，不触发其他操作。
        if (_textBox != null)
        {
            CommitText();
            return;
        }

        CloseContextMenu();

        PointF p = ToImage(e.Location);
        switch (_tool)
        {
            case AnnotationTool.Select:
                SelectMouseDown(p);
                break;
            case AnnotationTool.Polyline:
                PolylineMouseDown(e, p);
                break;
            case AnnotationTool.Text:
                BeginText(p);
                break;
            default:
                BeginDraw(p);
                break;
        }
    }

    protected override void OnMouseMove(Forms.MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_colorPicking)
        {
            GetCursorPos(out NativePoint point);
            UpdateSampleFromScreen(point.X, point.Y);
            Invalidate();
            return;
        }

        if (_dragging)
        {
            if ((Control.MouseButtons & Forms.MouseButtons.Left) == 0)
            {
                EndDrag();
                return;
            }

            GetCursorPos(out NativePoint current);
            int dx = current.X - _dragStartCursor.X;
            int dy = current.Y - _dragStartCursor.Y;
            _screenRect = new PixelRect(
                _dragStartRect.X + dx, _dragStartRect.Y + dy,
                _dragStartRect.Width, _dragStartRect.Height);
            WindowPlacement.SetPhysicalBounds(Handle, _screenRect);
            DragPositionChanged?.Invoke(this, _screenRect);
            Invalidate();
            return;
        }

        if (_interaction == Interaction.None)
            return;

        if (_interaction == Interaction.Draw && (Control.MouseButtons & Forms.MouseButtons.Left) == 0)
        {
            FinishDraw();
            return;
        }

        PointF p = ToImage(e.Location);
        bool shift = (Control.ModifierKeys & Forms.Keys.Shift) == Forms.Keys.Shift;
        switch (_interaction)
        {
            case Interaction.Draw:
                UpdateDraw(p, shift);
                break;
            case Interaction.Polyline:
                UpdatePolyline(p, shift);
                break;
            case Interaction.Move:
                UpdateMove(p);
                break;
            case Interaction.Resize:
                UpdateResize(p, shift);
                break;
        }
        Invalidate();
    }

    protected override void OnMouseUp(Forms.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_colorPicking)
            return;
        if (_dragging)
        {
            if (e.Button == Forms.MouseButtons.Left)
                EndDrag();
            return;
        }
        if (e.Button != Forms.MouseButtons.Left)
            return;
        if (_interaction == Interaction.Draw)
            FinishDraw();
        else if (_interaction is Interaction.Move or Interaction.Resize)
            FinishEdit();
    }

    protected override void OnMouseWheel(Forms.MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_image is null)
            return;
        int maxScroll = Math.Max(0, _image.Height - ClientSize.Height);
        if (maxScroll <= 0)
            return;
        int step = Math.Max(60, ClientSize.Height / 4);
        int notches = Math.Max(1, Math.Abs(e.Delta) / 120);
        int delta = -Math.Sign(e.Delta) * step * notches;
        ScrollTo(_scrollY + delta);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            if (_dragging)
                EndDrag();
            else if (_interaction != Interaction.None && !_colorPicking)
                CancelInteraction();
        }
    }

    protected override void OnKeyDown(Forms.KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (_colorPicking)
        {
            switch (e.KeyCode)
            {
                case Forms.Keys.Escape:
                    StopColorPick();
                    SuppressGlobalEscape();
                    e.Handled = true;
                    break;
                case Forms.Keys.C:
                    CopyCurrentColor();
                    e.Handled = true;
                    break;
                case Forms.Keys.LShiftKey:
                case Forms.Keys.RShiftKey:
                case Forms.Keys.ShiftKey:
                    _useHex = !_useHex;
                    Invalidate();
                    e.Handled = true;
                    break;
                case Forms.Keys.W:
                case Forms.Keys.Up:
                    Nudge(0, -1);
                    e.Handled = true;
                    break;
                case Forms.Keys.S:
                case Forms.Keys.Down:
                    Nudge(0, 1);
                    e.Handled = true;
                    break;
                case Forms.Keys.A:
                case Forms.Keys.Left:
                    Nudge(-1, 0);
                    e.Handled = true;
                    break;
                case Forms.Keys.D:
                case Forms.Keys.Right:
                    Nudge(1, 0);
                    e.Handled = true;
                    break;
            }

            if (e.Handled)
                e.SuppressKeyPress = true;
            return;
        }

        if (_textBox != null)
            return;

        if (e.Control && e.KeyCode == Forms.Keys.Z)
        {
            if (e.Shift)
                Redo();
            else
                Undo();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Forms.Keys.Y)
        {
            Redo();
            e.Handled = true;
        }
        else if (e.KeyCode == Forms.Keys.Delete || e.KeyCode == Forms.Keys.Back)
        {
            if (_editor.Selected != null)
            {
                DeleteSelected();
                e.Handled = true;
            }
        }
        else if (e.KeyCode is Forms.Keys.Left or Forms.Keys.Right or Forms.Keys.Up or Forms.Keys.Down)
        {
            int step = e.Shift ? 10 : 1;
            int dx = e.KeyCode == Forms.Keys.Left ? -step : e.KeyCode == Forms.Keys.Right ? step : 0;
            int dy = e.KeyCode == Forms.Keys.Up ? -step : e.KeyCode == Forms.Keys.Down ? step : 0;
            if (NudgeSelected(dx, dy))
                e.Handled = true;
        }
        else if (e.KeyCode is Forms.Keys.Enter or Forms.Keys.Return)
        {
            if (_interaction == Interaction.Polyline)
            {
                FinishPolyline();
                e.Handled = true;
            }
        }

        if (e.Handled)
            e.SuppressKeyPress = true;
    }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Bitmap? composite = _editor.GetComposite();
        if (composite is not null)
        {
            int visibleH = Math.Min(ClientSize.Height, Math.Max(0, composite.Height - _scrollY));
            int visibleW = Math.Min(ClientSize.Width, composite.Width);
            if (visibleW > 0 && visibleH > 0)
            {
                GraphicsState state = g.Save();
                try
                {
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.DrawImage(
                        composite,
                        new Rectangle(0, 0, visibleW, visibleH),
                        new Rectangle(0, _scrollY, visibleW, visibleH),
                        GraphicsUnit.Pixel);
                }
                finally
                {
                    g.Restore(state);
                }
            }
        }

        // 正在绘制 / 拖动 / 缩放的图形实时叠加显示（合成缓存中已暂时排除）。
        if (_liveShape is not null && _image is not null)
        {
            GraphicsState state = g.Save();
            try
            {
                g.TranslateTransform(0, -_scrollY);
                _liveShape.Draw(g, _image);
            }
            finally
            {
                g.Restore(state);
            }
        }

        if (_tool == AnnotationTool.Select && _editor.Selected is { } selected)
        {
            RectangleF bounds = _interaction is Interaction.Move or Interaction.Resize && _liveShape is not null
                ? _liveShape.Bounds
                : selected.Bounds;
            if (bounds.Width >= 0 && bounds.Height >= 0)
                DrawSelection(g, bounds);
        }

        using (var borderPen = new Pen(Color.FromArgb(0xE0, 0x33, 0xA6, 0xFF), 1f))
        {
            g.DrawRectangle(borderPen, 0, 0, Math.Max(0, ClientSize.Width - 1), Math.Max(0, ClientSize.Height - 1));
        }

        if (_colorPicking)
            DrawPickOverlay(g);
    }

    // ───────────────────────── 选择 / 移动 / 缩放 ─────────────────────────

    private void SelectMouseDown(PointF p)
    {
        if (_editor.Selected is { } current)
        {
            int handle = HitHandle(current.Bounds, p);
            if (handle >= 0)
            {
                _interaction = Interaction.Resize;
                _resizeHandle = handle;
                _editBefore = current.Clone();
                _liveShape = current;
                _resizeStartBounds = current.Bounds;
                _resizeStartPoint = p;
                _editor.SetHidden(current);
                Capture = true;
                return;
            }
        }

        AnnotationShape? hit = _editor.FindAt(p, 6f);
        if (hit is not null)
        {
            _editor.Select(hit);
            NotifyStateChanged();
            _interaction = Interaction.Move;
            _editBefore = hit.Clone();
            _liveShape = hit;
            _lastImagePoint = p;
            _editor.SetHidden(hit);
            Capture = true;
            Invalidate();
            return;
        }

        if (_editor.Selected is not null)
        {
            _editor.Select(null);
            NotifyStateChanged();
            Invalidate();
        }

        // 空白处按下：沿用原来的拖动预览窗。
        GetCursorPos(out _dragStartCursor);
        _dragStartRect = _screenRect;
        _dragging = true;
        Capture = true;
    }

    private void UpdateMove(PointF p)
    {
        if (_liveShape is null)
            return;
        float dx = p.X - _lastImagePoint.X;
        float dy = p.Y - _lastImagePoint.Y;
        _lastImagePoint = p;
        if (Math.Abs(dx) < 0.001f && Math.Abs(dy) < 0.001f)
            return;
        _liveShape.Translate(dx, dy);
    }

    private void UpdateResize(PointF p, bool shift)
    {
        if (_liveShape is null)
            return;

        RectangleF old = _resizeStartBounds;
        float dx = p.X - _resizeStartPoint.X;
        float dy = p.Y - _resizeStartPoint.Y;

        if (_liveShape is ArrowShape arrow)
        {
            PointF handlePos = HandlePoint(old, _resizeHandle);
            bool moveEnd = AnnotationGeometry.Distance(handlePos, arrow.End)
                <= AnnotationGeometry.Distance(handlePos, arrow.Start);
            if (moveEnd)
                arrow.End = AnnotationGeometry.ConstrainLine(arrow.Start, p, shift);
            else
                arrow.Start = AnnotationGeometry.ConstrainLine(arrow.End, p, shift);
            return;
        }

        if (_liveShape is LineShape line && line.Points.Count == 2)
        {
            PointF handlePos = HandlePoint(old, _resizeHandle);
            int index = AnnotationGeometry.Distance(handlePos, line.Points[0])
                <= AnnotationGeometry.Distance(handlePos, line.Points[1]) ? 0 : 1;
            PointF anchor = line.Points[1 - index];
            line.Points[index] = AnnotationGeometry.ConstrainLine(anchor, p, shift);
            return;
        }

        RectangleF rect = ResizeBounds(old, _resizeHandle, dx, dy, shift && _liveShape is BoxShape);
        _liveShape.SetBounds(rect);
    }

    private static RectangleF ResizeBounds(RectangleF old, int handle, float dx, float dy, bool square)
    {
        float left = old.Left;
        float top = old.Top;
        float right = old.Right;
        float bottom = old.Bottom;
        switch (handle)
        {
            case 0: left += dx; top += dy; break;
            case 1: top += dy; break;
            case 2: right += dx; top += dy; break;
            case 3: right += dx; break;
            case 4: right += dx; bottom += dy; break;
            case 5: bottom += dy; break;
            case 6: left += dx; bottom += dy; break;
            case 7: left += dx; break;
        }

        bool corner = handle is 0 or 2 or 4 or 6;
        if (square && corner)
        {
            float ax = handle is 0 or 6 ? old.Right : old.Left;
            float ay = handle is 0 or 2 ? old.Bottom : old.Top;
            PointF dragged = handle switch
            {
                0 => new PointF(left, top),
                2 => new PointF(right, top),
                4 => new PointF(right, bottom),
                _ => new PointF(left, bottom),
            };
            return AnnotationGeometry.ConstrainSquare(new PointF(ax, ay), dragged);
        }

        return RectangleF.FromLTRB(
            Math.Min(left, right),
            Math.Min(top, bottom),
            Math.Max(left, right),
            Math.Max(top, bottom));
    }

    private void FinishEdit()
    {
        AnnotationShape? shape = _liveShape;
        AnnotationShape? before = _editBefore;
        _interaction = Interaction.None;
        _liveShape = null;
        _editBefore = null;
        _resizeHandle = -1;
        Capture = false;
        _editor.SetHidden(null);

        if (shape is not null && before is not null && BoundsChanged(before.Bounds, shape.Bounds))
        {
            _editor.CommitEdit(shape, before);
            NotifyStateChanged();
        }
        Invalidate();
    }

    private static bool BoundsChanged(RectangleF a, RectangleF b) =>
        Math.Abs(a.X - b.X) > 0.01f || Math.Abs(a.Y - b.Y) > 0.01f
        || Math.Abs(a.Width - b.Width) > 0.01f || Math.Abs(a.Height - b.Height) > 0.01f;

    private static PointF HandlePoint(RectangleF bounds, int index)
    {
        float midX = bounds.X + bounds.Width / 2f;
        float midY = bounds.Y + bounds.Height / 2f;
        return index switch
        {
            0 => new PointF(bounds.Left, bounds.Top),
            1 => new PointF(midX, bounds.Top),
            2 => new PointF(bounds.Right, bounds.Top),
            3 => new PointF(bounds.Right, midY),
            4 => new PointF(bounds.Right, bounds.Bottom),
            5 => new PointF(midX, bounds.Bottom),
            6 => new PointF(bounds.Left, bounds.Bottom),
            _ => new PointF(bounds.Left, midY),
        };
    }

    private static int HitHandle(RectangleF bounds, PointF point)
    {
        for (int i = 0; i < 8; i++)
        {
            if (AnnotationGeometry.Distance(HandlePoint(bounds, i), point) <= HandleHitTolerance)
                return i;
        }
        return -1;
    }

    private void DrawSelection(Graphics g, RectangleF bounds)
    {
        var view = new RectangleF(bounds.X, bounds.Y - _scrollY, bounds.Width, bounds.Height);
        using (var pen = new Pen(Color.FromArgb(0xE6, 0x33, 0xA6, 0xFF), 1f) { DashStyle = DashStyle.Dash })
        {
            g.DrawRectangle(pen, view.X - 1f, view.Y - 1f, view.Width + 2f, view.Height + 2f);
        }

        using var fill = new SolidBrush(Color.White);
        using var border = new Pen(Color.FromArgb(0xFF, 0x0F, 0x76, 0xE0), 1f);
        for (int i = 0; i < 8; i++)
        {
            PointF hp = HandlePoint(bounds, i);
            float x = hp.X - view.X + view.X;
            float y = hp.Y - _scrollY;
            var rect = new RectangleF(x - HandleHalf, y - HandleHalf, HandleHalf * 2f, HandleHalf * 2f);
            g.FillRectangle(fill, rect);
            g.DrawRectangle(border, rect.X, rect.Y, rect.Width, rect.Height);
        }
    }

    // ───────────────────────── 绘制工具 ─────────────────────────

    private void BeginDraw(PointF p)
    {
        AnnotationStyle style = _editor.Style.Clone();
        AnnotationShape? shape = CreateShape(_tool, style, p);
        if (shape is null)
            return;

        _liveShape = shape;
        _drawStart = p;
        _lastStrokePoint = p;
        _interaction = Interaction.Draw;

        if (shape is HighlighterShape highlighter)
        {
            _highlighterBaseWidth = Math.Max(8f, style.Thickness * 3.5f);
            _lastHighlighterTime = DateTime.UtcNow;
            highlighter.AddPoint(p, _highlighterBaseWidth);
        }
        else if (shape is PencilShape pencil)
        {
            pencil.Points.Add(p);
        }
        else if (shape is EraserShape eraser)
        {
            eraser.Points.Add(p);
        }

        Capture = true;
        Invalidate();
    }

    private static AnnotationShape? CreateShape(AnnotationTool tool, AnnotationStyle style, PointF p)
    {
        AnnotationShape? shape = tool switch
        {
            AnnotationTool.Rectangle => new RectangleShape { Rect = new RectangleF(p, SizeF.Empty) },
            AnnotationTool.Ellipse => new EllipseShape { Rect = new RectangleF(p, SizeF.Empty) },
            AnnotationTool.Line => new LineShape { Points = new List<PointF> { p, p } },
            AnnotationTool.Arrow => new ArrowShape { Start = p, End = p },
            AnnotationTool.Pencil => new PencilShape(),
            AnnotationTool.Highlighter => new HighlighterShape(),
            AnnotationTool.Mosaic => new MosaicShape { Rect = new RectangleF(p, SizeF.Empty) },
            AnnotationTool.Blur => new BlurShape { Rect = new RectangleF(p, SizeF.Empty) },
            AnnotationTool.Eraser => new EraserShape { Width = style.EraserWidth },
            _ => null,
        };
        if (shape is not null)
            shape.Style = style;
        return shape;
    }

    private void UpdateDraw(PointF p, bool shift)
    {
        switch (_liveShape)
        {
            case BoxShape box:
                box.Rect = shift
                    ? AnnotationGeometry.ConstrainSquare(_drawStart, p)
                    : AnnotationGeometry.NormalizeRect(_drawStart, p);
                break;
            case RasterShape raster:
                raster.Rect = shift
                    ? AnnotationGeometry.ConstrainSquare(_drawStart, p)
                    : AnnotationGeometry.NormalizeRect(_drawStart, p);
                break;
            case LineShape line when line.Points.Count >= 2:
                line.Points[1] = AnnotationGeometry.ConstrainLine(line.Points[0], p, shift);
                break;
            case ArrowShape arrow:
                arrow.End = AnnotationGeometry.ConstrainLine(arrow.Start, p, shift);
                break;
            case PencilShape pencil:
                if (AnnotationGeometry.Distance(_lastStrokePoint, p) >= 0.75f)
                {
                    pencil.Points.Add(p);
                    _lastStrokePoint = p;
                }
                break;
            case HighlighterShape highlighter:
                AppendHighlighterPoint(highlighter, p);
                break;
            case EraserShape eraser:
                if (AnnotationGeometry.Distance(_lastStrokePoint, p) >= 1f)
                {
                    eraser.Points.Add(p);
                    _lastStrokePoint = p;
                }
                break;
        }
    }

    private void AppendHighlighterPoint(HighlighterShape highlighter, PointF p)
    {
        float distance = AnnotationGeometry.Distance(_lastStrokePoint, p);
        if (distance < 1.5f)
            return;

        DateTime now = DateTime.UtcNow;
        double elapsedMs = Math.Max(1.0, (now - _lastHighlighterTime).TotalMilliseconds);
        float speed = (float)(distance / elapsedMs);
        // 绘制越快笔迹越细，越慢越宽，模拟荧光笔压感。
        float factor = 1.3f - 0.8f * Math.Clamp(speed / 1.5f, 0f, 1f);
        highlighter.AddPoint(p, _highlighterBaseWidth * factor);
        _lastStrokePoint = p;
        _lastHighlighterTime = now;
    }

    private void FinishDraw()
    {
        AnnotationShape? shape = _liveShape;
        _interaction = Interaction.None;
        _liveShape = null;
        Capture = false;
        if (shape is not null && IsValidShape(shape))
        {
            _editor.AddShape(shape);
            NotifyStateChanged();
        }
        Invalidate();
    }

    private static bool IsValidShape(AnnotationShape shape) => shape switch
    {
        RasterShape raster => raster.Rect.Width >= 4f && raster.Rect.Height >= 4f,
        BoxShape box => box.Rect.Width >= 2f && box.Rect.Height >= 2f,
        ArrowShape arrow => AnnotationGeometry.Distance(arrow.Start, arrow.End) >= 4f,
        LineShape line => line.Points.Count >= 2
            && AnnotationGeometry.Distance(line.Points[0], line.Points[^1]) >= 2f,
        PencilShape pencil => pencil.Points.Count >= 1,
        HighlighterShape highlighter => highlighter.Points.Count >= 1,
        EraserShape eraser => eraser.Points.Count >= 1,
        _ => false,
    };

    private void PolylineMouseDown(Forms.MouseEventArgs e, PointF p)
    {
        bool shift = (Control.ModifierKeys & Forms.Keys.Shift) == Forms.Keys.Shift;

        if (_interaction == Interaction.Polyline && _liveShape is LineShape line)
        {
            UpdatePolyline(p, shift);
            if (e.Clicks >= 2)
            {
                FinishPolyline();
                return;
            }
            PointF lastVertex = line.Points[^2];
            PointF current = line.Points[^1];
            if (AnnotationGeometry.Distance(lastVertex, current) < 3f)
                return;
            // 把当前跟随点固化为顶点，并追加一个新的跟随点。
            line.Points.Add(current);
            Invalidate();
            return;
        }

        _liveShape = new LineShape
        {
            Style = _editor.Style.Clone(),
            Points = new List<PointF> { p, p },
        };
        _interaction = Interaction.Polyline;
        Capture = true;
        Invalidate();
    }

    private void UpdatePolyline(PointF p, bool shift)
    {
        if (_liveShape is not LineShape line || line.Points.Count < 2)
            return;
        PointF anchor = line.Points[^2];
        line.Points[^1] = AnnotationGeometry.ConstrainLine(anchor, p, shift);
    }

    private void FinishPolyline()
    {
        AnnotationShape? shape = _liveShape;
        _interaction = Interaction.None;
        _liveShape = null;
        Capture = false;
        if (shape is LineShape line && line.Points.Count >= 3)
        {
            var committed = line.Points.GetRange(0, line.Points.Count - 1);
            float length = 0f;
            for (int i = 1; i < committed.Count; i++)
                length += AnnotationGeometry.Distance(committed[i - 1], committed[i]);
            if (committed.Count >= 2 && length >= 2f)
            {
                line.Points = committed;
                _editor.AddShape(line);
                NotifyStateChanged();
            }
        }
        Invalidate();
    }

    // ───────────────────────── 文字工具 ─────────────────────────

    private void BeginText(PointF p)
    {
        if (_image is null || _textBox is not null)
            return;

        AnnotationStyle style = _editor.Style.Clone();
        Font font = TextShape.CreateFont(style);
        _textStyle = style;
        _textOrigin = p;
        _textWidth = Math.Max(160, (int)Math.Ceiling(style.FontSize * 14f));
        _textFont = font;

        var box = new Forms.TextBox
        {
            Multiline = true,
            WordWrap = true,
            BorderStyle = Forms.BorderStyle.None,
            AcceptsReturn = true,
            ScrollBars = Forms.ScrollBars.None,
            ShortcutsEnabled = true,
            BackColor = Color.FromArgb(20, 21, 26),
            ForeColor = style.Color,
            Font = font,
            Width = _textWidth,
            Height = Math.Max(24, (int)Math.Ceiling(style.FontSize * 1.6f)),
            Location = new Point((int)Math.Round(p.X), (int)Math.Round(p.Y - _scrollY)),
            Text = string.Empty,
        };
        box.TextChanged += OnTextBoxTextChanged;
        box.KeyDown += OnTextBoxKeyDown;
        box.MouseDown += OnTextBoxMouseDown;
        box.Leave += OnTextBoxLeave;

        _textBox = box;
        Controls.Add(box);
        box.Focus();
        ResizeTextBox();
    }

    private void OnTextBoxTextChanged(object? sender, EventArgs e) => ResizeTextBox();

    private void OnTextBoxKeyDown(object? sender, Forms.KeyEventArgs e)
    {
        if (e.KeyCode == Forms.Keys.Escape || (e.Control && e.KeyCode == Forms.Keys.Enter))
        {
            CommitText();
            // 文字输入框内的 Esc 只结束输入，不再传给全局 Esc（避免结束整个截图）。
            SuppressGlobalEscape();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    private void OnTextBoxMouseDown(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Right)
            CommitText();
    }

    private void OnTextBoxLeave(object? sender, EventArgs e)
    {
        if (!_committingText && _textBox != null)
            CommitText();
    }

    private void ResizeTextBox()
    {
        if (_textBox is null)
            return;
        int innerWidth = Math.Max(20, _textWidth - 8);
        string sample = _textBox.Text.Length == 0 ? " " : _textBox.Text;
        Size measured = Forms.TextRenderer.MeasureText(
            sample,
            _textBox.Font,
            new Size(innerWidth, int.MaxValue),
            Forms.TextFormatFlags.WordBreak | Forms.TextFormatFlags.TextBoxControl | Forms.TextFormatFlags.NoPadding);
        int height = Math.Max(_textBox.Font.Height + 8, measured.Height + 10);
        _textBox.Height = Math.Min(Math.Max(24, height), 800);
    }

    private void UpdateTextBoxPosition()
    {
        if (_textBox is null)
            return;
        _textBox.Location = new Point(
            (int)Math.Round(_textOrigin.X),
            (int)Math.Round(_textOrigin.Y - _scrollY));
    }

    private void CommitText()
    {
        if (_textBox is null || _committingText)
            return;

        _committingText = true;
        Forms.TextBox box = _textBox;
        AnnotationStyle? style = _textStyle;
        PointF origin = _textOrigin;
        int width = _textWidth;
        _textBox = null;
        _textStyle = null;

        string text = box.Text;
        box.TextChanged -= OnTextBoxTextChanged;
        box.KeyDown -= OnTextBoxKeyDown;
        box.MouseDown -= OnTextBoxMouseDown;
        box.Leave -= OnTextBoxLeave;
        Controls.Remove(box);
        box.Dispose();
        _textFont?.Dispose();
        _textFont = null;
        _committingText = false;

        if (!string.IsNullOrWhiteSpace(text) && style is not null && _image is not null)
        {
            using Graphics g = CreateGraphics();
            SizeF size = TextShape.Measure(g, text, style, width);
            var shape = new TextShape
            {
                Text = text,
                Rect = new RectangleF(origin.X, origin.Y, size.Width, size.Height),
                Style = style,
            };
            _editor.AddShape(shape);
            NotifyStateChanged();
        }
        Invalidate();
    }

    private void ResizeTextShape(TextShape shape)
    {
        using Graphics g = CreateGraphics();
        SizeF size = TextShape.Measure(g, shape.Text, shape.Style, Math.Max(40f, shape.Rect.Width));
        shape.Rect = new RectangleF(shape.Rect.X, shape.Rect.Y, shape.Rect.Width, size.Height);
    }

    // ───────────────────────── 右键菜单 ─────────────────────────

    private void HandleRightClick(Point clientLocation)
    {
        if (_interaction == Interaction.Polyline)
        {
            FinishPolyline();
            return;
        }
        if (_interaction != Interaction.None)
        {
            CancelInteraction();
            Invalidate();
            return;
        }

        PointF p = ToImage(clientLocation);
        AnnotationShape? hit = _editor.FindAt(p, 6f);
        if (hit is null)
        {
            if (_editor.Selected is not null)
            {
                _editor.Select(null);
                NotifyStateChanged();
                Invalidate();
            }
            return;
        }

        if (!ReferenceEquals(_editor.Selected, hit))
        {
            _editor.Select(hit);
            NotifyStateChanged();
            Invalidate();
        }
        ShowShapeContextMenu(hit, clientLocation);
    }

    private void ShowShapeContextMenu(AnnotationShape shape, Point clientLocation)
    {
        CloseContextMenu();

        var menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Microsoft YaHei UI", 9f),
        };

        var colorMenu = new Forms.ToolStripMenuItem("颜色");
        foreach ((string name, Color color) in AnnotationPalette.Presets)
        {
            Color chosen = color;
            var item = new Forms.ToolStripMenuItem(name)
            {
                Checked = ColorsNear(shape.Style.Color, chosen),
            };
            item.Click += (_, _) => ChangeSelected(s => s.Style.Color = chosen);
            colorMenu.DropDownItems.Add(item);
        }
        colorMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        var custom = new Forms.ToolStripMenuItem("自定义...");
        custom.Click += (_, _) => PickCustomColor(shape);
        colorMenu.DropDownItems.Add(custom);
        menu.Items.Add(colorMenu);

        if (shape is TextShape)
        {
            var sizeMenu = new Forms.ToolStripMenuItem("字号");
            foreach (float fontSize in new[] { 14f, 18f, 24f, 32f })
            {
                float size = fontSize;
                var item = new Forms.ToolStripMenuItem($"{size:0} px")
                {
                    Checked = Math.Abs(shape.Style.FontSize - size) < 0.01f,
                };
                item.Click += (_, _) => ChangeSelected(s =>
                {
                    s.Style.FontSize = size;
                    if (s is TextShape ts)
                        ResizeTextShape(ts);
                });
                sizeMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(sizeMenu);
        }
        else
        {
            var thicknessMenu = new Forms.ToolStripMenuItem("粗细");
            foreach ((string name, float thickness) in new[]
                     {
                         ("细 2px", 2f), ("中 4px", 4f), ("粗 6px", 6f), ("特粗 10px", 10f), ("超粗 16px", 16f),
                     })
            {
                float value = thickness;
                var item = new Forms.ToolStripMenuItem(name)
                {
                    Checked = Math.Abs(shape.Style.Thickness - value) < 0.01f,
                };
                item.Click += (_, _) => ChangeSelected(s => s.Style.Thickness = value);
                thicknessMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(thicknessMenu);
        }

        menu.Items.Add(new Forms.ToolStripSeparator());
        var deleteItem = new Forms.ToolStripMenuItem("删除");
        deleteItem.Click += (_, _) => DeleteSelected();
        menu.Items.Add(deleteItem);

        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_contextMenu, menu))
                _contextMenu = null;
        };

        _contextMenu = menu;
        menu.Show(this, clientLocation);
    }

    private void PickCustomColor(AnnotationShape shape)
    {
        using var dialog = new Forms.ColorDialog
        {
            Color = shape.Style.Color,
            FullOpen = true,
        };
        if (dialog.ShowDialog(this) == Forms.DialogResult.OK)
            ChangeSelected(s => s.Style.Color = dialog.Color);
    }

    private void CloseContextMenu()
    {
        if (_contextMenu is null)
            return;
        Forms.ContextMenuStrip menu = _contextMenu;
        _contextMenu = null;
        menu.Close();
    }

    private void ChangeSelected(Action<AnnotationShape> change)
    {
        if (_editor.Selected is not { } shape)
            return;
        AnnotationShape after = shape.Clone();
        change(after);
        _editor.ReplaceShape(shape, after);
        NotifyStateChanged();
        Invalidate();
    }

    private void DeleteSelected()
    {
        if (_editor.Selected is not { } selected)
            return;
        _editor.RemoveShape(selected);
        NotifyStateChanged();
        Invalidate();
    }

    private bool NudgeSelected(int dx, int dy)
    {
        if (_editor.Selected is not { } selected)
            return false;
        AnnotationShape after = selected.Clone();
        after.Translate(dx, dy);
        _editor.ReplaceShape(selected, after);
        NotifyStateChanged();
        Invalidate();
        return true;
    }

    private static bool ColorsNear(Color a, Color b) =>
        Math.Abs(a.R - b.R) < 3 && Math.Abs(a.G - b.G) < 3 && Math.Abs(a.B - b.B) < 3;

    private static void CopyStyle(AnnotationStyle source, AnnotationStyle target)
    {
        target.Color = source.Color;
        target.Thickness = source.Thickness;
        target.Filled = source.Filled;
        target.Rounded = source.Rounded;
        target.Dashed = source.Dashed;
        target.ArrowHead = source.ArrowHead;
        target.ArrowHeadSize = source.ArrowHeadSize;
        target.FontFamily = source.FontFamily;
        target.FontSize = source.FontSize;
        target.TextBackground = source.TextBackground;
        target.MosaicBlock = source.MosaicBlock;
        target.BlurRadius = source.BlurRadius;
        target.EraserWidth = source.EraserWidth;
    }

    // ───────────────────────── 通用状态 / 工具 ─────────────────────────

    private PointF ToImage(Point client) => new PointF(client.X, client.Y + _scrollY);

    private void ScrollTo(int y)
    {
        int max = Math.Max(0, (_image?.Height ?? 0) - ClientSize.Height);
        y = Math.Clamp(y, 0, max);
        if (y == _scrollY)
            return;
        _scrollY = y;
        UpdateTextBoxPosition();
        Invalidate();
    }

    private void CancelInteraction()
    {
        if (_interaction is Interaction.Move or Interaction.Resize
            && _liveShape is not null && _editBefore is not null)
        {
            AnnotationShape working = _liveShape;
            AnnotationShape snapshot = _editBefore;
            _editor.SetHidden(null);
            _editor.RevertShape(working, snapshot);
        }
        _interaction = Interaction.None;
        _liveShape = null;
        _editBefore = null;
        _resizeHandle = -1;
        Capture = false;
    }

    private void UpdateCursor()
    {
        if (_colorPicking)
        {
            Cursor = Forms.Cursors.Cross;
            return;
        }
        Cursor = _tool switch
        {
            AnnotationTool.Select => Forms.Cursors.SizeAll,
            AnnotationTool.Text => Forms.Cursors.IBeam,
            _ => Forms.Cursors.Cross,
        };
    }

    private void NotifyStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    private void EndDrag()
    {
        _dragging = false;
        Capture = false;
        DragPositionChanged?.Invoke(this, _screenRect);
    }

    // ───────────────────────── 取色 ─────────────────────────

    private void DrawPickOverlay(Graphics g)
    {
        float s = (float)(_scale <= 0 ? 1.0 : _scale);
        float cardW = 184f * s;
        float cardH = 232f * s;
        float cursorX = _cursorScreenX - _screenRect.X;
        float cursorY = _cursorScreenY - _screenRect.Y;
        float x = cursorX + 24f * s;
        float y = cursorY + 24f * s;
        if (x + cardW > ClientSize.Width - 8f * s)
            x = cursorX - cardW - 24f * s;
        if (y + cardH > ClientSize.Height - 8f * s)
            y = cursorY - cardH - 24f * s;
        x = Math.Clamp(x, 8f * s, Math.Max(8f * s, ClientSize.Width - cardW - 8f * s));
        y = Math.Clamp(y, 8f * s, Math.Max(8f * s, ClientSize.Height - cardH - 8f * s));

        var cardRect = new RectangleF(x, y, cardW, cardH);
        using (var shadowPath = RegionSelectorWindow.RoundedRect(
            new RectangleF(x + 3f * s, y + 4f * s, cardW, cardH), 12f * s))
        using (var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
        {
            g.FillPath(shadow, shadowPath);
        }
        using (var cardPath = RegionSelectorWindow.RoundedRect(cardRect, 12f * s))
        using (var cardBg = new SolidBrush(Color.FromArgb(0xF2, 0x14, 0x14, 0x18)))
        using (var cardBorder = new Pen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.FillPath(cardBg, cardPath);
            g.DrawPath(cardBorder, cardPath);
        }

        const float pad = 8f;
        float magSize = 152f * s;
        float magX = x + (cardW - magSize) / 2f;
        float magY = y + pad * s;
        var magRect = new RectangleF(magX, magY, magSize, magSize);
        using (var magPath = RegionSelectorWindow.RoundedRect(magRect, 8f * s))
        using (var magBg = new SolidBrush(Color.FromArgb(0xFF, 0x0A, 0x0A, 0x0A)))
        using (var magBorder = new Pen(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.FillPath(magBg, magPath);
            g.DrawPath(magBorder, magPath);
        }

        DrawMagnifier(g, magRect);

        // 中心十字线与当前像素框
        using (var linePen = new Pen(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.DrawLine(linePen, magRect.X + magRect.Width / 2f, magRect.Y, magRect.X + magRect.Width / 2f, magRect.Bottom);
            g.DrawLine(linePen, magRect.X, magRect.Y + magRect.Height / 2f, magRect.Right, magRect.Y + magRect.Height / 2f);
        }
        float cell = magSize / GridSize;
        var centerRect = new RectangleF(
            magRect.X + SampleRadius * cell,
            magRect.Y + SampleRadius * cell,
            cell, cell);
        using (var centerPen = new Pen(Color.FromArgb(0xFF, 0xFF, 0xD1, 0x66), 1.5f * s))
        {
            g.DrawRectangle(centerPen, centerRect.X, centerRect.Y, centerRect.Width, centerRect.Height);
        }

        // 色块 + 色值 + 提示
        float contentX = x + pad * s;
        float contentW = cardW - pad * 2 * s;
        float rowTop = magY + magSize + 8f * s;
        float swatchSize = 28f * s;
        var swatchRect = new RectangleF(contentX, rowTop + 2f * s, swatchSize, swatchSize);
        using (var swatchPath = RegionSelectorWindow.RoundedRect(swatchRect, 7f * s))
        using (var swatchBrush = new SolidBrush(Color.FromArgb(_red, _green, _blue)))
        using (var swatchBorder = new Pen(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF), 1f))
        {
            g.FillPath(swatchBrush, swatchPath);
            g.DrawPath(swatchBorder, swatchPath);
        }

        float textX = contentX + 36f * s;
        float textW = Math.Max(1f, contentW - 36f * s);
        string value = !_cursorInside
            ? "—"
            : _copiedFlash
                ? $"已复制 {FormatColor(_red, _green, _blue, _useHex)}"
                : FormatColor(_red, _green, _blue, _useHex);
        using (var valueFont = new Font("Consolas", 14f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var valueBrush = new SolidBrush(Color.White))
        {
            g.DrawString(value, valueFont, valueBrush,
                new RectangleF(textX, rowTop, textW, 22f * s),
                new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
        }

        string hint = !_cursorInside
            ? "移到预览图内取色 · Esc 退出"
            : _useHex
                ? "点击/C 复制 · Shift→RGB · Esc 退出"
                : "点击/C 复制 · Shift→HEX · Esc 退出";
        using (var hintFont = new Font("Microsoft YaHei UI", 10.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var hintBrush = new SolidBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)))
        {
            g.DrawString(hint, hintFont, hintBrush,
                new RectangleF(textX, rowTop + 22f * s, textW, 36f * s));
        }
    }

    private void DrawMagnifier(Graphics g, RectangleF magRect)
    {
        if (_image is null)
            return;

        int sourceWidth = _image.Width;
        int sourceHeight = _image.Height;
        int cx = Math.Clamp(_cursorX, SampleRadius, Math.Max(SampleRadius, sourceWidth - 1 - SampleRadius));
        int cy = Math.Clamp(_cursorY, SampleRadius, Math.Max(SampleRadius, sourceHeight - 1 - SampleRadius));
        int left = cx - SampleRadius;
        int top = cy - SampleRadius;
        left = Math.Clamp(left, 0, Math.Max(0, sourceWidth - GridSize));
        top = Math.Clamp(top, 0, Math.Max(0, sourceHeight - GridSize));

        int readW = Math.Min(GridSize, sourceWidth - left);
        int readH = Math.Min(GridSize, sourceHeight - top);
        var pixels = new byte[GridSize * GridSize * 4];
        try
        {
            var rect = new Rectangle(left, top, readW, readH);
            BitmapData data = _image.LockBits(rect, ImageLockMode.ReadOnly, _image.PixelFormat);
            try
            {
                int stride = readW * 4;
                var row = new byte[stride];
                for (int rowIndex = 0; rowIndex < readH; rowIndex++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, rowIndex * data.Stride), row, 0, stride);
                    Buffer.BlockCopy(row, 0, pixels, rowIndex * GridSize * 4, stride);
                }
            }
            finally
            {
                _image.UnlockBits(data);
            }
        }
        catch
        {
            return;
        }

        float cell = magRect.Width / GridSize;
        for (int gy = 0; gy < GridSize; gy++)
        {
            for (int gx = 0; gx < GridSize; gx++)
            {
                int offset = (gy * GridSize + gx) * 4;
                byte b = pixels[offset];
                byte green = pixels[offset + 1];
                byte r = pixels[offset + 2];
                using var brush = new SolidBrush(Color.FromArgb(r, green, b));
                g.FillRectangle(brush, magRect.X + gx * cell, magRect.Y + gy * cell, cell + 1f, cell + 1f);
            }
        }

        // 格线：轻微压暗，和每个像素格区分开
        using var gridPen = new Pen(Color.FromArgb(36, 0, 0, 0), 1f);
        for (int i = 1; i < GridSize; i++)
        {
            float pos = magRect.X + i * cell;
            g.DrawLine(gridPen, pos, magRect.Y, pos, magRect.Bottom);
            pos = magRect.Y + i * cell;
            g.DrawLine(gridPen, magRect.X, pos, magRect.Right, pos);
        }
    }

    private void UpdateSampleFromScreen(int screenX, int screenY)
    {
        if (_image is null)
            return;

        _cursorScreenX = screenX;
        _cursorScreenY = screenY;
        int rawX = screenX - _screenRect.X;
        int rawY = screenY - _screenRect.Y + _scrollY;
        _cursorInside = rawX >= 0 && rawY >= 0
            && rawX < _image.Width && rawY < _image.Height;
        _cursorX = Math.Clamp(rawX, 0, Math.Max(0, _image.Width - 1));
        _cursorY = Math.Clamp(rawY, 0, Math.Max(0, _image.Height - 1));
        RefreshSample();
    }

    private void Nudge(int dx, int dy)
    {
        if (_image is null)
            return;

        _cursorX = Math.Clamp(_cursorX + dx, 0, Math.Max(0, _image.Width - 1));
        _cursorY = Math.Clamp(_cursorY + dy, 0, Math.Max(0, _image.Height - 1));
        _cursorInside = true;
        _cursorScreenX = _screenRect.X + _cursorX;
        _cursorScreenY = _screenRect.Y + _cursorY - _scrollY;
        RefreshSample();
    }

    private void RefreshSample()
    {
        if (_image is null)
            return;
        Color color = _image.GetPixel(_cursorX, _cursorY);
        _red = color.R;
        _green = color.G;
        _blue = color.B;
        Invalidate();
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
        Invalidate();
        _flashTimer.Stop();
        _flashTimer.Start();
        ColorCopied?.Invoke(this, value);
    }

    private static string FormatColor(byte r, byte g, byte b, bool hex) =>
        hex ? $"#{r:X2}{g:X2}{b:X2}" : $"RGB({r}, {g}, {b})";

    protected override void OnFormClosed(Forms.FormClosedEventArgs e)
    {
        CloseContextMenu();
        CancelInteraction();
        if (_textBox != null)
        {
            Forms.TextBox box = _textBox;
            _textBox = null;
            box.TextChanged -= OnTextBoxTextChanged;
            box.KeyDown -= OnTextBoxKeyDown;
            box.MouseDown -= OnTextBoxMouseDown;
            box.Leave -= OnTextBoxLeave;
            Controls.Remove(box);
            box.Dispose();
        }
        _textFont?.Dispose();
        _textFont = null;
        _editor.Dispose();
        _flashTimer.Stop();
        _flashTimer.Dispose();
        DragPositionChanged = null;
        ColorCopied = null;
        ColorPickEnded = null;
        StateChanged = null;
        base.OnFormClosed(e);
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
