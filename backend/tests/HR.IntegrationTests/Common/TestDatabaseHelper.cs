using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HR.IntegrationTests.Common;

/// <summary>Role names as seeded by <see cref="DataSeeder"/> (the app has no "ADMIN"/"EMPLOYER"/"CANDIDATE" roles).</summary>
public static class TestRoles
{
    public const string SuperAdmin = "Super Admin";   // Level 0
    public const string Employer = "Nhà tuyển dụng";  // Level 2
    public const string Candidate = "Ứng viên";       // Level 5
    /// <summary>Vai trò cấp 2 do test tự tạo (không có trong DataSeeder) để kiểm tra phân cấp: có quyền quản lý user nhưng thấp hơn Super Admin.</summary>
    public const string BranchAdmin = "Quản trị chi nhánh"; // Level 2
}

public static class TestDatabaseHelper
{
    /// <summary>Company + site every test starts with; users need a site (FK) and sites need a company (FK).</summary>
    public const int DefaultCompanyId = 1;
    public const int DefaultSiteId = 1;

    /// <summary>
    /// Reference data that survives <see cref="ResetDatabaseAsync"/>: roles, permissions and their mapping
    /// (seeded once per container by the app's DataSeeder), menus, settings and master data.
    /// </summary>
    private static readonly HashSet<Type> ReferenceEntities =
    [
        typeof(RoleLevel), typeof(Role), typeof(Permission), typeof(RolePermission), typeof(Menu),
        typeof(SettingConfig), typeof(MasterDataCategory),
    ];

    /// <summary>
    /// Makes sure the app's real roles/permissions exist, by running the app's own <see cref="DataSeeder"/>.
    /// Program.cs already runs it at startup (roles/permissions are seeded before companies); pre-creating the
    /// role levels/roles with the seeder's own names and levels and re-running it keeps the fixture independent
    /// of startup ordering, while permissions and role permissions still come from the app's single source of truth.
    /// </summary>
    public static async Task EnsureReferenceDataAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        if (!await db.RoleLevels.AnyAsync())
        {
            db.RoleLevels.AddRange(
                new RoleLevel { Level = 0, Name = "Super Admin" },
                new RoleLevel { Level = 1, Name = "Admin quản lý chung" },
                new RoleLevel { Level = 2, Name = "Quản lý doanh nghiệp" },
                new RoleLevel { Level = 5, Name = "Ứng viên / Nhân viên" });
            await db.SaveChangesAsync();
        }

        await EnsureRoleAsync(db, TestRoles.SuperAdmin, 0);
        await EnsureRoleAsync(db, TestRoles.Employer, 2);
        await EnsureRoleAsync(db, TestRoles.Candidate, 5);

        await DataSeeder.SeedAsync(
            db,
            scope.ServiceProvider.GetRequiredService<IConfiguration>(),
            scope.ServiceProvider.GetRequiredService<IHostEnvironment>());
    }

    private static bool IsBrokenPooledConnection(Exception? ex)
    {
        for (; ex != null; ex = ex.InnerException)
            if (ex is MySqlConnector.MySqlProtocolException or System.IO.IOException or System.IO.EndOfStreamException)
                return true;
        return false;
    }

    private static async Task EnsureRoleAsync(ApplicationDbContext db, string name, int level)
    {
        if (await db.Roles.AnyAsync(r => r.Name == name)) return;

        var roleLevel = await db.RoleLevels.FirstAsync(l => l.Level == level);
        db.Roles.Add(new Role { Name = name, Level = level, RoleLevelId = roleLevel.Id, IsActive = true });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Deletes all business data (everything except <see cref="ReferenceEntities"/>), including the demo data
    /// DataSeeder creates, then re-creates the default company/site.
    /// </summary>
    public static async Task ResetDatabaseAsync(ApplicationDbContext db)
    {
        var tables = db.Model.GetEntityTypes()
            .Where(e => !e.IsOwned() && !ReferenceEntities.Contains(e.ClrType))
            .Select(e => e.GetTableName())
            .Where(t => t != null)
            .Distinct()
            .Select(t => $"DELETE FROM `{t}`;");

        var sql = "SET FOREIGN_KEY_CHECKS = 0;\n" + string.Join("\n", tables) + "\nSET FOREIGN_KEY_CHECKS = 1;";
        try
        {
            await db.Database.ExecuteSqlRawAsync(sql);
        }
        catch (Exception ex) when (IsBrokenPooledConnection(ex))
        {
            // Một test trước có thể bỏ dở truy vấn, để lại kết nối hỏng trong pool; khi lấy lại kết nối đó
            // MySqlConnector báo "Packet received out-of-order". Xóa pool rồi chạy lại (lệnh DELETE chạy lại an toàn).
            await db.Database.CloseConnectionAsync();
            await MySqlConnector.MySqlConnection.ClearAllPoolsAsync();
            await db.Database.ExecuteSqlRawAsync(sql);
        }

        db.Companies.Add(new Company
        {
            Id = DefaultCompanyId,
            Code = "HR",
            Name = "HR Platform",
            IsVerified = true,
            VerificationStatus = CompanyVerificationStatus.VERIFIED,
        });
        await db.SaveChangesAsync();

        db.Sites.Add(new Site { Id = DefaultSiteId, Code = "HQ", Name = "Default Site", CompanyId = DefaultCompanyId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    /// <summary>
    /// Creates a user with one of the app's real roles, the way registration/seeding does:
    /// users.role_id + a user_roles row + user_permissions synced from the role.
    /// </summary>
    public static async Task<User> CreateUserAsync(ApplicationDbContext db, int id, string email, string roleName)
    {
        var role = await db.Roles.FirstAsync(r => r.Name == roleName);
        var user = new User
        {
            Id = id,
            Username = email,
            Email = email,
            PhoneNumber = "0901234567",
            PasswordHash = "not-a-real-hash",
            FullName = email.Split('@')[0],
            RoleId = role.Id,
            SiteId = DefaultSiteId,
            Status = UserStatus.ACTIVE,
            AccountType = AccountType.User,
            IsActive = true,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();

        await UserPermissionsHelper.SyncUserPermissionsAsync(db, user.Id);
        return user;
    }

    /// <summary>Candidate user + profile. In this domain Candidate.Id == User.Id.</summary>
    public static async Task<Candidate> CreateCandidateAsync(
        ApplicationDbContext db,
        int userId,
        string fullName = "Test Candidate",
        CandidateVisibilityStatus visibility = CandidateVisibilityStatus.PUBLIC)
    {
        await CreateUserAsync(db, userId, $"candidate{userId}@example.com", TestRoles.Candidate);
        var candidate = new Candidate { Id = userId, FullName = fullName, VisibilityStatus = visibility };
        db.Candidates.Add(candidate);
        await db.SaveChangesAsync();
        return candidate;
    }

    public static async Task<Company> CreateCompanyAsync(ApplicationDbContext db, int id, string name, bool verified = true)
    {
        var company = new Company
        {
            Id = id,
            Code = $"C{id}",
            Name = name,
            IsVerified = verified,
            VerificationStatus = verified ? CompanyVerificationStatus.VERIFIED : CompanyVerificationStatus.DRAFT,
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return company;
    }

    /// <summary>Employer user ("Nhà tuyển dụng") linked to an existing company.</summary>
    public static async Task<Employer> CreateEmployerAsync(ApplicationDbContext db, int userId, int employerId, int companyId)
    {
        await CreateUserAsync(db, userId, $"employer{userId}@example.com", TestRoles.Employer);
        var employer = new Employer { Id = employerId, UserId = userId, CompanyId = companyId, Position = "HR" };
        db.Employers.Add(employer);
        await db.SaveChangesAsync();
        return employer;
    }


    /// <summary>
    /// Tạo (nếu chưa có) một vai trò với cấp và danh sách mã quyền cho trước (DataScope ALL). Vai trò là dữ liệu tham chiếu,
    /// không bị <see cref="ResetDatabaseAsync"/> xoá, nên chỉ tạo một lần và dùng lại giữa các test.
    /// </summary>
    public static async Task EnsureRoleWithPermissionsAsync(ApplicationDbContext db, string name, int level, params string[] permissionCodes)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == name);
        if (role == null)
        {
            var roleLevel = await db.RoleLevels.FirstAsync(l => l.Level == level);
            role = new Role { Name = name, Level = level, RoleLevelId = roleLevel.Id, IsActive = true };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
        }

        var codes = permissionCodes.ToList(); // List, không phải mảng: tránh overload ReadOnlySpan.Contains mà EF không dịch được
        var permissionIds = await db.Permissions.Where(p => codes.Contains(p.Code)).Select(p => p.Id).ToListAsync();
        var existing = await db.RolePermissions.Where(rp => rp.RoleId == role.Id).Select(rp => rp.PermissionId).ToListAsync();
        foreach (var id in permissionIds.Except(existing))
        {
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = id, DataScope = DataScope.ALL });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Vai trò "Quản trị chi nhánh" (cấp 2) có user:view/create/update/delete.</summary>
    public static Task EnsureBranchAdminRoleAsync(ApplicationDbContext db) =>
        EnsureRoleWithPermissionsAsync(db, TestRoles.BranchAdmin, 2, "user:view", "user:create", "user:update", "user:delete");
    public static Job NewJob(int id, int companyId, int employerId, string title,
        JobStatus status = JobStatus.PUBLISHED, DateTime? expiredAt = null)
    {
        return new Job
        {
            Id = id,
            CompanyId = companyId,
            EmployerId = employerId,
            Title = title,
            Description = "Sufficiently long description text that is required for integration testing.",
            Requirements = "Sufficiently long requirements text that is required for integration testing.",
            City = "Hà Nội",
            Status = status,
            ExpiredAt = expiredAt ?? DateTime.Today.AddDays(15),
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
        };
    }
}
