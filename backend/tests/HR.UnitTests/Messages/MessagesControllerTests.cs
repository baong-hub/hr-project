using System;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Controllers;
using HR.API.Hubs;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Common.Exceptions;
using HR.Domain.Entities;
using HR.Domain.Enums;
using System.Linq;
using HR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Messages;

public class MessagesControllerTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IEmailService _emailService;
    private readonly IHubContext<ChatHub> _chatHub;
    private readonly IHubContext<NotificationHub> _notificationHub;
    private readonly MessagesController _controller;

    public MessagesControllerTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _context = new ApplicationDbContext(options);
        _currentUserService = Substitute.For<ICurrentUserService>();
        _emailService = Substitute.For<IEmailService>();
        _chatHub = Substitute.For<IHubContext<ChatHub>>();
        _notificationHub = Substitute.For<IHubContext<NotificationHub>>();

        _controller = new MessagesController(
            _context,
            _currentUserService,
            _emailService,
            _chatHub,
            _notificationHub
        );
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public async Task SendMessage_WhenContentIsEmpty_ShouldReturnBadRequest()
    {
        // Arrange
        var dto = new MessagesController.SendMessageDto
        {
            ConversationId = 1,
            Content = ""
        };

        // Act
        var result = await _controller.SendMessage(dto);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task SendMessage_WhenConversationNotFound_ShouldReturnNotFound()
    {
        // Arrange
        _currentUserService.UserId.Returns(10);
        var dto = new MessagesController.SendMessageDto
        {
            ConversationId = 999,
            Content = "Hello there!"
        };

        // Act
        var result = await _controller.SendMessage(dto);

        // Assert
        result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task GetConversations_WhenUserHasNoConversations_ShouldReturnEmptyList()
    {
        // Arrange
        _currentUserService.UserId.Returns(99);

        // Act
        var actionResult = await _controller.GetConversations();

        // Assert
        var okResult = actionResult as OkObjectResult;
        okResult.Should().NotBeNull();
        var response = okResult!.Value as ApiResponse<object>;
        response.Should().NotBeNull();
        response!.Success.Should().BeTrue();
    }

    // ===== ShortlistAndChat: phải tuân theo ApplicationStatusRules (BUG-MSG-01) =====

    private async Task<int> SeedShortlistApplicationAsync(ApplicationStatus status)
    {
        _context.Companies.Add(new Company { Id = 300, Code = "C300", Name = "Shortlist Corp" });
        _context.Users.Add(new User { Id = 30, Username = "ntd30", Email = "ntd30@example.com", FullName = "NTD 30", PasswordHash = "x" });
        _context.Users.Add(new User { Id = 40, Username = "uv40", Email = "uv40@example.com", FullName = "Ứng viên 40", PasswordHash = "x" });
        _context.Employers.Add(new Employer { Id = 300, UserId = 30, CompanyId = 300, Position = "HR" });
        _context.Candidates.Add(new Candidate { Id = 40, UserId = 40, FullName = "Ứng viên 40" });
        _context.Jobs.Add(new Job
        {
            Id = 300, CompanyId = 300, EmployerId = 300, Title = "Backend", Description = "D", Requirements = "R",
            City = "Hà Nội", Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today.AddDays(10)
        });
        _context.Applications.Add(new HR.Domain.Entities.Application { Id = 300, JobId = 300, CandidateId = 40, Status = status });
        await _context.SaveChangesAsync();

        _currentUserService.UserId.Returns(30);
        _currentUserService.IsAdmin.Returns(false);
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return 300;
    }

    // MSG-UT-016 [BUG-MSG-02]
    [Fact]
    public async Task GetOrCreateByApplication_RecruiterThuHai_HoiThoaiGanVoiNguoiDangThaoTac()
    {
        await SeedShortlistApplicationAsync(ApplicationStatus.SCREENING);
        // Recruiter B (tạo sau A) của cùng công ty mở hội thoại từ đơn
        _context.Users.Add(new User { Id = 31, Username = "ntd31", Email = "ntd31@example.com", FullName = "NTD 31", PasswordHash = "x" });
        _context.Employers.Add(new Employer { Id = 301, UserId = 31, CompanyId = 300, Position = "HR" });
        await _context.SaveChangesAsync();
        _currentUserService.UserId.Returns(31);

        var result = await _controller.GetOrCreateByApplication(300);

        result.Should().BeOfType<OkObjectResult>();
        var convo = await _context.Conversations.SingleAsync();
        convo.EmployerUserId.Should().Be(31, "hội thoại gắn với recruiter đang thao tác, không phải employer đầu tiên");
        (await _controller.GetConversationById(convo.Id)).Should().BeOfType<OkObjectResult>("B là người tham gia nên xem được");
    }

    [Fact]
    public async Task GetOrCreateByApplication_AdminKhongThuocCongTy_GanEmployerDauTien()
    {
        await SeedShortlistApplicationAsync(ApplicationStatus.SCREENING);
        _currentUserService.UserId.Returns(1);
        _currentUserService.IsAdmin.Returns(true);

        (await _controller.GetOrCreateByApplication(300)).Should().BeOfType<OkObjectResult>();

        (await _context.Conversations.SingleAsync()).EmployerUserId.Should().Be(30);
    }

    // MSG-UT-042 [BUG-MSG-03]
    [Fact]
    public async Task GetOrCreateDirect_DoiTuongKhongPhaiUngVien_TraNotFound()
    {
        await SeedShortlistApplicationAsync(ApplicationStatus.APPLIED);
        _context.Users.Add(new User { Id = 50, Username = "admin50", Email = "admin50@example.com", FullName = "Admin", PasswordHash = "x" });
        await _context.SaveChangesAsync();

        var result = await _controller.GetOrCreateDirectConversation(new MessagesController.DirectChatRequestDto { CandidateUserId = 50 });

        result.Should().BeOfType<NotFoundObjectResult>()
            .Which.Value.Should().BeOfType<ApiResponse<object>>().Which.Error!.Code.Should().Be("CANDIDATE_NOT_FOUND");
        (await _context.Conversations.CountAsync()).Should().Be(0);
        (await _context.ChatMessages.CountAsync()).Should().Be(0);
    }

    // MSG-UT-043 [BUG-MSG-03]
    [Fact]
    public async Task GetOrCreateDirect_UngVienDaXoa_TraNotFound()
    {
        await SeedShortlistApplicationAsync(ApplicationStatus.APPLIED);
        _context.Candidates.Single(c => c.Id == 40).DeletedAt = DateTime.Now;
        await _context.SaveChangesAsync();

        var result = await _controller.GetOrCreateDirectConversation(new MessagesController.DirectChatRequestDto { CandidateUserId = 40 });

        result.Should().BeOfType<NotFoundObjectResult>();
        (await _context.Conversations.CountAsync()).Should().Be(0);
    }

    private async Task AssertShortlistUnchangedAsync(ApplicationStatus status)
    {
        var app = await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 300);
        app.Status.Should().Be(status);
        (await _context.Notifications.CountAsync()).Should().Be(0);
        (await _context.Conversations.CountAsync()).Should().Be(0);
        (await _context.ChatMessages.CountAsync()).Should().Be(0);
        await _emailService.DidNotReceiveWithAnyArgs().SendShortlistNotificationAsync(default!, default!, default!, default!);
    }

    [Theory]
    [InlineData(ApplicationStatus.HIRED)]
    [InlineData(ApplicationStatus.REJECTED)]
    public async Task ShortlistAndChat_DonDaKetThuc_NemApplicationStatusFinal(ApplicationStatus status)
    {
        var appId = await SeedShortlistApplicationAsync(status);

        var act = () => _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = appId });

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_STATUS_FINAL");
        await AssertShortlistUnchangedAsync(status);
    }

    [Theory]
    [InlineData(ApplicationStatus.WITHDRAWN)]
    [InlineData(ApplicationStatus.OFFER)]
    [InlineData(ApplicationStatus.INTERVIEW)]
    public async Task ShortlistAndChat_ChuyenKhongHopLe_NemInvalidTransition(ApplicationStatus status)
    {
        var appId = await SeedShortlistApplicationAsync(status);

        var act = () => _controller.ShortlistAndChat(new MessagesController.ShortlistAndChatDto { ApplicationId = appId });

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_INVALID_STATUS_TRANSITION");
        await AssertShortlistUnchangedAsync(status);
    }
}
