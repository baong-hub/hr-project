using System.Security.Claims;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace HR.API.Hubs;

[Authorize]
public class ChatHub(IApplicationDbContext context) : Hub
{
    public async Task JoinConversation(int conversationId)
    {
        // Chỉ người tham gia hội thoại mới được nghe tin nhắn realtime của hội thoại đó
        var userIdClaim = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(userIdClaim, out var userId)) throw new HubException("Unauthorized");

        var isParticipant = await context.Conversations
            .AnyAsync(c => c.Id == conversationId && (c.CandidateUserId == userId || c.EmployerUserId == userId));
        if (!isParticipant) throw new HubException("Forbidden");

        await Groups.AddToGroupAsync(Context.ConnectionId, $"Conversation_{conversationId}");
    }

    public async Task LeaveConversation(int conversationId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"Conversation_{conversationId}");
    }
}
