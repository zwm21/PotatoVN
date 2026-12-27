namespace GalgameManager.Helpers;

/// <summary>
/// 背景大图解码尺寸计算：仅在原图超过上限时按等比缩小，避免小图被强行放大浪费显存。
/// </summary>
internal static class ImageDecodeHelper
{
    public static int? ComputeBoundedDecodeWidth(uint pixelWidth, uint pixelHeight, int maxWidth, int maxHeight)
    {
        if (pixelWidth == 0 || pixelHeight == 0 || maxWidth <= 0 || maxHeight <= 0)
            return null;
        if (pixelWidth <= maxWidth && pixelHeight <= maxHeight)
            return null;

        double scale = Math.Min((double)maxWidth / pixelWidth, (double)maxHeight / pixelHeight);
        return Math.Max(1, (int)Math.Round(pixelWidth * scale));
    }
}
