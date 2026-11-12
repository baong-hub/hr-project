using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Companies.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Companies;

[Collection(IntegrationTestCollection.Name)]
public class CompaniesControllerIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;

    public CompaniesControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Company NewCompany(int id, string name, string address, string industry, string sizeRange) => new()
    {
        Id = id,
        Code = $"C{id}",
        Name = name,
        Address = address,
        Industry = industry,
        SizeRange = sizeRange,
        IsVerified = true,
        VerificationStatus = CompanyVerificationStatus.VERIFIED,
    };

    [Fact]
    public async Task Get_WhenSearchByName_ShouldReturn200OkWithMatchingCompanies()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.AddRange(
                NewCompany(10, "FPT Software", "Hà Nội", "Công nghệ thông tin", "1000+"),
                NewCompany(20, "Viettel Group", "Hà Nội", "Công nghệ thông tin", "1000+"));
            await db.SaveChangesAsync();
        });

        // Act
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/companies?search=FPT");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<CompanyDto>>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();
        apiResult.Data!.Items.Should().ContainSingle();
        apiResult.Data.Items[0].Name.Should().Be("FPT Software");
    }

    [Fact]
    public async Task PostFollow_WhenAnonymousUser_ShouldReturn401Unauthorized()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.Add(NewCompany(30, "Mock Corp", "HCM", "Education", "10-50"));
            await db.SaveChangesAsync();
        });

        // Act
        var response = await _factory.CreateAnonymousClient().PostAsync("/api/v1/companies/30/follow", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var follows = await _factory.WithDbAsync(db => db.CandidateFollows.CountAsync());
        follows.Should().Be(0);
    }

    [Fact]
    public async Task PostFollow_WhenEmployer_ShouldReturn403Forbidden()
    {
        // Arrange: employers do not hold "job:save" (saved-jobs:view), so they cannot follow companies.
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.Add(NewCompany(30, "Mock Corp", "HCM", "Education", "10-50"));
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 60, employerId: 60, companyId: 30);
        });
        var client = await _factory.CreateClientForUserAsync(60);

        // Act
        var response = await client.PostAsync("/api/v1/companies/30/follow", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PostFollow_WhenAuthenticatedCandidate_ShouldToggleFollowAndReturn200Ok()
    {
        // Arrange
        const int candidateId = 50;
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.Add(NewCompany(40, "Follow Target Corp", "HCM", "Marketing", "50-100"));
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateCandidateAsync(db, candidateId);
        });
        var client = await _factory.CreateClientForUserAsync(candidateId);

        // Act - Call 1 (Follow)
        var response1 = await client.PostAsync("/api/v1/companies/40/follow", null);

        // Assert 1
        response1.StatusCode.Should().Be(HttpStatusCode.OK);
        var result1 = await response1.Content.ReadFromJsonAsync<ApiResponse<FollowResultDto>>();
        result1.Should().NotBeNull();
        result1!.Success.Should().BeTrue();
        result1.Data!.IsFollowing.Should().BeTrue();
        result1.Data.FollowersCount.Should().Be(1);

        var hasFollow = await _factory.WithDbAsync(db => db.CandidateFollows.AnyAsync(cf => cf.CandidateId == candidateId && cf.CompanyId == 40));
        hasFollow.Should().BeTrue();

        // Act - Call 2 (Toggle Unfollow)
        var response2 = await client.PostAsync("/api/v1/companies/40/follow", null);

        // Assert 2
        response2.StatusCode.Should().Be(HttpStatusCode.OK);
        var result2 = await response2.Content.ReadFromJsonAsync<ApiResponse<FollowResultDto>>();
        result2.Should().NotBeNull();
        result2!.Success.Should().BeTrue();
        result2.Data!.IsFollowing.Should().BeFalse();
        result2.Data.FollowersCount.Should().Be(0);

        hasFollow = await _factory.WithDbAsync(db => db.CandidateFollows.AnyAsync(cf => cf.CandidateId == candidateId && cf.CompanyId == 40));
        hasFollow.Should().BeFalse();
    }
}
