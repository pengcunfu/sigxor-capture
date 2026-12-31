namespace SigxorCapture.Core;

/// <summary>
/// 像素滤镜：分离式高斯模糊与方块化马赛克，直接操作 32bpp ARGB（BGRA 内存序）字节缓冲区。
/// </summary>
public static class ImageFilters
{
    /// <summary>
    /// 生成归一化的一维高斯卷积核，长度 2 * radius + 1。
    /// sigma 取 radius / 2，保证在给定半径处权重已接近 0。
    /// </summary>
    public static float[] BuildGaussianKernel(int radius)
    {
        if (radius <= 0)
            return new[] { 1f };

        int size = radius * 2 + 1;
        var kernel = new float[size];
        double sigma = Math.Max(0.5, radius / 2.0);
        double twoSigmaSq = 2.0 * sigma * sigma;
        double sum = 0;
        for (int i = 0; i < size; i++)
        {
            double d = i - radius;
            double w = Math.Exp(-(d * d) / twoSigmaSq);
            kernel[i] = (float)w;
            sum += w;
        }

        for (int i = 0; i < size; i++)
            kernel[i] = (float)(kernel[i] / sum);
        return kernel;
    }

    /// <summary>
    /// 对整块缓冲区做分离式高斯模糊（先水平后垂直），边缘像素按最近边界复制。
    /// 4 通道分别卷积，适合对已裁剪的局部补丁调用。
    /// </summary>
    public static void GaussianBlur(byte[] pixels, int width, int height, int stride, int radius)
    {
        if (radius <= 0 || width <= 0 || height <= 0)
            return;
        if (pixels.Length < stride * height)
            throw new ArgumentException("缓冲区小于 stride * height。", nameof(pixels));

        float[] kernel = BuildGaussianKernel(radius);
        int size = kernel.Length;
        int half = radius;
        // 水平结果按紧凑布局存（每行 width * 4 字节），便于垂直扫描。
        var temp = new float[width * height * 4];
        var row = new byte[width * 4];

        for (int y = 0; y < height; y++)
        {
            Buffer.BlockCopy(pixels, y * stride, row, 0, width * 4);
            int rowBase = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                float b = 0, g = 0, r = 0, a = 0;
                for (int k = 0; k < size; k++)
                {
                    int sx = Math.Clamp(x + k - half, 0, width - 1);
                    int idx = sx * 4;
                    float w = kernel[k];
                    b += row[idx] * w;
                    g += row[idx + 1] * w;
                    r += row[idx + 2] * w;
                    a += row[idx + 3] * w;
                }
                int o = rowBase + x * 4;
                temp[o] = b;
                temp[o + 1] = g;
                temp[o + 2] = r;
                temp[o + 3] = a;
            }
        }

        for (int y = 0; y < height; y++)
        {
            int destBase = y * stride;
            for (int x = 0; x < width; x++)
            {
                float b = 0, g = 0, r = 0, a = 0;
                for (int k = 0; k < size; k++)
                {
                    int sy = Math.Clamp(y + k - half, 0, height - 1);
                    int idx = sy * width * 4 + x * 4;
                    float w = kernel[k];
                    b += temp[idx] * w;
                    g += temp[idx + 1] * w;
                    r += temp[idx + 2] * w;
                    a += temp[idx + 3] * w;
                }
                int o = destBase + x * 4;
                pixels[o] = ClampByte(b);
                pixels[o + 1] = ClampByte(g);
                pixels[o + 2] = ClampByte(r);
                pixels[o + 3] = ClampByte(a);
            }
        }
    }

    /// <summary>
    /// 方块化像素聚类：把缓冲区按 blockSize 划分为不重叠方块，每块用块内平均颜色填充，
    /// 比起模糊更能彻底破坏文字等细节，且边缘保持硬朗的像素块感。
    /// </summary>
    public static void Pixelate(byte[] pixels, int width, int height, int stride, int blockSize)
    {
        if (blockSize <= 1 || width <= 0 || height <= 0)
            return;
        if (pixels.Length < stride * height)
            throw new ArgumentException("缓冲区小于 stride * height。", nameof(pixels));

        for (int by = 0; by < height; by += blockSize)
        {
            int yEnd = Math.Min(by + blockSize, height);
            for (int bx = 0; bx < width; bx += blockSize)
            {
                int xEnd = Math.Min(bx + blockSize, width);
                long sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                int count = (xEnd - bx) * (yEnd - by);
                for (int y = by; y < yEnd; y++)
                {
                    int rowBase = y * stride;
                    for (int x = bx; x < xEnd; x++)
                    {
                        int o = rowBase + x * 4;
                        sumB += pixels[o];
                        sumG += pixels[o + 1];
                        sumR += pixels[o + 2];
                        sumA += pixels[o + 3];
                    }
                }

                byte avgB = (byte)(sumB / count);
                byte avgG = (byte)(sumG / count);
                byte avgR = (byte)(sumR / count);
                byte avgA = (byte)(sumA / count);
                for (int y = by; y < yEnd; y++)
                {
                    int rowBase = y * stride;
                    for (int x = bx; x < xEnd; x++)
                    {
                        int o = rowBase + x * 4;
                        pixels[o] = avgB;
                        pixels[o + 1] = avgG;
                        pixels[o + 2] = avgR;
                        pixels[o + 3] = avgA;
                    }
                }
            }
        }
    }

    private static byte ClampByte(float value)
    {
        if (value <= 0) return 0;
        if (value >= 255) return 255;
        return (byte)MathF.Round(value);
    }
}
