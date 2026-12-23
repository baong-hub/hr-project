using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications.Commands.WithdrawApplication;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Applications;

/// <summary>Kiểm thử ứng viên rút hồ sơ: trạng thái cuối, hủy lịch/offer còn hiệu lực, thông báo NTD.</summary>
public class WithdrawApplicationHandlerTests : IDisposable
{
    private const int CandidateId = 300, EmployerId = 10, EmployerUserId = 200, JobId = 1, AppId = 1;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();

    public WithdrawApplicationHandlerTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _currentUser.UserId.Returns(CandidateId);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private WithdrawApplicationCommandHandler Handler() => new(_context, _currentUser, _notificationSender);

    private void Seed(ApplicationStatus status = ApplicationStatus.INTERVIEW, int jobEmployerId = EmployerId)
    {
        _context.Users.Add(new User { Id = EmployerUserId, Email = "ntd@a.vn", FullName = "NTD" });
        _context.Employers.Add(new Employer { Id = EmployerId, UserId = EmployerUserId, CompanyId = 1 });
        _context.Jobs.Add(new Job
        {
            Id = JobId, CompanyId = 1, EmployerId = jobEmployerId, Title = "Backend .NET",
            Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today.AddDays(30)
        });
        _context.Applications.Add(new ApplicationEntity { Id = AppId, JobId = JobId, CandidateId = CandidateId, Status = status });
        _context.SaveChanges();
    }

    private void AddOffer(int id, JobOfferStatus status)
    {
        _context.JobOffers.Add(new JobOffer
        {
            Id = id, ApplicationId = AppId, JobId = JobId, CandidateId = CandidateId, CreatedByEmployerId = EmployerId,
            PositionTitle = "Dev", Status = status
        });
        _context.SaveChanges();
    }

    [Fact]
    public async Task Withdraw_DonKhongTonTai_NemNotFound()
    {
        Seed();

        var act = () => Handler().Handle(new WithdrawApplicationCommand(999, null), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("APPLICATION_NOT_FOUND");
    }

    [Theory]
    [InlineData(ApplicationStatus.REJECTED)]
    [InlineData(ApplicationStatus.WITHDRAWN)]
    public async Task Withdraw_DonDaTuChoiHoacDaRut_NemBadRequestTrangThaiCuoi(ApplicationStatus status)
    {
        Seed(status);

        var act = () => Handler().Handle(new WithdrawApplicationCommand(AppId, null), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_STATUS_FINAL");
        _notificationSender.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Withdraw_ChiHuyLichVaOfferConHieuLuc()
    {
        Seed();
        _context.Interviews.AddRange(
            new Interview { Id = 21, ApplicationId = AppId, InterviewerId = EmployerId, RoundName = "R1", Notes = "Phòng 2", Status = InterviewStatus.INTERVIEW_INVITATION },
            new Interview { Id = 22, ApplicationId = AppId, InterviewerId = EmployerId, RoundName = "R0", Notes = "Xong", Status = InterviewStatus.INTERVIEW_COMPLETED });
        _context.SaveChanges();
        AddOffer(31, JobOfferStatus.NEGOTIATING);
        AddOffer(32, JobOfferStatus.EXPIRED);

        var result = await Handler().Handle(new WithdrawApplicationCommand(AppId, null), CancellationToken.None);

        result.Should().BeTrue();
        _context.ChangeTracker.Clear();
        var invitation = await _context.Interviews.SingleAsync(i => i.Id == 21);
        invitation.Status.Should().Be(InterviewStatus.CANCELLED);
        invitation.Notes.Should().EndWith("[Ứng viên đã rút hồ sơ]");
        var completed = await _context.Interviews.SingleAsync(i => i.Id == 22);
        completed.Status.Should().Be(InterviewStatus.INTERVIEW_COMPLETED);
        completed.Notes.Should().Be("Xong");
        (await _context.JobOffers.SingleAsync(o => o.Id == 31)).Status.Should().Be(JobOfferStatus.DECLINED);
        (await _context.JobOffers.SingleAsync(o => o.Id == 32)).Status.Should().Be(JobOfferStatus.EXPIRED);
    }

    [Fact]
    public async Task Withdraw_CoLyDo_GhiLyDoVaoOfferVaThongBaoNtd()
    {
        Seed();
        AddOffer(31, JobOfferStatus.PENDING);

        await Handler().Handle(new WithdrawApplicationCommand(AppId, "  Đã nhận việc khác  "), CancellationToken.None);

        _context.ChangeTracker.Clear();
        (await _context.JobOffers.SingleAsync(o => o.Id == 31)).CandidateResponseNote.Should().Be("Đã nhận việc khác");
        var app = await _context.Applications.SingleAsync(a => a.Id == AppId);
        app.Status.Should().Be(ApplicationStatus.WITHDRAWN);
        app.UpdatedBy.Should().Be(CandidateId);
        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId,
            "Ứng viên đã rút hồ sơ",
            Arg.Is<string>(c => c.Contains("Backend .NET") && c.Contains(" Lý do: Đã nhận việc khác")),
            NotificationType.APPLICATION_STATUS,
            "/employer/applications",
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Withdraw_KhongCoLyDo_DungGhiChuMacDinh(string? reason)
    {
        Seed();
        AddOffer(31, JobOfferStatus.PENDING);

        await Handler().Handle(new WithdrawApplicationCommand(AppId, reason), CancellationToken.None);

        _context.ChangeTracker.Clear();
        (await _context.JobOffers.SingleAsync(o => o.Id == 31)).CandidateResponseNote.Should().Be("Ứng viên đã rút hồ sơ");
        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId, Arg.Any<string>(), Arg.Is<string>(c => !c.Contains("Lý do:")),
            Arg.Any<NotificationType>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Withdraw_KhongTimThayNtdDangTin_VanThanhCongKhongGuiThongBao()
    {
        Seed(jobEmployerId: 999);

        var result = await Handler().Handle(new WithdrawApplicationCommand(AppId, null), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == AppId)).Status.Should().Be(ApplicationStatus.WITHDRAWN);
        _notificationSender.ReceivedCalls().Should().BeEmpty();
    }
}
