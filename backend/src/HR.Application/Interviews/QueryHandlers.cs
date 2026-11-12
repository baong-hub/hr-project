using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Common.Exceptions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Interviews;

/// <summary>
/// EP-03 Handler: GET /api/v1/interviews — Danh sách lịch phỏng vấn (phân trang)
/// Data scope: Candidate chỉ thấy interview của mình, Employer chỉ thấy company mình.
/// </summary>
public class GetInterviewsQueryHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService)
    : IRequestHandler<GetInterviewsQuery, PagedResult<InterviewDto>>
{
    public async Task<PagedResult<InterviewDto>> Handle(GetInterviewsQuery request, CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;

        var query = context.Interviews
            .Include(i => i.Application)
                .ThenInclude(a => a.Job)
                    .ThenInclude(j => j.Company)
            .Include(i => i.Application)
                .ThenInclude(a => a.Candidate)
            .Include(i => i.Interviewer)
                .ThenInclude(e => e.User)
            .AsNoTracking();

        // Data scope filtering
        var candidate = await context.Candidates
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == userId, cancellationToken);

        if (candidate != null)
        {
            // Candidate: only their own interviews
            query = query.Where(i => i.Application.CandidateId == userId);
        }
        else if (!currentUserService.IsSuperAdmin)
        {
            // Employer: only company interviews
            var employer = await context.Employers
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.UserId == userId, cancellationToken);
            if (employer?.CompanyId != null)
            {
                query = query.Where(i => i.Application.Job.CompanyId == employer.CompanyId);
            }
            else
            {
                query = query.Where(i => false);
            }
        }

        // Status filter
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            query = query.Where(i => i.Status.ToString() == request.Status.ToUpper());
        }

        // Search filter (vị trí, ứng viên, người phỏng vấn, công ty)
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(i =>
                i.Application.Job.Title.ToLower().Contains(search) ||
                i.Application.Candidate.FullName.ToLower().Contains(search) ||
                (i.Interviewer.User.FullName != null && i.Interviewer.User.FullName.ToLower().Contains(search)) ||
                i.Application.Job.Company.Name.ToLower().Contains(search));
        }

        // Sorting
        query = request.Sort switch
        {
            "-startTime" => query.OrderByDescending(i => i.StartTime),
            "startTime" => query.OrderBy(i => i.StartTime),
            "-createdAt" => query.OrderByDescending(i => i.CreatedAt),
            "createdAt" => query.OrderBy(i => i.CreatedAt),
            _ => query.OrderByDescending(i => i.StartTime)
        };

        // Pagination
        var total = await query.CountAsync(cancellationToken);
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new InterviewDto(
                i.Id,
                i.ApplicationId,
                i.Application.Job.Title,
                i.Application.Candidate.FullName,
                i.Application.Candidate.User.Email,
                i.Application.Job.Company.Name,
                i.StartTime,
                i.EndTime,
                i.InterviewType.ToString(),
                i.LocationOrLink ?? string.Empty,
                i.Notes,
                i.Status.ToString(),
                i.Interviewer.User.FullName != null && i.Interviewer.User.FullName != ""
                    ? i.Interviewer.User.FullName
                    : i.Application.Job.Company.Name
            ))
            .ToListAsync(cancellationToken);

        return new PagedResult<InterviewDto>
        {
            Items = items,
            Meta = new PagingMeta
            {
                Page = page,
                PageSize = pageSize,
                Total = total
            }
        };
    }
}

/// <summary>
/// EP-02 Handler: GET /api/v1/interviews/{id} — Chi tiết lịch phỏng vấn
/// </summary>
public class GetInterviewByIdQueryHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    : IRequestHandler<GetInterviewByIdQuery, InterviewDto?>
{
    public async Task<InterviewDto?> Handle(GetInterviewByIdQuery request, CancellationToken cancellationToken)
    {
        var i = await context.Interviews
            .Include(i => i.Application)
                .ThenInclude(a => a.Job)
                    .ThenInclude(j => j.Company)
            .Include(i => i.Application)
                .ThenInclude(a => a.Candidate)
                    .ThenInclude(c => c.User)
            .Include(i => i.Interviewer)
                .ThenInclude(e => e.User)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);

        // Chỉ ứng viên của buổi phỏng vấn, NTD của công ty, hoặc Admin
        if (i == null || !await context.CanAccessCandidateRecordAsync(currentUserService, i.Application.CandidateId, i.Application.Job.CompanyId, cancellationToken))
            return null;

        return new InterviewDto(
            i.Id,
            i.ApplicationId,
            i.Application.Job.Title,
            i.Application.Candidate.FullName,
            i.Application.Candidate.User.Email,
            i.Application.Job.Company.Name,
            i.StartTime,
            i.EndTime,
            i.InterviewType.ToString(),
            i.LocationOrLink ?? string.Empty,
            i.Notes,
            i.Status.ToString(),
            !string.IsNullOrWhiteSpace(i.Interviewer.User.FullName) ? i.Interviewer.User.FullName! : i.Application.Job.Company.Name
        );
    }
}

/// <summary>
/// Handler: GET /api/v1/interviews/{id}/evaluations — Lấy danh sách đánh giá của buổi phỏng vấn
/// </summary>
public class GetInterviewEvaluationsQueryHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    : IRequestHandler<GetInterviewEvaluationsQuery, List<InterviewEvaluationDto>>
{
    public async Task<List<InterviewEvaluationDto>> Handle(GetInterviewEvaluationsQuery request, CancellationToken cancellationToken)
    {
        // Đánh giá nội bộ của hội đồng: chỉ NTD của công ty tổ chức phỏng vấn (hoặc Admin)
        var companyId = await context.Interviews
            .Where(i => i.Id == request.InterviewId)
            .Select(i => (int?)i.Application.Job.CompanyId)
            .FirstOrDefaultAsync(cancellationToken);
        if (!await context.IsCompanyRecruiterAsync(currentUserService, companyId, cancellationToken))
            return [];

        return await context.InterviewEvaluations
            .AsNoTracking()
            .Where(e => e.InterviewId == request.InterviewId)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => new InterviewEvaluationDto(
                e.Id,
                e.InterviewId,
                e.TechnicalScore,
                e.CommunicationScore,
                e.ProblemSolvingScore,
                e.ExperienceScore,
                e.CultureFitScore,
                e.SalaryExpectationScore,
                e.OverallScore,
                e.Result.ToString(),
                e.Comments,
                e.CreatedAt
            ))
            .ToListAsync(cancellationToken);
    }
}
