using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HR.Infrastructure.Services;

/// <summary>Đóng các thư mời nhận việc quá hạn phản hồi (gọi định kỳ từ HRBackgroundWorkerService).</summary>
public class JobOfferExpiryService(
    IApplicationDbContext context,
    INotificationSender notificationSender,
    ILogger<JobOfferExpiryService> logger) : IJobOfferExpiryService
{
    public async Task<int> ExpireOverdueOffersAsync(CancellationToken cancellationToken = default)
    {
        // ExpiryDate là thời điểm hết hạn phản hồi (cùng quy ước với RespondJobOffer: DateTime.Now > ExpiryDate)
        var now = DateTime.Now;
        var overdue = await context.JobOffers
            .Where(o => (o.Status == JobOfferStatus.PENDING || o.Status == JobOfferStatus.NEGOTIATING)
                        && o.ExpiryDate < now
                        && o.DeletedAt == null)
            .ToListAsync(cancellationToken);

        if (overdue.Count == 0) return 0;

        foreach (var offer in overdue)
        {
            offer.Status = JobOfferStatus.EXPIRED;
            offer.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Đã chuyển {Count} thư mời nhận việc quá hạn sang EXPIRED", overdue.Count);

        var ids = overdue.Select(o => o.Id).ToList();
        var recipients = await context.JobOffers
            .Where(o => ids.Contains(o.Id))
            .Select(o => new
            {
                o.Id,
                o.PositionTitle,
                o.ExpiryDate,
                CandidateUserId = o.Candidate.UserId,
                EmployerUserId = o.CreatedByEmployer.UserId,
                CandidateName = o.Candidate.FullName
            })
            .ToListAsync(cancellationToken);

        foreach (var r in recipients)
        {
            var deadline = r.ExpiryDate.ToString("dd/MM/yyyy HH:mm");
            if (r.CandidateUserId > 0)
            {
                await notificationSender.SendNotificationAsync(
                    r.CandidateUserId,
                    "Thư mời nhận việc đã hết hạn",
                    $"Thư mời nhận việc vị trí {r.PositionTitle} đã hết hạn phản hồi lúc {deadline}.",
                    NotificationType.OFFER_DECLINED,
                    $"/candidate/offers/{r.Id}",
                    cancellationToken);
            }

            if (r.EmployerUserId > 0)
            {
                var candidateName = string.IsNullOrWhiteSpace(r.CandidateName) ? "Ứng viên" : r.CandidateName;
                await notificationSender.SendNotificationAsync(
                    r.EmployerUserId,
                    "Thư mời nhận việc đã hết hạn",
                    $"{candidateName} không phản hồi thư mời vị trí {r.PositionTitle} trước hạn {deadline}. Thư mời đã chuyển sang Hết hạn.",
                    NotificationType.OFFER_DECLINED,
                    "/employer/applications",
                    cancellationToken);
            }
        }

        return overdue.Count;
    }
}
