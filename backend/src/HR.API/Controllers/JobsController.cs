using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Models;
using HR.Application.Jobs;
using HR.Application.Jobs.Dtos;
using HR.Application.Jobs.Commands.CreateJob;
using HR.Application.Jobs.Commands.ChangeJobStatus;
using HR.Application.Jobs.Queries.GetJobs;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HR.Infrastructure.Security;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;

namespace HR.Api.Controllers;

[ApiController]
[Route("api/v1/jobs")]
[Authorize]
public class JobsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    // [BUG-JOB-07] Chỉ cho trình duyệt cache (private): ResponseCaching phía server giữ nguyên phản hồi 30 giây theo URL,
    // bỏ qua JobCacheInvalidationBehavior nên tin vừa duyệt / ẩn không cập nhật ngay trên bảng tin công khai.
    [ResponseCache(Duration = 30, Location = ResponseCacheLocation.Client, VaryByHeader = "Authorization")]
    public async Task<IActionResult> GetAll([FromQuery] GetJobsQuery query)
    {
        var result = await mediator.Send(query);
        return Ok(ApiResponse<PagedResult<JobDto>>.Ok(result));
    }

    [HttpGet("facets")]
    [AllowAnonymous]
    // [BUG-JOB-07] Cache phía trình duyệt (private), không cache phía server: số đếm facet phải cập nhật ngay khi tin đổi trạng thái
    [ResponseCache(Duration = 30, Location = ResponseCacheLocation.Client, VaryByHeader = "Authorization")]
    public async Task<IActionResult> GetFacets([FromQuery] HR.Application.Jobs.Queries.GetJobFacets.GetJobFacetsQuery query)
    {
        var result = await mediator.Send(query);
        return Ok(ApiResponse<JobFacetsDto>.Ok(result));
    }

    [HttpGet("{id:int}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await mediator.Send(new GetJobByIdQuery(id));
        if (result == null)
        {
            throw new NotFoundException("JOB_NOT_FOUND", "Không tìm thấy tin tuyển dụng.");
        }
        return Ok(ApiResponse<JobDto>.Ok(result));
    }

    [HttpPost]
    [RequirePermission("job:post")]
    public async Task<IActionResult> Create([FromBody] CreateJobCommand command)
    {
        var result = await mediator.Send(command);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, ApiResponse<JobDto>.Ok(result));
    }

    [HttpPut("{id:int}")]
    [RequirePermission("job:manage")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateJobCommand command)
    {
        if (id != command.Id)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                { "id", new[] { "ID không khớp." } }
            });
        }
        var result = await mediator.Send(command);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpDelete("{id:int}")]
    [RequirePermission("job:manage")]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await mediator.Send(new DeleteJobCommand(id));
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPatch("{id:int}/status")]
    [RequirePermission("job:moderate", "job:manage")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] ChangeJobStatusCommand command)
    {
        if (id != command.Id)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                { "id", new[] { "ID không khớp." } }
            });
        }
        var result = await mediator.Send(command);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("{id:int}/view")]
    [AllowAnonymous]
    public async Task<IActionResult> TrackView(
        int id, 
        [FromServices] IApplicationDbContext context, 
        [FromServices] ICurrentUserService currentUserService,
        CancellationToken cancellationToken)
    {
        var job = await context.Jobs.Include(j => j.Employer).FirstOrDefaultAsync(j => j.Id == id && j.DeletedAt == null, cancellationToken);
        if (job != null)
        {
            var userId = currentUserService.UserId > 0 ? currentUserService.UserId : (int?)null;
            if (userId == null || job.Employer?.UserId != userId)
            {
                var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
                var cutoff = System.DateTime.Now.AddSeconds(-10);

                var isRecentView = await context.JobViewLogs.AnyAsync(v =>
                    v.JobId == job.Id &&
                    ((userId != null && v.UserId == userId) || (userId == null && v.IpAddress == ip)) &&
                    v.ViewedAt >= cutoff,
                    cancellationToken);

                if (!isRecentView)
                {
                    context.JobViewLogs.Add(new Domain.Entities.JobViewLog
                    {
                        JobId = job.Id,
                        UserId = userId,
                        IpAddress = ip,
                        UserAgent = Request.Headers.UserAgent.ToString(),
                        ViewedAt = System.DateTime.Now
                    });
                    await context.SaveChangesAsync(cancellationToken);
                }
            }
        }
        return Ok(ApiResponse<bool>.Ok(true));
    }

    [HttpPost("{id:int}/promote")]
    public async Task<IActionResult> PromoteJob(int id, [FromBody] HR.Application.Jobs.Commands.PromoteJob.PromoteJobDto dto)
    {
        var result = await mediator.Send(new HR.Application.Jobs.Commands.PromoteJob.PromoteJobCommand(id, dto));
        return Ok(ApiResponse<HR.Application.Jobs.Commands.PromoteJob.PromoteJobResultDto>.Ok(result));
    }

    /// <summary>
    /// Dashboard kiểm duyệt & phòng chống gian lận dành cho Quản trị viên
    /// </summary>
    [HttpGet("moderation-dashboard")]
    [RequirePermission("job:moderate", "user-role:view")] // Kiểm duyệt toàn nền tảng: Admin, không phải NTD
    public async Task<IActionResult> GetModerationDashboard()
    {
        var result = await mediator.Send(new HR.Application.Jobs.Queries.GetFraudModerationDashboard.GetFraudModerationDashboardQuery());
        return Ok(ApiResponse<HR.Application.Jobs.Queries.GetFraudModerationDashboard.FraudModerationDashboardDto>.Ok(result));
    }

    /// <summary>
    /// Kiểm duyệt tin tuyển dụng (Duyệt, Khoá vi phạm, Đánh dấu rủi ro)
    /// </summary>
    [HttpPost("{id:int}/moderate")]
    [RequirePermission("job:moderate", "user-role:manage")] // Kiểm duyệt toàn nền tảng: Admin, không phải NTD
    public async Task<IActionResult> ModerateJob(int id, [FromBody] HR.Application.Jobs.Commands.ModerateJob.ModerateJobRequest request)
    {
        var result = await mediator.Send(new HR.Application.Jobs.Commands.ModerateJob.ModerateJobCommand(id, request));
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
