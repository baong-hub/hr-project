using System;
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
            // Duyệt / từ chối là quyền kiểm duyệt của Admin; NTD chỉ được GỬI YÊU CẦU cho chính công ty mình
            var userId = currentUserService.UserId;
            var ownsCompany = await context.Employers.AnyAsync(e => e.UserId == userId && e.CompanyId == company.Id, cancellationToken);
            if (!isRequest || !ownsCompany)
                throw new ForbiddenException("COMPANY_VERIFY_FORBIDDEN", "Bạn không có quyền thực hiện thao tác xác minh này.");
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
