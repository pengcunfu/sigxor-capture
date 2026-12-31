using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using SigxorCapture.Core;
using SigxorCapture.Services;
using SigxorCapture.Toolkit.Annotation;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Toolkit.Capture;

/// <summary>
/// 截图工具条：深色圆角胶囊 + 线性图标（GDI+ 自绘，不依赖 WPF）。
/// 两行布局：上行是标注工具（选择 / 矩形 / 椭圆 / 直线 / 箭头 / 折线 / 画笔 / 记号笔 / 文字 /
/// 马赛克 / 模糊 / 橡皮）、撤销重做与样式 / 粗细选项；下行是预设色板与 OCR 识别 / 取色 /
/// 复制图片 / 保存 / 完成等动作。支持拖动与瞬时提示文案。
/// </summary>
public sealed class ScreenshotToolbarWindow : Forms.Form
{
    private enum ToolId
    {
        Ocr,
        ColorPick,
        Copy,
        Save,
        Done,
    }

    private enum ButtonKind
    {
        Action,
        Tool,
        Undo,
        Redo,
        Style,
        Thickness,
        ColorSwatch,
        CustomColor,
        Separator,
    }

    private sealed class ToolButton
    {
        public ButtonKind Kind;
        public ToolId? ActionId;
        public AnnotationTool? Tool;
        public Color SwatchColor;
        public string Label = "";
        public string Tooltip = "";
        public bool Accent;
        public bool Primary;
        public RectangleF Bounds;
        public bool IsSeparator => Kind == ButtonKind.Separator;
    }

    private static readonly (AnnotationTool Tool, string Name)[] ToolDefs =
    {
        (AnnotationTool.Select, "选择 / 移动"),
        (AnnotationTool.Rectangle, "矩形框"),
        (AnnotationTool.Ellipse, "椭圆框"),
        (AnnotationTool.Line, "直线"),
        (AnnotationTool.Arrow, "箭头"),
        (AnnotationTool.Polyline, "折线（单击加点，双击/右键/Enter 结束）"),
        (AnnotationTool.Pencil, "画笔"),
        (AnnotationTool.Highlighter, "记号笔（高亮）"),
        (AnnotationTool.Text, "文字"),
        (AnnotationTool.Mosaic, "马赛克"),
        (AnnotationTool.Blur, "高斯模糊"),
        (AnnotationTool.Eraser, "橡皮擦"),
    };

    private static readonly Color SurfaceColor = Color.FromArgb(0x1A, 0x1B, 0x22);
    private static readonly Color PrimaryColor = Color.FromArgb(0xFF, 0x3B, 0x82, 0xF6);
    private static readonly Color PrimaryHoverColor = Color.FromArgb(0xFF, 0x4D, 0x8E, 0xFF);
    private static readonly Color PrimaryPressedColor = Color.FromArgb(0xFF, 0x25, 0x63, 0xEB);
    private static readonly Color AccentColor = Color.FromArgb(0x24, 0x5B, 0x9B, 0xFF);
    private static readonly Color AccentHoverColor = Color.FromArgb(0x38, 0x5B, 0x9B, 0xFF);
    private static readonly Color AccentPressedColor = Color.FromArgb(0x1F, 0x4B, 0x8B, 0xE0);

    private readonly ScreenService _screenService;
    private readonly Forms.Timer _toastTimer;
    private readonly Forms.ToolTip _toolTip;
    private readonly List<ToolButton> _buttons = [];
    private Font? _buttonFont;
    private Font? _boldFont;
    private Font? _statusFont;
    private PixelRect _anchor;
    private string _toastMessage = "";
    private float _scale = 1f;
    private int _hoverIndex = -1;
    private int _pressedIndex = -1;
    private bool _ocrEnabled;
    private bool _colorPickEnabled;
    private bool _copyEnabled = true;
    private bool _saveEnabled = true;
    private bool _doneEnabled = true;
    private bool _layoutDirty = true;
    private RectangleF _statusRect;

    private bool _annotationEnabled = true;
    private AnnotationTool _activeTool = AnnotationTool.Select;
    private AnnotationStyle _style = new();
    private bool _canUndo;
    private bool _canRedo;
    private bool _textActive;
    private Forms.ContextMenuStrip? _openMenu;

    public ScreenshotToolbarWindow(ScreenService screens)
    {
        _screenService = screens;

        AutoScaleMode = Forms.AutoScaleMode.None;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = SurfaceColor;
        DoubleBuffered = true;
        SetStyle(
            Forms.ControlStyles.OptimizedDoubleBuffer
            | Forms.ControlStyles.AllPaintingInWmPaint
            | Forms.ControlStyles.UserPaint
            | Forms.ControlStyles.ResizeRedraw,
            true);

        _toastTimer = new Forms.Timer { Interval = 1800 };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            HideToast();
        };
        _toolTip = new Forms.ToolTip { InitialDelay = 350, ReshowDelay = 120, AutoPopDelay = 4000 };
    }

    public event EventHandler? OcrRequested;
    public event EventHandler? ColorPickRequested;
    public event EventHandler? CopyRequested;
    public event EventHandler? SaveRequested;
    public event EventHandler? DoneRequested;
    public event EventHandler<AnnotationTool>? ToolRequested;
    public event EventHandler? UndoRequested;
    public event EventHandler? RedoRequested;
    public new event EventHandler<AnnotationStyle>? StyleChanged;

    protected override bool ShowWithoutActivation => true;

    public void ShowAt(PixelRect anchor)
    {
        _anchor = anchor;
        _layoutDirty = true;
        ApplyLayout();
        Show();
        Reposition();
    }

    public void MoveNear(PixelRect anchor)
    {
        _anchor = anchor;
        Reposition();
    }

    public void SetOcrEnabled(bool enabled)
    {
        _ocrEnabled = enabled;
        Invalidate();
    }

    public void SetColorPickEnabled(bool enabled)
    {
        _colorPickEnabled = enabled;
        Invalidate();
    }

    /// <summary>同步当前标注工具、样式与撤销状态（由预览窗触发）。</summary>
    public void SetAnnotationState(AnnotationTool tool, AnnotationStyle style, bool canUndo, bool canRedo, bool textActive)
    {
        _activeTool = tool;
        CopyStyle(style, _style);
        _canUndo = canUndo;
        _canRedo = canRedo;
        _textActive = textActive;
        _layoutDirty = true;
        if (IsHandleCreated)
        {
            ApplyLayout();
            Reposition();
            Invalidate();
        }
    }

    public bool CloseOpenMenu()
    {
        if (_openMenu is null)
            return false;
        Forms.ContextMenuStrip menu = _openMenu;
        _openMenu = null;
        menu.Close();
        return true;
    }

    public void ShowToast(string message)
    {
        _toastMessage = message ?? "";
        _layoutDirty = true;
        ApplyLayout();
        Reposition();
        Invalidate();
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        if (_toastMessage.Length == 0)
            return;
        _toastMessage = "";
        _layoutDirty = true;
        ApplyLayout();
        Reposition();
        Invalidate();
    }

    public void SetBusy(string message)
    {
        _ocrEnabled = false;
        _colorPickEnabled = false;
        _copyEnabled = false;
        _saveEnabled = false;
        _doneEnabled = false;
        _annotationEnabled = false;
        CloseOpenMenu();
        ShowToast(message);
        Invalidate();
    }

    public void SetIdle()
    {
        _ocrEnabled = false;
        _colorPickEnabled = false;
        _copyEnabled = true;
        _saveEnabled = true;
        _doneEnabled = true;
        _annotationEnabled = true;
        HideToast();
        Invalidate();
    }

    private bool IsEnabled(ToolId id) => id switch
    {
        ToolId.Ocr => _ocrEnabled,
        ToolId.ColorPick => _colorPickEnabled,
        ToolId.Copy => _copyEnabled,
        ToolId.Save => _saveEnabled,
        ToolId.Done => _doneEnabled,
        _ => false,
    };

    private bool CanOpenStyleMenu() => _activeTool is not (AnnotationTool.Pencil or AnnotationTool.Highlighter);

    private bool IsButtonEnabled(ToolButton button) => button.Kind switch
    {
        ButtonKind.Action => button.ActionId is { } id && IsEnabled(id),
        ButtonKind.Tool => _annotationEnabled,
        ButtonKind.Undo => _annotationEnabled && _canUndo,
        ButtonKind.Redo => _annotationEnabled && _canRedo,
        ButtonKind.Style => _annotationEnabled && CanOpenStyleMenu(),
        ButtonKind.Thickness => _annotationEnabled,
        ButtonKind.ColorSwatch or ButtonKind.CustomColor => _annotationEnabled,
        _ => false,
    };

    private bool IsButtonChecked(ToolButton button) => button.Kind switch
    {
        ButtonKind.Tool => button.Tool == _activeTool,
        ButtonKind.ColorSwatch => ColorsNear(button.SwatchColor, _style.Color),
        _ => false,
    };

    private void EnsureFonts(float scale)
    {
        if (_buttonFont is not null && Math.Abs(_scale - scale) < 0.001f)
            return;

        _buttonFont?.Dispose();
        _boldFont?.Dispose();
        _statusFont?.Dispose();
        _scale = scale;
        _buttonFont = new Font("Microsoft YaHei UI", 12.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        _boldFont = new Font("Microsoft YaHei UI", 12.5f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _statusFont = new Font("Microsoft YaHei UI", 11f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    private void ApplyLayout()
    {
        double rawScale = _anchor.Width > 0 && _anchor.Height > 0
            ? _screenService.GetScaleForPoint(_anchor.X + _anchor.Width / 2, _anchor.Y + _anchor.Height / 2)
            : 1.0;
        float s = (float)(rawScale > 0 ? rawScale : 1.0);
        EnsureFonts(s);
        _layoutDirty = false;
        _buttons.Clear();

        const float pad = 6f;
        const float buttonHeight = 30f;
        const float gap = 2f;
        const float iconButton = 32f;
        const float separatorWidth = 9f;
        const float rowGap = 4f;

        float y1 = pad * s;
        float x = pad * s;

        void AddButton(ToolButton button, float width)
        {
            button.Bounds = new RectangleF(x, y1, width * s, buttonHeight * s);
            _buttons.Add(button);
            x += width * s + gap * s;
        }

        void AddSeparator()
        {
            var button = new ToolButton { Kind = ButtonKind.Separator };
            button.Bounds = new RectangleF(x, y1, separatorWidth * s, buttonHeight * s);
            _buttons.Add(button);
            x += separatorWidth * s;
        }

        // 上行：标注工具
        foreach ((AnnotationTool tool, string name) in ToolDefs)
        {
            AddButton(new ToolButton
            {
                Kind = ButtonKind.Tool,
                Tool = tool,
                Tooltip = name,
            }, iconButton);
        }

        AddSeparator();
        AddButton(new ToolButton { Kind = ButtonKind.Undo, Tooltip = "撤销 (Ctrl+Z)" }, iconButton);
        AddButton(new ToolButton { Kind = ButtonKind.Redo, Tooltip = "重做 (Ctrl+Y / Ctrl+Shift+Z)" }, iconButton);
        AddSeparator();
        AddButton(new ToolButton
        {
            Kind = ButtonKind.Style,
            Label = "样式",
            Tooltip = "当前工具的样式选项",
        }, MeasureLabelButton("样式", s, 10f));
        string thicknessLabel = _textActive ? "字号" : "粗细";
        AddButton(new ToolButton
        {
            Kind = ButtonKind.Thickness,
            Label = thicknessLabel,
            Tooltip = _textActive ? "文字字号" : "画笔 / 边框粗细",
        }, MeasureLabelButton(thicknessLabel, s, 10f));

        float row1Width = x - gap * s + pad * s;

        // 下行：色板 + 动作按钮
        float y2 = pad * s + buttonHeight * s + rowGap * s;
        y1 = y2;
        x = pad * s;

        foreach ((string name, Color color) in AnnotationPalette.Presets)
        {
            AddButton(new ToolButton
            {
                Kind = ButtonKind.ColorSwatch,
                SwatchColor = color,
                Tooltip = name,
            }, 26f);
        }

        AddButton(new ToolButton { Kind = ButtonKind.CustomColor, Tooltip = "自定义颜色..." }, 30f);
        AddSeparator();

        AddButton(new ToolButton { Kind = ButtonKind.Action, ActionId = ToolId.Ocr, Label = "OCR 识别", Accent = true }, MeasureActionButton("OCR 识别", s, 10f));
        AddButton(new ToolButton { Kind = ButtonKind.Action, ActionId = ToolId.ColorPick, Label = "取色" }, MeasureActionButton("取色", s, 10f));
        AddSeparator();
        AddButton(new ToolButton { Kind = ButtonKind.Action, ActionId = ToolId.Copy, Label = "复制图片" }, MeasureActionButton("复制图片", s, 10f));
        AddButton(new ToolButton { Kind = ButtonKind.Action, ActionId = ToolId.Save, Label = "保存" }, MeasureActionButton("保存", s, 10f));
        AddSeparator();
        AddButton(new ToolButton { Kind = ButtonKind.Action, ActionId = ToolId.Done, Label = "完成", Primary = true }, MeasureActionButton("完成", s, 12f));

        float row2Width = x - gap * s + pad * s;

        float surfacePad = 6f * s;
        float totalWidth = Math.Max(row1Width, row2Width);
        float statusHeight = 0;
        if (_toastMessage.Length > 0)
        {
            int statusTextWidth = Forms.TextRenderer.MeasureText(_toastMessage, _statusFont!).Width;
            statusHeight = 4f * s + _statusFont!.GetHeight() + 2f * s;
            totalWidth = Math.Max(totalWidth, statusTextWidth + 16f * s);
        }
        float totalHeight = pad * s + buttonHeight * s + rowGap * s + buttonHeight * s + statusHeight + surfacePad;

        var desired = new Size((int)Math.Ceiling(totalWidth), (int)Math.Ceiling(totalHeight));
        if (ClientSize != desired)
            ClientSize = desired;

        _statusRect = new RectangleF(
            surfacePad,
            y2 + buttonHeight * s + 2f * s,
            Math.Max(1, desired.Width - surfacePad * 2),
            Math.Max(1, statusHeight));

        UpdateRegion(desired, 14f * s);
    }

    private float MeasureLabelButton(string label, float s, float hPad)
    {
        Size textSize = Forms.TextRenderer.MeasureText(label, _buttonFont!);
        return hPad * 2 + 16f + 5f + textSize.Width / s;
    }

    private float MeasureActionButton(string label, float s, float hPad)
    {
        Size textSize = Forms.TextRenderer.MeasureText(label, _buttonFont!);
        return hPad * 2 + 16f + 6f + textSize.Width / s;
    }

    private void UpdateRegion(Size size, float radius)
    {
        if (size.Width <= 0 || size.Height <= 0)
            return;
        using GraphicsPath path = RegionSelectorWindow.RoundedRect(
            new RectangleF(0, 0, size.Width, size.Height), radius);
        Region?.Dispose();
        Region = new Region(path);
    }

    private void Reposition()
    {
        if (!Visible)
            return;

        int width = ClientSize.Width;
        int height = ClientSize.Height;
        if (width <= 0) width = 360;
        if (height <= 0) height = 56;
        Forms.Screen? screen = _screenService.GetScreenForRect(_anchor);
        PixelRect area = screen is null
            ? new PixelRect(0, 0, 1920, 1080)
            : _screenService.GetWorkingArea(screen);
        PixelRect placed = PixelRect.PlaceNear(_anchor, area, width, height, gap: 10);
        WindowPlacement.SetPhysicalBounds(Handle, placed);
    }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_layoutDirty)
            ApplyLayout();

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using (var background = new SolidBrush(SurfaceColor))
        {
            g.FillRectangle(background, ClientRectangle);
        }

        float s = _scale;
        for (int i = 0; i < _buttons.Count; i++)
        {
            ToolButton button = _buttons[i];
            if (button.IsSeparator)
            {
                float lineX = button.Bounds.X + button.Bounds.Width / 2f;
                using var sepPen = new Pen(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF), 1f);
                g.DrawLine(sepPen, lineX, button.Bounds.Y + 6f * s, lineX, button.Bounds.Bottom - 6f * s);
                continue;
            }

            if (button.Kind == ButtonKind.ColorSwatch)
            {
                DrawSwatch(g, button, i, s);
                continue;
            }

            bool enabled = IsButtonEnabled(button);
            bool hover = enabled && i == _hoverIndex;
            bool pressed = enabled && i == _pressedIndex;
            bool isChecked = enabled && IsButtonChecked(button);
            Color backgroundUnder = FillButton(g, button, enabled, hover, pressed, isChecked, s);

            Color foreground = button.Primary
                ? Color.White
                : button.Accent
                    ? (hover && enabled ? Color.White : Color.FromArgb(0xDC, 0xEA, 0xFF))
                    : Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF);
            if (!enabled)
                foreground = Blend(foreground, backgroundUnder, 0.42f);

            switch (button.Kind)
            {
                case ButtonKind.Action:
                case ButtonKind.Style:
                case ButtonKind.Thickness:
                {
                    float hPad = (button.Primary ? 12f : 10f) * s;
                    var iconRect = new RectangleF(
                        button.Bounds.X + hPad,
                        button.Bounds.Y + (button.Bounds.Height - 16f * s) / 2f,
                        16f * s, 16f * s);
                    DrawGlyph(g, button, iconRect, foreground, s);

                    Font font = button.Accent || button.Primary ? _boldFont! : _buttonFont!;
                    var textRect = new RectangleF(
                        iconRect.Right + 6f * s,
                        button.Bounds.Y,
                        button.Bounds.Right - iconRect.Right - 6f * s - hPad,
                        button.Bounds.Height);
                    var flags = Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.Left
                        | Forms.TextFormatFlags.NoPadding | Forms.TextFormatFlags.SingleLine;
                    Forms.TextRenderer.DrawText(
                        g,
                        button.Label,
                        font,
                        Rectangle.Round(textRect),
                        foreground,
                        flags);
                    break;
                }
                default:
                {
                    float iconSize = 16f * s;
                    var iconRect = new RectangleF(
                        button.Bounds.X + (button.Bounds.Width - iconSize) / 2f,
                        button.Bounds.Y + (button.Bounds.Height - iconSize) / 2f,
                        iconSize, iconSize);
                    DrawGlyph(g, button, iconRect, foreground, s);
                    break;
                }
            }
        }

        if (_toastMessage.Length > 0 && _statusFont is not null)
        {
            Forms.TextRenderer.DrawText(
                g,
                _toastMessage,
                _statusFont,
                Rectangle.Round(_statusRect),
                Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF),
                Forms.TextFormatFlags.HorizontalCenter | Forms.TextFormatFlags.VerticalCenter
                | Forms.TextFormatFlags.EndEllipsis | Forms.TextFormatFlags.SingleLine);
        }
    }

    private void DrawSwatch(Graphics g, ToolButton button, int index, float s)
    {
        bool enabled = IsButtonEnabled(button);
        bool hover = enabled && index == _hoverIndex;
        bool pressed = enabled && index == _pressedIndex;
        bool isChecked = enabled && IsButtonChecked(button);

        if (hover || pressed || isChecked)
        {
            Color bg = pressed
                ? Blend(Color.White, SurfaceColor, 0x2E / 255f)
                : isChecked
                    ? Blend(Color.FromArgb(0x5B, 0x9B, 0xFF), SurfaceColor, 0x38 / 255f)
                    : Blend(Color.White, SurfaceColor, 0x1F / 255f);
            using GraphicsPath path = RegionSelectorWindow.RoundedRect(button.Bounds, 8f * s);
            using var brush = new SolidBrush(bg);
            g.FillPath(brush, path);
        }

        float diameter = 15f * s;
        var circle = new RectangleF(
            button.Bounds.X + (button.Bounds.Width - diameter) / 2f,
            button.Bounds.Y + (button.Bounds.Height - diameter) / 2f,
            diameter, diameter);
        Color fill = enabled ? button.SwatchColor : Blend(button.SwatchColor, SurfaceColor, 0.42f);
        using (var brush = new SolidBrush(fill))
        using (var ring = new Pen(isChecked ? Color.White : Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF), isChecked ? 2f * s : 1f))
        {
            g.FillEllipse(brush, circle);
            g.DrawEllipse(ring, circle);
        }
    }

    /// <summary>绘制按钮底色并返回按钮区域最终的不透明近似底色（用于计算禁用态文字色）。</summary>
    private static Color FillButton(
        Graphics g, ToolButton button, bool enabled, bool hover, bool pressed, bool isChecked, float s)
    {
        Color background;
        bool fill = true;
        if (button.Primary)
        {
            Color baseColor = pressed ? PrimaryPressedColor : hover ? PrimaryHoverColor : PrimaryColor;
            background = enabled ? baseColor : Blend(baseColor, SurfaceColor, 0.42f);
        }
        else if (button.Accent)
        {
            Color baseColor = pressed ? AccentPressedColor : hover ? AccentHoverColor : AccentColor;
            // AccentColor 自带低透明度（约 14% 蓝），叠加到深色底上得到不透明近似色。
            background = Blend(Color.FromArgb(0x5B, 0x9B, 0xFF), SurfaceColor, 0x24 / 255f);
            if (pressed)
                background = Blend(Color.FromArgb(0x4B, 0x8B, 0xE0), SurfaceColor, 0x1F / 255f);
            else if (hover)
                background = Blend(Color.FromArgb(0x5B, 0x9B, 0xFF), SurfaceColor, 0x38 / 255f);
            if (!enabled)
                background = Blend(background, SurfaceColor, 0.42f);
        }
        else if (enabled && pressed)
        {
            background = Blend(Color.White, SurfaceColor, 0x2E / 255f);
        }
        else if (enabled && isChecked)
        {
            background = Blend(Color.FromArgb(0x5B, 0x9B, 0xFF), SurfaceColor, 0x38 / 255f);
        }
        else if (enabled && hover)
        {
            background = Blend(Color.White, SurfaceColor, 0x1F / 255f);
        }
        else
        {
            background = SurfaceColor;
            fill = false;
        }

        if (!fill)
            return background;

        using GraphicsPath path = RegionSelectorWindow.RoundedRect(button.Bounds, 8f * s);
        using var brush = new SolidBrush(background);
        g.FillPath(brush, path);
        return background;
    }

    private static Color Blend(Color foreground, Color background, float alpha)
    {
        alpha = Math.Clamp(alpha, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(foreground.R * alpha + background.R * (1 - alpha)),
            (int)Math.Round(foreground.G * alpha + background.G * (1 - alpha)),
            (int)Math.Round(foreground.B * alpha + background.B * (1 - alpha)));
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

    private static void DrawGlyph(Graphics g, ToolButton button, RectangleF r, Color color, float s)
    {
        switch (button.Kind)
        {
            case ButtonKind.Action when button.ActionId is { } actionId:
                DrawActionIcon(g, actionId, r, color, s);
                break;
            case ButtonKind.Tool when button.Tool is { } tool:
                DrawAnnotToolIcon(g, tool, r, color, s);
                break;
            case ButtonKind.Undo:
                DrawUndoRedoIcon(g, r, color, s, redo: false);
                break;
            case ButtonKind.Redo:
                DrawUndoRedoIcon(g, r, color, s, redo: true);
                break;
            case ButtonKind.Style:
                DrawStyleIcon(g, r, color, s);
                break;
            case ButtonKind.Thickness:
                DrawThicknessIcon(g, r, color, s);
                break;
            case ButtonKind.CustomColor:
                DrawColorWheelIcon(g, r, s);
                break;
        }
    }

    private static Pen CreateStrokePen(Color color, float s, float width = 1.5f) => new(color, Math.Max(1f, width * s))
    {
        StartCap = LineCap.Round,
        EndCap = LineCap.Round,
        LineJoin = LineJoin.Round,
    };

    private static void DrawActionIcon(Graphics g, ToolId id, RectangleF r, Color color, float s)
    {
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        float px(float v) => x + v / 16f * w;
        float py(float v) => y + v / 16f * h;
        using Pen pen = CreateStrokePen(color, s);

        switch (id)
        {
            case ToolId.Ocr:
            {
                g.DrawLines(pen, [new PointF(px(2.5f), py(5.5f)), new PointF(px(2.5f), py(3.5f)), new PointF(px(4.5f), py(3f))]);
                g.DrawLines(pen, [new PointF(px(10.5f), py(2.5f)), new PointF(px(12.5f), py(2.5f)), new PointF(px(13.5f), py(3.5f)), new PointF(px(13.5f), py(5.5f))]);
                g.DrawLines(pen, [new PointF(px(13.5f), py(10.5f)), new PointF(px(13.5f), py(12.5f)), new PointF(px(12.5f), py(13.5f)), new PointF(px(10.5f), py(13.5f))]);
                g.DrawLines(pen, [new PointF(px(5.5f), py(13.5f)), new PointF(px(3.5f), py(13.5f)), new PointF(px(2.5f), py(12.5f)), new PointF(px(2.5f), py(10.5f))]);
                g.DrawLine(pen, px(5.5f), py(6.2f), px(10.5f), py(6.2f));
                g.DrawLine(pen, px(8f), py(6.2f), px(8f), py(10.8f));
                break;
            }
            case ToolId.ColorPick:
            {
                g.DrawPolygon(pen,
                [
                    new PointF(px(3f), py(13f)),
                    new PointF(px(4.7f), py(9.7f)),
                    new PointF(px(9.7f), py(4.7f)),
                    new PointF(px(11.2f), py(2.2f)),
                    new PointF(px(13.8f), py(4.8f)),
                    new PointF(px(11.3f), py(6.3f)),
                    new PointF(px(6.3f), py(11.3f)),
                ]);
                g.DrawLine(pen, px(9.7f), py(4.7f), px(11.3f), py(6.3f));
                break;
            }
            case ToolId.Copy:
            {
                g.DrawRectangle(pen, px(3f), py(3f), w * 7.5f / 16f, h * 7.5f / 16f);
                g.DrawRectangle(pen, px(4.5f), py(5.5f), w * 8.5f / 16f, h * 8.5f / 16f);
                break;
            }
            case ToolId.Save:
            {
                g.DrawLine(pen, px(8f), py(2.5f), px(8f), py(10f));
                g.DrawLines(pen, [new PointF(px(5f), py(7.2f)), new PointF(px(8f), py(10.2f)), new PointF(px(11f), py(7.2f))]);
                g.DrawLines(pen, [new PointF(px(2.8f), py(10.8f)), new PointF(px(2.8f), py(12.8f)), new PointF(px(3.7f), py(13.7f)), new PointF(px(12.3f), py(13.7f)), new PointF(px(13.2f), py(12.8f)), new PointF(px(13.2f), py(10.8f))]);
                break;
            }
            case ToolId.Done:
            {
                using var checkPen = CreateStrokePen(color, s, 1.9f);
                g.DrawLines(checkPen, [new PointF(px(3f), py(8.4f)), new PointF(px(6.5f), py(11.9f)), new PointF(px(13f), py(4.6f))]);
                break;
            }
        }
    }

    private static void DrawAnnotToolIcon(Graphics g, AnnotationTool tool, RectangleF r, Color color, float s)
    {
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        float px(float v) => x + v / 16f * w;
        float py(float v) => y + v / 16f * h;
        using Pen pen = CreateStrokePen(color, s);

        switch (tool)
        {
            case AnnotationTool.Select:
            {
                using var fill = new SolidBrush(color);
                g.FillPolygon(fill,
                [
                    new PointF(px(3f), py(2f)),
                    new PointF(px(3f), py(12.4f)),
                    new PointF(px(5.8f), py(9.7f)),
                    new PointF(px(8.3f), py(14f)),
                    new PointF(px(10.2f), py(13f)),
                    new PointF(px(7.7f), py(8.8f)),
                    new PointF(px(11.6f), py(8.8f)),
                ]);
                break;
            }
            case AnnotationTool.Rectangle:
                g.DrawRectangle(pen, px(2.5f), py(3.5f), w * 11f / 16f, h * 9f / 16f);
                break;
            case AnnotationTool.Ellipse:
                g.DrawEllipse(pen, px(2.5f), py(3.5f), w * 11f / 16f, h * 9f / 16f);
                break;
            case AnnotationTool.Line:
                g.DrawLine(pen, px(3f), py(12.5f), px(13f), py(3.5f));
                break;
            case AnnotationTool.Arrow:
                g.DrawLine(pen, px(2.8f), py(13f), px(12.8f), py(3.4f));
                g.DrawLines(pen, [new PointF(px(7.2f), py(3.4f)), new PointF(px(12.8f), py(3.4f)), new PointF(px(12.8f), py(9f))]);
                break;
            case AnnotationTool.Polyline:
                g.DrawLines(pen,
                [
                    new PointF(px(2.2f), py(11.8f)),
                    new PointF(px(5.8f), py(5.6f)),
                    new PointF(px(9.6f), py(9.6f)),
                    new PointF(px(13.8f), py(3.6f)),
                ]);
                break;
            case AnnotationTool.Pencil:
            {
                using var pencilPen = CreateStrokePen(color, s, 1.8f);
                g.DrawLine(pencilPen, px(3f), py(13f), px(11.8f), py(4.2f));
                g.DrawLines(pencilPen, [new PointF(px(3f), py(13f)), new PointF(px(3.4f), py(10.2f)), new PointF(px(5.8f), py(12.6f)), new PointF(px(3f), py(13f))]);
                break;
            }
            case AnnotationTool.Highlighter:
            {
                using var markerPen = CreateStrokePen(color, s, 3.2f);
                g.DrawLine(markerPen, px(4.2f), py(11.8f), px(10.6f), py(5.4f));
                g.DrawLine(pen, px(9.2f), py(3.6f), px(12.4f), py(6.8f));
                break;
            }
            case AnnotationTool.Text:
                g.DrawLine(pen, px(3f), py(4f), px(13f), py(4f));
                g.DrawLine(pen, px(8f), py(4f), px(8f), py(12.8f));
                g.DrawLine(pen, px(5.8f), py(12.8f), px(10.2f), py(12.8f));
                break;
            case AnnotationTool.Mosaic:
            {
                float cell = 4.3f;
                g.DrawRectangle(pen, px(2.5f), py(2.5f), w * cell / 16f, h * cell / 16f);
                g.DrawRectangle(pen, px(9f), py(2.5f), w * cell / 16f, h * cell / 16f);
                g.DrawRectangle(pen, px(2.5f), py(9f), w * cell / 16f, h * cell / 16f);
                g.DrawRectangle(pen, px(9f), py(9f), w * cell / 16f, h * cell / 16f);
                using var fill = new SolidBrush(color);
                g.FillRectangle(fill, px(9f), py(2.5f), w * cell / 16f, h * cell / 16f);
                g.FillRectangle(fill, px(2.5f), py(9f), w * cell / 16f, h * cell / 16f);
                break;
            }
            case AnnotationTool.Blur:
            {
                g.DrawLine(pen, px(2.5f), py(5f), px(13.5f), py(5f));
                using var strongPen = CreateStrokePen(color, s, 2.4f);
                g.DrawLine(strongPen, px(4f), py(8.2f), px(12f), py(8.2f));
                g.DrawLine(pen, px(2.5f), py(11.5f), px(13.5f), py(11.5f));
                break;
            }
            case AnnotationTool.Eraser:
            {
                g.DrawPolygon(pen,
                [
                    new PointF(px(6f), py(12.8f)),
                    new PointF(px(2.6f), py(9.4f)),
                    new PointF(px(9.8f), py(2.4f)),
                    new PointF(px(13.4f), py(6f)),
                ]);
                g.DrawLine(pen, px(6f), py(12.8f), px(13.6f), py(12.8f));
                break;
            }
        }
    }

    private static void DrawUndoRedoIcon(Graphics g, RectangleF r, Color color, float s, bool redo)
    {
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        float px(float v) => x + (redo ? 16f - v : v) / 16f * w;
        float py(float v) => y + v / 16f * h;
        using Pen pen = CreateStrokePen(color, s);
        g.DrawLines(pen,
        [
            new PointF(px(5.2f), py(6.2f)),
            new PointF(px(8.4f), py(4.4f)),
            new PointF(px(11.6f), py(5.4f)),
            new PointF(px(12.8f), py(8.6f)),
            new PointF(px(10.8f), py(11.4f)),
            new PointF(px(7f), py(11.8f)),
        ]);
        g.DrawLines(pen,
        [
            new PointF(px(7.6f), py(3.4f)),
            new PointF(px(5.2f), py(6.2f)),
            new PointF(px(8.4f), py(7.4f)),
        ]);
    }

    private static void DrawStyleIcon(Graphics g, RectangleF r, Color color, float s)
    {
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        float px(float v) => x + v / 16f * w;
        float py(float v) => y + v / 16f * h;
        using Pen pen = CreateStrokePen(color, s);
        using var fill = new SolidBrush(SurfaceColor);
        float knob = w * 2.2f / 16f;
        g.DrawLine(pen, px(2.5f), py(4.5f), px(13.5f), py(4.5f));
        g.DrawLine(pen, px(2.5f), py(8f), px(13.5f), py(8f));
        g.DrawLine(pen, px(2.5f), py(11.5f), px(13.5f), py(11.5f));
        foreach ((float cx, float cy) in new[] { (5.2f, 4.5f), (10.4f, 8f), (6.6f, 11.5f) })
        {
            var rect = new RectangleF(px(cx) - knob / 2f, py(cy) - knob / 2f, knob, knob);
            g.FillEllipse(fill, rect);
            g.DrawEllipse(pen, rect);
        }
    }

    private static void DrawThicknessIcon(Graphics g, RectangleF r, Color color, float s)
    {
        float x = r.X, y = r.Y, w = r.Width, h = r.Height;
        float py(float v) => y + v / 16f * h;
        using Pen thin = CreateStrokePen(color, s, 1f);
        using Pen medium = CreateStrokePen(color, s, 1.9f);
        using Pen thick = CreateStrokePen(color, s, 3f);
        g.DrawLine(thin, x + w * 2.5f / 16f, py(4f), x + w * 13.5f / 16f, py(4f));
        g.DrawLine(medium, x + w * 2.5f / 16f, py(8f), x + w * 13.5f / 16f, py(8f));
        g.DrawLine(thick, x + w * 2.5f / 16f, py(12f), x + w * 13.5f / 16f, py(12f));
    }

    private static void DrawColorWheelIcon(Graphics g, RectangleF r, float s)
    {
        float d = Math.Min(r.Width, r.Height) * 0.86f;
        var rect = new RectangleF(r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
        Color[] colors =
        {
            Color.FromArgb(0xFF, 0x3B, 0x30),
            Color.FromArgb(0xFF, 0x95, 0x00),
            Color.FromArgb(0xFF, 0xCC, 0x00),
            Color.FromArgb(0x34, 0xC7, 0x59),
            Color.FromArgb(0x0A, 0x84, 0xFF),
            Color.FromArgb(0xAF, 0x52, 0xDE),
        };
        float sweep = 360f / colors.Length;
        for (int i = 0; i < colors.Length; i++)
        {
            using var pen = new Pen(colors[i], Math.Max(1.5f, 2.2f * s));
            g.DrawArc(pen, rect, -90f + i * sweep, sweep);
        }
    }

    private int HitTest(Point point)
    {
        for (int i = 0; i < _buttons.Count; i++)
        {
            ToolButton button = _buttons[i];
            if (button.IsSeparator || !IsButtonEnabled(button))
                continue;
            if (button.Bounds.Contains(point))
                return i;
        }
        return -1;
    }

    protected override void OnMouseMove(Forms.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.Location);
        if (hit != _hoverIndex)
        {
            _hoverIndex = hit;
            Cursor = hit >= 0 ? Forms.Cursors.Hand : Forms.Cursors.Default;
            _toolTip.SetToolTip(this, hit >= 0 ? _buttons[hit].Tooltip : "");
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            Cursor = Forms.Cursors.Default;
            _toolTip.SetToolTip(this, "");
            Invalidate();
        }
    }

    protected override void OnMouseDown(Forms.MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != Forms.MouseButtons.Left)
            return;

        int hit = HitTest(e.Location);
        if (hit >= 0)
        {
            _pressedIndex = hit;
            Invalidate();
            return;
        }

        if (IsInsideButton(e.Location))
            return;

        // 空白区域拖动窗口
        try
        {
            ReleaseCapture();
            SendMessage(Handle, WmNcLButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
        }
        catch
        {
            // ignore
        }
    }

    protected override void OnMouseUp(Forms.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != Forms.MouseButtons.Left)
            return;

        int pressed = _pressedIndex;
        _pressedIndex = -1;
        if (pressed < 0 || pressed >= _buttons.Count)
            return;

        ToolButton button = _buttons[pressed];
        if (IsButtonEnabled(button) && button.Bounds.Contains(e.Location))
            HandleClick(button);
        Invalidate();
    }

    private void HandleClick(ToolButton button)
    {
        switch (button.Kind)
        {
            case ButtonKind.Action when button.ActionId is { } id:
                switch (id)
                {
                    case ToolId.Ocr: OcrRequested?.Invoke(this, EventArgs.Empty); break;
                    case ToolId.ColorPick: ColorPickRequested?.Invoke(this, EventArgs.Empty); break;
                    case ToolId.Copy: CopyRequested?.Invoke(this, EventArgs.Empty); break;
                    case ToolId.Save: SaveRequested?.Invoke(this, EventArgs.Empty); break;
                    case ToolId.Done: DoneRequested?.Invoke(this, EventArgs.Empty); break;
                }
                break;
            case ButtonKind.Tool when button.Tool is { } tool:
                ToolRequested?.Invoke(this, tool);
                break;
            case ButtonKind.Undo:
                UndoRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ButtonKind.Redo:
                RedoRequested?.Invoke(this, EventArgs.Empty);
                break;
            case ButtonKind.Style:
                OpenStyleMenu(button);
                break;
            case ButtonKind.Thickness:
                OpenThicknessMenu(button);
                break;
            case ButtonKind.ColorSwatch:
            {
                Color chosen = button.SwatchColor;
                ApplyStyleChange(style => style.Color = chosen);
                break;
            }
            case ButtonKind.CustomColor:
            {
                using var dialog = new Forms.ColorDialog { Color = _style.Color, FullOpen = true };
                if (dialog.ShowDialog(this) == Forms.DialogResult.OK)
                {
                    Color chosen = dialog.Color;
                    ApplyStyleChange(style => style.Color = chosen);
                }
                break;
            }
        }
    }

    private void ApplyStyleChange(Action<AnnotationStyle> change)
    {
        AnnotationStyle next = _style.Clone();
        change(next);
        CopyStyle(next, _style);
        _layoutDirty = true;
        ApplyLayout();
        Reposition();
        Invalidate();
        StyleChanged?.Invoke(this, next);
    }

    private static Forms.ContextMenuStrip CreateMenu() => new()
    {
        ShowImageMargin = false,
        Font = new Font("Microsoft YaHei UI", 9f),
    };

    private static void AddMenuItem(Forms.ContextMenuStrip menu, string label, bool? check, Action action)
    {
        var item = new Forms.ToolStripMenuItem(label);
        if (check.HasValue)
            item.Checked = check.Value;
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void ShowMenu(Forms.ContextMenuStrip menu, ToolButton button)
    {
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_openMenu, menu))
                _openMenu = null;
            menu.Dispose();
        };
        _openMenu = menu;
        menu.Show(this, new Point((int)Math.Round(button.Bounds.X), (int)Math.Round(button.Bounds.Bottom + 2f)));
    }

    private void OpenStyleMenu(ToolButton button)
    {
        CloseOpenMenu();
        Forms.ContextMenuStrip menu = CreateMenu();
        switch (_activeTool)
        {
            case AnnotationTool.Rectangle:
            case AnnotationTool.Ellipse:
            case AnnotationTool.Select:
                AddMenuItem(menu, "填充", _style.Filled, () => ApplyStyleChange(s => s.Filled = !s.Filled));
                AddMenuItem(menu, "圆角", _style.Rounded, () => ApplyStyleChange(s => s.Rounded = !s.Rounded));
                AddMenuItem(menu, "虚线边框", _style.Dashed, () => ApplyStyleChange(s => s.Dashed = !s.Dashed));
                break;
            case AnnotationTool.Line:
            case AnnotationTool.Polyline:
                AddMenuItem(menu, "虚线", _style.Dashed, () => ApplyStyleChange(s => s.Dashed = !s.Dashed));
                break;
            case AnnotationTool.Arrow:
            {
                foreach ((ArrowHeadStyle head, string name) in new[]
                         {
                             (ArrowHeadStyle.Triangle, "三角形箭头"),
                             (ArrowHeadStyle.Open, "开放式箭头"),
                             (ArrowHeadStyle.Diamond, "菱形箭头"),
                             (ArrowHeadStyle.Vee, "V 形箭头"),
                         })
                {
                    ArrowHeadStyle value = head;
                    AddMenuItem(menu, name, _style.ArrowHead == head, () => ApplyStyleChange(s => s.ArrowHead = value));
                }
                menu.Items.Add(new Forms.ToolStripSeparator());
                foreach ((string name, float size) in new[] { ("小", 14f), ("中", 18f), ("大", 24f), ("特大", 32f) })
                {
                    float value = size;
                    AddMenuItem(menu, $"箭头大小：{name}", Math.Abs(_style.ArrowHeadSize - size) < 0.01f,
                        () => ApplyStyleChange(s => s.ArrowHeadSize = value));
                }
                menu.Items.Add(new Forms.ToolStripSeparator());
                AddMenuItem(menu, "虚线", _style.Dashed, () => ApplyStyleChange(s => s.Dashed = !s.Dashed));
                break;
            }
            case AnnotationTool.Mosaic:
                foreach ((string name, int block) in new[] { ("小 8px", 8), ("中 12px", 12), ("大 16px", 16), ("特大 24px", 24) })
                {
                    int value = block;
                    AddMenuItem(menu, $"马赛克：{name}", _style.MosaicBlock == block,
                        () => ApplyStyleChange(s => s.MosaicBlock = value));
                }
                break;
            case AnnotationTool.Blur:
                foreach ((string name, int radius) in new[] { ("轻 6px", 6), ("中 10px", 10), ("重 16px", 16), ("极强 24px", 24) })
                {
                    int value = radius;
                    AddMenuItem(menu, $"模糊半径：{name}", _style.BlurRadius == radius,
                        () => ApplyStyleChange(s => s.BlurRadius = value));
                }
                break;
            case AnnotationTool.Text:
                AddMenuItem(menu, "背景遮罩", _style.TextBackground, () => ApplyStyleChange(s => s.TextBackground = !s.TextBackground));
                menu.Items.Add(new Forms.ToolStripSeparator());
                foreach (float size in new[] { 14f, 18f, 24f, 32f })
                {
                    float value = size;
                    AddMenuItem(menu, $"字号：{size:0} px", Math.Abs(_style.FontSize - size) < 0.01f,
                        () => ApplyStyleChange(s => s.FontSize = value));
                }
                break;
            case AnnotationTool.Eraser:
                foreach ((string name, float width) in new[] { ("细 12px", 12f), ("中 18px", 18f), ("粗 28px", 28f), ("特粗 40px", 40f) })
                {
                    float value = width;
                    AddMenuItem(menu, name, Math.Abs(_style.EraserWidth - width) < 0.01f,
                        () => ApplyStyleChange(s => s.EraserWidth = value));
                }
                break;
        }
        ShowMenu(menu, button);
    }

    private void OpenThicknessMenu(ToolButton button)
    {
        CloseOpenMenu();
        Forms.ContextMenuStrip menu = CreateMenu();
        if (_textActive)
        {
            foreach (float size in new[] { 14f, 18f, 24f, 32f })
            {
                float value = size;
                AddMenuItem(menu, $"{size:0} px", Math.Abs(_style.FontSize - size) < 0.01f,
                    () => ApplyStyleChange(s => s.FontSize = value));
            }
        }
        else if (_activeTool == AnnotationTool.Eraser)
        {
            foreach ((string name, float width) in new[] { ("细 12px", 12f), ("中 18px", 18f), ("粗 28px", 28f), ("特粗 40px", 40f) })
            {
                float value = width;
                AddMenuItem(menu, name, Math.Abs(_style.EraserWidth - width) < 0.01f,
                    () => ApplyStyleChange(s => s.EraserWidth = value));
            }
        }
        else
        {
            foreach ((string name, float thickness) in new[]
                     {
                         ("细 2px", 2f), ("中 4px", 4f), ("粗 6px", 6f), ("特粗 10px", 10f), ("超粗 16px", 16f),
                     })
            {
                float value = thickness;
                AddMenuItem(menu, name, Math.Abs(_style.Thickness - thickness) < 0.01f,
                    () => ApplyStyleChange(s => s.Thickness = value));
            }
        }
        ShowMenu(menu, button);
    }

    private bool IsInsideButton(Point point)
    {
        foreach (ToolButton button in _buttons)
        {
            if (!button.IsSeparator && button.Bounds.Contains(point))
                return true;
        }
        return false;
    }

    protected override void OnFormClosed(Forms.FormClosedEventArgs e)
    {
        CloseOpenMenu();
        _toastTimer.Stop();
        _toastTimer.Dispose();
        _toolTip.Dispose();
        _buttonFont?.Dispose();
        _boldFont?.Dispose();
        _statusFont?.Dispose();
        _buttonFont = null;
        _boldFont = null;
        _statusFont = null;
        OcrRequested = null;
        ColorPickRequested = null;
        CopyRequested = null;
        SaveRequested = null;
        DoneRequested = null;
        ToolRequested = null;
        UndoRequested = null;
        RedoRequested = null;
        StyleChanged = null;
        base.OnFormClosed(e);
    }

    private const int WmNcLButtonDown = 0x00A1;
    private const int HtCaption = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
