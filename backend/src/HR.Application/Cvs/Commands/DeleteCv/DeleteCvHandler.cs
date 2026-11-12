using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Cvs.Commands.DeleteCv;

public class DeleteCvHandler : IRequestHandler<DeleteCvCommand, bool>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;

    public DeleteCvHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public async Task<bool> Handle(DeleteCvCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId == 0)
        {
            throw new ForbiddenException("UNAUTHORIZED", "Người dùng chưa đăng nhập.");
        }

        var cv = await _context.CandidateCvs
            .FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);

        if (cv == null)
        {
            throw new NotFoundException("CV_NOT_FOUND", "Bản CV yêu cầu không tồn tại.");
        }

        // Quyền xóa: Ứng viên sở hữu CV hoặc Admin
        var user = await _context.Users
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        bool isAdmin = _currentUserService.IsAdmin; // tên role thật là "Super Admin", không phải "ADMIN"

        if (cv.CandidateId != userId && !isAdmin)
        {
            throw new ForbiddenException("CV_FORBIDDEN_DELETE", "Bạn không có quyền xóa CV này.");
        }

        // CV đang gắn với hồ sơ ứng tuyển còn xử lý: xóa mềm CV sẽ làm hồ sơ biến mất khỏi danh sách của NTD
        var activeStatuses = new List<ApplicationStatus> { ApplicationStatus.HIRED, ApplicationStatus.REJECTED, ApplicationStatus.WITHDRAWN };
        if (await _context.Applications.AnyAsync(a => a.CandidateCvId == cv.Id && !activeStatuses.Contains(a.Status), cancellationToken))
        {
            throw new BadRequestException("CV_IN_USE", "CV đang được dùng cho hồ sơ ứng tuyển đang xử lý nên chưa thể xóa.");
        }

        // Thực hiện Soft Delete
        cv.DeletedAt = DateTime.Now;
        cv.DeletedBy = userId;
        _context.CandidateCvs.Update(cv);

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
