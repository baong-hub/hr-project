using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Interviews;

/// <summary>Báo cho nhà tuyển dụng khi ứng viên xác nhận hoặc từ chối lịch phỏng vấn.</summary>
internal static class InterviewResponseNotifier
{
    public static async Task NotifyEmployerAsync(
        IApplicationDbContext context,
        INotificationSender notificationSender,
        Interview interview,
        bool accepted,
        string? reason,
        CancellationToken cancellationToken)
    {
        try
        {
            var info = await context.Applications
                .Where(a => a.Id == interview.ApplicationId)
                .Select(a => new
                {
                    a.Job.Title,
                    JobEmployerId = a.Job.EmployerId,
                    CandidateName = a.Candidate.FullName ?? a.Candidate.User.FullName
                })
                .FirstOrDefaultAsync(cancellationToken);
            if (info == null) return;

            // Người lên lịch (interviewer) nhận thông báo; dữ liệu cũ không có interviewer thì gửi người đăng tin
            var employerId = interview.InterviewerId > 0 ? interview.InterviewerId : info.JobEmployerId;
            var employerUserId = await context.Employers
                .Where(e => e.Id == employerId)
                .Select(e => (int?)e.UserId)
                .FirstOrDefaultAsync(cancellationToken);
            if (!employerUserId.HasValue) return;

            var candidateName = string.IsNullOrWhiteSpace(info.CandidateName) ? "Ứng viên" : info.CandidateName;
            var when = interview.StartTime.ToString("dd/MM/yyyy HH:mm");
            var title = accepted ? "Ứng viên đã xác nhận lịch phỏng vấn" : "Ứng viên đã từ chối lịch phỏng vấn";
            var content = accepted
                ? $"{candidateName} đã xác nhận tham gia phỏng vấn vị trí {info.Title} lúc {when}."
                : $"{candidateName} đã từ chối lịch phỏng vấn vị trí {info.Title} lúc {when}."
                  + (string.IsNullOrWhiteSpace(reason) ? string.Empty : $" Lý do: {reason.Trim()}");

            await notificationSender.SendNotificationAsync(
                employerUserId.Value, title, content, NotificationType.INTERVIEW_INVITE, "/interviews", cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Thông báo là phụ: không làm hỏng thao tác phản hồi đã lưu thành công
        }
    }
}
