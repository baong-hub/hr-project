using FluentValidation;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using HR.Domain.Rules;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Applications.Commands.WithdrawApplication;

/// <summary>Ứng viên rút hồ sơ ứng tuyển: hủy lịch phỏng vấn và thư mời còn hiệu lực, báo cho nhà tuyển dụng.</summary>
public record WithdrawApplicationCommand(int ApplicationId, string? Reason) : IRequest<bool>;

public class WithdrawApplicationValidator : AbstractValidator<WithdrawApplicationCommand>
{
    public WithdrawApplicationValidator()
    {
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}

public class WithdrawApplicationCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService,
    INotificationSender notificationSender) : IRequestHandler<WithdrawApplicationCommand, bool>
{
    public async Task<bool> Handle(WithdrawApplicationCommand request, CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        var application = await context.Applications
            .Include(a => a.Job)
            .FirstOrDefaultAsync(a => a.Id == request.ApplicationId && a.CandidateId == userId, cancellationToken)
            ?? throw new NotFoundException("APPLICATION_NOT_FOUND", "Không tìm thấy hồ sơ ứng tuyển.");

        if (!ApplicationStatusRules.CanTransition(application.Status, ApplicationStatus.WITHDRAWN) || application.Status == ApplicationStatus.WITHDRAWN)
        {
            throw new BadRequestException("APPLICATION_STATUS_FINAL",
                $"Hồ sơ đang ở trạng thái {application.Status}, không thể rút.");
        }

        var now = DateTime.Now;
        application.Status = ApplicationStatus.WITHDRAWN;
        application.UpdatedAt = now;
        application.UpdatedBy = userId;

        // Lịch phỏng vấn chưa diễn ra và thư mời đang chờ phản hồi không còn ý nghĩa
        var openInterviews = await context.Interviews
            .Where(i => i.ApplicationId == application.Id
                        && (i.Status == InterviewStatus.INTERVIEW_INVITATION || i.Status == InterviewStatus.INTERVIEW_SCHEDULED))
            .ToListAsync(cancellationToken);
        foreach (var interview in openInterviews)
        {
            interview.Status = InterviewStatus.CANCELLED;
            interview.Notes = $"{interview.Notes}\n[Ứng viên đã rút hồ sơ]".Trim();
            interview.UpdatedAt = now;
        }

        var openOffers = await context.JobOffers
            .Where(o => o.ApplicationId == application.Id
                        && (o.Status == JobOfferStatus.PENDING || o.Status == JobOfferStatus.NEGOTIATING))
            .ToListAsync(cancellationToken);
        foreach (var offer in openOffers)
        {
            offer.Status = JobOfferStatus.DECLINED;
            offer.CandidateResponseNote = string.IsNullOrWhiteSpace(request.Reason) ? "Ứng viên đã rút hồ sơ" : request.Reason.Trim();
            offer.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);

        // Báo cho nhà tuyển dụng đăng tin
        var employerUserId = await context.Employers
            .Where(e => e.Id == application.Job.EmployerId)
            .Select(e => (int?)e.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        if (employerUserId.HasValue)
        {
            var reason = string.IsNullOrWhiteSpace(request.Reason) ? string.Empty : $" Lý do: {request.Reason.Trim()}";
            await notificationSender.SendNotificationAsync(
                employerUserId.Value,
                "Ứng viên đã rút hồ sơ",
                $"Một ứng viên đã rút hồ sơ ứng tuyển vị trí {application.Job.Title}.{reason}",
                NotificationType.APPLICATION_STATUS,
                "/employer/applications",
                cancellationToken);
        }

        return true;
    }
}
