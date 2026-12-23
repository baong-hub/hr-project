using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.TechnicalTests.Commands.StartTest;
using HR.Application.TechnicalTests.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;

namespace HR.IntegrationTests.TechnicalTests;

/// <summary>TechnicalTestsController (TEST-IT-001 … TEST-IT-044) trên MySQL thật.</summary>
[Collection(IntegrationTestCollection.Name)]
public class TechnicalTestsControllerIntegrationTests : IAsyncLifetime
{
    private const string BaseUrl = "/api/v1/technical-tests";
    private const int CompanyA = 100, CompanyB = 200;
    private const int EmployerA = 20, EmployerB = 30; // userId == employerId
    private const int CandidateC = 2, CandidateD = 3;
    private const int JobA = 10, JobA2 = 11;
    private const int AppC = 1, AppD = 2;
    private const int TestC = 900;

    private readonly HrApiFactory _factory;

    public TechnicalTestsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ───────────────────────── Helpers ─────────────────────────

    private static List<AssessmentQuestionDto> Questions(int count) => Enumerable.Range(1, count)
        .Select(i => new AssessmentQuestionDto
        {
            Id = i,
            Question = $"Câu hỏi số {i}?",
            Options = ["A", "B", "C", "D"],
            CorrectOptionIndex = i % 4,
            Explanation = $"Giải thích {i}",
            Category = "TECHNICAL",
            Difficulty = "Medium",
        }).ToList();

    private Task SeedActorsAsync() => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Company A");
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerA, employerId: EmployerA, companyId: CompanyA);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Company B");
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerB, employerId: EmployerB, companyId: CompanyB);
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateC, "Candidate C");
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateD, "Candidate D");
        db.Jobs.Add(TestDatabaseHelper.NewJob(JobA, CompanyA, EmployerA, "Job A"));
        db.Jobs.Add(TestDatabaseHelper.NewJob(JobA2, CompanyA, EmployerA, "Job A2"));
        // CV id == id ứng viên (đơn ứng tuyển bắt buộc gắn CV)
        db.CandidateCvs.Add(new CandidateCv { Id = CandidateC, CandidateId = CandidateC, CvTitle = "CV C", FileUrl = "/uploads/cvs/c.pdf", IsDefault = true });
        db.CandidateCvs.Add(new CandidateCv { Id = CandidateD, CandidateId = CandidateD, CvTitle = "CV D", FileUrl = "/uploads/cvs/d.pdf", IsDefault = true });
        await db.SaveChangesAsync();
    });

    private Task AddApplicationAsync(int id, int candidateId, ApplicationStatus status = ApplicationStatus.SCREENING) =>
        _factory.WithDbAsync(async db =>
        {
            db.Applications.Add(new HR.Domain.Entities.Application
            {
                Id = id,
                JobId = JobA,
                CandidateId = candidateId,
                CandidateCvId = candidateId,
                Status = status,
                AppliedAt = DateTime.Now,
            });
            await db.SaveChangesAsync();
        });

    private Task AddTemplateAsync(int jobId, int questionCount = 2) => _factory.WithDbAsync(async db =>
    {
        db.JobAssessmentTemplates.Add(new JobAssessmentTemplate
        {
            JobId = jobId,
            Title = "Đề mẫu",
            DurationMinutes = 30,
            PassingScore = 70,
            TotalQuestions = questionCount,
            QuestionsData = JsonSerializer.Serialize(Questions(questionCount)),
            IsActive = true,
        });
        await db.SaveChangesAsync();
    });

    private Task AddTestAsync(int id, int applicationId, TechnicalTestStatus status, DateTime? startTime = null,
        int questionCount = 4, int duration = 30, DateTime? createdAt = null, string? answersData = null, int score = 0) =>
        _factory.WithDbAsync(async db =>
        {
            db.TechnicalTests.Add(new TechnicalTest
            {
                Id = id,
                ApplicationId = applicationId,
                Title = "Bài test",
                DurationMinutes = duration,
                PassingScore = 70,
                TotalQuestions = questionCount,
                Status = status,
                StartTime = startTime,
                Score = score,
                QuestionsData = JsonSerializer.Serialize(Questions(questionCount)),
                AnswersData = answersData,
                CreatedAt = createdAt ?? DateTime.Now,
            });
            await db.SaveChangesAsync();
        });

    /// <summary>Tin A + đơn của ứng viên C + bài kiểm tra 900 ở trạng thái cho trước.</summary>
    private async Task SeedTestAsync(TechnicalTestStatus status, DateTime? startTime = null, int duration = 30)
    {
        await SeedActorsAsync();
        await AddApplicationAsync(AppC, CandidateC);
        await AddTestAsync(TestC, AppC, status, startTime, duration: duration);
    }

    private Task<HttpClient> ClientAsync(int userId) => _factory.CreateClientForUserAsync(userId);

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Success.Should().BeFalse();
        body.Error!.Code.Should().Be(code);
    }

    private static async Task<T> ReadDataAsync<T>(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<T>>();
        body!.Success.Should().BeTrue();
        return body.Data!;
    }

    private Task<TechnicalTest?> GetTestAsync(int id) =>
        _factory.WithDbAsync(db => db.TechnicalTests.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id));

    private static object SaveBody(int jobId, string title = "Đề Backend", int duration = 30) => new
    {
        jobId,
        title,
        description = "Mô tả",
        testType = "TECHNICAL",
        durationMinutes = duration,
        passingScore = 70,
        totalQuestions = 2,
        autoInviteOnApply = false,
        autoInviteOnScreening = true,
        questions = Questions(2),
    };

    /// <summary>Host phụ thay IAiService bằng bản giả; khởi động trước rồi mới reset + seed (host phụ chạy lại DataSeeder).</summary>
    private async Task<(WebApplicationFactory<Program> Host, IAiService Ai)> StartHostWithFakeAiAsync()
    {
        var ai = Substitute.For<IAiService>();
        ai.GenerateAssessmentQuestionsAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(1, 3).Select(i => new AssessmentQuestionItem
            {
                Id = 100 + i,
                Question = $"AI câu {i}",
                Options = ["A", "B", "C", "D"],
                CorrectOptionIndex = 1,
                Explanation = "AI",
                Category = "TECHNICAL",
            }).ToList());

        var host = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAiService>();
            services.AddSingleton(ai);
        }));
        host.CreateClient().Dispose();
        await _factory.ResetDatabaseAsync();
        return (host, ai);
    }

    private async Task<HttpClient> CreateClientOnAsync(WebApplicationFactory<Program> host, int userId)
    {
        var client = host.CreateClient();
        (await _factory.GetIdentityAsync(userId)).ApplyTo(client.DefaultRequestHeaders);
        return client;
    }

    private Task AddSubscriptionAsync(int companyId, SubscriptionPlan plan) => _factory.WithDbAsync(async db =>
    {
        db.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = companyId,
            PlanName = plan,
            AiScreening = plan != SubscriptionPlan.FREE,
            StartDate = DateTime.Today.AddDays(-1),
            EndDate = DateTime.Today.AddDays(30),
        });
        await db.SaveChangesAsync();
    });

    // ───────────────────────── POST /template ─────────────────────────

    // TEST-IT-001
    [Fact]
    public async Task SaveTemplate_NtdCongTy_TraVe200VaLuuDb()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/template", SaveBody(JobA));

        var dto = await ReadDataAsync<AssessmentTemplateDto>(response);
        dto.Id.Should().BeGreaterThan(0);
        dto.TotalQuestions.Should().Be(2);
        var templates = await _factory.WithDbAsync(db => db.JobAssessmentTemplates.AsNoTracking().ToListAsync());
        templates.Should().ContainSingle().Which.JobId.Should().Be(JobA);
    }

    // TEST-IT-002
    [Fact]
    public async Task SaveTemplate_LuuLanHai_CapNhatBanGhiCu()
    {
        await SeedActorsAsync();
        var client = await ClientAsync(EmployerA);
        var first = await ReadDataAsync<AssessmentTemplateDto>(await client.PostAsJsonAsync($"{BaseUrl}/template", SaveBody(JobA)));

        var second = await ReadDataAsync<AssessmentTemplateDto>(
            await client.PostAsJsonAsync($"{BaseUrl}/template", SaveBody(JobA, title: "Đề đã sửa")));

        second.Id.Should().Be(first.Id);
        var templates = await _factory.WithDbAsync(db => db.JobAssessmentTemplates.AsNoTracking().ToListAsync());
        templates.Should().ContainSingle().Which.Title.Should().Be("Đề đã sửa");
    }

    // TEST-IT-003
    [Fact]
    public async Task SaveTemplate_ChuaDangNhap_Tra401()
    {
        await SeedActorsAsync();

        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync($"{BaseUrl}/template", SaveBody(JobA));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // TEST-IT-004
    [Fact]
    public async Task SaveTemplate_UngVien_Tra403()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/template", SaveBody(JobA));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.JobAssessmentTemplates.CountAsync())).Should().Be(0);
    }

    // TEST-IT-005
    [Fact]
    public async Task SaveTemplate_NtdCongTyKhac_Tra403()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerB)).PostAsJsonAsync($"{BaseUrl}/template", SaveBody(JobA));

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.JobAssessmentTemplates.CountAsync())).Should().Be(0);
    }

    // TEST-IT-006
    [Fact]
    public async Task SaveTemplate_DuLieuSai_Tra400ValidationFailed()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/template", SaveBody(JobA, title: "", duration: 4));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Error!.Code.Should().Be("VALIDATION_FAILED");
        body.Error.Details!.Select(d => d.Field).Should().Contain(["DurationMinutes", "Title"]);
    }

    // TEST-IT-007
    [Fact]
    public async Task SaveTemplate_TinKhongTonTai_Tra404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/template", SaveBody(999999));

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
    }

    // ───────────────────────── GET /template/{jobId} ─────────────────────────

    // TEST-IT-008
    [Fact]
    public async Task GetTemplate_NtdCongTy_Tra200KemDapAn()
    {
        await SeedActorsAsync();
        await AddTemplateAsync(JobA, 2);

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}/template/{JobA}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var questions = doc.RootElement.GetProperty("data").GetProperty("questions").EnumerateArray().ToList();
        questions.Should().HaveCount(2);
        questions.Select(q => q.GetProperty("correctOptionIndex").GetInt32()).Should().Equal(1, 2);
    }

    // TEST-IT-009
    [Fact]
    public async Task GetTemplate_ChuaCoDe_Tra200DataNull()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}/template/{JobA2}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("success").GetBoolean().Should().BeTrue();
        doc.RootElement.GetProperty("data").ValueKind.Should().Be(JsonValueKind.Null);
    }

    // TEST-IT-010
    [Fact]
    public async Task GetTemplate_NtdCongTyKhac_Tra404()
    {
        await SeedActorsAsync();
        await AddTemplateAsync(JobA, 2);

        var response = await (await ClientAsync(EmployerB)).GetAsync($"{BaseUrl}/template/{JobA}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("JOB_NOT_FOUND").And.NotContain("Câu hỏi số");
    }

    // TEST-IT-011
    [Fact]
    public async Task GetTemplate_UngVien_Tra403()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/template/{JobA}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // TEST-IT-012
    [Fact]
    public async Task GetTemplate_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}/template/{JobA}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── POST /generate-questions ─────────────────────────

    // TEST-IT-013
    [Fact]
    public async Task GenerateAi_GoiPro_Tra200()
    {
        var (host, ai) = await StartHostWithFakeAiAsync();
        await using var hostScope = host;
        await SeedActorsAsync();
        await AddSubscriptionAsync(CompanyA, SubscriptionPlan.PRO);

        var response = await (await CreateClientOnAsync(host, EmployerA)).PostAsJsonAsync($"{BaseUrl}/generate-questions",
            new { jobId = JobA, testType = "TECHNICAL", totalQuestions = 5 });

        var data = await ReadDataAsync<List<AssessmentQuestionDto>>(response);
        data.Select(q => q.Id).Should().Equal(1, 2, 3);
        await ai.Received(1).GenerateAssessmentQuestionsAsync(JobA, "TECHNICAL", 5, Arg.Any<CancellationToken>());
    }

    // TEST-IT-014
    [Fact]
    public async Task GenerateAi_GoiFree_Tra403()
    {
        var (host, ai) = await StartHostWithFakeAiAsync();
        await using var hostScope = host;
        await SeedActorsAsync();

        var response = await (await CreateClientOnAsync(host, EmployerA)).PostAsJsonAsync($"{BaseUrl}/generate-questions",
            new { jobId = JobA, testType = "TECHNICAL", totalQuestions = 5 });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Error!.Message.Should().Contain("PRO");
        await ai.DidNotReceiveWithAnyArgs().GenerateAssessmentQuestionsAsync(default, default!, default, default);
    }

    // TEST-IT-015
    [Fact]
    public async Task GenerateAi_NtdCongTyKhac_Tra404()
    {
        await SeedActorsAsync();
        await AddSubscriptionAsync(CompanyB, SubscriptionPlan.PRO);

        var response = await (await ClientAsync(EmployerB)).PostAsJsonAsync($"{BaseUrl}/generate-questions",
            new { jobId = JobA, testType = "TECHNICAL", totalQuestions = 5 });

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
    }

    // TEST-IT-016
    [Fact]
    public async Task GenerateAi_UngVien_Tra403()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/generate-questions",
            new { jobId = JobA, testType = "TECHNICAL", totalQuestions = 5 });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ───────────────────────── POST /invite ─────────────────────────

    // TEST-IT-017
    [Fact]
    public async Task Invite_NtdCongTy_Tra200TaoBaiVaThongBao()
    {
        await SeedActorsAsync();
        await AddApplicationAsync(AppC, CandidateC);

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/invite", new { applicationId = AppC });

        var dto = await ReadDataAsync<TechnicalTestSummaryDto>(response);
        dto.Status.Should().Be("PENDING");
        (await _factory.WithDbAsync(db => db.TechnicalTests.CountAsync(t => t.ApplicationId == AppC))).Should().Be(1);
        (await _factory.WithDbAsync(db => db.Notifications.CountAsync(n =>
            n.UserId == CandidateC && n.NotificationType == NotificationType.ASSESSMENT_INVITE))).Should().Be(1);
    }

    // TEST-IT-018
    [Fact]
    public async Task Invite_DaCoBai_ResetBaiCu()
    {
        await SeedActorsAsync();
        await AddApplicationAsync(AppC, CandidateC);
        await AddTestAsync(TestC, AppC, TechnicalTestStatus.FAILED, DateTime.Now.AddHours(-1), answersData: "[]", score: 25);
        await _factory.WithDbAsync(async db =>
        {
            var t = await db.TechnicalTests.FirstAsync(x => x.Id == TestC);
            t.SubmittedAt = DateTime.Now.AddMinutes(-30);
            await db.SaveChangesAsync();
        });

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/invite", new { applicationId = AppC });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tests = await _factory.WithDbAsync(db => db.TechnicalTests.AsNoTracking().Where(t => t.ApplicationId == AppC).ToListAsync());
        var test = tests.Should().ContainSingle().Subject;
        test.Status.Should().Be(TechnicalTestStatus.PENDING);
        test.Score.Should().Be(0);
        test.StartTime.Should().BeNull();
        test.SubmittedAt.Should().BeNull();
        test.AnswersData.Should().BeNull();
    }

    // TEST-IT-019
    [Fact]
    public async Task Invite_NtdCongTyKhac_Tra404()
    {
        await SeedActorsAsync();
        await AddApplicationAsync(AppC, CandidateC);

        var response = await (await ClientAsync(EmployerB)).PostAsJsonAsync($"{BaseUrl}/invite", new { applicationId = AppC });

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.TechnicalTests.CountAsync())).Should().Be(0);
    }

    // TEST-IT-020
    [Fact]
    public async Task Invite_UngVien_Tra403()
    {
        await SeedActorsAsync();
        await AddApplicationAsync(AppC, CandidateC);

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/invite", new { applicationId = AppC });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.TechnicalTests.CountAsync())).Should().Be(0);
    }

    // TEST-IT-021
    [Fact]
    public async Task Invite_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync($"{BaseUrl}/invite", new { applicationId = AppC });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── GET /{id}/take ─────────────────────────

    // TEST-IT-022
    [Fact]
    public async Task Take_UngVienDuocGiao_Tra200KhongLoDapAn()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/{TestC}/take");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().Contain("Câu hỏi số 1");
        raw.Should().NotContain("correctOptionIndex").And.NotContain("explanation");
    }

    // TEST-IT-023
    [Fact]
    public async Task Take_UngVienKhac_Tra404()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(CandidateD)).GetAsync($"{BaseUrl}/{TestC}/take");

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "TEST_NOT_FOUND");
    }

    // TEST-IT-024
    [Fact]
    public async Task Take_Ntd_Tra404()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}/{TestC}/take");

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "TEST_NOT_FOUND");
    }

    // TEST-IT-025
    [Fact]
    public async Task Take_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}/{TestC}/take");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── POST /{id}/start ─────────────────────────

    // TEST-IT-026
    [Fact]
    public async Task Start_BaiPending_Tra200VaGhiStartTime()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/{TestC}/start", content: null);

        var dto = await ReadDataAsync<StartTestResultDto>(response);
        dto.ExpiresAt.Should().Be(dto.StartTime.AddMinutes(30));
        var test = await GetTestAsync(TestC);
        test!.Status.Should().Be(TechnicalTestStatus.IN_PROGRESS);
        test.StartTime.Should().NotBeNull();
    }

    // TEST-IT-027
    [Fact]
    public async Task Start_BaiDaCoKetQua_Tra400()
    {
        await SeedTestAsync(TechnicalTestStatus.PASSED, DateTime.Now.AddHours(-1));

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/{TestC}/start", content: null);

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "TEST_ALREADY_COMPLETED");
    }

    // TEST-IT-028
    [Fact]
    public async Task Start_QuaGio_Tra400VaChuyenExpired()
    {
        await SeedTestAsync(TechnicalTestStatus.IN_PROGRESS, DateTime.Now.AddMinutes(-40));

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/{TestC}/start", content: null);

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "TEST_TIME_EXPIRED");
        (await GetTestAsync(TestC))!.Status.Should().Be(TechnicalTestStatus.EXPIRED);
    }

    // TEST-IT-029
    [Fact]
    public async Task Start_NguoiKhac_Tra404()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(CandidateD)).PostAsync($"{BaseUrl}/{TestC}/start", content: null);

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "TEST_NOT_FOUND");
        var test = await GetTestAsync(TestC);
        test!.Status.Should().Be(TechnicalTestStatus.PENDING);
        test.StartTime.Should().BeNull();
    }

    // ───────────────────────── POST /{id}/submit ─────────────────────────

    /// <summary>Đáp án đúng của câu i (xem <see cref="Questions"/>): i % 4.</summary>
    private static object Answers(params (int QuestionId, int Selected)[] items) =>
        new { answers = items.Select(a => new { questionId = a.QuestionId, selectedOptionIndex = a.Selected }).ToList() };

    // TEST-IT-030
    [Fact]
    public async Task Submit_Dat_Tra200VaDonShortlisted()
    {
        await SeedTestAsync(TechnicalTestStatus.IN_PROGRESS, DateTime.Now.AddMinutes(-5));

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/{TestC}/submit",
            Answers((1, 1), (2, 2), (3, 3), (4, 0)));

        var dto = await ReadDataAsync<SubmitTestResultDto>(response);
        dto.IsPassed.Should().BeTrue();
        dto.ApplicationStatus.Should().Be("SHORTLISTED");
        (await GetTestAsync(TestC))!.Status.Should().Be(TechnicalTestStatus.PASSED);
        (await _factory.WithDbAsync(db => db.Applications.Where(a => a.Id == AppC).Select(a => a.Status).SingleAsync()))
            .Should().Be(ApplicationStatus.SHORTLISTED);
        var notified = await _factory.WithDbAsync(db => db.Notifications
            .Where(n => n.NotificationType == NotificationType.ASSESSMENT_RESULT).Select(n => n.UserId).ToListAsync());
        notified.Should().BeEquivalentTo([EmployerA, CandidateC]);
    }

    // TEST-IT-031
    [Fact]
    public async Task Submit_KhongDat_Tra200DonGiuNguyen()
    {
        await SeedTestAsync(TechnicalTestStatus.IN_PROGRESS, DateTime.Now.AddMinutes(-5));

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/{TestC}/submit",
            Answers((1, 1), (2, 0), (3, 0), (4, 1)));

        var dto = await ReadDataAsync<SubmitTestResultDto>(response);
        dto.IsPassed.Should().BeFalse();
        (await GetTestAsync(TestC))!.Status.Should().Be(TechnicalTestStatus.FAILED);
        (await _factory.WithDbAsync(db => db.Applications.Where(a => a.Id == AppC).Select(a => a.Status).SingleAsync()))
            .Should().Be(ApplicationStatus.SCREENING);
    }

    // TEST-IT-032
    [Fact]
    public async Task Submit_ChuaBatDau_Tra400()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/{TestC}/submit", Answers((1, 1)));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "TEST_NOT_STARTED");
        var test = await GetTestAsync(TestC);
        test!.Status.Should().Be(TechnicalTestStatus.PENDING);
        test.SubmittedAt.Should().BeNull();
    }

    // TEST-IT-033
    [Fact]
    public async Task Submit_DaNop_Tra400()
    {
        await SeedTestAsync(TechnicalTestStatus.PASSED, DateTime.Now.AddMinutes(-5));

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/{TestC}/submit", Answers((1, 1)));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "TEST_ALREADY_SUBMITTED");
    }

    // TEST-IT-034
    [Fact]
    public async Task Submit_QuaGio_Tra400VaChuyenExpired()
    {
        await SeedTestAsync(TechnicalTestStatus.IN_PROGRESS, DateTime.Now.AddMinutes(-33));

        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/{TestC}/submit",
            Answers((1, 1), (2, 2), (3, 3), (4, 0)));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "TEST_TIME_EXPIRED");
        var test = await GetTestAsync(TestC);
        test!.Status.Should().Be(TechnicalTestStatus.EXPIRED);
        test.Score.Should().Be(0);
    }

    // TEST-IT-035
    [Fact]
    public async Task Submit_NguoiKhac_Tra404()
    {
        await SeedTestAsync(TechnicalTestStatus.IN_PROGRESS, DateTime.Now.AddMinutes(-5));

        var response = await (await ClientAsync(CandidateD)).PostAsJsonAsync($"{BaseUrl}/{TestC}/submit", Answers((1, 1)));

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "TEST_NOT_FOUND");
        (await GetTestAsync(TestC))!.Status.Should().Be(TechnicalTestStatus.IN_PROGRESS);
    }

    // TEST-IT-036
    [Fact]
    public async Task Submit_TrungQuestionId_Tra200()
    {
        await SeedTestAsync(TechnicalTestStatus.IN_PROGRESS, DateTime.Now.AddMinutes(-5));

        // Câu 1 gửi 2 lần: lần đầu sai (0), lần cuối đúng (1) -> lấy đáp án cuối
        var response = await (await ClientAsync(CandidateC)).PostAsJsonAsync($"{BaseUrl}/{TestC}/submit",
            Answers((1, 0), (1, 1)));

        var dto = await ReadDataAsync<SubmitTestResultDto>(response);
        dto.CorrectCount.Should().Be(1);
    }

    // ───────────────────────── GET /{id}/result ─────────────────────────

    private async Task SeedSubmittedTestAsync()
    {
        await SeedActorsAsync();
        await AddApplicationAsync(AppC, CandidateC);
        var audit = JsonSerializer.Serialize(Questions(4).Select(q => new
        {
            questionId = q.Id,
            question = q.Question,
            correctOptionIndex = q.CorrectOptionIndex,
            candidateSelectedIndex = q.CorrectOptionIndex,
            isCorrect = true,
            explanation = q.Explanation,
        }));
        await AddTestAsync(TestC, AppC, TechnicalTestStatus.PASSED, DateTime.Now.AddMinutes(-20), answersData: audit, score: 100);
    }

    // TEST-IT-037
    [Fact]
    public async Task Result_UngVien_Tra200()
    {
        await SeedSubmittedTestAsync();

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/{TestC}/result");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var reviews = doc.RootElement.GetProperty("data").GetProperty("questionReviews").EnumerateArray().ToList();
        reviews.Should().HaveCount(4);
        reviews.Select(r => r.GetProperty("correctOptionIndex").GetInt32()).Should().Equal(1, 2, 3, 0);
    }

    // TEST-IT-038
    [Fact]
    public async Task Result_NtdCongTy_Tra200()
    {
        await SeedSubmittedTestAsync();

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}/{TestC}/result");

        var dto = await ReadDataAsync<TestDetailResultDto>(response);
        dto.TestId.Should().Be(TestC);
    }

    // TEST-IT-039
    [Fact]
    public async Task Result_NtdCongTyKhac_Tra404()
    {
        await SeedSubmittedTestAsync();

        var response = await (await ClientAsync(EmployerB)).GetAsync($"{BaseUrl}/{TestC}/result");

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "TEST_NOT_FOUND");
    }

    // TEST-IT-040
    [Fact]
    public async Task Result_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}/{TestC}/result");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── GET /by-job/{jobId} ─────────────────────────

    // TEST-IT-041
    [Fact]
    public async Task ByJob_NtdCongTy_Tra200()
    {
        await SeedActorsAsync();
        await AddApplicationAsync(AppC, CandidateC);
        await AddApplicationAsync(AppD, CandidateD);
        await AddTestAsync(TestC, AppC, TechnicalTestStatus.PENDING, createdAt: DateTime.Now.AddDays(-2));
        await AddTestAsync(TestC + 1, AppD, TechnicalTestStatus.PENDING, createdAt: DateTime.Now.AddDays(-1));

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}/by-job/{JobA}");

        var list = await ReadDataAsync<List<TechnicalTestSummaryDto>>(response);
        list.Select(t => t.Id).Should().Equal(TestC + 1, TestC);
    }

    // TEST-IT-042
    [Fact]
    public async Task ByJob_NtdCongTyKhac_Tra404()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(EmployerB)).GetAsync($"{BaseUrl}/by-job/{JobA}");

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
    }

    // TEST-IT-043
    [Fact]
    public async Task ByJob_UngVien_Tra403()
    {
        await SeedTestAsync(TechnicalTestStatus.PENDING);

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/by-job/{JobA}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // TEST-IT-044
    [Fact]
    public async Task ByJob_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}/by-job/{JobA}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
