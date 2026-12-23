using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Controllers;
using HR.API.Hubs;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Messages;

/// <summary>
/// Các action của MessagesController (gọi trực tiếp, DbContext InMemory).
/// Dữ liệu mẫu: công ty X = 300 (NTD user 30, employer 300), công ty Y = 301 (NTD user 35, employer 301),
/// ứng viên user 40 (Candidate 40), tin 300 "Backend" của X, đơn 300 của ứng viên 40 vào tin 300.
/// </summary>
public class MessagesControllerFlowTests : IDisposable
{
    private const int EmployerX = 30, EmployerY = 35, CandidateA = 40, Outsider = 99;
    private const int CompanyX = 300, CompanyY = 301, JobX = 300, AppX = 300;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();
    private readonly IHubContext<ChatHub> _chatHub = Substitute.For<IHubContext<ChatHub>>();
    private readonly IHubContext<NotificationHub> _notificationHub = Substitute.For<IHubContext<NotificationHub>>();
    private readonly MessagesController _controller;

    public MessagesControllerFlowTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _controller = new MessagesController(_context, _currentUser, _emailService, _chatHub, _notificationHub)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        _currentUser.IsAdmin.Returns(false);
        Seed();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // ───────────── Dữ liệu & tiện ích ─────────────

    private void Seed()
    {
        _context.Companies.AddRange(
            new Company { Id = CompanyX, Code = "CX", Name = "Công ty X" },
            new Company { Id = CompanyY, Code = "CY", Name = "Công ty Y" });
        AddUser(EmployerX, "NTD X");
        AddUser(EmployerY, "NTD Y");
        AddUser(CandidateA, "Nguyễn Văn A");
        AddUser(Outsider, "Người ngoài");
        _context.Employers.AddRange(
            new Employer { Id = 300, UserId = EmployerX, CompanyId = CompanyX, Position = "HR" },
            new Employer { Id = 301, UserId = EmployerY, CompanyId = CompanyY, Position = "HR" });
        _context.Candidates.Add(new Candidate { Id = CandidateA, FullName = "Hồ sơ A" });
        _context.Jobs.Add(NewJob(JobX, CompanyX, 300, "Backend"));
        _context.Applications.Add(new ApplicationEntity { Id = AppX, JobId = JobX, CandidateId = CandidateA, Status = ApplicationStatus.APPLIED });
        _context.SaveChanges();
    }

    private User AddUser(int id, string? fullName, string? email = null)
    {
        var user = new User { Id = id, Username = $"u{id}", Email = email ?? $"u{id}@example.com", FullName = fullName, PasswordHash = "x" };
        _context.Users.Add(user);
        return user;
    }

    private static Job NewJob(int id, int companyId, int employerId, string title) => new()
    {
        Id = id, CompanyId = companyId, EmployerId = employerId, Title = title, Description = "D", Requirements = "R",
        City = "Hà Nội", Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today.AddDays(10)
    };

    private Conversation AddConversation(int candidateUserId, int employerUserId, int candidateUnread = 0, int employerUnread = 0,
        DateTime? lastMessageAt = null, DateTime? deletedAt = null, int? applicationId = null, int? jobId = null)
    {
        var convo = new Conversation
        {
            CandidateUserId = candidateUserId, EmployerUserId = employerUserId, CandidateUnreadCount = candidateUnread,
            EmployerUnreadCount = employerUnread, LastMessageAt = lastMessageAt ?? DateTime.Now, DeletedAt = deletedAt,
            ApplicationId = applicationId, JobId = jobId, LastMessageContent = "cũ"
        };
        _context.Conversations.Add(convo);
        _context.SaveChanges();
        return convo;
    }

    private ChatMessage AddMessage(int conversationId, int senderId, string content, DateTime sentAt, DateTime? deletedAt = null)
    {
        var msg = new ChatMessage { ConversationId = conversationId, SenderId = senderId, Content = content, SentAt = sentAt, DeletedAt = deletedAt };
        _context.ChatMessages.Add(msg);
        _context.SaveChanges();
        return msg;
    }

    private void ActAs(int userId) => _currentUser.UserId.Returns(userId);

    private static JsonElement Data(IActionResult result)
    {
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var data = ok.Value!.GetType().GetProperty("Data")!.GetValue(ok.Value);
        return JsonSerializer.SerializeToElement(data);
    }

    private static string? ErrorCode(IActionResult result)
    {
        var value = ((ObjectResult)result).Value!;
        var error = (ApiError?)value.GetType().GetProperty("Error")!.GetValue(value);
        return error?.Code;
    }

    private async Task<T> Reload<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        _context.ChangeTracker.Clear();
        return await query(_context);
    }

    // ───────────── GetConversations ─────────────

    // MSG-UT-002
    [Fact]
    public async Task GetConversations_ChiTraHoiThoaiCuaMinh_MoiNhatTruoc()
    {
        AddUser(31, "NTD 31"); AddUser(32, "NTD 32"); AddUser(33, "NTD 33"); AddUser(41, "UV 41");
        _context.SaveChanges();
        var now = DateTime.Now;
        var c1 = AddConversation(CandidateA, EmployerX, lastMessageAt: now.AddHours(-3));
        var c2 = AddConversation(CandidateA, 31, lastMessageAt: now.AddHours(-1));
        var c3 = AddConversation(CandidateA, 32, lastMessageAt: now.AddHours(-2));
        AddConversation(41, EmployerX, lastMessageAt: now);
        AddConversation(CandidateA, 33, lastMessageAt: now, deletedAt: now);
        ActAs(CandidateA);

        var data = Data(await _controller.GetConversations());

        data.EnumerateArray().Select(c => c.GetProperty("Id").GetInt32()).Should().Equal(c2.Id, c3.Id, c1.Id);
    }

    // MSG-UT-003
    [Fact]
    public async Task GetConversations_UnreadCountTheoPhiaNguoiXem()
    {
        AddConversation(CandidateA, EmployerX, candidateUnread: 2, employerUnread: 5);

        ActAs(CandidateA);
        Data(await _controller.GetConversations())[0].GetProperty("UnreadCount").GetInt32().Should().Be(2);
        ActAs(EmployerX);
        Data(await _controller.GetConversations())[0].GetProperty("UnreadCount").GetInt32().Should().Be(5);
    }

    // MSG-UT-004
    [Fact]
    public async Task GetConversations_HoiThoaiTrung_GopVaoHoiThoaiMoiNhat()
    {
        var now = DateTime.Now;
        var a = AddConversation(CandidateA, EmployerX, candidateUnread: 1, lastMessageAt: now.AddHours(-2));
        var b = AddConversation(CandidateA, EmployerX, candidateUnread: 2, lastMessageAt: now.AddHours(-1));
        AddMessage(a.Id, EmployerX, "A1", now.AddHours(-3));
        AddMessage(a.Id, EmployerX, "A2", now.AddHours(-2));
        AddMessage(b.Id, EmployerX, "B mới nhất", now.AddHours(-1));
        ActAs(CandidateA);

        var data = Data(await _controller.GetConversations());

        data.GetArrayLength().Should().Be(1);
        data[0].GetProperty("Id").GetInt32().Should().Be(b.Id);
        data[0].GetProperty("LastMessageContent").GetString().Should().Be("B mới nhất");
        var primary = await Reload(db => db.Conversations.SingleAsync(c => c.Id == b.Id));
        primary.CandidateUnreadCount.Should().Be(3);
        (await _context.ChatMessages.CountAsync(m => m.ConversationId == b.Id)).Should().Be(3);
        (await _context.Conversations.SingleAsync(c => c.Id == a.Id)).DeletedAt.Should().NotBeNull();
    }

    // MSG-UT-005
    [Fact]
    public async Task GetConversations_KemDanhSachDonUngTuyenTaiCongTy()
    {
        _context.Jobs.AddRange(NewJob(301, CompanyX, 300, "Frontend"), NewJob(302, CompanyY, 301, "Tester"));
        _context.Applications.AddRange(
            new ApplicationEntity { Id = 301, JobId = 301, CandidateId = CandidateA, AppliedAt = DateTime.Now.AddDays(1) },
            new ApplicationEntity { Id = 302, JobId = 302, CandidateId = CandidateA, AppliedAt = DateTime.Now.AddDays(2) });
        _context.Applications.Single(x => x.Id == AppX).AppliedAt = DateTime.Now.AddDays(-1);
        _context.SaveChanges();
        AddConversation(CandidateA, EmployerX);
        ActAs(CandidateA);

        var convo = Data(await _controller.GetConversations())[0];

        convo.GetProperty("AppliedJobs").EnumerateArray().Select(a => a.GetProperty("applicationId").GetInt32())
            .Should().Equal(301, AppX);
        convo.GetProperty("JobTitle").GetString().Should().Be("Frontend");
    }

    // MSG-UT-006
    [Theory]
    [InlineData("Hồ sơ A", "Nguyễn Văn A", "Hồ sơ A")]
    [InlineData("", "Nguyễn Văn A", "Nguyễn Văn A")]
    [InlineData("", "", "Ứng viên")]
    public async Task GetConversations_TenLuiTheoThuTu(string profileName, string accountName, string expected)
    {
        _context.Candidates.Single(c => c.Id == CandidateA).FullName = profileName;
        _context.Users.Single(u => u.Id == CandidateA).FullName = accountName;
        _context.SaveChanges();
        AddConversation(CandidateA, EmployerX);
        ActAs(EmployerX);

        Data(await _controller.GetConversations())[0].GetProperty("CandidateName").GetString().Should().Be(expected);
    }

    // ───────────── GetConversationById ─────────────

    // MSG-UT-007
    [Fact]
    public async Task GetConversationById_NguoiNgoai_TraNotFound()
    {
        var convo = AddConversation(CandidateA, EmployerX);
        ActAs(Outsider);

        var result = await _controller.GetConversationById(convo.Id);

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("CONVERSATION_NOT_FOUND");
    }

    // MSG-UT-008
    [Fact]
    public async Task GetConversationById_DaXoaMem_TraNotFound()
    {
        var convo = AddConversation(CandidateA, EmployerX, deletedAt: DateTime.Now);
        ActAs(CandidateA);

        var result = await _controller.GetConversationById(convo.Id);

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("CONVERSATION_NOT_FOUND");
    }

    // MSG-UT-009
    [Fact]
    public async Task GetConversationById_TraTinNhanTheoThuTuVaIsMine()
    {
        // Lùi tên người gửi: ứng viên không có họ tên tài khoản → tên hồ sơ; NTD không có họ tên → tên công ty
        _context.Users.Single(u => u.Id == CandidateA).FullName = "";
        _context.Users.Single(u => u.Id == EmployerX).FullName = null;
        _context.SaveChanges();
        var convo = AddConversation(CandidateA, EmployerX);
        var now = DateTime.Now;
        var m2 = AddMessage(convo.Id, EmployerX, "2", now.AddMinutes(-2));
        var m3 = AddMessage(convo.Id, CandidateA, "3", now.AddMinutes(-1));
        var m1 = AddMessage(convo.Id, CandidateA, "1", now.AddMinutes(-3));
        AddMessage(convo.Id, CandidateA, "đã xoá", now, deletedAt: now);
        ActAs(CandidateA);

        var messages = Data(await _controller.GetConversationById(convo.Id)).GetProperty("Messages").EnumerateArray().ToList();

        messages.Select(m => m.GetProperty("Id").GetInt32()).Should().Equal(m1.Id, m2.Id, m3.Id);
        messages.Select(m => m.GetProperty("IsMine").GetBoolean()).Should().Equal(true, false, true);
        messages[0].GetProperty("SenderName").GetString().Should().Be("Hồ sơ A");
        messages[1].GetProperty("SenderName").GetString().Should().Be("Công ty X");
    }

    [Fact]
    public async Task GetConversationById_NguoiGuiKhongCoTen_LuiVeThanhVien()
    {
        AddUser(50, null);
        _context.Users.Single(u => u.Id == EmployerX).FullName = "NTD X";
        _context.SaveChanges();
        var convo = AddConversation(CandidateA, EmployerX);
        AddMessage(convo.Id, EmployerX, "a", DateTime.Now.AddMinutes(-1));
        AddMessage(convo.Id, 50, "b", DateTime.Now);
        ActAs(CandidateA);

        var messages = Data(await _controller.GetConversationById(convo.Id)).GetProperty("Messages").EnumerateArray().ToList();

        messages.Select(m => m.GetProperty("SenderName").GetString()).Should().Equal("NTD X", "Thành viên");
    }

    // MSG-UT-010
    [Fact]
    public async Task GetConversationById_UngVienXem_ResetUnreadPhiaUngVien()
    {
        var convo = AddConversation(CandidateA, EmployerX, candidateUnread: 3, employerUnread: 2);
        ActAs(CandidateA);

        (await _controller.GetConversationById(convo.Id)).Should().BeOfType<OkObjectResult>();

        var saved = await Reload(db => db.Conversations.SingleAsync(c => c.Id == convo.Id));
        saved.CandidateUnreadCount.Should().Be(0);
        saved.EmployerUnreadCount.Should().Be(2);
    }

    // MSG-UT-011
    [Fact]
    public async Task GetConversationById_NhaTuyenDungXem_ResetUnreadPhiaNhaTuyenDung()
    {
        var convo = AddConversation(CandidateA, EmployerX, candidateUnread: 3, employerUnread: 2);
        ActAs(EmployerX);

        (await _controller.GetConversationById(convo.Id)).Should().BeOfType<OkObjectResult>();

        var saved = await Reload(db => db.Conversations.SingleAsync(c => c.Id == convo.Id));
        saved.EmployerUnreadCount.Should().Be(0);
        saved.CandidateUnreadCount.Should().Be(3);
    }

    // ───────────── GetOrCreateByApplication ─────────────

    // MSG-UT-012
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetOrCreateByApplication_DonKhongTonTaiHoacDaXoa_TraNotFound(bool softDeleted)
    {
        var appId = 404;
        if (softDeleted)
        {
            _context.Applications.Single(a => a.Id == AppX).DeletedAt = DateTime.Now;
            _context.SaveChanges();
            appId = AppX;
        }
        ActAs(EmployerX);

        var result = await _controller.GetOrCreateByApplication(appId);

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("APPLICATION_NOT_FOUND");
        (await _context.Conversations.CountAsync()).Should().Be(0);
    }

    // MSG-UT-013
    [Fact]
    public async Task GetOrCreateByApplication_NhaTuyenDungCongTyKhac_TraNotFound()
    {
        ActAs(EmployerY);

        var result = await _controller.GetOrCreateByApplication(AppX);

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("APPLICATION_NOT_FOUND");
        (await _context.Conversations.CountAsync()).Should().Be(0);
    }

    // MSG-UT-014
    [Fact]
    public async Task GetOrCreateByApplication_ChuaCoHoiThoai_TaoMoi()
    {
        ActAs(CandidateA);

        var data = Data(await _controller.GetOrCreateByApplication(AppX));

        var convo = await _context.Conversations.SingleAsync();
        data.GetProperty("conversationId").GetInt32().Should().Be(convo.Id);
        convo.ApplicationId.Should().Be(AppX);
        convo.JobId.Should().Be(JobX);
        convo.CandidateUserId.Should().Be(CandidateA);
        convo.EmployerUserId.Should().Be(EmployerX);
        convo.Title.Should().Be("Ứng tuyển: Backend");
        convo.CandidateUnreadCount.Should().Be(0);
        convo.EmployerUnreadCount.Should().Be(0);
    }

    // MSG-UT-015
    [Fact]
    public async Task GetOrCreateByApplication_DaCoHoiThoai_CapNhatDonMoiNhat()
    {
        _context.Jobs.Add(NewJob(299, CompanyX, 300, "Cũ"));
        _context.Applications.Add(new ApplicationEntity { Id = 299, JobId = 299, CandidateId = CandidateA });
        _context.SaveChanges();
        var existing = AddConversation(CandidateA, EmployerX, applicationId: 299, jobId: 299);
        ActAs(EmployerX);

        var data = Data(await _controller.GetOrCreateByApplication(AppX));

        data.GetProperty("conversationId").GetInt32().Should().Be(existing.Id);
        var convo = await Reload(db => db.Conversations.SingleAsync());
        convo.ApplicationId.Should().Be(AppX);
        convo.JobId.Should().Be(JobX);
    }

    // ───────────── SendMessage ─────────────

    // MSG-UT-019
    [Fact]
    public async Task SendMessage_NoiDungToanKhoangTrang_TraInvalidContent()
    {
        var convo = AddConversation(CandidateA, EmployerX);
        ActAs(CandidateA);

        var result = await _controller.SendMessage(new MessagesController.SendMessageDto { ConversationId = convo.Id, Content = "   " });

        result.Should().BeOfType<BadRequestObjectResult>();
        ErrorCode(result).Should().Be("INVALID_CONTENT");
        (await _context.ChatMessages.CountAsync()).Should().Be(0);
    }

    // MSG-UT-020
    [Fact]
    public async Task SendMessage_NguoiNgoaiGuiVaoHoiThoai_TraNotFound()
    {
        var convo = AddConversation(CandidateA, EmployerX);
        ActAs(Outsider);

        var result = await _controller.SendMessage(new MessagesController.SendMessageDto { ConversationId = convo.Id, Content = "Xin chào" });

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("CONVERSATION_NOT_FOUND");
        (await _context.ChatMessages.CountAsync()).Should().Be(0);
    }

    // MSG-UT-021
    [Fact]
    public async Task SendMessage_UngVienGui_TangUnreadNhaTuyenDungVaTaoThongBao()
    {
        var convo = AddConversation(CandidateA, EmployerX, candidateUnread: 1, employerUnread: 2, lastMessageAt: DateTime.Now.AddDays(-1));
        ActAs(CandidateA);

        var data = Data(await _controller.SendMessage(new MessagesController.SendMessageDto { ConversationId = convo.Id, Content = "  Xin chào  " }));

        data.GetProperty("IsMine").GetBoolean().Should().BeTrue();
        (await _context.ChatMessages.SingleAsync()).Content.Should().Be("Xin chào");
        var saved = await Reload(db => db.Conversations.SingleAsync());
        saved.EmployerUnreadCount.Should().Be(3);
        saved.CandidateUnreadCount.Should().Be(1);
        saved.LastMessageContent.Should().Be("Xin chào");
        saved.LastSenderId.Should().Be(CandidateA);
        saved.LastMessageAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromMinutes(1));
        var notification = await _context.Notifications.SingleAsync();
        notification.UserId.Should().Be(EmployerX);
        notification.NotificationType.Should().Be(NotificationType.CHAT_MESSAGE);
        notification.RedirectUrl.Should().Be("/messages");
    }

    // MSG-UT-022
    [Fact]
    public async Task SendMessage_NhaTuyenDungGui_TangUnreadUngVien()
    {
        var convo = AddConversation(CandidateA, EmployerX, candidateUnread: 1, employerUnread: 2);
        ActAs(EmployerX);

        (await _controller.SendMessage(new MessagesController.SendMessageDto { ConversationId = convo.Id, Content = "Chào bạn" }))
            .Should().BeOfType<OkObjectResult>();

        var saved = await Reload(db => db.Conversations.SingleAsync());
        saved.CandidateUnreadCount.Should().Be(2);
        saved.EmployerUnreadCount.Should().Be(2);
        (await _context.Notifications.SingleAsync()).UserId.Should().Be(CandidateA);
    }

    // MSG-UT-023
    [Fact]
    public async Task SendMessage_NoiDungDai_ThongBaoCat100KyTu()
    {
        var convo = AddConversation(CandidateA, EmployerX);
        ActAs(CandidateA);
        var content = new string('a', 150);

        await _controller.SendMessage(new MessagesController.SendMessageDto { ConversationId = convo.Id, Content = content });

        (await _context.Notifications.SingleAsync()).Content.Should().Be(new string('a', 100) + "...");
        (await _context.ChatMessages.SingleAsync()).Content.Should().HaveLength(150);
    }

    // MSG-UT-024
    [Fact]
    public async Task SendMessage_DayRealtimeDungNhom()
    {
        var convo = AddConversation(CandidateA, EmployerX);
        var chatProxy = Substitute.For<IClientProxy>();
        var notifyProxy = Substitute.For<IClientProxy>();
        _chatHub.Clients.Group($"Conversation_{convo.Id}").Returns(chatProxy);
        _notificationHub.Clients.Group($"User_{EmployerX}").Returns(notifyProxy);
        ActAs(CandidateA);

        await _controller.SendMessage(new MessagesController.SendMessageDto { ConversationId = convo.Id, Content = "Xin chào" });

        await chatProxy.Received(1).SendCoreAsync("ReceiveMessage", Arg.Any<object?[]>(), Arg.Any<CancellationToken>());
        await notifyProxy.Received(1).SendCoreAsync("ReceiveNotification", Arg.Any<object?[]>(), Arg.Any<CancellationToken>());
    }

    // MSG-UT-025
    [Fact]
    public async Task SendMessage_DayRealtimeLoi_VanTraThanhCong()
    {
        var convo = AddConversation(CandidateA, EmployerX);
        var chatProxy = Substitute.For<IClientProxy>();
        chatProxy.SendCoreAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("hub lỗi")));
        _chatHub.Clients.Group(Arg.Any<string>()).Returns(chatProxy);
        ActAs(CandidateA);

        var result = await _controller.SendMessage(new MessagesController.SendMessageDto { ConversationId = convo.Id, Content = "Xin chào" });

        result.Should().BeOfType<OkObjectResult>();
        (await _context.ChatMessages.CountAsync()).Should().Be(1);
    }

    // MSG-UT-026
    [Fact]
    public async Task SendMessage_TheoApplicationIdChuaCoHoiThoai_TaoHoiThoaiVaGui()
    {
        ActAs(EmployerX);

        (await _controller.SendMessage(new MessagesController.SendMessageDto { ApplicationId = AppX, Content = "Chào bạn" }))
            .Should().BeOfType<OkObjectResult>();

        var convo = await Reload(db => db.Conversations.SingleAsync());
        convo.CandidateUserId.Should().Be(CandidateA);
        convo.EmployerUserId.Should().Be(EmployerX);
        convo.ApplicationId.Should().Be(AppX);
        convo.CandidateUnreadCount.Should().Be(1);
        (await _context.ChatMessages.SingleAsync()).ConversationId.Should().Be(convo.Id);
    }

    // MSG-UT-027
    [Fact]
    public async Task SendMessage_TheoApplicationIdKhongCoQuyen_TraNotFound()
    {
        ActAs(EmployerY);

        var result = await _controller.SendMessage(new MessagesController.SendMessageDto { ApplicationId = AppX, Content = "Chào bạn" });

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("CONVERSATION_NOT_FOUND");
        (await _context.Conversations.CountAsync()).Should().Be(0);
        (await _context.ChatMessages.CountAsync()).Should().Be(0);
    }

    // MSG-UT-028
    [Fact]
    public async Task SendMessage_TheoApplicationIdDonDaXoa_TraNotFound()
    {
        _context.Applications.Single(a => a.Id == AppX).DeletedAt = DateTime.Now;
        _context.SaveChanges();
        ActAs(EmployerX);

        var result = await _controller.SendMessage(new MessagesController.SendMessageDto { ApplicationId = AppX, Content = "Chào bạn" });

        result.Should().BeOfType<NotFoundObjectResult>();
        (await _context.Conversations.CountAsync()).Should().Be(0);
    }

    // ───────────── MarkAsRead ─────────────

    // MSG-UT-029
    [Fact]
    public async Task MarkAsRead_UngVien_ResetPhiaUngVien()
    {
        var convo = AddConversation(CandidateA, EmployerX, candidateUnread: 4, employerUnread: 1);
        ActAs(CandidateA);

        var result = await _controller.MarkAsRead(convo.Id);

        ((ApiResponse<bool>)result.Should().BeOfType<OkObjectResult>().Subject.Value!).Data.Should().BeTrue();
        var saved = await Reload(db => db.Conversations.SingleAsync());
        saved.CandidateUnreadCount.Should().Be(0);
        saved.EmployerUnreadCount.Should().Be(1);
    }

    // MSG-UT-030
    [Fact]
    public async Task MarkAsRead_NguoiNgoai_TraNotFound()
    {
        var convo = AddConversation(CandidateA, EmployerX, candidateUnread: 4, employerUnread: 1);
        ActAs(Outsider);

        var result = await _controller.MarkAsRead(convo.Id);

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("CONVERSATION_NOT_FOUND");
        var saved = await Reload(db => db.Conversations.SingleAsync());
        saved.CandidateUnreadCount.Should().Be(4);
        saved.EmployerUnreadCount.Should().Be(1);
    }

    // ───────────── ShortlistAndChat ─────────────

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
    }

    // MSG-UT-031
    [Fact]
    public async Task ShortlistAndChat_ThanhCong_ChuyenShortlistedTaoHoiThoaiVaTinMoDau()
    {
        ActAs(EmployerX);

        var data = Data(await _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = AppX }));

        data.GetProperty("status").GetString().Should().Be("SHORTLISTED");
        var app = await Reload(db => db.Applications.SingleAsync(a => a.Id == AppX));
        app.Status.Should().Be(ApplicationStatus.SHORTLISTED);
        app.UpdatedBy.Should().Be(EmployerX);
        var notification = await _context.Notifications.SingleAsync();
        notification.UserId.Should().Be(CandidateA);
        notification.NotificationType.Should().Be(NotificationType.APPLICATION_STATUS);
        var convo = await _context.Conversations.SingleAsync();
        data.GetProperty("conversationId").GetInt32().Should().Be(convo.Id);
        convo.CandidateUnreadCount.Should().Be(1);
        var msg = await _context.ChatMessages.SingleAsync();
        msg.Content.Should().Contain("Nguyễn Văn A").And.Contain("Công ty X").And.Contain("Backend");
        await WaitUntilAsync(() => _emailService.ReceivedCalls().Any());
        await _emailService.Received(1).SendShortlistNotificationAsync("u40@example.com", "Nguyễn Văn A", "Backend", "Công ty X");
    }

    // MSG-UT-032
    [Fact]
    public async Task ShortlistAndChat_CoLoiChaoTuyChinh_DungLoiChao()
    {
        ActAs(EmployerX);

        await _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = AppX, InitialMessage = "  Hẹn bạn trao đổi  " });

        (await _context.ChatMessages.SingleAsync()).Content.Should().Be("Hẹn bạn trao đổi");
    }

    // MSG-UT-033
    [Fact]
    public async Task ShortlistAndChat_DaCoHoiThoai_KhongTaoMoi()
    {
        var existing = AddConversation(CandidateA, EmployerX, candidateUnread: 2, applicationId: null, jobId: null);
        AddMessage(existing.Id, EmployerX, "cũ", DateTime.Now.AddDays(-1));
        ActAs(EmployerX);

        await _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = AppX });

        var convo = await Reload(db => db.Conversations.SingleAsync());
        convo.Id.Should().Be(existing.Id);
        convo.ApplicationId.Should().Be(AppX);
        convo.JobId.Should().Be(JobX);
        convo.CandidateUnreadCount.Should().Be(3);
        (await _context.ChatMessages.CountAsync(m => m.ConversationId == existing.Id)).Should().Be(2);
    }

    // MSG-UT-034
    [Fact]
    public async Task ShortlistAndChat_UngVienTuShortlist_TraNotFound()
    {
        ActAs(CandidateA);

        var result = await _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = AppX });

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("APPLICATION_NOT_FOUND");
        (await Reload(db => db.Applications.SingleAsync(a => a.Id == AppX))).Status.Should().Be(ApplicationStatus.APPLIED);
    }

    // MSG-UT-035
    [Fact]
    public async Task ShortlistAndChat_NhaTuyenDungCongTyKhac_TraNotFound()
    {
        ActAs(EmployerY);

        var result = await _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = AppX });

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("APPLICATION_NOT_FOUND");
        (await Reload(db => db.Applications.SingleAsync(a => a.Id == AppX))).Status.Should().Be(ApplicationStatus.APPLIED);
        (await _context.Conversations.CountAsync()).Should().Be(0);
    }

    // MSG-UT-038
    [Fact]
    public async Task ShortlistAndChat_UngVienKhongCoEmail_KhongGuiEmail()
    {
        _context.Users.Single(u => u.Id == CandidateA).Email = "";
        _context.SaveChanges();
        ActAs(EmployerX);

        var result = await _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = AppX });

        result.Should().BeOfType<OkObjectResult>();
        await Task.Delay(200);
        await _emailService.DidNotReceiveWithAnyArgs().SendShortlistNotificationAsync(default!, default!, default!, default!);
    }

    // ───────────── GetOrCreateDirectConversation ─────────────

    // MSG-UT-039
    [Fact]
    public async Task GetOrCreateDirect_UngVienKhongTonTai_TraNotFound()
    {
        ActAs(EmployerX);

        var result = await _controller.GetOrCreateDirectConversation(new MessagesController.DirectChatRequestDto { CandidateUserId = 999 });

        result.Should().BeOfType<NotFoundObjectResult>();
        ErrorCode(result).Should().Be("CANDIDATE_NOT_FOUND");
    }

    // MSG-UT-040
    [Fact]
    public async Task GetOrCreateDirect_ChuaCoHoiThoai_TaoKemTinChao()
    {
        ActAs(EmployerX);

        var data = Data(await _controller.GetOrCreateDirectConversation(
            new MessagesController.DirectChatRequestDto { CandidateUserId = CandidateA, JobId = JobX }));

        var convo = await Reload(db => db.Conversations.SingleAsync());
        data.GetProperty("conversationId").GetInt32().Should().Be(convo.Id);
        convo.Title.Should().Be("Trao đổi tuyển dụng: Nguyễn Văn A");
        convo.JobId.Should().Be(JobX);
        convo.EmployerUserId.Should().Be(EmployerX);
        convo.CandidateUnreadCount.Should().Be(1);
        (await _context.ChatMessages.SingleAsync()).Content.Should().Contain("Công ty X");
    }

    // MSG-UT-041
    [Fact]
    public async Task GetOrCreateDirect_DaCoHoiThoai_TraHoiThoaiCuKhongThemTin()
    {
        var existing = AddConversation(CandidateA, EmployerX);
        AddMessage(existing.Id, EmployerX, "cũ", DateTime.Now);
        ActAs(EmployerX);

        var data = Data(await _controller.GetOrCreateDirectConversation(new MessagesController.DirectChatRequestDto { CandidateUserId = CandidateA }));

        data.GetProperty("conversationId").GetInt32().Should().Be(existing.Id);
        (await _context.ChatMessages.CountAsync()).Should().Be(1);
        (await _context.Conversations.CountAsync()).Should().Be(1);
    }
}
