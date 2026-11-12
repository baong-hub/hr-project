using FluentValidation;

namespace HR.Application.Common.Security;

/// <summary>
/// Chính sách mật khẩu dùng chung cho đăng ký, đặt lại mật khẩu (qua email hoặc admin) và tạo tài khoản,
/// để không còn đường nào đặt được mật khẩu yếu hơn quy định lúc đăng ký.
/// </summary>
public static class PasswordPolicy
{
    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Mật khẩu không được để trống")
            .MinimumLength(8).WithMessage("Mật khẩu tối thiểu 8 ký tự")
            .MaximumLength(50).WithMessage("Mật khẩu tối đa 50 ký tự")
            .Matches("[A-Z]").WithMessage("Mật khẩu phải chứa ít nhất một chữ hoa")
            .Matches("[a-z]").WithMessage("Mật khẩu phải chứa ít nhất một chữ thường")
            .Matches("[0-9]").WithMessage("Mật khẩu phải chứa ít nhất một chữ số");
}
