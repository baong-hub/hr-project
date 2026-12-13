using System.Net;
using FluentValidation;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace HR.Application.Contact;

/// <summary>Lưu yêu cầu liên hệ và gửi email thông báo cho bộ phận hỗ trợ.</summary>
public record SubmitContactRequestCommand(string FullName, string Email, string? Phone, string Topic, string Message) : IRequest<SubmitContactRequestResult>;

public sealed record SubmitContactRequestResult(int Id, bool EmailSent);

public class SubmitContactRequestValidator : AbstractValidator<SubmitContactRequestCommand>
{
    public static readonly string[] Topics = ["SUPPORT", "SALES", "REPORT", "PRIVACY"];

    public SubmitContactRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().WithMessage("Vui lòng nhập họ tên.").MaximumLength(100);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().WithMessage("Email không hợp lệ.").MaximumLength(255);
        RuleFor(x => x.Phone).MaximumLength(20).Matches(@"^[0-9+\-\s()]*$").WithMessage("Số điện thoại không hợp lệ.");
        RuleFor(x => x.Topic).Must(t => Topics.Contains(t)).WithMessage("Chủ đề không hợp lệ.");
        RuleFor(x => x.Message).NotEmpty().WithMessage("Vui lòng nhập nội dung.").MinimumLength(10).WithMessage("Nội dung tối thiểu 10 ký tự.").MaximumLength(4000);
    }
}

public class SubmitContactRequestCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUser,
    IEmailService emailService,
    IConfiguration configuration,
    ILogger<SubmitContactRequestCommandHandler> logger) : IRequestHandler<SubmitContactRequestCommand, SubmitContactRequestResult>
{
    private static readonly Dictionary<string, string> TopicNames = new()
    {
        ["SUPPORT"] = "Hỗ trợ kỹ thuật / Tài khoản",
        ["SALES"] = "Tư vấn gói tuyển dụng doanh nghiệp",
        ["REPORT"] = "Báo cáo vi phạm / Tin giả mạo",
        ["PRIVACY"] = "Yêu cầu quyền dữ liệu (Nghị định 13)",
    };

    public async Task<SubmitContactRequestResult> Handle(SubmitContactRequestCommand request, CancellationToken cancellationToken)
    {
        var entity = new ContactRequest
        {
            FullName = request.FullName.Trim(),
            Email = request.Email.Trim().ToLowerInvariant(),
            Phone = request.Phone?.Trim(),
            Topic = request.Topic,
            Message = request.Message.Trim(),
            UserId = currentUser.UserId > 0 ? currentUser.UserId : null,
            IpAddress = currentUser.ClientIp,
            CreatedAt = DateTime.Now
        };
        context.ContactRequests.Add(entity);
        await context.SaveChangesAsync(cancellationToken);

        var supportEmail = configuration["Support:Email"];
        if (string.IsNullOrWhiteSpace(supportEmail))
        {
            supportEmail = configuration["Smtp:FromEmail"];
        }

        var emailSent = false;
        if (!string.IsNullOrWhiteSpace(supportEmail))
        {
            string H(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
            var body = $@"
                <div style=""font-family: Arial, sans-serif; max-width: 640px;"">
                    <h2>Yêu cầu liên hệ #{entity.Id}: {H(TopicNames.GetValueOrDefault(entity.Topic, entity.Topic))}</h2>
                    <p><strong>Họ tên:</strong> {H(entity.FullName)}<br/>
                       <strong>Email:</strong> {H(entity.Email)}<br/>
                       <strong>Điện thoại:</strong> {H(entity.Phone)}</p>
                    <p style=""white-space: pre-wrap; border-left: 3px solid #c9a961; padding-left: 12px;"">{H(entity.Message)}</p>
                </div>";
            emailSent = await emailService.SendEmailAsync(
                supportEmail,
                $"[HR Portal][Liên hệ #{entity.Id}] {TopicNames.GetValueOrDefault(entity.Topic, entity.Topic)}",
                body,
                cancellationToken);
        }

        if (!emailSent)
        {
            logger.LogWarning("Contact request {ContactRequestId} was saved, but its email notification was not sent.", entity.Id);
        }

        return new SubmitContactRequestResult(entity.Id, emailSent);
    }
}
