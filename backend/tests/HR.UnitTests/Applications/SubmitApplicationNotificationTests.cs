using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications.Commands.SubmitApplication;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Applications;

/// <summary>BUG-FLOW-03: ứng viên nộp hồ sơ thì nhà tuyển dụng đăng tin nhận thông báo "Hồ sơ ứng tuyển mới".</summary>
public class SubmitApplicationNotificationTests : IDisposable
{
    private const int CandidateUserId = 300, EmployerId = 10, EmployerUserId = 200, JobId = 1, CvId = 7;

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();

    public SubmitApplicationNotificationTests()
    {
        _currentUser.UserId.Returns(CandidateUserId);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private SubmitApplicationHandler Handler() => new(_context, _currentUser, Substitute.For<IMediator>(), _notificationSender);

    private void Seed(string candidateFullName = "Lê Thị Cúc", bool withEmployer = true)
    {
        _context.Users.Add(new User { Id = CandidateUserId, Email = "uv@mail.vn", FullName = "Tài khoản UV" });
        if (withEmployer)
        {
            _context.Users.Add(new User { Id = EmployerUserId, Email = "ntd@a.vn", FullName = "NTD" });
            _context.Employers.Add(new Employer { Id = EmployerId, UserId = EmployerUserId, CompanyId = 1 });
        }
        _context.Companies.Add(new Company { Id = 1, Name = "Công ty A" });
        _context.Candidates.Add(new Candidate { Id = CandidateUserId, FullName = candidateFullName });
        _context.CandidateCvs.Add(new CandidateCv { Id = CvId, CandidateId = CandidateUserId, CvTitle = "CV chính", FileUrl = "cv.pdf" });
        _context.Jobs.Add(new Job
        {
            Id = JobId, CompanyId = 1, EmployerId = EmployerId, Title = "Backend .NET",
            Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today.AddDays(10)
        });
        _context.SaveChanges();
    }

    [Fact]
    public async Task Submit_HopLe_BaoNtdDangTinKemTenUngVienVaViTri()
    {
        Seed();

        var result = await Handler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        result.Success.Should().BeTrue();
        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId,
            "Hồ sơ ứng tuyển mới",
            Arg.Is<string>(c => c.Contains("Lê Thị Cúc") && c.Contains("Backend .NET")),
            NotificationType.APPLICATION_STATUS,
            "/employer/applications",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_HoSoUngVienChuaCoTen_DungTenTaiKhoan()
    {
        Seed(candidateFullName: "");

        await Handler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId, Arg.Any<string>(), Arg.Is<string>(c => c.StartsWith("Tài khoản UV")),
            Arg.Any<NotificationType>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Submit_TinKhongConNtd_VanNopDuocVaKhongGuiThongBao()
    {
        Seed(withEmployer: false);

        var result = await Handler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        result.Success.Should().BeTrue();
        (await _context.Applications.CountAsync()).Should().Be(1);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task Submit_GuiThongBaoLoi_VanTaoDonThanhCong()
    {
        Seed();
        _notificationSender.SendNotificationAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("SignalR hỏng")));

        var result = await Handler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        result.Success.Should().BeTrue();
        (await _context.Applications.SingleAsync()).Status.Should().Be(ApplicationStatus.APPLIED);
    }

    [Fact]
    public async Task Submit_NopTrung_KhongGuiThongBaoLanHai()
    {
        Seed();
        await Handler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        var act = () => Handler().Handle(new SubmitApplicationCommand(JobId, CvId, null), CancellationToken.None);

        await act.Should().ThrowAsync<HR.Application.Common.Exceptions.ConflictException>();
        await _notificationSender.Received(1).SendNotificationAsync(
            Arg.Any<int>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<NotificationType>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }
}
