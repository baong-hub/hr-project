using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Services;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace HR.UnitTests.Integrations;

/// <summary>INTG-UT-041..043: DatabaseHealthCheck (/health/ready) với Database.CanConnectAsync giả lập.</summary>
public class DatabaseHealthCheckTests
{
    private sealed class FakeDatabaseFacade(DbContext context, Func<bool> canConnect) : DatabaseFacade(context)
    {
        public override Task<bool> CanConnectAsync(CancellationToken cancellationToken = default) => Task.FromResult(canConnect());
    }

    private sealed class FakeDbContext : ApplicationDbContext
    {
        private readonly DatabaseFacade _database;

        public FakeDbContext(Func<bool> canConnect)
            : base(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options)
        {
            _database = new FakeDatabaseFacade(this, canConnect);
        }

        public override DatabaseFacade Database => _database;
    }

    private static Task<HealthCheckResult> Check(Func<bool> canConnect) =>
        new DatabaseHealthCheck(new FakeDbContext(canConnect)).CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

    [Fact]
    public async Task CheckHealth_KetNoiDuoc_TraHealthy()
    {
        (await Check(() => true)).Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task CheckHealth_KhongKetNoiDuoc_TraUnhealthy()
    {
        (await Check(() => false)).Status.Should().Be(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task CheckHealth_NemException_TraUnhealthyKhongNemLoi()
    {
        // MySqlException không có constructor public: dùng lỗi kết nối tương đương (DbException) để kiểm hành vi bắt lỗi
        var error = new InvalidOperationException("Unable to connect to any of the specified MySQL hosts.");

        var act = () => Check(() => throw error);

        var result = (await act.Should().NotThrowAsync()).Subject;
        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Exception.Should().BeSameAs(error);
    }
}
