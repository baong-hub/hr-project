using System;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Security;
using HR.Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Auth.Commands.ResetPasswordWithToken;

public record ResetPasswordWithTokenCommand(string Email, string Token, string NewPassword) : IRequest<bool>;

public class ResetPasswordWithTokenValidator : AbstractValidator<ResetPasswordWithTokenCommand>
{
    public ResetPasswordWithTokenValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Token).NotEmpty();
        RuleFor(x => x.NewPassword).StrongPassword();
    }
}

public class ResetPasswordWithTokenCommandHandler(
    IApplicationDbContext context,
    IPasswordHasher passwordHasher,
    ISessionValidationService sessionValidationService) : IRequestHandler<ResetPasswordWithTokenCommand, bool>
{
    public async Task<bool> Handle(ResetPasswordWithTokenCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Token))
        {
            throw new BadRequestException("INVALID_REQUEST", "Thông tin yêu cầu đặt lại mật khẩu không hợp lệ.");
        }

        var normalizedEmail = request.Email.Trim().ToLower();
        var user = await context.Users
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail && u.DeletedAt == null, cancellationToken);

        // [BUG-AUTH-03] DB lưu SHA-256 của token, không lưu token gốc
        if (user == null || !HR.Application.Common.Security.TokenHasher.Matches(user.PasswordResetToken, request.Token))
        {
            throw new BadRequestException("INVALID_TOKEN", "Mã khôi phục mật khẩu không hợp lệ hoặc đã qua sử dụng.");
        }

        // [BUG-AUTH-03] Token không có hạn (dữ liệu cũ/nhập tay) coi như không hợp lệ
        if (!user.PasswordResetTokenExpiresAt.HasValue)
        {
            throw new BadRequestException("INVALID_TOKEN", "Mã khôi phục mật khẩu không hợp lệ hoặc đã qua sử dụng.");
        }

        if (user.PasswordResetTokenExpiresAt.Value < DateTime.UtcNow)
        {
            throw new BadRequestException("TOKEN_EXPIRED", "Mã khôi phục mật khẩu đã hết hạn. Vui lòng gửi lại yêu cầu mới.");
        }

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        user.PasswordResetToken = null;
        user.PasswordResetTokenExpiresAt = null;

        // Đặt lại mật khẩu = đăng xuất mọi thiết bị (nếu tài khoản bị chiếm, kẻ gian mất quyền truy cập ngay)
        await context.RevokeAllSessionsAsync(sessionValidationService, user.Id, user.Id, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
