using System;

namespace HR.Domain.Entities;

/// <summary>Yêu cầu liên hệ / hỗ trợ gửi từ trang "Liên hệ" (khách chưa đăng nhập cũng gửi được).</summary>
public class ContactRequest
{
    public int Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    /// <summary>SUPPORT | SALES | REPORT | PRIVACY</summary>
    public string Topic { get; set; } = "SUPPORT";
    public string Message { get; set; } = string.Empty;
    public int? UserId { get; set; }
    public string? IpAddress { get; set; }
    /// <summary>NEW | HANDLED</summary>
    public string Status { get; set; } = "NEW";
    public DateTime CreatedAt { get; set; }
}
