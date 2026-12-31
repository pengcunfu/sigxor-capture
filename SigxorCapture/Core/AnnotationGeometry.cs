using System.Drawing;

namespace SigxorCapture.Core;

/// <summary>
/// 标注几何计算：矩形规范化 / 正方形约束、直线 45° 吸附、箭头端点、点线距离与像素级平移。
/// 纯函数，供浮层绘制与单元测试共用。
/// </summary>
public static class AnnotationGeometry
{
    /// <summary>两点规范化成左上角起点的矩形（宽高非负）。</summary>
    public static RectangleF NormalizeRect(PointF a, PointF b)
    {
        float x = Math.Min(a.X, b.X);
        float y = Math.Min(a.Y, b.Y);
        return new RectangleF(x, y, Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
    }

    /// <summary>按住 Shift 时把矩形约束为正方形：以拖动距离较长的一边为准，保留拖动方向。</summary>
    public static RectangleF ConstrainSquare(PointF start, PointF current)
    {
        float dx = current.X - start.X;
        float dy = current.Y - start.Y;
        float side = Math.Max(Math.Abs(dx), Math.Abs(dy));
        float sx = dx < 0 ? -1f : 1f;
        float sy = dy < 0 ? -1f : 1f;
        return NormalizeRect(start, new PointF(start.X + sx * side, start.Y + sy * side));
    }

    /// <summary>
    /// 按住 Shift 时把直线终点吸附到水平 / 垂直 / 45° 方向，长度保持不变；
    /// 未按 Shift 或长度为 0 时原样返回。
    /// </summary>
    public static PointF ConstrainLine(PointF start, PointF current, bool shift)
    {
        if (!shift)
            return current;

        float dx = current.X - start.X;
        float dy = current.Y - start.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1e-4)
            return current;

        double angle = Math.Atan2(dy, dx);
        double step = Math.PI / 4.0;
        double snapped = Math.Round(angle / step) * step;
        float nx = (float)(Math.Cos(snapped) * length);
        float ny = (float)(Math.Sin(snapped) * length);
        return new PointF(start.X + nx, start.Y + ny);
    }

    /// <summary>把点按整数像素偏移平移（方向键微调）。</summary>
    public static PointF Nudge(PointF point, int dx, int dy) =>
        new(point.X + dx, point.Y + dy);

    /// <summary>点到线段的最短距离。</summary>
    public static float DistanceToSegment(PointF point, PointF a, PointF b)
    {
        float vx = b.X - a.X;
        float vy = b.Y - a.Y;
        float lenSq = vx * vx + vy * vy;
        if (lenSq < 1e-6f)
            return Distance(point, a);

        float t = ((point.X - a.X) * vx + (point.Y - a.Y) * vy) / lenSq;
        t = Math.Clamp(t, 0f, 1f);
        var projection = new PointF(a.X + vx * t, a.Y + vy * t);
        return Distance(point, projection);
    }

    /// <summary>点是否落在容差范围内的线段上。</summary>
    public static bool HitSegment(PointF point, PointF a, PointF b, float tolerance) =>
        DistanceToSegment(point, a, b) <= tolerance;

    /// <summary>折线（多点）命中的最短距离。</summary>
    public static float DistanceToPolyline(PointF point, IReadOnlyList<PointF> points)
    {
        if (points.Count == 0)
            return float.MaxValue;
        if (points.Count == 1)
            return Distance(point, points[0]);

        float best = float.MaxValue;
        for (int i = 1; i < points.Count; i++)
        {
            float d = DistanceToSegment(point, points[i - 1], points[i]);
            if (d < best) best = d;
        }
        return best;
    }

    /// <summary>两点间欧氏距离。</summary>
    public static float Distance(PointF a, PointF b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>矩形外扩（负值收缩）。</summary>
    public static RectangleF Inflate(RectangleF rect, float amount) =>
        new(rect.X - amount, rect.Y - amount, rect.Width + amount * 2, rect.Height + amount * 2);

    /// <summary>
    /// 计算箭头头部两条翼边的端点：tip 为箭头尖端，from 为箭杆来向，
    /// length 为箭头头部长度，spreadDegrees 为翼边与箭杆夹角的一半。
    /// 返回 [左翼, 右翼]。
    /// </summary>
    public static PointF[] ArrowWings(PointF tip, PointF from, float length, float spreadDegrees)
    {
        float dx = tip.X - from.X;
        float dy = tip.Y - from.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-4f)
            return new[] { tip, tip };

        float ux = dx / len;
        float uy = dy / len;
        double spread = spreadDegrees * Math.PI / 180.0;
        double cos = Math.Cos(spread);
        double sin = Math.Sin(spread);

        // 从尖端向来向回退的基准向量 (-u)，绕尖端旋转 ±spread。
        float bx = -ux;
        float by = -uy;
        float lx = (float)(bx * cos - by * sin) * length;
        float ly = (float)(bx * sin + by * cos) * length;
        float rx = (float)(bx * cos + by * sin) * length;
        float ry = (float)(-bx * sin + by * cos) * length;

        return new[]
        {
            new PointF(tip.X + lx, tip.Y + ly),
            new PointF(tip.X + rx, tip.Y + ry),
        };
    }

    /// <summary>按旧 / 新外接矩形缩放一组点（用于控制点调整折线、画笔等）。</summary>
    public static PointF[] ScalePoints(IReadOnlyList<PointF> points, RectangleF oldBounds, RectangleF newBounds)
    {
        var result = new PointF[points.Count];
        float sx = oldBounds.Width > 1e-4f ? newBounds.Width / oldBounds.Width : 1f;
        float sy = oldBounds.Height > 1e-4f ? newBounds.Height / oldBounds.Height : 1f;
        for (int i = 0; i < points.Count; i++)
        {
            result[i] = new PointF(
                newBounds.X + (points[i].X - oldBounds.X) * sx,
                newBounds.Y + (points[i].Y - oldBounds.Y) * sy);
        }
        return result;
    }
}
