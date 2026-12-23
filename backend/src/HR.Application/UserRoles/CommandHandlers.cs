using HR.Application.Common.Exceptions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.UserRoles;

public class CreateRoleCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    : IRequestHandler<CreateRoleCommand, int>
{
    public async Task<int> Handle(CreateRoleCommand request, CancellationToken cancellationToken)
    {
        if (await context.Roles.AnyAsync(r => r.Name == request.Name, cancellationToken))
            throw new ConflictException("ROLE_NAME_DUPLICATE", "Tên vai trò đã tồn tại.");

        // Validation: Cấp của role mới phải >= cấp của người tạo
        if (request.Level < currentUserService.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", $"Bạn không thể tạo vai trò có cấp ({request.Level}) cao hơn cấp của bạn ({currentUserService.MinRoleLevel}).");

        // [BUG-RBAC-09] roles.role_level_id bắt buộc (FK role_levels): chọn nhóm cấp gần nhất không vượt cấp yêu cầu
        var roleLevelId = await context.RoleLevels
            .Where(l => l.Level <= request.Level)
            .OrderByDescending(l => l.Level)
            .Select(l => (int?)l.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? await context.RoleLevels.OrderBy(l => l.Level).Select(l => (int?)l.Id).FirstOrDefaultAsync(cancellationToken)
            ?? throw new BadRequestException("ROLE_LEVEL_NOT_FOUND", "Chưa cấu hình nhóm cấp vai trò.");

        var role = new Role
        {
            Name = request.Name,
            Level = request.Level,
            RoleLevelId = roleLevelId,
            Description = request.Description,
            IsActive = true
        };

        context.Roles.Add(role);
        await context.SaveChangesAsync(cancellationToken);

        context.RoleChangeLogs.Add(new RoleChangeLog
        {
            RoleId = role.Id,
            UserId = currentUserService.UserId,
            Username = currentUserService.Username ?? "system",
            Action = RoleChangeAction.ROLE_CREATED,
            NewValue = role.Name
        });
        await context.SaveChangesAsync(cancellationToken);

        return role.Id;
    }
}


public class UpdateRoleCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService,
    ISessionValidationService sessionValidationService,
    IRealtimeUserNotifier realtimeNotifier)
    : IRequestHandler<UpdateRoleCommand>
{
    public async Task Handle(UpdateRoleCommand request, CancellationToken cancellationToken)
    {
        var role = await context.Roles.FirstOrDefaultAsync(r => r.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("ROLE_NOT_FOUND", "Không tìm thấy vai trò.");

        if (role.Name == "Super Admin")
            throw new ForbiddenException("ROLE_SYSTEM_PROTECTED", "Không thể sửa vai trò hệ thống.");

        // Validation: Không thể sửa role có cấp cao hơn cấp của mình
        if (role.Level < currentUserService.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", "Bạn không có quyền sửa vai trò có cấp cao hơn cấp của bạn.");

        // Validation: Cấp mới của role phải >= cấp của mình
        if (request.Level < currentUserService.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", $"Bạn không thể đặt cấp vai trò ({request.Level}) cao hơn cấp của bạn ({currentUserService.MinRoleLevel}).");

        if (await context.Roles.AnyAsync(r => r.Name == request.Name && r.Id != request.Id, cancellationToken))
            throw new ConflictException("ROLE_NAME_DUPLICATE", "Tên vai trò đã tồn tại.");

        var oldName = role.Name;
        var oldActive = role.IsActive;
        var oldLevel = role.Level;

        role.Name = request.Name;
        role.Level = request.Level;
        role.Description = request.Description;
        role.IsActive = request.IsActive;

        await context.SaveChangesAsync(cancellationToken);

        if (oldName != role.Name)
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, role.Id, RoleChangeAction.ROLE_UPDATED, oldName, role.Name));

        if (oldActive != role.IsActive)
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, role.Id, role.IsActive ? RoleChangeAction.ROLE_ACTIVATED : RoleChangeAction.ROLE_DEACTIVATED));

        if (oldLevel != role.Level)
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, role.Id, RoleChangeAction.ROLE_UPDATED, $"Level {oldLevel}", $"Level {role.Level}"));

        // Bật/tắt vai trò hoặc đổi cấp làm thay đổi quyền hiệu lực của mọi thành viên: đồng bộ lại và thu hồi token cũ
        if (oldActive != role.IsActive || oldLevel != role.Level)
        {
            var memberIds = await RbacChangeHelper.GetRoleMemberIdsAsync(context, role.Id, cancellationToken);
            await RbacChangeHelper.ApplyPermissionChangeAsync(context, sessionValidationService, realtimeNotifier, memberIds, cancellationToken);
            return;
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}

public class DeleteRoleCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    : IRequestHandler<DeleteRoleCommand>
{
    public async Task Handle(DeleteRoleCommand request, CancellationToken cancellationToken)
    {
        var role = await context.Roles
            .Include(r => r.UserRoles)
            .FirstOrDefaultAsync(r => r.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException("ROLE_NOT_FOUND", "Không tìm thấy vai trò.");

        if (role.Name == "Super Admin")
            throw new ForbiddenException("ROLE_SYSTEM_PROTECTED");

        // Chỉ chỉnh quyền của vai trò cấp THẤP hơn mình (không tự nâng quyền cho vai trò của chính mình)
        if (!currentUserService.IsSuperAdmin && role.Level <= currentUserService.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", "Bạn chỉ được phân quyền cho vai trò có cấp thấp hơn cấp của bạn.");

        // [BUG-RBAC-05] Đếm cả người nhận vai trò làm vai trò chính (users.role_id), không chỉ user_roles
        var memberIds = role.UserRoles.Select(ur => ur.UserId).ToHashSet();
        var primaryIds = await context.Users
            .Where(u => u.RoleId == role.Id && u.DeletedAt == null)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
        memberIds.UnionWith(primaryIds);
        if (memberIds.Count > 0)
            throw new ConflictException("ROLE_HAS_USERS", $"Vai trò đang có {memberIds.Count} nhân viên. Không thể xóa.");

        role.IsActive = false; // Soft delete
        
        context.RoleChangeLogs.Add(new RoleChangeLog
        {
            RoleId = role.Id,
            UserId = currentUserService.UserId,
            Username = currentUserService.Username ?? "system",
            Action = RoleChangeAction.ROLE_DELETED
        });

        await context.SaveChangesAsync(cancellationToken);
    }
}

public class AssignRolePermissionsCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService,
    ISessionValidationService sessionValidationService,
    IRealtimeUserNotifier realtimeNotifier)
    : IRequestHandler<AssignRolePermissionsCommand>
{
    public async Task Handle(AssignRolePermissionsCommand request, CancellationToken cancellationToken)
    {
        var role = await context.Roles.FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken)
            ?? throw new NotFoundException("ROLE_NOT_FOUND", "Không tìm thấy vai trò.");

        if (role.Name == "Super Admin")
            throw new ForbiddenException("ROLE_SYSTEM_PROTECTED");

        // Hierarchical RBAC: chỉ phân quyền cho vai trò cấp THẤP hơn mình (không tự nâng quyền cho vai trò của chính mình / cấp trên)
        if (!currentUserService.IsSuperAdmin && role.Level <= currentUserService.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", "Bạn chỉ được phân quyền cho vai trò có cấp thấp hơn cấp của bạn.");

        var requestedPermissionIds = request.Permissions.Select(p => p.PermissionId).Distinct().ToList();
        var knownPermissionIds = await context.Permissions
            .Where(p => requestedPermissionIds.Contains(p.Id))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        var unknown = requestedPermissionIds.Except(knownPermissionIds).ToList();
        if (unknown.Count > 0)
            throw new NotFoundException("PERMISSION_NOT_FOUND", $"Không tìm thấy quyền: {string.Join(", ", unknown)}");

        // Transactional replace
        var existing = await context.RolePermissions
            .Where(x => x.RoleId == request.RoleId)
            .ToListAsync(cancellationToken);

        var oldKeys = existing.Select(x => (x.PermissionId, x.DataScope)).ToHashSet();
        var newKeys = request.Permissions.Select(p => (p.PermissionId, p.DataScope)).ToHashSet();

        context.RolePermissions.RemoveRange(existing);
        foreach (var (permissionId, dataScope) in newKeys)
        {
            context.RolePermissions.Add(new RolePermission
            {
                RoleId = request.RoleId,
                PermissionId = permissionId,
                DataScope = dataScope
            });
        }

        // Audit log: ghi rõ quyền nào được thêm / thu hồi
        var added = newKeys.Except(oldKeys).ToList();
        var revoked = oldKeys.Except(newKeys).ToList();
        if (added.Count > 0)
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, role.Id, RoleChangeAction.PERMISSION_ASSIGNED,
                newValue: string.Join(",", added.Select(k => $"{k.PermissionId}#{k.DataScope}")),
                reason: $"Updated {newKeys.Count} permissions"));
        if (revoked.Count > 0)
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, role.Id, RoleChangeAction.PERMISSION_REVOKED,
                oldValue: string.Join(",", revoked.Select(k => $"{k.PermissionId}#{k.DataScope}"))));

        if (added.Count == 0 && revoked.Count == 0)
        {
            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        // Lưu RolePermissions trước để bước đồng bộ user_permissions đọc đúng dữ liệu mới
        await context.SaveChangesAsync(cancellationToken);

        var memberIds = await RbacChangeHelper.GetRoleMemberIdsAsync(context, role.Id, cancellationToken);
        await RbacChangeHelper.ApplyPermissionChangeAsync(context, sessionValidationService, realtimeNotifier, memberIds, cancellationToken);
    }
}

public class CloneRoleCommandHandler(IApplicationDbContext context, ICurrentUserService currentUserService)
    : IRequestHandler<CloneRoleCommand, int>
{
    public async Task<int> Handle(CloneRoleCommand request, CancellationToken cancellationToken)
    {
        var source = await context.Roles
            .AsNoTracking()
            .Include(r => r.RolePermissions)
            .FirstOrDefaultAsync(r => r.Id == request.SourceRoleId, cancellationToken)
            ?? throw new NotFoundException("SOURCE_ROLE_NOT_FOUND", "Không tìm thấy vai trò nguồn.");

        // Validation: Cấp của role mới phải >= cấp của người tạo
        if (source.Level < currentUserService.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", "Bạn không thể sao chép vai trò có cấp cao hơn cấp của bạn.");

        // [BUG-RBAC-03] Kiểm tra trùng tên trước khi ghi (unique index uq_roles_name)
        var newName = request.NewName?.Trim() ?? string.Empty;
        if (await context.Roles.AnyAsync(r => r.Name == newName, cancellationToken))
            throw new ConflictException("ROLE_NAME_DUPLICATE", "Tên vai trò đã tồn tại.");

        var newRole = new Role
        {
            Name = newName,
            Level = source.Level,
            RoleLevelId = source.RoleLevelId, // [BUG-RBAC-09]
            Description = $"Clone from {source.Name}. {source.Description}",
            IsActive = true
        };

        context.Roles.Add(newRole);
        await context.SaveChangesAsync(cancellationToken);

        foreach (var p in source.RolePermissions)
        {
            context.RolePermissions.Add(new RolePermission
            {
                RoleId = newRole.Id,
                PermissionId = p.PermissionId,
                DataScope = p.DataScope
            });
        }

        context.RoleChangeLogs.Add(new RoleChangeLog
        {
            RoleId = newRole.Id,
            UserId = currentUserService.UserId,
            Username = currentUserService.Username ?? "system",
            Action = RoleChangeAction.ROLE_CLONED,
            OldValue = source.Name,
            NewValue = newRole.Name
        });

        await context.SaveChangesAsync(cancellationToken);
        return newRole.Id;
    }
}

public class AssignUserRolesCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService,
    ISessionValidationService sessionValidationService,
    IRealtimeUserNotifier realtimeNotifier)
    : IRequestHandler<AssignUserRolesCommand>
{
    public async Task Handle(AssignUserRolesCommand request, CancellationToken cancellationToken)
    {
        var user = await context.Users.FirstOrDefaultAsync(u => u.Id == request.UserId, cancellationToken)
            ?? throw new NotFoundException("USER_NOT_FOUND", "Không tìm thấy nhân viên.");

        var scope = currentUserService.GetDataScope("user-role:assign");
        if (scope == DataScope.SITE && user.SiteId != currentUserService.SiteId)
        {
            throw new ForbiddenException("Bạn không có quyền gán vai trò cho nhân viên thuộc site khác.");
        }

        var roleIds = request.RoleIds.Distinct().ToList();
        if (roleIds.Count == 0)
            throw new ValidationException(new Dictionary<string, string[]> { { "RoleIds", new[] { "Nhân viên phải có ít nhất 1 vai trò." } } });

        var requestedRoles = await context.Roles
            .Where(r => roleIds.Contains(r.Id))
            .ToListAsync(cancellationToken);

        var missing = roleIds.Except(requestedRoles.Select(r => r.Id)).ToList();
        if (missing.Count > 0)
            throw new NotFoundException("ROLE_NOT_FOUND", $"Không tìm thấy vai trò: {string.Join(", ", missing)}");

        // Validation: Không được gán role có cấp cao hơn cấp của người thực hiện
        var invalidRoles = requestedRoles.Where(r => r.Level < currentUserService.MinRoleLevel).ToList();
        if (invalidRoles.Any())
        {
            var roleNames = string.Join(", ", invalidRoles.Select(r => r.Name));
            throw new ForbiddenException("ROLE_LEVEL_INVALID", $"Bạn không có quyền gán các vai trò có cấp cao hơn cấp của bạn: {roleNames}");
        }

        // Hierarchical RBAC: không được đổi vai trò của người có cấp cao hơn mình (vd. hạ quyền Super Admin)
        await RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, user, cancellationToken);

        var existing = await context.UserRoles.Where(x => x.UserId == request.UserId).ToListAsync(cancellationToken);
        var oldRoleIds = existing.Select(x => x.RoleId).ToHashSet();

        context.UserRoles.RemoveRange(existing.Where(x => !roleIds.Contains(x.RoleId)));
        foreach (var roleId in roleIds.Where(id => !oldRoleIds.Contains(id)))
        {
            context.UserRoles.Add(new UserRole { UserId = request.UserId, RoleId = roleId });
        }

        // Vai trò chính (users.role_id) phải nằm trong danh sách mới, nếu không quyền của vai trò cũ vẫn còn trong token
        if (!roleIds.Contains(user.RoleId))
        {
            user.RoleId = requestedRoles.OrderBy(r => r.Level).ThenBy(r => r.Id).First().Id;
        }

        // Audit log: ai gán / thu hồi vai trò gì, cho ai, khi nào
        var target = $"User #{user.Id} ({user.Email})";
        foreach (var roleId in roleIds.Where(id => !oldRoleIds.Contains(id)))
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, roleId, RoleChangeAction.USER_ASSIGNED, newValue: target));
        foreach (var roleId in oldRoleIds.Where(id => !roleIds.Contains(id)))
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, roleId, RoleChangeAction.USER_REVOKED, oldValue: target));

        await context.SaveChangesAsync(cancellationToken);

        if (oldRoleIds.SetEquals(roleIds)) return;

        await RbacChangeHelper.ApplyPermissionChangeAsync(context, sessionValidationService, realtimeNotifier, [user.Id], cancellationToken);
    }
}

public class AssignUsersToRoleCommandHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService,
    ISessionValidationService sessionValidationService,
    IRealtimeUserNotifier realtimeNotifier)
    : IRequestHandler<AssignUsersToRoleCommand>
{
    public async Task Handle(AssignUsersToRoleCommand request, CancellationToken cancellationToken)
    {
        var role = await context.Roles.FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken)
            ?? throw new NotFoundException("ROLE_NOT_FOUND", "Không tìm thấy vai trò.");

        // Không được gán người dùng (kể cả chính mình) vào vai trò cấp cao hơn cấp của mình (vd. Super Admin)
        if (!currentUserService.IsSuperAdmin && role.Level < currentUserService.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", "Bạn không có quyền gán người dùng vào vai trò có cấp cao hơn cấp của bạn.");

        var scope = currentUserService.GetDataScope("user-role:assign");
        var siteId = currentUserService.SiteId;

        var existing = await context.UserRoles
            .Include(ur => ur.User)
            .Where(x => x.RoleId == request.RoleId)
            .ToListAsync(cancellationToken);

        // Phạm vi SITE: chỉ quản lý thành viên thuộc chi nhánh của mình
        var managedExisting = scope == DataScope.SITE
            ? existing.Where(ur => ur.User.SiteId == siteId).ToList()
            : existing;

        var requestedIds = request.UserIds.Distinct().ToList();
        var requestedUsers = await context.Users
            .Where(u => requestedIds.Contains(u.Id))
            .ToListAsync(cancellationToken);
        if (scope == DataScope.SITE)
            requestedUsers = requestedUsers.Where(u => u.SiteId == siteId).ToList();

        var requestedUserIds = requestedUsers.Select(u => u.Id).ToHashSet();
        var removed = managedExisting.Where(ur => !requestedUserIds.Contains(ur.UserId)).ToList();
        var currentMemberIds = existing.Select(ur => ur.UserId).ToHashSet();
        var addedUsers = requestedUsers.Where(u => !currentMemberIds.Contains(u.Id)).ToList();

        // Hierarchical RBAC: không đổi vai trò của người có cấp cao hơn mình
        foreach (var u in addedUsers)
            await RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, u, cancellationToken);
        foreach (var ur in removed)
            await RbacChangeHelper.EnsureCanManageUserAsync(context, currentUserService, ur.User, cancellationToken);

        // Người bị gỡ khỏi vai trò phải còn ít nhất 1 vai trò; nếu đây là vai trò chính thì chuyển sang vai trò còn lại cao nhất
        foreach (var ur in removed)
        {
            var remaining = await context.UserRoles
                .Where(x => x.UserId == ur.UserId && x.RoleId != role.Id)
                .Select(x => new { x.RoleId, x.Role.Level })
                .OrderBy(x => x.Level).ThenBy(x => x.RoleId)
                .ToListAsync(cancellationToken);
            if (remaining.Count == 0)
                throw new ConflictException("USER_LAST_ROLE", $"Không thể gỡ vai trò cuối cùng của {ur.User.Email}: nhân viên phải có ít nhất 1 vai trò.");

            if (ur.User.RoleId == role.Id)
                ur.User.RoleId = remaining[0].RoleId;
        }

        context.UserRoles.RemoveRange(removed);
        foreach (var u in addedUsers)
        {
            context.UserRoles.Add(new UserRole { UserId = u.Id, RoleId = role.Id });
        }

        foreach (var u in addedUsers)
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, role.Id, RoleChangeAction.USER_ASSIGNED, newValue: $"User #{u.Id} ({u.Email})"));
        foreach (var ur in removed)
            context.RoleChangeLogs.Add(RbacChangeHelper.Log(currentUserService, role.Id, RoleChangeAction.USER_REVOKED, oldValue: $"User #{ur.UserId} ({ur.User.Email})"));

        await context.SaveChangesAsync(cancellationToken);

        var affected = addedUsers.Select(u => u.Id).Concat(removed.Select(ur => ur.UserId)).Distinct().ToList();
        if (affected.Count == 0) return;

        await RbacChangeHelper.ApplyPermissionChangeAsync(context, sessionValidationService, realtimeNotifier, affected, cancellationToken);
    }
}

/// <summary>
/// Các bước dùng chung khi quyền hiệu lực của user thay đổi (RBAC): audit log, kiểm tra phân cấp,
/// đồng bộ user_permissions và thu hồi phiên để token mang quyền cũ không còn dùng được.
/// </summary>
internal static class RbacChangeHelper
{
    public static RoleChangeLog Log(ICurrentUserService currentUser, int roleId, RoleChangeAction action,
        string? oldValue = null, string? newValue = null, string? reason = null) => new()
    {
        RoleId = roleId,
        UserId = currentUser.UserId,
        Username = currentUser.Username ?? "system",
        Action = action,
        OldValue = oldValue,
        NewValue = newValue,
        Reason = reason
    };

    /// <summary>Thành viên của vai trò: có trong user_roles hoặc nhận vai trò này làm vai trò chính.</summary>
    public static async Task<List<int>> GetRoleMemberIdsAsync(IApplicationDbContext context, int roleId, CancellationToken cancellationToken)
    {
        var viaUserRoles = await context.UserRoles.Where(ur => ur.RoleId == roleId).Select(ur => ur.UserId).ToListAsync(cancellationToken);
        var viaPrimary = await context.Users.Where(u => u.RoleId == roleId).Select(u => u.Id).ToListAsync(cancellationToken);
        return viaUserRoles.Concat(viaPrimary).Distinct().ToList();
    }

    /// <summary>Không cho người cấp thấp hơn thay đổi vai trò của người cấp cao hơn (Super Admin được phép tất cả).</summary>
    public static async Task EnsureCanManageUserAsync(IApplicationDbContext context, ICurrentUserService currentUser, User target, CancellationToken cancellationToken)
    {
        if (currentUser.IsSuperAdmin) return;

        var targetRoleIds = await context.UserRoles.Where(ur => ur.UserId == target.Id).Select(ur => ur.RoleId).ToListAsync(cancellationToken);
        targetRoleIds.Add(target.RoleId);
        var targetLevel = await context.Roles
            .Where(r => targetRoleIds.Contains(r.Id) && r.IsActive)
            .Select(r => (int?)r.Level)
            .MinAsync(cancellationToken);

        if (targetLevel.HasValue && targetLevel.Value < currentUser.MinRoleLevel)
            throw new ForbiddenException("ROLE_LEVEL_INVALID", $"Bạn không có quyền thay đổi vai trò của {target.Email} (cấp cao hơn cấp của bạn).");
    }

    /// <summary>
    /// Đồng bộ user_permissions của các user bị ảnh hưởng, tăng PermissionsVersion mọi phiên của họ (kể cả phiên của
    /// người đang thao tác nếu tự đổi quyền mình), xoá cache phiên sau khi lưu rồi đẩy "PermissionsChanged" qua SignalR.
    /// Không thu hồi phiên / refresh token: client refresh token là nhận quyền mới, không phải đăng nhập lại.
    /// </summary>
    public static async Task ApplyPermissionChangeAsync(IApplicationDbContext context, ISessionValidationService sessionValidation,
        IRealtimeUserNotifier realtimeNotifier, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        var users = await context.Users.Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.RoleId }).ToListAsync(cancellationToken);
        var userRoles = await context.UserRoles.Where(ur => userIds.Contains(ur.UserId)).Select(ur => new { ur.UserId, ur.RoleId }).ToListAsync(cancellationToken);
        var rolesByUser = userRoles.ToLookup(x => x.UserId, x => x.RoleId);

        foreach (var u in users)
        {
            var roleIds = rolesByUser[u.Id].Append(u.RoleId).Distinct().ToList();
            await context.RebuildUserPermissionsAsync(u.Id, roleIds, cancellationToken);
        }

        var bumpedSessionIds = await context.BumpPermissionsVersionAsync(userIds, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        foreach (var sessionId in bumpedSessionIds)
            sessionValidation.InvalidateSessionCache(sessionId);

        await realtimeNotifier.NotifyPermissionsChangedAsync(userIds, cancellationToken);
    }
}
