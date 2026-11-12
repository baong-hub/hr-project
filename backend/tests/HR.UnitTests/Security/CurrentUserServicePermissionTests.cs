using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using FluentAssertions;
using HR.Infrastructure.Security;
using HR.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HR.UnitTests.Security;

public class CurrentUserServicePermissionTests
{
    // Quyền seed cho vai trò "Ứng viên" và "Nhà tuyển dụng" (DataSeeder.SeedRolesAndPermissionsAsync)
    private static readonly string[] CandidatePerms =
    [
        "jobs:view", "cvs:view", "cvs:create", "cvs:update", "cvs:delete",
        "applications:view", "applications:create", "applications:delete",
        "assessment:take", "offer:view", "interviews:view", "companies:view",
        "saved-jobs:view", "messages:view", "messages:send", "notifications:view"
    ];

    private static readonly string[] EmployerPerms =
    [
        "jobs:view", "jobs:create", "jobs:update", "jobs:delete", "cvs:view", "cv:search",
        "applications:view", "applications:update", "assessment:manage", "offer:manage",
        "interviews:view", "interviews:create", "interviews:update", "interviews:delete",
        "companies:view", "companies:update", "reports:view",
        "messages:view", "messages:send", "notifications:view"
    ];

    private static CurrentUserService CreateService(int minRoleLevel, string role, IEnumerable<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "42"),
            new("minRoleLevel", minRoleLevel.ToString()),
            new(ClaimTypes.Role, role)
        };
        claims.AddRange(permissions.Select(p => new Claim("permission", p)));

        var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) };
        return new CurrentUserService(new HttpContextAccessor { HttpContext = httpContext });
    }

    [Theory]
    [InlineData("job:manage")]
    [InlineData("job:post")]
    [InlineData("cv:search")]
    [InlineData("interview:schedule")]
    [InlineData("report:view")]
    [InlineData("system:config")]
    public void Candidate_ShouldNotHaveEmployerOrAdminPermissions(string code)
    {
        var service = CreateService(5, "Ứng viên", CandidatePerms);

        service.IsSuperAdmin.Should().BeFalse();
        service.HasPermission(code).Should().BeFalse();
    }

    [Theory]
    [InlineData("job:apply")]
    [InlineData("job:save")]
    [InlineData("cv:manage")]
    [InlineData("interview:view")]
    [InlineData("interview:respond")]
    [InlineData("notification:view")]
    public void Candidate_ShouldHaveCandidatePermissions(string code)
    {
        CreateService(5, "Ứng viên", CandidatePerms).HasPermission(code).Should().BeTrue();
    }

    [Theory]
    [InlineData("job:manage")]
    [InlineData("job:post")]
    [InlineData("cv:search")]
    [InlineData("interview:schedule")]
    [InlineData("interview:view")]
    [InlineData("company:update")]
    [InlineData("report:view")]
    [InlineData("notification:view")]
    public void Employer_ShouldHaveEmployerPermissions(string code)
    {
        CreateService(2, "Nhà tuyển dụng", EmployerPerms).HasPermission(code).Should().BeTrue();
    }

    [Fact]
    public void Employer_ShouldNotHaveAdminOnlyPermissions()
    {
        var service = CreateService(2, "Nhà tuyển dụng", EmployerPerms);

        service.HasPermission("system:config").Should().BeFalse();
        service.HasPermission("report:view_all").Should().BeFalse();
        service.HasPermission("user-role:manage").Should().BeFalse();
    }

    [Fact]
    public void SuperAdmin_ShouldHaveAllPermissions()
    {
        CreateService(0, "Super Admin", []).HasPermission("system:config").Should().BeTrue();
    }

    [Fact]
    public void JwtKeyProvider_WhenKeyMissingOrShort_ShouldThrow()
    {
        var empty = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = "" }).Build();
        var tooShort = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = "short" }).Build();

        FluentActions.Invoking(() => JwtKeyProvider.GetSigningKey(empty)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => JwtKeyProvider.GetSigningKey(tooShort)).Should().Throw<InvalidOperationException>();
    }
}
