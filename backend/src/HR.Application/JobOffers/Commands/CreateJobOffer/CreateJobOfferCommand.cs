using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Application.JobOffers.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Rules;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.JobOffers.Commands.CreateJobOffer;

public record CreateJobOfferCommand(CreateJobOfferRequest Request) : IRequest<JobOfferDto>;

public class CreateJobOfferCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService,
    IEmailService emailService,
    INotificationSender notificationSender,
    IZaloZnsService zaloZnsService) : IRequestHandler<CreateJobOfferCommand, JobOfferDto>
{
    public async Task<JobOfferDto> Handle(CreateJobOfferCommand command, CancellationToken cancellationToken)
    {
        var req = command.Request;

        if (req.BasicSalary <= 0)
        {
            throw new BadRequestException("INVALID_SALARY", "Mức lương cơ bản phải lớn hơn 0.");
        }

        // [BUG-OFFER-03] Phụ cấp âm làm giảm tổng lương và gửi số sai trong email/ZNS
        if (req.Allowance < 0)
        {
            throw new BadRequestException("INVALID_ALLOWANCE", "Phụ cấp không được âm.");
        }

        if (req.ExpiryDate <= DateTime.Now)
        {
            throw new BadRequestException("INVALID_EXPIRY_DATE", "Hạn chót phản hồi phải ở tương lai.");
        }

        if (req.StartDate.Date < DateTime.Now.Date) // [BUG-OFFER-02] hôm nay (kể cả 00:00) là hợp lệ
        {
            throw new BadRequestException("INVALID_START_DATE", "Ngày dự kiến nhận việc phải lớn hơn hoặc bằng ngày hôm nay.");
        }

        // Lấy application
        var application = await context.Applications
            .Include(a => a.Job)
                .ThenInclude(j => j.Company)
            .Include(a => a.Candidate)
                .ThenInclude(c => c.User)
            .FirstOrDefaultAsync(a => a.Id == req.ApplicationId, cancellationToken);

        // Chỉ NTD của công ty đăng tin (hoặc Admin) được gửi offer cho hồ sơ này
        if (application == null || !await context.IsCompanyRecruiterAsync(currentUserService, application.Job.CompanyId, cancellationToken))
        {
            throw new NotFoundException("APPLICATION_NOT_FOUND", "Hồ sơ ứng tuyển không tồn tại.");
        }

        var employerUserId = currentUserService.UserId;
        var employer = await context.Employers
            .FirstOrDefaultAsync(e => e.UserId == employerUserId, cancellationToken);

        // Admin gửi offer thay mặt: ghi nhận cho NTD sở hữu tin (không gán bừa employer #1)
        var employerId = employer?.Id ?? application.Job.EmployerId;

        if (!ApplicationStatusRules.CanTransition(application.Status, ApplicationStatus.OFFER))
        {
            throw new BadRequestException("APPLICATION_STATUS_FINAL", $"Hồ sơ đang ở trạng thái {application.Status}, không thể gửi thư mời nhận việc.");
        }

        // Huỷ bỏ các offer còn hiệu lực (PENDING / NEGOTIATING) trước đó: không để 2 offer cùng chấp nhận được
        var existingPendingOffers = await context.JobOffers
            .Where(o => o.ApplicationId == application.Id && (o.Status == JobOfferStatus.PENDING || o.Status == JobOfferStatus.NEGOTIATING))
            .ToListAsync(cancellationToken);

        foreach (var oldOffer in existingPendingOffers)
        {
            oldOffer.Status = JobOfferStatus.CANCELLED;
            oldOffer.UpdatedAt = DateTime.Now;
        }

        // Tạo offer mới
        var offer = new JobOffer
        {
            ApplicationId = application.Id,
            JobId = application.JobId,
            CandidateId = application.CandidateId,
            CreatedByEmployerId = employerId,
            PositionTitle = string.IsNullOrWhiteSpace(req.PositionTitle) ? application.Job.Title : req.PositionTitle.Trim(),
            DepartmentName = req.DepartmentName?.Trim(),
            WorkLocation = req.WorkLocation?.Trim() ?? application.Job.Office ?? application.Job.City,
            WorkingHours = req.WorkingHours?.Trim() ?? "Thứ 2 - Thứ 6: 08:30 - 17:30",
            BasicSalary = req.BasicSalary,
            Allowance = req.Allowance,
            SalaryType = req.SalaryType,
            Currency = string.IsNullOrWhiteSpace(req.Currency) ? "VND" : req.Currency.Trim(),
            ProbationPeriodMonths = req.ProbationPeriodMonths > 0 ? req.ProbationPeriodMonths : 2,
            ProbationSalaryPercentage = req.ProbationSalaryPercentage > 0 ? req.ProbationSalaryPercentage : 85,
            StartDate = req.StartDate,
            ExpiryDate = req.ExpiryDate,
            IssuedAt = DateTime.Now,
            Benefits = req.Benefits?.Trim(),
            SpecialTerms = req.SpecialTerms?.Trim(),
            Notes = req.Notes?.Trim(),
            OfferLetterFileUrl = req.OfferLetterFileUrl,
            OfferLetterFileName = req.OfferLetterFileName,
            Status = JobOfferStatus.PENDING
        };

        context.JobOffers.Add(offer);

        // Cập nhật trạng thái application sang OFFER
        application.Status = ApplicationStatus.OFFER;
        application.UpdatedAt = DateTime.Now;

        await context.SaveChangesAsync(cancellationToken);

        // Gửi thông báo SignalR & Email cho ứng viên
        var candidateUserId = application.Candidate.UserId;
        var candidateEmail = !string.IsNullOrWhiteSpace(req.CandidateEmail)
            ? req.CandidateEmail.Trim()
            : application.Candidate.User?.Email;
        var candidateName = application.Candidate.FullName;
        var companyName = application.Job.Company?.Name ?? "Công ty tuyển dụng";

        if (candidateUserId > 0)
        {
            await notificationSender.SendNotificationAsync(
                candidateUserId,
                "🎊 Bạn nhận được Thư Mời Nhận Việc (Job Offer)",
                $"{companyName} trân trọng gửi tới bạn đề xuất nhận việc cho vị trí {offer.PositionTitle}. Vui lòng xem và phản hồi trước {offer.ExpiryDate:dd/MM/yyyy}.",
                NotificationType.OFFER_RECEIVED,
                $"/candidate/offers/{offer.Id}",
                cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(candidateEmail))
        {
            _ = emailService.SendDetailedOfferLetterEmailAsync(
                candidateEmail,
                candidateName,
                application.Job.Title,
                companyName,
                offer.Id,
                offer.PositionTitle,
                offer.BasicSalary,
                offer.Allowance,
                offer.SalaryType.ToString(),
                offer.Currency,
                offer.ProbationPeriodMonths,
                offer.ProbationSalaryPercentage,
                offer.StartDate,
                offer.ExpiryDate,
                offer.WorkLocation,
                offer.Benefits,
                offer.OfferLetterFileUrl,
                CancellationToken.None); // chạy nền: không hủy theo request
        }

        var candidatePhone = application.Candidate.User?.Phone ?? application.Candidate.User?.PhoneNumber;
        if (!string.IsNullOrWhiteSpace(candidatePhone))
        {
            _ = zaloZnsService.SendOfferIssuedZnsAsync(
                candidatePhone,
                candidateName,
                offer.PositionTitle,
                companyName,
                offer.ExpiryDate,
                offer.BasicSalary + offer.Allowance,
                cancellationToken);
        }

        offer.Job = application.Job;
        offer.Candidate = application.Candidate;
        return JobOfferDto.FromEntity(offer);
    }
}
