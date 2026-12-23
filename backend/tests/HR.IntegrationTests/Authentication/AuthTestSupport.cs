using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Dtos;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.IntegrationTests.Common;
using Microsoft.Extensions.DependencyInjection;

namespace HR.IntegrationTests.Authentication;

/// <summary>
/// Tiện ích dùng chung cho các lớp test module Xác thực (thư mục Authentication).
/// Mỗi client nhận một IP riêng (X-Forwarded-For, dải 203.0.113.x) để không ăn vào hạn mức AuthLimiter
/// (20 request/phút/IP) của test khác.
/// </summary>
internal static class AuthTestSupport
{
    public const string Password = "Password123";

    private static int _ipCounter;

    // Dải 192.0.2.x riêng: 203.0.113.42/43 bị ApiSecurityIntegrationTests cố ý dùng hết hạn mức AuthLimiter (kiểm 429),
    // dùng chung dải đó khiến ca xác thực email thỉnh thoảng nhận 429 thay vì kết quả mong đợi.
    public static string NextIp() => $"192.0.2.{Interlocked.Increment(ref _ipCounter) % 250 + 1}";

    /// <summary>Client ẩn danh với IP riêng.</summary>
    public static HttpClient AnonymousClient(HrApiFactory factory, string? ip = null)
    {
        var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", ip ?? NextIp());
        return client;
    }

    /// <summary>Client mang access token thật (Bearer) với IP riêng.</summary>
    public static HttpClient BearerClient(HrApiFactory factory, string accessToken, string? ip = null)
    {
        var client = AnonymousClient(factory, ip);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    /// <summary>Tạo user theo vai trò với mật khẩu BCrypt thật <see cref="Password"/>.</summary>
    public static Task<User> CreateUserWithPasswordAsync(HrApiFactory factory, int id, string email, string roleName,
        bool emailVerified = true) => factory.WithDbAsync(async db =>
    {
        var user = await TestDatabaseHelper.CreateUserAsync(db, id, email, roleName);
        using var scope = factory.Services.CreateScope();
        user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Password);
        user.IsEmailVerified = emailVerified;
        await db.SaveChangesAsync();
        return user;
    });

    public static async Task<LoginResultDto> LoginAsync(HttpClient client, string email, string password = Password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand(email, password));
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;
    }

    public static async Task<ApiError?> ErrorAsync(HttpResponseMessage response)
    {
        // Đọc qua chuỗi (buffer) để có thể gọi nhiều lần trên cùng response
        var body = await response.Content.ReadAsStringAsync();
        return System.Text.Json.JsonSerializer.Deserialize<ApiResponse<object>>(body,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))?.Error;
    }

    public static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) => (await ErrorAsync(response))?.Code;

    public static async Task<List<string>> ErrorFieldsAsync(HttpResponseMessage response) =>
        (await ErrorAsync(response))?.Details?.Select(d => d.Field).ToList() ?? [];
}
