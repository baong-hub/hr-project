using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.UserRoles;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Auth.Sessions;

public record RevokeAllUserSessionsCommand(int TargetUserId, int RevokedByUserId, string? ExceptSessionId = null) : IRequest<ApiResponse<int>>;

public class RevokeAllUserSessionsCommandHandler(
    IApplicationDbContext context,
    ISessionValidationService sessionValidationService,
    ICurrentUserService currentUserService
) : IRequestHandler<RevokeAllUserSessionsCommand, ApiResponse<int>>
{
    public async Task<ApiResponse<int>> Handle(RevokeAllUserSessionsCommand request, CancellationToken cancellationToken)
    {
        if (request.TargetUserId != currentUserService.UserId)
        {
            var targetUser = await context.Users.FirstOrDefaultAsync(u => u.Id == request.TargetUserId, cancellationToken);
            if (targetUser != null)
            {
                await RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, targetUser, cancellationToken);
            }
        }

        var query = context.UserSessions
            .Where(x => x.UserId == request.TargetUserId && !x.IsRevoked);

        if (!string.IsNullOrEmpty(request.ExceptSessionId))
        {
            query = query.Where(x => x.SessionId != request.ExceptSessionId);
        }

        var sessionsToRevoke = await query.ToListAsync(cancellationToken);

        var now = DateTime.Now;
        foreach (var s in sessionsToRevoke)
        {
            s.IsRevoked = true;
            s.RevokedAt = now;
            s.RevokedBy = request.RevokedByUserId;
            s.UpdatedAt = now;

            sessionValidationService.InvalidateSessionCache(s.SessionId);
        }

        // [BUG-AUTH-14] Thu hồi luôn refresh token còn hiệu lực của user (trừ token của phiên được giữ lại),
        // nếu không refresh token chưa gắn phiên vẫn lấy được access token mới.
        var keepRefreshToken = string.IsNullOrEmpty(request.ExceptSessionId)
            ? null
            : await context.UserSessions.Where(s => s.SessionId == request.ExceptSessionId)
                .Select(s => s.RefreshToken).FirstOrDefaultAsync(cancellationToken);
        var tokens = await context.RefreshTokens
            .Where(t => t.UserId == request.TargetUserId && !t.IsRevoked && t.Token != keepRefreshToken)
            .ToListAsync(cancellationToken);
        foreach (var t in tokens) t.IsRevoked = true;

        if (sessionsToRevoke.Count > 0 || tokens.Count > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ApiResponse<int>.Ok(sessionsToRevoke.Count);
    }
}

