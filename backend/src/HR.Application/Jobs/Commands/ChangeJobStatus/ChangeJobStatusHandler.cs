using System.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Exceptions;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Jobs.Commands.ChangeJobStatus;

public class ChangeJobStatusHandler : IRequestHandler<ChangeJobStatusCommand, bool>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public ChangeJobStatusHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<bool> Handle(ChangeJobStatusCommand request, CancellationToken cancellationToken)
    {
        var job = await _context.Jobs
            .FirstOrDefaultAsync(j => j.Id == request.Id, cancellationToken);

        if (job == null)
        {
            throw new NotFoundException("JOB_NOT_FOUND", "Không tìm thấy tin tuyển dụng yêu cầu.");
        }

        var userId = _currentUserService.UserId;
        var employer = await _context.Employers
            .FirstOrDefaultAsync(e => e.UserId == userId, cancellationToken);
        var isAdmin = _currentUserService.IsAdmin;

        // Authorization: only job owner or admin can edit status
        if (!isAdmin && (employer == null || job.EmployerId != employer.Id))
        {
            throw new ForbiddenException("JOB_FORBIDDEN_MODIFICATION", "Bạn không có quyền thao tác trên tin tuyển dụng này.");
        }

        var newStatus = Enum.Parse<JobStatus>(request.Status, true);

        // Nhà tuyển dụng chỉ được chuyển theo bảng dưới; duyệt / từ chối / xuất bản lần đầu là quyền kiểm duyệt của Admin
        if (!isAdmin && !IsAllowedEmployerTransition(job.Status, newStatus))
        {
            throw new ForbiddenException("JOB_INVALID_STATUS_TRANSITION",
                $"Không thể chuyển tin từ trạng thái {job.Status} sang {newStatus}. Tin mới / bị từ chối cần được Admin phê duyệt.");
        }

        // Chặn lách kiểm duyệt: tin PAUSED nhưng nội dung đã sửa chưa được duyệt (ModerationStatus != APPROVED) không được bật lại
        if (!isAdmin && job.Status == JobStatus.PAUSED && newStatus == JobStatus.PUBLISHED
            && !string.Equals(job.ModerationStatus, "APPROVED", StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenException("JOB_INVALID_STATUS_TRANSITION",
                "Tin đã chỉnh sửa nội dung cần được Admin phê duyệt lại trước khi xuất bản.");
        }

        // Doanh nghiệp bị Admin khóa: NTD không đăng / bật lại / gửi duyệt tin cho tới khi được mở khóa
        if (!isAdmin && (newStatus == JobStatus.PUBLISHED || newStatus == JobStatus.PENDING_REVIEW))
        {
            var companySuspended = await _context.Companies.AnyAsync(
                c => c.Id == job.CompanyId && c.VerificationStatus == CompanyVerificationStatus.SUSPENDED, cancellationToken);
            if (companySuspended)
            {
                throw new ForbiddenException("COMPANY_SUSPENDED", "Doanh nghiệp đang bị khóa, không thể đăng hoặc bật lại tin tuyển dụng.");
            }
        }

        if (newStatus == JobStatus.PUBLISHED && job.ExpiredAt.Date < DateTime.Today)
        {
            throw new BadRequestException("JOB_ALREADY_EXPIRED", "Tin đã quá hạn nộp hồ sơ. Vui lòng cập nhật hạn nộp trước khi đăng lại.");
        }

        // Mở lại một tin đang đóng (nháp / bị từ chối / hết hạn -> chờ duyệt) chiếm thêm hạn mức tin đang mở của gói
        if (!isAdmin && !SubscriptionLimitHelper.OpenJobStatuses.Contains(job.Status) && SubscriptionLimitHelper.OpenJobStatuses.Contains(newStatus))
        {
            await _context.EnsureCanOpenJobAsync(job.CompanyId, cancellationToken);
        }

        // Admin xuất bản tin = đã kiểm duyệt nội dung: ghi nhận APPROVED để chủ tin tạm dừng / bật lại được về sau
        if (isAdmin && newStatus == JobStatus.PUBLISHED)
        {
            job.ModerationStatus = "APPROVED";
        }

        // [BUG-JOB-02] Lưu lý do từ chối vào ghi chú kiểm duyệt
        if (newStatus == JobStatus.REJECTED && !string.IsNullOrWhiteSpace(request.Note))
        {
            job.ModerationNotes = request.Note.Trim();
            job.ModeratedAt = DateTime.Now;
        }

        job.Status = newStatus;
        job.UpdatedAt = DateTime.Now;

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static bool IsAllowedEmployerTransition(JobStatus from, JobStatus to) => (from, to) switch
    {
        (JobStatus.PUBLISHED, JobStatus.PAUSED) => true,
        (JobStatus.PAUSED, JobStatus.PUBLISHED) => true,          // bật lại tin đã được duyệt
        (JobStatus.DRAFT, JobStatus.PENDING_REVIEW) => true,      // gửi duyệt
        (JobStatus.REJECTED, JobStatus.PENDING_REVIEW) => true,   // sửa xong gửi duyệt lại
        (JobStatus.EXPIRED, JobStatus.PENDING_REVIEW) => true,    // gia hạn -> duyệt lại
        (_, JobStatus.CLOSED) => from != JobStatus.CLOSED,
        _ => false
    };
}
