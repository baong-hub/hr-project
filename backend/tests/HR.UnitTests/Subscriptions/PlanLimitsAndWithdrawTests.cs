using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications.Commands.WithdrawApplication;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Application.Companies.Team;
using HR.Application.Cvs.Commands.UnlockCandidateContact;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Rules;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Subscriptions;

public class PlanLimitsAndWithdrawTests : IDisposable
{
    private const int CompanyId = 1;
    private const int EmployerUserId = 100;
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public PlanLimitsAndWithdrawTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        _context.Companies.Add(new Company { Id = CompanyId, Code = "C1", Name = "Tech Corp", IsVerified = true });
        _context.Users.Add(new User { Id = EmployerUserId, Email = "owner@techcorp.vn", FullName = "Owner", IsActive = true });
        _context.Employers.Add(new Employer { Id = 10, UserId = EmployerUserId, CompanyId = CompanyId, RoleInCompany = RoleInCompany.OWNER });
        _context.SaveChanges();

        _currentUser.UserId.Returns(EmployerUserId);
    }

    public void Dispose() => _context.Dispose();

    private Job AddJob(int id, JobStatus status)
    {
        var job = new Job { Id = id, CompanyId = CompanyId, EmployerId = 10, Title = $"Job {id}", Status = status, ExpiredAt = DateTime.Today.AddDays(30) };
        _context.Jobs.Add(job);
        return job;
    }

    private Candidate AddCandidate(int id, CandidateVisibilityStatus visibility = CandidateVisibilityStatus.PUBLIC)
    {
        var user = new User { Id = id, Email = $"cand{id}@mail.vn", FullName = $"Cand {id}", PhoneNumber = "0900000000", IsActive = true };
        var candidate = new Candidate { Id = id, FullName = $"Cand {id}", VisibilityStatus = visibility, User = user };
        _context.Candidates.Add(candidate);
        return candidate;
    }

    [Fact]
    public async Task EnsureCanOpenJob_WhenFreePlanHasThreeOpenJobs_ShouldThrow()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.PENDING_REVIEW);
        AddJob(3, JobStatus.PAUSED);
        AddJob(4, JobStatus.CLOSED); // tin đã đóng không chiếm hạn mức
        await _context.SaveChangesAsync();

        var act = () => _context.EnsureCanOpenJobAsync(CompanyId, CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PLAN_JOB_LIMIT_REACHED");
    }

    [Fact]
    public async Task EnsureCanOpenJob_WhenPaidPlanActive_ShouldUsePaidLimit()
    {
        for (var i = 1; i <= 5; i++) AddJob(i, JobStatus.PUBLISHED);
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.PRO, StartDate = DateTime.Today, EndDate = DateTime.Today.AddMonths(1)
        });
        await _context.SaveChangesAsync();

        await _context.EnsureCanOpenJobAsync(CompanyId, CancellationToken.None); // PRO cho 15 tin: không ném lỗi
    }

    [Fact]
    public async Task EffectivePlan_WhenSubscriptionExpired_ShouldFallBackToFree()
    {
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.ENTERPRISE, StartDate = DateTime.Today.AddMonths(-2), EndDate = DateTime.Today.AddDays(-1)
        });
        await _context.SaveChangesAsync();

        var plan = await _context.GetEffectivePlanAsync(CompanyId, CancellationToken.None);

        plan.Should().Be(SubscriptionPlanCatalog.Free);
    }

    [Fact]
    public async Task UnlockContact_ShouldChargeOnce_AndBeFreeWhenRepeated()
    {
        AddCandidate(201);
        await _context.SaveChangesAsync();
        var handler = new UnlockCandidateContactCommandHandler(_context, _currentUser, Substitute.For<IStorageService>());

        var first = await handler.Handle(new UnlockCandidateContactCommand(201), CancellationToken.None);
        var second = await handler.Handle(new UnlockCandidateContactCommand(201), CancellationToken.None);

        first.ChargedThisTime.Should().BeTrue();
        first.Email.Should().Be("cand201@mail.vn");
        second.ChargedThisTime.Should().BeFalse();
        (await _context.CandidateContactUnlocks.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task UnlockContact_WhenMonthlyQuotaUsed_ShouldThrow()
    {
        var free = SubscriptionPlanCatalog.Free.MaxCvViews;
        for (var i = 0; i < free; i++)
        {
            AddCandidate(300 + i);
            _context.CandidateContactUnlocks.Add(new CandidateContactUnlock { CompanyId = CompanyId, CandidateId = 300 + i, UnlockedAt = DateTime.Now });
        }
        AddCandidate(400);
        await _context.SaveChangesAsync();

        var act = () => new UnlockCandidateContactCommandHandler(_context, _currentUser, Substitute.For<IStorageService>())
            .Handle(new UnlockCandidateContactCommand(400), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PLAN_CV_VIEW_LIMIT_REACHED");
    }

    [Fact]
    public async Task UnlockContact_WhenCandidatePrivate_ShouldNotBeFound()
    {
        AddCandidate(500, CandidateVisibilityStatus.PRIVATE);
        await _context.SaveChangesAsync();

        var act = () => new UnlockCandidateContactCommandHandler(_context, _currentUser, Substitute.For<IStorageService>())
            .Handle(new UnlockCandidateContactCommand(500), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task AddRecruiter_WhenFreePlanAlreadyHasOneMember_ShouldThrow()
    {
        var handler = new AddRecruiterCommandHandler(_context, _currentUser, Substitute.For<IPasswordHasher>(),
            Substitute.For<IEmailService>(), Substitute.For<IConfiguration>());

        var act = () => handler.Handle(new AddRecruiterCommand("New Member", "new@techcorp.vn", null), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PLAN_RECRUITER_LIMIT_REACHED");
    }

    [Fact]
    public async Task Withdraw_ShouldCancelOpenInterviewsAndOffers()
    {
        var candidate = AddCandidate(600);
        var job = AddJob(60, JobStatus.PUBLISHED);
        _context.Applications.Add(new ApplicationEntity { Id = 61, CandidateId = 600, Candidate = candidate, JobId = 60, Job = job, Status = ApplicationStatus.OFFER });
        _context.Interviews.Add(new Interview { Id = 62, ApplicationId = 61, InterviewerId = 10, RoundName = "R1", Status = InterviewStatus.INTERVIEW_SCHEDULED });
        _context.JobOffers.Add(new JobOffer { Id = 63, ApplicationId = 61, JobId = 60, CandidateId = 600, CreatedByEmployerId = 10, PositionTitle = "Dev", Status = JobOfferStatus.PENDING });
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(600);

        var result = await new WithdrawApplicationCommandHandler(_context, _currentUser, Substitute.For<INotificationSender>())
            .Handle(new WithdrawApplicationCommand(61, "Đã nhận việc khác"), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.Applications.FindAsync(61))!.Status.Should().Be(ApplicationStatus.WITHDRAWN);
        (await _context.Interviews.FindAsync(62))!.Status.Should().Be(InterviewStatus.CANCELLED);
        (await _context.JobOffers.FindAsync(63))!.Status.Should().Be(JobOfferStatus.DECLINED);
    }

    [Fact]
    public async Task Withdraw_WhenAlreadyHired_ShouldThrow()
    {
        var candidate = AddCandidate(700);
        var job = AddJob(70, JobStatus.PUBLISHED);
        _context.Applications.Add(new ApplicationEntity { Id = 71, CandidateId = 700, Candidate = candidate, JobId = 70, Job = job, Status = ApplicationStatus.HIRED });
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(700);

        var act = () => new WithdrawApplicationCommandHandler(_context, _currentUser, Substitute.For<INotificationSender>())
            .Handle(new WithdrawApplicationCommand(71, null), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>();
    }

    [Fact]
    public async Task Withdraw_ByAnotherCandidate_ShouldNotBeFound()
    {
        var candidate = AddCandidate(800);
        var job = AddJob(80, JobStatus.PUBLISHED);
        _context.Applications.Add(new ApplicationEntity { Id = 81, CandidateId = 800, Candidate = candidate, JobId = 80, Job = job, Status = ApplicationStatus.APPLIED });
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(999);

        var act = () => new WithdrawApplicationCommandHandler(_context, _currentUser, Substitute.For<INotificationSender>())
            .Handle(new WithdrawApplicationCommand(81, null), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    private void AddSubscription(SubscriptionPlan plan, DateTime endDate) =>
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = plan, StartDate = DateTime.Today.AddMonths(-1), EndDate = endDate
        });

    // SUB-UT-072
    [Fact]
    public async Task GetEffectivePlan_NhieuGoiConHan_LayGoiHetHanMuonNhat()
    {
        AddSubscription(SubscriptionPlan.PRO, DateTime.Today.AddMonths(1));
        AddSubscription(SubscriptionPlan.BUSINESS, DateTime.Today.AddYears(1));
        await _context.SaveChangesAsync();

        (await _context.GetEffectivePlanAsync(CompanyId, CancellationToken.None)).Plan.Should().Be(SubscriptionPlan.BUSINESS);
    }

    // SUB-UT-073
    [Fact]
    public async Task GetEffectivePlan_HetHanDungHomNay_VanConHieuLuc()
    {
        AddSubscription(SubscriptionPlan.PRO, DateTime.Today);
        await _context.SaveChangesAsync();

        (await _context.GetEffectivePlanAsync(CompanyId, CancellationToken.None)).Plan.Should().Be(SubscriptionPlan.PRO);
    }

    // SUB-UT-074
    [Fact]
    public async Task CountOpenJobs_TinDaXoaMemHoacCongTyKhac_KhongTinh()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.PUBLISHED).DeletedAt = DateTime.Now;
        AddJob(3, JobStatus.PUBLISHED).CompanyId = 2;
        await _context.SaveChangesAsync();

        (await _context.CountOpenJobsAsync(CompanyId, CancellationToken.None)).Should().Be(1);
    }

    // SUB-UT-075
    [Fact]
    public async Task CountCvUnlocksThisMonth_ChiDemTuNgayDauThang()
    {
        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _context.CandidateContactUnlocks.AddRange(
            new CandidateContactUnlock { CompanyId = CompanyId, CandidateId = 501, UnlockedAt = monthStart.AddMinutes(-1) },
            new CandidateContactUnlock { CompanyId = CompanyId, CandidateId = 502, UnlockedAt = monthStart });
        await _context.SaveChangesAsync();

        (await _context.CountCvUnlocksThisMonthAsync(CompanyId, CancellationToken.None)).Should().Be(1);
    }

    // SUB-UT-076
    [Fact]
    public async Task EnsureAiScreening_GoiProConHan_KhongNemLoi()
    {
        AddSubscription(SubscriptionPlan.PRO, DateTime.Today.AddDays(10));
        await _context.SaveChangesAsync();

        var act = () => _context.EnsureAiScreeningAsync(CompanyId, CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    // SUB-UT-077
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetCurrentEmployerCompanyId_EmployerDaXoaHoacKhongPhaiNtd_TraNull(bool employerDeleted)
    {
        if (employerDeleted)
        {
            (await _context.Employers.SingleAsync(e => e.UserId == EmployerUserId)).DeletedAt = DateTime.Now;
            await _context.SaveChangesAsync();
        }
        else
        {
            _currentUser.UserId.Returns(999); // user không có hồ sơ Employer
        }

        (await _context.GetCurrentEmployerCompanyIdAsync(_currentUser, CancellationToken.None)).Should().BeNull();
    }
}
