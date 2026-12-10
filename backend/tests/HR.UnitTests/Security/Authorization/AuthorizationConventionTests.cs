using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using HR.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace HR.UnitTests.Security.Authorization;

/// <summary>
/// Quy ước phân quyền cho toàn bộ API (RBAC — "Explicit over Implicit", "luôn kiểm tra ở server"):
/// mọi action phải khai báo rõ [Authorize]/[RequirePermission] hoặc [AllowAnonymous] (ở action hoặc controller).
/// Endpoint mới quên khai báo sẽ làm test này fail ngay trên CI.
/// </summary>
public class AuthorizationConventionTests
{
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    private static Type[] Controllers() => ApiAssembly.GetTypes()
        .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
        .ToArray();

    private static MethodInfo[] Actions(Type controller) => controller
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        .Where(m => m.GetCustomAttributes<HttpMethodAttribute>(true).Any())
        .ToArray();

    [Fact]
    public void MoiAction_DeuKhaiBaoPhanQuyenTuongMinh()
    {
        // Act
        var undeclared = Controllers()
            .SelectMany(c => Actions(c).Select(a => (Controller: c, Action: a)))
            .Where(x =>
                !x.Action.GetCustomAttributes<AuthorizeAttribute>(true).Any() &&
                !x.Action.GetCustomAttributes<AllowAnonymousAttribute>(true).Any() &&
                !x.Controller.GetCustomAttributes<AuthorizeAttribute>(true).Any() &&
                !x.Controller.GetCustomAttributes<AllowAnonymousAttribute>(true).Any())
            .Select(x => $"{x.Controller.Name}.{x.Action.Name}")
            .ToList();

        // Assert
        undeclared.Should().BeEmpty("mọi endpoint phải khai báo [Authorize]/[RequirePermission] hoặc [AllowAnonymous]");
    }

    [Fact]
    public void RequirePermission_MaQuyenDungQuyUocTaiNguyenHanhDong()
    {
        // Arrange: quy ước "tainguyen:hanhdong" (vd. job:manage, user-role:assign, report:view_all)
        var pattern = new Regex("^[a-z][a-z-]*:[a-z][a-z_-]*$");

        // Act
        var invalid = Controllers()
            .SelectMany(c => c.GetCustomAttributes<RequirePermissionAttribute>(true)
                .Concat(Actions(c).SelectMany(a => a.GetCustomAttributes<RequirePermissionAttribute>(true))))
            .SelectMany(a => a.Permissions)
            .Where(code => !pattern.IsMatch(code))
            .Distinct()
            .ToList();

        // Assert
        invalid.Should().BeEmpty();
    }

    [Fact]
    public void ActionCoRequirePermission_KhongDongThoiAllowAnonymous()
    {
        // Act: [AllowAnonymous] bỏ qua mọi policy -> [RequirePermission] đi kèm sẽ vô hiệu
        var conflicting = Controllers()
            .SelectMany(c => Actions(c).Select(a => (Controller: c, Action: a)))
            .Where(x => x.Action.GetCustomAttributes<RequirePermissionAttribute>(true).Any() &&
                        (x.Action.GetCustomAttributes<AllowAnonymousAttribute>(true).Any() ||
                         x.Controller.GetCustomAttributes<AllowAnonymousAttribute>(true).Any()))
            .Select(x => $"{x.Controller.Name}.{x.Action.Name}")
            .ToList();

        // Assert
        conflicting.Should().BeEmpty();
    }
}
