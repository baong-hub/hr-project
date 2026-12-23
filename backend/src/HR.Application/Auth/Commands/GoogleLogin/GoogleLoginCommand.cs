using HR.Application.Common.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Auth.Dtos;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

using Microsoft.Extensions.Logging;

namespace HR.Application.Auth.Commands.GoogleLogin;

public record GoogleLoginCommand(
    string? Email,
    string? GoogleToken,
    string? FullName,
    string? AvatarUrl) : IRequest<LoginResultDto>;

public class GoogleLoginCommandHandler(
    IApplicationDbContext context,
    IJwtService jwtService,
    IPasswordHasher passwordHasher,
    ILogger<GoogleLoginCommandHandler> logger,
    ICurrentUserService currentUserService,
    IGoogleTokenValidator googleTokenValidator,
    ISessionValidationService? sessionValidationService = null) : IRequestHandler<GoogleLoginCommand, LoginResultDto>
{
    public async Task<LoginResultDto> Handle(GoogleLoginCommand request, CancellationToken cancellationToken)
    {
        logger.LogInformation("Attempting Google OAuth login verification");
        if (string.IsNullOrWhiteSpace(request.GoogleToken))
        {
            throw new BadRequestException("GOOGLE_TOKEN_REQUIRED", "Google Token là bắt buộc để đăng nhập bằng Google.");
        }

        string email;
        string? verifiedFullName = null;
        string? verifiedAvatarUrl = null;

        try
        {
            var payload = await googleTokenValidator.ValidateAsync(request.GoogleToken.Trim(), cancellationToken);

            if (string.IsNullOrWhiteSpace(payload.Email))
            {
                throw new UnauthorizedException("INVALID_GOOGLE_TOKEN", "Không tìm thấy thông tin email đã xác thực từ Google.");
            }

            if (!payload.EmailVerified)
            {
                throw new UnauthorizedException("UNVERIFIED_GOOGLE_EMAIL", "Email Google chưa được xác thực.");
            }

            email = payload.Email.Trim().ToLowerInvariant();
            verifiedFullName = payload.Name;
            verifiedAvatarUrl = payload.Picture;
            logger.LogInformation("Google token verified successfully for email {Email}", email);
        }
        catch (UnauthorizedException ex)
        {
            logger.LogWarning("Google login unauthorized: {Reason}", ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Google login failed unexpectedly");
            // Chi tiết lỗi đã ghi log; không trả exception message nội bộ về client
            throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Lỗi xác thực với Google. Vui lòng thử lại.");
        }

        var fullName = !string.IsNullOrWhiteSpace(verifiedFullName) ? verifiedFullName : request.FullName;
        // Avatar chỉ lấy từ payload Google đã xác minh, không tin request.AvatarUrl từ client
        var avatarUrl = !string.IsNullOrWhiteSpace(verifiedAvatarUrl) ? verifiedAvatarUrl : null;

        var user = await context.Users
            .Include(u => u.Role)
            .Include(u => u.Candidate)
            .Include(u => u.Employer)
                .ThenInclude(e => e!.Company)
            .FirstOrDefaultAsync(u => u.Email == email && u.DeletedAt == null, cancellationToken);

        if (user == null)
        {
            // Tự động khởi tạo tài khoản Ứng viên mới qua Google
            var role = await context.Roles.FirstOrDefaultAsync(r => r.Name == "CANDIDATE" || r.Name == "Ứng viên", cancellationToken)
                       ?? await context.Roles.FirstOrDefaultAsync(cancellationToken);

            if (role == null)
            {
                throw new NotFoundException("ROLE_NOT_FOUND", "Không tìm thấy vai trò Ứng viên trong hệ thống.");
            }

            var site = await context.Sites.FirstOrDefaultAsync(cancellationToken);
            var siteId = site?.Id ?? 1;

            user = new User
            {
                Username = email,
                Email = email,
                PasswordHash = passwordHasher.Hash(Guid.NewGuid().ToString("N")),
                PhoneNumber = "0000000000",
                FullName = string.IsNullOrWhiteSpace(fullName) ? email.Split('@')[0] : fullName.Trim(),
                AvatarUrl = avatarUrl,
                RoleId = role.Id,
                SiteId = siteId,
                AccountType = AccountType.User,
                IsEmailVerified = true,
                Status = UserStatus.ACTIVE
            };

            context.Users.Add(user);
            await context.SaveChangesAsync(cancellationToken);

            var candidate = new Candidate
            {
                Id = user.Id,
                FullName = user.FullName,
                AvatarUrl = avatarUrl
            };
            context.Candidates.Add(candidate);
            context.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });

            var rolePerms = await context.RolePermissions
                .Where(rp => rp.RoleId == role.Id)
                .ToListAsync(cancellationToken);

            foreach (var rp in rolePerms)
            {
                context.UserPermissions.Add(new UserPermission
                {
                    UserId = user.Id,
                    PermissionId = rp.PermissionId,
                    DataScope = rp.DataScope,
                    IsCustom = false
                });
            }

            await context.SaveChangesAsync(cancellationToken);
            user.Role = role;
            user.Candidate = candidate;
        }
        else
        {
            if (user.Status == UserStatus.BLOCKED || !user.IsActive)
            {
                throw new ForbiddenException("AUTH_ACCOUNT_BLOCKED", "Tài khoản đã bị khóa bởi quản trị viên.");
            }

            if (!user.IsEmailVerified)
            {
                // Chống pre-account-takeover: huỷ mật khẩu cũ, xoá token xác thực/đặt lại và thu hồi mọi phiên cũ
                user.IsEmailVerified = true;
                user.PasswordHash = passwordHasher.Hash(Guid.NewGuid().ToString("N"));
                user.EmailVerificationToken = null;
                user.EmailVerificationTokenExpiresAt = null;
                user.PasswordResetToken = null;
                user.PasswordResetTokenExpiresAt = null;

                var oldSessions = await context.UserSessions
                    .Where(s => s.UserId == user.Id && !s.IsRevoked)
                    .ToListAsync(cancellationToken);
                var revokeTime = DateTime.Now;
                foreach (var s in oldSessions)
                {
                    s.IsRevoked = true;
                    s.RevokedAt = revokeTime;
                    s.RevokedBy = user.Id;
                    sessionValidationService?.InvalidateSessionCache(s.SessionId);
                }

                var oldRefreshTokens = await context.RefreshTokens
                    .Where(rt => rt.UserId == user.Id && !rt.IsRevoked)
                    .ToListAsync(cancellationToken);
                foreach (var rt in oldRefreshTokens)
                {
                    rt.IsRevoked = true;
                }
            }

            if (string.IsNullOrEmpty(user.AvatarUrl) && !string.IsNullOrEmpty(verifiedAvatarUrl))
            {
                user.AvatarUrl = verifiedAvatarUrl;
            }
        }

        // Tạo Refresh Token
        var refreshTokenValue = Guid.NewGuid().ToString("N");
        var refreshToken = new HR.Domain.Entities.RefreshToken
        {
            UserId = user.Id,
            Token = refreshTokenValue,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            IsRevoked = false
        };
        context.RefreshTokens.Add(refreshToken);
        var session = context.StartSession(currentUserService, user.Id, refreshTokenValue, refreshToken.ExpiresAt);

        // Lấy danh sách Permissions
        var permissions = await context.GetEffectivePermissionCodesAsync(user, cancellationToken); // mọi vai trò đang kích hoạt
        var roleNames = await context.GetActiveRoleNamesAsync(user, cancellationToken);

        // Sinh JWT Access Token
        var accessToken = jwtService.GenerateToken(
            userId: user.Id,
            username: user.Email,
            siteId: user.SiteId,
            allowedSiteIds: await context.GetAllowedSiteIdsAsync(user, cancellationToken),
            minRoleLevel: await context.GetMinRoleLevelAsync(user, cancellationToken),
            roles: roleNames,
            permissions: permissions,
            staffId: null,
            sessionId: session.SessionId,
            accountType: user.AccountType.ToString(),
            permissionsVersion: session.PermissionsVersion
        );

        await context.SaveChangesAsync(cancellationToken);

        return new LoginResultDto
        {
            AccessToken = accessToken,
            RefreshToken = refreshTokenValue,
            User = new UserInfoDto
            {
                Id = user.Id,
                Email = user.Email,
                Role = user.Role.Name,
                FullName = user.FullName ?? user.Username,
                AvatarUrl = user.AvatarUrl,
                CompanyName = user.Employer?.Company?.Name,
                CompanyLogoUrl = user.Employer?.Company?.LogoUrl,
                CompanyId = user.Employer?.CompanyId,
                Permissions = permissions
            }
        };
    }
}
