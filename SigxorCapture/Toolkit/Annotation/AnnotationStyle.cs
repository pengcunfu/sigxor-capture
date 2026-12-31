namespace SigxorCapture.Toolkit.Annotation;

/// <summary>标注工具类型。</summary>
public enum AnnotationTool
{
    Select,
    Rectangle,
    Ellipse,
    Line,
    Polyline,
    Arrow,
    Pencil,
    Highlighter,
    Text,
    Mosaic,
    Blur,
    Eraser,
}

/// <summary>箭头头部样式。</summary>
public enum ArrowHeadStyle
{
    /// <summary>实心三角形。</summary>
    Triangle,
    /// <summary>开放式两翼。</summary>
    Open,
    /// <summary>菱形。</summary>
    Diamond,
    /// <summary>细长 V 形。</summary>
    Vee,
}

/// <summary>标注样式（颜色、粗细、圆角 / 虚线 / 填充、箭头、文字与滤波参数）。</summary>
public sealed class AnnotationStyle
{
    public Color Color { get; set; } = Color.FromArgb(255, 59, 48);
    public float Thickness { get; set; } = 4f;
    public bool Filled { get; set; }
    public bool Rounded { get; set; }
    public bool Dashed { get; set; }
    public ArrowHeadStyle ArrowHead { get; set; } = ArrowHeadStyle.Triangle;
    public float ArrowHeadSize { get; set; } = 18f;
    public string FontFamily { get; set; } = "Microsoft YaHei UI";
    public float FontSize { get; set; } = 18f;
    public bool TextBackground { get; set; } = true;
    public int MosaicBlock { get; set; } = 12;
    public int BlurRadius { get; set; } = 10;
    public float EraserWidth { get; set; } = 18f;

    public AnnotationStyle Clone() => (AnnotationStyle)MemberwiseClone();
}

/// <summary>标注预设色板（工具栏色块与右键菜单共用）。</summary>
public static class AnnotationPalette
{
    public static readonly (string Name, Color Color)[] Presets =
    {
        ("红", Color.FromArgb(0xFF, 0x3B, 0x30)),
        ("橙", Color.FromArgb(0xFF, 0x95, 0x00)),
        ("黄", Color.FromArgb(0xFF, 0xCC, 0x00)),
        ("绿", Color.FromArgb(0x34, 0xC7, 0x59)),
        ("蓝", Color.FromArgb(0x0A, 0x84, 0xFF)),
        ("白", Color.White),
        ("黑", Color.Black),
    };
}
