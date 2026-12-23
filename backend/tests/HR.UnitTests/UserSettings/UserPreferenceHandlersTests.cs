using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.UserSettings.Commands.UpdateLanguage;
using HR.Application.UserSettings.Commands.UpdateTheme;
using HR.Application.UserSettings.Commands.UpdateUserColumnSetting;
using HR.Application.UserSettings.Queries.GetMyUserSettings;
using HR.Application.UserSettings.Queries.GetUserColumnSetting;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.UserSettings;

/// <summary>Test tuỳ chọn cá nhân: giao diện sáng/tối, ngôn ngữ, cấu hình cột bảng.</summary>
public class UserPreferenceHandlersTests : IDisposable
{
    private const int UserId = 42;
    private static readonly DateTime FixedNow = new(2026, 12, 17, 9, 30, 0);

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IDateTimeProvider _clock = Substitute.For<IDateTimeProvider>();

    public UserPreferenceHandlersTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        _currentUser.UserId.Returns(UserId);
        _clock.Now.Returns(FixedNow);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void AddSetting(int userId, ThemeMode theme, string language)
    {
        _context.UserSettings.Add(new UserSetting
        {
            UserId = userId, ThemeMode = theme, Language = language, UpdatedAt = new DateTime(2025, 1, 1)
        });
        _context.SaveChanges();
    }

    // =====================================================================
    // UpdateTheme
    // =====================================================================

    [Fact]
    public async Task UpdateTheme_ChuaCoCaiDat_TaoMoiVoiNgonNguMacDinh()
    {
        var result = await new UpdateThemeHandler(_context, _currentUser, _clock)
            .Handle(new UpdateThemeCommand(ThemeMode.Dark), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data!.ThemeMode.Should().Be(ThemeMode.Dark);
        result.Data.Language.Should().Be("vi");
        result.Data.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10)); // DbContext tự ghi đè UpdatedAt khi lưu

        var saved = await _context.UserSettings.SingleAsync();
        saved.UserId.Should().Be(UserId);
        saved.ThemeMode.Should().Be(ThemeMode.Dark);
        saved.CreatedAt.Should().Be(FixedNow);
    }

    [Fact]
    public async Task UpdateTheme_DaCoCaiDat_ChiDoiThemeVaTraVeNgonNguDangDung()
    {
        AddSetting(UserId, ThemeMode.Light, "en");
        AddSetting(99, ThemeMode.Light, "vi"); // người khác, không bị ảnh hưởng

        var result = await new UpdateThemeHandler(_context, _currentUser, _clock)
            .Handle(new UpdateThemeCommand(ThemeMode.Dark), CancellationToken.None);

        result.Data!.ThemeMode.Should().Be(ThemeMode.Dark);
        result.Data.Language.Should().Be("en"); // lỗi cũ: Language bị bỏ sót -> null
        result.Data.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10)); // DbContext tự ghi đè UpdatedAt khi lưu
        (await _context.UserSettings.CountAsync()).Should().Be(2);
        (await _context.UserSettings.SingleAsync(s => s.UserId == 99)).ThemeMode.Should().Be(ThemeMode.Light);
    }

    [Theory]
    [InlineData(ThemeMode.Light, true)]
    [InlineData(ThemeMode.Dark, true)]
    [InlineData((ThemeMode)99, false)]
    public void UpdateThemeValidator_ChiChapNhanGiaTriTrongEnum(ThemeMode mode, bool valid)
    {
        new UpdateThemeValidator().Validate(new UpdateThemeCommand(mode)).IsValid.Should().Be(valid);
    }

    // =====================================================================
    // UpdateLanguage
    // =====================================================================

    [Fact]
    public async Task UpdateLanguage_ChuaCoCaiDat_TaoMoiVoiThemeSang()
    {
        var result = await new UpdateLanguageHandler(_context, _currentUser, _clock)
            .Handle(new UpdateLanguageCommand("en"), CancellationToken.None);

        result.Data!.Language.Should().Be("en");
        result.Data.ThemeMode.Should().Be(ThemeMode.Light);
        result.Data.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10)); // DbContext tự ghi đè UpdatedAt khi lưu
        var saved = await _context.UserSettings.SingleAsync();
        saved.UserId.Should().Be(UserId);
        saved.CreatedAt.Should().Be(FixedNow);
    }

    [Fact]
    public async Task UpdateLanguage_DaCoCaiDat_ChiDoiNgonNguGiuTheme()
    {
        AddSetting(UserId, ThemeMode.Dark, "vi");

        var result = await new UpdateLanguageHandler(_context, _currentUser, _clock)
            .Handle(new UpdateLanguageCommand("en"), CancellationToken.None);

        result.Data!.Language.Should().Be("en");
        result.Data.ThemeMode.Should().Be(ThemeMode.Dark);
        var saved = await _context.UserSettings.SingleAsync();
        saved.Language.Should().Be("en");
        saved.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10)); // DbContext tự ghi đè UpdatedAt khi lưu
    }

    [Theory]
    [InlineData("vi", true)]
    [InlineData("en", true)]
    [InlineData("", false)]
    [InlineData("EN", false)]
    [InlineData("fr", false)]
    public void UpdateLanguageValidator_ChiChapNhanViHoacEn(string language, bool valid)
    {
        new UpdateLanguageValidator().Validate(new UpdateLanguageCommand(language)).IsValid.Should().Be(valid);
    }

    // =====================================================================
    // GetMyUserSettings
    // =====================================================================

    [Fact]
    public async Task GetMySettings_ChuaCoCaiDat_TraVeMacDinhSangVaTiengViet()
    {
        var result = await new GetMyUserSettingsHandler(_context, _currentUser)
            .Handle(new GetMyUserSettingsQuery(), CancellationToken.None);

        result.Data!.ThemeMode.Should().Be(ThemeMode.Light);
        result.Data.Language.Should().Be("vi");
        result.Data.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
        (await _context.UserSettings.CountAsync()).Should().Be(0); // chỉ đọc, không tạo bản ghi
    }

    [Fact]
    public async Task GetMySettings_DaCoCaiDat_TraVeCaiDatCuaChinhMinh()
    {
        AddSetting(99, ThemeMode.Light, "vi");
        AddSetting(UserId, ThemeMode.Dark, "en");

        var result = await new GetMyUserSettingsHandler(_context, _currentUser)
            .Handle(new GetMyUserSettingsQuery(), CancellationToken.None);

        result.Data!.ThemeMode.Should().Be(ThemeMode.Dark);
        result.Data.Language.Should().Be("en");
        result.Data.UpdatedAt.Should().Be(new DateTime(2025, 1, 1));
    }

    // =====================================================================
    // Cấu hình cột bảng (UserColumnSetting)
    // =====================================================================

    private UpdateUserColumnSettingHandler UpdateColumns() => new(_context, _currentUser, _clock);
    private GetUserColumnSettingHandler GetColumns() => new(_context, _currentUser);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ColumnSetting_ChuaDangNhap_TraVeUnauthorized(int userId)
    {
        _currentUser.UserId.Returns(userId);

        var update = await UpdateColumns().Handle(new UpdateUserColumnSettingCommand("jobs", "[]"), CancellationToken.None);
        var get = await GetColumns().Handle(new GetUserColumnSettingQuery("jobs"), CancellationToken.None);

        update.Success.Should().BeFalse();
        update.Error!.Code.Should().Be("UNAUTHORIZED");
        get.Success.Should().BeFalse();
        get.Error!.Code.Should().Be("UNAUTHORIZED");
        (await _context.UserColumnSettings.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ColumnSetting_ChuaLuu_TraVeJsonRong()
    {
        var result = await GetColumns().Handle(new GetUserColumnSettingQuery("jobs"), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data!.GridKey.Should().Be("jobs");
        result.Data.ColumnSettingsJson.Should().BeEmpty();
    }

    [Fact]
    public async Task ColumnSetting_LuuLanDau_TaoMoiRoiDocLaiDuoc()
    {
        var saved = await UpdateColumns().Handle(new UpdateUserColumnSettingCommand("jobs", "[\"title\"]"), CancellationToken.None);

        saved.Data!.GridKey.Should().Be("jobs");
        saved.Data.ColumnSettingsJson.Should().Be("[\"title\"]");
        saved.Data.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10)); // DbContext tự ghi đè UpdatedAt khi lưu

        var read = await GetColumns().Handle(new GetUserColumnSettingQuery("jobs"), CancellationToken.None);
        read.Data!.ColumnSettingsJson.Should().Be("[\"title\"]");
        read.Data.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10)); // DbContext tự ghi đè UpdatedAt khi lưu
        (await _context.UserColumnSettings.SingleAsync()).CreatedAt.Should().Be(FixedNow);
    }

    [Fact]
    public async Task ColumnSetting_LuuLai_GhiDeDungBangCuaDungNguoi()
    {
        _context.UserColumnSettings.AddRange(
            new UserColumnSetting { UserId = UserId, GridKey = "jobs", ColumnSettingsJson = "old" },
            new UserColumnSetting { UserId = UserId, GridKey = "candidates", ColumnSettingsJson = "keep-1" },
            new UserColumnSetting { UserId = 99, GridKey = "jobs", ColumnSettingsJson = "keep-2" });
        _context.SaveChanges();

        await UpdateColumns().Handle(new UpdateUserColumnSettingCommand("jobs", "new"), CancellationToken.None);

        (await _context.UserColumnSettings.CountAsync()).Should().Be(3);
        (await _context.UserColumnSettings.SingleAsync(s => s.UserId == UserId && s.GridKey == "jobs"))
            .ColumnSettingsJson.Should().Be("new");
        (await _context.UserColumnSettings.SingleAsync(s => s.GridKey == "candidates")).ColumnSettingsJson.Should().Be("keep-1");
        (await _context.UserColumnSettings.SingleAsync(s => s.UserId == 99)).ColumnSettingsJson.Should().Be("keep-2");
    }
}
