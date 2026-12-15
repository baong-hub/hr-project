using System.Net;
using System.Text.Json;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Models;

namespace HR.API.Middleware;

public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger, IHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task Invoke(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An unhandled exception has occurred.");
            await HandleExceptionAsync(context, ex, _environment);
        }
    }

    private static string GetLanguage(HttpContext context)
    {
        var lang = context.Request.Headers["Accept-Language"].ToString();
        if (string.IsNullOrEmpty(lang)) return "vi";
        lang = lang.Split(',')[0].Split(';')[0].Trim().ToLower();
        return lang.StartsWith("en") ? "en" : "vi";
    }

    // Tạo 1 lần (static) thay vì dựng lại dictionary ở mỗi exception
    private static readonly Dictionary<string, string> Translations = new(StringComparer.OrdinalIgnoreCase)
    {
            // Core errors
            { "An unexpected error occurred.", "An unexpected error occurred." },
            { "Có lỗi xảy ra trên hệ thống.", "An unexpected error occurred." },
            { "Dữ liệu không hợp lệ.", "Validation failed." },
            { "Bạn không có quyền thực hiện hành động này.", "You do not have permission to perform this action." },
            
            // Customer Validation / Business errors
            { "Số điện thoại khách hàng hoặc người thân là bắt buộc", "Customer or relative phone number is required" },
            { "Số điện thoại không hợp lệ (từ 7 đến 15 chữ số, hỗ trợ mã quốc tế)", "Invalid phone number (7 to 15 digits, supports international format)" },
            { "Số điện thoại người thân không hợp lệ (từ 7 đến 15 chữ số, hỗ trợ mã quốc tế)", "Invalid relative phone number (7 to 15 digits, supports international format)" },
            { "Email không hợp lệ", "Invalid email address" },
            { "Vui lòng chọn giới tính", "Please select gender" },
            { "Nguồn đến là bắt buộc", "Source is required" },
            { "Nguồn giới thiệu là bắt buộc", "Referral source is required" },
            { "Vui lòng chọn nhân viên liên kết", "Please select linked employee" },
            { "Số điện thoại đã tồn tại trong hệ thống", "Phone number already exists in the system" },
            { "Khách hàng đang có chỉ định cận lâm sàng chưa thực hiện. Bạn có muốn cập nhật thông tin?", "This customer has pending laboratory executions. Do you want to update them?" },
            
            // New Customer & Appointment & Reception errors
            { "Bạn không có quyền thao tác tại chi nhánh này.", "You do not have permission to operate in this branch." },
            { "Mã khách hàng đã tồn tại trên hệ thống.", "Customer code already exists in the system." },
            { "Số điện thoại đã tồn tại trên hệ thống.", "Phone number already exists in the system." },
            { "Email đã tồn tại trên hệ thống.", "Email already exists in the system." },
            { "Bạn không có quyền thao tác khách hàng thuộc chi nhánh này.", "You do not have permission to operate on customers of this branch." },
            { "Khách hàng này có phiếu xét nghiệm đang chờ thực hiện. Bạn có muốn cập nhật lại khoảng tham chiếu của kết quả xét nghiệm theo giới tính mới không?", "This customer has pending laboratory executions. Do you want to update the reference ranges of the test results according to the new gender?" },
            { "Họ tên không được để trống", "Full name cannot be empty" },
            { "Họ tên tối đa 255 ký tự", "Full name can be at most 255 characters" },
            { "Giới tính không hợp lệ", "Invalid gender" },
            { "Số điện thoại không hợp lệ", "Invalid phone number" },
            { "Mã khách hàng tối đa 50 ký tự", "Customer code can be at most 50 characters" },
            { "Nhân viên liên kết là bắt buộc đối với loại khách hàng này", "Linked staff is required for this customer type" },
            { "ID không hợp lệ", "Invalid ID" },
            { "Mã khách hàng không được để trống", "Customer code cannot be empty" },
            { "Mã khách hàng không được để trống.", "Customer code cannot be empty." },
            { "Vui lòng chọn ít nhất một dịch vụ.", "Please select at least one service." },
            { "Thời gian bắt đầu không được để trống.", "Start time cannot be empty." },
            { "Thời gian kết thúc không được để trống.", "End time cannot be empty." },
            { "Nội dung không được để trống.", "Content cannot be empty." },
            { "Số lượng phải lớn hơn 0.", "Quantity must be greater than 0." },
            { "Vui lòng chọn hoặc nhập lý do tư vấn thất bại.", "Please select or enter the reason for consultation failure." }
        };

    private static string TranslateMessage(string msg, string lang)
    {
        if (lang != "en") return msg;
        return Translations.TryGetValue(msg, out var translated) ? translated : msg;
    }

    private static Task HandleExceptionAsync(HttpContext context, Exception exception, IHostEnvironment environment)
    {
        var lang = GetLanguage(context);
        var code = HttpStatusCode.InternalServerError;
        var defaultMsg = lang == "en" ? "An unexpected error occurred." : "Có lỗi xảy ra trên hệ thống.";
        var result = ApiResponse<object>.Fail("SERVER_ERROR", defaultMsg);

        // Chỉ hiển thị stack trace và chi tiết exception trong môi trường Development
        if (environment.IsDevelopment())
        {
            var errorDetails = new List<ApiErrorDetail>
            {
                new ApiErrorDetail { Field = "Exception", Message = TranslateMessage(exception.Message, lang) },
                new ApiErrorDetail { Field = "StackTrace", Message = exception.StackTrace ?? "" }
            };

            if (exception.InnerException != null)
            {
                errorDetails.Add(new ApiErrorDetail { Field = "InnerException", Message = TranslateMessage(exception.InnerException.Message, lang) });
            }

            result.Error!.Details = errorDetails;
        }

        switch (exception)
        {
            case HR.Application.Common.Exceptions.ValidationException validationException:
                code = HttpStatusCode.BadRequest;
                var details = validationException.Errors.SelectMany(x => x.Value.Select(v => new ApiErrorDetail 
                { 
                    Field = x.Key, 
                    Message = TranslateMessage(v, lang) 
                })).ToList();
                
                var valMsg = lang == "en" ? "Validation failed." : "Dữ liệu không hợp lệ.";
                result = ApiResponse<object>.Fail("VALIDATION_FAILED", valMsg, details);
                break;
            case NotFoundException notFoundException:
                code = HttpStatusCode.NotFound;
                result = ApiResponse<object>.Fail(notFoundException.Code, TranslateMessage(notFoundException.Message, lang));
                break;
            case ConflictException conflictException:
                code = HttpStatusCode.Conflict;
                result = ApiResponse<object>.Fail(conflictException.Code, TranslateMessage(conflictException.Message, lang));
                break;
            case BadRequestException badRequestException:
                code = HttpStatusCode.BadRequest;
                result = ApiResponse<object>.Fail(badRequestException.Code, TranslateMessage(badRequestException.Message, lang));
                break;
            case ForbiddenException forbiddenException:
                code = HttpStatusCode.Forbidden;
                var forbiddenMsg = lang == "en" ? "You do not have permission to perform this action." : forbiddenException.Message;
                result = ApiResponse<object>.Fail("FORBIDDEN", TranslateMessage(forbiddenMsg, lang));
                break;
            case UnauthorizedException unauthorizedException:
                code = HttpStatusCode.Unauthorized;
                result = ApiResponse<object>.Fail(unauthorizedException.Code, TranslateMessage(unauthorizedException.Message, lang));
                break;
            case UnauthorizedAccessException:
                code = HttpStatusCode.Unauthorized;
                result = ApiResponse<object>.Fail("UNAUTHORIZED", lang == "en" ? "Please sign in to continue." : "Vui lòng đăng nhập để tiếp tục.");
                break;
            // Vi phạm unique index (vd. bấm nộp hồ sơ 2 lần) / khóa ngoại: trả 409 thay vì 500
            case Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: MySqlConnector.MySqlException { ErrorCode: MySqlConnector.MySqlErrorCode.DuplicateKeyEntry } }:
                code = HttpStatusCode.Conflict;
                result = ApiResponse<object>.Fail("DUPLICATE_ENTRY", lang == "en" ? "This record already exists." : "Dữ liệu này đã tồn tại.");
                break;
            case Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: MySqlConnector.MySqlException { ErrorCode: MySqlConnector.MySqlErrorCode.RowIsReferenced2 } }:
                code = HttpStatusCode.Conflict;
                result = ApiResponse<object>.Fail("RECORD_IN_USE", lang == "en" ? "This record is in use and cannot be deleted." : "Dữ liệu đang được sử dụng nên không thể xóa.");
                break;
        }

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = (int)code;

        return context.Response.WriteAsync(JsonSerializer.Serialize(result, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }
}

