using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using HR.Application.Common.Helpers;

namespace HR.Application.Users;

public class CreateUserCommandHandler(IApplicationDbContext context, IPasswordHasher passwordHasher, ICurrentUserService currentUserService)
    : IRequestHandler<CreateUserCommand, int>
{
    public async Task<int> Handle(CreateUserCommand request, CancellationToken cancellationToken)
    {
        if (await context.Users.AnyAsync(u => u.Username == request.Username, cancellationToken))
            throw new ConflictException("USER_EXISTS", "Tên đăng nhập đã tồn tại.");

        if (!string.IsNullOrEmpty(request.Email) && await context.Users.AnyAsync(u => u.Email == request.Email, cancellationToken))
            throw new ConflictException("EMAIL_EXISTS", "Email đã tồn tại.");

        // Chống leo thang đặc quyền (giống UpdateUser): chỉ Super Admin được tạo tài khoản loại Admin
        // (AccountType.Admin bỏ qua mọi kiểm tra quyền) hoặc gán vai trò cấp cao hơn cấp của chính mình
        if (!currentUserService.IsSuperAdmin && request.AccountType == HR.Domain.Enums.AccountType.Admin)
            throw new ForbiddenException("ACCOUNT_TYPE_FORBIDDEN", "Bạn không có quyền tạo tài khoản quản trị.");

        var requestedRoleIds = request.RoleIds?.Distinct().ToList() ?? [];
        List<Role> roles;
        if (requestedRoleIds.Count > 0)
        {
            roles = await context.Roles.Where(r => requestedRoleIds.Contains(r.Id)).ToListAsync(cancellationToken);
            var missing = requestedRoleIds.Except(roles.Select(r => r.Id)).ToList();
            if (missing.Count > 0)
                throw new NotFoundException("ROLE_NOT_FOUND", $"Không tìm thấy vai trò: {string.Join(", ", missing)}");

            var higherRoles = roles.Where(r => r.Level < currentUserService.MinRoleLevel).Select(r => r.Name).ToList();
            if (!currentUserService.IsSuperAdmin && higherRoles.Count > 0)
                throw new ForbiddenException("ROLE_LEVEL_INVALID", $"Bạn không có quyền gán các vai trò có cấp cao hơn cấp của bạn: {string.Join(", ", higherRoles)}");
        }
        else
        {
            // Least Privilege: không chọn vai trò thì nhận vai trò đang kích hoạt có ÍT quyền nhất (cấp lớn nhất)
            var defaultRole = await context.Roles
                .Where(r => r.IsActive)
                .OrderByDescending(r => r.Level).ThenBy(r => r.Id)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new ConflictException("ROLE_NOT_CONFIGURED", "Hệ thống chưa cấu hình vai trò mặc định.");
            roles = [defaultRole];
            requestedRoleIds = [defaultRole.Id];
        }

        var user = new User
        {
            Username = request.Username,
            PasswordHash = passwordHasher.Hash(request.Password),
            FullName = request.FullName,
            Email = request.Email ?? string.Empty,
            Phone = request.Phone,
            Address = request.Address,
            AccountType = request.AccountType,
            SiteId = request.SiteId,
            // Vai trò chính = vai trò cấp cao nhất trong danh sách (users.role_id có FK, không được để 0)
            RoleId = roles.OrderBy(r => r.Level).ThenBy(r => r.Id).First().Id,
            IsActive = true
        };

        context.Users.Add(user);
        
        // Thêm các site mà user có quyền truy cập
        if (request.AccessibleSiteIds?.Any() == true)
        {
            foreach (var siteId in request.AccessibleSiteIds)
            {
                context.UserSites.Add(new UserSite { User = user, SiteId = siteId });
            }
        }
        else
        {
            // Mặc định cho phép truy cập site chính
            context.UserSites.Add(new UserSite { User = user, SiteId = request.SiteId });
        }

        // Gán vai trò + quyền kế thừa từ các vai trò đang kích hoạt
        foreach (var roleId in requestedRoleIds)
        {
            context.UserRoles.Add(new UserRole { User = user, RoleId = roleId });
        }

        var activeRoleIds = roles.Where(r => r.IsActive).Select(r => r.Id).ToList();
        var rolePermissions = await context.RolePermissions
            .Where(rp => activeRoleIds.Contains(rp.RoleId))
            .ToListAsync(cancellationToken);

        var permissionsToAssign = rolePermissions
            .GroupBy(rp => rp.PermissionId)
            .Select(g => new UserPermission
            {
                User = user,
                PermissionId = g.Key,
                DataScope = g.Min(rp => rp.DataScope)
            });

        foreach (var up in permissionsToAssign)
        {
            context.UserPermissions.Add(up);
        }

        await context.SaveChangesAsync(cancellationToken);

        // Chỉ lưu bcrypt hash: không lưu bản mã hóa 2 chiều của mật khẩu (không ai, kể cả admin, xem lại được)
        return user.Id;
    }
}

public class UpdateUserCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService, ISessionValidationService sessionValidationService,
    IRealtimeUserNotifier realtimeNotifier)
    : IRequestHandler<UpdateUserCommand>
{
    public async Task Handle(UpdateUserCommand request, CancellationToken cancellationToken)
    {
        var user = await context.Users.FirstOrDefaultAsync(u => u.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("USER_NOT_FOUND", "Không tìm thấy tài khoản.");

        // Chống leo thang đặc quyền: giống AssignUserRolesCommandHandler, chỉ Super Admin được đổi loại tài khoản
        // hoặc gán vai trò có cấp cao hơn cấp của chính mình
        if (!currentUserService.IsSuperAdmin)
        {
            if (request.AccountType != user.AccountType)
                throw new ForbiddenException("ACCOUNT_TYPE_FORBIDDEN", "Bạn không có quyền thay đổi loại tài khoản.");

            // Hierarchical RBAC: không được sửa tài khoản của người có cấp cao hơn mình
            await HR.Application.UserRoles.RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, user, cancellationToken);

            if (request.RoleIds?.Any() == true)
            {
                var higherRoles = await context.Roles
                    .Where(r => request.RoleIds.Contains(r.Id) && r.Level < currentUserService.MinRoleLevel)
                    .Select(r => r.Name)
                    .ToListAsync(cancellationToken);
                if (higherRoles.Count > 0)
                    throw new ForbiddenException("ROLE_LEVEL_INVALID", $"Bạn không có quyền gán các vai trò có cấp cao hơn cấp của bạn: {string.Join(", ", higherRoles)}");
            }
        }

        if (!string.IsNullOrEmpty(request.Email) && await context.Users.AnyAsync(u => u.Email == request.Email && u.Id != request.Id, cancellationToken))
            throw new ConflictException("EMAIL_EXISTS", "Email đã tồn tại.");

        user.FullName = request.FullName;
        user.Email = request.Email ?? user.Email;
        user.Phone = request.Phone;
        user.Address = request.Address;
        user.AccountType = request.AccountType;
        user.SiteId = request.SiteId;
        user.IsActive = request.IsActive;
        if (!request.IsActive)
            await context.RevokeAllSessionsAsync(sessionValidationService, user.Id, currentUserService.UserId, cancellationToken);

        // Cập nhật danh sách site có quyền truy cập: Xóa cũ, thêm mới
        var existingSites = await context.UserSites.Where(us => us.UserId == user.Id).ToListAsync(cancellationToken);
        context.UserSites.RemoveRange(existingSites);

        if (request.AccessibleSiteIds?.Any() == true)
        {
            foreach (var siteId in request.AccessibleSiteIds)
            {
                context.UserSites.Add(new UserSite { UserId = user.Id, SiteId = siteId });
            }
        }
        else
        {
            // Mặc định cho phép truy cập site chính
            context.UserSites.Add(new UserSite { UserId = user.Id, SiteId = request.SiteId });
        }

        // Cập nhật vai trò: chỉ khi request có gửi danh sách vai trò (user luôn phải còn ít nhất 1 vai trò)
        var newRoleIds = request.RoleIds?.Distinct().ToList() ?? [];
        var existingRoles = await context.UserRoles.Where(ur => ur.UserId == user.Id).ToListAsync(cancellationToken);
        var oldRoleIds = existingRoles.Select(ur => ur.RoleId).ToHashSet();
        var rolesChanged = newRoleIds.Count > 0 && !oldRoleIds.SetEquals(newRoleIds);

        if (rolesChanged)
        {
            var newRoles = await context.Roles.Where(r => newRoleIds.Contains(r.Id)).ToListAsync(cancellationToken);
            var missing = newRoleIds.Except(newRoles.Select(r => r.Id)).ToList();
            if (missing.Count > 0)
                throw new NotFoundException("ROLE_NOT_FOUND", $"Không tìm thấy vai trò: {string.Join(", ", missing)}");

            context.UserRoles.RemoveRange(existingRoles.Where(ur => !newRoleIds.Contains(ur.RoleId)));
            foreach (var roleId in newRoleIds.Where(id => !oldRoleIds.Contains(id)))
            {
                context.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = roleId });
            }

            // Vai trò chính phải nằm trong danh sách mới, nếu không quyền của vai trò cũ vẫn được cấp khi đăng nhập
            if (!newRoleIds.Contains(user.RoleId))
                user.RoleId = newRoles.OrderBy(r => r.Level).ThenBy(r => r.Id).First().Id;

            // Audit log thay đổi vai trò
            var target = $"User #{user.Id} ({user.Email})";
            foreach (var roleId in newRoleIds.Where(id => !oldRoleIds.Contains(id)))
                context.RoleChangeLogs.Add(new RoleChangeLog { RoleId = roleId, UserId = currentUserService.UserId, Username = currentUserService.Username ?? "system", Action = HR.Domain.Enums.RoleChangeAction.USER_ASSIGNED, NewValue = target });
            foreach (var roleId in oldRoleIds.Where(id => !newRoleIds.Contains(id)))
                context.RoleChangeLogs.Add(new RoleChangeLog { RoleId = roleId, UserId = currentUserService.UserId, Username = currentUserService.Username ?? "system", Action = HR.Domain.Enums.RoleChangeAction.USER_REVOKED, OldValue = target });
        }

        await context.SaveChangesAsync(cancellationToken);

        if (rolesChanged)
        {
            // Đồng bộ user_permissions (giữ quyền gán riêng), tăng phiên bản quyền: token cũ phải refresh để nhận quyền mới
            await HR.Application.UserRoles.RbacChangeHelper.ApplyPermissionChangeAsync(
                context, sessionValidationService, realtimeNotifier, [user.Id], cancellationToken);
        }
    }
}

public class DeleteUserCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService, ISessionValidationService sessionValidationService)
    : IRequestHandler<DeleteUserCommand>
{
    public async Task Handle(DeleteUserCommand request, CancellationToken cancellationToken)
    {
        var user = await context.Users.FirstOrDefaultAsync(u => u.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("USER_NOT_FOUND", "Không tìm thấy tài khoản.");

        // [BUG-USER-06] Không cho tự vô hiệu hoá tài khoản đang đăng nhập
        if (user.Id == currentUserService.UserId)
            throw new BadRequestException("CANNOT_DELETE_SELF", "Không thể vô hiệu hoá chính tài khoản đang đăng nhập.");

        await HR.Application.UserRoles.RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, user, cancellationToken);

        user.IsActive = false;
        await context.RevokeAllSessionsAsync(sessionValidationService, user.Id, currentUserService.UserId, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }
}

public class ResetPasswordCommandHandler(IApplicationDbContext context, IPasswordHasher passwordHasher, ICurrentUserService currentUserService, ISessionValidationService sessionValidationService)
    : IRequestHandler<ResetPasswordCommand>
{
    public async Task Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        var user = await context.Users.FirstOrDefaultAsync(u => u.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("USER_NOT_FOUND", "Không tìm thấy tài khoản.");

        if (user.Id != currentUserService.UserId)
        {
            await HR.Application.UserRoles.RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, user, cancellationToken);
        }

        user.PasswordHash = passwordHasher.Hash(request.NewPassword);
        await context.RevokeAllSessionsAsync(sessionValidationService, user.Id, currentUserService.UserId, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);
    }
}

public class UploadUserAvatarCommandHandler(IApplicationDbContext context, IWebHostEnvironmentAccessor envAccessor, ICurrentUserService currentUserService)
    : IRequestHandler<UploadUserAvatarCommand, string>
{
    public async Task<string> Handle(UploadUserAvatarCommand request, CancellationToken cancellationToken)
    {
        var user = await context.Users.FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken)
            ?? throw new NotFoundException("USER_NOT_FOUND", "Không tìm thấy tài khoản.");

        if (user.Id != currentUserService.UserId)
        {
            await HR.Application.UserRoles.RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, user, cancellationToken);
        }

        var folder = Path.Combine(envAccessor.WebRootPath, "uploads", "avatars", request.UserId.ToString());
        Directory.CreateDirectory(folder);

        // Resize avatar 300x300 (crop giữa) và luôn lưu PNG: không dùng đuôi file do client gửi
        var png = AvatarImageProcessor.CropAndResizeToPng(request.FileStream, 300)
            ?? throw new BadRequestException("INVALID_IMAGE", "File tải lên không phải ảnh hợp lệ.");

        var fileName = $"avatar_{DateTime.Now:yyyyMMddHHmmss}.png";
        var filePath = Path.Combine(folder, fileName);
        await File.WriteAllBytesAsync(filePath, png, cancellationToken);

        var relativeUrl = $"/uploads/avatars/{request.UserId}/{fileName}";
        var oldAvatarUrl = user.AvatarUrl;
        user.AvatarUrl = relativeUrl;
        await context.SaveChangesAsync(cancellationToken);

        // [BUG-USER-07] Xoá ảnh cũ do hệ thống lưu (chỉ trong thư mục avatar của chính user; URL ngoài như ảnh Google thì bỏ qua)
        var ownPrefix = $"/uploads/avatars/{request.UserId}/";
        if (!string.IsNullOrWhiteSpace(oldAvatarUrl) && oldAvatarUrl != relativeUrl
            && oldAvatarUrl.StartsWith(ownPrefix, StringComparison.OrdinalIgnoreCase)
            && !oldAvatarUrl.Contains(".."))
        {
            var oldPath = Path.Combine(envAccessor.WebRootPath, oldAvatarUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            try
            {
                if (File.Exists(oldPath)) File.Delete(oldPath);
            }
            catch (IOException) { /* không chặn việc đổi ảnh nếu xoá file cũ lỗi */ }
            catch (UnauthorizedAccessException) { }
        }

        return relativeUrl;
    }
}

public class AssignUserDirectPermissionsCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    : IRequestHandler<AssignUserDirectPermissionsCommand>
{
    public async Task Handle(AssignUserDirectPermissionsCommand request, CancellationToken cancellationToken)
    {
        // Cấp quyền trực tiếp vượt qua mọi vai trò -> chỉ Super Admin (tránh tự cấp system:config cho mình)
        if (!currentUserService.IsSuperAdmin)
            throw new ForbiddenException("PERMISSION_ASSIGN_FORBIDDEN", "Chỉ Super Admin được cấp quyền trực tiếp cho tài khoản.");

        var user = await context.Users.FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken)
            ?? throw new NotFoundException("USER_NOT_FOUND", "Không tìm thấy tài khoản.");

        // [BUG-USER-08] Mọi PermissionId phải tồn tại (tránh lỗi FK → 500)
        var requestedIds = request.Permissions.Select(p => p.PermissionId).Distinct().ToList();
        var existingPermissionCount = await context.Permissions.CountAsync(p => requestedIds.Contains(p.Id), cancellationToken);
        if (existingPermissionCount != requestedIds.Count)
            throw new NotFoundException("PERMISSION_NOT_FOUND", "Có quyền không tồn tại trong danh sách gán.");

        var existing = await context.UserPermissions
            .Where(x => x.UserId == request.UserId)
            .ToListAsync(cancellationToken);

        context.UserPermissions.RemoveRange(existing);

        foreach (var p in request.Permissions)
        {
            context.UserPermissions.Add(new UserPermission
            {
                UserId = request.UserId,
                PermissionId = p.PermissionId,
                DataScope = p.DataScope,
                IsCustom = true
            });
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}


