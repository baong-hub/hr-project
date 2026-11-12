using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using HR.Application.Common.Interfaces;

namespace HR.Application.Auth.Commands.Logout;

public class LogoutHandler : IRequestHandler<LogoutCommand, bool>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly ISessionValidationService _sessionValidationService;

    public LogoutHandler(IApplicationDbContext context, ICurrentUserService currentUserService, ISessionValidationService sessionValidationService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _sessionValidationService = sessionValidationService;
    }

    public async Task<bool> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        var tokenRecord = await _context.RefreshTokens
            .FirstOrDefaultAsync(rt => rt.Token == request.RefreshToken, cancellationToken);

        if (tokenRecord != null)
        {
            tokenRecord.IsRevoked = true;
        }

        // Thu hồi phiên: access token (claim "sid") bị từ chối ngay thay vì còn dùng được tới khi hết hạn
        var sessionId = _currentUserService.SessionId;
        var session = await _context.UserSessions.FirstOrDefaultAsync(s =>
            (sessionId != null && s.SessionId == sessionId) || (request.RefreshToken != null && s.RefreshToken == request.RefreshToken),
            cancellationToken);
        if (session != null && !session.IsRevoked)
        {
            session.IsRevoked = true;
            session.RevokedAt = DateTime.Now;
            session.RevokedBy = _currentUserService.UserId > 0 ? _currentUserService.UserId : session.UserId;
            _sessionValidationService.InvalidateSessionCache(session.SessionId);
        }

        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
