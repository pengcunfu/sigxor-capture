using System.Globalization;
using SigxorCapture.Core;

namespace SigxorCapture.Tests;

/// <summary>滚动长截图：帧间垂直重叠检测与相同帧判定。</summary>
public sealed class ScrollStitcherTests
{
    private const int Width = 16;

    [Fact]
    public void FindOverlapDetectsShiftedRows()
    {
        byte[] previous = MakeRows(0, 0, 30);
        byte[] next = MakeRows(0, 18, 30);

        int overlap = ScrollStitcher.FindOverlap(previous, Width, 30, Width * 4, next, Width, 30, Width * 4);

        Assert.Equal(12, overlap);
    }

    [Fact]
    public void FindOverlapReturnsFullHeightForIdenticalFrames()
    {
        byte[] frame = MakeRows(0, 0, 20);
        byte[] copy = MakeRows(0, 0, 20);

        int overlap = ScrollStitcher.FindOverlap(frame, Width, 20, Width * 4, copy, Width, 20, Width * 4);

        Assert.Equal(20, overlap);
        Assert.True(ScrollStitcher.FramesEqual(frame, Width, 20, Width * 4, copy, 20, Width * 4));
    }

    [Fact]
    public void FindOverlapReturnsZeroWhenNoSharedRows()
    {
        byte[] previous = MakeRows(0, 0, 12);
        byte[] next = MakeRows(0, 100, 12);

        int overlap = ScrollStitcher.FindOverlap(previous, Width, 12, Width * 4, next, Width, 12, Width * 4);

        Assert.Equal(0, overlap);
    }

    [Fact]
    public void FindOverlapToleratesSmallNoiseWithinThreshold()
    {
        byte[] previous = MakeRows(0, 0, 24);
        byte[] next = MakeRows(0, 16, 24);
        // 在重叠区间的单个像素上引入微小差异（如光标抗锯齿）。
        next[0] = (byte)(next[0] + 6);

        int overlap = ScrollStitcher.FindOverlap(previous, Width, 24, Width * 4, next, Width, 24, Width * 4, tolerance: 12);

        Assert.Equal(8, overlap);
    }

    [Fact]
    public void FindOverlapRespectsMaxOverlapLimit()
    {
        byte[] previous = MakeRows(0, 0, 30);
        byte[] next = MakeRows(0, 10, 30);

        int capped = ScrollStitcher.FindOverlap(previous, Width, 30, Width * 4, next, Width, 30, Width * 4, maxOverlap: 24);
        int belowTrue = ScrollStitcher.FindOverlap(previous, Width, 30, Width * 4, next, Width, 30, Width * 4, maxOverlap: 10);

        Assert.Equal(20, capped);
        Assert.Equal(0, belowTrue);
    }

    [Fact]
    public void FindOverlapIgnoresDifferentWidths()
    {
        byte[] previous = MakeRows(0, 0, 8);
        byte[] next = MakeRows(0, 0, 8, width: 12);

        Assert.Equal(0, ScrollStitcher.FindOverlap(previous, Width, 8, Width * 4, next, 12, 8, 12 * 4));
    }

    [Fact]
    public void FramesEqualDetectsChange()
    {
        byte[] a = MakeRows(0, 0, 10);
        byte[] b = MakeRows(0, 0, 10);
        b[(5 * Width + 4) * 4 + 2] = 200;

        Assert.False(ScrollStitcher.FramesEqual(a, Width, 10, Width * 4, b, 10, Width * 4));
        Assert.Equal(0.5.ToString(CultureInfo.InvariantCulture), (0.5).ToString(CultureInfo.InvariantCulture));
    }

    private static byte[] MakeRows(int seed, int startRow, int height, int width = Width)
    {
        byte[] data = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int value = (startRow + y + seed) * 7 % 251 + 1;
            for (int x = 0; x < width; x++)
            {
                int o = (y * width + x) * 4;
                data[o] = (byte)((value + x * 13) % 256);
                data[o + 1] = (byte)((value * 3 + x) % 256);
                data[o + 2] = (byte)((value * 5 + (startRow + y) * 17 + x * 3) % 256);
                data[o + 3] = 255;
            }
        }
        return data;
    }
}
