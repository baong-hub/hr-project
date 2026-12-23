using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HR.Application.Users.Commands;

public record ExportUserDataResultDto(
    int UserId,
    string Email,
    string FullName,
    string? PhoneNumber,
    DateTime CreatedAt,
    object? CandidateProfile,
    List<object> Applications,
    List<object> SavedJobs,
    string ExportedAt,
    string LegalNotice,
    // Quyền truy cập dữ liệu (NĐ 13/2023): xuất đủ mọi dữ liệu liên hệ đang lưu về người dùng
    string? Phone = null,
    string? Address = null
);

public record ExportUserDataQuery(int UserId) : IRequest<ExportUserDataResultDto?>;

public class ExportUserDataHandler : IRequestHandler<ExportUserDataQuery, ExportUserDataResultDto?>
{
    private readonly IApplicationDbContext _context;

    public ExportUserDataHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ExportUserDataResultDto?> Handle(ExportUserDataQuery request, CancellationToken cancellationToken)
    {
        var user = await _context.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == request.UserId && u.DeletedAt == null, cancellationToken);

        if (user == null) return null;

        var candidate = await _context.Candidates
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == user.Id, cancellationToken);

        object? candidateProfile = null;
        if (candidate != null)
        {
            var educations = await _context.CandidateEducations.Where(e => e.CandidateId == candidate.Id).ToListAsync(cancellationToken);
            var experiences = await _context.CandidateExperiences.Where(e => e.CandidateId == candidate.Id).ToListAsync(cancellationToken);
            var skills = await _context.CandidateSkills.Where(s => s.CandidateId == candidate.Id).ToListAsync(cancellationToken);

            candidateProfile = new
            {
                candidate.Id,
                candidate.FullName,
                candidate.BirthDate,
                Gender = candidate.Gender?.ToString(),
                candidate.Objective,
                candidate.ExperienceSummary,
                candidate.Skills,
                Educations = educations,
                Experiences = experiences,
                CandidateSkills = skills
            };
        }

        var applications = await _context.Applications
            .AsNoTracking()
            .Where(a => a.CandidateId == user.Id && a.DeletedAt == null)
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new
            {
                a.Id,
                a.JobId,
                Status = a.Status.ToString(),
                a.AppliedAt,
                a.CreatedAt
            })
            .Cast<object>()
            .ToListAsync(cancellationToken);

        var savedJobs = await _context.SavedJobs
            .AsNoTracking()
            .Where(s => s.CandidateId == user.Id)
            .Select(s => new
            {
                s.JobId,
                s.SavedAt
            })
            .Cast<object>()
            .ToListAsync(cancellationToken);

        return new ExportUserDataResultDto(
            UserId: user.Id,
            Email: user.Email,
            FullName: user.FullName ?? string.Empty,
            PhoneNumber: user.PhoneNumber,
            CreatedAt: user.CreatedAt,
            CandidateProfile: candidateProfile,
            Applications: applications,
            SavedJobs: savedJobs,
            ExportedAt: DateTime.UtcNow.ToString("O"),
            LegalNotice: "Bản sao lưu dữ liệu cá nhân theo quy định tại Nghị định số 13/2023/NĐ-CP về Bảo vệ dữ liệu cá nhân.",
            Phone: user.Phone,
            Address: user.Address
        );
    }
}

public record AnonymizeUserCommand(int UserId) : IRequest<bool>;

public class AnonymizeUserHandler : IRequestHandler<AnonymizeUserCommand, bool>
{
    private readonly IApplicationDbContext _context;
    private readonly IStorageService _storageService;
    private readonly Microsoft.Extensions.Logging.ILogger<AnonymizeUserHandler> _logger;
    private readonly ISessionValidationService _sessionValidationService;

    public AnonymizeUserHandler(
        IApplicationDbContext context,
        IStorageService storageService,
        Microsoft.Extensions.Logging.ILogger<AnonymizeUserHandler> logger,
        ISessionValidationService sessionValidationService)
    {
        _context = context;
        _storageService = storageService;
        _logger = logger;
        _sessionValidationService = sessionValidationService;
    }

    public async Task<bool> Handle(AnonymizeUserCommand request, CancellationToken cancellationToken)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken);
        if (user == null) return false;

        // [BUG-USER-02] Gom các file cá nhân đã upload (avatar user/ứng viên, file CV) trước khi xoá đường dẫn trong DB
        var filesToDelete = new List<string>();
        if (!string.IsNullOrWhiteSpace(user.AvatarUrl)) filesToDelete.Add(user.AvatarUrl);

        // Xóa mọi thông tin định danh (NĐ 13/2023). Username / Email vẫn phải duy nhất nên thay bằng giá trị ngẫu nhiên.
        var suffix = Guid.NewGuid().ToString("N")[..6];
        user.FullName = $"Ẩn danh #{user.Id}";
        user.Username = $"deleted_{user.Id}_{suffix}";
        user.Email = $"anonymized_{user.Id}_{suffix}@deleted.local";
        user.PhoneNumber = string.Empty;
        user.Phone = null;
        user.Address = null;
        user.AvatarUrl = null;
        // Cắt liên kết đăng nhập Google và vô hiệu các link xác thực / đặt lại mật khẩu còn hạn
        user.GoogleId = null;
        user.EmailVerificationToken = null;
        user.EmailVerificationTokenExpiresAt = null;
        user.PasswordResetToken = null;
        user.PasswordResetTokenExpiresAt = null;
        user.IsActive = false;
        user.DeletedAt = DateTime.Now;

        // Anonymize candidate profile if exists
        var candidate = await _context.Candidates.FirstOrDefaultAsync(c => c.Id == user.Id, cancellationToken);
        if (candidate != null)
        {
            if (!string.IsNullOrWhiteSpace(candidate.AvatarUrl)) filesToDelete.Add(candidate.AvatarUrl);
            var cvs = await _context.CandidateCvs.Where(cv => cv.CandidateId == candidate.Id).ToListAsync(cancellationToken);
            foreach (var cv in cvs)
            {
                if (!string.IsNullOrWhiteSpace(cv.FileUrl)) filesToDelete.Add(cv.FileUrl);
                cv.FileUrl = null;
            }

            candidate.FullName = $"Ẩn danh #{user.Id}";
            candidate.AvatarUrl = null;
            candidate.BirthDate = null;
            candidate.Gender = null;
            candidate.VisibilityStatus = HR.Domain.Enums.CandidateVisibilityStatus.PRIVATE;
            candidate.Objective = null;
            candidate.ExperienceSummary = null;
            candidate.Skills = null;
            candidate.DeletedAt = DateTime.Now;
        }

        // Revoke active refresh tokens
        var tokens = await _context.RefreshTokens.Where(t => t.UserId == user.Id).ToListAsync(cancellationToken);
        foreach (var t in tokens)
        {
            t.IsRevoked = true;
        }

        // Remove active sessions
        var sessions = await _context.UserSessions.Where(s => s.UserId == user.Id).ToListAsync(cancellationToken);
        _context.UserSessions.RemoveRange(sessions);

        await _context.SaveChangesAsync(cancellationToken);

        // [BUG-USER-05] Xoá cache phiên để access token còn hạn bị từ chối ngay
        foreach (var session in sessions)
        {
            _sessionValidationService.InvalidateSessionCache(session.SessionId);
        }

        // Xoá file sau khi DB đã lưu; lỗi xoá file chỉ ghi log, không rollback việc ẩn danh hoá
        foreach (var fileUrl in filesToDelete.Distinct())
        {
            // Chỉ xoá file nội bộ do hệ thống lưu (vd. ảnh Google là URL ngoài thì bỏ qua)
            if (!fileUrl.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                await _storageService.DeleteFileAsync(fileUrl, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không xoá được file {FileUrl} khi ẩn danh hoá user {UserId}", fileUrl, user.Id);
            }
        }

        return true;
    }
}
