using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Companies.Dtos;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Companies.Commands.VerifyCompany;

public record VerifyCompanyCommand(int CompanyId, string Action, string? TaxCode = null) : IRequest<CompanyDto>;

public class VerifyCompanyCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService) : IRequestHandler<VerifyCompanyCommand, CompanyDto>
{
    private async Task ActivatePendingEmployersAsync(int companyId, CancellationToken cancellationToken)
    {
        var pendingUsers = await context.Employers
            .Where(e => e.CompanyId == companyId && e.User.Status == UserStatus.PENDING_APPROVAL)
            .Select(e => e.User)
            .ToListAsync(cancellationToken);
        foreach (var user in pendingUsers)
        {
            user.Status = UserStatus.ACTIVE;
        }
    }

    public async Task<CompanyDto> Handle(VerifyCompanyCommand request, CancellationToken cancellationToken)
    {
        var company = await context.Companies
            .FirstOrDefaultAsync(c => c.Id == request.CompanyId, cancellationToken);

        if (company == null)
        {
            throw new NotFoundException("COMPANY_NOT_FOUND", "Doanh nghiệp không tồn tại.");
        }

        var act = request.Action.Trim().ToUpperInvariant();
        var isRequest = act == "REQUEST_VERIFICATION" || act == "REQUEST";
        if (!currentUserService.IsAdmin)
        {
            // Duyệt / từ chối / khóa là quyền kiểm duyệt của Admin; NTD chỉ được GỬI YÊU CẦU cho chính công ty mình
            var userId = currentUserService.UserId;
            var ownsCompany = await context.Employers.AnyAsync(e => e.UserId == userId && e.CompanyId == company.Id, cancellationToken);
            if (!isRequest || !ownsCompany)
                throw new ForbiddenException("COMPANY_VERIFY_FORBIDDEN", "Bạn không có quyền thực hiện thao tác xác minh này.");

            // Doanh nghiệp bị khóa không tự gửi lại yêu cầu xác minh để thoát trạng thái khóa
            if (company.VerificationStatus == CompanyVerificationStatus.SUSPENDED)
                throw new ForbiddenException("COMPANY_SUSPENDED", "Doanh nghiệp đang bị khóa. Vui lòng liên hệ quản trị viên.");
        }

        if (isRequest)
        {
            if (!string.IsNullOrWhiteSpace(request.TaxCode))
            {
                company.TaxCode = request.TaxCode.Trim();
            }
            company.VerificationStatus = CompanyVerificationStatus.PENDING_VERIFICATION;
            // [BUG-COMP-01] Đang chờ duyệt lại (MST mới) thì không còn hiển thị "Đã xác minh"
            company.IsVerified = false;
        }
        else if (act == "VERIFY" || act == "APPROVE")
        {
            company.VerificationStatus = CompanyVerificationStatus.VERIFIED;
            company.IsVerified = true;

            // Tài khoản NTD tự đăng ký ở trạng thái PENDING_APPROVAL cho tới khi doanh nghiệp được xác minh
            await ActivatePendingEmployersAsync(company.Id, cancellationToken);
        }
        else if (act == "SUSPEND")
        {
            // Khóa doanh nghiệp: ẩn khỏi danh sách công khai, không đăng / bật lại tin được, tạm dừng tin đang đăng
            company.VerificationStatus = CompanyVerificationStatus.SUSPENDED;
            company.IsVerified = false;

            var now = DateTime.Now;
            var publishedJobs = await context.Jobs
                .Where(j => j.CompanyId == company.Id && j.Status == JobStatus.PUBLISHED)
                .ToListAsync(cancellationToken);
            foreach (var job in publishedJobs)
            {
                job.Status = JobStatus.PAUSED;
                job.UpdatedAt = now;
            }
        }
        else if (act == "REACTIVATE" || act == "UNSUSPEND")
        {
            if (company.VerificationStatus != CompanyVerificationStatus.SUSPENDED)
                throw new BadRequestException("COMPANY_NOT_SUSPENDED", "Doanh nghiệp không ở trạng thái bị khóa.");

            // Mở khóa về trạng thái đã xác minh; tin đã tạm dừng do NTD tự bật lại
            company.VerificationStatus = CompanyVerificationStatus.VERIFIED;
            company.IsVerified = true;
            await ActivatePendingEmployersAsync(company.Id, cancellationToken);
        }
        else if (act == "REJECT")
        {
            company.VerificationStatus = CompanyVerificationStatus.REJECTED;
            company.IsVerified = false;
        }
        else
        {
            // [BUG-COMP-02] Thao tác không xác định không được lưu như thành công
            throw new BadRequestException("COMPANY_VERIFY_INVALID_ACTION", "Thao tác xác minh không hợp lệ.");
        }

        await context.SaveChangesAsync(cancellationToken);

        var followersCount = await context.CandidateFollows
            .CountAsync(cf => cf.CompanyId == company.Id, cancellationToken);

        return new CompanyDto(
            company.Id,
            company.Name,
            company.LogoUrl,
            company.BannerUrl,
            company.TaxCode,
            company.Website,
            company.Industry,
            company.SizeRange,
            company.FoundedYear,
            company.Address,
            company.Description,
            company.Benefits,
            company.Contact,
            company.SocialLinks,
            company.VerificationStatus.ToString(),
            followersCount,
            false,
            company.IsVerified || company.VerificationStatus == CompanyVerificationStatus.VERIFIED,
            company.VideoUrl,
            company.OfficeGallery,
            company.CultureHighlights,
            company.CompanyFaqs,
            company.Testimonials
        );
    }
}
