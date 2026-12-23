using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Subscriptions.Dtos;
using HR.Domain.Enums;
using HR.Domain.Rules;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Subscriptions.Commands.CreateCheckout;

public record CreateCheckoutCommand(CreateCheckoutRequest Request) : IRequest<CheckoutResultDto>;

public class CreateCheckoutCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService,
    Microsoft.Extensions.Configuration.IConfiguration configuration) : IRequestHandler<CreateCheckoutCommand, CheckoutResultDto>
{
    public async Task<CheckoutResultDto> Handle(CreateCheckoutCommand command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        var userId = currentUserService.UserId;
        var employer = await context.Employers
            .Include(e => e.Company)
            .FirstOrDefaultAsync(e => e.UserId == userId && e.DeletedAt == null, cancellationToken);

        if (employer == null || !employer.CompanyId.HasValue || employer.Company == null)
        {
            throw new BadRequestException("COMPANY_REQUIRED", "Tài khoản nhà tuyển dụng chưa được liên kết với hồ sơ doanh nghiệp.");
        }

        if (request.Plan == SubscriptionPlan.FREE || !Enum.IsDefined(request.Plan))
        {
            throw new BadRequestException("INVALID_PLAN", "Gói miễn phí không cần thanh toán.");
        }


        var months = Math.Clamp(request.Months, 1, 24); // chặn số tháng âm / quá lớn
        var totalAmount = SubscriptionPlanCatalog.TotalPrice(request.Plan, months); // từ 12 tháng giảm 20%
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..8];
        var orderId = $"HR_SUB_{employer.CompanyId}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}_{request.Plan}_{uniqueSuffix}";

        // Tích hợp chuẩn VietQR & Cổng thanh toán trực tuyến
        var bankBin = "970422"; // MBBank NAPAS BIN
        var accountNumber = "0888999999";
        var accountName = "HR RECRUITMENT PORTAL";
        var description = $"Thanh toan goi {request.Plan} cong ty {employer.Company.Name}";
        if (description.Length > 50) description = description.Substring(0, 50);

        // Không trả chữ ký webhook "PAID" về client: chữ ký đó chỉ cổng thanh toán được phép tạo,
        // nếu lộ ra thì nhà tuyển dụng tự gọi webhook kích hoạt gói mà không cần trả tiền.
        var frontendBaseUrl = (configuration["Frontend:BaseUrl"] ?? configuration["FRONTEND_URL"] ?? "http://localhost:5173").TrimEnd('/');
        var qrCodeUrl = $"https://img.vietqr.io/image/{bankBin}-{accountNumber}-compact2.png?amount={totalAmount}&addInfo={Uri.EscapeDataString(orderId)}&accountName={Uri.EscapeDataString(accountName)}";
        // Trang thanh toán của hệ thống là modal VietQR trên /pricing (không có route payment-gateway riêng)
        var paymentUrl = $"{frontendBaseUrl}/pricing?orderId={orderId}";

        return new CheckoutResultDto
        {
            OrderId = orderId,
            AmountVnd = totalAmount,
            PaymentUrl = paymentUrl,
            QrCodeUrl = qrCodeUrl,
            Description = description,
            ExpireAt = DateTime.Now.AddMinutes(30),
            Months = months
        };
    }
}
