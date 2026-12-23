using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.LogActivities;

/// <summary>
/// Kiểm thử ActivityLogService.LogAsync (gộp UPDATE trong 2 phút, IP, phân tích User-Agent, bọc JSON)
/// và chốt chặn tên bảng của GetEntitySnapshotAsync (phần SQL thô kiểm ở integration).
/// </summary>
public class ActivityLogServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 20, 10, 0, 0);

    private readonly ApplicationDbContext _context;
    private readonly IDateTimeProvider _dateTime = Substitute.For<IDateTimeProvider>();
    private readonly IHttpContextAccessor _accessor = Substitute.For<IHttpContextAccessor>();
    private readonly ActivityLogService _service;

    public ActivityLogServiceTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _dateTime.Now.Returns(Now);
        _accessor.HttpContext.Returns((HttpContext?)null);
        _service = new ActivityLogService(_context, _dateTime, _accessor);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private DefaultHttpContext UseHttpContext(string? userAgent = null, string? forwardedFor = null, string remoteIp = "192.168.1.9")
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
        if (userAgent != null) http.Request.Headers["User-Agent"] = userAgent;
        if (forwardedFor != null) http.Request.Headers["X-Forwarded-For"] = forwardedFor;
        _accessor.HttpContext.Returns(http);
        return http;
    }

    private LogActivity SeedUpdateLog(int userId, DateTime createdAt)
    {
        var log = new LogActivity
        {
            ModuleName = "jobs", EntityId = 5, Action = "UPDATE", UserId = userId,
            AfterValue = "{\"v\":1}", CreatedAt = createdAt, UpdatedAt = createdAt
        };
        _context.LogActivities.Add(log);
        _context.SaveChanges();   // đồng bộ: giữ CreatedAt đã gán
        _context.ChangeTracker.Clear();
        return log;
    }

    // LOG-UT-046
    [Fact]
    public async Task LogAsync_TaoMoi_LuuLogVoiThoiGianTuDateTimeProvider()
    {
        await _service.LogAsync("jobs", 5, "CREATE", 7, null, "{\"id\":5}");

        var log = await _context.LogActivities.AsNoTracking().SingleAsync();
        log.ModuleName.Should().Be("jobs");
        log.EntityId.Should().Be(5);
        log.Action.Should().Be("CREATE");
        log.UserId.Should().Be(7);
        log.BeforeValue.Should().BeNull();
        log.AfterValue.Should().Be("{\"id\":5}");
        log.CreatedAt.Should().Be(Now);
        log.IpAddress.Should().BeNull();
        log.Device.Should().BeNull();
        log.OperatingSystem.Should().BeNull();
        log.Browser.Should().BeNull();
    }

    // LOG-UT-047
    [Fact]
    public async Task LogAsync_CapNhatLapLaiTrong2Phut_GopVaoLogCu()
    {
        var old = SeedUpdateLog(7, Now.AddMinutes(-1));

        await _service.LogAsync("jobs", 5, "UPDATE", 7, "{\"v\":1}", "{\"v\":2}");

        var log = await _context.LogActivities.AsNoTracking().SingleAsync();
        log.Id.Should().Be(old.Id);
        log.AfterValue.Should().Be("{\"v\":2}");
        log.CreatedAt.Should().Be(Now);
    }

    // LOG-UT-048
    [Theory]
    [InlineData(-3, 7)]   // log cũ cách 3 phút
    [InlineData(-1, 8)]   // log cũ của người khác
    public async Task LogAsync_CapNhatSau2PhutHoacNguoiKhac_TaoLogMoi(int minutesAgo, int oldLogUserId)
    {
        SeedUpdateLog(oldLogUserId, Now.AddMinutes(minutesAgo));

        await _service.LogAsync("jobs", 5, "UPDATE", 7, "{\"v\":1}", "{\"v\":2}");

        (await _context.LogActivities.CountAsync()).Should().Be(2);
        (await _context.LogActivities.SingleAsync(x => x.UserId == oldLogUserId && x.CreatedAt != Now)).AfterValue.Should().Be("{\"v\":1}");
    }

    // LOG-UT-049
    [Fact]
    public async Task LogAsync_CoXForwardedFor_LayIpDauTien()
    {
        UseHttpContext(forwardedFor: "1.2.3.4, 10.0.0.1");

        await _service.LogAsync("auth", null, "LOGIN", 7, null, null);

        (await _context.LogActivities.SingleAsync()).IpAddress.Should().Be("1.2.3.4");
    }

    [Fact]
    public async Task LogAsync_KhongCoXForwardedFor_LayRemoteIp()
    {
        UseHttpContext(remoteIp: "192.168.1.9");

        await _service.LogAsync("auth", null, "LOGIN", 7, null, null);

        (await _context.LogActivities.SingleAsync()).IpAddress.Should().Be("192.168.1.9");
    }

    // LOG-UT-050
    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
        "Computer", "Windows 10/11", "Chrome")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1",
        "Mobile", "iOS", "Safari")]
    [InlineData("Mozilla/5.0 (Linux; Android 13; SM-X700) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
        "Tablet", "Android", "Chrome")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 Edg/120.0.0.0",
        "Computer", "Windows 10/11", "Edge")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) coc_coc_browser/117.0.0 Chrome/111.0.0.0 Safari/537.36",
        "Computer", "Windows 10/11", "Cốc Cốc")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:120.0) Gecko/20100101 Firefox/120.0",
        "Computer", "Linux", "Firefox")]
    [InlineData("", "Unknown", "Unknown", "Unknown")]
    public async Task LogAsync_PhanTichUserAgent_DungThietBiHeDieuHanhTrinhDuyet(string userAgent, string device, string os, string browser)
    {
        UseHttpContext(userAgent: userAgent);

        await _service.LogAsync("auth", null, "LOGIN", 7, null, null);

        var log = await _context.LogActivities.SingleAsync();
        (log.Device, log.OperatingSystem, log.Browser).Should().Be((device, os, browser));
    }

    // LOG-UT-051
    [Theory]
    [InlineData("abc", "\"abc\"")]
    [InlineData("{\"a\":1}", "{\"a\":1}")]
    [InlineData("", null)]
    public async Task LogAsync_GiaTriKhongPhaiJson_BocThanhChuoiJson(string input, string? expected)
    {
        await _service.LogAsync("jobs", 5, "DELETE", 7, input, input);

        var log = await _context.LogActivities.SingleAsync();
        log.BeforeValue.Should().Be(expected);
        log.AfterValue.Should().Be(expected);
    }

    // LOG-UT-052
    [Fact]
    public async Task GetEntitySnapshotAsync_TenBangKhongHopLe_TraNull()
    {
        var result = await _service.GetEntitySnapshotAsync("jobs; DROP TABLE users", 1);

        result.Should().BeNull();
        (await _context.LogActivities.CountAsync()).Should().Be(0);
    }
}
