using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Reports.Dtos;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Reports.Queries.GetEmployerSummary;

public class GetEmployerSummaryQueryHandler : IRequestHandler<GetEmployerSummaryQuery, EmployerSummaryDto>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetEmployerSummaryQueryHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<EmployerSummaryDto> Handle(GetEmployerSummaryQuery request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;

        var employer = await _context.Employers
            .FirstOrDefaultAsync(e => e.UserId == userId, cancellationToken);

        if (employer == null)
        {
            throw new ForbiddenException("Tài khoản của bạn không thuộc vai trò Nhà tuyển dụng");
        }

        var fromDate = string.IsNullOrEmpty(request.From)
            ? DateTime.Today.AddDays(-30)
            : DateTime.Parse(request.From);

        var toDate = string.IsNullOrEmpty(request.To)
            ? DateTime.Today.AddDays(1).AddTicks(-1)
            : DateTime.Parse(request.To).AddDays(1).AddTicks(-1);

        var jobIds = await _context.Jobs
            .Where(j => j.EmployerId == employer.Id && j.DeletedAt == null)
            .Select(j => j.Id)
            .ToListAsync(cancellationToken);

        if (jobIds.Count == 0)
        {
            return new EmployerSummaryDto(0, 0, 0, 0.0);
        }

        var totalActiveJobs = await _context.Jobs
            .CountAsync(j => j.EmployerId == employer.Id && j.Status == Domain.Enums.JobStatus.PUBLISHED && j.DeletedAt == null, cancellationToken);

        var totalApplications = await _context.Applications
            .CountAsync(a => jobIds.Contains(a.JobId) && a.AppliedAt >= fromDate && a.AppliedAt <= toDate && a.DeletedAt == null, cancellationToken);

        var totalViews = await _context.JobViewLogs
            .CountAsync(log => jobIds.Contains(log.JobId) && log.ViewedAt >= fromDate && log.ViewedAt <= toDate, cancellationToken);

        var averageApplyRate = totalViews > 0
            ? Math.Round((double)totalApplications / totalViews * 100, 1)
            : (totalApplications > 0 ? 100.0 : 0.0);

        // Detailed interview & funnel analytics (filtered by date range for consistency)
        var appIds = await _context.Applications
            .Where(a => jobIds.Contains(a.JobId) && a.AppliedAt >= fromDate && a.AppliedAt <= toDate && a.DeletedAt == null)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);

        var totalInterviews = appIds.Count > 0
            ? await _context.Interviews
                .CountAsync(i => appIds.Contains(i.ApplicationId) && i.DeletedAt == null, cancellationToken)
            : 0;

        var completedInterviews = appIds.Count > 0
            ? await _context.Interviews
                .CountAsync(i => appIds.Contains(i.ApplicationId) && 
                    i.Status == Domain.Enums.InterviewStatus.INTERVIEW_COMPLETED && 
                    i.DeletedAt == null, cancellationToken)
            : 0;

        // Query all offers created for this employer's jobs
        var offersInPeriod = await _context.JobOffers
            .Where(o => jobIds.Contains(o.JobId) && o.DeletedAt == null &&
                        o.IssuedAt >= fromDate && o.IssuedAt <= toDate) // IssuedAt luôn có giá trị: ngày phát hành offer
            .ToListAsync(cancellationToken);

        var totalOffers = offersInPeriod.Count;
        if (totalOffers == 0)
        {
            // Fallback for applications directly marked as OFFER or HIRED
            totalOffers = await _context.Applications
                .CountAsync(a => jobIds.Contains(a.JobId) && 
                    a.AppliedAt >= fromDate && a.AppliedAt <= toDate &&
                    (a.Status == Domain.Enums.ApplicationStatus.OFFER || a.Status == Domain.Enums.ApplicationStatus.HIRED) && 
                    a.DeletedAt == null, cancellationToken);
        }

        var totalHired = offersInPeriod.Count(o => o.Status == Domain.Enums.JobOfferStatus.ACCEPTED);
        if (totalHired == 0)
        {
            totalHired = await _context.Applications
                .CountAsync(a => jobIds.Contains(a.JobId) && 
                    a.AppliedAt >= fromDate && a.AppliedAt <= toDate &&
                    a.Status == Domain.Enums.ApplicationStatus.HIRED && a.DeletedAt == null, cancellationToken);
        }

        var hiredApps = await _context.Applications
            .Where(a => jobIds.Contains(a.JobId) &&
                a.AppliedAt >= fromDate && a.AppliedAt <= toDate &&
                a.Status == Domain.Enums.ApplicationStatus.HIRED && a.DeletedAt == null)
            .Select(a => new { a.Id, a.AppliedAt, a.UpdatedAt })
            .ToListAsync(cancellationToken);

        // Thời điểm nhận việc thật = lúc ứng viên chấp nhận/ký offer; không có offer thì lấy lần cập nhật cuối (lúc chuyển HIRED).
        // Không ép tối thiểu 0.5 ngày và không tự điền 0.5 khi thiếu dữ liệu (trước đây làm số liệu bị "ảo").
        var hiredAppIds = hiredApps.Select(a => a.Id).ToList();
        var acceptedAt = hiredAppIds.Count > 0
            ? (await _context.JobOffers
                .Where(o => hiredAppIds.Contains(o.ApplicationId) && o.Status == Domain.Enums.JobOfferStatus.ACCEPTED && o.DeletedAt == null)
                .Select(o => new { o.ApplicationId, At = o.RespondedAt ?? o.SignedAt })
                .ToListAsync(cancellationToken))
                .Where(o => o.At.HasValue)
                .GroupBy(o => o.ApplicationId)
                .ToDictionary(g => g.Key, g => g.Min(o => o.At!.Value))
            : new Dictionary<int, DateTime>();

        var averageTimeToHireDays = hiredApps.Count > 0
            ? Math.Round(hiredApps.Average(a =>
                Math.Max(0, ((acceptedAt.TryGetValue(a.Id, out var at) ? at : a.UpdatedAt) - a.AppliedAt).TotalDays)), 1)
            : 0.0;

        var offerAcceptanceRate = totalOffers > 0
            ? Math.Round((double)totalHired / totalOffers * 100, 1)
            : 0.0;

        // Top performing jobs — cùng khoảng thời gian với các thẻ số liệu (trước đây đếm toàn thời gian
        // nên bảng hiện 63 lượt xem trong khi thẻ "Lượt xem" của kỳ chỉ có 3)
        var topJobsData = await _context.Jobs
            .Where(j => j.EmployerId == employer.Id && j.DeletedAt == null)
            .Select(j => new
            {
                j.Id,
                j.Title,
                j.Status,
                Apps = _context.Applications.Count(a => a.JobId == j.Id && a.DeletedAt == null
                    && a.AppliedAt >= fromDate && a.AppliedAt <= toDate),
                Views = _context.JobViewLogs.Count(v => v.JobId == j.Id
                    && v.ViewedAt >= fromDate && v.ViewedAt <= toDate)
            })
            .OrderByDescending(j => j.Apps)
            .ThenByDescending(j => j.Views)
            .Take(5)
            .ToListAsync(cancellationToken);

        var topJobs = topJobsData.Select(j => new TopJobSummaryDto(
            j.Id,
            j.Title,
            j.Views,
            j.Apps,
            j.Views > 0 ? Math.Round((double)j.Apps / j.Views * 100, 1) : (j.Apps > 0 ? 100.0 : 0.0),
            j.Status.ToString()
        )).ToList();

        return new EmployerSummaryDto(
            totalActiveJobs,
            totalApplications,
            totalViews,
            averageApplyRate,
            totalInterviews,
            completedInterviews,
            totalOffers,
            totalHired,
            averageTimeToHireDays,
            offerAcceptanceRate,
            topJobs
        );
    }
}
