using System.Security.Cryptography;
using FluentValidation;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HR.Application.Companies.Team;

// Đội tuyển dụng của doanh nghiệp: chủ công ty (OWNER) / trưởng nhân sự (HR_MANAGER) thêm, xóa tài khoản
// nhà tuyển dụng, giới hạn theo "MaxRecruiters" của gói dịch vụ.

public record RecruiterMemberDto(
    int EmployerId,
    int UserId,
    string FullName,
    string Email,
    string? Position,
    string RoleInCompany,
    bool IsActive,
    bool IsMe);

public record RecruiterTeamDto(int MaxRecruiters, bool CanManage, List<RecruiterMemberDto> Members);

public record GetMyRecruiterTeamQuery : IRequest<RecruiterTeamDto>;

public record AddRecruiterCommand(string FullName, string Email, string? Position) : IRequest<RecruiterMemberDto>;

public record RemoveRecruiterCommand(int EmployerId) : IRequest<bool>;

public class AddRecruiterValidator : AbstractValidator<AddRecruiterCommand>
{
    public AddRecruiterValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(255);
        RuleFor(x => x.Position).MaximumLength(100);
    }
}

internal static class RecruiterTeamAccess
{
    private static readonly RoleInCompany[] ManagerRoles = [RoleInCompany.OWNER, RoleInCompany.HR_MANAGER];

    public static async Task<Employer> GetCurrentEmployerAsync(IApplicationDbContext context, ICurrentUserService currentUser, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var employer = await context.Employers.FirstOrDefaultAsync(e => e.UserId == userId, ct);
        if (employer?.CompanyId == null)
            throw new ForbiddenException("COMPANY_REQUIRED", "Tài khoản chưa được liên kết với doanh nghiệp.");
        return employer;
    }

    public static bool CanManage(Employer employer) => ManagerRoles.Contains(employer.RoleInCompany);

    public static Task<int> CountActiveMembersAsync(IApplicationDbContext context, int companyId, CancellationToken ct) =>
        context.Employers.CountAsync(e => e.CompanyId == companyId && e.User.IsActive, ct);
}

public class GetMyRecruiterTeamQueryHandler(IApplicationDbContext context, ICurrentUserService currentUser)
    : IRequestHandler<GetMyRecruiterTeamQuery, RecruiterTeamDto>
{
    public async Task<RecruiterTeamDto> Handle(GetMyRecruiterTeamQuery request, CancellationToken cancellationToken)
    {
        var me = await RecruiterTeamAccess.GetCurrentEmployerAsync(context, currentUser, cancellationToken);
        var companyId = me.CompanyId!.Value;
        var plan = await context.GetEffectivePlanAsync(companyId, cancellationToken);

        var members = await context.Employers
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId)
            .OrderByDescending(e => e.RoleInCompany == RoleInCompany.OWNER)
            .ThenBy(e => e.Id)
            .Select(e => new RecruiterMemberDto(
                e.Id, e.UserId, e.User.FullName ?? e.User.Email, e.User.Email, e.Position,
                e.RoleInCompany.ToString(), e.User.IsActive, e.UserId == me.UserId))
            .ToListAsync(cancellationToken);

        return new RecruiterTeamDto(plan.MaxRecruiters, RecruiterTeamAccess.CanManage(me), members);
    }
}

public class AddRecruiterCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUser,
    IPasswordHasher passwordHasher,
    IEmailService emailService,
    IConfiguration configuration) : IRequestHandler<AddRecruiterCommand, RecruiterMemberDto>
{
    public async Task<RecruiterMemberDto> Handle(AddRecruiterCommand request, CancellationToken cancellationToken)
    {
        var me = await RecruiterTeamAccess.GetCurrentEmployerAsync(context, currentUser, cancellationToken);
        if (!RecruiterTeamAccess.CanManage(me))
            throw new ForbiddenException("TEAM_MANAGE_FORBIDDEN", "Chỉ chủ doanh nghiệp hoặc trưởng nhân sự mới được thêm thành viên tuyển dụng.");

        var companyId = me.CompanyId!.Value;
        var plan = await context.GetEffectivePlanAsync(companyId, cancellationToken);
        var activeMembers = await RecruiterTeamAccess.CountActiveMembersAsync(context, companyId, cancellationToken);
        if (activeMembers >= plan.MaxRecruiters)
        {
            throw new ForbiddenException("PLAN_RECRUITER_LIMIT_REACHED",
                $"Gói {plan.Plan} cho phép tối đa {plan.MaxRecruiters} tài khoản tuyển dụng (hiện có {activeMembers}). Vui lòng nâng cấp gói dịch vụ.");
        }

        var email = request.Email.Trim().ToLowerInvariant();
        if (await context.Users.AnyAsync(u => u.Email == email, cancellationToken))
            throw new ConflictException("AUTH_EMAIL_ALREADY_EXISTS", "Email đã được sử dụng trên hệ thống.");

        var role = await context.Roles.FirstOrDefaultAsync(r => r.Name == "Nhà tuyển dụng", cancellationToken)
            ?? throw new NotFoundException("ROLE_NOT_FOUND", "Không tìm thấy vai trò Nhà tuyển dụng.");
        var siteId = await context.Sites.Select(s => s.Id).FirstOrDefaultAsync(cancellationToken);

        // Mật khẩu ngẫu nhiên không ai biết; thành viên tự đặt mật khẩu qua link trong email (token 72 giờ)
        var setupToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var user = new User
        {
            Username = email,
            Email = email,
            FullName = request.FullName.Trim(),
            PasswordHash = passwordHasher.Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            RoleId = role.Id,
            SiteId = siteId,
            AccountType = AccountType.User,
            Status = UserStatus.ACTIVE,
            IsEmailVerified = true,
            PasswordResetToken = HR.Application.Common.Security.TokenHasher.Hash(setupToken),
            PasswordResetTokenExpiresAt = DateTime.UtcNow.AddHours(72)
        };
        context.Users.Add(user);

        var employer = new Employer
        {
            User = user,
            CompanyId = companyId,
            Position = request.Position?.Trim(),
            RoleInCompany = RoleInCompany.RECRUITER
        };
        context.Employers.Add(employer);
        context.UserRoles.Add(new UserRole { User = user, RoleId = role.Id });

        var rolePerms = await context.RolePermissions.Where(rp => rp.RoleId == role.Id).ToListAsync(cancellationToken);
        foreach (var rp in rolePerms)
        {
            context.UserPermissions.Add(new UserPermission { User = user, PermissionId = rp.PermissionId, DataScope = rp.DataScope, IsCustom = false });
        }

        await context.SaveChangesAsync(cancellationToken);

        var companyName = await context.Companies.Where(c => c.Id == companyId).Select(c => c.Name).FirstAsync(cancellationToken);
        var frontendBaseUrl = (configuration["Frontend:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        var setupUrl = $"{frontendBaseUrl}/auth/reset-password?token={setupToken}&email={Uri.EscapeDataString(email)}";
        var body = $@"
            <div style=""font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; padding: 24px; border: 1px solid #e2e8f0; border-radius: 8px;"">
                <h2 style=""color: #1e293b;"">Lời mời tham gia đội tuyển dụng {System.Net.WebUtility.HtmlEncode(companyName)}</h2>
                <p>Xin chào <strong>{System.Net.WebUtility.HtmlEncode(user.FullName)}</strong>,</p>
                <p>Bạn vừa được thêm làm thành viên tuyển dụng của <strong>{System.Net.WebUtility.HtmlEncode(companyName)}</strong> trên HR Portal.</p>
                <p>Nhấn nút bên dưới để đặt mật khẩu và kích hoạt tài khoản (liên kết có hiệu lực 72 giờ):</p>
                <div style=""text-align: center; margin: 28px 0;"">
                    <a href=""{setupUrl}"" style=""background-color: #2563eb; color: #fff; padding: 14px 28px; text-decoration: none; border-radius: 6px; font-weight: bold;"">Đặt mật khẩu</a>
                </div>
                <p style=""color: #94a3b8; font-size: 12px;"">Nếu bạn không mong đợi email này, vui lòng bỏ qua.</p>
            </div>";
        _ = emailService.SendEmailAsync(email, $"[HR Portal] Lời mời tham gia đội tuyển dụng {companyName}", body, CancellationToken.None); // chạy nền

        return new RecruiterMemberDto(employer.Id, user.Id, user.FullName ?? email, email, employer.Position,
            employer.RoleInCompany.ToString(), true, false);
    }
}

public class RemoveRecruiterCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUser,
    ISessionValidationService sessionValidation) : IRequestHandler<RemoveRecruiterCommand, bool>
{
    public async Task<bool> Handle(RemoveRecruiterCommand request, CancellationToken cancellationToken)
    {
        var me = await RecruiterTeamAccess.GetCurrentEmployerAsync(context, currentUser, cancellationToken);
        if (!RecruiterTeamAccess.CanManage(me))
            throw new ForbiddenException("TEAM_MANAGE_FORBIDDEN", "Chỉ chủ doanh nghiệp hoặc trưởng nhân sự mới được xóa thành viên tuyển dụng.");

        var target = await context.Employers.Include(e => e.User)
            .FirstOrDefaultAsync(e => e.Id == request.EmployerId && e.CompanyId == me.CompanyId, cancellationToken)
            ?? throw new NotFoundException("EMPLOYER_NOT_FOUND", "Không tìm thấy thành viên trong doanh nghiệp.");

        if (target.Id == me.Id || target.RoleInCompany == RoleInCompany.OWNER)
            throw new BadRequestException("TEAM_CANNOT_REMOVE", "Không thể xóa chính mình hoặc chủ doanh nghiệp.");

        // Vô hiệu hóa tài khoản (giữ lịch sử tin đăng, phỏng vấn, offer do người này tạo) và đăng xuất mọi thiết bị
        target.User.IsActive = false;
        target.DeletedAt = DateTime.Now;
        target.DeletedBy = currentUser.UserId;
        await context.RevokeAllSessionsAsync(sessionValidation, target.UserId, currentUser.UserId, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
