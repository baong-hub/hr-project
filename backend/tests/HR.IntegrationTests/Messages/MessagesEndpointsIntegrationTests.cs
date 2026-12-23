using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Messages;

/// <summary>
/// 7 endpoint /api/v1/messages và kết nối /hubs/chat.
/// Dữ liệu: công ty X = 100 (NTD user 20), công ty Y = 101 (NTD user 21), ứng viên A = user 2, ứng viên B = user 3;
/// A nộp đơn 50 (APPLIED) vào tin 50 của công ty X.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class MessagesEndpointsIntegrationTests : IAsyncLifetime
{
    private const int EmployerX = 20, EmployerY = 21, CandidateA = 2, CandidateB = 3, AppId = 50, JobId = 50;

    private readonly HrApiFactory _factory;

    public MessagesEndpointsIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Chat Corp X");
            await TestDatabaseHelper.CreateCompanyAsync(db, 101, "Chat Corp Y");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerX, employerId: EmployerX, companyId: 100);
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerY, employerId: EmployerY, companyId: 101);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateA, "Ứng viên A");
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateB, "Ứng viên B");
            var cv = new CandidateCv { Id = 1, CandidateId = CandidateA, CvTitle = "CV", FileUrl = "http://localhost/cv.pdf" };
            db.CandidateCvs.Add(cv);
            db.Jobs.Add(TestDatabaseHelper.NewJob(JobId, 100, EmployerX, "Integration Chat Dev"));
            await db.SaveChangesAsync();
            db.Applications.Add(new HR.Domain.Entities.Application
            {
                Id = AppId, JobId = JobId, CandidateId = CandidateA, CandidateCvId = cv.Id, Status = ApplicationStatus.APPLIED,
            });
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ───────────── Tiện ích ─────────────

    private Task<int> SeedConversationAsync(int candidateUserId, int employerUserId, int candidateUnread = 0, int employerUnread = 0,
        DateTime? lastMessageAt = null) => _factory.WithDbAsync(async db =>
    {
        var convo = new Conversation
        {
            CandidateUserId = candidateUserId, EmployerUserId = employerUserId, CandidateUnreadCount = candidateUnread,
            EmployerUnreadCount = employerUnread, LastMessageAt = lastMessageAt ?? DateTime.Now, LastMessageContent = "seed",
        };
        db.Conversations.Add(convo);
        await db.SaveChangesAsync();
        return convo.Id;
    });

    private Task SeedMessageAsync(int conversationId, int senderId, string content, DateTime sentAt) => _factory.WithDbAsync(async db =>
    {
        db.ChatMessages.Add(new ChatMessage { ConversationId = conversationId, SenderId = senderId, Content = content, SentAt = sentAt });
        await db.SaveChangesAsync();
    });

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<JsonElement>>())!.Data;
    }

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())?.Error?.Code;

    // ───────────── GET /conversations ─────────────

    // MSG-IT-001
    [Fact]
    public async Task GetConversations_ChiTraCuaMinh()
    {
        await SeedConversationAsync(CandidateA, EmployerX, candidateUnread: 2, employerUnread: 7);
        await SeedConversationAsync(CandidateA, EmployerY, candidateUnread: 1);
        await SeedConversationAsync(CandidateB, EmployerX, candidateUnread: 9);
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var data = await DataAsync(await client.GetAsync("/api/v1/messages/conversations"));

        data.GetArrayLength().Should().Be(2);
        data.EnumerateArray().Should().OnlyContain(c => c.GetProperty("candidateUserId").GetInt32() == CandidateA);
        data.EnumerateArray().Select(c => c.GetProperty("unreadCount").GetInt32()).Should().BeEquivalentTo([2, 1]);
    }

    // MSG-IT-002
    [Fact]
    public async Task GetConversations_HoiThoaiTrung_DuocGop()
    {
        var now = DateTime.Now;
        var older = await SeedConversationAsync(CandidateA, EmployerX, lastMessageAt: now.AddHours(-2));
        var newer = await SeedConversationAsync(CandidateA, EmployerX, lastMessageAt: now.AddHours(-1));
        await SeedMessageAsync(older, EmployerX, "cũ", now.AddHours(-2));
        await SeedMessageAsync(newer, EmployerX, "mới", now.AddHours(-1));
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var data = await DataAsync(await client.GetAsync("/api/v1/messages/conversations"));

        data.GetArrayLength().Should().Be(1);
        data[0].GetProperty("id").GetInt32().Should().Be(newer);
        await _factory.WithDbAsync(async db =>
        {
            (await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == older)).DeletedAt.Should().NotBeNull();
            (await db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == newer).CountAsync()).Should().Be(2);
            (await db.ChatMessages.AsNoTracking().AnyAsync(m => m.ConversationId == older)).Should().BeFalse();
        });
    }

    // MSG-IT-003
    [Fact]
    public async Task GetConversations_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/messages/conversations");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── GET /conversations/{id} ─────────────

    // MSG-IT-004
    [Fact]
    public async Task GetConversationById_NguoiThamGia_TraTinNhanVaResetUnread()
    {
        var now = DateTime.Now;
        var id = await SeedConversationAsync(CandidateA, EmployerX, candidateUnread: 2);
        await SeedMessageAsync(id, EmployerX, "2", now.AddMinutes(-2));
        await SeedMessageAsync(id, CandidateA, "3", now.AddMinutes(-1));
        await SeedMessageAsync(id, EmployerX, "1", now.AddMinutes(-3));
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var data = await DataAsync(await client.GetAsync($"/api/v1/messages/conversations/{id}"));

        data.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()).Should().Equal("1", "2", "3");
        (await _factory.WithDbAsync(db => db.Conversations.AsNoTracking().SingleAsync(c => c.Id == id)))
            .CandidateUnreadCount.Should().Be(0);
    }

    // MSG-IT-005
    [Fact]
    public async Task GetConversationById_NguoiNgoai_TraVe404()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX);
        var client = await _factory.CreateClientForUserAsync(CandidateB);

        var response = await client.GetAsync($"/api/v1/messages/conversations/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("CONVERSATION_NOT_FOUND");
    }

    // MSG-IT-006
    [Fact]
    public async Task GetConversationById_ChuaDangNhap_TraVe401()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX);

        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/messages/conversations/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── GET /by-application/{id} ─────────────

    // MSG-IT-007
    [Fact]
    public async Task GetByApplication_NhaTuyenDung_TaoHoiThoai()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerX);

        var data = await DataAsync(await client.GetAsync($"/api/v1/messages/by-application/{AppId}"));

        var conversationId = data.GetProperty("conversationId").GetInt32();
        conversationId.Should().BeGreaterThan(0);
        var convo = await _factory.WithDbAsync(db => db.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId));
        convo.CandidateUserId.Should().Be(CandidateA);
        convo.ApplicationId.Should().Be(AppId);
    }

    // MSG-IT-008
    [Fact]
    public async Task GetByApplication_CongTyKhac_TraVe404()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerY);

        var response = await client.GetAsync($"/api/v1/messages/by-application/{AppId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("APPLICATION_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.Conversations.CountAsync())).Should().Be(0);
    }

    // MSG-IT-010
    [Fact]
    public async Task GetByApplication_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/messages/by-application/{AppId}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── POST /send ─────────────

    // MSG-IT-011
    [Fact]
    public async Task SendMessage_ThanhCong_LuuTinVaThongBao()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX, employerUnread: 1);
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var data = await DataAsync(await client.PostAsJsonAsync("/api/v1/messages/send", new { conversationId = id, content = "Chào anh" }));

        data.GetProperty("isMine").GetBoolean().Should().BeTrue();
        await _factory.WithDbAsync(async db =>
        {
            (await db.ChatMessages.AsNoTracking().SingleAsync()).Content.Should().Be("Chào anh");
            (await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == id)).EmployerUnreadCount.Should().Be(2);
            var notification = await db.Notifications.AsNoTracking().SingleAsync();
            notification.UserId.Should().Be(EmployerX);
            notification.NotificationType.Should().Be(NotificationType.CHAT_MESSAGE);
        });
    }

    // MSG-IT-012
    [Fact]
    public async Task SendMessage_NoiDungRong_TraVe400()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX);
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/messages/send", new { conversationId = id, content = "  " });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_CONTENT");
    }

    // MSG-IT-013
    [Fact]
    public async Task SendMessage_HoiThoaiNguoiKhac_TraVe404()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX);
        var client = await _factory.CreateClientForUserAsync(CandidateB);

        var response = await client.PostAsJsonAsync("/api/v1/messages/send", new { conversationId = id, content = "Chen ngang" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("CONVERSATION_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.ChatMessages.CountAsync())).Should().Be(0);
    }

    // MSG-IT-014
    [Fact]
    public async Task SendMessage_ChuaDangNhap_TraVe401()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX);

        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/messages/send", new { conversationId = id, content = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // MSG-IT-015
    [Fact]
    public async Task SendMessage_NguoiNhanDangKetNoi_NhanReceiveMessage()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX);
        var employerIdentity = await _factory.GetIdentityAsync(EmployerX);
        await using var hub = await RawSignalRClient.ConnectAsync(_factory, "/hubs/chat", employerIdentity);
        var join = await hub.InvokeAsync("JoinConversation", id);
        join.TryGetProperty("error", out _).Should().BeFalse(join.ToString());
        var candidate = await _factory.CreateClientForUserAsync(CandidateA);

        (await candidate.PostAsJsonAsync("/api/v1/messages/send", new { conversationId = id, content = "Tin realtime" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var message = await hub.WaitForInvocationAsync("ReceiveMessage", TimeSpan.FromSeconds(2));
        message.GetProperty("arguments")[0].GetProperty("content").GetString().Should().Be("Tin realtime");
    }

    // ───────────── POST /conversations/{id}/read ─────────────

    // MSG-IT-016
    [Fact]
    public async Task MarkAsRead_NguoiThamGia_ResetUnread()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX, candidateUnread: 1, employerUnread: 3);
        var client = await _factory.CreateClientForUserAsync(EmployerX);

        var data = await DataAsync(await client.PostAsync($"/api/v1/messages/conversations/{id}/read", null));

        data.GetBoolean().Should().BeTrue();
        var convo = await _factory.WithDbAsync(db => db.Conversations.AsNoTracking().SingleAsync(c => c.Id == id));
        convo.EmployerUnreadCount.Should().Be(0);
        convo.CandidateUnreadCount.Should().Be(1);
    }

    // MSG-IT-017
    [Fact]
    public async Task MarkAsRead_NguoiNgoai_TraVe404()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX, employerUnread: 3);
        var client = await _factory.CreateClientForUserAsync(EmployerY);

        var response = await client.PostAsync($"/api/v1/messages/conversations/{id}/read", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("CONVERSATION_NOT_FOUND");
    }

    // MSG-IT-018
    [Fact]
    public async Task MarkAsRead_ChuaDangNhap_TraVe401()
    {
        var id = await SeedConversationAsync(CandidateA, EmployerX);

        var response = await _factory.CreateAnonymousClient().PostAsync($"/api/v1/messages/conversations/{id}/read", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── POST /shortlist-and-chat ─────────────

    // MSG-IT-019
    [Fact]
    public async Task ShortlistAndChat_ThanhCong()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerX);

        var data = await DataAsync(await client.PostAsJsonAsync("/api/v1/messages/shortlist-and-chat", new { applicationId = AppId }));

        data.GetProperty("status").GetString().Should().Be("SHORTLISTED");
        data.GetProperty("conversationId").GetInt32().Should().BeGreaterThan(0);
        await _factory.WithDbAsync(async db =>
        {
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == AppId)).Status.Should().Be(ApplicationStatus.SHORTLISTED);
            (await db.ChatMessages.CountAsync()).Should().Be(1);
            (await db.Notifications.AsNoTracking().SingleAsync()).UserId.Should().Be(CandidateA);
        });
    }

    // MSG-IT-020
    [Fact]
    public async Task ShortlistAndChat_UngVien_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/messages/shortlist-and-chat", new { applicationId = AppId });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Applications.AsNoTracking().SingleAsync(a => a.Id == AppId)))
            .Status.Should().Be(ApplicationStatus.APPLIED);
    }

    // MSG-IT-021
    [Fact]
    public async Task ShortlistAndChat_CongTyKhac_TraVe404()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerY);

        var response = await client.PostAsJsonAsync("/api/v1/messages/shortlist-and-chat", new { applicationId = AppId });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("APPLICATION_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.Applications.AsNoTracking().SingleAsync(a => a.Id == AppId)))
            .Status.Should().Be(ApplicationStatus.APPLIED);
    }

    // MSG-IT-023
    [Fact]
    public async Task ShortlistAndChat_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/messages/shortlist-and-chat", new { applicationId = AppId });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── POST /get-or-create-direct ─────────────

    // MSG-IT-024
    [Fact]
    public async Task GetOrCreateDirect_NhaTuyenDung_TaoMotLan()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerX);

        var first = await DataAsync(await client.PostAsJsonAsync("/api/v1/messages/get-or-create-direct", new { candidateUserId = CandidateB, jobId = JobId }));
        var second = await DataAsync(await client.PostAsJsonAsync("/api/v1/messages/get-or-create-direct", new { candidateUserId = CandidateB, jobId = JobId }));

        var id = first.GetProperty("conversationId").GetInt32();
        second.GetProperty("conversationId").GetInt32().Should().Be(id);
        (await _factory.WithDbAsync(db => db.ChatMessages.CountAsync(m => m.ConversationId == id))).Should().Be(1);
    }

    // MSG-IT-025
    [Fact]
    public async Task GetOrCreateDirect_UngVien_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var response = await client.PostAsJsonAsync("/api/v1/messages/get-or-create-direct", new { candidateUserId = CandidateB });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Conversations.CountAsync())).Should().Be(0);
    }

    // MSG-IT-026
    [Fact]
    public async Task GetOrCreateDirect_KhongTonTai_TraVe404()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerX);

        var response = await client.PostAsJsonAsync("/api/v1/messages/get-or-create-direct", new { candidateUserId = 999999 });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("CANDIDATE_NOT_FOUND");
    }
}

/// <summary>
/// Client SignalR tối giản (giao thức JSON qua WebSocket của TestServer, bỏ bước negotiate) — dự án test chưa có
/// gói Microsoft.AspNetCore.SignalR.Client. Danh tính gửi qua header của TestAuthHandler.
/// </summary>
internal sealed class RawSignalRClient : IAsyncDisposable
{
    private const char RecordSeparator = '\u001e';
    private readonly WebSocket _socket;
    private readonly StringBuilder _buffer = new();
    private int _invocationId;

    private RawSignalRClient(WebSocket socket) => _socket = socket;

    public static async Task<RawSignalRClient> ConnectAsync(HrApiFactory factory, string path, TestUser user)
    {
        var wsClient = factory.Server.CreateWebSocketClient();
        wsClient.ConfigureRequest = request => request.Headers[TestAuthHandler.UserHeader] = user.ToHeaderValue();
        var uri = new UriBuilder(new Uri(factory.Server.BaseAddress, path.TrimStart('/'))) { Scheme = "ws" }.Uri;
        var socket = await wsClient.ConnectAsync(uri, CancellationToken.None);
        var client = new RawSignalRClient(socket);
        await client.SendAsync("{\"protocol\":\"json\",\"version\":1}");
        var handshake = await client.ReceiveAsync(TimeSpan.FromSeconds(5));
        handshake.TryGetProperty("error", out var error).Should().BeFalse(error.ToString());
        return client;
    }

    /// <summary>Gọi method của hub, chờ kết quả (message type 3).</summary>
    public async Task<JsonElement> InvokeAsync(string target, params object[] args)
    {
        var id = (++_invocationId).ToString();
        await SendAsync(JsonSerializer.Serialize(new { type = 1, invocationId = id, target, arguments = args }));
        while (true)
        {
            var msg = await ReceiveAsync(TimeSpan.FromSeconds(5));
            if (msg.GetProperty("type").GetInt32() == 3 && msg.GetProperty("invocationId").GetString() == id) return msg;
        }
    }

    /// <summary>Chờ server gọi client method <paramref name="target"/> (message type 1).</summary>
    public async Task<JsonElement> WaitForInvocationAsync(string target, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException($"Không nhận được {target} trong {timeout}.");
            var msg = await ReceiveAsync(remaining);
            if (msg.GetProperty("type").GetInt32() == 1 && msg.GetProperty("target").GetString() == target) return msg;
        }
    }

    private Task SendAsync(string json) =>
        _socket.SendAsync(Encoding.UTF8.GetBytes(json + RecordSeparator), WebSocketMessageType.Text, true, CancellationToken.None);

    private async Task<JsonElement> ReceiveAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var chunk = new byte[8192];
        while (true)
        {
            var text = _buffer.ToString();
            var sep = text.IndexOf(RecordSeparator);
            if (sep >= 0)
            {
                _buffer.Remove(0, sep + 1);
                return JsonDocument.Parse(text[..sep]).RootElement.Clone();
            }
            var result = await _socket.ReceiveAsync(chunk, cts.Token);
            if (result.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("Hub đã đóng kết nối.");
            _buffer.Append(Encoding.UTF8.GetString(chunk, 0, result.Count));
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }
        catch
        {
            // bỏ qua lỗi đóng kết nối
        }
        _socket.Dispose();
    }
}
