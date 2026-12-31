using System.Globalization;
using SigxorCapture.Core;

namespace SigxorCapture.Tests;

/// <summary>像素滤镜：高斯卷积核、分离式模糊与方块马赛克。</summary>
public sealed class ImageFiltersTests
{
    [Fact]
    public void BuildGaussianKernelIsNormalizedAndSymmetric()
    {
        float[] kernel = ImageFilters.BuildGaussianKernel(4);

        Assert.Equal(9, kernel.Length);
        Assert.Equal(1f, kernel.Sum(), 4);
        for (int i = 0; i < kernel.Length; i++)
            Assert.Equal(kernel[i], kernel[kernel.Length - 1 - i], 5);
        Assert.True(kernel[4] > kernel[0]);
        Assert.Equal("1", kernel.Sum().ToString("0", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void GaussianBlurKeepsFlatColorUnchanged()
    {
        const int w = 8, h = 6;
        byte[] pixels = MakeSolid(w, h, 40, 80, 120, 255);

        ImageFilters.GaussianBlur(pixels, w, h, w * 4, 3);

        for (int i = 0; i < pixels.Length; i += 4)
        {
            Assert.Equal(40, pixels[i]);
            Assert.Equal(80, pixels[i + 1]);
            Assert.Equal(120, pixels[i + 2]);
            Assert.Equal(255, pixels[i + 3]);
        }
    }

    [Fact]
    public void GaussianBlurSpreadsSharpEdgeAcrossPixels()
    {
        const int w = 11, h = 5;
        byte[] pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                byte v = x < 5 ? (byte)0 : (byte)255;
                pixels[o] = v;
                pixels[o + 1] = v;
                pixels[o + 2] = v;
                pixels[o + 3] = 255;
            }
        }

        ImageFilters.GaussianBlur(pixels, w, h, w * 4, 2);

        int edgeLeft = (2 * w + 4) * 4;
        int edgeRight = (2 * w + 5) * 4;
        Assert.True(pixels[edgeLeft] > 0 && pixels[edgeLeft] < 255);
        Assert.True(pixels[edgeRight] > 0 && pixels[edgeRight] < 255);
        Assert.Equal(0, pixels[(2 * w + 0) * 4]);
        Assert.Equal(255, pixels[(2 * w + 10) * 4]);
        Assert.Equal(255, pixels[edgeLeft] + pixels[edgeRight]);
    }

    [Fact]
    public void PixelateAveragesEachBlockIntoUniformSquares()
    {
        const int w = 4, h = 4;
        byte[] pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                pixels[o] = (byte)(x < 2 ? 0 : 100);
                pixels[o + 1] = (byte)(y < 2 ? 0 : 200);
                pixels[o + 2] = 50;
                pixels[o + 3] = 255;
            }
        }

        ImageFilters.Pixelate(pixels, w, h, w * 4, 2);

        int topLeft = 0;
        Assert.Equal(0, pixels[topLeft]);
        Assert.Equal(0, pixels[topLeft + 1]);
        Assert.Equal(50, pixels[topLeft + 2]);
        int topRight = (0 * w + 2) * 4;
        Assert.Equal(100, pixels[topRight]);
        int bottomLeft = (2 * w + 0) * 4;
        Assert.Equal(200, pixels[bottomLeft + 1]);
        int bottomRight = (3 * w + 3) * 4;
        Assert.Equal(100, pixels[bottomRight]);
        Assert.Equal(200, pixels[bottomRight + 1]);
        Assert.Equal(pixels[topLeft], pixels[(1 * w + 1) * 4]);
    }

    [Fact]
    public void PixelateIgnoresNonPositiveBlockSize()
    {
        byte[] original = MakeSolid(2, 2, 1, 2, 3, 4);
        byte[] copy = (byte[])original.Clone();

        ImageFilters.Pixelate(original, 2, 2, 8, 1);

        Assert.Equal(copy, original);
    }

    private static byte[] MakeSolid(int w, int h, byte b, byte g, byte r, byte a)
    {
        byte[] pixels = new byte[w * h * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = a;
        }
        return pixels;
    }
}
