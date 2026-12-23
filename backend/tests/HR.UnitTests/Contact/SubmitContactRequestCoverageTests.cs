using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Contact;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace HR.UnitTests.Contact;

public class SubmitContactRequestCoverageTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();

    public SubmitContactRequestCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _currentUser.ClientIp.Returns("10.0.0.1");
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private SubmitContactRequestCommandHandler CreateHandler(Dictionary<string, string?> settings) =>
        new(_context, _currentUser, _emailService,
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            NullLogger<SubmitContactRequestCommandHandler>.Instance);

    private static SubmitContactRequestCommand ValidCommand(string topic = "SUPPORT") =>
        new("  Nguyễn Văn A  ", "  User@Example.COM ", " 0901 234 567 ", topic, "  Tôi cần hỗ trợ đăng nhập tài khoản.  ");

    // ===== Handler =====

    [Fact]
    public async Task Handle_KhachChuaDangNhap_LuuYeuCauDaChuanHoaVaGuiEmailHoTro()
    {
        // Khách vãng lai (UserId = 0) gửi liên hệ, có cấu hình Support:Email
        _currentUser.UserId.Returns(0);
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(true);
        var handler = CreateHandler(new() { ["Support:Email"] = "support@hr.vn", ["Smtp:FromEmail"] = "noreply@hr.vn" });

        var result = await handler.Handle(ValidCommand("PRIVACY"), CancellationToken.None);

        result.EmailSent.Should().BeTrue();
        var saved = await _context.ContactRequests.SingleAsync();
        result.Id.Should().Be(saved.Id);
        saved.FullName.Should().Be("Nguyễn Văn A");
        saved.Email.Should().Be("user@example.com");
        saved.Phone.Should().Be("0901 234 567");
        saved.Message.Should().Be("Tôi cần hỗ trợ đăng nhập tài khoản.");
        saved.Topic.Should().Be("PRIVACY");
        saved.UserId.Should().BeNull();
        saved.IpAddress.Should().Be("10.0.0.1");
        saved.Status.Should().Be("NEW");

        // Ưu tiên Support:Email, tiêu đề có số yêu cầu và tên chủ đề tiếng Việt
        await _emailService.Received(1).SendEmailAsync(
            "support@hr.vn",
            $"[HR Portal][Liên hệ #{saved.Id}] Yêu cầu quyền dữ liệu (Nghị định 13)",
            Arg.Is<string>(b => b.Contains("user@example.com") && b.Contains("0901 234 567")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_NguoiDungDaDangNhap_GanUserId()
    {
        _currentUser.UserId.Returns(42);
        var handler = CreateHandler(new());

        await handler.Handle(ValidCommand(), CancellationToken.None);

        (await _context.ContactRequests.SingleAsync()).UserId.Should().Be(42);
    }

    [Fact]
    public async Task Handle_KhongCoSupportEmail_DungSmtpFromEmail()
    {
        // Support:Email rỗng -> rơi về Smtp:FromEmail
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(true);
        var handler = CreateHandler(new() { ["Support:Email"] = "  ", ["Smtp:FromEmail"] = "noreply@hr.vn" });

        var result = await handler.Handle(ValidCommand("SALES"), CancellationToken.None);

        result.EmailSent.Should().BeTrue();
        await _emailService.Received(1).SendEmailAsync(
            "noreply@hr.vn",
            Arg.Is<string>(s => s.EndsWith("Tư vấn gói tuyển dụng doanh nghiệp")),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_KhongCauHinhEmailNao_VanLuuNhungKhongGuiEmail()
    {
        var handler = CreateHandler(new());

        var result = await handler.Handle(ValidCommand(), CancellationToken.None);

        result.EmailSent.Should().BeFalse();
        (await _context.ContactRequests.CountAsync()).Should().Be(1);
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Handle_GuiEmailThatBai_TraVeEmailSentFalse()
    {
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(false);
        var handler = CreateHandler(new() { ["Support:Email"] = "support@hr.vn" });

        var result = await handler.Handle(ValidCommand(), CancellationToken.None);

        result.EmailSent.Should().BeFalse();
        (await _context.ContactRequests.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Handle_NoiDungChuaHtml_DuocMaHoaTrongEmail()
    {
        // Chống chèn HTML vào email gửi bộ phận hỗ trợ; số điện thoại null hiển thị rỗng
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(true);
        var handler = CreateHandler(new() { ["Support:Email"] = "support@hr.vn" });
        var command = new SubmitContactRequestCommand("<b>Hacker</b>", "a@b.com", null, "REPORT", "<script>alert(1)</script> nội dung");

        await handler.Handle(command, CancellationToken.None);

        await _emailService.Received(1).SendEmailAsync(
            "support@hr.vn",
            Arg.Is<string>(s => s.EndsWith("Báo cáo vi phạm / Tin giả mạo")),
            Arg.Is<string>(b => b.Contains("&lt;script&gt;") && !b.Contains("<script>") && b.Contains("&lt;b&gt;Hacker&lt;/b&gt;")),
            Arg.Any<CancellationToken>());
        (await _context.ContactRequests.SingleAsync()).Phone.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ChuDeKhongCoTrongDanhMuc_DungNguyenMaChuDe()
    {
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(true);
        var handler = CreateHandler(new() { ["Support:Email"] = "support@hr.vn" });

        await handler.Handle(ValidCommand("OTHER"), CancellationToken.None);

        await _emailService.Received(1).SendEmailAsync(
            "support@hr.vn", Arg.Is<string>(s => s.EndsWith("] OTHER")), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ===== Validator =====

    [Theory]
    [InlineData("SUPPORT")]
    [InlineData("SALES")]
    [InlineData("REPORT")]
    [InlineData("PRIVACY")]
    public void Validate_DuLieuHopLe_KhongCoLoi(string topic)
    {
        var result = new SubmitContactRequestValidator().Validate(ValidCommand(topic));

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_PhoneNull_HopLe()
    {
        var result = new SubmitContactRequestValidator().Validate(
            new SubmitContactRequestCommand("A", "a@b.com", null, "SUPPORT", "Nội dung đủ dài"));

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "a@b.com", "0901", "SUPPORT", "Nội dung đủ dài", "FullName")]
    [InlineData("A", "khong-phai-email", "0901", "SUPPORT", "Nội dung đủ dài", "Email")]
    [InlineData("A", "", "0901", "SUPPORT", "Nội dung đủ dài", "Email")]
    [InlineData("A", "a@b.com", "abc-xyz", "SUPPORT", "Nội dung đủ dài", "Phone")]
    [InlineData("A", "a@b.com", "012345678901234567890", "SUPPORT", "Nội dung đủ dài", "Phone")]
    [InlineData("A", "a@b.com", "0901", "support", "Nội dung đủ dài", "Topic")]
    [InlineData("A", "a@b.com", "0901", "OTHER", "Nội dung đủ dài", "Topic")]
    [InlineData("A", "a@b.com", "0901", "SUPPORT", "", "Message")]
    [InlineData("A", "a@b.com", "0901", "SUPPORT", "ngắn", "Message")]
    public void Validate_DuLieuKhongHopLe_BaoLoiDungTruong(string fullName, string email, string phone, string topic, string message, string field)
    {
        var result = new SubmitContactRequestValidator().Validate(
            new SubmitContactRequestCommand(fullName, email, phone, topic, message));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == field);
    }

    [Fact]
    public void Validate_VuotDoDaiToiDa_BaoLoi()
    {
        var result = new SubmitContactRequestValidator().Validate(new SubmitContactRequestCommand(
            new string('a', 101), new string('a', 250) + "@b.com", "0901", "SUPPORT", new string('x', 4001)));

        result.Errors.Select(e => e.PropertyName).Should().Contain(["FullName", "Email", "Message"]);
    }

    // CONT-UT-008
    [Theory]
    [InlineData("no-config")]
    [InlineData("send-failed")]
    [InlineData("sent")]
    public async Task Handle_KhongGuiDuocEmail_GhiLogCanhBao(string scenario)
    {
        _currentUser.UserId.Returns(0);
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(scenario == "sent");
        var logger = new CapturingLogger<SubmitContactRequestCommandHandler>();
        var settings = scenario == "no-config" ? new Dictionary<string, string?>() : new() { ["Support:Email"] = "support@hr.vn" };
        var handler = new SubmitContactRequestCommandHandler(_context, _currentUser, _emailService,
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), logger);

        var result = await handler.Handle(ValidCommand(), CancellationToken.None);

        var warnings = logger.Entries.Where(e => e.Level == LogLevel.Warning).ToList();
        if (scenario == "sent")
        {
            warnings.Should().BeEmpty();
        }
        else
        {
            warnings.Should().ContainSingle().Which.Message.Should().Contain(result.Id.ToString());
        }
    }

    // CONT-UT-009
    [Fact]
    public async Task Handle_SupportEmailChiCoKhoangTrang_DungSmtpFromEmail()
    {
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(true);
        var handler = CreateHandler(new() { ["Support:Email"] = "   ", ["Smtp:FromEmail"] = "noreply@hr.vn" });

        await handler.Handle(ValidCommand(), CancellationToken.None);

        await _emailService.Received(1).SendEmailAsync("noreply@hr.vn", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // CONT-UT-015
    [Fact]
    public void Validate_DungGioiHan_HopLe()
    {
        var validator = new SubmitContactRequestValidator();
        const string phone20 = "+84 (90) 123-45 6789";
        phone20.Length.Should().Be(20);

        validator.Validate(new SubmitContactRequestCommand(new string('A', 100), "a@b.com", phone20, "SUPPORT", new string('x', 10)))
            .IsValid.Should().BeTrue();
        validator.Validate(new SubmitContactRequestCommand("Nguyễn Văn A", "a@b.com", null, "SUPPORT", new string('x', 4000)))
            .IsValid.Should().BeTrue();
    }

    // CONT-UT-016
    [Theory]
    [InlineData("   ", "Nội dung hợp lệ đủ dài", "FullName")]
    [InlineData("Nguyễn Văn A", "            ", "Message")]
    public void Validate_TruongChiCoKhoangTrang_BaoLoi(string fullName, string message, string field)
    {
        var result = new SubmitContactRequestValidator().Validate(
            new SubmitContactRequestCommand(fullName, "a@b.com", null, "SUPPORT", message));

        result.Errors.Should().Contain(e => e.PropertyName == field);
    }
}

/// <summary>Logger ghi lại mức log + nội dung đã định dạng (để kiểm log Warning).</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception)));
}
