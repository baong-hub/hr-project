using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace HR.Application.Common.Interfaces;

public interface IStorageService
{
    Task<string> UploadFileAsync(Stream fileStream, string fileName, string contentType, string folder = "uploads", CancellationToken cancellationToken = default);
    Task<bool> DeleteFileAsync(string fileUrl, CancellationToken cancellationToken = default);
    string GetFileUrl(string relativePath);

    /// <summary>
    /// Tệp nội bộ (đường dẫn dạng /uploads/...) còn trên máy chủ hay không.
    /// URL ngoài (http/https) không kiểm được nên coi là còn; URL rỗng hoặc trỏ ra ngoài wwwroot coi là không có.
    /// </summary>
    bool FileExists(string? fileUrl);
}

public static class StorageServiceExtensions
{
    /// <summary>Có đường dẫn tệp nhưng tệp không còn trên máy chủ (bị mất / đã xoá) → giao diện không nên mở link.</summary>
    public static bool IsFileMissing(this IStorageService storage, string? fileUrl) =>
        !string.IsNullOrWhiteSpace(fileUrl) && !storage.FileExists(fileUrl);
}
