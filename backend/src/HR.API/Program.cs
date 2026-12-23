using System;
using System.IO;
using System.Threading.RateLimiting;
using Serilog;
using HR.API.Middleware;
using HR.Application;
using HR.Infrastructure;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;

// Nạp file .env từ thư mục hiện tại hoặc thư mục cha (nếu tồn tại) vào Environment Variables
var searchDir = new DirectoryInfo(Directory.GetCurrentDirectory());
// Tìm tới 5 cấp: chạy từ backend/src/HR.API thì .env gốc dự án nằm ở cấp thứ 4 (trước đây chỉ 3 cấp => không bao giờ nạp được)
for (int i = 0; i < 5 && searchDir != null; i++)
{
    var envPath = Path.Combine(searchDir.FullName, ".env");
    if (File.Exists(envPath))
    {
        foreach (var line in File.ReadAllLines(envPath))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#') || !trimmed.Contains('='))
                continue;
            var parts = trimmed.Split('=', 2);
            var k = parts[0].Trim();
            var v = parts[1].Trim();
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(k)))
            {
                Environment.SetEnvironmentVariable(k, v);
            }
        }
        break;
    }
    searchDir = searchDir.Parent;
}

// .env dùng tên phẳng (SMTP_PASSWORD...), còn code đọc khoá cấu hình (Smtp:Password => biến Smtp__Password).
// docker-compose đã ánh xạ; khi chạy trực tiếp (dotnet run) ánh xạ tại đây để .env thực sự có hiệu lực.
foreach (var (flat, section) in new[]
{
    ("GEMINI_API_KEY", "Gemini__ApiKey"), ("GEMINI_MODEL", "Gemini__Model"), ("GEMINI_FALLBACK_MODEL", "Gemini__FallbackModel"),
    ("SMTP_HOST", "Smtp__Host"), ("SMTP_PORT", "Smtp__Port"), ("SMTP_ENABLE_SSL", "Smtp__EnableSsl"),
    ("SMTP_USERNAME", "Smtp__Username"), ("SMTP_PASSWORD", "Smtp__Password"),
    ("SMTP_FROM_EMAIL", "Smtp__FromEmail"), ("SMTP_FROM_NAME", "Smtp__FromName"),
})
{
    var value = Environment.GetEnvironmentVariable(flat);
    if (!string.IsNullOrWhiteSpace(value) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(section)))
    {
        Environment.SetEnvironmentVariable(section, value);
    }
}

var builder = WebApplication.CreateBuilder(args);

// Add Serilog
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .CreateLogger();

builder.Host.UseSerilog();

// Add services to the container.
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        // [BUG-AUTH-12] Lỗi model binding ([ApiController]) trả cùng định dạng ApiResponse VALIDATION_FAILED
        // như lỗi FluentValidation, thay vì ProblemDetails mặc định.
        options.InvalidModelStateResponseFactory = actionContext =>
        {
            var details = actionContext.ModelState
                .Where(kv => kv.Value is { Errors.Count: > 0 })
                .SelectMany(kv => kv.Value!.Errors.Select(e => new HR.Application.Common.Models.ApiErrorDetail
                {
                    Field = kv.Key,
                    Message = string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Giá trị không hợp lệ." : e.ErrorMessage
                }))
                .ToList();
            return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(
                HR.Application.Common.Models.ApiResponse<object>.Fail("VALIDATION_FAILED", "Dữ liệu không hợp lệ.", details));
        };
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo
    {
        Title = "HR Portal API",
        Version = "v1",
        Description = "API tuyển dụng HR Portal. Đăng nhập qua POST /api/v1/auth/login, bấm Authorize và dán accessToken để thử các endpoint có phân quyền (RBAC)."
    });

    // Nút "Authorize" trên Swagger UI: gửi header Authorization: Bearer <JWT>
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Access token lấy từ POST /api/v1/auth/login (chỉ dán token, không kèm chữ Bearer)."
    });
    options.AddSecurityRequirement(document => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

builder.Services.AddResponseCaching();
// Authorization (RBAC: policy "Permission:<mã>" + PermissionAuthorizationHandler) đăng ký trong AddInfrastructure

// Add Layers
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Add SignalR
builder.Services.AddSignalR();
builder.Services.AddScoped<HR.Application.Common.Interfaces.INotificationSender, HR.API.Services.NotificationSender>();
builder.Services.AddSingleton<HR.Application.Common.Interfaces.IRealtimeUserNotifier, HR.API.Services.RealtimeUserNotifier>();

// Cấu hình CORS siết chặt theo domain được phép thay vì Allow-All
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:5173", "http://localhost:3000", "http://127.0.0.1:5173", "http://10.10.30.15", "https://10.10.30.15" };

builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .WithExposedHeaders("X-Auth-Reason") // client đọc được lý do 401 (permissions-changed)
              .AllowCredentials();
    });
});

// Cấu hình Rate Limiting chống Brute-force & DDoS
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Giới hạn theo IP cho các endpoint xác thực (login, refresh, forgot/reset password, register)
    options.AddPolicy("AuthLimiter", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        }));
    options.AddSlidingWindowLimiter("GeneralLimiter", opt =>
    {
        opt.PermitLimit = 150;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.SegmentsPerWindow = 6;
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 10;
    });
});

// Cấu hình Health Checks
// /health: liveness (process còn chạy). /health/ready: readiness, kiểm tra thêm kết nối MySQL.
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("API is running"))
    .AddCheck<HR.API.Services.DatabaseHealthCheck>("database", tags: new[] { "ready" });

// Forwarded Headers cho Nginx Reverse Proxy / SSL Termination
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

// Configure the HTTP request pipeline.
app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseMiddleware<ExceptionHandlingMiddleware>();

var wwwrootPath = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
var uploadsPath = Path.Combine(wwwrootPath, "uploads");

if (!Directory.Exists(wwwrootPath)) Directory.CreateDirectory(wwwrootPath);
if (!Directory.Exists(uploadsPath)) Directory.CreateDirectory(uploadsPath);

builder.Environment.WebRootPath = wwwrootPath;
var physicalFileProvider = new PhysicalFileProvider(wwwrootPath);
builder.Environment.WebRootFileProvider = physicalFileProvider;

var contentTypeProvider = new FileExtensionContentTypeProvider();

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = physicalFileProvider,
    ContentTypeProvider = contentTypeProvider,
    ServeUnknownFileTypes = true,
    DefaultContentType = "application/octet-stream",
    // File do người dùng upload: cấm trình duyệt "đoán" MIME (chống render .pdf giả mạo thành HTML)
    OnPrepareResponse = ctx => ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff"
});

app.UseCors("CorsPolicy");
app.UseResponseCaching();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

// Health Check endpoints
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => !check.Tags.Contains("ready")
});
app.MapHealthChecks("/health/ready");

app.MapControllers();

// Map SignalR Hubs
app.MapHub<HR.API.Hubs.NotificationHub>("/hubs/notifications");
app.MapHub<HR.API.Hubs.UserPresenceHub>("/hubs/userpresence");
app.MapHub<HR.API.Hubs.ChatHub>("/hubs/chat");

try
{
    Log.Information("Starting HR Portal API...");
    
    // Seed database an toàn, không bao giờ tự ý xoá database khi migration gặp lỗi
    using (var scope = app.Services.CreateScope())
    {
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        try
        {
            Log.Information("Applying migrations and seeding database...");
            await context.Database.MigrateAsync();
            await DataSeeder.SeedAsync(context, builder.Configuration, builder.Environment);
            Log.Information("Database successfully migrated and seeded.");
        }
        catch (Exception ex)
        {
            // Không chạy tiếp với schema hỏng (trước đây API vẫn "healthy" nhưng mọi request đều lỗi 500).
            // Dừng hẳn để Docker (restart: always) khởi động lại và thử migrate lần nữa.
            Log.Error(ex, "An error occurred while migrating or seeding the database. Automatic database deletion disabled.");
            throw;
        }
    }

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }
