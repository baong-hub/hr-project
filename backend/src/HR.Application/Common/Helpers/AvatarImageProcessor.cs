using SkiaSharp;

namespace HR.Application.Common.Helpers;

public static class AvatarImageProcessor
{
    /// <summary>
    /// Giải mã ảnh upload, cắt vuông chính giữa và thu nhỏ về size x size, mã hóa lại thành PNG.
    /// Re-encode loại bỏ mọi payload/metadata nhúng trong file gốc. Trả null nếu không phải ảnh hợp lệ.
    /// </summary>
    public static byte[]? CropAndResizeToPng(Stream input, int size = 300)
    {
        using var original = SKBitmap.Decode(input);
        if (original == null || original.Width == 0 || original.Height == 0) return null;

        var side = Math.Min(original.Width, original.Height);
        var cropRect = SKRectI.Create((original.Width - side) / 2, (original.Height - side) / 2, side, side);

        using var cropped = new SKBitmap(side, side);
        if (!original.ExtractSubset(cropped, cropRect)) return null;

        using var resized = cropped.Resize(new SKImageInfo(size, size), new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (resized == null) return null;

        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
