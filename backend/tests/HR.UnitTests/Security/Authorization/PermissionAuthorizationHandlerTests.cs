using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Infrastructure.Security.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Security.Authorization;

public class PermissionAuthorizationHandlerTests
{
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly PermissionAuthorizationHandler _handler;

    public PermissionAuthorizationHandlerTests()
    {
        _handler = new PermissionAuthorizationHandler(_currentUser, NullLogger<PermissionAuthorizationHandler>.Instance);
    }

    private static AuthorizationHandlerContext CreateContext(PermissionRequirement requirement, bool authenticated)
    {
        var identity = authenticated
            ? new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "7")], "Test")
            : new ClaimsIdentity();
        return new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(identity), resource: null);
    }

    [Fact]
    public async Task HandleAsync_CoQuyenYeuCau_Succeed()
    {
        // Arrange
        var requirement = new PermissionRequirement(["job:manage"]);
        _currentUser.HasPermission("job:manage").Returns(true);
        var context = CreateContext(requirement, authenticated: true);

        // Act
        await _handler.HandleAsync(context);

        // Assert
        context.HasSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_ThieuQuyen_KhongSucceed()
    {
        // Arrange
        var requirement = new PermissionRequirement(["logactivity:view"]);
        _currentUser.HasPermission(Arg.Any<string>()).Returns(false);
        var context = CreateContext(requirement, authenticated: true);

        // Act
        await _handler.HandleAsync(context);

        // Assert
        context.HasSucceeded.Should().BeFalse();
    }

    [Fact]
    public async Task HandleAsync_NhieuMaQuyen_ChiCanCoMotQuyenLaDu()
    {
        // Arrange: [RequirePermission("job:apply", "job:manage")] -> quan hệ OR
        var requirement = new PermissionRequirement(["job:apply", "job:manage"]);
        _currentUser.HasPermission("job:apply").Returns(false);
        _currentUser.HasPermission("job:manage").Returns(true);
        var context = CreateContext(requirement, authenticated: true);

        // Act
        await _handler.HandleAsync(context);

        // Assert
        context.HasSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_ChuaDangNhap_KhongSucceedVaKhongTraQuyen()
    {
        // Arrange
        var requirement = new PermissionRequirement(["job:manage"]);
        var context = CreateContext(requirement, authenticated: false);

        // Act
        await _handler.HandleAsync(context);

        // Assert
        context.HasSucceeded.Should().BeFalse();
        _currentUser.DidNotReceive().HasPermission(Arg.Any<string>());
    }

    [Theory]
    [InlineData()]
    [InlineData("")]
    [InlineData(" ", "")]
    public void PermissionRequirement_KhongCoMaQuyenHopLe_NemArgumentException(params string[] permissions)
    {
        // Act
        var act = () => new PermissionRequirement(permissions);

        // Assert
        act.Should().Throw<System.ArgumentException>();
    }

    [Fact]
    public void PermissionRequirement_MaTrungLapVaKhoangTrang_DuocChuanHoa()
    {
        // Act
        var requirement = new PermissionRequirement([" job:manage ", "job:manage", "job:post"]);

        // Assert
        requirement.Permissions.Should().Equal("job:manage", "job:post");
    }
}
