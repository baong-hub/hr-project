using HR.Application.Common.Helpers;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Exceptions;
using HR.Application.Auth.Dtos;

namespace HR.Application.Auth.Commands.Login;

public class LoginHandler : IRequestHandler<LoginCommand, LoginResultDto>
{
    private readonly IApplicationDbContext _context;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IJwtService _jwtService;
    private readonly ICurrentUserService _currentUserService;

    public LoginHandler(IApplicationDbContext context, IPasswordHasher passwordHasher, IJwtService jwtService, ICurrentUserService currentUserService)
    {
        _currentUserService = currentUserService;
        _context = context;
        _passwordHasher = passwordHasher;
        _jwtService = jwtService;
    }

    public async Task<LoginResultDto> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLower();
        var user = await _context.Users
            .Include(u => u.Role)
            .Include(u => u.Candidate)
            .Include(u => u.Employer)
                .ThenInclude(e => e!.Company)
            .FirstOrDefaultAsync(u => u.Email == email && u.DeletedAt == null, cancellationToken); // [BUG-AUTH-10]

        if (user == null || !_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            throw new BadRequestException("AUTH_INVALID_CREDENTIALS", "Email hoặc mật khẩu không chính xác");
        }

        if (user.Status == UserStatus.BLOCKED || !user.IsActive)
        {
            throw new ForbiddenException("AUTH_ACCOUNT_BLOCKED", "Tài khoản đã bị khóa bởi quản trị viên");
        }

        // Generate Refresh Token
        var refreshTokenValue = Guid.NewGuid().ToString("N");
        var refreshToken = new HR.Domain.Entities.RefreshToken
        {
            UserId = user.Id,
            Token = refreshTokenValue,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsRevoked = false
        };

        _context.RefreshTokens.Add(refreshToken);
        var session = _context.StartSession(_currentUserService, user.Id, refreshTokenValue, refreshToken.ExpiresAt);

        // Get Permissions
        var permissions = await _context.GetEffectivePermissionCodesAsync(user, cancellationToken); // mọi vai trò đang kích hoạt
        var roleNames = await _context.GetActiveRoleNamesAsync(user, cancellationToken);

        // Generate Access Token
        var accessToken = _jwtService.GenerateToken(
            userId: user.Id,
            username: user.Email,
            siteId: user.SiteId,
            allowedSiteIds: await _context.GetAllowedSiteIdsAsync(user, cancellationToken),
            minRoleLevel: await _context.GetMinRoleLevelAsync(user, cancellationToken),
            roles: roleNames,
            permissions: permissions,
            staffId: null,
            sessionId: session.SessionId,
            accountType: null,
            permissionsVersion: session.PermissionsVersion
        );

        await _context.SaveChangesAsync(cancellationToken);

        var displayName = !string.IsNullOrWhiteSpace(user.FullName)
            ? user.FullName
            : user.Candidate?.FullName 
              ?? user.Employer?.Company?.Name 
              ?? user.Email.Split('@')[0];

        var avatarUrl = user.AvatarUrl ?? user.Candidate?.AvatarUrl ?? user.Employer?.Company?.LogoUrl;
        var companyName = user.Employer?.Company?.Name;
        var companyLogo = user.Employer?.Company?.LogoUrl ?? user.Employer?.Company?.Logo;

        return new LoginResultDto
        {
            AccessToken = accessToken,
            RefreshToken = refreshTokenValue,
            User = new UserInfoDto
            {
                Id = user.Id,
                Email = user.Email,
                Role = user.Role.Name,
                FullName = displayName,
                AvatarUrl = avatarUrl,
                CompanyName = companyName,
                CompanyLogoUrl = companyLogo,
                CompanyId = user.Employer?.CompanyId,
                Permissions = permissions
            }
        };
    }
}
