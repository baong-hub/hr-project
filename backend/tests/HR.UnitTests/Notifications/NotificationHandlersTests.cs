using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Notifications.Commands.MarkAllAsRead;
using HR.Application.Notifications.Commands.MarkAsRead;
using HR.Application.Notifications.Queries.GetNotifications;
using HR.Application.Notifications.Queries.GetUnreadCount;
using HR.Domain.Entities;
using HR.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Notifications;

/// <summary>NOTI-UT-001..007, 011..013, 015..017: handler/validator thông báo trong ứng dụng.</summary>
public class NotificationHandlersTests : IDisposable
{
    private readonly NotificationTestDb _db = NotificationTestDb.Create();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public NotificationHandlersTests() => _currentUser.UserId.Returns(1);

    public void Dispose() => _db.Dispose();

    private async Task SeedAsync(int userId, int count, bool isRead = false, DateTime? baseTime = null, NotificationType type = NotificationType.JOB_ALERT)
    {
        var start = baseTime ?? new DateTime(2026, 12, 1, 8, 0, 0);
        for (var i = 0; i < count; i++)
        {
            _db.Notifications.Add(new Notification
            {
                UserId = userId,
                Title = $"U{userId}-{i}",
                Content = "c",
                NotificationType = type,
                IsRead = isRead,
                CreatedAt = start.AddMinutes(i),
            });
        }
        await _db.SaveChangesAsync();
    }

    private Task<HR.Application.Common.Models.PagedResult<HR.Application.Notifications.Dtos.NotificationDto>> GetAsync(int page = 1, int pageSize = 10) =>
        new GetNotificationsQueryHandler(_db, _currentUser).Handle(new GetNotificationsQuery(page, pageSize), CancellationToken.None);

    // NOTI-UT-001
    [Fact]
    public async Task Handle_ChiLayThongBaoCuaMinh_MoiNhatTruoc()
    {
        await SeedAsync(1, 3);
        await SeedAsync(2, 2);

        var result = await GetAsync();

        result.Items.Should().HaveCount(3);
        result.Items.Should().OnlyContain(n => n.Title.StartsWith("U1-"));
        result.Items.Select(n => n.CreatedAt).Should().BeInDescendingOrder();
        result.Meta.Total.Should().Be(3);
    }

    // NOTI-UT-002
    [Fact]
    public async Task Handle_PhanTrang_TraDungTrang()
    {
        await SeedAsync(1, 15);

        var result = await GetAsync(2, 10);

        result.Items.Should().HaveCount(5);
        result.Meta.Page.Should().Be(2);
        result.Meta.PageSize.Should().Be(10);
        result.Meta.Total.Should().Be(15);
    }

    // NOTI-UT-003
    [Fact]
    public async Task Handle_AnhXaDto_LoaiThongBaoDangChuoi()
    {
        var createdAt = new DateTime(2026, 12, 10, 9, 30, 0);
        _db.Notifications.Add(new Notification
        {
            UserId = 1, Title = "Offer", Content = "Bạn nhận được offer", NotificationType = NotificationType.OFFER_RECEIVED,
            IsRead = true, RedirectUrl = "/offers/3", CreatedAt = createdAt,
        });
        await _db.SaveChangesAsync();

        var dto = (await GetAsync()).Items.Single();

        dto.NotificationType.Should().Be("OFFER_RECEIVED");
        dto.RedirectUrl.Should().Be("/offers/3");
        dto.IsRead.Should().BeTrue();
        dto.CreatedAt.Should().Be(createdAt);
        dto.Title.Should().Be("Offer");
        dto.Content.Should().Be("Bạn nhận được offer");
    }

    // NOTI-UT-004
    [Fact]
    public async Task Handle_KhongCoThongBao_TraRong()
    {
        await SeedAsync(2, 2);

        var result = await GetAsync();

        result.Items.Should().BeEmpty();
        result.Meta.Total.Should().Be(0);
    }

    // NOTI-UT-005 [BUG-NOTI-01]
    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 0)]
    public async Task Handle_TrangKhongHopLe_ChuanHoaVeMacDinh(int page, int pageSize)
    {
        await SeedAsync(1, 12);

        var act = () => GetAsync(page, pageSize);

        var result = (await act.Should().NotThrowAsync()).Subject;
        result.Meta.Page.Should().Be(1);
        result.Meta.PageSize.Should().Be(10);
        result.Items.Should().HaveCount(10);
        result.Meta.Total.Should().Be(12);
    }

    [Fact]
    public async Task Handle_PageSizeQuaLon_GioiHan100()
    {
        await SeedAsync(1, 3);

        var result = await GetAsync(1, 1000);

        result.Meta.PageSize.Should().Be(100);
        result.Items.Should().HaveCount(3);
    }

    // NOTI-UT-006
    [Fact]
    public async Task Handle_DemChuaDocCuaMinh()
    {
        await SeedAsync(1, 2);
        await SeedAsync(1, 1, isRead: true);
        await SeedAsync(2, 3);

        var result = await new GetUnreadCountQueryHandler(_db, _currentUser).Handle(new GetUnreadCountQuery(), CancellationToken.None);

        result.Count.Should().Be(2);
    }

    // NOTI-UT-007
    [Fact]
    public async Task Handle_KhongCoChuaDoc_Tra0()
    {
        await SeedAsync(1, 3, isRead: true);

        var result = await new GetUnreadCountQueryHandler(_db, _currentUser).Handle(new GetUnreadCountQuery(), CancellationToken.None);

        result.Count.Should().Be(0);
    }

    // NOTI-UT-011
    [Fact]
    public async Task Handle_DaDocRoi_TraTrueKhongGhiDb()
    {
        var notification = new Notification { UserId = 1, Title = "t", Content = "c", IsRead = true };
        _db.Notifications.Add(notification);
        await _db.SaveChangesAsync();
        var savesBefore = _db.SaveCount;

        var result = await new MarkAsReadCommandHandler(_db, _currentUser).Handle(new MarkAsReadCommand(notification.Id), CancellationToken.None);

        result.Should().BeTrue();
        _db.SaveCount.Should().Be(savesBefore);
    }

    // NOTI-UT-012
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_IdKhongDuong_CoLoi(int id)
    {
        var result = new MarkAsReadCommandValidator().Validate(new MarkAsReadCommand(id));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(MarkAsReadCommand.Id)
            && e.ErrorMessage == "ID thông báo không hợp lệ.");
    }

    // NOTI-UT-013
    [Fact]
    public void Validate_IdDuong_HopLe()
    {
        new MarkAsReadCommandValidator().Validate(new MarkAsReadCommand(1)).Errors.Should().BeEmpty();
    }

    // NOTI-UT-015
    [Fact]
    public async Task Handle_KhongDongVaoThongBaoNguoiKhac()
    {
        await SeedAsync(1, 1);
        await SeedAsync(2, 2);

        await new MarkAllAsReadCommandHandler(_db, _currentUser).Handle(new MarkAllAsReadCommand(), CancellationToken.None);

        (await _db.Notifications.AsNoTracking().CountAsync(n => n.UserId == 2 && !n.IsRead)).Should().Be(2);
        (await _db.Notifications.AsNoTracking().CountAsync(n => n.UserId == 1 && !n.IsRead)).Should().Be(0);
    }

    // NOTI-UT-016
    [Fact]
    public async Task Handle_KhongCoChuaDoc_TraTrueKhongGhiDb()
    {
        await SeedAsync(1, 2, isRead: true);
        var savesBefore = _db.SaveCount;

        var result = await new MarkAllAsReadCommandHandler(_db, _currentUser).Handle(new MarkAllAsReadCommand(), CancellationToken.None);

        result.Should().BeTrue();
        _db.SaveCount.Should().Be(savesBefore);
    }

    // NOTI-UT-017
    [Fact]
    public void Validate_LenhKhongThamSo_LuonHopLe()
    {
        new MarkAllAsReadCommandValidator().Validate(new MarkAllAsReadCommand()).IsValid.Should().BeTrue();
    }
}
