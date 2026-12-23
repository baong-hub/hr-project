using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>UserSessionHelper: tạo phiên, thu hồi mọi phiên, tăng phiên bản quyền.</summary>
public class UserSessionHelperTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();

    public UserSessionHelperTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // AUTH-UT-163
    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36", "Chrome trên Windows")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1", "Safari trên iOS")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Mobile Safari/537.36", "Chrome trên Android")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14.0; rv:121.0) Gecko/20100101 Firefox/121.0", "Firefox trên macOS")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36 Edg/120.0", "Edge trên Linux")]
    [InlineData("curl/8.4.0", "Trình duyệt khác trên Khác")]
    [InlineData(null, null)]
    [InlineData("", null)]
    public void TaoPhien_NhanDienThietBiTuUserAgent(string? userAgent, string? expected)
    {
        _currentUser.UserAgent.Returns(userAgent);

        var session = _context.StartSession(_currentUser, 1, "RT", DateTime.UtcNow.AddDays(7));

        session.DeviceName.Should().Be(expected);
    }

    // AUTH-UT-164
    [Fact]
    public void TaoPhien_CatNganIpVaUserAgentQuaDai()
    {
        _currentUser.ClientIp.Returns(new string('1', 100));
        _currentUser.UserAgent.Returns("Chrome/" + new string('x', 593)); // 600 ký tự

        var session = _context.StartSession(_currentUser, 1, "RT", DateTime.UtcNow.AddDays(7));

        session.IpAddress.Should().HaveLength(64);
        session.Browser.Should().HaveLength(512);
    }

    // AUTH-UT-165
    [Fact]
    public void TaoPhien_HanPhienTheoHanRefreshTokenGioDiaPhuong()
    {
        var refreshExpiresAtUtc = DateTime.UtcNow.AddDays(7);

        var session = _context.StartSession(_currentUser, 1, "RT", refreshExpiresAtUtc);

        session.ExpiresAt.Should().Be(refreshExpiresAtUtc.ToLocalTime());
        session.SessionId.Should().MatchRegex("^[0-9a-f]{32}$");
        session.UserId.Should().Be(1);
        session.RefreshToken.Should().Be("RT");
        _context.ChangeTracker.Entries<UserSession>().Should().ContainSingle();
    }

    // AUTH-UT-166
    [Fact]
    public async Task ThuHoiMoiPhien_CoPhienNgoaiTru_GiuRefreshTokenCuaPhienDo()
    {
        _context.UserSessions.AddRange(
            new UserSession { SessionId = "S1", UserId = 1, RefreshToken = "R1", ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "S2", UserId = 1, RefreshToken = "R2", ExpiresAt = DateTime.Now.AddDays(1) });
        _context.RefreshTokens.AddRange(
            new RefreshToken { UserId = 1, Token = "R1", ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = 1, Token = "R2", ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = 1, Token = "R3", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await _context.SaveChangesAsync();

        await _context.RevokeAllSessionsAsync(_sessionValidation, 1, 1, CancellationToken.None, exceptSessionId: "S1");
        await _context.SaveChangesAsync();

        var tokens = await _context.RefreshTokens.AsNoTracking().ToListAsync();
        tokens.Single(t => t.Token == "R1").IsRevoked.Should().BeFalse();
        tokens.Where(t => t.Token != "R1").Should().OnlyContain(t => t.IsRevoked);
        var sessions = await _context.UserSessions.AsNoTracking().ToListAsync();
        sessions.Single(s => s.SessionId == "S1").IsRevoked.Should().BeFalse();
        sessions.Single(s => s.SessionId == "S2").IsRevoked.Should().BeTrue();
        _sessionValidation.Received(1).InvalidateSessionCache("S2");
        _sessionValidation.DidNotReceive().InvalidateSessionCache("S1");
    }

    // AUTH-UT-167
    [Fact]
    public async Task TangPhienBanQuyen_DanhSachRong_KhongTruyVan()
    {
        var context = Substitute.For<IApplicationDbContext>();

        var result = await context.BumpPermissionsVersionAsync(new List<int>(), CancellationToken.None);

        result.Should().BeEmpty();
        context.ReceivedCalls().Should().BeEmpty();
    }

    // AUTH-UT-168
    [Fact]
    public async Task TangPhienBanQuyen_ChiTangPhienChuaThuHoi()
    {
        _context.UserSessions.AddRange(
            new UserSession { SessionId = "LIVE", UserId = 1, RefreshToken = "R1", ExpiresAt = DateTime.Now.AddDays(1), PermissionsVersion = 2 },
            new UserSession { SessionId = "DEAD", UserId = 1, RefreshToken = "R2", ExpiresAt = DateTime.Now.AddDays(1), PermissionsVersion = 2, IsRevoked = true });
        await _context.SaveChangesAsync();

        var result = await _context.BumpPermissionsVersionAsync(new List<int> { 1 }, CancellationToken.None);
        await _context.SaveChangesAsync();

        result.Should().Equal("LIVE");
        var sessions = await _context.UserSessions.AsNoTracking().ToListAsync();
        sessions.Single(s => s.SessionId == "LIVE").PermissionsVersion.Should().Be(3);
        sessions.Single(s => s.SessionId == "DEAD").PermissionsVersion.Should().Be(2);
    }
}
