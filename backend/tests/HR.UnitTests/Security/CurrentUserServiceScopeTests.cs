using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Security;

/// <summary>
/// CurrentUserService: nhánh DB (HttpContext.RequestServices chứa IApplicationDbContext InMemory), cache theo request,
/// header X-Site-Id, AllowedSites, giá trị mặc định khi thiếu claim (RBAC-UT-094 … RBAC-UT-104).
/// </summary>
public class CurrentUserServiceScopeTests : IDisposable
{
    private const int UserId = 42;
    private const int PermUserView = 1, PermJobsCreate = 2;

    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public CurrentUserServiceScopeTests()
    {
        _db.Permissions.AddRange(
            new Permission { Id = PermUserView, Code = "user:view", Name = "Xem nhân viên" },
            new Permission { Id = PermJobsCreate, Code = "jobs:create", Name = "Tạo tin" });
        _db.Roles.Add(new Role { Id = 5, Name = "Ứng viên", Level = 5, IsActive = true });
        _db.Users.Add(new User { Id = UserId, Username = "u42", Email = "u42@x.com", RoleId = 5, AccountType = AccountType.User });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Database.EnsureDeleted();
        _db.Dispose();
    }

    private static (CurrentUserService Service, DefaultHttpContext Http) Create(
        IEnumerable<Claim> claims, object? dbContext = null, string? siteHeader = null)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) };
        if (dbContext != null)
        {
            var sp = Substitute.For<IServiceProvider>();
            sp.GetService(typeof(IApplicationDbContext)).Returns(dbContext);
            http.RequestServices = sp;
        }
        if (siteHeader != null) http.Request.Headers["X-Site-Id"] = siteHeader;
        return (new CurrentUserService(new HttpContextAccessor { HttpContext = http }), http);
    }

    private static List<Claim> Claims(int minRoleLevel = 5, params Claim[] extra) =>
        new List<Claim> { new(ClaimTypes.NameIdentifier, UserId.ToString()), new("minRoleLevel", minRoleLevel.ToString()) }
            .Concat(extra).ToList();

    // RBAC-UT-094
    [Fact]
    public void HasPermission_ClaimCoPhamVi_KhopTheoTienTo()
    {
        var (service, _) = Create(Claims(5, new Claim("permission", "jobs:create#SITE")));

        service.HasPermission("job:post").Should().BeTrue("job:post là alias của jobs:create, claim có hậu tố #SITE");
        service.HasPermission("jobs:create").Should().BeTrue();
        service.HasPermission("jobs:update").Should().BeFalse();
    }

    // RBAC-UT-095
    [Fact]
    public void HasPermission_KhongCoClaim_TraDbVaCacheTheoRequest()
    {
        _db.UserPermissions.Add(new UserPermission { UserId = UserId, PermissionId = PermUserView, DataScope = DataScope.SITE });
        _db.SaveChanges();
        var (service, http) = Create(Claims(), _db);

        service.HasPermission("user:view").Should().BeTrue();
        http.Items["__CurrentUserService_PermCodes"].Should().BeOfType<HashSet<string>>()
            .Which.Should().BeEquivalentTo(["user:view"]);

        // Xoá dữ liệu DB: lần gọi thứ hai vẫn đúng vì dùng cache của request, không truy vấn lại DB
        _db.UserPermissions.RemoveRange(_db.UserPermissions);
        _db.SaveChanges();
        service.HasPermission("user:view").Should().BeTrue();
        service.HasPermission("jobs:create").Should().BeFalse();
    }

    // RBAC-UT-096
    [Fact]
    public void HasPermission_DbNemLoi_TraVeFalseKhongNemTiep()
    {
        var broken = Substitute.For<IApplicationDbContext>();
        broken.UserPermissions.Returns(_ => throw new InvalidOperationException("DB down"));
        broken.Users.Returns(_ => throw new InvalidOperationException("DB down"));
        var (service, _) = Create(Claims(), broken);

        var act = () => service.HasPermission("user:view");

        act.Should().NotThrow();
        service.HasPermission("user:view").Should().BeFalse();
    }

    // RBAC-UT-097
    [Theory]
    [InlineData("role", "Admin", true)]
    [InlineData("role", "Super Admin", true)]
    [InlineData("accountType", "Admin", true)]
    [InlineData(null, null, false)]
    public void IsAdmin_TheoRoleClaimHoacAccountType(string? claimType, string? value, bool expected)
    {
        var claims = Claims();
        if (claimType == "role") claims.Add(new Claim(ClaimTypes.Role, value!));
        if (claimType == "accountType") claims.Add(new Claim("accountType", value!));
        var (service, http) = Create(claims, _db);

        service.IsAdmin.Should().Be(expected);
        http.Items["__CurrentUserService_IsAdmin"].Should().Be(expected, "kết quả được cache theo request");

        // Cache: đổi giá trị cache thì lần đọc sau trả theo cache, không tính lại
        http.Items["__CurrentUserService_IsAdmin"] = !expected;
        service.IsAdmin.Should().Be(!expected);
    }

    // RBAC-UT-098
    [Fact]
    public void IsAdmin_DbCoVaiTroAdminDangBat_TraVeTrue()
    {
        _db.Roles.Add(new Role { Id = 10, Name = "Admin", Level = 1, IsActive = true });
        _db.UserRoles.Add(new UserRole { UserId = UserId, RoleId = 10 });
        _db.SaveChanges();
        var (service, _) = Create(Claims(), _db);

        service.IsAdmin.Should().BeTrue();
        service.HasPermission("system:config").Should().BeTrue();
        service.GetDataScope("user:view").Should().Be(DataScope.ALL);
    }

    // RBAC-UT-100
    [Fact]
    public void GetDataScope_UuTienDbRoiClaimRoiMacDinhOwn()
    {
        // (a) DB có SITE -> ưu tiên DB dù claim ghi DEPARTMENT
        _db.UserPermissions.Add(new UserPermission { UserId = UserId, PermissionId = PermUserView, DataScope = DataScope.SITE });
        _db.SaveChanges();
        Create(Claims(5, new Claim("permission", "user:view#DEPARTMENT")), _db).Service
            .GetDataScope("user:view").Should().Be(DataScope.SITE);

        // (b) DB không có -> claim user:view#DEPARTMENT
        _db.UserPermissions.RemoveRange(_db.UserPermissions);
        _db.SaveChanges();
        Create(Claims(5, new Claim("permission", "user:view#DEPARTMENT")), _db).Service
            .GetDataScope("user:view").Should().Be(DataScope.DEPARTMENT);

        // (c) không có gì -> OWN
        Create(Claims(), _db).Service.GetDataScope("user:view").Should().Be(DataScope.OWN);

        // (d) Admin -> ALL
        Create(Claims(0), _db).Service.GetDataScope("user:view").Should().Be(DataScope.ALL);
    }

    // RBAC-UT-101
    [Fact]
    public void SiteId_HeaderSiteDuocPhep_DungHeader()
    {
        var (service, _) = Create(Claims(5, new Claim("siteId", "1"), new Claim("allowedSites", "1,2")), siteHeader: "2");

        service.SiteId.Should().Be(2);
    }

    // RBAC-UT-102
    [Fact]
    public void SiteId_HeaderSiteKhongDuocPhep_BoQuaHeader()
    {
        Create(Claims(5, new Claim("siteId", "1"), new Claim("allowedSites", "1,2")), siteHeader: "9").Service
            .SiteId.Should().Be(1);
        Create(Claims(0, new Claim("siteId", "1"), new Claim("allowedSites", "1")), siteHeader: "9").Service
            .SiteId.Should().Be(9, "Super Admin được chọn mọi chi nhánh");
    }

    // RBAC-UT-103
    [Fact]
    public void AllowedSites_ClaimRongHoacSai_BoQuaGiaTriKhongHopLe()
    {
        Create(Claims(5, new Claim("allowedSites", "1,abc,,0,3"))).Service.AllowedSites.Should().Equal(1, 3);
        Create(Claims()).Service.AllowedSites.Should().BeEmpty();
    }

    // RBAC-UT-104
    [Fact]
    public void MinRoleLevel_KhongCoClaim_MacDinh5VaKhongPhaiSuperAdmin()
    {
        var (bare, _) = Create([new Claim(ClaimTypes.NameIdentifier, "42")]);
        bare.MinRoleLevel.Should().Be(5);
        bare.IsSuperAdmin.Should().BeFalse();
        bare.SessionId.Should().BeNull();

        Create([new Claim(JwtRegisteredClaimNames.Jti, "jti-1")]).Service.SessionId.Should().Be("jti-1");
        Create([new Claim("sid", "sid-1"), new Claim(JwtRegisteredClaimNames.Jti, "jti-1")]).Service.SessionId.Should().Be("sid-1");
    }

    // RBAC-UT-127 — [BUG-RBAC-12]
    [Fact]
    public void AllowedSites_LuonGomSiteChinhTrongClaim()
    {
        Create(Claims(5, new Claim("siteId", "1"))).Service.AllowedSites.Should().Equal(1);
        Create(Claims(5, new Claim("siteId", "1"), new Claim("allowedSites", "2,3"))).Service.AllowedSites.Should().Equal(2, 3, 1);
        Create(Claims(5, new Claim("siteId", "2"), new Claim("allowedSites", "2,3"))).Service.AllowedSites.Should().Equal(2, 3);
        Create(Claims(5, new Claim("siteId", "0"))).Service.AllowedSites.Should().BeEmpty();
    }
}
