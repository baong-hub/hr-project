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
}
