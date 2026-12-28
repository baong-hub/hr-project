using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.BackgroundServices;

/// <summary>
/// BUG-FLOW-05: thư mời nhận việc PENDING / NEGOTIATING quá hạn phản hồi được tác vụ nền chuyển sang EXPIRED
/// (trước đây chỉ hết hạn khi ứng viên bấm phản hồi sau hạn) và báo cho ứng viên lẫn nhà tuyển dụng.
/// </summary>
public class JobOfferExpiryServiceTests : IDisposable
{
    private const int CandidateUserId = 300, EmployerId = 10, EmployerUserId = 200;

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();

    public JobOfferExpiryServiceTests()
    {
        _context.Users.AddRange(
            new User { Id = CandidateUserId, Email = "uv@a.vn", FullName = "UV" },
            new User { Id = EmployerUserId, Email = "ntd@a.vn", FullName = "NTD" });
        _context.Candidates.Add(new Candidate { Id = CandidateUserId, FullName = "Lê Văn C" });
        _context.Employers.Add(new Employer { Id = EmployerId, UserId = EmployerUserId, CompanyId = 1 });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private JobOfferExpiryService Service() =>
        new(_context, _notificationSender, Substitute.For<ILogger<JobOfferExpiryService>>());

    private void AddOffer(int id, JobOfferStatus status, DateTime expiry, DateTime? deletedAt = null)
    {
        _context.JobOffers.Add(new JobOffer
        {
            Id = id, ApplicationId = id, JobId = 1, CandidateId = CandidateUserId, CreatedByEmployerId = EmployerId,
            PositionTitle = $"Vị trí {id}", Status = status, ExpiryDate = expiry, DeletedAt = deletedAt
        });
        _context.SaveChanges();
    }

    private JobOfferStatus StatusOf(int id) => _context.JobOffers.AsNoTracking().IgnoreQueryFilters().Single(o => o.Id == id).Status;

    [Fact]
    public async Task ThuMoiQuaHan_ChoPhanHoiHoacDangDamPhan_ChuyenExpired()
    {
        AddOffer(1, JobOfferStatus.PENDING, DateTime.Now.AddMinutes(-1));
        AddOffer(2, JobOfferStatus.NEGOTIATING, DateTime.Now.AddDays(-2));

        var count = await Service().ExpireOverdueOffersAsync();

        count.Should().Be(2);
        StatusOf(1).Should().Be(JobOfferStatus.EXPIRED);
        StatusOf(2).Should().Be(JobOfferStatus.EXPIRED);
    }

    [Theory]
    [InlineData(JobOfferStatus.ACCEPTED)]
    [InlineData(JobOfferStatus.DECLINED)]
    [InlineData(JobOfferStatus.CANCELLED)]
    [InlineData(JobOfferStatus.EXPIRED)]
    public async Task ThuMoiDaKetThuc_KhongDoiTrangThai(JobOfferStatus status)
    {
        AddOffer(1, status, DateTime.Now.AddDays(-5));

        var count = await Service().ExpireOverdueOffersAsync();

        count.Should().Be(0);
        StatusOf(1).Should().Be(status);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task ThuMoiConHan_HoacDaXoa_KhongDoi()
    {
        AddOffer(1, JobOfferStatus.PENDING, DateTime.Now.AddHours(1));
        AddOffer(2, JobOfferStatus.PENDING, DateTime.Now.AddDays(-1), deletedAt: DateTime.Now.AddDays(-1));

        var count = await Service().ExpireOverdueOffersAsync();

        count.Should().Be(0);
        StatusOf(1).Should().Be(JobOfferStatus.PENDING);
        StatusOf(2).Should().Be(JobOfferStatus.PENDING);
    }

    [Fact]
    public async Task ThuMoiQuaHan_BaoUngVienVaNhaTuyenDung()
    {
        AddOffer(7, JobOfferStatus.PENDING, DateTime.Now.AddMinutes(-30));

        await Service().ExpireOverdueOffersAsync();

        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateUserId,
            "Thư mời nhận việc đã hết hạn",
            Arg.Is<string>(c => c.Contains("Vị trí 7")),
            NotificationType.OFFER_DECLINED,
            "/candidate/offers/7",
            Arg.Any<CancellationToken>());
        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId,
            "Thư mời nhận việc đã hết hạn",
            Arg.Is<string>(c => c.Contains("Lê Văn C") && c.Contains("Vị trí 7")),
            NotificationType.OFFER_DECLINED,
            "/employer/applications",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChayLanHai_KhongBaoLai()
    {
        AddOffer(1, JobOfferStatus.PENDING, DateTime.Now.AddMinutes(-1));
        await Service().ExpireOverdueOffersAsync();
        _notificationSender.ClearReceivedCalls();

        var count = await Service().ExpireOverdueOffersAsync();

        count.Should().Be(0);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task KhongCoThuMoiQuaHan_TraVe0()
    {
        (await Service().ExpireOverdueOffersAsync()).Should().Be(0);
    }
}
