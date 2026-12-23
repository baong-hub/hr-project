using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace HR.Application.Common.Helpers;

public static class PdfFileValidator
{
    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();

    /// <summary>
    /// Chỉ chấp nhận file có đuôi .pdf VÀ nội dung chứa magic bytes "%PDF-" trong 1024 bytes đầu tiên
    /// theo tiêu chuẩn PDF ISO 32000-1 (cho phép tiền tố BOM, khoảng trắng, dấu xuống dòng \r\n do một số công cụ xuất PDF tạo ra).
    /// </summary>
    public static async Task<bool> IsPdfAsync(string fileName, Stream content, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName) || !string.Equals(Path.GetExtension(fileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            return false;

        var initialPosition = content.CanSeek ? content.Position : 0;

        try
        {
            var buffer = new byte[1024];
            var totalRead = 0;
            while (totalRead < buffer.Length)
            {
                var bytesRead = await content.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken);
                if (bytesRead == 0) break;
                totalRead += bytesRead;
            }

            if (totalRead < PdfMagic.Length)
                return false;

            var span = buffer.AsSpan(0, totalRead);
            var magicIndex = span.IndexOf(PdfMagic);

            // %PDF- phải xuất hiện trong 1024 bytes đầu tiên
            if (magicIndex < 0)
                return false;

            // Kiểm tra các byte đứng trước %PDF-: chỉ cho phép BOM, khoảng trắng, dấu xuống dòng hoặc comment (%)
            // Chống tuyệt đối file giả mạo HTML/SVG/XML (chứa <html, <script, <?xml, <svg)
            var preamble = span[..magicIndex];
            var inComment = false;
            foreach (var b in preamble)
            {
                if (inComment)
                {
                    // [BUG-CV-02] Dòng comment (%...) được bỏ qua tới hết dòng; vẫn chặn '<' để không lọt HTML/SVG/XML
                    if (b == 0x0D || b == 0x0A) { inComment = false; continue; }
                    if (b == 0x3C) return false;
                    continue;
                }

                // Cho phép: space (0x20), tab (0x09), CR (0x0D), LF (0x0A), UTF-8 BOM (0xEF, 0xBB, 0xBF)
                if (b == 0x20 || b == 0x09 || b == 0x0D || b == 0x0A ||
                    b == 0xEF || b == 0xBB || b == 0xBF)
                {
                    continue;
                }
                if (b == 0x25) { inComment = true; continue; } // % mở comment
                return false;
            }

            return true;
        }
        finally
        {
            if (content.CanSeek)
            {
                content.Position = initialPosition;
            }
        }
    }
}
