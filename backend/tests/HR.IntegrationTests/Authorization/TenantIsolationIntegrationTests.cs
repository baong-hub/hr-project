using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Authorization;

/// <summary>
/// Kiểm tra rò rỉ chéo doanh nghiệp (multi-tenant, row-level): NTD của công ty A có quyền "job:manage"
/// (RBAC cho phép) nhưng KHÔNG được thao tác trên dữ liệu của công ty B.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class TenantIsolationIntegrationTests : IAsyncLifetime
{
    private const int CompanyBId = 902;
    private const int EmployerAUserId = 9201, EmployerAId = 9201;
    private const int EmployerBUserId = 9202, EmployerBId = 9202;
    private const int JobOfCompanyBId = 9290;

    private readonly HrApiFactory _factory;

    public TenantIsolationIntegrationTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyBId, "Công ty B");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerAUserId, EmployerAId, TestDatabaseHelper.DefaultCompanyId);
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerBUserId, EmployerBId, CompanyBId);
            db.Jobs.Add(TestDatabaseHelper.NewJob(JobOfCompanyBId, CompanyBId, EmployerBId, "Tin của công ty B"));
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task DeleteJob_NhaTuyenDungCongTyKhac_TraVe403VaTinKhongBiXoa()
    {
        // Arrange
        using var employerA = await _factory.CreateClientForUserAsync(EmployerAUserId);

        // Act
        var response = await employerA.DeleteAsync($"/api/v1/jobs/{JobOfCompanyBId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Jobs.AnyAsync(j => j.Id == JobOfCompanyBId))).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteJob_ChinhNhaTuyenDungSoHuu_KhongBiTuChoi()
    {
        // Arrange: ca đối chứng — cùng endpoint, đúng chủ sở hữu thì được phép
        using var employerB = await _factory.CreateClientForUserAsync(EmployerBUserId);

        // Act
        var response = await employerB.DeleteAsync($"/api/v1/jobs/{JobOfCompanyBId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetEmployerSummary_ChiTinhDuLieuCongTyMinh()
    {
        // Arrange
        using var employerA = await _factory.CreateClientForUserAsync(EmployerAUserId);

        // Act
        var response = await employerA.GetAsync("/api/v1/reports/employer/summary");

        // Assert: công ty A chưa có tin nào, tin của công ty B không được tính vào
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        json.GetProperty("data").GetProperty("totalActiveJobs").GetInt32().Should().Be(0);
    }
}
