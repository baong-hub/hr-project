using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.UserRoles;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Auth.Sessions;

public record RevokeSessionCommand(string SessionId, int RevokedByUserId) : IRequest<ApiResponse<bool>>;

public class RevokeSessionCommandHandler(
    IApplicationDbContext context,
    ISessionValidationService sessionValidationService,
    ICurrentUserService currentUserService
) : IRequestHandler<RevokeSessionCommand, ApiResponse<bool>>
{
    public async Task<ApiResponse<bool>> Handle(RevokeSessionCommand request, CancellationToken cancellationToken)
    {
        var session = await context.UserSessions
            .FirstOrDefaultAsync(x => x.SessionId == request.SessionId, cancellationToken);

        if (session == null)
        {
            // [BUG-AUTH-11] Trả 404 thay vì 200 kèm success=false
            throw new HR.Application.Common.Exceptions.NotFoundException("SESSION_NOT_FOUND", "Không tìm thấy phiên đăng nhập");
        }

        if (session.UserId != currentUserService.UserId)
        {
            var targetUser = await context.Users.FirstOrDefaultAsync(u => u.Id == session.UserId, cancellationToken);
            if (targetUser != null)
            {
                await RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, targetUser, cancellationToken);
            }
        }

        if (session.IsRevoked)
        {
            return ApiResponse<bool>.Ok(true);
        }

        session.IsRevoked = true;
        session.RevokedAt = DateTime.Now;
        session.RevokedBy = request.RevokedByUserId;
        session.UpdatedAt = DateTime.Now;

        await context.SaveChangesAsync(cancellationToken);

        // Invalidate cache
        sessionValidationService.InvalidateSessionCache(request.SessionId);

        return ApiResponse<bool>.Ok(true);
    }
}

