using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Messages;

[Collection(IntegrationTestCollection.Name)]
public class MessagesControllerIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;

    public MessagesControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>Công ty 100, NTD user 20 (employer 20), ứng viên 2 nộp đơn 50 vào tin 50 với trạng thái cho trước.</summary>
    private Task SeedApplicationAsync(ApplicationStatus status) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Chat Corp");
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: 20, employerId: 20, companyId: 100);
        await TestDatabaseHelper.CreateCandidateAsync(db, 2);
        var cv = new CandidateCv { Id = 1, CandidateId = 2, CvTitle = "CV", FileUrl = "http://localhost/cv.pdf" };
        db.CandidateCvs.Add(cv);
        db.Jobs.Add(TestDatabaseHelper.NewJob(50, 100, 20, "Integration Chat Dev"));
        await db.SaveChangesAsync();

        db.Applications.Add(new HR.Domain.Entities.Application
        {
            Id = 50,
            JobId = 50,
            CandidateId = 2,
            CandidateCvId = cv.Id,
            Status = status,
        });
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task ShortlistAndChat_DonDaTuyen_TraVe400()
    {
        await SeedApplicationAsync(ApplicationStatus.HIRED);
        var client = await _factory.CreateClientForUserAsync(20);

        var response = await client.PostAsJsonAsync("/api/v1/messages/shortlist-and-chat", new { applicationId = 50 });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Error!.Code.Should().Be("APPLICATION_STATUS_FINAL");

        await _factory.WithDbAsync(async db =>
        {
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.HIRED);
            (await db.Conversations.CountAsync()).Should().Be(0);
            (await db.ChatMessages.CountAsync()).Should().Be(0);
        });
    }

    // MSG-IT-009 [BUG-MSG-02]
    [Fact]
    public async Task ByApplication_RecruiterThuHai_MoVaXemDuocHoiThoai()
    {
        await SeedApplicationAsync(ApplicationStatus.SCREENING);
        // Recruiter B (tạo sau recruiter A = user 20) của cùng công ty
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateEmployerAsync(db, userId: 21, employerId: 21, companyId: 100));
        var recruiterB = await _factory.CreateClientForUserAsync(21);

        var open = await recruiterB.GetAsync("/api/v1/messages/by-application/50");

        open.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await open.Content.ReadFromJsonAsync<ApiResponse<System.Text.Json.JsonElement>>())!.Data;
        var conversationId = data.GetProperty("conversationId").GetInt32();
        (await recruiterB.GetAsync($"/api/v1/messages/conversations/{conversationId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.WithDbAsync(async db =>
            (await db.Conversations.SingleAsync(c => c.Id == conversationId)).EmployerUserId.Should().Be(21));
    }

    // MSG-IT-027 [BUG-MSG-03]
    [Fact]
    public async Task GetOrCreateDirect_NhamVaoTaiKhoanAdmin_TraVe404()
    {
        await SeedApplicationAsync(ApplicationStatus.SCREENING);
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, 1, "admin@example.com", TestRoles.SuperAdmin));
        var employer = await _factory.CreateClientForUserAsync(20);

        var response = await employer.PostAsJsonAsync("/api/v1/messages/get-or-create-direct", new { candidateUserId = 1 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("CANDIDATE_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.Conversations.CountAsync())).Should().Be(0);
    }
}
