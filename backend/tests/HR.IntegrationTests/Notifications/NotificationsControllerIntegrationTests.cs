using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Notifications.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Notifications;

[Collection(IntegrationTestCollection.Name)]
public class NotificationsControllerIntegrationTests : IAsyncLifetime
{
    private const int CurrentUserId = 1;
    private const int OtherUserId = 2;

    private readonly HrApiFactory _factory;
    private HttpClient _client = null!;

    public NotificationsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, CurrentUserId, "Current Candidate");
            await TestDatabaseHelper.CreateCandidateAsync(db, OtherUserId, "Other Candidate");
        });
        _client = await _factory.CreateClientForUserAsync(CurrentUserId);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task SeedNotificationsAsync(params Notification[] notifications) => _factory.WithDbAsync(async db =>
    {
        db.Notifications.AddRange(notifications);
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Get_WhenCalled_ShouldReturnNotificationsForCurrentUser()
    {
        // Arrange
        await SeedNotificationsAsync(
            new Notification { Id = 10, UserId = CurrentUserId, Title = "My Notification 1", Content = "Content 1", NotificationType = NotificationType.JOB_ALERT, IsRead = false },
            new Notification { Id = 11, UserId = CurrentUserId, Title = "My Notification 2", Content = "Content 2", NotificationType = NotificationType.APPLICATION_STATUS, IsRead = true },
            new Notification { Id = 12, UserId = OtherUserId, Title = "Other Notification", Content = "Content 3", NotificationType = NotificationType.INTERVIEW_INVITE, IsRead = false });

        // Act
        var response = await _client.GetAsync("/api/v1/notifications");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<NotificationDto>>>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data!.Items.Should().HaveCount(2);
        result.Data.Items.Should().OnlyContain(n => n.Title.StartsWith("My Notification"));
    }

    [Fact]
    public async Task GetUnreadCount_WhenCalled_ShouldReturnCorrectCount()
    {
        // Arrange
        await SeedNotificationsAsync(
            new Notification { Id = 20, UserId = CurrentUserId, Title = "N1", Content = "C1", NotificationType = NotificationType.JOB_ALERT, IsRead = false },
            new Notification { Id = 21, UserId = CurrentUserId, Title = "N2", Content = "C2", NotificationType = NotificationType.APPLICATION_STATUS, IsRead = true },
            new Notification { Id = 22, UserId = CurrentUserId, Title = "N3", Content = "C3", NotificationType = NotificationType.INTERVIEW_INVITE, IsRead = false },
            new Notification { Id = 23, UserId = OtherUserId, Title = "N4", Content = "C4", NotificationType = NotificationType.JOB_ALERT, IsRead = false });

        // Act
        var response = await _client.GetAsync("/api/v1/notifications/unread-count");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<UnreadCountDto>>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data!.Count.Should().Be(2);
    }

    [Fact]
    public async Task PatchRead_WhenValidId_ShouldMarkAsRead()
    {
        // Arrange
        await SeedNotificationsAsync(
            new Notification { Id = 30, UserId = CurrentUserId, Title = "N1", Content = "C1", NotificationType = NotificationType.JOB_ALERT, IsRead = false });

        // Act
        var response = await _client.PatchAsync("/api/v1/notifications/30/read", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.Data.Should().BeTrue();

        var dbNotif = await _factory.WithDbAsync(db => db.Notifications.AsNoTracking().FirstOrDefaultAsync(n => n.Id == 30));
        dbNotif.Should().NotBeNull();
        dbNotif!.IsRead.Should().BeTrue();
    }

    [Fact]
    public async Task PostReadAll_WhenCalled_ShouldMarkAllAsRead()
    {
        // Arrange
        await SeedNotificationsAsync(
            new Notification { Id = 40, UserId = CurrentUserId, Title = "N1", Content = "C1", NotificationType = NotificationType.JOB_ALERT, IsRead = false },
            new Notification { Id = 41, UserId = CurrentUserId, Title = "N2", Content = "C2", NotificationType = NotificationType.APPLICATION_STATUS, IsRead = false },
            new Notification { Id = 42, UserId = OtherUserId, Title = "N3", Content = "C3", NotificationType = NotificationType.INTERVIEW_INVITE, IsRead = false });

        // Act
        var response = await _client.PostAsync("/api/v1/notifications/read-all", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.Data.Should().BeTrue();

        var currentUserUnread = await _factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.UserId == CurrentUserId && !n.IsRead));
        currentUserUnread.Should().Be(0);

        var otherUserUnread = await _factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.UserId == OtherUserId && !n.IsRead));
        otherUserUnread.Should().Be(1);
    }

    [Fact]
    public async Task PatchRead_WhenNotificationBelongsToAnotherUser_ShouldNotMarkItAsRead()
    {
        // Arrange
        await SeedNotificationsAsync(
            new Notification { Id = 50, UserId = OtherUserId, Title = "Not mine", Content = "C1", NotificationType = NotificationType.JOB_ALERT, IsRead = false });

        // Act
        var response = await _client.PatchAsync("/api/v1/notifications/50/read", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var dbNotif = await _factory.WithDbAsync(db => db.Notifications.AsNoTracking().FirstAsync(n => n.Id == 50));
        dbNotif.IsRead.Should().BeFalse();
    }
}
