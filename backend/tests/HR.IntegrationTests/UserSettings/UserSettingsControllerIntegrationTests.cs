using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.UserSettings;

/// <summary>Toàn bộ endpoint /api/v1/user-settings (SET-IT-001 … SET-IT-021).</summary>
[Collection(IntegrationTestCollection.Name)]
public class UserSettingsControllerIntegrationTests : IAsyncLifetime
{
    private const int AdminId = 801, CandidateId = 802, EmployerUserId = 803;
    private const string Base = "/api/v1/user-settings";

    private readonly HrApiFactory _factory;

    public UserSettingsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "admin801@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateUserAsync(db, CandidateId, "candidate802@example.com", TestRoles.Candidate);
            await TestDatabaseHelper.CreateUserAsync(db, EmployerUserId, "employer803@example.com", TestRoles.Employer);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private Task SeedSettingAsync(int userId, ThemeMode theme, string language) => _factory.WithDbAsync(async db =>
    {
        db.UserSettings.Add(new UserSetting { UserId = userId, ThemeMode = theme, Language = language });
        await db.SaveChangesAsync();
    });

    // ───────────── GET /me ─────────────

    // SET-IT-001
    [Fact]
    public async Task GetMySettings_ChuaCauHinh_TraVeMacDinh()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.GetAsync($"{Base}/me");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("themeMode").GetString().Should().Be("Light");
        data.GetProperty("language").GetString().Should().Be("vi");
        (await _factory.WithDbAsync(db => db.UserSettings.AnyAsync(s => s.UserId == CandidateId))).Should().BeFalse();
    }

    // SET-IT-002
    [Fact]
    public async Task GetMySettings_DaLuu_TraVeGiaTriDaLuu()
    {
        await SeedSettingAsync(CandidateId, ThemeMode.Dark, "en");
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.GetAsync($"{Base}/me");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("themeMode").GetString().Should().Be("Dark");
        data.GetProperty("language").GetString().Should().Be("en");
    }

    // SET-IT-003
    [Fact]
    public async Task GetMySettings_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{Base}/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── PUT /me/theme ─────────────

    // SET-IT-004
    [Fact]
    public async Task UpdateTheme_HopLe_GiuNgonNguVaCapNhatDb()
    {
        await SeedSettingAsync(CandidateId, ThemeMode.Light, "en");
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync($"{Base}/me/theme", new { themeMode = "Dark" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("themeMode").GetString().Should().Be("Dark");
        data.GetProperty("language").GetString().Should().Be("en");
        var saved = await _factory.WithDbAsync(db => db.UserSettings.AsNoTracking().SingleAsync(s => s.UserId == CandidateId));
        saved.ThemeMode.Should().Be(ThemeMode.Dark);
        saved.Language.Should().Be("en");
    }

    // SET-IT-005
    [Fact]
    public async Task UpdateTheme_NgoaiEnum_TraVe400()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync($"{Base}/me/theme", new { themeMode = 99 });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        (await _factory.WithDbAsync(db => db.UserSettings.AnyAsync(s => s.UserId == CandidateId))).Should().BeFalse();
    }

    // SET-IT-006
    [Fact]
    public async Task UpdateTheme_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PutAsJsonAsync($"{Base}/me/theme", new { themeMode = "Dark" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── PUT /me/language ─────────────

    // SET-IT-007
    [Fact]
    public async Task UpdateLanguage_HopLe_CapNhatDb()
    {
        await SeedSettingAsync(CandidateId, ThemeMode.Dark, "vi");
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync($"{Base}/me/language", new { language = "en" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("data").GetProperty("language").GetString().Should().Be("en");
        var saved = await _factory.WithDbAsync(db => db.UserSettings.AsNoTracking().SingleAsync(s => s.UserId == CandidateId));
        saved.Language.Should().Be("en");
        saved.ThemeMode.Should().Be(ThemeMode.Dark);
    }

    // SET-IT-008
    [Theory]
    [InlineData("fr")]
    [InlineData("")]
    public async Task UpdateLanguage_KhongHopLe_TraVe400(string language)
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync($"{Base}/me/language", new { language });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
    }

    // SET-IT-009
    [Fact]
    public async Task UpdateLanguage_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PutAsJsonAsync($"{Base}/me/language", new { language = "en" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── GET /columns/{gridKey} ─────────────

    // SET-IT-010
    [Fact]
    public async Task GetColumnSetting_DaLuu_TraVeDungCauHinh()
    {
        const string json = "[\"title\",\"salary\"]";
        await _factory.WithDbAsync(async db =>
        {
            db.UserColumnSettings.Add(new UserColumnSetting { UserId = CandidateId, GridKey = "jobs", ColumnSettingsJson = json });
            db.UserColumnSettings.Add(new UserColumnSetting { UserId = EmployerUserId, GridKey = "jobs", ColumnSettingsJson = "[\"other\"]" });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.GetAsync($"{Base}/columns/jobs");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("gridKey").GetString().Should().Be("jobs");
        data.GetProperty("columnSettingsJson").GetString().Should().Be(json);
    }

    // SET-IT-011
    [Fact]
    public async Task GetColumnSetting_ChuaCoCauHinh_TraVeChuoiRong()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.GetAsync($"{Base}/columns/unknown-grid");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("gridKey").GetString().Should().Be("unknown-grid");
        data.GetProperty("columnSettingsJson").GetString().Should().BeEmpty();
    }

    // SET-IT-012
    [Fact]
    public async Task GetColumnSetting_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{Base}/columns/jobs");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── PUT /columns/{gridKey} ─────────────

    // SET-IT-013
    [Fact]
    public async Task UpdateColumnSetting_Moi_LuuDungUserVaGridKey()
    {
        const string json = "[\"title\",\"salary\"]";
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync($"{Base}/columns/jobs", new { columnSettingsJson = json });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("data").GetProperty("columnSettingsJson").GetString().Should().Be(json);
        var rows = await _factory.WithDbAsync(db => db.UserColumnSettings.AsNoTracking().ToListAsync());
        rows.Should().ContainSingle();
        rows[0].UserId.Should().Be(CandidateId);
        rows[0].GridKey.Should().Be("jobs");
        rows[0].ColumnSettingsJson.Should().Be(json);
    }

    // SET-IT-014
    [Fact]
    public async Task UpdateColumnSetting_ThieuTruongBatBuoc_TraVe400()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync($"{Base}/columns/jobs", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _factory.WithDbAsync(db => db.UserColumnSettings.AnyAsync())).Should().BeFalse();
    }

    // SET-IT-015
    [Fact]
    public async Task UpdateColumnSetting_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PutAsJsonAsync($"{Base}/columns/jobs", new { columnSettingsJson = "[]" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── GET /system-configs ─────────────

    // SET-IT-016
    [Fact]
    public async Task GetSystemConfigs_Admin_TraVeNhomVaCheKhoaBiMat()
    {
        var client = await _factory.CreateClientForUserAsync(AdminId);

        var response = await client.GetAsync($"{Base}/system-configs");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var groups = (await ReadJsonAsync(response)).GetProperty("data").EnumerateArray().ToList();
        groups.Should().NotBeEmpty();
        var groupNames = groups.Select(g => g.GetProperty("groupName").GetString()!).ToList();
        groupNames.Should().Contain("SMTP");
        // Thứ tự nhóm cố định: System, SMTP, AI, Zalo ZNS, Thanh toán, rồi nhóm khác
        var order = new[] { "System", "SMTP", "AI", "Zalo ZNS", "Thanh toán" };
        var known = groupNames.Where(order.Contains).ToList();
        known.Should().Equal(order.Where(known.Contains));

        var password = groups.SelectMany(g => g.GetProperty("items").EnumerateArray())
            .Single(i => i.GetProperty("configKey").GetString() == "smtp.password");
        password.GetProperty("configValue").GetString().Should().BeEmpty();
        password.GetProperty("isSecret").GetBoolean().Should().BeTrue();
    }

    // SET-IT-017
    [Theory]
    [InlineData(CandidateId)]
    [InlineData(EmployerUserId)]
    public async Task GetSystemConfigs_KhongCoQuyen_TraVe403(int userId)
    {
        var client = await _factory.CreateClientForUserAsync(userId);

        var response = await client.GetAsync($"{Base}/system-configs");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // SET-IT-018
    [Fact]
    public async Task GetSystemConfigs_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{Base}/system-configs");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── PUT /system-configs ─────────────

    // SET-IT-019
    [Fact]
    public async Task UpdateSystemConfigs_Admin_CheMatKhauVaMaHoaTrongDb()
    {
        // settings là dữ liệu tham chiếu (không bị reset): lưu lại để khôi phục
        var originals = await _factory.WithDbAsync(db => db.SettingConfigs.AsNoTracking()
            .Where(s => s.SiteId == null && (s.ConfigKey == "smtp.host" || s.ConfigKey == "smtp.password"))
            .ToDictionaryAsync(s => s.ConfigKey, s => s.ConfigValue));
        try
        {
            var client = await _factory.CreateClientForUserAsync(AdminId);

            var response = await client.PutAsJsonAsync($"{Base}/system-configs", new
            {
                items = new[]
                {
                    new { configKey = "smtp.host", configValue = "smtp.test.local", clear = false },
                    new { configKey = "smtp.password", configValue = "abcd efgh ijkl mnop", clear = false },
                },
            });

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var data = (await ReadJsonAsync(response)).GetProperty("data");
            data.GetProperty("smtp.host").GetString().Should().Be("smtp.test.local");
            data.GetProperty("smtp.password").GetString().Should().Be("******");

            var saved = await _factory.WithDbAsync(db => db.SettingConfigs.AsNoTracking()
                .Where(s => s.SiteId == null && (s.ConfigKey == "smtp.host" || s.ConfigKey == "smtp.password"))
                .ToDictionaryAsync(s => s.ConfigKey, s => s.ConfigValue));
            saved["smtp.host"].Should().Be("smtp.test.local");
            saved["smtp.password"].Should().NotBe("abcdefghijklmnop").And.NotContain("abcd");
            using var encScope = _factory.Services.CreateScope();
            encScope.ServiceProvider.GetRequiredService<IEncryptionService>().Decrypt(saved["smtp.password"])
                .Should().Be("abcdefghijklmnop");
        }
        finally
        {
            await _factory.WithDbAsync(async db =>
            {
                foreach (var config in await db.SettingConfigs.Where(s => s.SiteId == null
                             && (s.ConfigKey == "smtp.host" || s.ConfigKey == "smtp.password")).ToListAsync())
                {
                    config.ConfigValue = originals[config.ConfigKey];
                }
                await db.SaveChangesAsync();
            });
            using var scope = _factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ISettingService>().ClearCache();
        }
    }

    // SET-IT-020
    [Fact]
    public async Task UpdateSystemConfigs_DanhSachRong_TraVeInvalidInput()
    {
        var client = await _factory.CreateClientForUserAsync(AdminId);

        var response = await client.PutAsJsonAsync($"{Base}/system-configs", new { items = new object[0] });

        response.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.BadRequest);
        var json = await ReadJsonAsync(response);
        json.GetProperty("success").GetBoolean().Should().BeFalse();
        json.GetProperty("error").GetProperty("code").GetString().Should().Be("INVALID_INPUT");
    }

    // SET-IT-021
    [Fact]
    public async Task UpdateSystemConfigs_KhongCoQuyen_TraVe403VaDbKhongDoi()
    {
        var before = await _factory.WithDbAsync(db => db.SettingConfigs.AsNoTracking()
            .SingleAsync(s => s.SiteId == null && s.ConfigKey == "smtp.host"));
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync($"{Base}/system-configs", new
        {
            items = new[] { new { configKey = "smtp.host", configValue = "evil.example.com", clear = false } },
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var after = await _factory.WithDbAsync(db => db.SettingConfigs.AsNoTracking()
            .SingleAsync(s => s.SiteId == null && s.ConfigKey == "smtp.host"));
        after.ConfigValue.Should().Be(before.ConfigValue);
    }
}
