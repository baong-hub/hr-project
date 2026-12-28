using System.Threading;
using System.Threading.Tasks;
using HR.Application.Auth.Verification;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Auth.Commands.ResendVerificationEmail;

public record ResendVerificationEmailCommand(string Email) : IRequest<bool>;

public class ResendVerificationEmailCommandHandler(
    IApplicationDbContext context,
    IBackgroundEmailQueue emailQueue,
    Microsoft.Extensions.Configuration.IConfiguration configuration) : IRequestHandler<ResendVerificationEmailCommand, bool>
{
    public async Task<bool> Handle(ResendVerificationEmailCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            throw new BadRequestException("INVALID_EMAIL", "Địa chỉ email không được để trống.");
        }

        var normalizedEmail = request.Email.Trim().ToLower();
        var user = await context.Users
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail && u.DeletedAt == null, cancellationToken);

        if (user == null)
        {
            // Bảo mật: không tiết lộ email tồn tại hay không
            return true;
        }

        if (user.IsEmailVerified)
        {
            return true;
        }

        var token = EmailVerificationMailer.IssueToken(user);
        await context.SaveChangesAsync(cancellationToken);

        // [BUG-AUTH-04] Đưa vào hàng đợi, không chờ SMTP
        await EmailVerificationMailer.QueueAsync(emailQueue, configuration, user, token, cancellationToken);
        return true;
    }
}
