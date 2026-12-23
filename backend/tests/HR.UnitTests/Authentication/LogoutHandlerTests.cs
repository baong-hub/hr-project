using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Logout;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>Đăng xuất: thu hồi refresh token và phiên (sid) hiện tại.</summary>
public class LogoutHandlerTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();

    public LogoutHandlerTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private LogoutHandler Handler() => new(_context, _currentUser, _sessionValidation);

    private async Task SeedAsync(bool sessionRevoked = false, int? revokedBy = null, DateTime? revokedAt = null)
    {
        _context.RefreshTokens.Add(new RefreshToken { UserId = 5, Token = "RT1", ExpiresAt = DateTime.UtcNow.AddDays(3) });
        _context.UserSessions.Add(new UserSession
        {
            SessionId = "S1", UserId = 5, RefreshToken = "RT1", ExpiresAt = DateTime.Now.AddDays(3),
            IsRevoked = sessionRevoked, RevokedBy = revokedBy, RevokedAt = revokedAt
        });
        await _context.SaveChangesAsync();
    }

    // AUTH-UT-027
    [Fact]
    public async Task DangXuat_TokenVaPhienHopLe_ThuHoiTokenPhienVaXoaCache()
    {
        await SeedAsync();
        _currentUser.UserId.Returns(5);
        _currentUser.SessionId.Returns("S1");

        var result = await Handler().Handle(new LogoutCommand("RT1"), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.RefreshTokens.AsNoTracking().SingleAsync()).IsRevoked.Should().BeTrue();
        var session = await _context.UserSessions.AsNoTracking().SingleAsync();
        session.IsRevoked.Should().BeTrue();
        session.RevokedAt.Should().NotBeNull();
        session.RevokedBy.Should().Be(5);
        _sessionValidation.Received(1).InvalidateSessionCache("S1");
    }

    // AUTH-UT-028
    [Fact]
    public async Task DangXuat_KhongCoSessionIdTimPhienTheoRefreshToken()
    {
        await SeedAsync();
        _currentUser.UserId.Returns(5);
        _currentUser.SessionId.Returns((string?)null);

        await Handler().Handle(new LogoutCommand("RT1"), CancellationToken.None);

        (await _context.UserSessions.AsNoTracking().SingleAsync()).IsRevoked.Should().BeTrue();
        _sessionValidation.Received(1).InvalidateSessionCache("S1");
    }

    // AUTH-UT-029
    [Fact]
    public async Task DangXuat_TokenKhongTonTai_VanTraVeTrue()
    {
        _currentUser.UserId.Returns(5);
        _currentUser.SessionId.Returns((string?)null);

        var result = await Handler().Handle(new LogoutCommand("LA"), CancellationToken.None);

        result.Should().BeTrue();
        _sessionValidation.DidNotReceiveWithAnyArgs().InvalidateSessionCache(default!);
    }

    // AUTH-UT-030
    [Fact]
    public async Task DangXuat_PhienDaThuHoi_KhongGhiDeThongTinThuHoi()
    {
        var revokedAt = DateTime.Now.AddHours(-1);
        await SeedAsync(sessionRevoked: true, revokedBy: 9, revokedAt: revokedAt);
        _currentUser.UserId.Returns(5);
        _currentUser.SessionId.Returns("S1");

        await Handler().Handle(new LogoutCommand("RT1"), CancellationToken.None);

        var session = await _context.UserSessions.AsNoTracking().SingleAsync();
        session.RevokedBy.Should().Be(9);
        session.RevokedAt.Should().Be(revokedAt);
        _sessionValidation.DidNotReceiveWithAnyArgs().InvalidateSessionCache(default!);
    }

    // AUTH-UT-031
    [Fact]
    public async Task DangXuat_UserIdBang0_RevokedByLaChuPhien()
    {
        await SeedAsync();
        _currentUser.UserId.Returns(0);
        _currentUser.SessionId.Returns((string?)null);

        await Handler().Handle(new LogoutCommand("RT1"), CancellationToken.None);

        (await _context.UserSessions.AsNoTracking().SingleAsync()).RevokedBy.Should().Be(5);
    }
}
