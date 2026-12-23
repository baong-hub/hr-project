using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Behaviors;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using MediatR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace HR.UnitTests.LogActivities;

/// <summary>Logger ghi lại mức log để kiểm LogWarning/LogError.</summary>
public class LogLevelRecorder<T> : ILogger<T>
{
    public List<LogLevel> Levels { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Levels.Add(logLevel);
}

public class PlainRequest : IRequest<string> { }

public class AuditRequest<TResponse> : IRequest<TResponse>, IAuditableCommand
{
    public string ModuleName { get; set; } = "jobs";
    public int? EntityId { get; set; }
    public string AuditAction { get; set; } = "UPDATE";
    public bool SkipAudit { get; set; }
}

public class InitialLoadRequest : AuditRequest<string>
{
    public bool IsInitialLoad { get; set; }
}

public class SearchRequest : AuditRequest<ApiResponse<SearchResultDto>>
{
    public string? Keyword { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public bool IsInitialLoad { get; set; }
}

public class SearchResultDto
{
    public int Total { get; set; }
}

public class IdDto
{
    public int Id { get; set; }
}

/// <summary>
/// Kiểm thử ActivityLogBehavior: chỉ ghi log cho request IAuditableCommand, chụp giá trị trước/sau, lấy Id từ response,
/// bỏ qua lần tải đầu / tìm kiếm không có bộ lọc / response thất bại, và không làm hỏng request khi ghi log lỗi.
/// </summary>
public class ActivityLogBehaviorTests
{
    private const int CurrentUserId = 42;

    private readonly IActivityLogService _logService = Substitute.For<IActivityLogService>();
    private readonly IApplicationDbContext _context = Substitute.For<IApplicationDbContext>();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public ActivityLogBehaviorTests()
    {
        _currentUser.UserId.Returns(CurrentUserId);
    }

    private (ActivityLogBehavior<TReq, TRes> Behavior, LogLevelRecorder<ActivityLogBehavior<TReq, TRes>> Logger) Create<TReq, TRes>()
        where TReq : IRequest<TRes>
    {
        var logger = new LogLevelRecorder<ActivityLogBehavior<TReq, TRes>>();
        return (new ActivityLogBehavior<TReq, TRes>(_logService, _context, _currentUser, logger), logger);
    }

    private static RequestHandlerDelegate<T> Next<T>(T response, Action? onCall = null) => _ =>
    {
        onCall?.Invoke();
        return Task.FromResult(response);
    };

    private void ShouldNotLog()
    {
        _logService.DidNotReceiveWithAnyArgs().LogAsync(default!, default, default!, default, default, default, default);
    }

    // LOG-UT-034
    [Fact]
    public async Task Handle_RequestKhongAuditable_ChiGoiNext()
    {
        var (behavior, _) = Create<PlainRequest, string>();
        var calls = 0;

        var result = await behavior.Handle(new PlainRequest(), Next("ok", () => calls++), CancellationToken.None);

        result.Should().Be("ok");
        calls.Should().Be(1);
        _logService.ReceivedCalls().Should().BeEmpty();
    }

    // LOG-UT-035
    [Fact]
    public async Task Handle_SkipAudit_KhongGhiLog()
    {
        var (behavior, _) = Create<AuditRequest<int>, int>();

        await behavior.Handle(new AuditRequest<int> { AuditAction = "UPDATE", EntityId = 5, SkipAudit = true }, Next(5), CancellationToken.None);

        _logService.ReceivedCalls().Should().BeEmpty();
    }

    // LOG-UT-036
    [Fact]
    public async Task Handle_LanTaiDau_KhongGhiLog()
    {
        var (behavior, _) = Create<InitialLoadRequest, string>();

        var result = await behavior.Handle(new InitialLoadRequest { AuditAction = "VIEW", EntityId = 5, IsInitialLoad = true }, Next("ok"), CancellationToken.None);

        result.Should().Be("ok");
        _logService.ReceivedCalls().Should().BeEmpty();
    }

    // LOG-UT-037
    [Fact]
    public async Task Handle_SearchKhongCoBoLoc_KhongGhiLog()
    {
        var (behavior, _) = Create<SearchRequest, ApiResponse<SearchResultDto>>();
        var request = new SearchRequest { AuditAction = "SEARCH", Page = 2, PageSize = 50 };

        await behavior.Handle(request, Next(ApiResponse<SearchResultDto>.Ok(new SearchResultDto { Total = 3 })), CancellationToken.None);

        _logService.ReceivedCalls().Should().BeEmpty();
    }

    // LOG-UT-038
    [Fact]
    public async Task Handle_SearchCoBoLoc_GhiDieuKienVaTongBanGhi()
    {
        var (behavior, _) = Create<SearchRequest, ApiResponse<SearchResultDto>>();
        var request = new SearchRequest { ModuleName = "jobs", AuditAction = "SEARCH", Keyword = "java", Page = 2, PageSize = 50 };
        string? captured = null;
        _logService.LogAsync("jobs", null, "SEARCH", CurrentUserId, Arg.Is<string?>(x => x == null), Arg.Do<string?>(v => captured = v), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        await behavior.Handle(request, Next(ApiResponse<SearchResultDto>.Ok(new SearchResultDto { Total = 7 })), CancellationToken.None);

        await _logService.Received(1).LogAsync("jobs", null, "SEARCH", CurrentUserId, Arg.Is<string?>(x => x == null), Arg.Any<string?>(), Arg.Any<CancellationToken>());
        using var doc = JsonDocument.Parse(captured!);
        var conditions = doc.RootElement.GetProperty("SearchConditions");
        conditions.GetProperty("Keyword").GetString().Should().Be("java");
        conditions.TryGetProperty("Page", out _).Should().BeFalse();
        conditions.TryGetProperty("PageSize", out _).Should().BeFalse();
        conditions.TryGetProperty("IsInitialLoad", out _).Should().BeFalse();
        doc.RootElement.GetProperty("TotalRecords").GetInt32().Should().Be(7);
        await _logService.DidNotReceiveWithAnyArgs().GetEntitySnapshotAsync(default!, default, default);
    }

    // LOG-UT-039
    [Fact]
    public async Task Handle_Update_ChupTruocVaSau()
    {
        var (behavior, _) = Create<AuditRequest<int>, int>();
        var handlerRan = false;
        _logService.GetEntitySnapshotAsync("jobs", 5, Arg.Any<CancellationToken>())
            .Returns(_ => handlerRan ? "{\"v\":\"after\"}" : "{\"v\":\"before\"}");

        await behavior.Handle(new AuditRequest<int> { AuditAction = "UPDATE", EntityId = 5 }, Next(5, () => handlerRan = true), CancellationToken.None);

        await _logService.Received(2).GetEntitySnapshotAsync("jobs", 5, Arg.Any<CancellationToken>());
        await _logService.Received(1).LogAsync("jobs", 5, "UPDATE", CurrentUserId, "{\"v\":\"before\"}", "{\"v\":\"after\"}", Arg.Any<CancellationToken>());
    }

    // LOG-UT-040
    [Fact]
    public async Task Handle_Delete_ChiChupTruoc()
    {
        var (behavior, _) = Create<AuditRequest<bool>, bool>();
        _logService.GetEntitySnapshotAsync("jobs", 5, Arg.Any<CancellationToken>()).Returns("{\"v\":\"before\"}");

        await behavior.Handle(new AuditRequest<bool> { AuditAction = "DELETE", EntityId = 5 }, Next(true), CancellationToken.None);

        await _logService.Received(1).GetEntitySnapshotAsync("jobs", 5, Arg.Any<CancellationToken>());
        await _logService.Received(1).LogAsync("jobs", 5, "DELETE", CurrentUserId, "{\"v\":\"before\"}", null, Arg.Any<CancellationToken>());
    }

    private async Task AssertCreateLogsId12<TRes>(TRes response)
    {
        var (behavior, _) = Create<AuditRequest<TRes>, TRes>();
        _logService.GetEntitySnapshotAsync("jobs", 12, Arg.Any<CancellationToken>()).Returns("{\"id\":12}");

        var result = await behavior.Handle(new AuditRequest<TRes> { AuditAction = "CREATE", EntityId = null }, Next(response), CancellationToken.None);

        result.Should().BeSameAs(response);
        await _logService.Received(1).LogAsync("jobs", 12, "CREATE", CurrentUserId, null, "{\"id\":12}", Arg.Any<CancellationToken>());
    }

    // LOG-UT-041
    [Theory]
    [InlineData("int")]
    [InlineData("ApiResponse<int>")]
    [InlineData("ApiResponse<Dto>")]
    [InlineData("Dto")]
    public async Task Handle_CreateKhongCoEntityId_LayIdTuResponse(string kind)
    {
        switch (kind)
        {
            case "int":
                {
                    var (behavior, _) = Create<AuditRequest<int>, int>();
                    _logService.GetEntitySnapshotAsync("jobs", 12, Arg.Any<CancellationToken>()).Returns("{\"id\":12}");
                    (await behavior.Handle(new AuditRequest<int> { AuditAction = "CREATE" }, Next(12), CancellationToken.None)).Should().Be(12);
                    await _logService.Received(1).LogAsync("jobs", 12, "CREATE", CurrentUserId, null, "{\"id\":12}", Arg.Any<CancellationToken>());
                    break;
                }
            case "ApiResponse<int>":
                await AssertCreateLogsId12(ApiResponse<int>.Ok(12));
                break;
            case "ApiResponse<Dto>":
                await AssertCreateLogsId12(ApiResponse<IdDto>.Ok(new IdDto { Id = 12 }));
                break;
            default:
                await AssertCreateLogsId12(new IdDto { Id = 12 });
                break;
        }
    }

    // LOG-UT-042
    [Fact]
    public async Task Handle_CreateKhongXacDinhDuocId_BoQuaVaCanhBao()
    {
        var (behavior, logger) = Create<AuditRequest<ApiResponse<string>>, ApiResponse<string>>();

        await behavior.Handle(new AuditRequest<ApiResponse<string>> { AuditAction = "CREATE" }, Next(ApiResponse<string>.Ok("xong")), CancellationToken.None);

        ShouldNotLog();
        logger.Levels.Should().Contain(LogLevel.Warning);
    }

    // LOG-UT-043
    [Fact]
    public async Task Handle_ResponseThatBai_KhongGhiLog()
    {
        var (behavior, _) = Create<AuditRequest<ApiResponse<int>>, ApiResponse<int>>();
        var failed = ApiResponse<int>.Fail("CONFLICT", "Trùng lịch");

        var result = await behavior.Handle(new AuditRequest<ApiResponse<int>> { AuditAction = "UPDATE", EntityId = 5 }, Next(failed), CancellationToken.None);

        result.Should().BeSameAs(failed);
        ShouldNotLog();
    }

    // LOG-UT-044
    [Fact]
    public async Task Handle_ChuaDangNhap_UserIdNull()
    {
        _currentUser.UserId.Returns(0);
        var (behavior, _) = Create<AuditRequest<bool>, bool>();

        await behavior.Handle(new AuditRequest<bool> { AuditAction = "DELETE", EntityId = 5 }, Next(true), CancellationToken.None);

        await _logService.Received(1).LogAsync("jobs", 5, "DELETE", Arg.Is<int?>(x => x == null), Arg.Any<string?>(), Arg.Is<string?>(x => x == null), Arg.Any<CancellationToken>());
    }

    // LOG-UT-045
    [Fact]
    public async Task Handle_GhiLogLoi_VanTraResponse()
    {
        var (behavior, logger) = Create<AuditRequest<bool>, bool>();
        _logService.LogAsync(default!, default, default!, default, default, default, default)
            .ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("db down")));

        var act = () => behavior.Handle(new AuditRequest<bool> { AuditAction = "DELETE", EntityId = 5 }, Next(true), CancellationToken.None);

        (await act.Should().NotThrowAsync()).Subject.Should().BeTrue();
        logger.Levels.Should().Contain(LogLevel.Error);
    }
}
