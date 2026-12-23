using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Commands.ResetPasswordWithToken;
using HR.Application.Auth.Dtos;
using HR.Application.Common.Behaviors;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Jobs;
using HR.Application.Jobs.Dtos;
using HR.Application.Profile;
using HR.Application.ViolationReports.Commands.ResolveViolationReport;
using HR.Application.ViolationReports.Dtos;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using System.Linq;
using Xunit;

namespace HR.UnitTests.Infrastructure;

public class PipelineBehaviorTests
{
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (state is IEnumerable<KeyValuePair<string, object?>> kvs)
            {
                foreach (var kv in kvs)
                {
                    if (kv.Value != null) Messages.Add(kv.Value.ToString() ?? string.Empty);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(SensitiveRequests))]
    public async Task LoggingBehavior_LenhChuaMatKhau_KhongGhiMatKhauVaoLog(object requestObj, string secretValue)
    {
        if (requestObj is LoginCommand login)
            await RunAsync(login, new LoginResultDto(), secretValue);
        else if (requestObj is ChangePasswordCommand changePwd)
            await RunAsync(changePwd, true, secretValue);
        else if (requestObj is ResetPasswordWithTokenCommand resetPwd)
            await RunAsync(resetPwd, true, secretValue);
    }

    public static IEnumerable<object[]> SensitiveRequests()
    {
        yield return [new LoginCommand("user@example.com", "P@ss-123"), "P@ss-123"];
        yield return [new ChangePasswordCommand("OldSecret!1", "NewSecret!2", "NewSecret!2"), "OldSecret!1"];
        yield return [new ResetPasswordWithTokenCommand("secret-reset-token-xyz", "NewPass!99", "NewPass!99"), "secret-reset-token-xyz"];
    }

    private static async Task RunAsync<TReq, TRes>(TReq req, TRes response, string secretValue) where TReq : IRequest<TRes>
    {
        var logger = new CapturingLogger<TReq>();
        var behavior = new LoggingBehavior<TReq, TRes>(logger);

        var res = await behavior.Handle(req, _ => Task.FromResult(response), CancellationToken.None);

        res.Should().Be(response);
        logger.Messages.Should().NotContain(m => m.Contains(secretValue, StringComparison.Ordinal));
    }

    // ===================== ValidationBehavior =====================

    public record SampleRequest(string? Name) : IRequest<string>;

    private sealed class NameValidator : AbstractValidator<SampleRequest>
    {
        public NameValidator(bool twoErrors)
        {
            RuleFor(x => x.Name).NotEmpty().WithMessage("Tên không được để trống.");
            if (twoErrors) RuleFor(x => x.Name).Must(n => n != null && n.Length > 3).WithMessage("Tên quá ngắn.");
        }
    }

    private sealed class OtherValidator : AbstractValidator<SampleRequest>
    {
        public OtherValidator() => RuleFor(x => x.Name).Must(_ => false).OverridePropertyName("Other").WithMessage("Lỗi khác.");
    }

    private static (RequestHandlerDelegate<string> next, Func<int> calls) CountingNext(string response = "OK")
    {
        var count = 0;
        RequestHandlerDelegate<string> next = _ => { count++; return Task.FromResult(response); };
        return (next, () => count);
    }

    // INTG-UT-049
    [Fact]
    public async Task ValidationBehavior_KhongCoValidator_GoiHandler()
    {
        var behavior = new ValidationBehavior<SampleRequest, string>(Array.Empty<IValidator<SampleRequest>>());
        var (next, calls) = CountingNext("kết quả");

        var res = await behavior.Handle(new SampleRequest(null), next, CancellationToken.None);

        res.Should().Be("kết quả");
        calls().Should().Be(1);
    }

    // INTG-UT-050
    [Fact]
    public async Task ValidationBehavior_DuLieuSai_NemValidationExceptionKhongGoiHandler()
    {
        var behavior = new ValidationBehavior<SampleRequest, string>([new NameValidator(twoErrors: true)]);
        var (next, calls) = CountingNext();

        var act = () => behavior.Handle(new SampleRequest(""), next, CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<HR.Application.Common.Exceptions.ValidationException>()).Which;
        ex.Errors.SelectMany(e => e.Value).Should().BeEquivalentTo("Tên không được để trống.", "Tên quá ngắn.");
        calls().Should().Be(0);
    }

    // INTG-UT-051
    [Fact]
    public async Task ValidationBehavior_NhieuValidator_GopTatCaLoi()
    {
        var behavior = new ValidationBehavior<SampleRequest, string>([new NameValidator(twoErrors: false), new OtherValidator()]);
        var (next, calls) = CountingNext();

        var act = () => behavior.Handle(new SampleRequest(null), next, CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<HR.Application.Common.Exceptions.ValidationException>()).Which;
        ex.Errors.Keys.Should().BeEquivalentTo("Name", "Other");
        ex.Errors.SelectMany(e => e.Value).Should().HaveCount(2);
        calls().Should().Be(0);
    }

    // ===================== LoggingBehavior =====================

    // INTG-UT-052
    [Fact]
    public async Task LoggingBehavior_TraNguyenKetQuaHandler()
    {
        var expected = new LoginResultDto();
        var behavior = new LoggingBehavior<LoginCommand, LoginResultDto>(new CapturingLogger<LoginCommand>());
        var count = 0;

        var res = await behavior.Handle(new LoginCommand("a@b.vn", "x"), _ => { count++; return Task.FromResult(expected); }, CancellationToken.None);

        res.Should().BeSameAs(expected);
        count.Should().Be(1);
    }

    // ===================== JobCacheInvalidationBehavior =====================

    private static async Task<ICacheService> RunCacheBehavior<TReq, TRes>(TReq request, TRes response) where TReq : IRequest<TRes>
    {
        var cache = Substitute.For<ICacheService>();
        var behavior = new JobCacheInvalidationBehavior<TReq, TRes>(cache);
        var res = await behavior.Handle(request, _ =>
        {
            cache.DidNotReceiveWithAnyArgs().RemoveByPrefixAsync(default!, default);   // xoá cache phải xảy ra SAU next
            return Task.FromResult(response);
        }, CancellationToken.None);
        res.Should().Be(response);
        return cache;
    }

    // INTG-UT-054
    [Fact]
    public async Task JobCacheInvalidation_CommandThuocJobs_XoaCacheTinCongKhai()
    {
        var cache = await RunCacheBehavior(new DeleteJobCommand(5), true);

        await cache.Received(1).RemoveByPrefixAsync(JobCacheInvalidationBehavior<DeleteJobCommand, bool>.PublicJobsCachePrefix, Arg.Any<CancellationToken>());
        JobCacheInvalidationBehavior<DeleteJobCommand, bool>.PublicJobsCachePrefix.Should().Be("jobs:public:");
    }

    // INTG-UT-055
    [Fact]
    public async Task JobCacheInvalidation_Query_KhongXoaCache()
    {
        var cache = await RunCacheBehavior<GetJobByIdQuery, JobDto?>(new GetJobByIdQuery(5), null);

        await cache.DidNotReceiveWithAnyArgs().RemoveByPrefixAsync(default!, default);
    }

    // INTG-UT-056
    [Fact]
    public async Task JobCacheInvalidation_CommandTrongDanhSachBoSung_XoaCache()
    {
        var cache = await RunCacheBehavior(new ResolveViolationReportCommand(1, new ResolveViolationReportRequest()), true);

        await cache.Received(1).RemoveByPrefixAsync("jobs:public:", Arg.Any<CancellationToken>());
    }

    // INTG-UT-057
    [Fact]
    public async Task JobCacheInvalidation_HandlerNemLoi_KhongXoaCache()
    {
        var cache = Substitute.For<ICacheService>();
        var behavior = new JobCacheInvalidationBehavior<DeleteJobCommand, bool>(cache);

        var act = () => behavior.Handle(new DeleteJobCommand(5), _ => throw new InvalidOperationException("lỗi handler"), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("lỗi handler");
        await cache.DidNotReceiveWithAnyArgs().RemoveByPrefixAsync(default!, default);
    }

    // INTG-UT-070, INTG-UT-071 — [BUG-INTG-08] Ràng buộc "where TRequest : IRequest<TResponse>" khiến mọi behavior bị bỏ qua với lệnh không trả về
    // giá trị (IRequest, TResponse = Unit): validator, ghi log, nhật ký hoạt động, xoá cache tin đều không chạy.
    [Theory]
    [InlineData(typeof(ValidationBehavior<,>))]
    [InlineData(typeof(LoggingBehavior<,>))]
    [InlineData(typeof(ActivityLogBehavior<,>))]
    [InlineData(typeof(JobCacheInvalidationBehavior<,>))]
    public void Behavior_LenhKhongTraVeGiaTri_VanApDungDuoc(Type openBehavior)
    {
        var act = () => openBehavior.MakeGenericType(typeof(HR.Application.Users.ResetPasswordCommand), typeof(Unit));
        act.Should().NotThrow();
    }

    [Fact]
    public async Task ValidationBehavior_LenhKhongTraVeGiaTri_MatKhauYeu_NemValidationException()
    {
        var behavior = new ValidationBehavior<HR.Application.Users.ResetPasswordCommand, Unit>(
            [new HR.Application.Users.ResetPasswordValidator()]);
        var called = false;
        var act = () => behavior.Handle(new HR.Application.Users.ResetPasswordCommand(5, "abc"),
            _ => { called = true; return Task.FromResult(Unit.Value); }, CancellationToken.None);
        await act.Should().ThrowAsync<HR.Application.Common.Exceptions.ValidationException>();
        called.Should().BeFalse();
    }
}
