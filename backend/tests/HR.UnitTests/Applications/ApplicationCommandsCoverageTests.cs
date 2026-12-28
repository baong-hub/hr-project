using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications.Commands.ChangeApplicationStatus;
using HR.Application.Applications.Commands.EvaluateApplicationAi;
using HR.Application.Applications.Commands.SubmitApplication;
using HR.Application.Applications.Commands.WithdrawApplication;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.TechnicalTests.Commands.InviteCandidateTest;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Applications;

/// <summary>
/// Kiểm thử các command của module Ứng tuyển: đánh giá AI, đổi trạng thái, nộp đơn, validator rút hồ sơ.
/// </summary>
public class ApplicationCommandsCoverageTests : IDisposable
{
    private const int CompanyA = 1, CompanyB = 2;
    private const int EmployerAUserId = 200, EmployerBUserId = 201, OutsiderUserId = 250;
    private const int EmployerAId = 10, EmployerBId = 11;
    private const int CandidateId = 300;
    private const int JobId = 1;
    private const int CvId = 50;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IAiService _aiService;
    private readonly INotificationSender _notificationSender;
    private readonly IEmailService _emailService;
    private readonly IMediator _mediator;

    public ApplicationCommandsCoverageTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(options);
        _currentUser = Substitute.For<ICurrentUserService>();
        _aiService = Substitute.For<IAiService>();
        _notificationSender = Substitute.For<INotificationSender>();
        _emailService = Substitute.For<IEmailService>();
        _mediator = Substitute.For<IMediator>();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    /// <summary>Tạo dữ liệu nền: 2 công ty / 2 NTD, 1 ứng viên có CV, 1 tin của công ty A và 1 đơn ứng tuyển.</summary>
    private ApplicationEntity SeedWorld(
        ApplicationStatus status = ApplicationStatus.APPLIED,
        string candidateEmail = "uv@mail.vn",
        bool seedCandidate = true,
        bool seedCompanyA = true)
    {
        _context.Roles.Add(new Role { Id = 1, Name = "Khác" });
        _context.Users.AddRange(
            new User { Id = EmployerAUserId, Username = "ntd_a", Email = "a@a.vn", RoleId = 1 },
            new User { Id = EmployerBUserId, Username = "ntd_b", Email = "b@b.vn", RoleId = 1 },
            new User { Id = OutsiderUserId, Username = "khach", Email = "k@k.vn", RoleId = 1 },
            new User { Id = CandidateId, Username = "uv", Email = candidateEmail, RoleId = 1, FullName = "Tài khoản UV", AvatarUrl = "u.png" });

        if (seedCompanyA) _context.Companies.Add(new Company { Id = CompanyA, Name = "Công ty A" });
        _context.Companies.Add(new Company { Id = CompanyB, Name = "Công ty B" });
        _context.Employers.AddRange(
            new Employer { Id = EmployerAId, UserId = EmployerAUserId, CompanyId = CompanyA },
            new Employer { Id = EmployerBId, UserId = EmployerBUserId, CompanyId = CompanyB });

        if (seedCandidate)
        {
            _context.Candidates.Add(new Candidate { Id = CandidateId, FullName = "Lê Thị Cúc", Skills = "C#", ExperienceSummary = "3 năm" });
        }
        _context.CandidateCvs.Add(new CandidateCv { Id = CvId, CandidateId = CandidateId, CvTitle = "CV chính", FileUrl = "cv.pdf" });

        _context.Jobs.Add(new Job
        {
            Id = JobId, CompanyId = CompanyA, EmployerId = EmployerAId, Title = "Backend .NET", Requirements = "C#",
            Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today.AddDays(30)
        });

        var app = new ApplicationEntity
        {
            Id = 1, JobId = JobId, CandidateId = CandidateId, CandidateCvId = CvId, Status = status,
            AppliedAt = new DateTime(2026, 12, 1), CoverLetter = "Xin chào"
        };
        _context.Applications.Add(app);
        _context.SaveChanges();
        return app;
    }

    private void AsUser(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
    }

    private void AddSubscription(int companyId, SubscriptionPlan plan, DateTime endDate)
    {
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = companyId, PlanName = plan, StartDate = DateTime.Today.AddMonths(-1), EndDate = endDate
        });
        _context.SaveChanges();
    }

    // ===================== EvaluateApplicationAiCommandHandler =====================

    private EvaluateApplicationAiCommandHandler EvaluateHandler() => new(_context, _aiService, _currentUser);

    [Fact]
    public async Task EvaluateApplicationAi_DonKhongTonTai_NemNotFoundVaKhongGoiAi()
    {
        SeedWorld();
        AsUser(EmployerAUserId);

        var act = () => EvaluateHandler().Handle(new EvaluateApplicationAiCommand(999), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("APPLICATION_NOT_FOUND");
        await _aiService.DidNotReceiveWithAnyArgs().AnalyzeJobFitAsync(default, default, default);
    }

    [Theory]
    [InlineData(EmployerBUserId)]   // NTD công ty khác
    [InlineData(CandidateId)]       // chính ứng viên cũng không được tự chạy AI
    [InlineData(OutsiderUserId)]
    public async Task EvaluateApplicationAi_KhongPhaiNtdCuaCongTyDangTin_NemNotFoundVaKhongGoiAi(int userId)
    {
        SeedWorld();
        AddSubscription(CompanyB, SubscriptionPlan.ENTERPRISE, DateTime.Today.AddDays(30));
        AsUser(userId);

        var act = () => EvaluateHandler().Handle(new EvaluateApplicationAiCommand(1), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
        await _aiService.DidNotReceiveWithAnyArgs().AnalyzeJobFitAsync(default, default, default);
    }

    [Fact]
    public async Task EvaluateApplicationAi_GoiFreeKhongCoAi_NemForbiddenVaKhongGoiAi()
    {
        SeedWorld();
        AsUser(EmployerAUserId);

        var act = () => EvaluateHandler().Handle(new EvaluateApplicationAiCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PLAN_AI_NOT_INCLUDED");
        await _aiService.DidNotReceiveWithAnyArgs().AnalyzeJobFitAsync(default, default, default);
    }

    [Fact]
    public async Task EvaluateApplicationAi_GoiProDaHetHan_NemForbidden()
    {
        SeedWorld();
        AddSubscription(CompanyA, SubscriptionPlan.PRO, DateTime.Today.AddDays(-1));
        AsUser(EmployerAUserId);

        var act = () => EvaluateHandler().Handle(new EvaluateApplicationAiCommand(1), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task EvaluateApplicationAi_NtdGoiProConHan_LuuKetQuaVaTraDto()
    {
        SeedWorld(ApplicationStatus.SCREENING);
        AddSubscription(CompanyA, SubscriptionPlan.PRO, DateTime.Today.AddDays(30));
        AsUser(EmployerAUserId);
        _aiService.AnalyzeJobFitAsync(CandidateId, JobId, Arg.Any<CancellationToken>())
            .Returns(new JobFitAnalysisResult
            {
                MatchScore = 88, Summary = "Rất phù hợp",
                Strengths = new List<string> { "C#", "SQL" }, MissingSkills = new List<string> { "K8s" }
            });

        var dto = await EvaluateHandler().Handle(new EvaluateApplicationAiCommand(1), CancellationToken.None);

        dto.Id.Should().Be(1);
        dto.MatchScore.Should().Be(88);
        dto.AiSummary.Should().Be("Rất phù hợp");
        dto.AiStrengths.Should().Equal("C#", "SQL");
        dto.AiGaps.Should().Equal("K8s");
        dto.AiEvaluatedAt.Should().NotBeNull();
        dto.JobTitle.Should().Be("Backend .NET");
        dto.CompanyName.Should().Be("Công ty A");
        dto.CandidateName.Should().Be("Tài khoản UV");
        dto.CandidateEmail.Should().Be("uv@mail.vn");
        dto.CandidateAvatarUrl.Should().Be("u.png");
        dto.CvTitle.Should().Be("CV chính");
        dto.CvFileUrl.Should().Be("cv.pdf");
        dto.Status.Should().Be("SCREENING");
        dto.Timeline!.Single(t => t.IsCurrent).Stage.Should().Be("SCREENING");

        var saved = await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1);
        saved.MatchScore.Should().Be(88);
        saved.AiSummary.Should().Be("Rất phù hợp");
        JsonSerializer.Deserialize<List<string>>(saved.AiStrengthsJson!).Should().Equal("C#", "SQL");
        JsonSerializer.Deserialize<List<string>>(saved.AiGapsJson!).Should().Equal("K8s");
        saved.AiEvaluatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task EvaluateApplicationAi_AdminKhongCanGoiVaAiTraDanhSachNull_LuuMangRong()
    {
        SeedWorld();
        AsUser(1, isAdmin: true);
        _aiService.AnalyzeJobFitAsync(CandidateId, JobId, Arg.Any<CancellationToken>())
            .Returns(new JobFitAnalysisResult { MatchScore = 40, Summary = "Chưa phù hợp", Strengths = null!, MissingSkills = null! });

        var dto = await EvaluateHandler().Handle(new EvaluateApplicationAiCommand(1), CancellationToken.None);

        dto.MatchScore.Should().Be(40);
        var saved = await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1);
        saved.AiStrengthsJson.Should().Be("[]");
        saved.AiGapsJson.Should().Be("[]");
    }

    // ===================== WithdrawApplicationValidator =====================

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void WithdrawApplicationValidator_DoDaiLyDo_ToiDa500KyTu(object? reason, bool expectedValid)
    {
        var text = reason is int len ? new string('x', len) : (string?)reason;
        var validator = new WithdrawApplicationValidator();

        var result = validator.Validate(new WithdrawApplicationCommand(1, text));

        result.IsValid.Should().Be(expectedValid);
        if (!expectedValid) result.Errors.Should().ContainSingle(e => e.PropertyName == "Reason");
    }

    // ===================== ChangeApplicationStatusHandler =====================

    private ChangeApplicationStatusHandler ChangeHandler() => new(_context, _currentUser, _notificationSender, _emailService, _mediator);

    [Fact]
    public async Task ChangeApplicationStatus_DonKhongTonTai_NemNotFound()
    {
        SeedWorld();
        AsUser(EmployerAUserId);

        var act = () => ChangeHandler().Handle(new ChangeApplicationStatusCommand(999, "SCREENING"), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("APPLICATION_NOT_FOUND");
    }

    [Fact]
    public async Task ChangeApplicationStatus_DonDaBiTuChoi_NemBadRequestTrangThaiCuoi()
    {
        SeedWorld(ApplicationStatus.REJECTED);
        AsUser(EmployerAUserId);

        var act = () => ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_STATUS_FINAL");
    }

    [Theory]
    [InlineData(EmployerBUserId)]   // NTD công ty khác
    [InlineData(OutsiderUserId)]    // không phải NTD
    [InlineData(CandidateId)]       // ứng viên không được tự đổi trạng thái
    public async Task ChangeApplicationStatus_KhongPhaiNtdCongTyDangTin_NemForbiddenVaKhongDoiTrangThai(int userId)
    {
        SeedWorld();
        AsUser(userId);

        var act = () => ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SHORTLISTED"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.APPLIED);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task ChangeApplicationStatus_ChuyenLui_NemBadRequestChuyenTrangThaiKhongHopLe()
    {
        SeedWorld(ApplicationStatus.SHORTLISTED);
        AsUser(EmployerAUserId);

        var act = () => ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_INVALID_STATUS_TRANSITION");
    }

    [Theory]
    [InlineData(ApplicationStatus.APPLIED, "shortlisted", "Hồ sơ của bạn đã được Chọn (Shortlisted)!", "Shortlist")]
    [InlineData(ApplicationStatus.INTERVIEW, "OFFER", "Chúc mừng! Đề xuất nhận việc (Job Offer)", "Offer")]
    [InlineData(ApplicationStatus.OFFER, "HIRED", "Chào mừng bạn! Đã trúng tuyển chính thức", "Status")]
    [InlineData(ApplicationStatus.APPLIED, "REJECTED", "Thông báo kết quả ứng tuyển", "Status")]
    [InlineData(ApplicationStatus.SHORTLISTED, "INTERVIEW", "Hồ sơ vào vòng phỏng vấn", "Status")]
    [InlineData(ApplicationStatus.APPLIED, "SCREENING", "Cập nhật trạng thái đơn ứng tuyển: Backend .NET", "Status")]
    public async Task ChangeApplicationStatus_HopLe_LuuTrangThaiGuiThongBaoVaEmailPhuHop(
        ApplicationStatus from, string to, string expectedTitle, string expectedEmail)
    {
        SeedWorld(from);
        AsUser(EmployerAUserId);
        var target = Enum.Parse<ApplicationStatus>(to, true);

        var result = await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, to), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().BeTrue();
        var saved = await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1);
        saved.Status.Should().Be(target);
        saved.UpdatedBy.Should().Be(EmployerAUserId);

        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateId,
            expectedTitle,
            Arg.Is<string>(c => c.Contains("Backend .NET") && c.Contains("Công ty A")),
            NotificationType.APPLICATION_STATUS,
            "/candidate/applications",
            Arg.Any<CancellationToken>());

        switch (expectedEmail)
        {
            case "Shortlist":
                await _emailService.Received(1).SendShortlistNotificationAsync("uv@mail.vn", "Lê Thị Cúc", "Backend .NET", "Công ty A", Arg.Any<CancellationToken>());
                await _emailService.DidNotReceiveWithAnyArgs().SendApplicationStatusEmailAsync(default!, default!, default!, default!, default!, default, default);
                break;
            case "Offer":
                await _emailService.Received(1).SendOfferLetterEmailAsync(
                    Arg.Is("uv@mail.vn"), Arg.Is("Lê Thị Cúc"), Arg.Is("Backend .NET"), Arg.Is("Công ty A"),
                    Arg.Is<string?>(s => s == null), Arg.Is<DateTime?>(d => d == null), Arg.Any<string?>(), Arg.Any<CancellationToken>());
                await _emailService.DidNotReceiveWithAnyArgs().SendApplicationStatusEmailAsync(default!, default!, default!, default!, default!, default, default);
                break;
            default:
                await _emailService.Received(1).SendApplicationStatusEmailAsync("uv@mail.vn", "Lê Thị Cúc", "Backend .NET", "Công ty A", target.ToString(), null, Arg.Any<CancellationToken>());
                break;
        }
    }

    [Fact]
    public async Task ChangeApplicationStatus_UngVienKhongCoEmail_ChiGuiThongBaoKhongGuiEmail()
    {
        SeedWorld(candidateEmail: "");
        AsUser(EmployerAUserId);

        await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SHORTLISTED"), CancellationToken.None);

        await _notificationSender.ReceivedWithAnyArgs(1).SendNotificationAsync(default, default!, default!, default, default, default);
        _emailService.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeApplicationStatus_KhongTimThayHoSoUngVienVaCongTy_KhongGuiThongBaoVaDungTenMacDinh()
    {
        // Không có bản ghi Candidate và Company: không có người nhận => không gửi gì, nhưng vẫn lưu trạng thái
        SeedWorld(seedCandidate: false, seedCompanyA: false);
        AsUser(EmployerAUserId);

        var result = await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        result.Data.Should().BeTrue();
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.SCREENING);
        _notificationSender.ReceivedCalls().Should().BeEmpty();
        _emailService.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeApplicationStatus_AdminKhongPhaiNtd_DuocPhepDoiTrangThai()
    {
        SeedWorld();
        AsUser(1, isAdmin: true);

        var result = await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "REJECTED"), CancellationToken.None);

        result.Data.Should().BeTrue();
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.REJECTED);
    }

    [Fact]
    public async Task ChangeApplicationStatus_TrangThaiKhongParseDuoc_KhongDoiGiVaKhongGuiThongBao()
    {
        // Validator chặn trường hợp này ở pipeline; handler chỉ lưu (không có thay đổi) và trả về true
        SeedWorld();
        AsUser(EmployerAUserId);

        var result = await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "KHONG_HOP_LE"), CancellationToken.None);

        result.Data.Should().BeTrue();
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.APPLIED);
        _notificationSender.ReceivedCalls().Should().BeEmpty();
        _emailService.ReceivedCalls().Should().BeEmpty();
    }

    private void AddAssessmentTemplate(bool isActive = true, bool autoOnScreening = true, bool autoOnApply = false)
    {
        _context.JobAssessmentTemplates.Add(new JobAssessmentTemplate
        {
            JobId = JobId, Title = "Bài test C#", IsActive = isActive, AutoInviteOnScreening = autoOnScreening, AutoInviteOnApply = autoOnApply
        });
        _context.SaveChanges();
    }

    [Fact]
    public async Task ChangeApplicationStatus_SangLocVaTinCoDeThiTuDongMoi_GuiLenhMoiLamBai()
    {
        SeedWorld();
        AddAssessmentTemplate();
        AsUser(EmployerAUserId);

        await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        await _mediator.Received(1).Send(Arg.Is<InviteCandidateTestCommand>(c => c.ApplicationId == 1), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, true)]   // đề thi đã tắt
    [InlineData(true, false)]   // không bật tự mời khi sàng lọc
    public async Task ChangeApplicationStatus_SangLocNhungDeThiKhongTuDongMoi_KhongGuiLenhMoi(bool isActive, bool autoOnScreening)
    {
        SeedWorld();
        AddAssessmentTemplate(isActive, autoOnScreening);
        AsUser(EmployerAUserId);

        await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        _mediator.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(TechnicalTestStatus.PENDING)]
    [InlineData(TechnicalTestStatus.IN_PROGRESS)]
    public async Task ChangeApplicationStatus_SangLocNhungDaCoBaiTestDangMo_KhongMoiLan2(TechnicalTestStatus status)
    {
        SeedWorld();
        AddAssessmentTemplate();
        _context.TechnicalTests.Add(new TechnicalTest { ApplicationId = 1, Title = "Bài cũ", Status = status });
        _context.SaveChanges();
        AsUser(EmployerAUserId);

        await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        _mediator.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeApplicationStatus_MoiLamBaiBiLoi_VanTraVeThanhCong()
    {
        SeedWorld();
        AddAssessmentTemplate();
        AsUser(EmployerAUserId);
        _mediator.Send(Arg.Any<InviteCandidateTestCommand>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Lỗi gửi email"));

        var result = await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        result.Data.Should().BeTrue();
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.SCREENING);
    }

    // ===================== SubmitApplicationHandler =====================

    private SubmitApplicationHandler SubmitHandler() => new(_context, _currentUser, _mediator, Substitute.For<INotificationSender>());

    /// <summary>Dữ liệu nộp đơn: tin đang tuyển của công ty A và CV của ứng viên, chưa có đơn nào.</summary>
    private void SeedForSubmit(bool seedCandidate = true, bool seedCompany = true, bool seedUser = true)
    {
        if (seedUser)
        {
            _context.Roles.Add(new Role { Id = 1, Name = "Khác" });
            _context.Users.Add(new User { Id = CandidateId, Username = "uv", Email = "uv@mail.vn", RoleId = 1, FullName = "Tài khoản UV" });
        }
        if (seedCompany) _context.Companies.Add(new Company { Id = CompanyA, Name = "Công ty A" });
        if (seedCandidate) _context.Candidates.Add(new Candidate { Id = CandidateId, FullName = "Lê Thị Cúc", Skills = "Backend, .NET" });
        _context.CandidateCvs.Add(new CandidateCv { Id = CvId, CandidateId = CandidateId, CvTitle = "CV chính", FileUrl = "cv.pdf" });
        _context.Jobs.Add(new Job
        {
            Id = JobId, CompanyId = CompanyA, EmployerId = EmployerAId, Title = "Backend .NET", Requirements = "C#",
            Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today
        });
        _context.SaveChanges();
    }

    [Fact]
    public async Task SubmitApplication_ChuaDangNhap_NemUnauthorizedAccess()
    {
        AsUser(0);

        var act = () => SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        (await _context.Applications.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SubmitApplication_TinKhongTonTai_NemNotFound()
    {
        SeedForSubmit();
        AsUser(CandidateId);

        var act = () => SubmitHandler().Handle(new SubmitApplicationCommand(999, CvId, null), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
    }

    [Fact]
    public async Task SubmitApplication_CvCuaNguoiKhac_NemNotFoundVaKhongTaoDon()
    {
        SeedForSubmit();
        _context.Candidates.Add(new Candidate { Id = 301, FullName = "Người khác" });
        _context.CandidateCvs.Add(new CandidateCv { Id = 99, CandidateId = 301, CvTitle = "CV người khác" });
        _context.SaveChanges();
        AsUser(CandidateId);

        var act = () => SubmitHandler().Handle(new SubmitApplicationCommand(JobId, 99, null), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("CV_NOT_FOUND");
        (await _context.Applications.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SubmitApplication_ChuaCoHoSoUngVien_TuTaoHoSoCongKhaiVaNopDon()
    {
        SeedForSubmit(seedCandidate: false);
        AsUser(CandidateId);

        var result = await SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, "Thư"), CancellationToken.None);

        result.Success.Should().BeTrue();
        var candidate = await _context.Candidates.AsNoTracking().SingleAsync(c => c.Id == CandidateId);
        candidate.VisibilityStatus.Should().Be(CandidateVisibilityStatus.PUBLIC);
        var app = await _context.Applications.AsNoTracking().SingleAsync();
        app.CandidateId.Should().Be(CandidateId);
        app.CandidateCvId.Should().Be(CvId);
        app.CoverLetter.Should().Be("Thư");
        app.Status.Should().Be(ApplicationStatus.APPLIED);
    }

    [Fact]
    public async Task SubmitApplication_HopLe_TraDtoDayDuTuQuanHe()
    {
        SeedForSubmit();
        AsUser(CandidateId);

        var result = await SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, "Thư"), CancellationToken.None);

        var dto = result.Data!;
        dto.JobId.Should().Be(JobId);
        dto.JobTitle.Should().Be("Backend .NET");
        dto.CompanyName.Should().Be("Công ty A");
        dto.CandidateName.Should().Be("Tài khoản UV");
        dto.CandidateEmail.Should().Be("uv@mail.vn");
        dto.CvTitle.Should().Be("CV chính");
        dto.CvFileUrl.Should().Be("cv.pdf");
        dto.CoverLetter.Should().Be("Thư");
        dto.Status.Should().Be("APPLIED");
        dto.MatchScore.Should().Be(96);   // kỹ năng "backend", "net" khớp toàn bộ từ khóa của tin
        dto.AiStrengths.Should().BeNull();
        dto.Timeline!.First().IsCurrent.Should().BeTrue();
        _mediator.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task SubmitApplication_ThieuQuanHeKhiTaiLai_DungGiaTriDuPhong()
    {
        // Không có Company và User: truy vấn Include trả null => DTO dựng từ dữ liệu đã có trong bộ nhớ
        SeedForSubmit(seedCompany: false, seedUser: false);
        AsUser(CandidateId);

        var result = await SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        var dto = result.Data!;
        dto.Id.Should().BeGreaterThan(0);
        dto.JobTitle.Should().Be("Backend .NET");
        dto.CompanyName.Should().Be("Hệ thống HR");
        dto.CandidateName.Should().Be("Lê Thị Cúc");
        dto.CandidateEmail.Should().BeEmpty();
        dto.CvTitle.Should().Be("CV chính");
        dto.CvFileUrl.Should().Be("cv.pdf");
        dto.Status.Should().Be("APPLIED");
    }

    [Fact]
    public async Task SubmitApplication_TinCoDeThiTuMoiKhiNop_GuiLenhMoiLamBai()
    {
        SeedForSubmit();
        AddAssessmentTemplate(autoOnApply: true);
        AsUser(CandidateId);

        var result = await SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        await _mediator.Received(1).Send(Arg.Is<InviteCandidateTestCommand>(c => c.ApplicationId == result.Data!.Id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SubmitApplication_MoiLamBaiBiLoi_VanNopDonThanhCong()
    {
        SeedForSubmit();
        AddAssessmentTemplate(autoOnApply: true);
        AsUser(CandidateId);
        _mediator.Send(Arg.Any<InviteCandidateTestCommand>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Lỗi"));

        var result = await SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        result.Success.Should().BeTrue();
        (await _context.Applications.CountAsync()).Should().Be(1);
    }

    // ===================== Bổ sung: SubmitApplicationHandler =====================

    [Theory]
    [InlineData(JobStatus.DRAFT)]
    [InlineData(JobStatus.PENDING_REVIEW)]
    [InlineData(JobStatus.PAUSED)]
    [InlineData(JobStatus.REJECTED)]
    [InlineData(JobStatus.EXPIRED)]
    [InlineData(JobStatus.CLOSED)]
    public async Task Submit_TinKhongPhaiPublished_NemBadRequestJobNotActive(JobStatus status)
    {
        SeedForSubmit();
        var job = await _context.Jobs.SingleAsync(j => j.Id == JobId);
        job.Status = status;
        job.ExpiredAt = DateTime.Today.AddDays(30);
        await _context.SaveChangesAsync();
        AsUser(CandidateId);

        var act = () => SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("JOB_NOT_ACTIVE");
        (await _context.Applications.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Submit_TinHetHanDungHomNay_VanNopDuoc()
    {
        SeedForSubmit(); // ExpiredAt = DateTime.Today (biên)
        AsUser(CandidateId);

        var result = await SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        result.Success.Should().BeTrue();
        (await _context.Applications.AsNoTracking().SingleAsync()).Status.Should().Be(ApplicationStatus.APPLIED);
    }

    [Fact]
    public async Task Submit_DonCuDaRut_VanNemConflict()
    {
        SeedForSubmit();
        _context.Applications.Add(new ApplicationEntity
        {
            Id = 7, JobId = JobId, CandidateId = CandidateId, CandidateCvId = CvId, Status = ApplicationStatus.WITHDRAWN
        });
        await _context.SaveChangesAsync();
        AsUser(CandidateId);

        var act = () => SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("APPLICATION_ALREADY_SUBMITTED");
        (await _context.Applications.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(false, true)]   // đề thi đã tắt
    [InlineData(true, false)]   // không bật tự mời khi nộp
    public async Task Submit_DeThiTatHoacKhongTuMoi_KhongGuiLenhMoi(bool isActive, bool autoOnApply)
    {
        SeedForSubmit();
        AddAssessmentTemplate(isActive: isActive, autoOnScreening: false, autoOnApply: autoOnApply);
        AsUser(CandidateId);

        var result = await SubmitHandler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        result.Success.Should().BeTrue();
        _mediator.ReceivedCalls().Should().BeEmpty();
        (await _context.Applications.CountAsync()).Should().Be(1);
    }

    // ===================== Bổ sung: ChangeApplicationStatusHandler =====================

    [Fact]
    public async Task ChangeStatus_DonDaRut_NemBadRequestChuyenTrangThaiKhongHopLe()
    {
        SeedWorld(ApplicationStatus.WITHDRAWN);
        AsUser(EmployerAUserId);

        var act = () => ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "SCREENING"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_INVALID_STATUS_TRANSITION");
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.WITHDRAWN);
        _notificationSender.ReceivedCalls().Should().BeEmpty();
        _emailService.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(ApplicationStatus.APPLIED)]
    [InlineData(ApplicationStatus.SCREENING)]
    [InlineData(ApplicationStatus.SHORTLISTED)]
    public async Task ChangeStatus_LenHiredKhiChuaPhongVan_NemBadRequest(ApplicationStatus from)
    {
        SeedWorld(from);
        AsUser(EmployerAUserId);

        var act = () => ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "HIRED"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_INVALID_STATUS_TRANSITION");
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(from);
    }

    [Fact]
    public async Task ChangeStatus_TuChoi_GuiEmailTrangThaiChungKhongGuiOffer()
    {
        SeedWorld(ApplicationStatus.INTERVIEW);
        AsUser(EmployerAUserId);

        await ChangeHandler().Handle(new ChangeApplicationStatusCommand(1, "REJECTED"), CancellationToken.None);

        await _emailService.Received(1).SendApplicationStatusEmailAsync(
            "uv@mail.vn", "Lê Thị Cúc", "Backend .NET", "Công ty A", "REJECTED", Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _emailService.DidNotReceiveWithAnyArgs().SendOfferLetterEmailAsync(default!, default!, default!, default!, default, default, default, default);
        await _emailService.DidNotReceiveWithAnyArgs().SendShortlistNotificationAsync(default!, default!, default!, default!, default);
    }

    // ===================== Bổ sung: EvaluateApplicationAiCommandHandler =====================

    [Fact]
    public async Task EvaluateAi_DichVuAiNemLoi_KhongLuuKetQuaDoDang()
    {
        var app = SeedWorld();
        var oldTime = new DateTime(2026, 11, 1);
        app.MatchScore = 50;
        app.AiSummary = "Cũ";
        app.AiEvaluatedAt = oldTime;
        await _context.SaveChangesAsync();
        AsUser(1, isAdmin: true);
        _aiService.AnalyzeJobFitAsync(CandidateId, JobId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("AI lỗi"));

        var act = () => EvaluateHandler().Handle(new EvaluateApplicationAiCommand(1), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("AI lỗi");
        _context.ChangeTracker.Clear();
        var saved = await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 1);
        saved.MatchScore.Should().Be(50);
        saved.AiSummary.Should().Be("Cũ");
        saved.AiEvaluatedAt.Should().Be(oldTime);
    }
}
