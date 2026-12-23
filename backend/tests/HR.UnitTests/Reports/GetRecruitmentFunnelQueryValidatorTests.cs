using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using FluentValidation;
using HR.Application.Common.Behaviors;
using HR.Application.Common.Interfaces;
using HR.Application.Reports.Dtos;
using HR.Application.Reports.Queries.GetRecruitmentFunnel;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using AppValidationException = HR.Application.Common.Exceptions.ValidationException;

namespace HR.UnitTests.Reports;

public class GetRecruitmentFunnelQueryValidatorTests
{
    // RPT-UT-021 [BUG-RPT-04]
    [Fact]
    public async Task GetRecruitmentFunnel_NgaySaiDinhDang_NemValidationException()
    {
        await using var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.Employers.Add(new Employer { Id = 10, UserId = 1, CompanyId = 100 });
        await context.SaveChangesAsync();
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.UserId.Returns(1);
        var handler = new GetRecruitmentFunnelQueryHandler(context, currentUser);
        var behavior = new ValidationBehavior<GetRecruitmentFunnelQuery, RecruitmentFunnelDto>(
            new IValidator<GetRecruitmentFunnelQuery>[] { new GetRecruitmentFunnelQueryValidator() });
        var query = new GetRecruitmentFunnelQuery("abc", null);

        var act = () => behavior.Handle(query, _ => handler.Handle(query, CancellationToken.None), CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<AppValidationException>()).Which;
        ex.Errors.Should().ContainKey("From");
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-31", true)]
    [InlineData(null, null, true)]
    [InlineData(null, "abc", false)]
    public void Validate_TuNgayDenNgay(string? from, string? to, bool valid)
    {
        new GetRecruitmentFunnelQueryValidator().Validate(new GetRecruitmentFunnelQuery(from, to)).IsValid.Should().Be(valid);
    }
}
