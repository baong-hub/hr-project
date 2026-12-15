using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Subscriptions.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Rules;
using MediatR;
using Microsoft.EntityFrameworkCore;

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

using Microsoft.Extensions.Logging;

namespace HR.Application.Subscriptions.Commands.HandlePaymentWebhook;

public record HandlePaymentWebhookCommand(PaymentWebhookRequest Request, string? SecretHeader = null) : IRequest<bool>;

public class HandlePaymentWebhookCommandHandler(
    IApplicationDbContext context,
    IEmailService emailService,
    IConfiguration configuration,
    ILogger<HandlePaymentWebhookCommandHandler> logger,
    IIntegrationSettings? settings = null) : IRequestHandler<HandlePaymentWebhookCommand, bool>
{
    public async Task<bool> Handle(HandlePaymentWebhookCommand command, CancellationToken cancellationToken)
    {
        var req = command.Request;
        logger.LogInformation("Processing payment webhook: OrderId={OrderId}, Status={Status}, Amount={Amount}", req.OrderId, req.Status, req.Amount);

        // Xác thực chữ ký số HMAC-SHA256 hoặc Secret Header từ cổng thanh toán
        // Fail closed: secret rỗng nghĩa là ai cũng tự tính được chữ ký hợp lệ
        // Ưu tiên secret nhập trên trang Cấu hình hệ thống (nhóm Thanh toán), rồi tới cấu hình file
        var dbSecret = settings != null
            ? await settings.GetAsync(HR.Application.Common.Settings.SystemConfigKeys.PaymentWebhookSecret, cancellationToken: cancellationToken)
            : null;
        var secret = new[] { dbSecret, configuration["Payment:WebhookSecret"], configuration["PAYMENT_WEBHOOK_SECRET"] }
                         .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim()
                     ?? throw new InvalidOperationException("Payment webhook secret chưa được cấu hình (Payment:WebhookSecret).");

        var headerSecret = command.SecretHeader;
        var isHeaderValid = !string.IsNullOrEmpty(headerSecret) && FixedTimeEquals(headerSecret.Trim(), secret);

        var isSignatureValid = false;
        if (!string.IsNullOrWhiteSpace(req.Signature))
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var rawData1 = $"{req.OrderId}|{req.Amount:0}|{req.Status}";
            var hashHex1 = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawData1))).ToLowerInvariant();
            var rawData2 = $"{req.OrderId}|{req.Amount}|{req.Status}";
            var hashHex2 = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(rawData2))).ToLowerInvariant();

            var sig = req.Signature.Trim().ToLowerInvariant();
            isSignatureValid = FixedTimeEquals(sig, hashHex1) || FixedTimeEquals(sig, hashHex2);
        }

        if (!isHeaderValid && !isSignatureValid)
        {
            logger.LogWarning("Invalid webhook signature or secret header for OrderId={OrderId}", req.OrderId);
            throw new UnauthorizedException("INVALID_WEBHOOK_SIGNATURE", "Chữ ký webhook hoặc Secret xác thực không hợp lệ. Yêu cầu bị từ chối.");
        }

        if (req.Status != "PAID" && req.Status != "SUCCESS")
        {
            logger.LogInformation("Webhook status {Status} is not PAID or SUCCESS for OrderId={OrderId}, ignoring.", req.Status, req.OrderId);
            return false;
        }

        // Parse orderId format: HR_SUB_{companyId}_{timestamp}_{plan}
        var parts = req.OrderId.Split('_');
        if (parts.Length < 5 || !int.TryParse(parts[2], out int companyId) || !long.TryParse(parts[3], out _)
            || !Enum.TryParse<SubscriptionPlan>(parts[4], ignoreCase: false, out var plan) || !Enum.IsDefined(plan))
        {
            throw new BadRequestException("INVALID_ORDER_ID", "Mã đơn hàng không hợp lệ.");
        }

        var limits = SubscriptionPlanCatalog.Get(plan);
        // Số tiền phải khớp đúng giá N tháng (từ 12 tháng có giảm giá năm) — cùng công thức với CreateCheckoutCommand
        var paidMonths = plan == SubscriptionPlan.FREE ? null : SubscriptionPlanCatalog.MonthsForAmount(plan, req.Amount);
        if (paidMonths == null)
        {
            throw new BadRequestException("INVALID_PAYMENT_AMOUNT", "Số tiền thanh toán không khớp với gói đăng ký.");
        }
        var months = paidMonths.Value;

        var company = await context.Companies
            .FirstOrDefaultAsync(c => c.Id == companyId && c.DeletedAt == null, cancellationToken);

        if (company == null)
        {
            throw new NotFoundException("COMPANY_NOT_FOUND", "Doanh nghiệp không tồn tại.");
        }

        // Chống replay: cổng thanh toán retry webhook, mỗi đơn chỉ được cộng tháng một lần.
        // Trước đây so timestamp với đơn gần nhất, nên khách trả đơn cũ sau đơn mới thì tiền bị nuốt (không cộng tháng).
        // Giờ mỗi đơn đã ghi nhận nằm trong payment_transactions (order_id unique), đơn nào chưa có thì xử lý.
        if (await context.PaymentTransactions.AnyAsync(t => t.OrderId == req.OrderId, cancellationToken))
        {
            logger.LogWarning("Duplicate/replayed payment webhook ignored: OrderId={OrderId}", req.OrderId);
            return true;
        }

        var sub = await context.CompanySubscriptions
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.DeletedAt == null, cancellationToken);

        int maxJobs = limits.MaxJobs, maxCv = limits.MaxCvViews, maxRecruiters = limits.MaxRecruiters;
        bool ai = limits.AiScreening;
        var now = DateTime.Now;

        if (sub == null)
        {
            sub = new CompanySubscription
            {
                CompanyId = companyId,
                PlanName = plan,
                MaxJobs = maxJobs,
                MaxCvViews = maxCv,
                MaxRecruiters = maxRecruiters,
                AiScreening = ai,
                StartDate = now,
                EndDate = now.AddMonths(months),
                LastPaymentOrderId = req.OrderId
            };
            context.CompanySubscriptions.Add(sub);
        }
        else
        {
            // Chỉ cộng nối vào thời hạn còn lại của gói TRẢ PHÍ. Gói FREE được tự tạo với hạn 1 năm
            // (GetCurrentSubscription) nên trước đây mua 1 tháng PRO lại được tới 13 tháng.
            var isActivePaidPlan = sub.PlanName != SubscriptionPlan.FREE && sub.EndDate > now;
            if (!isActivePaidPlan)
            {
                sub.StartDate = now;
            }

            sub.PlanName = plan;
            sub.MaxJobs = maxJobs;
            sub.MaxCvViews = maxCv;
            sub.MaxRecruiters = maxRecruiters;
            sub.AiScreening = ai;

            var baseDate = isActivePaidPlan ? sub.EndDate : now;
            sub.EndDate = baseDate.AddMonths(months);
            sub.LastPaymentOrderId = req.OrderId;
        }

        context.PaymentTransactions.Add(new PaymentTransaction
        {
            OrderId = req.OrderId,
            CompanyId = companyId,
            Plan = plan,
            Amount = req.Amount,
            Months = months,
            PaidAt = now
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Hai webhook cùng đơn tới song song: bản kia đã ghi nhận trước (unique order_id), bỏ qua bản này
            if (!await context.PaymentTransactions.AsNoTracking().AnyAsync(t => t.OrderId == req.OrderId, cancellationToken)) throw;
            logger.LogWarning("Concurrent duplicate payment webhook ignored: OrderId={OrderId}", req.OrderId);
            return true;
        }
        logger.LogInformation("Successfully activated plan {Plan} for CompanyId={CompanyId} until {EndDate}", plan, companyId, sub.EndDate);

        // Gửi email xác nhận thanh toán thành công
        var employer = await context.Employers
            .Include(e => e.User)
            .FirstOrDefaultAsync(e => e.CompanyId == companyId && e.DeletedAt == null, cancellationToken);

        if (employer?.User?.Email != null)
        {
            var body = $@"
                <div style=""font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; padding: 20px; border: 1px solid #e2e8f0; border-radius: 8px;"">
                    <h2 style=""color: #16a34a;"">Xác Nhận Nâng Cấp Gói Dịch Vụ Thành Công</h2>
                    <p>Kính gửi <strong>{company.Name}</strong>,</p>
                    <p>Hệ thống đã nhận được thanh toán thành công cho đơn hàng <strong>{req.OrderId}</strong>.</p>
                    <p>Thông tin gói dịch vụ đã được kích hoạt:</p>
                    <ul>
                        <li>Gói dịch vụ: <strong>{plan}</strong></li>
                        <li>Số lượng tin đăng tối đa: <strong>{maxJobs} tin</strong></li>
                        <li>Số lượt xem CV ứng viên: <strong>{maxCv} lượt</strong></li>
                        <li>Thời hạn sử dụng đến: <strong>{sub.EndDate:dd/MM/yyyy}</strong></li>
                    </ul>
                    <p>Cảm ơn Quý công ty đã tin tưởng và đồng hành cùng HR Portal!</p>
                </div>";

            await emailService.SendEmailAsync(employer.User.Email, "[HR Portal] Xác nhận kích hoạt gói dịch vụ tuyển dụng", body, cancellationToken);
        }

        return true;
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
