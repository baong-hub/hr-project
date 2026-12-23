using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using HR.IntegrationTests.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.Notifications;

/// <summary>NOTI-IT-002..018: lỗi/phân trang của 4 endpoint thông báo và đẩy thời gian thực qua /hubs/notifications.</summary>
[Collection(IntegrationTestCollection.Name)]
public class NotificationsEndpointsIntegrationTests : IAsyncLifetime
{
    private const int UserA = 1;
    private const int UserB = 2;

    private readonly HrApiFactory _factory;
    private HttpClient _client = null!;

    public NotificationsEndpointsIntegrationTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, UserA, "Ung vien A");
            await TestDatabaseHelper.CreateCandidateAsync(db, UserB, "Ung vien B");
        });
        _client = await _factory.CreateClientForUserAsync(UserA);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task SeedAsync(int userId, int count) => _factory.WithDbAsync(async db =>
    {
        var start = new DateTime(2026, 12, 1, 8, 0, 0);
        for (var i = 0; i < count; i++)
        {
            db.Notifications.Add(new Notification
            {
                UserId = userId, Title = $"N{i}", Content = "c", NotificationType = NotificationType.JOB_ALERT,
                CreatedAt = start.AddMinutes(i),
            });
        }
        await db.SaveChangesAsync();
    });

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();

    // NOTI-IT-002
    [Fact]
    public async Task Get_ChuaDangNhap_TraVe401()
    {
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/notifications")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // NOTI-IT-003
    [Fact]
    public async Task Get_Trang2_TraDungSoPhanTu()
    {
        await SeedAsync(UserA, 15);

        var response = await _client.GetAsync("/api/v1/notifications?page=2&pageSize=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("items").GetArrayLength().Should().Be(5);
        data.GetProperty("meta").GetProperty("total").GetInt64().Should().Be(15);
        data.GetProperty("meta").GetProperty("page").GetInt32().Should().Be(2);
    }

    // NOTI-IT-004 [BUG-NOTI-01]
    [Fact]
    public async Task Get_Page0_KhongLoi500()
    {
        await SeedAsync(UserA, 3);

        var response = await _client.GetAsync("/api/v1/notifications?page=0");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("meta").GetProperty("page").GetInt32().Should().Be(1);
        data.GetProperty("items").GetArrayLength().Should().Be(3);
    }

    // NOTI-IT-007
    [Fact]
    public async Task GetUnreadCount_ChuaDangNhap_TraVe401()
    {
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/notifications/unread-count")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // NOTI-IT-010
    [Fact]
    public async Task PatchRead_KhongTonTai_TraVe404()
    {
        var response = await _client.PatchAsync("/api/v1/notifications/999999/read", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString().Should().Be("NOTIFICATION_NOT_FOUND");
    }

    // NOTI-IT-011
    [Fact]
    public async Task PatchRead_Id0_TraVe400()
    {
        var response = await _client.PatchAsync("/api/v1/notifications/0/read", null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
    }

    // NOTI-IT-012
    [Fact]
    public async Task PatchRead_ChuaDangNhap_TraVe401()
    {
        (await _factory.CreateAnonymousClient().PatchAsync("/api/v1/notifications/1/read", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // NOTI-IT-014
    [Fact]
    public async Task PostReadAll_KhongCoThongBao_TraVe200()
    {
        var response = await _client.PostAsync("/api/v1/notifications/read-all", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("data").GetBoolean().Should().BeTrue();
    }

    // NOTI-IT-015
    [Fact]
    public async Task PostReadAll_ChuaDangNhap_TraVe401()
    {
        (await _factory.CreateAnonymousClient().PostAsync("/api/v1/notifications/read-all", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task SendViaSenderAsync(int userId, string title)
    {
        using var scope = _factory.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<INotificationSender>();
        await sender.SendNotificationAsync(userId, title, "Noi dung", NotificationType.INTERVIEW_INVITE, "/interviews");
    }

    // NOTI-IT-016
    [Fact]
    public async Task Hub_NguoiDungDangKetNoi_NhanReceiveNotification()
    {
        await using var hub = await RawSignalRClient.ConnectAsync(_factory, "/hubs/notifications", await _factory.GetIdentityAsync(UserA));

        await SendViaSenderAsync(UserA, "Moi phong van");

        var message = await hub.WaitForInvocationAsync("ReceiveNotification", TimeSpan.FromSeconds(5));
        var payload = message.GetProperty("arguments")[0];
        payload.GetProperty("title").GetString().Should().Be("Moi phong van");
        payload.GetProperty("notificationType").GetString().Should().Be("INTERVIEW_INVITE");
        var saved = await _factory.WithDbAsync(db => db.Notifications.AsNoTracking().SingleAsync(n => n.UserId == UserA));
        payload.GetProperty("id").GetInt32().Should().Be(saved.Id);
        saved.Title.Should().Be("Moi phong van");
    }

    // NOTI-IT-017
    [Fact]
    public async Task Hub_ThongBaoNguoiKhac_KhongNhan()
    {
        await using var hub = await RawSignalRClient.ConnectAsync(_factory, "/hubs/notifications", await _factory.GetIdentityAsync(UserA));

        await SendViaSenderAsync(UserB, "Cua B");

        var act = () => hub.WaitForInvocationAsync("ReceiveNotification", TimeSpan.FromSeconds(2));
        var thrown = await act.Should().ThrowAsync<Exception>();
        thrown.Which.Should().Match(e => e is TimeoutException || e is OperationCanceledException);
        (await _factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.UserId == UserB))).Should().Be(1);
    }

    // NOTI-IT-018
    [Fact]
    public async Task Hub_KhongCoToken_TuChoiKetNoi()
    {
        var response = await _factory.CreateAnonymousClient().PostAsync("/hubs/notifications/negotiate?negotiateVersion=1", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
