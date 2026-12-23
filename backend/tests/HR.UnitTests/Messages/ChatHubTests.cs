using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Hubs;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Messages;

/// <summary>ChatHub: chỉ người tham gia hội thoại được vào nhóm Conversation_{id}.</summary>
public class ChatHubTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IGroupManager _groups = Substitute.For<IGroupManager>();
    private readonly HubCallerContext _caller = Substitute.For<HubCallerContext>();
    private readonly ChatHub _hub;

    public ChatHubTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _context.Conversations.Add(new Conversation { Id = 5, CandidateUserId = 40, EmployerUserId = 30 });
        _context.SaveChanges();
        _caller.ConnectionId.Returns("conn-1");
        _hub = new ChatHub(_context) { Context = _caller, Groups = _groups };
    }

    public void Dispose()
    {
        _hub.Dispose();
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void SignInAs(int? userId) =>
        _caller.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(
            userId.HasValue ? [new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString())] : Array.Empty<Claim>(), "Test")));

    // MSG-UT-044
    [Fact]
    public async Task JoinConversation_NguoiThamGia_VaoNhom()
    {
        SignInAs(40);

        await _hub.JoinConversation(5);

        await _groups.Received(1).AddToGroupAsync("conn-1", "Conversation_5", Arg.Any<CancellationToken>());
    }

    // MSG-UT-045
    [Fact]
    public async Task JoinConversation_NguoiNgoai_NemForbidden()
    {
        SignInAs(99);

        var act = () => _hub.JoinConversation(5);

        (await act.Should().ThrowAsync<HubException>()).Which.Message.Should().Be("Forbidden");
        await _groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }

    // MSG-UT-046
    [Fact]
    public async Task JoinConversation_ClaimKhongHopLe_NemUnauthorized()
    {
        SignInAs(null);

        var act = () => _hub.JoinConversation(5);

        (await act.Should().ThrowAsync<HubException>()).Which.Message.Should().Be("Unauthorized");
        await _groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }

    // MSG-UT-047
    [Fact]
    public async Task LeaveConversation_RoiNhom()
    {
        SignInAs(40);

        await _hub.LeaveConversation(5);

        await _groups.Received(1).RemoveFromGroupAsync("conn-1", "Conversation_5", Arg.Any<CancellationToken>());
    }
}
