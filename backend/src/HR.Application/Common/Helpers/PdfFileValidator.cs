namespace HR.Application.Common.Helpers;

public static class PdfFileValidator
{
    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();

    /// <summary>
    /// Chỉ chấp nhận file có đuôi .pdf VÀ nội dung bắt đầu bằng "%PDF-".
    /// Không tin Content-Type do client gửi lên (có thể giả mạo để upload .html/.svg gây XSS).
    /// </summary>
    public static async Task<bool> IsPdfAsync(string fileName, Stream content, CancellationToken cancellationToken = default)
    {
        if (!string.Equals(Path.GetExtension(fileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            return false;

        var header = new byte[PdfMagic.Length];
        var read = await content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        if (content.CanSeek) content.Position = 0;

        return read == header.Length && header.AsSpan().SequenceEqual(PdfMagic);
    }
}
