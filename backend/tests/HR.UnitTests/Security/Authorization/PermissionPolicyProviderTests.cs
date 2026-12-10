using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Infrastructure.Security;
using HR.Infrastructure.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace HR.UnitTests.Security.Authorization;

public class PermissionPolicyProviderTests
{
    private static PermissionPolicyProvider CreateProvider(System.Action<AuthorizationOptions>? configure = null)
    {
        var options = new AuthorizationOptions();
        configure?.Invoke(options);
        return new PermissionPolicyProvider(Options.Create(options));
    }

    [Fact]
    public void RequirePermissionAttribute_NhieuMaQuyen_SinhTenPolicyDung()
    {
        // Act
        var attribute = new RequirePermissionAttribute("job:apply", "job:manage");

        // Assert
        attribute.Policy.Should().Be("Permission:job:apply|job:manage");
        attribute.Permissions.Should().Equal("job:apply", "job:manage");
    }

    [Fact]
    public void RequirePermissionAttribute_KhongCoMaQuyen_NemArgumentException()
    {
        // Act
        var act = () => new RequirePermissionAttribute();

        // Assert
        act.Should().Throw<System.ArgumentException>();
    }

    [Fact]
    public async Task GetPolicyAsync_TenPolicyPermission_TraVePolicyYeuCauDangNhapVaQuyen()
    {
        // Arrange
        var provider = CreateProvider();

        // Act
        var policy = await provider.GetPolicyAsync("Permission:job:apply|job:manage");

        // Assert
        policy.Should().NotBeNull();
        policy!.Requirements.OfType<DenyAnonymousAuthorizationRequirement>().Should().ContainSingle();
        policy.Requirements.OfType<PermissionRequirement>().Single().Permissions.Should().Equal("job:apply", "job:manage");
    }

    [Fact]
    public async Task GetPolicyAsync_PolicyKhacDaDangKy_DungProviderMacDinh()
    {
        // Arrange
        var provider = CreateProvider(o => o.AddPolicy("AdminOnly", p => p.RequireRole("Super Admin")));

        // Act
        var policy = await provider.GetPolicyAsync("AdminOnly");

        // Assert
        policy.Should().NotBeNull();
        policy!.Requirements.OfType<RolesAuthorizationRequirement>().Should().ContainSingle();
    }

    [Theory]
    [InlineData("KhongTonTai")]
    [InlineData("Permission:")]
    [InlineData("Permission:|")]
    public async Task GetPolicyAsync_TenPolicyKhongHopLe_TraVeNull(string policyName)
    {
        // Arrange
        var provider = CreateProvider();

        // Act
        var policy = await provider.GetPolicyAsync(policyName);

        // Assert
        policy.Should().BeNull();
    }
}
