using SigxorCapture.Core;

namespace SigxorCapture.Toolkit.Annotation;

/// <summary>标注图形基类：几何变换、命中测试与绘制。</summary>
public abstract class AnnotationShape
{
    public AnnotationStyle Style { get; set; } = new();

    public abstract AnnotationTool Tool { get; }

    /// <summary>是否为像素滤镜（马赛克 / 模糊）：需要读取已经合成到目标位图上的像素。</summary>
    public virtual bool IsRaster => false;

    public abstract RectangleF Bounds { get; }

    public abstract void SetBounds(RectangleF bounds);

    public abstract void Translate(float dx, float dy);

    public abstract bool HitTest(PointF point, float tolerance);

    /// <summary>在 Graphics 上绘制；<paramref name="source"/> 为未标注的原图（橡皮擦回填用）。</summary>
    public abstract void Draw(Graphics g, Bitmap source);

    /// <summary>
    /// 像素滤镜类图形覆写此方法，直接对目标位图做像素级处理。
    /// 默认回退到矢量绘制。
    /// </summary>
    public virtual void ApplyRaster(Graphics g, Bitmap target, Bitmap source) => Draw(g, source);

    public abstract AnnotationShape Clone();

    protected void CopyBaseFrom(AnnotationShape other) => Style = other.Style.Clone();

    protected static RectangleF PointBounds(IReadOnlyList<PointF> points)
    {
        if (points.Count == 0)
            return RectangleF.Empty;
        float minX = points[0].X, maxX = points[0].X;
        float minY = points[0].Y, maxY = points[0].Y;
        for (int i = 1; i < points.Count; i++)
        {
            minX = Math.Min(minX, points[i].X);
            maxX = Math.Max(maxX, points[i].X);
            minY = Math.Min(minY, points[i].Y);
            maxY = Math.Max(maxY, points[i].Y);
        }
        return new RectangleF(minX, minY, maxX - minX, maxY - minY);
    }

    protected static void TranslatePoints(List<PointF> points, float dx, float dy)
    {
        for (int i = 0; i < points.Count; i++)
            points[i] = new PointF(points[i].X + dx, points[i].Y + dy);
    }

    protected static PointF[] ScalePoints(IReadOnlyList<PointF> points, RectangleF oldBounds, RectangleF newBounds) =>
        AnnotationGeometry.ScalePoints(points, oldBounds, newBounds);
}
