namespace HR.Application.Common.Settings;

/// <summary>
/// Khoá cấu hình tích hợp (bảng setting_configs) nhập trên trang "Cấu hình hệ thống".
/// Thứ tự ưu tiên khi đọc: giá trị admin nhập trên phần mềm → nếu trống thì lấy file cấu hình (.env / appsettings).
/// Không đưa vào đây các khoá hạ tầng (JWT, khoá mã hoá, chuỗi kết nối DB, CORS): chúng phải nằm ở cấu hình máy chủ.
/// </summary>
public static class SystemConfigKeys
{
    // AI (Gemini)
    public const string GeminiApiKey = "ai.gemini_api_key";
    public const string GeminiModel = "ai.gemini_model";
    public const string GeminiFallbackModel = "ai.gemini_fallback_model";

    // SMTP
    public const string SmtpHost = "smtp.host";
    public const string SmtpPort = "smtp.port";
    public const string SmtpUsername = "smtp.username";
    public const string SmtpPassword = "smtp.password";
    public const string SmtpEnableSsl = "smtp.enable_ssl";
    public const string SmtpFromEmail = "smtp.from_email";
    public const string SmtpFromName = "smtp.from_name";

    // Zalo ZNS
    public const string ZaloEnabled = "zalo.enabled";
    public const string ZaloSimulationMode = "zalo.simulation_mode";
    public const string ZaloAppId = "zalo.app_id";
    public const string ZaloOaId = "zalo.oa_id";
    public const string ZaloAccessToken = "zalo.access_token";
    public const string ZaloTemplateInterviewInvite = "zalo.template_interview_invite";
    public const string ZaloTemplateOfferIssued = "zalo.template_offer_issued";

    // Thanh toán
    public const string PaymentWebhookSecret = "payment.webhook_secret";

    /// <summary>Khoá trong DB → khoá IConfiguration dự phòng (.env được ánh xạ sang các khoá này khi khởi động).</summary>
    public static readonly IReadOnlyDictionary<string, string> FallbackConfigKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [GeminiApiKey] = "Gemini:ApiKey",
        [GeminiModel] = "Gemini:Model",
        [GeminiFallbackModel] = "Gemini:FallbackModel",
        [SmtpHost] = "Smtp:Host",
        [SmtpPort] = "Smtp:Port",
        [SmtpUsername] = "Smtp:Username",
        [SmtpPassword] = "Smtp:Password",
        [SmtpEnableSsl] = "Smtp:EnableSsl",
        [SmtpFromEmail] = "Smtp:FromEmail",
        [SmtpFromName] = "Smtp:FromName",
        [ZaloEnabled] = "ZaloZns:Enabled",
        [ZaloSimulationMode] = "ZaloZns:IsSimulationMode",
        [ZaloAppId] = "ZaloZns:AppId",
        [ZaloOaId] = "ZaloZns:OaId",
        [ZaloAccessToken] = "ZaloZns:AccessToken",
        [ZaloTemplateInterviewInvite] = "ZaloZns:Templates:InterviewInvite",
        [ZaloTemplateOfferIssued] = "ZaloZns:Templates:OfferIssued",
        [PaymentWebhookSecret] = "Payment:WebhookSecret",
    };

    /// <summary>Khoá bí mật: mã hoá khi lưu, không bao giờ trả giá trị thật về trình duyệt.</summary>
    public static bool IsSensitive(string key) =>
        key.Contains("password", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("api_key", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("apikey", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("token", StringComparison.OrdinalIgnoreCase);

    public const string MaskedValue = "******";

    /// <summary>Giá trị coi như "chưa nhập": rỗng, chuỗi che, hoặc placeholder seed kiểu ***REDACTED_...***.</summary>
    public static bool IsEmptyOrPlaceholder(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value == MaskedValue ||
        value.StartsWith("***", StringComparison.Ordinal);
}
