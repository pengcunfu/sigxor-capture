namespace SigxorCapture.Core;

/// <summary>
/// 滚动长截图拼接算法：在前后两帧之间寻找最大的垂直重叠行数，并把新帧多出的底部行追加到长图。
/// 对 32bpp 像素缓冲区做抽样比较，允许少量容差（光标、压缩噪点、抗锯齿差异）。
/// </summary>
public static class ScrollStitcher
{
    /// <summary>
    /// 在 <paramref name="previous"/> 的底部与 <paramref name="next"/> 的顶部之间查找垂直重叠行数。
    /// 从最大可能重叠开始向下搜索，返回首个（最大的）满足失配比例阈值的 k；找不到返回 0。
    /// </summary>
    public static int FindOverlap(
        byte[] previous, int prevWidth, int prevHeight, int prevStride,
        byte[] next, int nextWidth, int nextHeight, int nextStride,
        int maxOverlap = -1,
        int sampleStep = 4,
        int tolerance = 16,
        float maxMismatchRatio = 0.02f)
    {
        if (prevWidth != nextWidth || prevWidth <= 0 || prevHeight <= 0 || nextHeight <= 0)
            return 0;
        if (previous.Length < prevStride * prevHeight || next.Length < nextStride * nextHeight)
            return 0;

        int limit = maxOverlap < 0 ? Math.Min(prevHeight, nextHeight) : Math.Min(maxOverlap, Math.Min(prevHeight, nextHeight));
        if (limit <= 0)
            return 0;

        sampleStep = Math.Max(1, sampleStep);
        int maxMismatches = (int)Math.Floor(prevWidth * limit / (double)sampleStep * maxMismatchRatio);
        if (maxMismatchRatio > 0 && maxMismatches < 1)
            maxMismatches = 1;

        for (int k = limit; k >= 1; k--)
        {
            if (!RowMatches(previous, prevStride, prevHeight - k, next, nextStride, 0, prevWidth, sampleStep, tolerance))
                continue;
            if (k > 2 && !RowMatches(previous, prevStride, prevHeight - 1, next, nextStride, k - 1, prevWidth, sampleStep, tolerance))
                continue;
            if (k > 2 && !RowMatches(previous, prevStride, prevHeight - k / 2, next, nextStride, k / 2, prevWidth, sampleStep, tolerance))
                continue;

            if (VerifyOverlap(previous, prevStride, prevHeight - k, next, nextStride, 0, prevWidth, k, sampleStep, tolerance, maxMismatches))
                return k;
        }

        return 0;
    }

    /// <summary>两帧是否几乎完全相同（滚动到底 / 滚轮未生效时用于终止）。</summary>
    public static bool FramesEqual(
        byte[] a, int width, int heightA, int strideA,
        byte[] b, int heightB, int strideB,
        int sampleStep = 4,
        int tolerance = 8)
    {
        if (width <= 0 || heightA != heightB)
            return false;
        if (a.Length < strideA * heightA || b.Length < strideB * heightB)
            return false;

        sampleStep = Math.Max(1, sampleStep);
        int total = 0;
        int mismatches = 0;
        for (int y = 0; y < heightA; y++)
        {
            int rowA = y * strideA;
            int rowB = y * strideB;
            for (int x = 0; x < width; x += sampleStep)
            {
                int oa = rowA + x * 4;
                int ob = rowB + x * 4;
                total++;
                if (Math.Abs(a[oa] - b[ob]) > tolerance
                    || Math.Abs(a[oa + 1] - b[ob + 1]) > tolerance
                    || Math.Abs(a[oa + 2] - b[ob + 2]) > tolerance)
                {
                    mismatches++;
                }
            }
        }

        return total == 0 || mismatches <= total / 500;
    }

    private static bool RowMatches(
        byte[] a, int strideA, int rowA,
        byte[] b, int strideB, int rowB,
        int width, int sampleStep, int tolerance)
    {
        int baseA = rowA * strideA;
        int baseB = rowB * strideB;
        for (int x = 0; x < width; x += sampleStep)
        {
            int oa = baseA + x * 4;
            int ob = baseB + x * 4;
            if (Math.Abs(a[oa] - b[ob]) > tolerance
                || Math.Abs(a[oa + 1] - b[ob + 1]) > tolerance
                || Math.Abs(a[oa + 2] - b[ob + 2]) > tolerance)
            {
                return false;
            }
        }
        return true;
    }

    private static bool VerifyOverlap(
        byte[] a, int strideA, int startRowA,
        byte[] b, int strideB, int startRowB,
        int width, int overlapRows, int sampleStep, int tolerance, int maxMismatches)
    {
        int mismatches = 0;
        for (int row = 0; row < overlapRows; row++)
        {
            int baseA = (startRowA + row) * strideA;
            int baseB = (startRowB + row) * strideB;
            for (int x = 0; x < width; x += sampleStep)
            {
                int oa = baseA + x * 4;
                int ob = baseB + x * 4;
                if (Math.Abs(a[oa] - b[ob]) > tolerance
                    || Math.Abs(a[oa + 1] - b[ob + 1]) > tolerance
                    || Math.Abs(a[oa + 2] - b[ob + 2]) > tolerance)
                {
                    mismatches++;
                    if (mismatches > maxMismatches)
                        return false;
                }
            }
        }
        return true;
    }
}
