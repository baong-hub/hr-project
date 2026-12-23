using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.TechnicalTests.Commands.SubmitTest;
using HR.Application.TechnicalTests.Models;
using HR.Application.TechnicalTests.Queries.GetAssessmentTemplateByJob;
using HR.Application.TechnicalTests.Queries.GetTestForCandidate;
using HR.Application.TechnicalTests.Queries.GetTestResult;
using HR.Application.TechnicalTests.Queries.GetTestsByJob;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using static HR.UnitTests.Interviews.InterviewTestData;

namespace HR.UnitTests.TechnicalTests;

/// <summary>Test các query của module Bài kiểm tra năng lực (đề mẫu, đề cho ứng viên, kết quả, danh sách theo tin).</summary>
public class TechnicalTestQueryHandlersTests : IDisposable
{
    private const int JobId = 5;
    private const int OtherJobId = 6;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public TechnicalTestQueryHandlersTests()
    {
        _context = CreateContext();
        SeedRecruitment(_context);
        ActAs(EmployerUserId); // mặc định: NTD của công ty đăng tin 5
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void ActAs(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
    }

    private static List<AssessmentQuestionDto> Questions(int count) =>
        Enumerable.Range(1, count).Select(i => new AssessmentQuestionDto
        {
            Id = i,
            Question = $"Câu hỏi {i}",
            Options = [$"A{i}", $"B{i}", $"C{i}", $"D{i}"],
            CorrectOptionIndex = i % 4,
            Explanation = $"Giải thích {i}",
            Category = "Chuyên môn",
            Difficulty = "Easy"
        }).ToList();

    private static string QuestionsJson(int count) => JsonSerializer.Serialize(Questions(count));

    private TechnicalTest AddTest(int id, int applicationId = AppId, string? questionsData = null, string? answersData = null,
        TechnicalTestStatus status = TechnicalTestStatus.PENDING, int totalQuestions = 0, DateTime? createdAt = null)
    {
        var test = new TechnicalTest
        {
            Id = id, ApplicationId = applicationId, Title = $"Bài test {id}", TestType = TechnicalTestType.CODING,
            DurationMinutes = 40, PassingScore = 60, TotalQuestions = totalQuestions, Status = status,
            QuestionsData = questionsData, AnswersData = answersData, CreatedAt = createdAt ?? DateTime.Now,
            Score = 80, CorrectAnswersCount = 4, Notes = "Ghi chú",
            StartTime = DateTime.Now.AddMinutes(-20), SubmittedAt = DateTime.Now.AddMinutes(-1)
        };
        _context.TechnicalTests.Add(test);
        _context.SaveChanges();
        return test;
    }

    // =====================================================================
    // GetAssessmentTemplateByJob
    // =====================================================================

    private GetAssessmentTemplateByJobQueryHandler TemplateHandler() => new(_context, _currentUser);

    private void AddTemplate(string questionsData, bool isActive = true)
    {
        _context.JobAssessmentTemplates.Add(new JobAssessmentTemplate
        {
            Id = 3, JobId = JobId, Title = "Đề .NET", Description = "Mô tả", TestType = TechnicalTestType.SYSTEM_DESIGN,
            DurationMinutes = 50, PassingScore = 65, TotalQuestions = 9, QuestionsData = questionsData,
            AutoInviteOnApply = true, AutoInviteOnScreening = false, IsActive = isActive
        });
        _context.SaveChanges();
    }

    [Fact]
    public async Task Template_TinKhongTonTai_NemNotFound()
    {
        var act = () => TemplateHandler().Handle(new GetAssessmentTemplateByJobQuery(12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Template_ChuaCoDe_TraVeNull()
    {
        var result = await TemplateHandler().Handle(new GetAssessmentTemplateByJobQuery(JobId), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().BeNull();
    }

    [Fact]
    public async Task Template_DeDaTat_TraVeNull()
    {
        AddTemplate(QuestionsJson(2), isActive: false);

        var result = await TemplateHandler().Handle(new GetAssessmentTemplateByJobQuery(JobId), CancellationToken.None);

        result.Data.Should().BeNull();
    }

    [Fact]
    public async Task Template_CoDe_TraVeDayDuVaDocJsonKhongPhanBietHoaThuong()
    {
        // JSON camelCase (kiểu frontend gửi) vẫn đọc được nhờ PropertyNameCaseInsensitive
        var camel = JsonSerializer.Serialize(Questions(2), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        AddTemplate(camel);

        var dto = (await TemplateHandler().Handle(new GetAssessmentTemplateByJobQuery(JobId), CancellationToken.None)).Data!;

        dto.Id.Should().Be(3);
        dto.JobId.Should().Be(JobId);
        dto.JobTitle.Should().Be("Senior .NET Developer");
        dto.Title.Should().Be("Đề .NET");
        dto.Description.Should().Be("Mô tả");
        dto.TestType.Should().Be("SYSTEM_DESIGN");
        dto.DurationMinutes.Should().Be(50);
        dto.PassingScore.Should().Be(65);
        dto.TotalQuestions.Should().Be(9);
        dto.AutoInviteOnApply.Should().BeTrue();
        dto.AutoInviteOnScreening.Should().BeFalse();
        dto.IsActive.Should().BeTrue();
        dto.Questions.Should().BeEquivalentTo(Questions(2));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{json-hong")]
    [InlineData("null")]
    public async Task Template_CauHoiRongHoacHong_TraVeDanhSachRong(string questionsData)
    {
        AddTemplate(questionsData);

        var dto = (await TemplateHandler().Handle(new GetAssessmentTemplateByJobQuery(JobId), CancellationToken.None)).Data!;

        dto.Questions.Should().BeEmpty();
    }

    // =====================================================================
    // GetTestForCandidate
    // =====================================================================

    private GetTestForCandidateQueryHandler TakeHandler() => new(_context, _currentUser);

    [Fact]
    public async Task Take_BaiKhongTonTai_NemNotFound()
    {
        ActAs(CandidateUserId);

        var act = () => TakeHandler().Handle(new GetTestForCandidateQuery(12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(OtherCandidateUserId)]
    [InlineData(EmployerUserId)] // NTD cũng không xem đề dạng làm bài
    public async Task Take_KhongPhaiUngVienDuocGiao_NemNotFound(int userId)
    {
        AddTest(1, questionsData: QuestionsJson(2));
        ActAs(userId);

        var act = () => TakeHandler().Handle(new GetTestForCandidateQuery(1), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Take_UngVien_NhanCauHoiKhongKemDapAnVaGiaiThich()
    {
        AddTest(1, questionsData: QuestionsJson(3), totalQuestions: 10, status: TechnicalTestStatus.IN_PROGRESS);
        ActAs(CandidateUserId);

        var dto = (await TakeHandler().Handle(new GetTestForCandidateQuery(1), CancellationToken.None)).Data!;

        dto.TestId.Should().Be(1);
        dto.ApplicationId.Should().Be(AppId);
        dto.JobTitle.Should().Be("Senior .NET Developer");
        dto.CompanyName.Should().Be("VNG Tech");
        dto.Title.Should().Be("Bài test 1");
        dto.TestType.Should().Be("CODING");
        dto.DurationMinutes.Should().Be(40);
        dto.PassingScore.Should().Be(60);
        dto.TotalQuestions.Should().Be(3); // theo số câu thực tế
        dto.Status.Should().Be("IN_PROGRESS");
        dto.StartTime.Should().NotBeNull();
        dto.ServerCurrentTime.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
        dto.Questions.Should().HaveCount(3);
        dto.Questions[0].Should().BeEquivalentTo(new CandidateQuestionDto
        {
            Id = 1, Question = "Câu hỏi 1", Options = ["A1", "B1", "C1", "D1"], Category = "Chuyên môn", Difficulty = "Easy"
        });

        // Bảo mật: chuỗi JSON trả về cho ứng viên không được lộ đáp án / giải thích
        var json = JsonSerializer.Serialize(dto);
        json.Should().NotContain("CorrectOptionIndex").And.NotContain("Explanation").And.NotContain("Giải thích");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{json-hong")]
    public async Task Take_KhongDocDuocCauHoi_TraVeRongVaTotalQuestionsDaLuu(string? questionsData)
    {
        AddTest(1, questionsData: questionsData, totalQuestions: 7);
        ActAs(StrangerUserId, isAdmin: true);

        var dto = (await TakeHandler().Handle(new GetTestForCandidateQuery(1), CancellationToken.None)).Data!;

        dto.Questions.Should().BeEmpty();
        dto.TotalQuestions.Should().Be(7);
    }

    // =====================================================================
    // GetTestResult
    // =====================================================================

    private GetTestResultQueryHandler ResultHandler() => new(_context, _currentUser);

    private static string Audit(params (int Id, int Correct, int Selected, bool IsCorrect, string? Explanation)[] items) =>
        JsonSerializer.Serialize(items.Select(i =>
            i.Explanation == null
                ? (object)new { questionId = i.Id, question = $"Câu hỏi {i.Id}", correctOptionIndex = i.Correct, candidateSelectedIndex = i.Selected, isCorrect = i.IsCorrect }
                : new { questionId = i.Id, question = $"Câu hỏi {i.Id}", correctOptionIndex = i.Correct, candidateSelectedIndex = i.Selected, isCorrect = i.IsCorrect, explanation = i.Explanation }));

    [Fact]
    public async Task Result_BaiKhongTonTai_NemNotFound()
    {
        ActAs(CandidateUserId);

        var act = () => ResultHandler().Handle(new GetTestResultQuery(12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(OtherEmployerUserId)]   // NTD công ty khác
    [InlineData(OtherCandidateUserId)]  // ứng viên khác
    [InlineData(0)]                     // chưa đăng nhập
    public async Task Result_KhongCoQuyen_NemNotFound(int userId)
    {
        AddTest(1);
        ActAs(userId);

        var act = () => ResultHandler().Handle(new GetTestResultQuery(1), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(CandidateUserId, false)] // chính ứng viên
    [InlineData(EmployerUserId, false)]  // NTD công ty đăng tin
    [InlineData(StrangerUserId, true)]   // Admin
    public async Task Result_NguoiCoQuyen_XemDuocKetQuaKemDapAn(int userId, bool isAdmin)
    {
        AddTest(1, questionsData: QuestionsJson(2), status: TechnicalTestStatus.PASSED, totalQuestions: 2,
            answersData: Audit((1, 1, 1, true, "Giải thích 1"), (2, 2, 0, false, null)));
        ActAs(userId, isAdmin);

        var dto = (await ResultHandler().Handle(new GetTestResultQuery(1), CancellationToken.None)).Data!;

        dto.TestId.Should().Be(1);
        dto.ApplicationId.Should().Be(AppId);
        dto.CandidateName.Should().Be("Le Van C");
        dto.CandidateEmail.Should().Be("candidate@example.com");
        dto.JobTitle.Should().Be("Senior .NET Developer");
        dto.Title.Should().Be("Bài test 1");
        dto.TestType.Should().Be("CODING");
        dto.DurationMinutes.Should().Be(40);
        dto.PassingScore.Should().Be(60);
        dto.Score.Should().Be(80);
        dto.TotalQuestions.Should().Be(2);
        dto.CorrectAnswersCount.Should().Be(4);
        dto.Status.Should().Be("PASSED");
        dto.StartTime.Should().NotBeNull();
        dto.SubmittedAt.Should().NotBeNull();

        dto.QuestionReviews.Should().HaveCount(2);
        dto.QuestionReviews[0].Should().BeEquivalentTo(new AssessmentQuestionReviewDto
        {
            Id = 1, Question = "Câu hỏi 1", Options = ["A1", "B1", "C1", "D1"], CorrectOptionIndex = 1,
            CandidateSelectedOptionIndex = 1, IsCorrect = true, Explanation = "Giải thích 1"
        });
        dto.QuestionReviews[1].IsCorrect.Should().BeFalse();
        dto.QuestionReviews[1].CandidateSelectedOptionIndex.Should().Be(0);
        dto.QuestionReviews[1].Explanation.Should().BeNull(); // bản ghi cũ không có trường explanation
    }

    [Fact]
    public async Task Result_CauHoiKhongConTrongDe_OptionsRong()
    {
        AddTest(1, questionsData: null, answersData: Audit((9, 0, 0, true, "x")));
        ActAs(CandidateUserId);

        var dto = (await ResultHandler().Handle(new GetTestResultQuery(1), CancellationToken.None)).Data!;

        dto.QuestionReviews.Should().ContainSingle().Which.Options.Should().BeEmpty();
    }

    [Fact]
    public async Task Result_QuestionsDataLaNull_OptionsRong()
    {
        AddTest(1, questionsData: "null", answersData: Audit((1, 0, 0, true, "x")));
        ActAs(CandidateUserId);

        var dto = (await ResultHandler().Handle(new GetTestResultQuery(1), CancellationToken.None)).Data!;

        dto.QuestionReviews.Should().ContainSingle().Which.Options.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]                          // chưa nộp bài
    [InlineData("{\"questionId\":1}")]          // không phải mảng
    [InlineData("[json-hong")]                  // JSON hỏng
    [InlineData("[{\"questionId\":1}]")]        // thiếu trường bắt buộc
    public async Task Result_AnswersDataKhongHopLe_KhongCoReviewNhungVanTraKetQua(string? answersData)
    {
        AddTest(1, questionsData: QuestionsJson(1), answersData: answersData);
        ActAs(CandidateUserId);

        var result = await ResultHandler().Handle(new GetTestResultQuery(1), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data!.QuestionReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task Result_SauKhiNopBaiThat_DocLaiDungAuditCuaSubmitHandler()
    {
        AddTest(1, questionsData: QuestionsJson(3), status: TechnicalTestStatus.IN_PROGRESS);
        ActAs(CandidateUserId);
        var submit = new SubmitTestCommandHandler(_context, Substitute.For<INotificationSender>(),
            Substitute.For<IEmailService>(), _currentUser);
        await submit.Handle(new SubmitTestCommand(1,
        [
            new() { QuestionId = 1, SelectedOptionIndex = 1 },  // đúng
            new() { QuestionId = 2, SelectedOptionIndex = 3 },  // sai
            new() { QuestionId = 3, SelectedOptionIndex = -1 }  // bỏ trống
        ]), CancellationToken.None);

        var dto = (await ResultHandler().Handle(new GetTestResultQuery(1), CancellationToken.None)).Data!;

        dto.CorrectAnswersCount.Should().Be(1);
        dto.Score.Should().Be(33);
        dto.QuestionReviews.Select(r => r.IsCorrect).Should().Equal(true, false, false);
        dto.QuestionReviews.Select(r => r.CandidateSelectedOptionIndex).Should().Equal(1, 3, -1);
        dto.QuestionReviews.Select(r => r.CorrectOptionIndex).Should().Equal(1, 2, 3);
        dto.QuestionReviews[2].Options.Should().Equal("A3", "B3", "C3", "D3");
        dto.QuestionReviews[2].Explanation.Should().Be("Giải thích 3");
    }

    // =====================================================================
    // GetTestsByJob
    // =====================================================================

    [Fact]
    public async Task ByJob_ChiLayBaiCuaTin_SapXepMoiNhatTruoc()
    {
        // Đơn thứ hai của cùng ứng viên vào tin 5 để có nhiều bài trong một tin
        _context.Applications.Add(new HR.Domain.Entities.Application { Id = 52, JobId = JobId, CandidateId = CandidateUserId });
        _context.SaveChanges();
        AddTest(1, AppId, createdAt: DateTime.Now.AddDays(-3));
        AddTest(2, 52, createdAt: DateTime.Now.AddDays(-1));
        AddTest(3, OtherAppId, createdAt: DateTime.Now); // tin 6, không lấy

        var result = await new GetTestsByJobQueryHandler(_context, _currentUser).Handle(new GetTestsByJobQuery(JobId), CancellationToken.None);

        result.Data!.Select(t => t.Id).Should().Equal(2, 1);
        var first = result.Data[1];
        first.ApplicationId.Should().Be(AppId);
        first.CandidateId.Should().Be(CandidateUserId);
        first.CandidateName.Should().Be("Le Van C");
        first.CandidateEmail.Should().Be("candidate@example.com");
        first.JobId.Should().Be(JobId);
        first.JobTitle.Should().Be("Senior .NET Developer");
        first.Title.Should().Be("Bài test 1");
        first.TestType.Should().Be("CODING");
        first.DurationMinutes.Should().Be(40);
        first.PassingScore.Should().Be(60);
        first.Score.Should().Be(80);
        first.CorrectAnswersCount.Should().Be(4);
        first.Status.Should().Be("PENDING");
        first.Notes.Should().Be("Ghi chú");
        first.StartTime.Should().NotBeNull();
        first.SubmittedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ByJob_TinChuaCoBai_TraVeRong()
    {
        ActAs(OtherEmployerUserId); // NTD công ty 2 xem tin 6 của mình

        var result = await new GetTestsByJobQueryHandler(_context, _currentUser).Handle(new GetTestsByJobQuery(OtherJobId), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task ByJob_Admin_XemDuocTinCuaMoiCongTy()
    {
        AddTest(3, OtherAppId);
        ActAs(StrangerUserId, isAdmin: true);

        var result = await new GetTestsByJobQueryHandler(_context, _currentUser).Handle(new GetTestsByJobQuery(OtherJobId), CancellationToken.None);

        result.Data!.Should().ContainSingle().Which.Id.Should().Be(3);
    }

    // ---------- Phân quyền theo công ty (lỗi cũ: NTD công ty khác đọc được đề kèm đáp án / danh sách ứng viên) ----------

    [Theory]
    [InlineData(OtherEmployerUserId)] // NTD công ty khác
    [InlineData(CandidateUserId)]     // ứng viên (không phải NTD)
    [InlineData(0)]                   // chưa đăng nhập
    public async Task Template_KhongPhaiNtdCuaCongTy_NemNotFoundKhongLoDapAn(int userId)
    {
        AddTemplate(QuestionsJson(2));
        ActAs(userId);

        var act = () => TemplateHandler().Handle(new GetAssessmentTemplateByJobQuery(JobId), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Template_Admin_XemDuocDeCuaMoiCongTy()
    {
        AddTemplate(QuestionsJson(2));
        ActAs(StrangerUserId, isAdmin: true);

        var result = await TemplateHandler().Handle(new GetAssessmentTemplateByJobQuery(JobId), CancellationToken.None);

        result.Data!.Questions.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(OtherEmployerUserId)]
    [InlineData(CandidateUserId)]
    [InlineData(0)]
    public async Task ByJob_KhongPhaiNtdCuaCongTy_NemNotFoundKhongLoUngVien(int userId)
    {
        AddTest(1);
        ActAs(userId);

        var act = () => new GetTestsByJobQueryHandler(_context, _currentUser).Handle(new GetTestsByJobQuery(JobId), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task ByJob_TinKhongTonTai_NemNotFound()
    {
        var act = () => new GetTestsByJobQueryHandler(_context, _currentUser).Handle(new GetTestsByJobQuery(12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    // TEST-UT-072
    [Fact]
    public async Task Take_Admin_XemDuocDeKhongKemDapAn()
    {
        AddTest(1, questionsData: QuestionsJson(3));
        ActAs(StrangerUserId, isAdmin: true);

        var dto = (await TakeHandler().Handle(new GetTestForCandidateQuery(1), CancellationToken.None)).Data!;

        dto.Questions.Should().HaveCount(3);
        var json = JsonSerializer.Serialize(dto);
        json.Should().NotContain("CorrectOptionIndex").And.NotContain("Explanation").And.NotContain("Giải thích");
    }
}
