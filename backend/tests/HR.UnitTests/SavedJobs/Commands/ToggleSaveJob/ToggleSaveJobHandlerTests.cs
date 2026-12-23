using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.SavedJobs.Commands.ToggleSaveJob;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.SavedJobs.Commands.ToggleSaveJob;

public class ToggleSaveJobHandlerTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly ToggleSaveJobHandler _handler;

    public ToggleSaveJobHandlerTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        _context = new ApplicationDbContext(options);
        _currentUserService = Substitute.For<ICurrentUserService>();
        _dateTimeProvider = Substitute.For<IDateTimeProvider>();
        
        _handler = new ToggleSaveJobHandler(_context, _currentUserService, _dateTimeProvider);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public async Task Handle_WhenUserNotCandidate_ShouldThrowForbidden()
    {
        // Arrange
        _currentUserService.UserId.Returns(999);
        
        var command = new ToggleSaveJobCommand(1);

        // Act
        var act = () => _handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenException>()
            .WithMessage("Chỉ ứng viên mới có quyền lưu tin tuyển dụng.");
    }

    [Fact]
    public async Task Handle_WhenJobNotSaved_ShouldSaveJob()
    {
        // Arrange
        var userId = 100;
        _currentUserService.UserId.Returns(userId);
        _dateTimeProvider.Now.Returns(new DateTime(2026, 8, 27, 12, 0, 0));

        var candidate = new Candidate { Id = userId, FullName = "Candidate A" };
        _context.Candidates.Add(candidate);

        var job = new Job
        {
            Id = 1,
            CompanyId = 1,
            EmployerId = 1,
            Title = "Job Test",
            Description = "A valid test description for a job listing.",
            Requirements = "A valid requirement list.",
            City = "Hà Nội",
            Status = JobStatus.PUBLISHED,
            ExpiredAt = DateTime.Today.AddDays(10),
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };
        _context.Jobs.Add(job);
        await _context.SaveChangesAsync();

        var command = new ToggleSaveJobCommand(1);

        // Act
        var result = await _handler.Handle(command, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.JobId.Should().Be(1);
        result.IsSaved.Should().BeTrue();

        var dbSaved = await _context.SavedJobs.FirstOrDefaultAsync(s => s.CandidateId == userId && s.JobId == 1);
        dbSaved.Should().NotBeNull();
        dbSaved!.SavedAt.Should().Be(new DateTime(2026, 8, 27, 12, 0, 0));
    }

    [Fact]
    public async Task Handle_WhenJobAlreadySaved_ShouldUnsaveJob()
    {
        // Arrange
        var userId = 100;
        _currentUserService.UserId.Returns(userId);

        var candidate = new Candidate { Id = userId, FullName = "Candidate A" };
        _context.Candidates.Add(candidate);

        var job = new Job
        {
            Id = 1,
            CompanyId = 1,
            EmployerId = 1,
            Title = "Job Test",
            Description = "A valid test description for a job listing.",
            Requirements = "A valid requirement list.",
            City = "Hà Nội",
            Status = JobStatus.PUBLISHED,
            ExpiredAt = DateTime.Today.AddDays(10),
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };
        _context.Jobs.Add(job);

        var savedJob = new SavedJob
        {
            CandidateId = userId,
            JobId = 1,
            SavedAt = DateTime.Now
        };
        _context.SavedJobs.Add(savedJob);
        await _context.SaveChangesAsync();

        var command = new ToggleSaveJobCommand(1);

        // Act
        var result = await _handler.Handle(command, CancellationToken.None);

        // Assert
        result.Should().NotBeNull();
        result.JobId.Should().Be(1);
        result.IsSaved.Should().BeFalse();

        var dbSaved = await _context.SavedJobs.FirstOrDefaultAsync(s => s.CandidateId == userId && s.JobId == 1);
        dbSaved.Should().BeNull();
    }

    // ===================================================================== bổ sung

    private static Job NewJob(int id, JobStatus status = JobStatus.PUBLISHED, DateTime? deletedAt = null) => new()
    {
        Id = id,
        CompanyId = 1,
        EmployerId = 1,
        Title = $"Job {id}",
        Description = "A valid test description for a job listing.",
        Requirements = "A valid requirement list.",
        City = "Hà Nội",
        Status = status,
        ExpiredAt = DateTime.Today.AddDays(10),
        DeletedAt = deletedAt,
    };

    private void SeedCandidate(int id)
    {
        _context.Candidates.Add(new Candidate { Id = id, FullName = $"Candidate {id}" });
        _context.SaveChanges();
    }

    // SAVE-UT-004
    [Fact]
    public async Task Handle_TinKhongTonTai_NemNotFound()
    {
        SeedCandidate(100);
        _currentUserService.UserId.Returns(100);

        var act = () => _handler.Handle(new ToggleSaveJobCommand(99999), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
        (await _context.SavedJobs.CountAsync()).Should().Be(0);
    }

    // SAVE-UT-005
    [Fact]
    public async Task Handle_TinDaXoaMem_NemNotFound()
    {
        SeedCandidate(100);
        _currentUserService.UserId.Returns(100);
        _context.Jobs.Add(NewJob(1, deletedAt: DateTime.Now));
        await _context.SaveChangesAsync();

        var act = () => _handler.Handle(new ToggleSaveJobCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
        (await _context.SavedJobs.CountAsync()).Should().Be(0);
    }

    // SAVE-UT-006
    [Fact]
    public async Task Handle_LuuHaiLan_TroVeChuaLuu()
    {
        SeedCandidate(100);
        _currentUserService.UserId.Returns(100);
        _context.Jobs.Add(NewJob(1));
        await _context.SaveChangesAsync();

        var first = await _handler.Handle(new ToggleSaveJobCommand(1), CancellationToken.None);
        var second = await _handler.Handle(new ToggleSaveJobCommand(1), CancellationToken.None);

        first.IsSaved.Should().BeTrue();
        second.IsSaved.Should().BeFalse();
        (await _context.SavedJobs.CountAsync()).Should().Be(0);
    }

    // SAVE-UT-007
    [Fact]
    public async Task Handle_BoLuu_KhongAnhHuongUngVienKhac()
    {
        SeedCandidate(100);
        SeedCandidate(200);
        _context.Jobs.Add(NewJob(1));
        _context.SavedJobs.AddRange(
            new SavedJob { CandidateId = 100, JobId = 1, SavedAt = DateTime.Now },
            new SavedJob { CandidateId = 200, JobId = 1, SavedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        _currentUserService.UserId.Returns(100);

        var result = await _handler.Handle(new ToggleSaveJobCommand(1), CancellationToken.None);

        result.IsSaved.Should().BeFalse();
        var remaining = await _context.SavedJobs.ToListAsync();
        remaining.Should().ContainSingle().Which.CandidateId.Should().Be(200);
    }

    // SAVE-UT-008
    [Theory]
    [InlineData(JobStatus.EXPIRED)]
    [InlineData(JobStatus.CLOSED)]
    [InlineData(JobStatus.PAUSED)]
    public async Task Handle_LuuTinHetHanHoacDaDong_VanLuuDuoc(JobStatus status)
    {
        SeedCandidate(100);
        _currentUserService.UserId.Returns(100);
        _context.Jobs.Add(NewJob(1, status));
        await _context.SaveChangesAsync();

        var result = await _handler.Handle(new ToggleSaveJobCommand(1), CancellationToken.None);

        result.IsSaved.Should().BeTrue();
        (await _context.SavedJobs.CountAsync(s => s.CandidateId == 100 && s.JobId == 1)).Should().Be(1);
    }
}
