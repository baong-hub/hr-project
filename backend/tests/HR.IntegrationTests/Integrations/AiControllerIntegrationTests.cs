using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Xunit;
using static HR.API.Controllers.AiController;

namespace HR.IntegrationTests.Integrations;

/// <summary>
/// /api/v1/ai/* trên API thật (không cấu hình Gemini key → engine dự phòng nội bộ).
/// Dữ liệu chung: công ty 100 (NTD user 10) có tin 50; công ty 200 (NTD user 11) có tin 60;
/// ứng viên 20, 21, 22 nộp vào tin 50; ứng viên 21 nộp thêm vào tin 60; ứng viên 23 chưa nộp đâu; Super Admin user 1.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class AiControllerIntegrationTests : IAsyncLifetime
{
    private const int AdminUserId = 1;
    private const int EmployerUserA = 10, EmployerA = 100, CompanyA = 100, JobA = 50;
    private const int EmployerUserB = 11, EmployerB = 200, CompanyB = 200, JobB = 60;
    private const int CandidateA = 20, CandidateB = 21, CandidateC = 22, CandidateNotApplied = 23;

    private readonly HrApiFactory _factory;

    public AiControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static CompanySubscription ProSubscription(int companyId) => new()
    {
        CompanyId = companyId,
        PlanName = SubscriptionPlan.PRO,
        MaxJobs = 10,
        MaxCvViews = 50,
        MaxRecruiters = 5,
        AiScreening = true,
        StartDate = DateTime.Now.AddDays(-1),
        EndDate = DateTime.Now.AddDays(30)
    };

    /// <summary>Seed dữ liệu chung; <paramref name="companyAPro"/> = công ty 100 có gói PRO (ngược lại FREE).</summary>
    private Task SeedAsync(bool companyAPro = true) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "admin@example.com", TestRoles.SuperAdmin);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "AI Corp");
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserA, EmployerA, CompanyA);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Other Corp");
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserB, EmployerB, CompanyB);
        foreach (var (id, name) in new[] { (CandidateA, "Ứng viên A"), (CandidateB, "Ứng viên B"), (CandidateC, "Ứng viên C"), (CandidateNotApplied, "Ứng viên D") })
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, id, name);
            db.CandidateCvs.Add(new CandidateCv { Id = id, CandidateId = id, CvTitle = $"CV {id}", FileUrl = $"http://localhost/{id}.pdf" });
        }
        if (companyAPro) db.CompanySubscriptions.Add(ProSubscription(CompanyA));

        db.Jobs.Add(TestDatabaseHelper.NewJob(JobA, CompanyA, EmployerA, "Senior Backend .NET"));
        db.Jobs.Add(TestDatabaseHelper.NewJob(JobB, CompanyB, EmployerB, "Kế toán tổng hợp"));
        await db.SaveChangesAsync();

        var appId = 1;
        foreach (var candidateId in new[] { CandidateA, CandidateB, CandidateC })
        {
            db.Applications.Add(new HR.Domain.Entities.Application { Id = appId++, JobId = JobA, CandidateId = candidateId, CandidateCvId = candidateId });
        }
        db.Applications.Add(new HR.Domain.Entities.Application { Id = appId, JobId = JobB, CandidateId = CandidateB, CandidateCvId = CandidateB });
        await db.SaveChangesAsync();
    });

    private Task<HttpClient> ClientAsync(int userId) => _factory.CreateClientForUserAsync(userId);

    private static async Task<JsonElement> ReadDataAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("success").GetBoolean().Should().BeTrue();
        return json.GetProperty("data");
    }

    private static async Task<string> ReadErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code;

    // ---------------- POST /api/v1/ai/analyze-job-fit ----------------

    // INTG-IT-001
    [Fact]
    public async Task AnalyzeJobFit_UngVienTuPhanTich_Tra200()
    {
        await SeedAsync();
        var client = await ClientAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/analyze-job-fit", new AnalyzeJobFitRequest { JobId = JobA });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await ReadDataAsync(response);
        data.GetProperty("matchScore").GetInt32().Should().BeInRange(0, 100);
        data.GetProperty("summary").GetString().Should().NotBeNullOrWhiteSpace();
    }

    // INTG-IT-002
    [Fact]
    public async Task AnalyzeJobFit_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient()
            .PostAsJsonAsync("/api/v1/ai/analyze-job-fit", new AnalyzeJobFitRequest { JobId = JobA });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // INTG-IT-003
    [Fact]
    public async Task AnalyzeJobFit_NtdPhanTichUngVienDaNop_Tra200()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/analyze-job-fit",
            new AnalyzeJobFitRequest { JobId = JobA, CandidateId = CandidateA });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadDataAsync(response)).GetProperty("matchScore").GetInt32().Should().BeInRange(0, 100);
    }

    // INTG-IT-004
    [Fact]
    public async Task AnalyzeJobFit_NtdPhanTichUngVienKhongLienQuan_Tra404()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        // Ứng viên chưa nộp vào tin của mình
        var notApplied = await client.PostAsJsonAsync("/api/v1/ai/analyze-job-fit",
            new AnalyzeJobFitRequest { JobId = JobA, CandidateId = CandidateNotApplied });
        // Tin của công ty khác (ứng viên B có nộp vào tin đó)
        var otherCompany = await client.PostAsJsonAsync("/api/v1/ai/analyze-job-fit",
            new AnalyzeJobFitRequest { JobId = JobB, CandidateId = CandidateB });

        notApplied.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorCodeAsync(notApplied)).Should().Be("NOT_FOUND");
        otherCompany.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorCodeAsync(otherCompany)).Should().Be("NOT_FOUND");
    }

    // INTG-IT-005
    [Fact]
    public async Task AnalyzeJobFit_UngVienXemNguoiKhac_Tra404()
    {
        await SeedAsync();
        var client = await ClientAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/analyze-job-fit",
            new AnalyzeJobFitRequest { JobId = JobA, CandidateId = CandidateB });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorCodeAsync(response)).Should().Be("NOT_FOUND");
    }

    // ---------------- POST /api/v1/ai/generate-jd ----------------

    // INTG-IT-006
    [Fact]
    public async Task GenerateJd_NtdHopLe_Tra200()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-jd", new GenerateJdRequest { Title = "Kỹ sư .NET", Keywords = "C#" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await ReadDataAsync(response);
        data.GetProperty("description").GetString().Should().NotBeNullOrWhiteSpace();
        data.GetProperty("requirements").GetString().Should().NotBeNullOrWhiteSpace();
        data.GetProperty("benefits").GetString().Should().NotBeNullOrWhiteSpace();
    }

    // INTG-IT-007
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GenerateJd_TieuDeRong_Tra400(string title)
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-jd", new GenerateJdRequest { Title = title });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadErrorCodeAsync(response)).Should().Be("INVALID_TITLE");
    }

    // INTG-IT-008
    [Fact]
    public async Task GenerateJd_UngVien_Tra403()
    {
        await SeedAsync();
        var client = await ClientAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-jd", new GenerateJdRequest { Title = "Kỹ sư .NET" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ---------------- POST /api/v1/ai/chat ----------------

    // INTG-IT-009
    [Fact]
    public async Task Chat_TinNhanHopLe_Tra200()
    {
        await SeedAsync();
        var client = await ClientAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/chat", new AiChatRequest { Message = "Làm sao viết CV?" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        // Hợp đồng thực tế: data = { reply: "<câu trả lời>" }
        (await ReadDataAsync(response)).GetProperty("reply").GetString().Should().NotBeNullOrWhiteSpace();
    }

    // INTG-IT-010
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Chat_TinNhanRong_Tra400(string message)
    {
        await SeedAsync();
        var client = await ClientAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/chat", new AiChatRequest { Message = message });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadErrorCodeAsync(response)).Should().Be("INVALID_MESSAGE");
    }

    // INTG-IT-011
    [Fact]
    public async Task Chat_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient()
            .PostAsJsonAsync("/api/v1/ai/chat", new AiChatRequest { Message = "Xin chào" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---------------- POST /api/v1/ai/generate-interview-questions ----------------

    // INTG-IT-012
    [Fact]
    public async Task GenerateInterviewQuestions_GoiProHopLe_Tra200()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-interview-questions",
            new GenerateInterviewQuestionsRequest { JobId = JobA, CandidateId = CandidateA });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadDataAsync(response)).GetProperty("categories").GetArrayLength().Should().BeGreaterThanOrEqualTo(1);
    }

    // INTG-IT-013
    [Fact]
    public async Task GenerateInterviewQuestions_JobIdKhongHopLe_Tra400()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-interview-questions",
            new GenerateInterviewQuestionsRequest { JobId = 0, CandidateId = CandidateA });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadErrorCodeAsync(response)).Should().Be("INVALID_JOB_ID");
    }

    // INTG-IT-014
    [Fact]
    public async Task GenerateInterviewQuestions_TinCongTyKhac_Tra404()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-interview-questions",
            new GenerateInterviewQuestionsRequest { JobId = JobB, CandidateId = CandidateB });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorCodeAsync(response)).Should().Be("JOB_NOT_FOUND");
    }

    // INTG-IT-015
    [Fact]
    public async Task GenerateInterviewQuestions_GoiFree_Tra403()
    {
        await SeedAsync(companyAPro: false);
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-interview-questions",
            new GenerateInterviewQuestionsRequest { JobId = JobA, CandidateId = CandidateA });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorCodeAsync(response)).Should().Be("FORBIDDEN");
    }

    // INTG-IT-016
    [Fact]
    public async Task GenerateInterviewQuestions_UngVienChuaNop_Tra404()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "AI Corp", verified: true);
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 100, companyId: 100);
            await TestDatabaseHelper.CreateCandidateAsync(db, userId: 20);
            db.CompanySubscriptions.Add(ProSubscription(100));
            db.Jobs.Add(new Job
            {
                Id = 50,
                CompanyId = 100,
                EmployerId = 100,
                Title = "Senior Backend",
                Description = "Desc",
                Requirements = "Req",
                City = "Hà Nội",
                Status = JobStatus.PUBLISHED,
                ExpiredAt = DateTime.Today.AddDays(30)
            });
            await db.SaveChangesAsync();
        });

        var client = await _factory.CreateClientForUserAsync(10);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-interview-questions", new GenerateInterviewQuestionsRequest
        {
            JobId = 50,
            CandidateId = 20
        });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        apiResult!.Success.Should().BeFalse();
        apiResult.Error!.Code.Should().Be("NOT_FOUND");
    }

    // INTG-IT-017
    [Fact]
    public async Task GenerateInterviewQuestions_Admin_BoQuaGoi_Tra200()
    {
        await SeedAsync();   // công ty 200 (tin 60) không có gói trả phí → FREE
        var client = await ClientAsync(AdminUserId);

        var response = await client.PostAsJsonAsync("/api/v1/ai/generate-interview-questions",
            new GenerateInterviewQuestionsRequest { JobId = JobB, CandidateId = CandidateB });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadDataAsync(response)).GetProperty("categories").GetArrayLength().Should().BeGreaterThanOrEqualTo(1);
    }

    // ---------------- GET /api/v1/ai/recommended-jobs ----------------

    private Task SeedManyJobsAsync() => _factory.WithDbAsync(async db =>
    {
        for (var i = 0; i < 10; i++)
        {
            db.Jobs.Add(TestDatabaseHelper.NewJob(70 + i, CompanyA, EmployerA, $"Tin mở {i}"));
        }
        db.Jobs.Add(TestDatabaseHelper.NewJob(90, CompanyA, EmployerA, "Tin đã đóng", JobStatus.CLOSED));
        db.Jobs.Add(TestDatabaseHelper.NewJob(91, CompanyA, EmployerA, "Tin chờ duyệt", JobStatus.PENDING_REVIEW));
        await db.SaveChangesAsync();
    });

    private static List<int> JobIds(JsonElement data) => data.EnumerateArray().Select(e => e.GetProperty("jobId").GetInt32()).ToList();

    // INTG-IT-018
    [Fact]
    public async Task GetRecommendedJobs_MacDinh_Tra200ToiDa6()
    {
        await SeedAsync();
        await SeedManyJobsAsync();
        var client = await ClientAsync(CandidateA);

        var response = await client.GetAsync("/api/v1/ai/recommended-jobs");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var ids = JobIds(await ReadDataAsync(response));
        ids.Should().NotBeEmpty().And.HaveCountLessThanOrEqualTo(6);
        ids.Should().NotContain(new[] { 90, 91 }); // chỉ tin PUBLISHED
    }

    // INTG-IT-019
    [Fact]
    public async Task GetRecommendedJobs_LimitNgoaiKhoang_BiChanVeKhoangHopLe()
    {
        await SeedAsync();
        await SeedManyJobsAsync();
        var client = await ClientAsync(CandidateA);

        var big = await client.GetAsync("/api/v1/ai/recommended-jobs?limit=1000");
        var zero = await client.GetAsync("/api/v1/ai/recommended-jobs?limit=0");
        var negative = await client.GetAsync("/api/v1/ai/recommended-jobs?limit=-1");

        big.StatusCode.Should().Be(HttpStatusCode.OK);
        JobIds(await ReadDataAsync(big)).Should().HaveCountLessThanOrEqualTo(50);
        // limit ≤ 0: chưa chốt "hiểu là mặc định 6" (mục 9); hiện chỉ khẳng định không lỗi và không vượt mặc định
        zero.StatusCode.Should().Be(HttpStatusCode.OK);
        JobIds(await ReadDataAsync(zero)).Should().HaveCountLessThanOrEqualTo(6);
        negative.StatusCode.Should().Be(HttpStatusCode.OK);
        JobIds(await ReadDataAsync(negative)).Should().HaveCountLessThanOrEqualTo(6);
    }

    // INTG-IT-020
    [Fact]
    public async Task GetRecommendedJobs_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/ai/recommended-jobs");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---------------- POST /api/v1/ai/rank-candidates ----------------

    // INTG-IT-021
    [Fact]
    public async Task RankCandidates_GoiPro_Tra200XepHang()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/rank-candidates", new RankCandidatesRequest { JobId = JobA });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var items = (await ReadDataAsync(response)).EnumerateArray().ToList();
        items.Should().HaveCount(3);
        items.Select(i => i.GetProperty("rank").GetInt32()).Should().BeEquivalentTo(new[] { 1, 2, 3 });
        items.Select(i => i.GetProperty("candidateId").GetInt32()).Should().BeEquivalentTo(new[] { CandidateA, CandidateB, CandidateC });
    }

    // INTG-IT-022
    [Fact]
    public async Task RankCandidates_GoiFree_Tra403()
    {
        await SeedAsync(companyAPro: false);
        var client = await ClientAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/ai/rank-candidates", new RankCandidatesRequest { JobId = JobA });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorCodeAsync(response)).Should().Be("FORBIDDEN");
    }

    // INTG-IT-023
    [Fact]
    public async Task RankCandidates_TinKhongThuocCongTy_Tra404()
    {
        await SeedAsync();
        var client = await ClientAsync(EmployerUserA);

        var otherCompany = await client.PostAsJsonAsync("/api/v1/ai/rank-candidates", new RankCandidatesRequest { JobId = JobB });
        var invalidId = await client.PostAsJsonAsync("/api/v1/ai/rank-candidates", new RankCandidatesRequest { JobId = 0 });

        otherCompany.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorCodeAsync(otherCompany)).Should().Be("JOB_NOT_FOUND");
        invalidId.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadErrorCodeAsync(invalidId)).Should().Be("INVALID_JOB_ID");
    }
}
