using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.RefreshToken;
using HR.Application.Auth.Sessions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>Quản lý phiên đăng nhập: liệt kê phiên đang hoạt động, thu hồi một phiên, thu hồi mọi phiên của user.</summary>
public class SessionsCoverageTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();
    // Người thao tác mặc định: Super Admin (bỏ qua kiểm tra cấp vai trò); các ca kiểm tra cấp bậc tự tạo actor riêng
    private readonly ICurrentUserService _superAdmin = CreateSuperAdmin();

    private static ICurrentUserService CreateSuperAdmin()
    {
        var actor = Substitute.For<ICurrentUserService>();
        actor.UserId.Returns(9);
        actor.IsSuperAdmin.Returns(true);
        actor.IsAdmin.Returns(true);
        actor.MinRoleLevel.Returns(0);
        return actor;
    }

    public SessionsCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void AddUser(int id, string username, string? fullName = null)
    {
        _context.Users.Add(new User { Id = id, Username = username, Email = username + "@example.com", FullName = fullName, PasswordHash = "x", PhoneNumber = "0", RoleId = 1 });
    }

    private UserSession AddSession(string sessionId, int userId, DateTime? expiresAt = null, bool revoked = false,
        DateTime? lastActive = null, string? ip = null, string? device = null, string? browser = null)
    {
        var s = new UserSession
        {
            SessionId = sessionId,
            UserId = userId,
            RefreshToken = "rt-" + sessionId,
            ExpiresAt = expiresAt ?? DateTime.Now.AddDays(1),
            IsRevoked = revoked,
            LastActiveAt = lastActive ?? DateTime.Now,
            IpAddress = ip,
            DeviceName = device,
            Browser = browser
        };
        _context.UserSessions.Add(s);
        return s;
    }

    // ================= GetActiveSessions =================

    [Fact]
    public async Task LayPhienHoatDong_CoPhienHetHanChuaThuHoi_TuDongThuHoiVaLoaiKhoiKetQua()
    {
        AddUser(1, "alice");
        AddSession("live", 1);
        AddSession("expired", 1, expiresAt: DateTime.Now.AddMinutes(-1));
        AddSession("revoked", 1, revoked: true);
        await _context.SaveChangesAsync();

        var result = await new GetActiveSessionsQueryHandler(_context).Handle(new GetActiveSessionsQuery(), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data!.Select(x => x.SessionId).Should().BeEquivalentTo(["live"]);
        var expired = await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "expired");
        expired.IsRevoked.Should().BeTrue();
        expired.RevokedAt.Should().NotBeNull();
        expired.RevokedBy.Should().BeNull();
    }

    [Fact]
    public async Task LayPhienHoatDong_KhongCoPhien_TraVeDanhSachRong()
    {
        var result = await new GetActiveSessionsQueryHandler(_context).Handle(new GetActiveSessionsQuery(), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task LayPhienHoatDong_AnhXaDto_DungGiaTriMacDinhVaDanhDauPhienHienTai()
    {
        AddUser(1, "alice", fullName: null);
        AddUser(2, "bob", fullName: "Bob Nguyễn");
        AddSession("a-old", 1, lastActive: DateTime.Now.AddHours(-2));
        AddSession("b-new", 2, lastActive: DateTime.Now, ip: "10.0.0.1", device: "Chrome trên Windows", browser: "Mozilla/5.0");
        await _context.SaveChangesAsync();

        var result = await new GetActiveSessionsQueryHandler(_context)
            .Handle(new GetActiveSessionsQuery(CurrentSessionId: "b-new"), CancellationToken.None);

        var list = result.Data!;
        // Sắp xếp theo LastActiveAt giảm dần
        list.Select(x => x.SessionId).Should().Equal("b-new", "a-old");

        var bob = list[0];
        bob.UserId.Should().Be(2);
        bob.Username.Should().Be("bob");
        bob.FullName.Should().Be("Bob Nguyễn");
        bob.IpAddress.Should().Be("10.0.0.1");
        bob.DeviceName.Should().Be("Chrome trên Windows");
        bob.Browser.Should().Be("Mozilla/5.0");
        bob.IsCurrentSession.Should().BeTrue();
        bob.IsRevoked.Should().BeFalse();

        var alice = list[1];
        alice.FullName.Should().Be("alice"); // FullName rỗng -> Username
        alice.DeviceName.Should().Be("Thiết bị lạ");
        alice.Browser.Should().Be("Trình duyệt không xác định");
        alice.IpAddress.Should().Be("0.0.0.0");
        alice.IsCurrentSession.Should().BeFalse();
    }

    [Fact]
    public async Task LayPhienHoatDong_KhongTruyenPhienHienTai_KhongPhienNaoDuocDanhDau()
    {
        AddUser(1, "alice");
        AddSession("s1", 1);
        await _context.SaveChangesAsync();

        var result = await new GetActiveSessionsQueryHandler(_context).Handle(new GetActiveSessionsQuery(CurrentSessionId: ""), CancellationToken.None);

        result.Data!.Should().OnlyContain(x => !x.IsCurrentSession);
    }

    [Theory]
    [InlineData(1, new[] { "a1", "a2" })]
    [InlineData(2, new[] { "b1" })]
    [InlineData(0, new[] { "a1", "a2", "b1" })]   // UserId = 0 coi như không lọc
    [InlineData(-5, new[] { "a1", "a2", "b1" })]
    [InlineData(99, new string[0])]
    public async Task LayPhienHoatDong_LocTheoUserId_ChiTraPhienCuaUserDo(int userId, string[] expected)
    {
        AddUser(1, "alice");
        AddUser(2, "bob");
        AddSession("a1", 1);
        AddSession("a2", 1);
        AddSession("b1", 2);
        await _context.SaveChangesAsync();

        var result = await new GetActiveSessionsQueryHandler(_context).Handle(new GetActiveSessionsQuery(UserId: userId), CancellationToken.None);

        result.Data!.Select(x => x.SessionId).Should().BeEquivalentTo(expected);
    }

    [Theory]
    [InlineData("alice", "s-alice")]        // theo Username
    [InlineData("Trần", "s-bob")]           // theo FullName
    [InlineData(" 192.168 ", "s-carol")]    // theo IP, có khoảng trắng thừa
    [InlineData("iPhone", "s-dave")]        // theo DeviceName
    [InlineData("Firefox", "s-erin")]       // theo Browser
    public async Task LayPhienHoatDong_TimKiem_KhopTheoNhieuTruong(string search, string expectedSession)
    {
        AddUser(1, "alice");
        AddUser(2, "bob", "Trần Văn Bob");
        AddUser(3, "carol");
        AddUser(4, "dave");
        AddUser(5, "erin");
        AddSession("s-alice", 1);
        AddSession("s-bob", 2);
        AddSession("s-carol", 3, ip: "192.168.1.5");
        AddSession("s-dave", 4, device: "Safari trên iPhone");
        AddSession("s-erin", 5, browser: "Mozilla Firefox/120");
        await _context.SaveChangesAsync();

        var result = await new GetActiveSessionsQueryHandler(_context).Handle(new GetActiveSessionsQuery(Search: search), CancellationToken.None);

        result.Data!.Select(x => x.SessionId).Should().BeEquivalentTo([expectedSession]);
    }

    [Fact]
    public async Task LayPhienHoatDong_TimKiemKhongKhop_TraVeRong()
    {
        AddUser(1, "alice");
        AddSession("s1", 1, ip: "1.1.1.1", device: "PC", browser: "Edge");
        await _context.SaveChangesAsync();

        var result = await new GetActiveSessionsQueryHandler(_context).Handle(new GetActiveSessionsQuery(Search: "zzz"), CancellationToken.None);

        result.Data.Should().BeEmpty();
    }

    // ================= RevokeSession =================

    [Fact]
    public async Task ThuHoiPhien_PhienKhongTonTai_NemNotFoundVaKhongXoaCache()
    {
        var handler = new RevokeSessionCommandHandler(_context, _sessionValidation, _superAdmin);

        var act = () => handler.Handle(new RevokeSessionCommand("khong-co", 9), CancellationToken.None);

        // [BUG-AUTH-11] 404 thay vì 200 kèm success=false
        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("SESSION_NOT_FOUND");
        _sessionValidation.DidNotReceiveWithAnyArgs().InvalidateSessionCache(default!);
    }

    // AUTH-UT-138 [BUG-AUTH-08]
    [Fact]
    public async Task ThuHoiPhien_PhienDaThuHoi_KhongGhiDeRevokedAtRevokedBy()
    {
        AddUser(1, "alice");
        var t0 = new DateTime(2026, 1, 1, 8, 0, 0);
        var session = AddSession("target", 1, revoked: true);
        session.RevokedAt = t0;
        session.RevokedBy = 9;
        await _context.SaveChangesAsync();
        var otherAdmin = Substitute.For<ICurrentUserService>();
        otherAdmin.UserId.Returns(5);
        otherAdmin.IsSuperAdmin.Returns(true);

        var result = await new RevokeSessionCommandHandler(_context, _sessionValidation, otherAdmin)
            .Handle(new RevokeSessionCommand("target", 5), CancellationToken.None);

        result.Success.Should().BeTrue();
        var stored = await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "target");
        stored.RevokedAt.Should().Be(t0);
        stored.RevokedBy.Should().Be(9);
        _sessionValidation.DidNotReceiveWithAnyArgs().InvalidateSessionCache(default!);
    }

    [Fact]
    public async Task ThuHoiPhien_PhienTonTai_DanhDauThuHoiGhiNguoiThuHoiVaXoaCache()
    {
        AddUser(1, "alice");
        AddSession("target", 1);
        AddSession("keep", 1);
        await _context.SaveChangesAsync();
        var handler = new RevokeSessionCommandHandler(_context, _sessionValidation, _superAdmin);

        var result = await handler.Handle(new RevokeSessionCommand("target", 9), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().BeTrue();
        var target = await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "target");
        target.IsRevoked.Should().BeTrue();
        target.RevokedBy.Should().Be(9);
        target.RevokedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
        (await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "keep")).IsRevoked.Should().BeFalse();
        _sessionValidation.Received(1).InvalidateSessionCache("target");
    }

    [Fact]
    public async Task ThuHoiPhien_SauKhiThuHoi_RefreshTokenCuaPhienBiTuChoi()
    {
        AddUser(1, "alice");
        _context.Roles.Add(new Role { Id = 1, Name = "CANDIDATE", RoleLevelId = 1 });
        AddSession("target", 1);
        _context.RefreshTokens.Add(new RefreshToken { UserId = 1, Token = "rt-target", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await _context.SaveChangesAsync();
        await new RevokeSessionCommandHandler(_context, _sessionValidation, _superAdmin).Handle(new RevokeSessionCommand("target", 9), CancellationToken.None);

        // Phiên đã bị admin thu hồi thì refresh token gắn với phiên không được dùng để lấy access token mới
        var refresh = new RefreshTokenHandler(_context, Substitute.For<IJwtService>(), Substitute.For<ICurrentUserService>());

        var act = () => refresh.Handle(new RefreshTokenCommand("rt-target"), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_SESSION_REVOKED");
    }

    // ================= RevokeAllUserSessions =================

    [Fact]
    public async Task ThuHoiMoiPhien_UserKhongCoPhienHoatDong_TraVe0VaKhongXoaCache()
    {
        AddUser(1, "alice");
        AddSession("old", 1, revoked: true);
        await _context.SaveChangesAsync();
        var handler = new RevokeAllUserSessionsCommandHandler(_context, _sessionValidation, _superAdmin);

        var result = await handler.Handle(new RevokeAllUserSessionsCommand(1, 9), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data.Should().Be(0);
        _sessionValidation.DidNotReceiveWithAnyArgs().InvalidateSessionCache(default!);
    }

    [Fact]
    public async Task ThuHoiMoiPhien_KhongNgoaiTru_ThuHoiMoiPhienCuaUserDichVaKhongDungUserKhac()
    {
        AddUser(1, "alice");
        AddUser(2, "bob");
        AddSession("a1", 1);
        AddSession("a2", 1);
        var alreadyRevoked = AddSession("a-old", 1, revoked: true);
        alreadyRevoked.RevokedBy = 1;
        AddSession("b1", 2);
        await _context.SaveChangesAsync();
        var handler = new RevokeAllUserSessionsCommandHandler(_context, _sessionValidation, _superAdmin);

        var result = await handler.Handle(new RevokeAllUserSessionsCommand(1, 9), CancellationToken.None);

        result.Data.Should().Be(2);
        var sessions = await _context.UserSessions.AsNoTracking().ToListAsync();
        sessions.Where(s => s.SessionId is "a1" or "a2").Should().OnlyContain(s => s.IsRevoked && s.RevokedBy == 9 && s.RevokedAt != null);
        sessions.Single(s => s.SessionId == "a-old").RevokedBy.Should().Be(1); // phiên đã thu hồi trước đó giữ nguyên thông tin
        sessions.Single(s => s.SessionId == "b1").IsRevoked.Should().BeFalse();
        _sessionValidation.Received(1).InvalidateSessionCache("a1");
        _sessionValidation.Received(1).InvalidateSessionCache("a2");
        _sessionValidation.DidNotReceive().InvalidateSessionCache("b1");
        _sessionValidation.DidNotReceive().InvalidateSessionCache("a-old");
    }

    [Fact]
    public async Task ThuHoiMoiPhien_CoPhienNgoaiTru_GiuLaiPhienDo()
    {
        AddUser(1, "alice");
        AddSession("current", 1);
        AddSession("other", 1);
        await _context.SaveChangesAsync();
        var handler = new RevokeAllUserSessionsCommandHandler(_context, _sessionValidation, _superAdmin);

        var result = await handler.Handle(new RevokeAllUserSessionsCommand(1, 1, "current"), CancellationToken.None);

        result.Data.Should().Be(1);
        (await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "current")).IsRevoked.Should().BeFalse();
        (await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "other")).IsRevoked.Should().BeTrue();
        _sessionValidation.DidNotReceive().InvalidateSessionCache("current");
    }

    [Fact]
    public async Task ThuHoiMoiPhien_PhienNgoaiTruCuaUserKhac_VanThuHoiToanBoPhienUserDich()
    {
        AddUser(1, "alice");
        AddUser(2, "bob");
        AddSession("a1", 1);
        AddSession("b-current", 2);
        await _context.SaveChangesAsync();
        var handler = new RevokeAllUserSessionsCommandHandler(_context, _sessionValidation, _superAdmin);

        // Admin (user 2) thu hồi phiên của alice, "ngoại trừ phiên hiện tại" là phiên của chính admin
        var result = await handler.Handle(new RevokeAllUserSessionsCommand(1, 2, "b-current"), CancellationToken.None);

        result.Data.Should().Be(1);
        (await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "a1")).IsRevoked.Should().BeTrue();
        (await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "b-current")).IsRevoked.Should().BeFalse();
    }

    [Fact]
    public async Task ThuHoiPhien_PhienCuaNguoiCapCaoHon_NemForbidden()
    {
        _context.Roles.Add(new Role { Id = 10, Name = "Super Admin", Level = 0, RoleLevelId = 1, IsActive = true });
        AddUser(10, "superadmin");
        _context.Users.Local.Single(u => u.Id == 10).RoleId = 10;
        AddSession("sa-session", 10);
        await _context.SaveChangesAsync();

        var actor = Substitute.For<ICurrentUserService>();
        actor.UserId.Returns(99);
        actor.IsSuperAdmin.Returns(false);
        actor.MinRoleLevel.Returns(2);

        var handler = new RevokeSessionCommandHandler(_context, _sessionValidation, actor);
        var act = () => handler.Handle(new RevokeSessionCommand("sa-session", 99), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "sa-session")).IsRevoked.Should().BeFalse();
    }

    [Fact]
    public async Task ThuHoiMoiPhien_UserDichCapCaoHon_NemForbidden()
    {
        _context.Roles.Add(new Role { Id = 10, Name = "Super Admin", Level = 0, RoleLevelId = 1, IsActive = true });
        AddUser(10, "superadmin");
        _context.Users.Local.Single(u => u.Id == 10).RoleId = 10;
        AddSession("sa-session", 10);
        await _context.SaveChangesAsync();

        var actor = Substitute.For<ICurrentUserService>();
        actor.UserId.Returns(99);
        actor.IsSuperAdmin.Returns(false);
        actor.MinRoleLevel.Returns(2);

        var handler = new RevokeAllUserSessionsCommandHandler(_context, _sessionValidation, actor);
        var act = () => handler.Handle(new RevokeAllUserSessionsCommand(10, 99), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await _context.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == "sa-session")).IsRevoked.Should().BeFalse();
    }

    // AUTH-UT-133
    [Fact]
    public async Task LayPhienHoatDong_SapXepTheoLanHoatDongGanNhat()
    {
        AddUser(1, "alice");
        AddSession("mid", 1, lastActive: DateTime.Now.AddHours(-1));
        AddSession("old", 1, lastActive: DateTime.Now.AddDays(-1));
        AddSession("new", 1, lastActive: DateTime.Now);
        await _context.SaveChangesAsync();

        var result = await new GetActiveSessionsQueryHandler(_context).Handle(new GetActiveSessionsQuery(), CancellationToken.None);

        result.Data!.Select(x => x.SessionId).Should().Equal("new", "mid", "old");
    }

    // AUTH-UT-144
    [Fact]
    public async Task ThuHoiMoiPhien_ThuHoiCaRefreshTokenCuaUser()
    {
        AddUser(1, "alice");
        AddSession("a1", 1);
        AddSession("keep", 1);
        _context.RefreshTokens.AddRange(
            new RefreshToken { UserId = 1, Token = "rt-a1", ExpiresAt = DateTime.UtcNow.AddDays(3) },
            new RefreshToken { UserId = 1, Token = "rt-keep", ExpiresAt = DateTime.UtcNow.AddDays(3) },
            new RefreshToken { UserId = 1, Token = "rt-orphan", ExpiresAt = DateTime.UtcNow.AddDays(3) });
        await _context.SaveChangesAsync();
        var handler = new RevokeAllUserSessionsCommandHandler(_context, _sessionValidation, _superAdmin);

        await handler.Handle(new RevokeAllUserSessionsCommand(1, 9, "keep"), CancellationToken.None);

        var tokens = await _context.RefreshTokens.AsNoTracking().ToListAsync();
        tokens.Single(t => t.Token == "rt-keep").IsRevoked.Should().BeFalse();
        tokens.Where(t => t.Token != "rt-keep").Should().OnlyContain(t => t.IsRevoked);
    }
}
