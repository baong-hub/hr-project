using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Notifications.Dtos;

namespace HR.Application.Notifications.Queries.GetNotifications;

public class GetNotificationsQueryHandler(
    IApplicationDbContext context, 
    ICurrentUserService currentUserService) 
    : IRequestHandler<GetNotificationsQuery, PagedResult<NotificationDto>>
{
    private readonly IApplicationDbContext _context = context;
    private readonly ICurrentUserService _currentUserService = currentUserService;

    public async Task<PagedResult<NotificationDto>> Handle(
        GetNotificationsQuery request, 
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        // [BUG-NOTI-01] Chuẩn hoá phân trang: page ≤ 0 → 1, pageSize ≤ 0 → 10, tối đa 100
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 10 : System.Math.Min(request.PageSize, 100);

        var query = _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt);

        var totalItems = await query.CountAsync(cancellationToken);

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new NotificationDto(
                n.Id,
                n.Title,
                n.Content,
                n.NotificationType.ToString(),
                n.IsRead,
                n.RedirectUrl,
                n.CreatedAt
            ))
            .ToListAsync(cancellationToken);

        return new PagedResult<NotificationDto>
        {
            Items = items,
            Meta = new PagingMeta
            {
                Page = page,
                PageSize = pageSize,
                Total = totalItems
            }
        };
    }
}
