using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using HR.Infrastructure.Persistence;
using HR.Application.Common.Interfaces;

namespace HR.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Header trên 401 cho client biết lý do (vd. "permissions-changed": chỉ cần refresh token, không cần đăng nhập lại).</summary>
    public const string AuthReasonHeader = "X-Auth-Reason";
    public const string AuthReasonPermissionsChanged = "permissions-changed";
    private const string AuthReasonItemKey = "__auth_reason";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Chuẩn hoá connection string MỘT lần lúc khởi động (trước đây parse lại + Console.WriteLine
        // ở mỗi lần tạo DbContext, tức mỗi request).
        var finalConnectionString = BuildMySqlConnectionString(configuration.GetConnectionString("DefaultConnection"));

        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseMySql(finalConnectionString, new MySqlServerVersion(new Version(8, 0, 31)),
                mysqlOptions => mysqlOptions.EnableRetryOnFailure()));

        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ApplicationDbContext>());
        
        services.AddSingleton<IDateTimeProvider, HR.Infrastructure.Services.DateTimeProvider>();
        
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, HR.Infrastructure.Services.CurrentUserService>();
        services.AddScoped<IOrganizationService, HR.Infrastructure.Services.OrganizationService>();
        services.AddScoped<IActivityLogService, HR.Infrastructure.Services.ActivityLogService>();
        services.AddScoped<ISettingService, HR.Infrastructure.Services.SettingService>();
        // Lưu/xoá file trong wwwroot (dùng khi ẩn danh hoá tài khoản để xoá CV, ảnh đại diện) [BUG-USER-02]
        services.AddScoped<IStorageService, HR.Infrastructure.Services.LocalStorageService>();
        services.AddScoped<IIntegrationSettings, HR.Infrastructure.Services.IntegrationSettings>();
        services.AddScoped<IEmailService, HR.Infrastructure.Services.EmailService>();
        // [BUG-AUTH-04] Hàng đợi email nền cho quên mật khẩu / gửi lại xác thực
        services.AddSingleton<HR.Infrastructure.Services.BackgroundEmailQueue>();
        services.AddSingleton<IBackgroundEmailQueue>(sp => sp.GetRequiredService<HR.Infrastructure.Services.BackgroundEmailQueue>());
        services.AddHostedService<HR.Infrastructure.Services.QueuedEmailSenderService>();
        services.AddScoped<IInterviewReminderService, HR.Infrastructure.Services.InterviewReminderService>();
        services.AddScoped<IJobExpiryService, HR.Infrastructure.Services.JobExpiryService>();
        services.AddScoped<IJobOfferExpiryService, HR.Infrastructure.Services.JobOfferExpiryService>();
        services.AddScoped<IZaloZnsService, HR.Infrastructure.Services.ZaloZnsService>();
        services.AddScoped<IFraudScannerService, HR.Infrastructure.Services.FraudScannerService>();
        services.AddScoped<IAiService, HR.Infrastructure.Services.GeminiAiService>();
        services.AddHttpClient();
        services.AddMemoryCache();
        services.AddDistributedMemoryCache();
        services.AddSingleton<ICacheService, HR.Infrastructure.Services.RedisCacheService>();

        // Identity & JWT
        services.AddTransient<IJwtService, HR.Infrastructure.Services.JwtService>();
        services.AddTransient<IPasswordHasher, HR.Infrastructure.Services.PasswordHasher>();
        services.AddScoped<IGoogleTokenValidator, HR.Infrastructure.Services.GoogleTokenValidator>();

        var jwtSection = configuration.GetSection("Jwt");
        var key = HR.Infrastructure.Security.JwtKeyProvider.GetSigningKey(configuration);

        services.AddAuthentication(x =>
        {
            x.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            x.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(x =>
        {
            x.RequireHttpsMetadata = false;
            x.SaveToken = true;
            x.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidIssuer = jwtSection["Issuer"] ?? "HR.API",
                ValidAudience = jwtSection["Audience"] ?? "HR.Frontend",
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };
            x.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var accessToken = context.Request.Query["access_token"];
                    var path = context.HttpContext.Request.Path;
                    if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                    {
                        context.Token = accessToken;
                    }
                    return Task.CompletedTask;
                },
                OnTokenValidated = async context =>
                {
                    var sidClaim = context.Principal?.FindFirst("sid")?.Value
                                ?? context.Principal?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Jti)?.Value;
                    if (!string.IsNullOrEmpty(sidClaim))
                    {
                        var sessionValidationService = context.HttpContext.RequestServices.GetRequiredService<ISessionValidationService>();
                        var state = await sessionValidationService.GetSessionStateAsync(sidClaim, context.HttpContext.RequestAborted);
                        if (state?.IsRevoked == true)
                        {
                            context.Fail("Session has been revoked.");
                            return;
                        }

                        // Quyền / vai trò đã đổi sau khi cấp token: token cũ mang claim quyền cũ -> từ chối,
                        // client refresh (refresh token vẫn hợp lệ) để nhận quyền mới, không phải đăng nhập lại.
                        var tokenVersion = int.TryParse(context.Principal?.FindFirst("pv")?.Value, out var pv) ? pv : 0;
                        if (state != null && tokenVersion < state.PermissionsVersion)
                        {
                            context.HttpContext.Items[AuthReasonItemKey] = AuthReasonPermissionsChanged;
                            context.Fail("Permissions have changed.");
                        }
                    }
                },
                OnChallenge = context =>
                {
                    if (context.HttpContext.Items.TryGetValue(AuthReasonItemKey, out var reason) && reason is string r)
                    {
                        context.Response.Headers[AuthReasonHeader] = r;
                    }
                    return Task.CompletedTask;
                }
            };
        });

        // Infrastructure APIs
        services.AddTransient<IWebHostEnvironmentAccessor, HR.Infrastructure.Services.WebHostEnvironmentAccessor>();
        services.AddSingleton<IEncryptionService, HR.Infrastructure.Security.EncryptionService>();
        services.AddSingleton<IUrlSigner, HR.Infrastructure.Security.UrlSigner>();
        services.AddSingleton<IUserPresenceService, HR.Infrastructure.Services.UserPresenceService>();
        services.AddSingleton<ISessionValidationService, HR.Infrastructure.Services.SessionValidationService>();

        // RBAC: Policy-based Authorization theo Permission ([RequirePermission] -> policy "Permission:<mã>")
        services.AddAuthorization();
        services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider,
            HR.Infrastructure.Security.Authorization.PermissionPolicyProvider>();
        // Scoped: handler dùng ICurrentUserService (scoped theo request)
        services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler,
            HR.Infrastructure.Security.Authorization.PermissionAuthorizationHandler>();

        // Background worker service replacing Hangfire
        services.AddHostedService<HR.Infrastructure.Services.HRBackgroundWorkerService>();

        return services;
    }

    /// <summary>Mặc định DB "hr_portal" nếu connection string không có Database, và ép CharacterSet utf8mb4.</summary>
    private static string BuildMySqlConnectionString(string? connectionString)
    {
        connectionString ??= "";
        try
        {
            var builder = new MySqlConnector.MySqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrEmpty(builder.Database)) builder.Database = "hr_portal";
            builder.CharacterSet = "utf8mb4";
            return builder.ConnectionString;
        }
        catch (ArgumentException)
        {
            return connectionString;
        }
    }
}
