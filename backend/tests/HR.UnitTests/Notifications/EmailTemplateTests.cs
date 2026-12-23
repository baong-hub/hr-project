using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HR.UnitTests.Notifications;

/// <summary>
/// Template email: dữ liệu người dùng nhập phải được mã hoá HTML (BUG-NOTI-02),
/// liên kết dùng địa chỉ frontend trong cấu hình, không ghi cứng localhost (BUG-NOTI-03).
/// </summary>
public class EmailTemplateTests
{
    private const string Evil = "<script>alert(1)</script>";
    private const string EvilLink = "<a href=\"http://evil\">bấm</a>";
    private const string FrontendUrl = "https://tuyendung.hamo.vn";

    /// <summary>Không gửi SMTP thật: chỉ ghi lại nội dung email mà template dựng ra.</summary>
    private sealed class CapturingEmailService(IConfiguration configuration)
        : EmailService(NullLogger<EmailService>.Instance, configuration, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>())
    {
        public List<(string Subject, string Body)> Sent { get; } = [];

        public override Task<bool> SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            Sent.Add((subject, htmlBody));
            return Task.FromResult(true);
        }
    }

    private static CapturingEmailService CreateService(string? frontendUrl = FrontendUrl)
    {
        var values = new Dictionary<string, string?>();
        if (frontendUrl != null) values["Frontend:BaseUrl"] = frontendUrl + "/";
        return new CapturingEmailService(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }

    /// <summary>Gọi lần lượt cả 9 template với dữ liệu độc hại ở mọi trường văn bản.</summary>
    private static async Task<List<(string Subject, string Body)>> RenderAllAsync(CapturingEmailService s)
    {
        var start = new DateTime(2026, 12, 25, 9, 0, 0);
        await s.SendShortlistNotificationAsync("a@x.vn", Evil, Evil, Evil);
        await s.SendInterviewInvitationAsync("a@x.vn", Evil, Evil, Evil, start, start.AddHours(1), "ONLINE", EvilLink, EvilLink);
        await s.SendApplicationStatusEmailAsync("a@x.vn", Evil, Evil, Evil, Evil, EvilLink);
        await s.SendOfferLetterEmailAsync("a@x.vn", Evil, Evil, Evil, Evil, start, EvilLink);
        await s.SendAssessmentInvitationAsync("a@x.vn", Evil, Evil, Evil, Evil, Evil, 60, 70, 5);
        await s.SendAssessmentResultEmailAsync("a@x.vn", Evil, Evil, Evil, Evil, 80, 70, true);
        await s.SendDetailedOfferLetterEmailAsync("a@x.vn", Evil, Evil, Evil, 7, Evil, 20_000_000, 1_000_000, Evil, "VND",
            2, 85, start, start.AddDays(7), Evil, EvilLink, "/uploads/offers/7.pdf");
        await s.SendOfferResponseNotificationAsync("a@x.vn", Evil, Evil, Evil, Evil, "NEGOTIATE", 25_000_000, EvilLink, EvilLink);
        await s.SendJobInvitationEmailAsync("a@x.vn", Evil, Evil, Evil, Evil, EvilLink, FrontendUrl + "/jobs/1");
        return s.Sent;
    }

    // NOTI-UT-038 [BUG-NOTI-02]
    [Fact]
    public async Task CacTemplateEmail_DuLieuNguoiDung_DuocMaHoaHtml()
    {
        var sent = await RenderAllAsync(CreateService());

        sent.Should().HaveCount(9);
        foreach (var (subject, body) in sent)
        {
            body.Should().NotContain("<script>", $"email '{subject}' không được chứa thẻ script thô");
            body.Should().NotContain("href=\"http://evil\"", $"email '{subject}' không được chứa liên kết giả mạo thô");
            body.Should().Contain("&lt;script&gt;alert(1)&lt;/script&gt;", $"email '{subject}' hiển thị dữ liệu dưới dạng văn bản");
        }
    }

    // NOTI-UT-039 [BUG-NOTI-03]
    [Fact]
    public async Task CacTemplateEmail_LienKetDungDiaChiCauHinh()
    {
        var sent = await RenderAllAsync(CreateService());

        foreach (var (subject, body) in sent)
        {
            body.Should().NotContain("localhost", $"email '{subject}' không được ghi cứng localhost");
            var links = Regex.Matches(body, "href=\"(http[^\"]*)\"").Select(m => m.Groups[1].Value).ToList();
            links.Should().OnlyContain(l => l.StartsWith(FrontendUrl + "/"), $"mọi liên kết trong '{subject}' trỏ về frontend cấu hình");
        }
        sent.Single(e => e.Body.Contains("/uploads/offers/7.pdf")).Body
            .Should().Contain($"{FrontendUrl}/uploads/offers/7.pdf", "bỏ dấu / cuối của địa chỉ cấu hình");
    }

    [Fact]
    public async Task CacTemplateEmail_ChuaCauHinh_DungDiaChiMacDinh()
    {
        var service = CreateService(frontendUrl: null);

        await service.SendShortlistNotificationAsync("a@x.vn", "An", "Dev", "Công ty");

        service.Sent.Single().Body.Should().Contain("http://localhost:5175/messages");
    }
}
