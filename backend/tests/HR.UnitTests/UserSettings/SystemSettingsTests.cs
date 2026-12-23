using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Settings;
using HR.Application.UserSettings.Commands.UpdateSystemConfigs;
using HR.Application.UserSettings.Queries.GetSystemConfigsGrouped;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.UserSettings;

public class SystemSettingsTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IEncryptionService _encryptionService;
    private readonly ISettingService _settingService;

    public SystemSettingsTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _context = new ApplicationDbContext(options);
        _encryptionService = Substitute.For<IEncryptionService>();
        _encryptionService.Encrypt(Arg.Any<string>()).Returns(x => "ENC_" + x.Arg<string>());
        _encryptionService.Decrypt(Arg.Any<string>()).Returns(x => x.Arg<string>().Replace("ENC_", ""));
        _settingService = Substitute.For<ISettingService>();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value))
            .Build();

    private async Task AddConfigAsync(string key, string value, string group = "SMTP")
    {
        _context.SettingConfigs.Add(new SettingConfig { ConfigKey = key, ConfigValue = value, Group = group });
        await _context.SaveChangesAsync();
    }

    [Fact]
    public async Task UpdateSystemConfigs_WhenUpdatingSmtpPassword_ShouldEncryptStripSpacesAndReturnMaskedValue()
    {
        await AddConfigAsync("smtp.password", "");
        var handler = new UpdateSystemConfigsCommandHandler(_context, _encryptionService, _settingService);

        var result = await handler.Handle(new UpdateSystemConfigsCommand(new List<UpdateSystemConfigItemDto>
        {
            new("smtp.password", "abcd efgh ijkl mnop")
        }), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data!["smtp.password"].Should().Be(SystemConfigKeys.MaskedValue);
        (await _context.SettingConfigs.FirstAsync(s => s.ConfigKey == "smtp.password"))
            .ConfigValue.Should().Be("ENC_abcdefghijklmnop");
        _settingService.Received(1).ClearCache();
    }

    [Fact]
    public async Task UpdateSystemConfigs_EmptySecret_KeepsSavedValue_ButClearFlagRemovesIt()
    {
        await AddConfigAsync(SystemConfigKeys.GeminiApiKey, "ENC_old-key", "AI");
        var handler = new UpdateSystemConfigsCommandHandler(_context, _encryptionService, _settingService);

        // Để trống ô bí mật = giữ nguyên
        await handler.Handle(new UpdateSystemConfigsCommand([new(SystemConfigKeys.GeminiApiKey, "")]), CancellationToken.None);
        (await _context.SettingConfigs.AsNoTracking().FirstAsync()).ConfigValue.Should().Be("ENC_old-key");

        // Bấm xoá = quay về dùng file cấu hình
        await handler.Handle(new UpdateSystemConfigsCommand([new(SystemConfigKeys.GeminiApiKey, "", Clear: true)]), CancellationToken.None);
        (await _context.SettingConfigs.AsNoTracking().FirstAsync()).ConfigValue.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSystemConfigsGrouped_NeverReturnsSecret_AndReportsSourceFlags()
    {
        await AddConfigAsync("smtp.password", "ENC_SecretValue");
        await AddConfigAsync(SystemConfigKeys.GeminiApiKey, "", "AI");
        var handler = new GetSystemConfigsGroupedQueryHandler(_context, Config(("Gemini:ApiKey", "file-key")));

        var groups = await handler.Handle(new GetSystemConfigsGroupedQuery(), CancellationToken.None);

        var pass = groups.Single(g => g.GroupName == "SMTP").Items.Single(i => i.ConfigKey == "smtp.password");
        pass.ConfigValue.Should().BeEmpty();
        pass.IsSecret.Should().BeTrue();
        pass.HasValue.Should().BeTrue();

        var gemini = groups.Single(g => g.GroupName == "AI").Items.Single();
        gemini.IsSecret.Should().BeTrue();
        gemini.HasValue.Should().BeFalse();
        gemini.HasFileFallback.Should().BeTrue();
    }

    [Fact]
    public async Task IntegrationSettings_PrefersAppValue_ThenFile_IgnoresPlaceholders()
    {
        var config = Config(("Gemini:ApiKey", "file-key"), ("Smtp:Password", "file-pass"), ("Smtp:Host", "file-host"));
        var settings = new IntegrationSettings(_context, config, _encryptionService);

        await AddConfigAsync(SystemConfigKeys.GeminiApiKey, "ENC_app-key", "AI");      // nhập trên phần mềm (mã hoá)
        await AddConfigAsync("smtp.password", "***REDACTED_APP_PASSWORD***");            // placeholder seed
        await AddConfigAsync("smtp.host", "");                                            // để trống

        (await settings.GetAsync(SystemConfigKeys.GeminiApiKey)).Should().Be("app-key");
        (await settings.GetAsync(SystemConfigKeys.SmtpPassword)).Should().Be("file-pass");
        (await settings.GetAsync(SystemConfigKeys.SmtpHost)).Should().Be("file-host");
        (await settings.GetAsync(SystemConfigKeys.ZaloAccessToken)).Should().BeNull();
    }

    [Fact]
    public async Task UpdateSystemConfigs_DanhSachRongHoacNull_TraVeInvalidInputVaKhongXoaCache()
    {
        var handler = new UpdateSystemConfigsCommandHandler(_context, _encryptionService, _settingService);

        var empty = await handler.Handle(new UpdateSystemConfigsCommand([]), CancellationToken.None);
        var nul = await handler.Handle(new UpdateSystemConfigsCommand(null!), CancellationToken.None);

        empty.Success.Should().BeFalse();
        empty.Error!.Code.Should().Be("INVALID_INPUT");
        nul.Error!.Code.Should().Be("INVALID_INPUT");
        _settingService.DidNotReceive().ClearCache();
    }

    [Fact]
    public async Task UpdateSystemConfigs_KhoaThuong_TrimVaLuuNguyenVan_KhoaLaBiBoQua()
    {
        await AddConfigAsync(SystemConfigKeys.SmtpHost, "old.host");
        await AddConfigAsync(SystemConfigKeys.SmtpPort, "25");
        var handler = new UpdateSystemConfigsCommandHandler(_context, _encryptionService, _settingService);

        var result = await handler.Handle(new UpdateSystemConfigsCommand(
        [
            new(SystemConfigKeys.SmtpHost, "  smtp.gmail.com  "),
            new(SystemConfigKeys.SmtpPort, null!),          // null -> chuỗi rỗng
            new("khoa.khong.khai.bao", "hack")              // không cho tạo khoá tuỳ ý
        ]), CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Data!.Should().HaveCount(2).And.NotContainKey("khoa.khong.khai.bao");
        result.Data[SystemConfigKeys.SmtpHost].Should().Be("smtp.gmail.com");
        result.Data[SystemConfigKeys.SmtpPort].Should().BeEmpty();
        (await _context.SettingConfigs.CountAsync()).Should().Be(2);
        _encryptionService.DidNotReceiveWithAnyArgs().Encrypt(default!);
        _settingService.Received(1).ClearCache();
    }

    [Fact]
    public async Task UpdateSystemConfigs_KhoaBiMatKhacSmtp_MaHoaNhungKhongXoaDauCach()
    {
        await AddConfigAsync(SystemConfigKeys.GeminiApiKey, "", "AI");
        var handler = new UpdateSystemConfigsCommandHandler(_context, _encryptionService, _settingService);

        var result = await handler.Handle(new UpdateSystemConfigsCommand([new(SystemConfigKeys.GeminiApiKey, " key with space ")]),
            CancellationToken.None);

        (await _context.SettingConfigs.SingleAsync()).ConfigValue.Should().Be("ENC_key with space");
        result.Data![SystemConfigKeys.GeminiApiKey].Should().Be(SystemConfigKeys.MaskedValue);
    }

    [Fact]
    public async Task UpdateSystemConfigs_GiuPlaceholderMatKhau_KhongDoiGiaTriVaTraVeMask()
    {
        await AddConfigAsync(SystemConfigKeys.SmtpPassword, "ENC_saved");
        var handler = new UpdateSystemConfigsCommandHandler(_context, _encryptionService, _settingService);

        var result = await handler.Handle(new UpdateSystemConfigsCommand([new(SystemConfigKeys.SmtpPassword, SystemConfigKeys.MaskedValue)]),
            CancellationToken.None);

        (await _context.SettingConfigs.SingleAsync()).ConfigValue.Should().Be("ENC_saved");
        result.Data![SystemConfigKeys.SmtpPassword].Should().Be(SystemConfigKeys.MaskedValue);
        _encryptionService.DidNotReceiveWithAnyArgs().Encrypt(default!);
    }

    [Fact]
    public async Task UpdateSystemConfigs_ChiSuaCauHinhToanHeThong_KhongSuaCauHinhTheoChiNhanh()
    {
        _context.SettingConfigs.Add(new SettingConfig { ConfigKey = SystemConfigKeys.SmtpHost, ConfigValue = "site.host", SiteId = 3 });
        await AddConfigAsync(SystemConfigKeys.SmtpHost, "global.host");
        var handler = new UpdateSystemConfigsCommandHandler(_context, _encryptionService, _settingService);

        var result = await handler.Handle(new UpdateSystemConfigsCommand([new(SystemConfigKeys.SmtpHost, "new.host")]), CancellationToken.None);

        result.Data!.Should().ContainSingle().Which.Value.Should().Be("new.host");
        (await _context.SettingConfigs.SingleAsync(s => s.SiteId == 3)).ConfigValue.Should().Be("site.host");
    }

    [Fact]
    public async Task GetSystemConfigsGrouped_SapXepNhomTheoThuTuCoDinh_NhomTrongThanhKhac()
    {
        await AddConfigAsync("zeta.x", "1", "Zeta");
        await AddConfigAsync("misc.x", "2", "");
        await AddConfigAsync("pay.x", "3", "Thanh toán");
        await AddConfigAsync(SystemConfigKeys.SmtpHost, "smtp.gmail.com", "SMTP");
        await AddConfigAsync("alpha.x", "4", "Alpha");
        await AddConfigAsync("sys.x", "5", "System");
        await AddConfigAsync("zalo.x", "6", "Zalo ZNS");
        await AddConfigAsync(SystemConfigKeys.GeminiModel, "***REDACTED***", "AI");
        _context.SettingConfigs.Add(new SettingConfig { ConfigKey = "site.only", ConfigValue = "x", Group = "System", SiteId = 2 });
        await _context.SaveChangesAsync();
        var handler = new GetSystemConfigsGroupedQueryHandler(_context, Config());

        var groups = await handler.Handle(new GetSystemConfigsGroupedQuery(), CancellationToken.None);

        groups.Select(g => g.GroupName).Should().Equal("System", "SMTP", "AI", "Zalo ZNS", "Thanh toán", "Alpha", "Khác", "Zeta");
        groups[0].Items.Should().ContainSingle().Which.ConfigKey.Should().Be("sys.x"); // bỏ cấu hình theo chi nhánh

        var host = groups[1].Items.Single();
        host.ConfigValue.Should().Be("smtp.gmail.com");
        host.IsSecret.Should().BeFalse();
        host.HasValue.Should().BeTrue();
        host.HasFileFallback.Should().BeFalse(); // file cấu hình không có Smtp:Host

        var model = groups[2].Items.Single();
        model.ConfigValue.Should().BeEmpty(); // placeholder không hiển thị
        model.HasValue.Should().BeFalse();

        var misc = groups.Single(g => g.GroupName == "Khác").Items.Single();
        misc.Group.Should().Be("Khác");
    }
}
