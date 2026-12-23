using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Behaviors;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.JobOffers.Commands.RespondJobOffer;
using HR.Application.JobOffers.Dtos;
using HR.Application.Jobs;
using HR.Application.Jobs.Commands.ChangeJobStatus;
using HR.Application.Jobs.Commands.PromoteJob;
using HR.Application.Jobs.Dtos;
using HR.Application.Jobs.Queries.GetJobs;
using HR.Application.SavedJobs.Commands.ToggleSaveJob;
using HR.Application.SavedJobs.Dtos;
using HR.Application.ViolationReports.Commands.ResolveViolationReport;
using HR.Application.ViolationReports.Dtos;
using MediatR;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Jobs;

/// <summary>
/// Kiểm thử <see cref="JobCacheInvalidationBehavior{TRequest,TResponse}"/>: xoá cache bảng tin công khai sau command đổi tin.
/// </summary>
public class JobCacheInvalidationBehaviorTests
{
    private const string Prefix = "jobs:public:";
    private readonly ICacheService _cache = Substitute.For<ICacheService>();

    private async Task<TRes> Run<TReq, TRes>(TReq request, TRes response) where TReq : IRequest<TRes>
    {
        var behavior = new JobCacheInvalidationBehavior<TReq, TRes>(_cache);
        RequestHandlerDelegate<TRes> next = _ => Task.FromResult(response);
        return await behavior.Handle(request, next, CancellationToken.None);
    }

    // JOB-UT-147
    [Theory]
    [InlineData(nameof(ChangeJobStatusCommand))]
    [InlineData(nameof(DeleteJobCommand))]
    [InlineData(nameof(PromoteJobCommand))]
    public async Task Behavior_CommandTrongNamespaceJobs_XoaCacheBangTinCongKhai(string commandName)
    {
        switch (commandName)
        {
            case nameof(ChangeJobStatusCommand):
                (await Run(new ChangeJobStatusCommand(1, "CLOSED"), true)).Should().BeTrue();
                break;
            case nameof(DeleteJobCommand):
                (await Run(new DeleteJobCommand(1), true)).Should().BeTrue();
                break;
            case nameof(PromoteJobCommand):
                var dto = new PromoteJobResultDto(1, "URGENT_7_DAYS", false, null, true, DateTime.Now, "ok");
                (await Run(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), dto)).Should().BeSameAs(dto);
                break;
        }

        await _cache.Received(1).RemoveByPrefixAsync(Prefix, Arg.Any<CancellationToken>());
    }

    // JOB-UT-148
    [Theory]
    [InlineData(nameof(RespondJobOfferCommand))]
    [InlineData(nameof(ResolveViolationReportCommand))]
    public async Task Behavior_RespondJobOfferVaResolveViolation_XoaCache(string commandName)
    {
        if (commandName == nameof(RespondJobOfferCommand))
            await Run(new RespondJobOfferCommand(1, new RespondJobOfferRequest()), (JobOfferDto)null!);
        else
            (await Run(new ResolveViolationReportCommand(1, new ResolveViolationReportRequest()), true)).Should().BeTrue();

        await _cache.Received(1).RemoveByPrefixAsync(Prefix, Arg.Any<CancellationToken>());
    }

    // JOB-UT-149
    [Theory]
    [InlineData(nameof(GetJobsQuery))]
    [InlineData(nameof(ToggleSaveJobCommand))]
    public async Task Behavior_QueryHoacCommandNgoaiDanhSach_KhongXoaCache(string requestName)
    {
        if (requestName == nameof(GetJobsQuery))
            await Run(new GetJobsQuery(), new PagedResult<JobDto>());
        else
            await Run(new ToggleSaveJobCommand(1), (SaveToggleResultDto)null!);

        await _cache.DidNotReceiveWithAnyArgs().RemoveByPrefixAsync(default!, default);
    }

    // JOB-UT-150
    [Fact]
    public async Task Behavior_HandlerNemLoi_KhongXoaCacheVaNemLaiLoi()
    {
        var behavior = new JobCacheInvalidationBehavior<DeleteJobCommand, bool>(_cache);
        RequestHandlerDelegate<bool> next = _ => throw new ForbiddenException("JOB_FORBIDDEN_MODIFICATION", "Không có quyền");

        var act = () => behavior.Handle(new DeleteJobCommand(1), next, CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_FORBIDDEN_MODIFICATION");
        await _cache.DidNotReceiveWithAnyArgs().RemoveByPrefixAsync(default!, default);
    }
}
