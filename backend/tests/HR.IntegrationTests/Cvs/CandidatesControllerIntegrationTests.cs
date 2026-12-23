using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Cvs.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Cvs;

[Collection(IntegrationTestCollection.Name)]
public class CandidatesControllerIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;

    public CandidatesControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private Task SeedPublicAndPrivateCandidatesAsync() => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCandidateAsync(db, 101, "Public Candidate A", CandidateVisibilityStatus.PUBLIC);
        await TestDatabaseHelper.CreateCandidateAsync(db, 102, "Private Candidate B", CandidateVisibilityStatus.PRIVATE);
    });

    [Fact]
    public async Task GetCandidates_WhenSearchAsEmployer_ShouldOnlyReturnPublicCandidates()
    {
        // Arrange
        await SeedPublicAndPrivateCandidatesAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Hiring Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 50, employerId: 50, companyId: 100);
        });
        var client = await _factory.CreateClientForUserAsync(50);

        // Act
        var response = await client.GetAsync("/api/v1/candidates?search=Candidate");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<CandidateProfileDto>>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();

        // Output list should only contain the public candidate
        apiResult.Data!.Items.Should().ContainSingle();
        apiResult.Data.Meta.Total.Should().Be(1);
        apiResult.Data.Items[0].FullName.Should().Be("Public Candidate A");
        apiResult.Data.Items[0].VisibilityStatus.Should().Be("PUBLIC");
    }

    [Fact]
    public async Task GetCandidates_WhenSearchAsCandidate_ShouldReturn403Forbidden()
    {
        // Arrange: the talent-pool search exposes contact details/CVs, so it is employer-only ("cv:search").
        await SeedPublicAndPrivateCandidatesAsync();
        var client = await _factory.CreateClientForUserAsync(101);

        // Act
        var response = await client.GetAsync("/api/v1/candidates?search=Candidate");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PatchSetDefaultCv_WhenValidCandidate_ShouldToggleMainCv()
    {
        // Arrange
        const int candidateUserId = 201;
        var (cv1Id, cv2Id) = await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, candidateUserId, "Candidate Default Test");

            var cv1 = new CandidateCv
            {
                CandidateId = candidateUserId,
                CvTitle = "First Main CV",
                FileUrl = "/uploads/cvs/cv1.pdf",
                IsDefault = true,
                CvType = CvType.UPLOAD
            };
            var cv2 = new CandidateCv
            {
                CandidateId = candidateUserId,
                CvTitle = "Second CV",
                FileUrl = "/uploads/cvs/cv2.pdf",
                IsDefault = false,
                CvType = CvType.UPLOAD
            };
            db.CandidateCvs.AddRange(cv1, cv2);
            await db.SaveChangesAsync();
            return (cv1.Id, cv2.Id);
        });
        var client = await _factory.CreateClientForUserAsync(candidateUserId);

        // Act - Call PATCH set main to CV 2
        var response = await client.PatchAsync($"/api/v1/candidates/cvs/{cv2Id}/main", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().BeTrue();

        // Verify state in MySQL database
        var cvsInDb = await _factory.WithDbAsync(db => db.CandidateCvs.AsNoTracking().Where(c => c.CandidateId == candidateUserId).ToListAsync());
        cvsInDb.First(c => c.Id == cv1Id).IsDefault.Should().BeFalse(); // Cleared default flag
        cvsInDb.First(c => c.Id == cv2Id).IsDefault.Should().BeTrue();  // Set default flag
    }

    [Fact]
    public async Task PatchSetDefaultCv_WhenCvBelongsToAnotherCandidate_ShouldReturn403Forbidden()
    {
        // Arrange
        var otherCvId = await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, 301);
            await TestDatabaseHelper.CreateCandidateAsync(db, 302);
            var cv = new CandidateCv { CandidateId = 302, CvTitle = "Not mine", FileUrl = "/uploads/cvs/x.pdf", CvType = CvType.UPLOAD };
            db.CandidateCvs.Add(cv);
            await db.SaveChangesAsync();
            return cv.Id;
        });
        var client = await _factory.CreateClientForUserAsync(301);

        // Act
        var response = await client.PatchAsync($"/api/v1/candidates/cvs/{otherCvId}/main", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var isDefault = await _factory.WithDbAsync(db => db.CandidateCvs.AsNoTracking().Where(c => c.Id == otherCvId).Select(c => c.IsDefault).SingleAsync());
        isDefault.Should().BeFalse();
    }

    // CV-IT-006 [BUG-CV-01]
    [Fact]
    public async Task UpdateProfile_KyNangTrungTenKhacHoaThuong_TraVe200VaMotLienKet()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, 60);
            db.Skills.Add(new Skill { SkillName = "Java", Category = "Backend" });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(60);

        var response = await client.PutAsJsonAsync("/api/v1/candidates/profile",
            new HR.Application.Cvs.Commands.UpdateProfile.UpdateProfileCommand("Java, java", null, "PUBLIC"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.WithDbAsync(async db =>
        {
            var skillIds = await db.CandidateSkills.Where(cs => cs.CandidateId == 60).Select(cs => cs.SkillId).ToListAsync();
            skillIds.Should().ContainSingle();
            (await db.Skills.CountAsync(s => s.SkillName == "Java")).Should().Be(1);
        });
    }
}
