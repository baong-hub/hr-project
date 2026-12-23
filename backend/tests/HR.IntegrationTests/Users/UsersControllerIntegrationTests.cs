using System.Linq;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Users;

/// <summary>Quản trị cấp thấp không được tác động lên tài khoản cấp cao hơn (kiểm thử lại BUG-USER-03, BUG-USER-04).</summary>
[Collection(IntegrationTestCollection.Name)]
public class UsersControllerIntegrationTests : IAsyncLifetime
{
    private const int SuperAdminId = 710;
    private const int BranchAdminId = 711;
    private const string SuperAdminHash = "super-admin-original-hash";

    private readonly HrApiFactory _factory;

    public UsersControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureBranchAdminRoleAsync(db);
            var superAdmin = await TestDatabaseHelper.CreateUserAsync(db, SuperAdminId, "admin710@example.com", TestRoles.SuperAdmin);
            superAdmin.PasswordHash = SuperAdminHash;
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateUserAsync(db, BranchAdminId, "branch711@example.com", TestRoles.BranchAdmin);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // USER-IT-020
    [Fact]
    public async Task DeleteUser_NguoiCapCaoHon_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(BranchAdminId);

        var response = await client.DeleteAsync($"/api/v1/users/{SuperAdminId}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho ForbiddenException (ROLE_LEVEL_INVALID)
        var superAdmin = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == SuperAdminId));
        superAdmin.IsActive.Should().BeTrue();
    }

    // USER-IT-024
    [Fact]
    public async Task ResetPassword_SuperAdminBoiCapThap_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(BranchAdminId);

        var response = await client.PutAsJsonAsync($"/api/v1/users/{SuperAdminId}/reset-password",
            new { id = SuperAdminId, newPassword = "Hacked@12345" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho ForbiddenException (ROLE_LEVEL_INVALID)
        var superAdmin = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == SuperAdminId));
        superAdmin.PasswordHash.Should().Be(SuperAdminHash);
    }

    // USER-IT-049 [BUG-USER-02]
    [Fact]
    public async Task Anonymize_XoaFileCvVaAnhDaiDienTrenDia()
    {
        const int candidateId = 740;
        var env = _factory.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
        var webRoot = env.WebRootPath ?? System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "wwwroot");
        string Physical(string url) => System.IO.Path.Combine(webRoot, url.TrimStart('/').Replace('/', System.IO.Path.DirectorySeparatorChar));
        var cvUrl = $"/uploads/cvs/it-{candidateId}.pdf";
        var avatarUrl = $"/uploads/avatars/{candidateId}/avatar.png";
        foreach (var url in new[] { cvUrl, avatarUrl })
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Physical(url))!);
            await System.IO.File.WriteAllTextAsync(Physical(url), "du-lieu-ca-nhan");
        }
        await _factory.WithDbAsync(async db =>
        {
            var candidate = await TestDatabaseHelper.CreateCandidateAsync(db, candidateId);
            var user = await db.Users.SingleAsync(u => u.Id == candidateId);
            user.AvatarUrl = avatarUrl;
            db.CandidateCvs.Add(new HR.Domain.Entities.CandidateCv { CandidateId = candidateId, CvTitle = "CV", FileUrl = cvUrl });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(candidateId);

        var response = await client.PostAsync("/api/v1/users/me/anonymize", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        System.IO.File.Exists(Physical(cvUrl)).Should().BeFalse("file CV phải bị xoá khỏi đĩa");
        System.IO.File.Exists(Physical(avatarUrl)).Should().BeFalse("ảnh đại diện phải bị xoá khỏi đĩa");
        await _factory.WithDbAsync(async db =>
            (await db.CandidateCvs.IgnoreQueryFilters().Where(c => c.CandidateId == candidateId).Select(c => c.FileUrl).ToListAsync())
                .Should().OnlyContain(u => u == null));
    }
}
