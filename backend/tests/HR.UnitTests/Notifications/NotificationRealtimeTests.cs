using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Hubs;
using HR.API.Services;
using HR.Domain.Enums;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace HR.UnitTests.Notifications;

/// <summary>NOTI-UT-018..025: NotificationSender (lưu DB + đẩy SignalR) và NotificationHub (nhóm theo người dùng).</summary>
public class NotificationRealtimeTests : IDisposable
{
    private readonly NotificationTestDb _db = NotificationTestDb.Create();
    private readonly IHubContext<NotificationHub> _hub = Substitute.For<IHubContext<NotificationHub>>();
    private readonly IClientProxy _proxy = Substitute.For<IClientProxy>();
    private readonly ILogger<NotificationSender> _logger = Substitute.For<ILogger<NotificationSender>>();

    public NotificationRealtimeTests()
    {
        _hub.Clients.User(Arg.Any<string>()).Returns(_proxy);
    }

    public void Dispose() => _db.Dispose();

    private NotificationSender CreateSender() => new(_db, _hub, _logger);

    private bool LoggedError() => _logger.ReceivedCalls().Any(c =>
        c.GetMethodInfo().Name == nameof(ILogger.Log) && (LogLevel)c.GetArguments()[0]! == LogLevel.Error);

    // NOTI-UT-018
    [Fact]
    public async Task SendNotificationAsync_LuuDbVaDayRealtime()
    {
        object?[]? sentArgs = null;
        _proxy.WhenForAnyArgs(p => p.SendCoreAsync(default!, default!, default))
            .Do(ci => sentArgs = ci.ArgAt<object?[]>(1));

        await CreateSender().SendNotificationAsync(7, "Mời phỏng vấn", "Nội dung", NotificationType.INTERVIEW_INVITE, "/interviews");

        var saved = await _db.Notifications.AsNoTracking().SingleAsync();
        saved.UserId.Should().Be(7);
        saved.Title.Should().Be("Mời phỏng vấn");
        saved.Content.Should().Be("Nội dung");
        saved.NotificationType.Should().Be(NotificationType.INTERVIEW_INVITE);
        saved.RedirectUrl.Should().Be("/interviews");
        saved.IsRead.Should().BeFalse();

        _hub.Clients.Received(1).User("7");
        await _proxy.Received(1).SendCoreAsync("ReceiveNotification", Arg.Any<object?[]>(), Arg.Any<CancellationToken>());
        sentArgs.Should().NotBeNull().And.HaveCount(1);
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(sentArgs![0]));
        payload.RootElement.GetProperty("id").GetInt32().Should().Be(saved.Id);
        payload.RootElement.GetProperty("notificationType").GetString().Should().Be("INTERVIEW_INVITE");
        payload.RootElement.GetProperty("isRead").GetBoolean().Should().BeFalse();
        payload.RootElement.GetProperty("redirectUrl").GetString().Should().Be("/interviews");
    }

    // NOTI-UT-019
    [Fact]
    public async Task SendNotificationAsync_DayRealtimeLoi_VanLuuDbVaKhongNemLoi()
    {
        _proxy.SendCoreAsync(Arg.Any<string>(), Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("hub down"));

        var act = () => CreateSender().SendNotificationAsync(7, "t", "c", NotificationType.JOB_ALERT);

        await act.Should().NotThrowAsync();
        (await _db.Notifications.AsNoTracking().CountAsync()).Should().Be(1);
        LoggedError().Should().BeTrue();
    }

    // NOTI-UT-020
    [Fact]
    public async Task SendNotificationAsync_LuuDbLoi_KhongNemLoiVaKhongDay()
    {
        _db.ThrowOnSave = new DbUpdateException("db down");

        var act = () => CreateSender().SendNotificationAsync(7, "t", "c", NotificationType.JOB_ALERT);

        await act.Should().NotThrowAsync();
        await _proxy.DidNotReceiveWithAnyArgs().SendCoreAsync(default!, default!, default);
        LoggedError().Should().BeTrue();
    }

    private static (NotificationHub Hub, IGroupManager Groups) CreateHub(params Claim[] claims)
    {
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns("conn-1");
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
        var groups = Substitute.For<IGroupManager>();
        var hub = new NotificationHub { Context = context, Groups = groups };
        return (hub, groups);
    }

    // NOTI-UT-021
    [Theory]
    [InlineData("userId")]
    [InlineData(ClaimTypes.NameIdentifier)]
    public async Task OnConnectedAsync_CoClaimUserId_VaoNhomCuaMinh(string claimType)
    {
        var (hub, groups) = CreateHub(new Claim(claimType, "5"));

        await hub.OnConnectedAsync();

        await groups.Received(1).AddToGroupAsync("conn-1", "User_5", Arg.Any<CancellationToken>());
    }

    // NOTI-UT-022
    [Theory]
    [InlineData(null)]
    [InlineData("abc")]
    public async Task OnConnectedAsync_KhongCoClaimHopLe_KhongVaoNhom(string? claimValue)
    {
        var (hub, groups) = claimValue == null ? CreateHub() : CreateHub(new Claim("userId", claimValue));

        await hub.OnConnectedAsync();

        await groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }

    // NOTI-UT-023
    [Fact]
    public async Task JoinUserGroup_IdCuaNguoiKhac_NemHubException()
    {
        var (hub, groups) = CreateHub(new Claim(ClaimTypes.NameIdentifier, "5"));

        var act = () => hub.JoinUserGroup(6);

        await act.Should().ThrowAsync<HubException>().WithMessage("Forbidden");
        await groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), "User_6", Arg.Any<CancellationToken>());
    }

    // NOTI-UT-024
    [Fact]
    public async Task JoinUserGroup_IdCuaMinh_VaoNhom()
    {
        var (hub, groups) = CreateHub(new Claim(ClaimTypes.NameIdentifier, "5"));

        await hub.JoinUserGroup(5);

        await groups.Received(1).AddToGroupAsync("conn-1", "User_5", Arg.Any<CancellationToken>());
    }

    // NOTI-UT-025
    [Fact]
    public async Task OnDisconnectedAsync_RoiNhom()
    {
        var (hub, groups) = CreateHub(new Claim("userId", "5"));

        await hub.OnDisconnectedAsync(null);

        await groups.Received(1).RemoveFromGroupAsync("conn-1", "User_5", Arg.Any<CancellationToken>());
    }
}
