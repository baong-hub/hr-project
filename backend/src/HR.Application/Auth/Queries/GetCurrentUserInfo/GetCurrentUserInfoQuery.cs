using HR.Application.Auth.Dtos;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Auth.Queries.GetCurrentUserInfo;

/// <summary>GET /auth/me — thông tin user đang đăng nhập (cùng cấu trúc "user" trả về khi đăng nhập).</summary>
public record GetCurrentUserInfoQuery : IRequest<UserInfoDto>;

public class GetCurrentUserInfoQueryHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    : IRequestHandler<GetCurrentUserInfoQuery, UserInfoDto>
{
    public async Task<UserInfoDto> Handle(GetCurrentUserInfoQuery request, CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        var user = await context.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .Include(u => u.Candidate)
            .Include(u => u.Employer)
                .ThenInclude(e => e!.Company)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new UnauthorizedException("AUTH_USER_NOT_FOUND", "Không tìm thấy tài khoản đăng nhập.");

        var permissions = await context.RolePermissions
            .Where(rp => rp.RoleId == user.RoleId)
            .Select(rp => rp.Permission.Code)
            .ToListAsync(cancellationToken);

        return new UserInfoDto
        {
            Id = user.Id,
            Email = user.Email,
            Role = user.Role.Name,
            FullName = !string.IsNullOrWhiteSpace(user.FullName)
                ? user.FullName
                : user.Candidate?.FullName ?? user.Employer?.Company?.Name ?? user.Email.Split('@')[0],
            AvatarUrl = user.AvatarUrl ?? user.Candidate?.AvatarUrl ?? user.Employer?.Company?.LogoUrl,
            CompanyName = user.Employer?.Company?.Name,
            CompanyLogoUrl = user.Employer?.Company?.LogoUrl ?? user.Employer?.Company?.Logo,
            CompanyId = user.Employer?.CompanyId,
            Permissions = permissions
        };
    }
}
