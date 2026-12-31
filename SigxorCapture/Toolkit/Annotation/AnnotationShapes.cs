using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SigxorCapture.Core;

namespace SigxorCapture.Toolkit.Annotation;

/// <summary>矩形框 / 椭圆框基类：支持圆角、虚线、半透明填充与控制点缩放。</summary>
public abstract class BoxShape : AnnotationShape
{
    public RectangleF Rect { get; set; }

    public override RectangleF Bounds => Rect;

    public override void SetBounds(RectangleF bounds) => Rect = bounds;

    public override void Translate(float dx, float dy) =>
        Rect = new RectangleF(Rect.X + dx, Rect.Y + dy, Rect.Width, Rect.Height);

    public override bool HitTest(PointF point, float tolerance)
    {
        if (Rect.Width <= 0 || Rect.Height <= 0)
            return false;

        using GraphicsPath path = CreatePath(Rect);
        if (Style.Filled && path.IsVisible(point))
            return true;

        float half = Math.Max(1f, Style.Thickness) / 2f;
        RectangleF outer = AnnotationGeometry.Inflate(Rect, half + tolerance);
        RectangleF inner = AnnotationGeometry.Inflate(Rect, -(half + tolerance));
        if (!outer.Contains(point))
            return false;
        if (inner.Width > 1f && inner.Height > 1f && inner.Contains(point))
            return false;
        return true;
    }

    public override void Draw(Graphics g, Bitmap source)
    {
        if (Rect.Width < 1f || Rect.Height < 1f)
            return;

        using GraphicsPath path = CreatePath(Rect);
        if (Style.Filled)
        {
            using var fill = new SolidBrush(Color.FromArgb(72, Style.Color));
            g.FillPath(fill, path);
        }

        using var pen = new Pen(Style.Color, Math.Max(1f, Style.Thickness))
        {
            LineJoin = LineJoin.Round,
            Alignment = PenAlignment.Center,
        };
        if (Style.Dashed)
            pen.DashStyle = DashStyle.Dash;
        g.DrawPath(pen, path);
    }

    protected abstract GraphicsPath CreatePath(RectangleF rect);

    protected GraphicsPath CreateRoundedOrRect(RectangleF rect, float radius)
    {
        if (radius <= 0.5f)
        {
            var rectPath = new GraphicsPath();
            rectPath.AddRectangle(rect);
            return rectPath;
        }
        return CreateRoundedPath(rect, radius);
    }

    internal static GraphicsPath CreateRoundedPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f) * 2f;
        if (d <= 1f)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    protected float CornerRadius(RectangleF rect) =>
        Style.Rounded ? Math.Min(16f, Math.Min(rect.Width, rect.Height) * 0.25f) : 0f;
}

public sealed class RectangleShape : BoxShape
{
    public override AnnotationTool Tool => AnnotationTool.Rectangle;

    protected override GraphicsPath CreatePath(RectangleF rect) => CreateRoundedOrRect(rect, CornerRadius(rect));

    public override AnnotationShape Clone()
    {
        var copy = new RectangleShape { Rect = Rect };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

public sealed class EllipseShape : BoxShape
{
    public override AnnotationTool Tool => AnnotationTool.Ellipse;

    protected override GraphicsPath CreatePath(RectangleF rect)
    {
        var path = new GraphicsPath();
        if (rect.Width > 0 && rect.Height > 0)
            path.AddEllipse(rect);
        return path;
    }

    public override bool HitTest(PointF point, float tolerance)
    {
        if (Rect.Width <= 0 || Rect.Height <= 0)
            return false;
        using GraphicsPath path = CreatePath(Rect);
        if (Style.Filled && path.IsVisible(point))
            return true;
        float half = Math.Max(1f, Style.Thickness) / 2f;
        using GraphicsPath outer = CreatePath(AnnotationGeometry.Inflate(Rect, half + tolerance));
        if (!outer.IsVisible(point))
            return false;
        RectangleF innerRect = AnnotationGeometry.Inflate(Rect, -(half + tolerance));
        if (innerRect.Width > 1f && innerRect.Height > 1f)
        {
            using GraphicsPath inner = CreatePath(innerRect);
            if (inner.IsVisible(point))
                return false;
        }
        return true;
    }

    public override AnnotationShape Clone()
    {
        var copy = new EllipseShape { Rect = Rect };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>直线 / 折线：两段以内为直线，多端点为折线。</summary>
public sealed class LineShape : AnnotationShape
{
    public List<PointF> Points { get; set; } = new();

    public override AnnotationTool Tool => Points.Count > 2 ? AnnotationTool.Polyline : AnnotationTool.Line;

    public override RectangleF Bounds => PointBounds(Points);

    public override void SetBounds(RectangleF bounds)
    {
        if (Points.Count == 0)
            return;
        PointF[] scaled = ScalePoints(Points, Bounds, bounds);
        Points = scaled.ToList();
    }

    public override void Translate(float dx, float dy) => TranslatePoints(Points, dx, dy);

    public override bool HitTest(PointF point, float tolerance) =>
        AnnotationGeometry.DistanceToPolyline(point, Points) <= Math.Max(1f, Style.Thickness) / 2f + tolerance;

    public override void Draw(Graphics g, Bitmap source)
    {
        if (Points.Count < 2)
            return;
        using var pen = new Pen(Style.Color, Math.Max(1f, Style.Thickness))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        if (Style.Dashed)
            pen.DashStyle = DashStyle.Dash;
        g.DrawLines(pen, Points.ToArray());
    }

    public override AnnotationShape Clone()
    {
        var copy = new LineShape { Points = new List<PointF>(Points) };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>箭头：多种头部样式（实心三角 / 开放两翼 / 菱形 / V 形）。</summary>
public sealed class ArrowShape : AnnotationShape
{
    public PointF Start { get; set; }
    public PointF End { get; set; }

    public override AnnotationTool Tool => AnnotationTool.Arrow;

    public override RectangleF Bounds
    {
        get
        {
            float pad = Math.Max(Style.Thickness, Style.ArrowHeadSize) + 2f;
            RectangleF line = AnnotationGeometry.NormalizeRect(Start, End);
            return AnnotationGeometry.Inflate(line, pad);
        }
    }

    public override void SetBounds(RectangleF bounds)
    {
        RectangleF old = Bounds;
        PointF[] scaled = ScalePoints(new[] { Start, End }, old, bounds);
        Start = scaled[0];
        End = scaled[1];
    }

    public override void Translate(float dx, float dy)
    {
        Start = new PointF(Start.X + dx, Start.Y + dy);
        End = new PointF(End.X + dx, End.Y + dy);
    }

    public override bool HitTest(PointF point, float tolerance)
    {
        float half = Math.Max(1f, Style.Thickness) / 2f;
        if (AnnotationGeometry.HitSegment(point, Start, End, half + tolerance))
            return true;
        float headLen = Math.Max(Style.ArrowHeadSize, Math.Max(1f, Style.Thickness) * 2.2f);
        float spread = SpreadFor(Style.ArrowHead);
        PointF[] wings = AnnotationGeometry.ArrowWings(End, Start, headLen, spread);
        return AnnotationGeometry.HitSegment(point, End, wings[0], half + tolerance)
            || AnnotationGeometry.HitSegment(point, End, wings[1], half + tolerance);
    }

    public override void Draw(Graphics g, Bitmap source)
    {
        float dist = AnnotationGeometry.Distance(Start, End);
        if (dist < 1f)
            return;

        float thickness = Math.Max(1f, Style.Thickness);
        float headLen = Math.Min(Math.Max(Style.ArrowHeadSize, thickness * 2.2f), dist * 0.9f);
        ArrowHeadStyle headStyle = Style.ArrowHead;

        if (headStyle == ArrowHeadStyle.Diamond)
        {
            DrawDiamondArrow(g, thickness, headLen);
            return;
        }

        float spread = SpreadFor(headStyle);
        PointF[] wings = AnnotationGeometry.ArrowWings(End, Start, headLen, spread);
        PointF shaftEnd = headStyle == ArrowHeadStyle.Triangle
            ? new PointF((wings[0].X + wings[1].X) / 2f, (wings[0].Y + wings[1].Y) / 2f)
            : End;

        using var pen = new Pen(Style.Color, thickness)
        {
            StartCap = LineCap.Round,
            EndCap = headStyle == ArrowHeadStyle.Triangle ? LineCap.Flat : LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        if (Style.Dashed && headStyle != ArrowHeadStyle.Triangle)
            pen.DashStyle = DashStyle.Dash;
        g.DrawLine(pen, Start, shaftEnd);

        if (headStyle == ArrowHeadStyle.Triangle)
        {
            using var brush = new SolidBrush(Style.Color);
            g.FillPolygon(brush, new[] { End, wings[0], wings[1] });
        }
        else
        {
            using var headPen = new Pen(Style.Color, headStyle == ArrowHeadStyle.Vee ? Math.Max(1f, thickness * 0.9f) : thickness)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round,
            };
            g.DrawLine(headPen, wings[0], End);
            g.DrawLine(headPen, wings[1], End);
        }
    }

    private void DrawDiamondArrow(Graphics g, float thickness, float headLen)
    {
        float dx = End.X - Start.X;
        float dy = End.Y - Start.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1f)
            return;
        float ux = dx / len;
        float uy = dy / len;
        const float halfWidthRatio = 0.42f;
        float halfW = headLen * halfWidthRatio;
        // 菱形：尖端 -> 两侧翼 -> 尾端顶点；尾端顶点即箭杆终点。
        var wingLeft = new PointF(End.X - ux * headLen * 0.5f - uy * halfW, End.Y - uy * headLen * 0.5f + ux * halfW);
        var wingRight = new PointF(End.X - ux * headLen * 0.5f + uy * halfW, End.Y - uy * headLen * 0.5f - ux * halfW);
        var tail = new PointF(End.X - ux * headLen, End.Y - uy * headLen);

        using var pen = new Pen(Style.Color, thickness)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Flat,
            LineJoin = LineJoin.Round,
        };
        g.DrawLine(pen, Start, tail);

        using var brush = new SolidBrush(Style.Color);
        g.FillPolygon(brush, new[] { End, wingLeft, tail, wingRight });
    }

    private static float SpreadFor(ArrowHeadStyle style) => style switch
    {
        ArrowHeadStyle.Vee => 18f,
        ArrowHeadStyle.Diamond => 28f,
        _ => 26f,
    };

    public override AnnotationShape Clone()
    {
        var copy = new ArrowShape { Start = Start, End = End };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>画笔（铅笔）：自由手绘。</summary>
public sealed class PencilShape : AnnotationShape
{
    public List<PointF> Points { get; set; } = new();

    public override AnnotationTool Tool => AnnotationTool.Pencil;

    public override RectangleF Bounds => PointBounds(Points);

    public override void SetBounds(RectangleF bounds)
    {
        if (Points.Count == 0)
            return;
        Points = ScalePoints(Points, Bounds, bounds).ToList();
    }

    public override void Translate(float dx, float dy) => TranslatePoints(Points, dx, dy);

    public override bool HitTest(PointF point, float tolerance) =>
        AnnotationGeometry.DistanceToPolyline(point, Points) <= Math.Max(1f, Style.Thickness) / 2f + tolerance;

    public override void Draw(Graphics g, Bitmap source)
    {
        if (Points.Count == 0)
            return;
        float thickness = Math.Max(1f, Style.Thickness);
        using var brush = new SolidBrush(Style.Color);
        using var pen = new Pen(Style.Color, thickness)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        if (Points.Count == 1)
        {
            float r = thickness / 2f;
            g.FillEllipse(brush, Points[0].X - r, Points[0].Y - r, thickness, thickness);
            return;
        }
        g.DrawLines(pen, Points.ToArray());
    }

    public override AnnotationShape Clone()
    {
        var copy = new PencilShape { Points = new List<PointF>(Points) };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>记号笔（马克笔）：半透明高亮，宽度随绘制速度变化。</summary>
public sealed class HighlighterShape : AnnotationShape
{
    public const int Alpha = 108;

    public List<PointF> Points { get; set; } = new();
    public List<float> Widths { get; set; } = new();

    public override AnnotationTool Tool => AnnotationTool.Highlighter;

    public override RectangleF Bounds => PointBounds(Points);

    public void AddPoint(PointF point, float width)
    {
        Points.Add(point);
        Widths.Add(Math.Max(2f, width));
    }

    public float WidthAt(int index)
    {
        if (index < 0)
            return Widths.Count > 0 ? Widths[0] : Math.Max(2f, Style.Thickness * 3f);
        if (index >= Widths.Count)
            return Widths.Count > 0 ? Widths[^1] : Math.Max(2f, Style.Thickness * 3f);
        return Widths[index];
    }

    public override void SetBounds(RectangleF bounds)
    {
        if (Points.Count == 0)
            return;
        float sx = Bounds.Width > 1e-4f ? bounds.Width / Bounds.Width : 1f;
        float sy = Bounds.Height > 1e-4f ? bounds.Height / Bounds.Height : 1f;
        Points = ScalePoints(Points, Bounds, bounds).ToList();
        for (int i = 0; i < Widths.Count; i++)
            Widths[i] *= (sx + sy) / 2f;
    }

    public override void Translate(float dx, float dy) => TranslatePoints(Points, dx, dy);

    public override bool HitTest(PointF point, float tolerance)
    {
        float maxWidth = Widths.Count > 0 ? Widths.Max() : Math.Max(2f, Style.Thickness * 3f);
        return AnnotationGeometry.DistanceToPolyline(point, Points) <= maxWidth / 2f + tolerance;
    }

    public override void Draw(Graphics g, Bitmap source)
    {
        if (Points.Count == 0 || source.Width <= 0 || source.Height <= 0)
            return;

        float maxWidth = Widths.Count > 0 ? Widths.Max() : Math.Max(2f, Style.Thickness * 3f);
        RectangleF area = AnnotationGeometry.Inflate(Bounds, maxWidth / 2f + 2f);
        Rectangle areaRect = Rectangle.Round(area);
        areaRect.Intersect(new Rectangle(0, 0, source.Width, source.Height));
        if (areaRect.Width < 1 || areaRect.Height < 1)
            return;

        // 先在透明小图层上用不透明颜色画整条笔迹，再整体以固定透明度合成，避免分段重叠处变深。
        using var layer = new Bitmap(areaRect.Width, areaRect.Height, PixelFormat.Format32bppArgb);
        using (Graphics lg = Graphics.FromImage(layer))
        {
            lg.SmoothingMode = SmoothingMode.AntiAlias;
            lg.PixelOffsetMode = PixelOffsetMode.Half;
            lg.Clear(Color.Transparent);
            var local = new PointF[Points.Count];
            for (int i = 0; i < Points.Count; i++)
                local[i] = new PointF(Points[i].X - areaRect.X, Points[i].Y - areaRect.Y);

            using var brush = new SolidBrush(Color.FromArgb(255, Style.Color));
            float firstW = WidthAt(0);
            lg.FillEllipse(brush, local[0].X - firstW / 2f, local[0].Y - firstW / 2f, firstW, firstW);
            for (int i = 1; i < local.Length; i++)
            {
                float w = (WidthAt(i - 1) + WidthAt(i)) / 2f;
                using var pen = new Pen(Color.FromArgb(255, Style.Color), w)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round,
                };
                lg.DrawLine(pen, local[i - 1], local[i]);
                float pw = WidthAt(i);
                lg.FillEllipse(brush, local[i].X - pw / 2f, local[i].Y - pw / 2f, pw, pw);
            }
        }

        using var attributes = new ImageAttributes();
        var matrix = new ColorMatrix(new[]
        {
            new float[] { 1, 0, 0, 0, 0 },
            new float[] { 0, 1, 0, 0, 0 },
            new float[] { 0, 0, 1, 0, 0 },
            new float[] { 0, 0, 0, Alpha / 255f, 0 },
            new float[] { 0, 0, 0, 0, 1 },
        });
        attributes.SetColorMatrix(matrix);
        var dest = new Rectangle(areaRect.X, areaRect.Y, areaRect.Width, areaRect.Height);
        GraphicsState state = g.Save();
        try
        {
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(layer, dest, 0, 0, layer.Width, layer.Height, GraphicsUnit.Pixel, attributes);
        }
        finally
        {
            g.Restore(state);
        }
    }

    public override AnnotationShape Clone()
    {
        var copy = new HighlighterShape
        {
            Points = new List<PointF>(Points),
            Widths = new List<float>(Widths),
        };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>文字标注：多行自动换行 + 深色背景遮罩。</summary>
public sealed class TextShape : AnnotationShape
{
    public const float Padding = 6f;

    public string Text { get; set; } = string.Empty;
    public RectangleF Rect { get; set; }

    public override AnnotationTool Tool => AnnotationTool.Text;

    public override RectangleF Bounds => Rect;

    public override void SetBounds(RectangleF bounds) => Rect = bounds;

    public override void Translate(float dx, float dy) =>
        Rect = new RectangleF(Rect.X + dx, Rect.Y + dy, Rect.Width, Rect.Height);

    public override bool HitTest(PointF point, float tolerance) =>
        Rect.Width > 0 && Rect.Height > 0 && AnnotationGeometry.Inflate(Rect, tolerance).Contains(point);

    public static Font CreateFont(AnnotationStyle style)
    {
        float size = Math.Max(6f, style.FontSize);
        try
        {
            return new Font(style.FontFamily, size, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        catch
        {
            return new Font("Microsoft YaHei UI", size, FontStyle.Regular, GraphicsUnit.Pixel);
        }
    }

    /// <summary>按给定宽度测量文字块（含内边距与自动换行）所需尺寸。</summary>
    public static SizeF Measure(Graphics g, string text, AnnotationStyle style, float maxWidth)
    {
        using Font font = CreateFont(style);
        float width = Math.Max(20f, maxWidth - Padding * 2f);
        SizeF size = g.MeasureString(text, font, new SizeF(width, 100000f), StringFormat.GenericDefault);
        return new SizeF(maxWidth, Math.Max(size.Height, font.GetHeight(g)) + Padding * 2f);
    }

    public override void Draw(Graphics g, Bitmap source)
    {
        if (string.IsNullOrEmpty(Text) || Rect.Width < 4f || Rect.Height < 4f)
            return;

        if (Style.TextBackground)
        {
            using GraphicsPath bgPath = BoxShape.CreateRoundedPath(Rect, 6f);
            using var bg = new SolidBrush(Color.FromArgb(205, 20, 21, 26));
            g.FillPath(bg, bgPath);
        }

        using Font font = CreateFont(Style);
        using var brush = new SolidBrush(Style.Color);
        using var format = new StringFormat(StringFormat.GenericDefault)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Near,
            Trimming = StringTrimming.None,
        };
        var textRect = new RectangleF(
            Rect.X + Padding,
            Rect.Y + Padding,
            Math.Max(4f, Rect.Width - Padding * 2f),
            Math.Max(4f, Rect.Height - Padding * 2f));
        g.DrawString(Text, font, brush, textRect, format);
    }

    public override AnnotationShape Clone()
    {
        var copy = new TextShape { Text = Text, Rect = Rect };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>像素滤镜类图形（马赛克 / 高斯模糊）：对区域内的已合成像素做处理。</summary>
public abstract class RasterShape : AnnotationShape
{
    public RectangleF Rect { get; set; }

    public override bool IsRaster => true;

    public override RectangleF Bounds => Rect;

    public override void SetBounds(RectangleF bounds) => Rect = bounds;

    public override void Translate(float dx, float dy) =>
        Rect = new RectangleF(Rect.X + dx, Rect.Y + dy, Rect.Width, Rect.Height);

    public override bool HitTest(PointF point, float tolerance) =>
        Rect.Width > 0 && Rect.Height > 0 && Rect.Contains(point);

    /// <summary>绘制期间的临时边框（拖动时显示虚线预览框）。</summary>
    public override void Draw(Graphics g, Bitmap source)
    {
        if (Rect.Width < 1f || Rect.Height < 1f)
            return;
        using var pen = new Pen(Color.FromArgb(220, 255, 255, 255), 1.5f) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, Rect.X, Rect.Y, Rect.Width, Rect.Height);
    }

    protected abstract int FilterMargin { get; }

    protected abstract void Filter(byte[] pixels, int width, int height, int stride);

    public override void ApplyRaster(Graphics g, Bitmap target, Bitmap source)
    {
        Rectangle clip = Rectangle.Round(Rect);
        clip.Intersect(new Rectangle(0, 0, target.Width, target.Height));
        if (clip.Width < 1 || clip.Height < 1)
            return;

        Rectangle padded = Rectangle.Inflate(clip, FilterMargin, FilterMargin);
        padded.Intersect(new Rectangle(0, 0, target.Width, target.Height));
        if (padded.Width < 1 || padded.Height < 1)
            return;

        g.Flush(FlushIntention.Sync);
        using Bitmap patch = target.Clone(padded, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, patch.Width, patch.Height);
        BitmapData data = patch.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            byte[] buffer = new byte[data.Stride * patch.Height];
            Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);
            Filter(buffer, patch.Width, patch.Height, data.Stride);
            Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
        }
        finally
        {
            patch.UnlockBits(data);
        }

        var dest = new Rectangle(clip.X, clip.Y, clip.Width, clip.Height);
        var src = new Rectangle(clip.X - padded.X, clip.Y - padded.Y, clip.Width, clip.Height);
        GraphicsState state = g.Save();
        try
        {
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(patch, dest, src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel);
        }
        finally
        {
            g.Restore(state);
        }
    }
}

/// <summary>马赛克：方块化像素聚类。</summary>
public sealed class MosaicShape : RasterShape
{
    public override AnnotationTool Tool => AnnotationTool.Mosaic;

    protected override int FilterMargin => 0;

    protected override void Filter(byte[] pixels, int width, int height, int stride) =>
        ImageFilters.Pixelate(pixels, width, height, stride, Math.Max(2, Style.MosaicBlock));

    public override AnnotationShape Clone()
    {
        var copy = new MosaicShape { Rect = Rect };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>高斯模糊：分离式卷积核。</summary>
public sealed class BlurShape : RasterShape
{
    public override AnnotationTool Tool => AnnotationTool.Blur;

    protected override int FilterMargin => Math.Max(1, Style.BlurRadius);

    protected override void Filter(byte[] pixels, int width, int height, int stride) =>
        ImageFilters.GaussianBlur(pixels, width, height, stride, Math.Max(1, Style.BlurRadius));

    public override AnnotationShape Clone()
    {
        var copy = new BlurShape { Rect = Rect };
        copy.CopyBaseFrom(this);
        return copy;
    }
}

/// <summary>橡皮擦：按笔迹裁剪并把原图像素回填，擦除下方已绘制的标注。</summary>
public sealed class EraserShape : AnnotationShape
{
    public List<PointF> Points { get; set; } = new();
    public float Width { get; set; } = 18f;

    public override AnnotationTool Tool => AnnotationTool.Eraser;

    public override RectangleF Bounds => PointBounds(Points);

    public override void SetBounds(RectangleF bounds)
    {
        if (Points.Count == 0)
            return;
        Points = ScalePoints(Points, Bounds, bounds).ToList();
    }

    public override void Translate(float dx, float dy) => TranslatePoints(Points, dx, dy);

    public override bool HitTest(PointF point, float tolerance) =>
        AnnotationGeometry.DistanceToPolyline(point, Points) <= Math.Max(1f, Width) / 2f + tolerance;

    public override void Draw(Graphics g, Bitmap source)
    {
        if (Points.Count == 0 || source.Width <= 0 || source.Height <= 0)
            return;

        using var path = new GraphicsPath();
        if (Points.Count == 1)
        {
            float r = Math.Max(1f, Width) / 2f;
            path.AddEllipse(Points[0].X - r, Points[0].Y - r, r * 2f, r * 2f);
        }
        else
        {
            path.AddLines(Points.ToArray());
            using var widenPen = new Pen(Color.Black, Math.Max(1f, Width))
            {
                LineJoin = LineJoin.Round,
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            path.Widen(widenPen);
        }

        GraphicsState state = g.Save();
        try
        {
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.SetClip(path, CombineMode.Replace);
            g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height));
        }
        finally
        {
            g.Restore(state);
        }
    }

    public override AnnotationShape Clone()
    {
        var copy = new EraserShape { Points = new List<PointF>(Points), Width = Width };
        copy.CopyBaseFrom(this);
        return copy;
    }
}
