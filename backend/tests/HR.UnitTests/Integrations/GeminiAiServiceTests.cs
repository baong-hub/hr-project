using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Settings;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Integrations;

/// <summary>
/// INTG-UT-001..019: GeminiAiService — engine dự phòng, chuỗi thử model (retry), không lộ API key, các tính năng AI.
/// Mọi lời gọi HTTP đi qua handler giả lập, không gọi Gemini thật.
/// </summary>
public class GeminiAiServiceTests : IDisposable
{
    private const string Model1 = "m1-model";
    private const string Model2 = "m2-model";
    private const string Model3 = "gemini-flash-lite-latest";

    private readonly ApplicationDbContext _context;
    private readonly FakeGeminiHandler _handler = new();
    private readonly CapturingLogger _logger = new();
    private readonly IIntegrationSettings _settings = Substitute.For<IIntegrationSettings>();
    private readonly Dictionary<string, string?> _config = new()
    {
        [SystemConfigKeys.GeminiApiKey] = "",   // "" (không null) => không lùi sang biến môi trường GEMINI_API_KEY
        [SystemConfigKeys.GeminiModel] = Model1,
        [SystemConfigKeys.GeminiFallbackModel] = Model2,
    };

    public GeminiAiServiceTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _settings.GetAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(_config.GetValueOrDefault(ci.ArgAt<string>(0))));
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private GeminiAiService CreateService()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(_handler, disposeHandler: false));
        return new GeminiAiService(_context, Substitute.For<IConfiguration>(), _logger, factory, _settings);
    }

    private void UseApiKey(string key = "TEST-KEY") => _config[SystemConfigKeys.GeminiApiKey] = key;

    private static HttpResponseMessage GeminiText(string text) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            candidates = new[] { new { content = new { parts = new[] { new { text } } } } }
        }), Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage Status(int code) => new((HttpStatusCode)code) { Content = new StringContent("{\"error\":\"x\"}") };

    private static string JdJson(string tag) =>
        JsonSerializer.Serialize(new { description = $"Mô tả {tag}", requirements = $"Yêu cầu {tag}", benefits = $"Phúc lợi {tag}" });

    private const string JdTitle = "Kỹ sư .NET";

    private static bool IsLocalJd(GenerateJdResult r) => r.Description.Contains(JdTitle) && r.SalaryReason != null && r.SalaryReason.Contains("Middle");

    // ===================== Engine dự phòng =====================

    private (Company company, Job job, Candidate candidate) SeedJobAndCandidate()
    {
        var company = new Company { Id = 1, Name = "Công ty A", IsVerified = true };
        var job = new Job
        {
            Id = 1, CompanyId = 1, EmployerId = 1, Title = "Lập trình viên .NET", Status = JobStatus.PUBLISHED,
            Description = "Phát triển API bằng C# .NET", Requirements = "C#, .NET, SQL, Docker", ExpiredAt = DateTime.Today.AddDays(30)
        };
        var user = new User { Id = 10, Username = "uv", Email = "uv@hr.vn", RoleId = 1, FullName = "Tài khoản UV" };
        var candidate = new Candidate { Id = 10, FullName = "Nguyễn Văn A", Objective = "Lập trình viên backend" };
        var skill = new Skill { Id = 1, SkillName = "C#" };
        _context.Companies.Add(company);
        _context.Jobs.Add(job);
        _context.Users.Add(user);
        _context.Candidates.Add(candidate);
        _context.Skills.Add(skill);
        _context.CandidateSkills.Add(new CandidateSkill { CandidateId = 10, SkillId = 1 });
        _context.SaveChanges();
        return (company, job, candidate);
    }

    [Fact]
    public async Task AnalyzeJobFit_KhongCoApiKey_DungEngineDuPhong()
    {
        SeedJobAndCandidate();

        var result = await CreateService().AnalyzeJobFitAsync(10, 1);

        _handler.Calls.Should().BeEmpty();
        result.Should().NotBeNull();
        result.MatchScore.Should().BeInRange(0, 100);
        result.Summary.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task AnalyzeJobFit_TinKhongTonTai_TraDiem50ChuaXacDinh()
    {
        SeedJobAndCandidate();
        UseApiKey();

        var result = await CreateService().AnalyzeJobFitAsync(10, 999);

        result.MatchScore.Should().Be(50);
        result.MatchLevel.Should().Be("Chưa xác định");
        _handler.Calls.Should().BeEmpty();
    }

    // ===================== Chuỗi thử model =====================

    [Fact]
    public async Task CallGemini_ModelDauTra429_ThuModelKeTiep()
    {
        UseApiKey();
        _handler.Respond = (model, _) => model == Model1 ? Status(429) : GeminiText(JdJson("model2"));

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model1, Model2);
        result.Description.Should().Be("Mô tả model2");
    }

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task CallGemini_Loi404Hoac5xx_ThuModelKeTiep(int status)
    {
        UseApiKey();
        _handler.Respond = (model, _) => model == Model1 ? Status(status) : GeminiText(JdJson("model2"));

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model1, Model2);
        result.Description.Should().Be("Mô tả model2");
    }

    [Theory]
    [InlineData("{\"candidates\":[]}")]
    [InlineData("{}")]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"\"}]}}]}")]
    [InlineData("{\"candidates\":[{\"finishReason\":\"MAX_TOKENS\"}]}")]
    public async Task CallGemini_PhanHoiRong_ThuModelKeTiep(string emptyBody)
    {
        UseApiKey();
        _handler.Respond = (model, _) => model == Model1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(emptyBody, Encoding.UTF8, "application/json") }
            : GeminiText(JdJson("model2"));

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model1, Model2);
        result.Description.Should().Be("Mô tả model2");
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    public async Task CallGemini_Loi400_401_403_DungNgayVaDuPhong(int status)
    {
        UseApiKey();
        _handler.Respond = (model, _) => model == Model1 ? Status(status) : GeminiText(JdJson("model2"));

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model1);
        IsLocalJd(result).Should().BeTrue("phải trả kết quả dự phòng nội bộ");
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    public async Task CallGemini_LoiMangHoacQuaThoiGian_ThuModelKeTiep(string failure)
    {
        UseApiKey();
        _handler.Respond = (model, _) =>
        {
            if (model != Model1) return GeminiText(JdJson("model2"));
            if (failure == "network") throw new HttpRequestException("Không kết nối được");
            throw new TaskCanceledException("Hết thời gian chờ");   // token người gọi chưa huỷ
        };

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model1, Model2);
        result.Description.Should().Be("Mô tả model2");
    }

    [Fact]
    public async Task CallGemini_NguoiGoiHuy_NemLaiOperationCanceled()
    {
        UseApiKey();
        using var cts = new CancellationTokenSource();
        _handler.Respond = (_, ct) =>
        {
            cts.Cancel();                        // người gọi huỷ trong lúc đang gọi
            ct.ThrowIfCancellationRequested();
            return GeminiText(JdJson("never"));
        };

        var act = () => CreateService().GenerateJobDescriptionAsync(JdTitle, null, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _handler.Calls.Should().Equal(Model1);
    }

    [Fact]
    public async Task CallGemini_TatCaModelLoi_TraKetQuaDuPhong()
    {
        UseApiKey();
        _handler.Respond = (_, _) => Status(503);

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model1, Model2, Model3);
        IsLocalJd(result).Should().BeTrue();
    }

    [Fact]
    public async Task CallGemini_CauHinhModelTrungNhau_KhongGoiLap()
    {
        UseApiKey();
        _config[SystemConfigKeys.GeminiModel] = Model3;
        _config[SystemConfigKeys.GeminiFallbackModel] = Model3;
        _handler.Respond = (_, _) => Status(503);

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model3);
        IsLocalJd(result).Should().BeTrue();
    }

    [Fact]
    public async Task CallGemini_CoLoi_KhongGhiApiKeyVaoLog()
    {
        UseApiKey("SECRET-KEY-123");
        _handler.Respond = (model, _) => model == Model1
            ? Status(500)
            : throw new HttpRequestException("Lỗi mạng");

        await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().HaveCount(3);
        _logger.Messages.Should().NotBeEmpty();
        _logger.Messages.Should().NotContain(m => m.Contains("SECRET-KEY-123"));
    }

    // ===================== Tính năng AI =====================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GenerateJobDescription_GeminiTraJson_DienDuTruong(bool wrappedInMarkdown)
    {
        UseApiKey();
        var json = JdJson("gemini");
        _handler.Respond = (_, _) => GeminiText(wrappedInMarkdown ? $"```json\n{json}\n```" : json);

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, "C#");

        result.Description.Should().Be("Mô tả gemini");
        result.Requirements.Should().Be("Yêu cầu gemini");
        result.Benefits.Should().Be("Phúc lợi gemini");
    }

    [Fact]
    public async Task GenerateJobDescription_GeminiTraNoiDungKhongPhaiJson_KhongNemLoi()
    {
        UseApiKey();
        _handler.Respond = (_, _) => GeminiText("Đây là một bản mô tả công việc viết tự do, không phải JSON.");

        var result = await CreateService().GenerateJobDescriptionAsync(JdTitle, null);

        _handler.Calls.Should().Equal(Model1);
        result.Description.Should().NotBeNullOrWhiteSpace();
        result.Requirements.Should().NotBeNullOrWhiteSpace();
        result.Benefits.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ChatWithAssistant_KhongCoApiKey_TraLoiDuPhongKhongRong()
    {
        var answer = await CreateService().ChatWithAssistantAsync(10, "Làm sao viết CV?");

        _handler.Calls.Should().BeEmpty();
        answer.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task GenerateInterviewQuestions_KhongCoApiKey_TraBoCauHoiTheoNhom()
    {
        SeedJobAndCandidate();

        var result = await CreateService().GenerateInterviewQuestionsAsync(1, 10);

        _handler.Calls.Should().BeEmpty();
        result.JobTitle.Should().Be("Lập trình viên .NET");
        result.CandidateName.Should().Be("Nguyễn Văn A");
        result.Categories.Should().NotBeEmpty();
        result.Categories.Should().OnlyContain(c => c.Questions.Count >= 1);
        result.Categories.SelectMany(c => c.Questions).Select(q => q.Difficulty)
            .Should().OnlyContain(d => d == "Easy" || d == "Medium" || d == "Hard");
    }

    // ===================== Gợi ý việc làm =====================

    private void SeedRecommendationData(bool withSkills)
    {
        _context.Companies.Add(new Company { Id = 1, Name = "Công ty A", IsVerified = true });
        _context.Users.Add(new User { Id = 10, Username = "uv", Email = "uv@hr.vn", RoleId = 1 });
        _context.Candidates.Add(new Candidate { Id = 10, FullName = "Nguyễn Văn A" });
        if (withSkills)
        {
            _context.Skills.Add(new Skill { Id = 1, SkillName = "Docker" });
            _context.CandidateSkills.Add(new CandidateSkill { CandidateId = 10, SkillId = 1 });
        }

        var future = DateTime.Today.AddDays(30);
        Job NewJob(int id, string title, JobStatus status, string requirements = "Giao tiếp tốt", DateTime? expiredAt = null, DateTime? deletedAt = null) => new()
        {
            Id = id, CompanyId = 1, EmployerId = 1, Title = title, Status = status, Requirements = requirements,
            Description = "Mô tả", ExpiredAt = expiredAt ?? future, DeletedAt = deletedAt, CreatedAt = DateTime.Now.AddMinutes(-id)
        };
        _context.Jobs.AddRange(
            NewJob(1, "Kỹ sư DevOps", JobStatus.PUBLISHED, "Thành thạo Docker"),
            NewJob(2, "Nhân viên kinh doanh", JobStatus.PUBLISHED),
            NewJob(3, "Kế toán", JobStatus.PUBLISHED),
            NewJob(4, "Tin đã đóng", JobStatus.CLOSED, "Docker"),
            NewJob(5, "Tin đã xoá", JobStatus.PUBLISHED, "Docker", deletedAt: DateTime.Now),
            NewJob(6, "Tin hết hạn", JobStatus.PUBLISHED, "Docker", expiredAt: DateTime.Today.AddDays(-1)));
        _context.SaveChanges();
    }

    [Fact]
    public async Task GetRecommendedJobs_ChiTraTinDangMo_SapXepTheoDiem()
    {
        SeedRecommendationData(withSkills: true);
        var service = CreateService();

        var all = await service.GetRecommendedJobsAsync(10, limit: 10);
        var limited = await service.GetRecommendedJobsAsync(10, limit: 2);

        all.Select(r => r.JobId).Should().BeEquivalentTo(new[] { 1, 2, 3 });
        all.Select(r => r.MatchScore).Should().BeInDescendingOrder();
        all.First().JobId.Should().Be(1, "tin khớp kỹ năng Docker phải có điểm cao nhất");
        limited.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetRecommendedJobs_UngVienChuaCoKyNang_KhongNemLoi()
    {
        SeedRecommendationData(withSkills: false);
        var service = CreateService();

        var withoutSkills = await service.GetRecommendedJobsAsync(10);
        var noProfile = await service.GetRecommendedJobsAsync(999);

        withoutSkills.Should().NotBeNull();
        withoutSkills.Count.Should().BeLessThanOrEqualTo(6);
        noProfile.Should().NotBeNull();
    }

    // ===================== Xếp hạng ứng viên =====================

    private void SeedRankingData()
    {
        _context.Companies.Add(new Company { Id = 1, Name = "Công ty A", IsVerified = true });
        _context.Jobs.AddRange(
            new Job { Id = 1, CompanyId = 1, EmployerId = 1, Title = "Fullstack", Status = JobStatus.PUBLISHED, Requirements = "C#, React, Docker", Description = "Dự án lớn", ExpiredAt = DateTime.Today.AddDays(30) },
            new Job { Id = 2, CompanyId = 1, EmployerId = 1, Title = "Tester", Status = JobStatus.PUBLISHED, Requirements = "Kiểm thử", Description = "QA", ExpiredAt = DateTime.Today.AddDays(30) },
            new Job { Id = 3, CompanyId = 1, EmployerId = 1, Title = "Tin trống", Status = JobStatus.PUBLISHED, Requirements = "C#", Description = "", ExpiredAt = DateTime.Today.AddDays(30) });
        _context.Skills.AddRange(new Skill { Id = 1, SkillName = "C#" }, new Skill { Id = 2, SkillName = "React" }, new Skill { Id = 3, SkillName = "Docker" });
        for (var id = 11; id <= 14; id++)
        {
            _context.Users.Add(new User { Id = id, Username = $"uv{id}", Email = $"uv{id}@hr.vn", RoleId = 1 });
            _context.Candidates.Add(new Candidate { Id = id, FullName = $"Ứng viên {id}" });
        }
        // 11: khớp 3 công nghệ, 12: khớp 1, 13: không khớp => điểm khác nhau
        _context.CandidateSkills.AddRange(
            new CandidateSkill { CandidateId = 11, SkillId = 1 }, new CandidateSkill { CandidateId = 11, SkillId = 2 }, new CandidateSkill { CandidateId = 11, SkillId = 3 },
            new CandidateSkill { CandidateId = 12, SkillId = 1 });
        _context.Applications.AddRange(
            new HR.Domain.Entities.Application { Id = 1, JobId = 1, CandidateId = 13, CandidateCvId = 1 },
            new HR.Domain.Entities.Application { Id = 2, JobId = 1, CandidateId = 11, CandidateCvId = 1 },
            new HR.Domain.Entities.Application { Id = 3, JobId = 1, CandidateId = 12, CandidateCvId = 1 },
            new HR.Domain.Entities.Application { Id = 4, JobId = 2, CandidateId = 14, CandidateCvId = 1 });
        _context.SaveChanges();
    }

    [Fact]
    public async Task RankCandidatesForJob_ChiXepHangUngVienCuaTin_HangLienTuc()
    {
        SeedRankingData();

        var result = await CreateService().RankCandidatesForJobAsync(1);

        result.Should().HaveCount(3);
        result.Select(r => r.CandidateId).Should().BeEquivalentTo(new[] { 11, 12, 13 });
        result.Select(r => r.Rank).Should().Equal(1, 2, 3);
        result.Select(r => r.MatchScore).Should().BeInDescendingOrder();
        result.First().CandidateId.Should().Be(11);
    }

    [Fact]
    public async Task RankCandidatesForJob_TinChuaCoHoSo_TraDanhSachRong()
    {
        SeedRankingData();
        UseApiKey();

        var result = await CreateService().RankCandidatesForJobAsync(3);

        result.Should().BeEmpty();
        _handler.Calls.Should().BeEmpty();
    }

    // ===================== Hỗ trợ =====================

    private sealed class FakeGeminiHandler : HttpMessageHandler
    {
        public ConcurrentQueue<string> CallQueue { get; } = new();
        public List<string> Calls => CallQueue.ToList();
        public Func<string, CancellationToken, HttpResponseMessage> Respond { get; set; } =
            (_, _) => throw new InvalidOperationException("Không được gọi HTTP trong ca này");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // URL dạng .../v1beta/models/{model}:generateContent?key=...
            var path = request.RequestUri!.AbsolutePath;
            var model = path[(path.IndexOf("/models/", StringComparison.Ordinal) + 8)..];
            model = model[..model.IndexOf(':')];
            CallQueue.Enqueue(model);
            return Task.FromResult(Respond(model, cancellationToken));
        }
    }

    private sealed class CapturingLogger : ILogger<GeminiAiService>
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = new StringBuilder(formatter(state, exception));
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
                foreach (var kv in values) text.Append(" | ").Append(kv.Key).Append('=').Append(kv.Value);
            if (exception != null) text.Append(" | ").Append(exception);
            Messages.Enqueue(text.ToString());
        }
    }
}
