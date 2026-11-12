namespace HR.Application.Common.Interfaces;

/// <summary>
/// Ký / xác thực token cho link công khai (mở được không cần đăng nhập, vd. link tải lịch .ics trong email)
/// để không ai đoán id tuần tự mà đọc được dữ liệu.
/// </summary>
public interface IUrlSigner
{
    string Sign(string purpose, int id);
    bool Verify(string purpose, int id, string? token);
}
