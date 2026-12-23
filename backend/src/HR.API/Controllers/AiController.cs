using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using Microsoft.AspNetCore.Authorization;
using HR.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace HR.API.Controllers;

[ApiController]
[Route("api/v1/ai")]
[Authorize]
public class AiController(
    IAiService aiService,
    ICurrentUserService currentUserService,
    IApplicationDbContext context) : ControllerBase
{
    // AI sàng lọc / xếp hạng ứng viên thuộc gói PRO trở lên (ném ForbiddenException -> 403 qua middleware)
    private async Task EnsureAiPlanAsync(int jobId)
    {
        if (currentUserService.IsAdmin) return;
        var companyId = await context.Jobs.Where(j => j.Id == jobId).Select(j => j.CompanyId).FirstAsync();
        await HR.Application.Common.Helpers.SubscriptionLimitHelper.EnsureAiScreeningAsync(context, companyId, HttpContext.RequestAborted);
    }

    // Admin, hoặc NTD thuộc công ty đăng tin
    private async Task<bool> OwnsJobAsync(int jobId)
    {
        if (currentUserService.IsAdmin) return true;
        var userId = currentUserService.UserId;
        var companyId = await context.Jobs.Where(j => j.Id == jobId).Select(j => (int?)j.CompanyId).FirstOrDefaultAsync();
        return companyId.HasValue && await context.Employers.AnyAsync(e => e.UserId == userId && e.CompanyId == companyId);
    }

    public class AnalyzeJobFitRequest
    {
        public int JobId { get; set; }
        public int? CandidateId { get; set; }
    }

    public class GenerateJdRequest
    {
        public string Title { get; set; } = string.Empty;
        public string? Keywords { get; set; }
    }

    public class AiChatRequest
    {
        public string Message { get; set; } = string.Empty;
        public int? JobId { get; set; }
    }

    public class GenerateInterviewQuestionsRequest
    {
        public int JobId { get; set; }
        public int CandidateId { get; set; }
    }

    public class RankCandidatesRequest
    {
        public int JobId { get; set; }
    }

    /// <summary>
    /// Phân tích mức độ phù hợp giữa CV của ứng viên và một công việc cụ thể
    /// </summary>
    [HttpPost("analyze-job-fit")]
    public async Task<IActionResult> AnalyzeJobFit([FromBody] AnalyzeJobFitRequest request)
    {
        var targetCandidateId = request.CandidateId.HasValue && request.CandidateId.Value > 0
            ? request.CandidateId.Value
            : currentUserService.UserId;

        // Phân tích hồ sơ người khác: chỉ Admin hoặc NTD của công ty mà ứng viên đã ứng tuyển vào tin này
        if (targetCandidateId != currentUserService.UserId
            && !(await OwnsJobAsync(request.JobId) && await context.Applications.AnyAsync(a => a.JobId == request.JobId && a.CandidateId == targetCandidateId)))
        {
            return NotFound(ApiResponse<JobFitAnalysisResult>.Fail("NOT_FOUND", "Không tìm thấy dữ liệu."));
        }

        var result = await aiService.AnalyzeJobFitAsync(targetCandidateId, request.JobId);
        return Ok(ApiResponse<JobFitAnalysisResult>.Ok(result));
    }

    /// <summary>
    /// Tự động sinh mô tả công việc (Job Description) từ tiêu đề và từ khóa
    /// </summary>
    [HttpPost("generate-jd")]
    [RequirePermission("job:manage")] // Chỉ NTD / Admin
    public async Task<IActionResult> GenerateJd([FromBody] GenerateJdRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return BadRequest(ApiResponse<GenerateJdResult>.Fail("INVALID_TITLE", "Vui lòng cung cấp tiêu đề công việc."));
        }

        var result = await aiService.GenerateJobDescriptionAsync(request.Title, request.Keywords);
        return Ok(ApiResponse<GenerateJdResult>.Ok(result));
    }

    /// <summary>
    /// Trò chuyện trực tiếp với Trợ lý Tuyển dụng AI (có nhận diện bối cảnh công việc hiện tại)
    /// </summary>
    [HttpPost("chat")]
    public async Task<IActionResult> Chat([FromBody] AiChatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return BadRequest(ApiResponse<string>.Fail("INVALID_MESSAGE", "Nội dung tin nhắn không được để trống."));
        }

        var userId = currentUserService.UserId;
        var reply = await aiService.ChatWithAssistantAsync(userId, request.Message, request.JobId);
        return Ok(ApiResponse<object>.Ok(new { reply }));
    }

    /// <summary>
    /// AI tự động sinh bộ câu hỏi phỏng vấn chuyên sâu dựa trên JD công việc và hồ sơ ứng viên
    /// </summary>
    [HttpPost("generate-interview-questions")]
    [RequirePermission("job:manage")] // Chỉ NTD / Admin
    public async Task<IActionResult> GenerateInterviewQuestions([FromBody] GenerateInterviewQuestionsRequest request)
    {
        if (request.JobId <= 0)
        {
            return BadRequest(ApiResponse<InterviewQuestionsResult>.Fail("INVALID_JOB_ID", "Vui lòng cung cấp mã công việc hợp lệ."));
        }
        if (!await OwnsJobAsync(request.JobId))
            return NotFound(ApiResponse<InterviewQuestionsResult>.Fail("JOB_NOT_FOUND", "Không tìm thấy tin tuyển dụng."));
        await EnsureAiPlanAsync(request.JobId);

        if (!currentUserService.IsAdmin
            && !await context.Applications.AnyAsync(a => a.JobId == request.JobId && a.CandidateId == request.CandidateId && a.DeletedAt == null))
        {
            return NotFound(ApiResponse<InterviewQuestionsResult>.Fail("NOT_FOUND", "Không tìm thấy dữ liệu."));
        }

        var result = await aiService.GenerateInterviewQuestionsAsync(request.JobId, request.CandidateId);
        return Ok(ApiResponse<InterviewQuestionsResult>.Ok(result));
    }

    /// <summary>
    /// Gợi ý các công việc phù hợp nhất cho ứng viên đang đăng nhập dựa trên CV & kỹ năng
    /// </summary>
    [HttpGet("recommended-jobs")]
    public async Task<IActionResult> GetRecommendedJobs([FromQuery] int limit = 6)
    {
        var candidateUserId = currentUserService.UserId;
        var result = await aiService.GetRecommendedJobsAsync(candidateUserId, limit);
        return Ok(ApiResponse<System.Collections.Generic.List<JobRecommendationResult>>.Ok(result));
    }

    /// <summary>
    /// Tự động chấm điểm & xếp hạng danh sách ứng viên đã nộp theo JD công việc
    /// </summary>
    [HttpPost("rank-candidates")]
    [RequirePermission("job:manage")] // Chỉ NTD / Admin
    public async Task<IActionResult> RankCandidates([FromBody] RankCandidatesRequest request)
    {
        if (request.JobId <= 0)
        {
            return BadRequest(ApiResponse<System.Collections.Generic.List<CandidateRankResult>>.Fail("INVALID_JOB_ID", "Vui lòng cung cấp mã công việc hợp lệ."));
        }
        if (!await OwnsJobAsync(request.JobId))
            return NotFound(ApiResponse<System.Collections.Generic.List<CandidateRankResult>>.Fail("JOB_NOT_FOUND", "Không tìm thấy tin tuyển dụng."));
        await EnsureAiPlanAsync(request.JobId);

        var result = await aiService.RankCandidatesForJobAsync(request.JobId);
        return Ok(ApiResponse<System.Collections.Generic.List<CandidateRankResult>>.Ok(result));
    }
}


