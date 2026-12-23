using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.TechnicalTests.Commands.GenerateAiQuestions;
using HR.Application.TechnicalTests.Commands.InviteCandidateTest;
using HR.Application.TechnicalTests.Commands.SaveAssessmentTemplate;
using HR.Application.TechnicalTests.Commands.StartTest;
using HR.Application.TechnicalTests.Commands.SubmitTest;
using HR.Application.TechnicalTests.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.UnitTests.Interviews;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using static HR.UnitTests.Interviews.InterviewTestData;

namespace HR.UnitTests.TechnicalTests;

/// <summary>
/// Test các command của module Bài kiểm tra năng lực: sinh đề bằng AI, lưu đề mẫu, mời làm bài, bắt đầu và nộp bài.
/// Dữ liệu nền dùng chung <see cref="InterviewTestData"/>: tin 5 của công ty 1 (NTD user 100), ứng viên 200 nộp đơn 50.
/// </summary>
public class TechnicalTestCommandHandlersTests : IDisposable
{
    private const int JobId = 5;
    private const int OtherJobId = 6;
    private const int TestId = 900;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly INotificationSender _notifications = Substitute.For<INotificationSender>();
    private readonly IEmailService _email = Substitute.For<IEmailService>();
    private readonly IAiService _ai = Substitute.For<IAiService>();

    public TechnicalTestCommandHandlersTests()
    {
        _context = CreateContext();
        SeedRecruitment(_context, ApplicationStatus.SCREENING);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // ---------- Helpers ----------

    private void ActAs(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
    }

    /// <summary>Bộ câu hỏi mẫu: câu i có đáp án đúng là phương án (i % 4).</summary>
    private static List<AssessmentQuestionDto> Questions(int count) =>
        Enumerable.Range(1, count).Select(i => new AssessmentQuestionDto
        {
            Id = i,
            Question = $"Câu hỏi {i}",
            Options = ["A", "B", "C", "D"],
            CorrectOptionIndex = i % 4,
            Explanation = $"Giải thích {i}",
            Category = "Chuyên môn"
        }).ToList();

    private static string QuestionsJson(int count) => JsonSerializer.Serialize(Questions(count));

    private TechnicalTest AddTest(
        TechnicalTestStatus status = TechnicalTestStatus.PENDING,
        string? questionsData = null,
        DateTime? startTime = null,
        int duration = 30,
        int passingScore = 70,
        int totalQuestions = 0,
        int applicationId = AppId)
    {
        var test = new TechnicalTest
        {
            Id = TestId, ApplicationId = applicationId, Title = "Bài test .NET", Status = status,
            QuestionsData = questionsData, StartTime = startTime, DurationMinutes = duration,
            PassingScore = passingScore, TotalQuestions = totalQuestions, CreatedAt = DateTime.Now.AddDays(-1)
        };
        _context.TechnicalTests.Add(test);
        _context.SaveChanges();
        return test;
    }

    private void AddSubscription(SubscriptionPlan plan, int daysLeft = 30)
    {
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = plan,
            StartDate = DateTime.Today.AddDays(-60), EndDate = DateTime.Today.AddDays(daysLeft)
        });
        _context.SaveChanges();
    }

    private void AddTemplate(string questionsData, bool isActive = true, int totalQuestions = 10,
        int duration = 45, int passingScore = 60, TechnicalTestType type = TechnicalTestType.LOGIC, string title = "Đề Logic")
    {
        _context.JobAssessmentTemplates.Add(new JobAssessmentTemplate
        {
            Id = 1, JobId = JobId, Title = title, TestType = type, DurationMinutes = duration, PassingScore = passingScore,
            TotalQuestions = totalQuestions, QuestionsData = questionsData, IsActive = isActive
        });
        _context.SaveChanges();
    }

    private GenerateAiQuestionsCommandHandler GenerateHandler() => new(_context, _ai, _currentUser);
    private SaveAssessmentTemplateCommandHandler SaveHandler() => new(_context, _currentUser);
    private InviteCandidateTestCommandHandler InviteHandler() => new(_context, _notifications, _email, _currentUser);
    private StartTestCommandHandler StartHandler() => new(_context, _currentUser);
    private SubmitTestCommandHandler SubmitHandler() => new(_context, _notifications, _email, _currentUser);

    // =====================================================================
    // GenerateAiQuestions
    // =====================================================================

    private void SetupAi(int returned)
    {
        var items = Enumerable.Range(1, returned).Select(i => new AssessmentQuestionItem
        {
            Id = 100 + i,
            Question = $"AI câu {i}",
            Options = ["A", "B", "C", "D"],
            CorrectOptionIndex = 2,
            Explanation = "Vì vậy",
            Category = i == 1 ? "OOP" : null,
            Difficulty = "Hard"
        }).ToList();
        _ai.GenerateAssessmentQuestionsAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(items);
    }

    [Fact]
    public async Task GenerateAi_TinKhongTonTai_NemNotFound()
    {
        ActAs(EmployerUserId);

        var act = () => GenerateHandler().Handle(new GenerateAiQuestionsCommand(12345, "TECHNICAL", 10), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task GenerateAi_NtdCongTyKhac_NemNotFoundVaKhongGoiAi()
    {
        ActAs(OtherEmployerUserId);
        AddSubscription(SubscriptionPlan.PRO);

        var act = () => GenerateHandler().Handle(new GenerateAiQuestionsCommand(JobId, "TECHNICAL", 10), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
        await _ai.DidNotReceiveWithAnyArgs().GenerateAssessmentQuestionsAsync(default, default!, default, default);
    }

    [Fact]
    public async Task GenerateAi_GoiFree_NemForbiddenVaKhongGoiAi()
    {
        ActAs(EmployerUserId);

        var act = () => GenerateHandler().Handle(new GenerateAiQuestionsCommand(JobId, "TECHNICAL", 10), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>().WithMessage("*PRO*");
        await _ai.DidNotReceiveWithAnyArgs().GenerateAssessmentQuestionsAsync(default, default!, default, default);
    }

    [Fact]
    public async Task GenerateAi_GoiProDaHetHan_TinhNhuGoiFree_NemForbidden()
    {
        ActAs(EmployerUserId);
        AddSubscription(SubscriptionPlan.PRO, daysLeft: -1);

        var act = () => GenerateHandler().Handle(new GenerateAiQuestionsCommand(JobId, "TECHNICAL", 10), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task GenerateAi_NtdGoiPro_MapCauHoiDanhSoLaiVaDungLoaiDeLamCategoryMacDinh()
    {
        ActAs(EmployerUserId);
        AddSubscription(SubscriptionPlan.PRO);
        SetupAi(3);

        var result = await GenerateHandler().Handle(new GenerateAiQuestionsCommand(JobId, "LOGIC", 8), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().HaveCount(3);
        result.Data!.Select(q => q.Id).Should().Equal(1, 2, 3); // đánh số lại, bỏ Id của AI
        result.Data[0].Category.Should().Be("OOP");
        result.Data[1].Category.Should().Be("LOGIC");
        result.Data[0].Question.Should().Be("AI câu 1");
        result.Data[0].Options.Should().Equal("A", "B", "C", "D");
        result.Data[0].CorrectOptionIndex.Should().Be(2);
        result.Data[0].Explanation.Should().Be("Vì vậy");
        result.Data[0].Difficulty.Should().Be("Hard");
        await _ai.Received(1).GenerateAssessmentQuestionsAsync(JobId, "LOGIC", 8, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, 10)]   // không truyền -> mặc định 10
    [InlineData(-3, 10)]
    [InlineData(2, 5)]    // tối thiểu 5
    [InlineData(25, 25)]
    [InlineData(100, 25)] // tối đa 25
    public async Task GenerateAi_Admin_BoQuaKiemTraGoi_VaGioiHanSoCauTu5Den25(int requested, int expected)
    {
        ActAs(StrangerUserId, isAdmin: true);
        SetupAi(1);

        await GenerateHandler().Handle(new GenerateAiQuestionsCommand(JobId, "  ", requested), CancellationToken.None);

        await _ai.Received(1).GenerateAssessmentQuestionsAsync(JobId, "TECHNICAL", expected, Arg.Any<CancellationToken>());
    }

    // =====================================================================
    // SaveAssessmentTemplate
    // =====================================================================

    private static SaveAssessmentTemplateCommand SaveCommand(
        string title = "Đề .NET", string testType = "CODING", int duration = 60, int passing = 80,
        int totalQuestions = 0, List<AssessmentQuestionDto>? questions = null, int jobId = JobId) =>
        new(jobId, title, "Mô tả", testType, duration, passing, totalQuestions, true, false, questions!);

    [Fact]
    public async Task SaveTemplate_TinKhongTonTai_NemNotFound()
    {
        ActAs(EmployerUserId);

        var act = () => SaveHandler().Handle(SaveCommand(jobId: 12345, questions: Questions(1)), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(OtherEmployerUserId)] // NTD công ty khác
    [InlineData(CandidateUserId)]     // không phải NTD
    public async Task SaveTemplate_KhongPhaiNtdCuaCongTy_NemForbidden(int userId)
    {
        ActAs(userId);

        var act = () => SaveHandler().Handle(SaveCommand(questions: Questions(1)), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        (await _context.JobAssessmentTemplates.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveTemplate_NtdTaoMoi_LuuDayDuVaTraVeDto()
    {
        ActAs(EmployerUserId);
        var questions = Questions(3);

        var result = await SaveHandler().Handle(SaveCommand(testType: "coding", questions: questions), CancellationToken.None);

        result.Success.Should().BeTrue();
        var dto = result.Data!;
        dto.Id.Should().BeGreaterThan(0);
        dto.JobId.Should().Be(JobId);
        dto.JobTitle.Should().Be("Senior .NET Developer");
        dto.Title.Should().Be("Đề .NET");
        dto.Description.Should().Be("Mô tả");
        dto.TestType.Should().Be("CODING"); // không phân biệt hoa thường
        dto.DurationMinutes.Should().Be(60);
        dto.PassingScore.Should().Be(80);
        dto.TotalQuestions.Should().Be(3); // lấy theo số câu thực tế
        dto.AutoInviteOnApply.Should().BeTrue();
        dto.AutoInviteOnScreening.Should().BeFalse();
        dto.IsActive.Should().BeTrue();
        dto.Questions.Should().BeSameAs(questions);

        var saved = await _context.JobAssessmentTemplates.SingleAsync();
        saved.CreatedBy.Should().Be(EmployerUserId);
        JsonSerializer.Deserialize<List<AssessmentQuestionDto>>(saved.QuestionsData)!
            .Select(q => q.Question).Should().Equal("Câu hỏi 1", "Câu hỏi 2", "Câu hỏi 3");
    }

    [Fact]
    public async Task SaveTemplate_AdminTaoMoiVoiGiaTriTrong_DungMacDinh()
    {
        ActAs(StrangerUserId, isAdmin: true);

        var result = await SaveHandler().Handle(
            SaveCommand(title: " ", testType: "KHONG_CO", duration: 0, passing: 0, questions: []), CancellationToken.None);

        var dto = result.Data!;
        dto.Title.Should().Be("Đánh Giá Năng Lực - Senior .NET Developer");
        dto.TestType.Should().Be("TECHNICAL");
        dto.DurationMinutes.Should().Be(30);
        dto.PassingScore.Should().Be(70);
        dto.TotalQuestions.Should().Be(10); // 0 câu -> mặc định 10
        dto.Questions.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveTemplate_QuestionsNull_DungTotalQuestionsTrongRequestVaLuuMangRong()
    {
        ActAs(EmployerUserId);

        var result = await SaveHandler().Handle(SaveCommand(totalQuestions: 7, questions: null), CancellationToken.None);

        result.Data!.TotalQuestions.Should().Be(7);
        result.Data.Questions.Should().BeEmpty();
        (await _context.JobAssessmentTemplates.SingleAsync()).QuestionsData.Should().Be("[]");
    }

    [Fact]
    public async Task SaveTemplate_DaCoDe_CapNhatTrenBanGhiCu()
    {
        ActAs(EmployerUserId);
        AddTemplate("[]", totalQuestions: 8, title: "Đề cũ");

        var result = await SaveHandler().Handle(
            SaveCommand(title: "", testType: "ENGLISH", duration: 0, passing: 0, totalQuestions: 0, questions: null),
            CancellationToken.None);

        var dto = result.Data!;
        dto.Id.Should().Be(1);
        dto.Title.Should().Be("Đề cũ");          // tiêu đề trống -> giữ tiêu đề cũ
        dto.TestType.Should().Be("ENGLISH");
        dto.DurationMinutes.Should().Be(30);
        dto.PassingScore.Should().Be(70);
        dto.TotalQuestions.Should().Be(8);        // không có câu hỏi -> giữ số câu cũ
        dto.Description.Should().Be("Mô tả");
        dto.AutoInviteOnApply.Should().BeTrue();
        dto.AutoInviteOnScreening.Should().BeFalse();

        var saved = await _context.JobAssessmentTemplates.SingleAsync();
        saved.UpdatedBy.Should().Be(EmployerUserId);
        saved.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task SaveTemplate_DaCoDe_CoTieuDeVaCauHoiMoi_GhiDe()
    {
        ActAs(EmployerUserId);
        AddTemplate(QuestionsJson(5), totalQuestions: 5);

        var result = await SaveHandler().Handle(SaveCommand(title: "Đề mới", duration: 90, passing: 50, questions: Questions(2)),
            CancellationToken.None);

        result.Data!.Title.Should().Be("Đề mới");
        result.Data.DurationMinutes.Should().Be(90);
        result.Data.PassingScore.Should().Be(50);
        result.Data.TotalQuestions.Should().Be(2);
        (await _context.JobAssessmentTemplates.CountAsync()).Should().Be(1);
    }

    // ---------- Validator ----------

    [Fact]
    public void SaveTemplateValidator_DuLieuHopLe_Pass()
    {
        new SaveAssessmentTemplateValidator().Validate(SaveCommand(questions: Questions(1))).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(5, 10, true)]
    [InlineData(300, 100, true)]
    [InlineData(4, 70, false)]
    [InlineData(301, 70, false)]
    [InlineData(30, 9, false)]
    [InlineData(30, 101, false)]
    public void SaveTemplateValidator_KiemTraBienThoiGianVaDiemDat(int duration, int passing, bool valid)
    {
        new SaveAssessmentTemplateValidator()
            .Validate(SaveCommand(duration: duration, passing: passing, questions: []))
            .IsValid.Should().Be(valid);
    }

    [Fact]
    public void SaveTemplateValidator_ThieuJobTieuDeVaCauHoi_BaoDuLoi()
    {
        var result = new SaveAssessmentTemplateValidator().Validate(SaveCommand(jobId: 0, title: "", questions: null));

        result.Errors.Select(e => e.PropertyName).Should().BeEquivalentTo(["JobId", "Title", "Questions"]);
    }

    // =====================================================================
    // InviteCandidateTest
    // =====================================================================

    [Fact]
    public async Task Invite_DonKhongTonTai_NemNotFound()
    {
        ActAs(EmployerUserId);

        var act = () => InviteHandler().Handle(new InviteCandidateTestCommand(12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Invite_NtdCongTyKhac_NemNotFoundVaKhongTaoBai()
    {
        ActAs(OtherEmployerUserId);

        var act = () => InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
        (await _context.TechnicalTests.CountAsync()).Should().Be(0);
        await _notifications.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task Invite_ChuaCoDeMau_TaoBaiVoiCauHoiMacDinhVaGuiThongBaoEmail()
    {
        ActAs(EmployerUserId);

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        var dto = result.Data!;
        dto.Id.Should().BeGreaterThan(0);
        dto.ApplicationId.Should().Be(AppId);
        dto.CandidateId.Should().Be(CandidateUserId);
        dto.CandidateName.Should().Be("Le Van C");
        dto.CandidateEmail.Should().Be("candidate@example.com");
        dto.JobId.Should().Be(JobId);
        dto.JobTitle.Should().Be("Senior .NET Developer");
        dto.Title.Should().Be("Bài Test Năng Lực - Senior .NET Developer");
        dto.TestType.Should().Be("TECHNICAL");
        dto.DurationMinutes.Should().Be(30);
        dto.PassingScore.Should().Be(70);
        dto.TotalQuestions.Should().Be(2);
        dto.Status.Should().Be("PENDING");
        dto.Score.Should().Be(0);

        var saved = await _context.TechnicalTests.SingleAsync();
        var questions = JsonSerializer.Deserialize<List<AssessmentQuestionDto>>(saved.QuestionsData!)!;
        questions.Should().HaveCount(2);
        questions[0].Question.Should().Contain("Senior .NET Developer");

        await _notifications.Received(1).SendNotificationAsync(
            CandidateUserId,
            Arg.Is<string>(t => t.Contains("Bài Test Năng Lực")),
            Arg.Is<string>(m => m.Contains("VNG Tech") && m.Contains("30 phút")),
            NotificationType.ASSESSMENT_INVITE,
            $"/candidate/assessment/{dto.Id}",
            Arg.Any<CancellationToken>());
        await _email.Received(1).SendAssessmentInvitationAsync(
            "candidate@example.com", "Le Van C", "Senior .NET Developer", "VNG Tech",
            dto.Title, "TECHNICAL", 30, 70, dto.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Invite_CoDeMau_DungCauHoiCuaDe_RequestGhiDeThoiGianVaDiemDat()
    {
        ActAs(EmployerUserId);
        AddTemplate(QuestionsJson(3), totalQuestions: 10);

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId, DurationMinutes: 20, PassingScore: 85),
            CancellationToken.None);

        var dto = result.Data!;
        dto.Title.Should().Be("Đề Logic");
        dto.TestType.Should().Be("LOGIC");
        dto.DurationMinutes.Should().Be(20);
        dto.PassingScore.Should().Be(85);
        dto.TotalQuestions.Should().Be(3); // số câu thực tế, không phải TotalQuestions của đề
        (await _context.TechnicalTests.SingleAsync()).QuestionsData.Should().Be(QuestionsJson(3));
    }

    [Fact]
    public async Task Invite_CoDeMauKhongTruyenThamSo_DungThoiGianVaDiemDatCuaDe()
    {
        ActAs(StrangerUserId, isAdmin: true);
        AddTemplate(QuestionsJson(4));

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Data!.DurationMinutes.Should().Be(45);
        result.Data.PassingScore.Should().Be(60);
        result.Data.TotalQuestions.Should().Be(4);
    }

    [Fact]
    public async Task Invite_DeMauDaTat_BoQuaDeVaDungMacDinh()
    {
        ActAs(EmployerUserId);
        AddTemplate(QuestionsJson(4), isActive: false);

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Data!.Title.Should().StartWith("Bài Test Năng Lực");
        result.Data.TotalQuestions.Should().Be(2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    public async Task Invite_DeMauChuaCoCauHoi_SinhCauHoiMacDinhNhungGiuTieuDeDe(string questionsData)
    {
        ActAs(EmployerUserId);
        AddTemplate(questionsData);

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Data!.Title.Should().Be("Đề Logic");
        result.Data.TotalQuestions.Should().Be(2);
    }

    [Theory]
    [InlineData("{khong-phai-json")] // JSON hỏng -> bỏ qua lỗi
    [InlineData("[ ]")]              // mảng rỗng viết khác -> không đếm được câu
    public async Task Invite_CauHoiCuaDeKhongDocDuoc_GiuTotalQuestionsCuaDe(string questionsData)
    {
        ActAs(EmployerUserId);
        AddTemplate(questionsData, totalQuestions: 12);

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Data!.TotalQuestions.Should().Be(12);
        (await _context.TechnicalTests.SingleAsync()).QuestionsData.Should().Be(questionsData);
    }

    [Fact]
    public async Task Invite_DaCoBaiCu_ResetDeUngVienLamLai()
    {
        ActAs(EmployerUserId);
        var old = AddTest(TechnicalTestStatus.FAILED, QuestionsJson(1), DateTime.Now.AddHours(-2), totalQuestions: 1);
        old.Score = 40;
        old.CorrectAnswersCount = 1;
        old.AnswersData = "[{}]";
        old.SubmittedAt = DateTime.Now.AddHours(-1);
        _context.SaveChanges();

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Data!.Id.Should().Be(TestId);
        var test = await _context.TechnicalTests.SingleAsync();
        test.Status.Should().Be(TechnicalTestStatus.PENDING);
        test.Score.Should().Be(0);
        test.CorrectAnswersCount.Should().Be(0);
        test.AnswersData.Should().BeNull();
        test.StartTime.Should().BeNull();
        test.SubmittedAt.Should().BeNull();
        test.TotalQuestions.Should().Be(2);
        test.Title.Should().StartWith("Bài Test Năng Lực");
        test.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Invite_UngVienKhongCoEmail_ChiGuiThongBaoKhongGuiEmail()
    {
        ActAs(EmployerUserId);
        (await _context.Users.FindAsync(CandidateUserId))!.Email = "";
        _context.SaveChanges();

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Data!.CandidateEmail.Should().BeEmpty();
        await _notifications.ReceivedWithAnyArgs(1).SendNotificationAsync(default, default!, default!, default, default, default);
        await _email.DidNotReceiveWithAnyArgs().SendAssessmentInvitationAsync(
            default!, default!, default!, default!, default!, default!, default, default, default, default);
    }

    // =====================================================================
    // StartTest
    // =====================================================================

    [Fact]
    public async Task Start_BaiKhongTonTai_NemNotFound()
    {
        ActAs(CandidateUserId);

        var act = () => StartHandler().Handle(new StartTestCommand(12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Start_NguoiKhacKhongPhaiUngVien_NemNotFoundVaKhongTinhGio()
    {
        AddTest();
        ActAs(EmployerUserId); // kể cả NTD của công ty cũng không được bấm giờ thay ứng viên

        var act = () => StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
        (await _context.TechnicalTests.SingleAsync()).StartTime.Should().BeNull();
    }

    [Theory]
    [InlineData(TechnicalTestStatus.PASSED)]
    [InlineData(TechnicalTestStatus.FAILED)]
    public async Task Start_BaiDaCoKetQua_NemBadRequest(TechnicalTestStatus status)
    {
        AddTest(status);
        ActAs(CandidateUserId);

        var act = () => StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("*đã hoàn thành*");
    }

    [Fact]
    public async Task Start_BaiPending_GhiNhanGioBatDauVaChuyenInProgress()
    {
        AddTest(duration: 45);
        ActAs(CandidateUserId);
        var before = DateTime.Now;

        var result = await StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        var dto = result.Data!;
        dto.TestId.Should().Be(TestId);
        dto.StartTime.Should().BeOnOrAfter(before);
        dto.ExpiresAt.Should().Be(dto.StartTime.AddMinutes(45));
        dto.DurationMinutes.Should().Be(45);
        dto.ServerCurrentTime.Should().Be(dto.StartTime);

        var test = await _context.TechnicalTests.SingleAsync();
        test.Status.Should().Be(TechnicalTestStatus.IN_PROGRESS);
        test.StartTime.Should().Be(dto.StartTime);
    }

    [Fact]
    public async Task Start_DangLamBai_GiuNguyenGioBatDauCu()
    {
        var startedAt = DateTime.Now.AddMinutes(-10);
        AddTest(TechnicalTestStatus.IN_PROGRESS, startTime: startedAt);
        ActAs(CandidateUserId);

        var result = await StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        result.Data!.StartTime.Should().Be(startedAt);
        result.Data.ExpiresAt.Should().Be(startedAt.AddMinutes(30));
    }

    [Fact]
    public async Task Start_InProgressNhungChuaCoGioBatDau_GhiNhanGioMoi()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS);
        ActAs(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);

        var result = await StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        result.Data!.StartTime.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Start_QuaHanNhungConTrongBuffer2Phut_VanChoLam()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, startTime: DateTime.Now.AddMinutes(-31));
        ActAs(CandidateUserId);

        var result = await StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        result.Success.Should().BeTrue();
        (await _context.TechnicalTests.SingleAsync()).Status.Should().Be(TechnicalTestStatus.IN_PROGRESS);
    }

    [Fact]
    public async Task Start_HetGioQuaBuffer_ChuyenExpiredVaNemBadRequest()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, startTime: DateTime.Now.AddMinutes(-40));
        ActAs(CandidateUserId);

        var act = () => StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("*kết thúc*");
        (await _context.TechnicalTests.AsNoTracking().SingleAsync()).Status.Should().Be(TechnicalTestStatus.EXPIRED);
    }

    // =====================================================================
    // SubmitTest (bổ sung các nhánh chưa có trong SubmitTestCommandHandlerTests)
    // =====================================================================

    /// <summary>Đáp án đúng của câu i là (i % 4); <paramref name="correct"/> câu đầu trả lời đúng, còn lại chọn sai.</summary>
    private static List<SubmitAnswerItem> Answers(int total, int correct) =>
        Enumerable.Range(1, total).Select(i => new SubmitAnswerItem
        {
            QuestionId = i,
            SelectedOptionIndex = i <= correct ? i % 4 : (i % 4 + 1) % 4
        }).ToList();

    [Fact]
    public async Task Submit_Dat_ChuyenShortlistedVaThongBaoChoNtdVaUngVien()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(4), DateTime.Now.AddMinutes(-5), passingScore: 70);
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(4, 3)), CancellationToken.None);

        var dto = result.Data!;
        dto.Score.Should().Be(75);
        dto.CorrectCount.Should().Be(3);
        dto.TotalQuestions.Should().Be(4);
        dto.IsPassed.Should().BeTrue();
        dto.Status.Should().Be("PASSED");
        dto.ApplicationStatus.Should().Be("SHORTLISTED");
        dto.Message.Should().Contain("Chúc mừng");

        var app = await _context.Applications.FindAsync(AppId);
        app!.Status.Should().Be(ApplicationStatus.SHORTLISTED);
        (await _context.TechnicalTests.SingleAsync()).Notes.Should().Contain("SHORTLISTED");

        await _notifications.Received(1).SendNotificationAsync(EmployerUserId, Arg.Is<string>(t => t.Contains("ĐẠT")),
            Arg.Any<string>(), NotificationType.ASSESSMENT_RESULT, "/employer/applications", Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendNotificationAsync(CandidateUserId, Arg.Is<string>(t => t.Contains("Chúc mừng")),
            Arg.Any<string>(), NotificationType.ASSESSMENT_RESULT, "/candidate/applications", Arg.Any<CancellationToken>());
        await _email.Received(1).SendAssessmentResultEmailAsync("candidate@example.com", "Le Van C", "Senior .NET Developer",
            "VNG Tech", "Bài test .NET", 75, 70, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_KhongDat_GiuTrangThaiDonVaThongBaoXemXetThem()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(4), DateTime.Now.AddMinutes(-5), passingScore: 70);
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(4, 1)), CancellationToken.None);

        var dto = result.Data!;
        dto.Score.Should().Be(25);
        dto.IsPassed.Should().BeFalse();
        dto.Status.Should().Be("FAILED");
        dto.ApplicationStatus.Should().Be("SCREENING"); // không tự động loại
        dto.Message.Should().Contain("xem xét thêm");

        var test = await _context.TechnicalTests.SingleAsync();
        test.Notes.Should().Contain("Dưới điểm chuẩn 70%");
        var audit = JsonDocument.Parse(test.AnswersData!).RootElement;
        audit.GetArrayLength().Should().Be(4);
        audit[0].GetProperty("isCorrect").GetBoolean().Should().BeTrue();
        audit[1].GetProperty("isCorrect").GetBoolean().Should().BeFalse();

        await _notifications.Received(1).SendNotificationAsync(EmployerUserId, Arg.Is<string>(t => t.Contains("đã nộp bài test")),
            Arg.Any<string>(), NotificationType.ASSESSMENT_RESULT, "/employer/applications", Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendNotificationAsync(CandidateUserId, Arg.Is<string>(t => t.Contains("Đã ghi nhận")),
            Arg.Any<string>(), NotificationType.ASSESSMENT_RESULT, "/candidate/applications", Arg.Any<CancellationToken>());
        await _email.Received(1).SendAssessmentResultEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string>(), 25, 70, false, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Submit_TinKhongCoNtd_KhongGuiThongBaoChoNtd(bool passed)
    {
        (await _context.Jobs.FindAsync(JobId))!.EmployerId = 12345; // NTD đã bị xoá
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(2), DateTime.Now.AddMinutes(-5), passingScore: 50);
        ActAs(CandidateUserId);

        await SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(2, passed ? 2 : 0)), CancellationToken.None);

        await _notifications.DidNotReceive().SendNotificationAsync(EmployerUserId, Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<NotificationType>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendNotificationAsync(CandidateUserId, Arg.Any<string>(), Arg.Any<string>(),
            NotificationType.ASSESSMENT_RESULT, Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("{json-hong", 5, 5)]  // JSON hỏng -> dùng TotalQuestions đã lưu
    [InlineData(null, 0, 1)]          // không có câu hỏi và TotalQuestions = 0 -> chia cho 1, tránh chia 0
    public async Task Submit_KhongDocDuocCauHoi_ChamDiem0KhongLoi(string? questionsData, int storedTotal, int expectedTotal)
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, questionsData, DateTime.Now.AddMinutes(-5), totalQuestions: storedTotal);
        ActAs(StrangerUserId, isAdmin: true); // Admin được nộp thay

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, null!), CancellationToken.None);

        result.Data!.TotalQuestions.Should().Be(expectedTotal);
        result.Data.Score.Should().Be(0);
        result.Data.IsPassed.Should().BeFalse();
        (await _context.TechnicalTests.SingleAsync()).AnswersData.Should().Be("[]");
    }

    [Fact]
    public async Task Submit_UngVienKhongCoEmail_KhongGuiEmailKetQua()
    {
        (await _context.Users.FindAsync(CandidateUserId))!.Email = "";
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(1), DateTime.Now.AddMinutes(-5));
        ActAs(CandidateUserId);

        await SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(1, 1)), CancellationToken.None);

        await _email.DidNotReceiveWithAnyArgs().SendAssessmentResultEmailAsync(
            default!, default!, default!, default!, default!, default, default, default, default);
    }

    // ---------- Quy tắc thời gian khi nộp bài (lỗi cũ: nộp được khi chưa bắt đầu / đã hết giờ) ----------

    [Fact]
    public async Task Submit_BaiChuaBatDau_NemBadRequestVaKhongChamDiem()
    {
        AddTest(TechnicalTestStatus.PENDING, QuestionsJson(2));
        ActAs(CandidateUserId);

        var act = () => SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(2, 2)), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("*chưa được bắt đầu*");
        var test = await _context.TechnicalTests.AsNoTracking().SingleAsync();
        test.Status.Should().Be(TechnicalTestStatus.PENDING);
        test.SubmittedAt.Should().BeNull();
        test.Score.Should().Be(0);
    }

    [Fact]
    public async Task Submit_InProgressNhungKhongCoGioBatDau_NemBadRequest()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(1));
        ActAs(CandidateUserId);

        var act = () => SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(1, 1)), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("*chưa được bắt đầu*");
    }

    [Fact]
    public async Task Submit_BaiDaHetHan_NemBadRequest()
    {
        AddTest(TechnicalTestStatus.EXPIRED, QuestionsJson(1), DateTime.Now.AddMinutes(-5));
        ActAs(CandidateUserId);

        var act = () => SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(1, 1)), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("*kết thúc*");
        (await _context.TechnicalTests.AsNoTracking().SingleAsync()).Status.Should().Be(TechnicalTestStatus.EXPIRED);
    }

    [Fact]
    public async Task Submit_QuaGioCong2PhutDuPhong_ChuyenExpiredVaKhongGhiNhanDiem()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(2), DateTime.Now.AddMinutes(-33), duration: 30);
        ActAs(CandidateUserId);

        var act = () => SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(2, 2)), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("*kết thúc*");
        var test = await _context.TechnicalTests.AsNoTracking().SingleAsync();
        test.Status.Should().Be(TechnicalTestStatus.EXPIRED);
        test.Score.Should().Be(0);
        test.SubmittedAt.Should().BeNull();
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == AppId)).Status.Should().Be(ApplicationStatus.SCREENING);
        await _notifications.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task Submit_TuDongNopKhiHetGioTrongBuffer_VanChamDiem()
    {
        // Frontend tự nộp đúng lúc đồng hồ về 0; độ trễ mạng vài chục giây vẫn phải được chấp nhận
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(2), DateTime.Now.AddMinutes(-31), duration: 30, passingScore: 50);
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(2, 2)), CancellationToken.None);

        result.Data!.Score.Should().Be(100);
        result.Data.Status.Should().Be("PASSED");
    }

    // ---------- Câu bỏ trống / đáp án trùng (lỗi cũ: câu không gửi lên bị tính là chọn A) ----------

    [Fact]
    public async Task Submit_CauKhongGuiLen_TinhLaBoTrongKhongPhaiChonA()
    {
        // Câu 4 có đáp án đúng là phương án 0 (4 % 4) -> trước đây bỏ trống vẫn được tính đúng
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(4), DateTime.Now.AddMinutes(-5));
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, []), CancellationToken.None);

        result.Data!.CorrectCount.Should().Be(0);
        result.Data.Score.Should().Be(0);
        var audit = JsonDocument.Parse((await _context.TechnicalTests.SingleAsync()).AnswersData!).RootElement;
        audit.EnumerateArray().Select(a => a.GetProperty("candidateSelectedIndex").GetInt32()).Should().AllBeEquivalentTo(-1);
        audit[3].GetProperty("isCorrect").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Submit_ChonDungPhuongAnA_VanDuocTinhDiem()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(4), DateTime.Now.AddMinutes(-5));
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(
            new SubmitTestCommand(TestId, [new() { QuestionId = 4, SelectedOptionIndex = 0 }]), CancellationToken.None);

        result.Data!.CorrectCount.Should().Be(1);
        result.Data.Score.Should().Be(25);
    }

    [Fact]
    public async Task Submit_GuiTrungQuestionId_LayDapAnCuoiKhongLoi500()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(1), DateTime.Now.AddMinutes(-5));
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId,
        [
            new() { QuestionId = 1, SelectedOptionIndex = 3 },
            new() { QuestionId = 1, SelectedOptionIndex = 1 } // đáp án đúng, gửi sau cùng
        ]), CancellationToken.None);

        result.Data!.CorrectCount.Should().Be(1);
    }

    // =====================================================================
    // Bổ sung các ca còn thiếu trong test plan (TEST-UT-007, 008, 029, 030, 039, 057…060)
    // =====================================================================

    // TEST-UT-007
    [Fact]
    public async Task GenerateAi_UngVienKhongPhaiNtd_NemNotFound()
    {
        ActAs(CandidateUserId);
        AddSubscription(SubscriptionPlan.PRO);

        var act = () => GenerateHandler().Handle(new GenerateAiQuestionsCommand(JobId, "TECHNICAL", 10), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
        await _ai.DidNotReceiveWithAnyArgs().GenerateAssessmentQuestionsAsync(default, default!, default, default);
    }

    // TEST-UT-008
    [Fact]
    public async Task GenerateAi_AiTraVeRong_TraDanhSachRong()
    {
        ActAs(EmployerUserId);
        AddSubscription(SubscriptionPlan.PRO);
        SetupAi(0);

        var result = await GenerateHandler().Handle(new GenerateAiQuestionsCommand(JobId, "TECHNICAL", 10), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().BeEmpty();
    }

    // TEST-UT-029
    [Fact]
    public async Task Invite_ChinhUngVienChuDon_TuMoiKhiNopDon_TaoBai()
    {
        ActAs(CandidateUserId);

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Data!.Status.Should().Be("PENDING");
        (await _context.TechnicalTests.SingleAsync()).Status.Should().Be(TechnicalTestStatus.PENDING);
        await _notifications.Received(1).SendNotificationAsync(CandidateUserId, Arg.Any<string>(), Arg.Any<string>(),
            NotificationType.ASSESSMENT_INVITE, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // TEST-UT-030
    [Fact]
    public async Task Invite_Admin_MoiDonCuaMoiCongTy()
    {
        ActAs(StrangerUserId, isAdmin: true);

        var result = await InviteHandler().Handle(new InviteCandidateTestCommand(AppId), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data!.ApplicationId.Should().Be(AppId);
        (await _context.TechnicalTests.CountAsync(t => t.ApplicationId == AppId)).Should().Be(1);
    }

    // TEST-UT-039
    [Fact]
    public async Task Start_NtdCongTyDangTin_NemNotFound()
    {
        AddTest();
        ActAs(EmployerUserId);

        var act = () => StartHandler().Handle(new StartTestCommand(TestId), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("TEST_NOT_FOUND");
        var test = await _context.TechnicalTests.SingleAsync();
        test.StartTime.Should().BeNull();
        test.Status.Should().Be(TechnicalTestStatus.PENDING);
    }

    // TEST-UT-057
    [Fact]
    public async Task Submit_BaiDaFailed_NemBadRequestTestAlreadySubmitted()
    {
        var test = AddTest(TechnicalTestStatus.FAILED, QuestionsJson(4), DateTime.Now.AddMinutes(-5));
        test.Score = 25;
        _context.SaveChanges();
        ActAs(CandidateUserId);

        var act = () => SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(4, 4)), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("TEST_ALREADY_SUBMITTED");
        var saved = await _context.TechnicalTests.SingleAsync();
        saved.Score.Should().Be(25);
        saved.Status.Should().Be(TechnicalTestStatus.FAILED);
    }

    // TEST-UT-058
    [Fact]
    public async Task Submit_DiemBangDiemChuan_TinhLaDat()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(10), DateTime.Now.AddMinutes(-5), passingScore: 70);
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(10, 7)), CancellationToken.None);

        result.Data!.Score.Should().Be(70);
        result.Data.IsPassed.Should().BeTrue();
        result.Data.Status.Should().Be("PASSED");
        (await _context.Applications.FindAsync(AppId))!.Status.Should().Be(ApplicationStatus.SHORTLISTED);
    }

    // TEST-UT-059
    [Fact]
    public async Task Submit_LamTronDiem_HaiTrenBaBang67()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(3), DateTime.Now.AddMinutes(-5), passingScore: 67);
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, Answers(3, 2)), CancellationToken.None);

        result.Data!.Score.Should().Be(67);
        result.Data.IsPassed.Should().BeTrue();
        result.Data.Status.Should().Be("PASSED");
    }

    // TEST-UT-060
    [Fact]
    public async Task Submit_AnswersNull_TinhTatCaBoTrong()
    {
        AddTest(TechnicalTestStatus.IN_PROGRESS, QuestionsJson(4), DateTime.Now.AddMinutes(-5));
        ActAs(CandidateUserId);

        var result = await SubmitHandler().Handle(new SubmitTestCommand(TestId, null!), CancellationToken.None);

        result.Data!.CorrectCount.Should().Be(0);
        var audit = JsonDocument.Parse((await _context.TechnicalTests.SingleAsync()).AnswersData!).RootElement;
        audit.GetArrayLength().Should().Be(4);
        audit.EnumerateArray().Select(a => a.GetProperty("candidateSelectedIndex").GetInt32()).Should().AllBeEquivalentTo(-1);
    }
}
