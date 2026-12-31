using System.Drawing;
using System.Globalization;
using SigxorCapture.Core;

namespace SigxorCapture.Tests;

/// <summary>标注几何：方形约束、直线吸附、箭头翼边与点线命中。</summary>
public sealed class AnnotationGeometryTests
{
    [Fact]
    public void NormalizeRectOrdersOppositeCorners()
    {
        RectangleF rect = AnnotationGeometry.NormalizeRect(new PointF(30, 40), new PointF(10, 10));

        Assert.Equal(10f, rect.X);
        Assert.Equal(10f, rect.Y);
        Assert.Equal(20f, rect.Width);
        Assert.Equal(30f, rect.Height);
    }

    [Theory]
    [InlineData(20, 8, 20, 20)]
    [InlineData(-20, 8, -20, 20)]
    [InlineData(5, -12, 12, -12)]
    public void ConstrainSquareUsesLongestSideAndKeepsDirection(float dx, float dy, float expectedOppositeX, float expectedOppositeY)
    {
        var start = new PointF(100, 100);

        RectangleF rect = AnnotationGeometry.ConstrainSquare(start, new PointF(100 + dx, 100 + dy));

        Assert.Equal(rect.Width, rect.Height);
        PointF opposite = new(start.X + dx >= start.X ? rect.Right : rect.Left, start.Y + dy >= start.Y ? rect.Bottom : rect.Top);
        Assert.Equal(expectedOppositeX, opposite.X - 100, 3);
        Assert.Equal(expectedOppositeY, opposite.Y - 100, 3);
    }

    [Theory]
    [InlineData(100.0, 8.0, 100.32, 0.0)]
    [InlineData(8.0, 100.0, 0.0, 100.32)]
    [InlineData(50.0, 48.0, 49.01, 49.01)]
    [InlineData(-50.0, 46.0, -48.04, 48.04)]
    public void ConstrainLineSnapsToEightDirectionsWhenShiftHeld(double dx, double dy, double expectedX, double expectedY)
    {
        var start = new PointF(10, 20);

        PointF result = AnnotationGeometry.ConstrainLine(start, new PointF(10 + (float)dx, 20 + (float)dy), true);

        Assert.Equal(expectedX, result.X - 10, 2);
        Assert.Equal(expectedY, result.Y - 20, 2);
        double originalLength = Math.Sqrt(dx * dx + dy * dy);
        double snappedLength = Math.Sqrt(Math.Pow(result.X - 10, 2) + Math.Pow(result.Y - 20, 2));
        Assert.Equal(originalLength, snappedLength, 2);
    }

    [Fact]
    public void ConstrainLineKeepsEndpointWithoutShift()
    {
        var current = new PointF(33.5f, 71.25f);
        PointF result = AnnotationGeometry.ConstrainLine(new PointF(0, 0), current, false);
        Assert.Equal(current, result);
    }

    [Fact]
    public void ConstrainLineWithZeroLengthReturnsCurrent()
    {
        var point = new PointF(5, 5);
        PointF result = AnnotationGeometry.ConstrainLine(point, point, true);
        Assert.Equal(point, result);
    }

    [Fact]
    public void ArrowWingsAreSymmetricAroundShaft()
    {
        PointF[] wings = AnnotationGeometry.ArrowWings(new PointF(100, 0), new PointF(0, 0), 20, 30);

        Assert.Equal(2, wings.Length);
        Assert.Equal(100 - 20 * Math.Cos(30 * Math.PI / 180), wings[0].X, 2);
        Assert.Equal(20 * Math.Sin(30 * Math.PI / 180), Math.Abs(wings[0].Y), 2);
        Assert.Equal(wings[0].X, wings[1].X, 2);
        Assert.Equal(-wings[0].Y, wings[1].Y, 2);
    }

    [Fact]
    public void DistanceToSegmentHandlesProjectionAndEndpoints()
    {
        Assert.Equal(3f, AnnotationGeometry.DistanceToSegment(new PointF(5, 3), new PointF(0, 0), new PointF(10, 0)), 3);
        Assert.Equal(5f, AnnotationGeometry.DistanceToSegment(new PointF(-3, 4), new PointF(0, 0), new PointF(10, 0)), 3);
        Assert.True(AnnotationGeometry.HitSegment(new PointF(5, 2), new PointF(0, 0), new PointF(10, 0), 3));
        Assert.False(AnnotationGeometry.HitSegment(new PointF(5, 4), new PointF(0, 0), new PointF(10, 0), 3));
    }

    [Fact]
    public void ScalePointsMapsOldBoundsIntoNewBounds()
    {
        PointF[] scaled = AnnotationGeometry.ScalePoints(
            new[] { new PointF(10, 10), new PointF(20, 20) },
            new RectangleF(10, 10, 10, 10),
            new RectangleF(0, 0, 40, 60));

        Assert.Equal(new PointF(0, 0), scaled[0]);
        Assert.Equal(new PointF(40, 60), scaled[1]);
    }

    [Fact]
    public void FormattingIsCultureInvariant()
    {
        PointF snapped = AnnotationGeometry.ConstrainLine(new PointF(0, 0), new PointF(10, 9.5f), true);
        Assert.Equal("9.75", snapped.X.ToString("0.00", CultureInfo.InvariantCulture));
    }
}
