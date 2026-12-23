using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Middleware;
using HR.Application.Common.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Infrastructure;

/// <summary>INTG-UT-058..065: ánh xạ exception → HTTP status + ApiResponse (camelCase), ngôn ngữ, Development/Production.</summary>
public class ExceptionHandlingMiddlewareTests
{
    private sealed class CountingLogger : ILogger<ExceptionHandlingMiddleware>
    {
        public int Errors { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) Errors++;
        }
    }

    private static async Task<(int status, string body, JsonElement root, CountingLogger logger)> Invoke(
        RequestDelegate next, string environment = "Production", string? acceptLanguage = null)
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns(environment);
        var logger = new CountingLogger();
        var middleware = new ExceptionHandlingMiddleware(next, logger, env);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        if (acceptLanguage != null) context.Request.Headers["Accept-Language"] = acceptLanguage;

        await middleware.Invoke(context);

        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        var root = body.Length > 0 && body.TrimStart().StartsWith('{') ? JsonDocument.Parse(body).RootElement.Clone() : default;
        return (context.Response.StatusCode, body, root, logger);
    }

    private static RequestDelegate Throw(Exception ex) => _ => throw ex;

    // INTG-UT-058
    [Fact]
    public async Task Invoke_ValidationException_Tra400ValidationFailedKemDanhSachLoi()
    {
        var ex = new ValidationException(new Dictionary<string, string[]>
        {
            ["Title"] = ["Tiêu đề không được để trống."],
            ["Salary"] = ["Lương không hợp lệ."]
        });

        var (status, body, root, _) = await Invoke(Throw(ex));

        status.Should().Be(400);
        root.GetProperty("success").GetBoolean().Should().BeFalse();
        var error = root.GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        error.GetProperty("details").EnumerateArray().Select(d => d.GetProperty("field").GetString())
            .Should().BeEquivalentTo("Title", "Salary");
        body.Should().NotContain("\"Success\"").And.NotContain("\"Error\"");   // camelCase
    }

    // INTG-UT-059
    public static IEnumerable<object[]> BusinessExceptions()
    {
        yield return [new NotFoundException("JOB_NOT_FOUND", "Không tìm thấy tin."), 404, "JOB_NOT_FOUND"];
        yield return [new ConflictException("X", "Xung đột."), 409, "X"];
        yield return [new BadRequestException("Y", "Sai yêu cầu."), 400, "Y"];
        yield return [new UnauthorizedException("Z", "Chưa xác thực."), 401, "Z"];
    }

    [Theory]
    [MemberData(nameof(BusinessExceptions))]
    public async Task Invoke_ExceptionNghiepVu_TraDungMaVaHttpStatus(Exception ex, int expectedStatus, string expectedCode)
    {
        var (status, _, root, _) = await Invoke(Throw(ex));

        status.Should().Be(expectedStatus);
        root.GetProperty("error").GetProperty("code").GetString().Should().Be(expectedCode);
        root.GetProperty("error").GetProperty("message").GetString().Should().Be(ex.Message);
    }

    // INTG-UT-060
    [Fact]
    public async Task Invoke_ForbiddenException_Tra403Forbidden()
    {
        var (status, _, root, _) = await Invoke(Throw(new ForbiddenException("NOT_OWNER", "Bạn không sở hữu tin này.")));

        status.Should().Be(403);
        root.GetProperty("error").GetProperty("code").GetString().Should().Be("FORBIDDEN");
        root.GetProperty("error").GetProperty("message").GetString().Should().Be("Bạn không sở hữu tin này.");
    }

    // INTG-UT-061
    [Fact]
    public async Task Invoke_UnauthorizedAccessException_Tra401Unauthorized()
    {
        var (status, _, root, _) = await Invoke(Throw(new UnauthorizedAccessException()));

        status.Should().Be(401);
        root.GetProperty("error").GetProperty("code").GetString().Should().Be("UNAUTHORIZED");
        root.GetProperty("error").GetProperty("message").GetString().Should().Be("Vui lòng đăng nhập để tiếp tục.");
    }

    // INTG-UT-062
    [Fact]
    public async Task Invoke_LoiKhongXacDinhMoiTruongProduction_Tra500KhongLoChiTiet()
    {
        var (status, body, root, _) = await Invoke(Throw(new InvalidOperationException("db password=Secret123")), "Production");

        status.Should().Be(500);
        root.GetProperty("error").GetProperty("code").GetString().Should().Be("SERVER_ERROR");
        body.Should().NotContain("Secret123").And.NotContain("StackTrace").And.NotContain("InvalidOperationException");
    }

    // INTG-UT-063
    [Fact]
    public async Task Invoke_LoiKhongXacDinhMoiTruongDevelopment_KemChiTietException()
    {
        Exception ex;
        try { throw new InvalidOperationException("Lỗi ngoài", new TimeoutException("Lỗi trong")); }
        catch (Exception e) { ex = e; }

        var (status, _, root, _) = await Invoke(Throw(ex), "Development");

        status.Should().Be(500);
        var details = root.GetProperty("error").GetProperty("details").EnumerateArray()
            .ToDictionary(d => d.GetProperty("field").GetString()!, d => d.GetProperty("message").GetString());
        details.Keys.Should().BeEquivalentTo("Exception", "StackTrace", "InnerException");
        details["Exception"].Should().Be("Lỗi ngoài");
        details["InnerException"].Should().Be("Lỗi trong");
        details["StackTrace"].Should().NotBeNullOrEmpty();
    }

    // INTG-UT-064
    [Theory]
    [InlineData("en-US,en;q=0.9", "You do not have permission to perform this action.")]
    [InlineData("", "Bạn không sở hữu tin này.")]
    [InlineData("fr-FR", "Bạn không sở hữu tin này.")]
    public async Task Invoke_AcceptLanguage_ChonNgonNguThongDiep(string acceptLanguage, string expectedMessage)
    {
        var (_, _, root, _) = await Invoke(Throw(new ForbiddenException("Bạn không sở hữu tin này.")), acceptLanguage: acceptLanguage);

        root.GetProperty("error").GetProperty("message").GetString().Should().Be(expectedMessage);
    }

    // INTG-UT-065
    [Fact]
    public async Task Invoke_KhongCoLoi_KhongThayDoiResponse()
    {
        var (status, body, _, logger) = await Invoke(async ctx =>
        {
            ctx.Response.StatusCode = 200;
            await ctx.Response.WriteAsync("ok-body");
        });

        status.Should().Be(200);
        body.Should().Be("ok-body");
        logger.Errors.Should().Be(0);
    }
}
