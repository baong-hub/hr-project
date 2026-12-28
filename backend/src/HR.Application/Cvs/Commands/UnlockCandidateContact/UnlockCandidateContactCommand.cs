using HR.Application.Common.Exceptions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Cvs.Commands.UnlockCandidateContact;

/// <summary>NTD mở khóa email, SĐT và CV của một ứng viên công khai — trừ 1 lượt "xem hồ sơ" theo gói dịch vụ.</summary>
public record UnlockCandidateContactCommand(int CandidateId) : IRequest<CandidateContactDto>;

public record CandidateContactDto(
    int CandidateId,
    string? Email,
    string? PhoneNumber,
    string? DefaultCvUrl,
    string? DefaultCvTitle,
    bool ChargedThisTime,
    int UsedThisMonth,
    int MonthlyLimit,
    bool DefaultCvFileMissing = false);

public class UnlockCandidateContactCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService, IStorageService storage)
    : IRequestHandler<UnlockCandidateContactCommand, CandidateContactDto>
{
    public async Task<CandidateContactDto> Handle(UnlockCandidateContactCommand request, CancellationToken cancellationToken)
    {
        var candidate = await context.Candidates
            .AsNoTracking()
            .Include(c => c.User)
            .Include(c => c.CandidateCvs)
            .FirstOrDefaultAsync(c => c.Id == request.CandidateId, cancellationToken);

        // Ứng viên để hồ sơ riêng tư thì không ai mở khóa được (trừ khi đã ứng tuyển — khi đó NTD xem qua đơn ứng tuyển)
        if (candidate == null || candidate.VisibilityStatus != CandidateVisibilityStatus.PUBLIC)
        {
            throw new NotFoundException("CANDIDATE_NOT_FOUND", "Không tìm thấy hồ sơ ứng viên.");
        }

        var charged = false;
        var used = 0;
        var limit = int.MaxValue;

        if (!currentUserService.IsAdmin)
        {
            var companyId = await context.GetCurrentEmployerCompanyIdAsync(currentUserService, cancellationToken)
                ?? throw new ForbiddenException("COMPANY_REQUIRED", "Tài khoản nhà tuyển dụng chưa được liên kết với doanh nghiệp.");

            var plan = await context.GetEffectivePlanAsync(companyId, cancellationToken);
            limit = plan.MaxCvViews;

            // Đã mở khóa trước đó, hoặc ứng viên đã ứng tuyển vào công ty: không tốn lượt
            var alreadyAccessible =
                await context.CandidateContactUnlocks.AnyAsync(u => u.CompanyId == companyId && u.CandidateId == candidate.Id, cancellationToken)
                || await context.Applications.AnyAsync(a => a.CandidateId == candidate.Id && a.Job.CompanyId == companyId, cancellationToken);

            used = await context.CountCvUnlocksThisMonthAsync(companyId, cancellationToken);

            if (!alreadyAccessible)
            {
                if (used >= plan.MaxCvViews)
                {
                    throw new ForbiddenException("PLAN_CV_VIEW_LIMIT_REACHED",
                        $"Gói {plan.Plan} cho phép mở khóa {plan.MaxCvViews} hồ sơ mỗi tháng và bạn đã dùng hết. Vui lòng nâng cấp gói dịch vụ.");
                }

                context.CandidateContactUnlocks.Add(new CandidateContactUnlock
                {
                    CompanyId = companyId,
                    CandidateId = candidate.Id,
                    UnlockedByUserId = currentUserService.UserId,
                    UnlockedAt = DateTime.Now
                });
                await context.SaveChangesAsync(cancellationToken);
                charged = true;
                used++;
            }
        }

        var defaultCv = candidate.CandidateCvs.FirstOrDefault(cv => cv.IsDefault)
                        ?? candidate.CandidateCvs.OrderByDescending(cv => cv.Id).FirstOrDefault();

        return new CandidateContactDto(
            candidate.Id,
            candidate.User?.Email,
            candidate.User?.PhoneNumber ?? candidate.User?.Phone,
            defaultCv?.FileUrl,
            defaultCv?.CvTitle,
            charged,
            used,
            limit,
            storage.IsFileMissing(defaultCv?.FileUrl));
    }
}
