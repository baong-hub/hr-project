using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.SavedJobs.Dtos;
using HR.Application.SavedJobs.Queries.GetSavedJobs;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.SavedJobs.Queries.GetSavedJobs;

public class GetSavedJobsHandlerTests : IDisposable
{
    private const int CandidateA = 100;
    private const int CandidateB = 200;

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly GetSavedJobsHandler _handler;

    public GetSavedJobsHandlerTests()
    {
        _handler = new GetSavedJobsHandler(_context, _currentUser);
        _context.Companies.Add(new Company { Id = 1, Code = "C1", Name = "Công ty A", LogoUrl = "/logo-a.png" });
        _context.Candidates.AddRange(
            new Candidate { Id = CandidateA, FullName = "Ứng viên A" },
            new Candidate { Id = CandidateB, FullName = "Ứng viên B" });
        _context.SaveChanges();
        _currentUser.UserId.Returns(CandidateA);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void AddJob(int id, JobStatus status = JobStatus.PUBLISHED, DateTime? deletedAt = null,
        decimal? salaryFrom = null, decimal? salaryTo = null, DateTime? expiredAt = null)
    {
        _context.Jobs.Add(new Job
        {
            Id = id, CompanyId = 1, EmployerId = 1, Title = $"Tin {id}", Description = "Mô tả", Requirements = "Yêu cầu",
            City = "Hà Nội", Status = status, ExpiredAt = expiredAt ?? DateTime.Today.AddDays(10), DeletedAt = deletedAt,
            SalaryFrom = salaryFrom, SalaryTo = salaryTo,
        });
        _context.SaveChanges();
    }

    private void Save(int candidateId, int jobId, DateTime savedAt)
    {
        _context.SavedJobs.Add(new SavedJob { CandidateId = candidateId, JobId = jobId, SavedAt = savedAt });
        _context.SaveChanges();
    }

    private Task<PagedResult<SavedJobDto>> Run(int page = 1, int pageSize = 10) =>
        _handler.Handle(new GetSavedJobsQuery(page, pageSize), CancellationToken.None);

    // SAVE-UT-011
    [Fact]
    public async Task Handle_KhongPhaiUngVien_NemForbidden()
    {
        _currentUser.UserId.Returns(999);

        var act = () => Run();

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PERMISSION_DENIED");
    }

    // SAVE-UT-012
    [Fact]
    public async Task Handle_UngVienChuaLuuTin_TraDanhSachRong()
    {
        var result = await Run();

        result.Items.Should().BeEmpty();
        result.Meta.Total.Should().Be(0);
        result.Meta.Page.Should().Be(1);
        result.Meta.PageSize.Should().Be(10);
    }

    // SAVE-UT-013
    [Fact]
    public async Task Handle_CoTinDaLuu_AnhXaDayDuDto()
    {
        AddJob(1, salaryFrom: 10_000_000, salaryTo: 20_000_000, expiredAt: new DateTime(2026, 9, 30));
        Save(CandidateA, 1, new DateTime(2026, 8, 27, 12, 5, 9));

        var dto = (await Run()).Items.Single();

        dto.Should().Be(new SavedJobDto(1, "Tin 1", "Công ty A", "/logo-a.png", 10_000_000, 20_000_000, "Hà Nội",
            "2026-09-30", "PUBLISHED", "2026-08-27T12:05:09"));
    }

    // SAVE-UT-014
    [Fact]
    public async Task Handle_NhieuTinDaLuu_SapXepMoiLuuTruoc()
    {
        AddJob(1); AddJob(2); AddJob(3);
        Save(CandidateA, 1, new DateTime(2026, 8, 2));
        Save(CandidateA, 2, new DateTime(2026, 8, 3));
        Save(CandidateA, 3, new DateTime(2026, 8, 1));

        (await Run()).Items.Select(i => i.JobId).Should().Equal(2, 1, 3);
    }

    // SAVE-UT-015
    [Fact]
    public async Task Handle_ChiTraTinCuaUngVienHienTai()
    {
        AddJob(1); AddJob(2);
        Save(CandidateA, 1, DateTime.Now);
        Save(CandidateB, 2, DateTime.Now);

        var result = await Run();

        result.Items.Select(i => i.JobId).Should().Equal(1);
        result.Meta.Total.Should().Be(1);
    }

    // SAVE-UT-016
    [Theory]
    [InlineData(JobStatus.EXPIRED, false)]
    [InlineData(JobStatus.CLOSED, false)]
    [InlineData(JobStatus.REJECTED, false)]
    [InlineData(JobStatus.PUBLISHED, true)] // tin bị xoá mềm
    public async Task Handle_TinHetHanDongHoacDaXoaMem_VanHienThiKemTrangThai(JobStatus status, bool softDeleted)
    {
        AddJob(1, status, deletedAt: softDeleted ? DateTime.Now : null);
        Save(CandidateA, 1, DateTime.Now);

        var item = (await Run()).Items.Should().ContainSingle().Subject;

        item.JobId.Should().Be(1);
        item.JobStatus.Should().Be(status.ToString());
    }

    // SAVE-UT-017
    [Theory]
    [InlineData(0, 0, 1, 1, 1)]
    [InlineData(-2, 500, 1, 100, 5)]
    [InlineData(2, 2, 2, 2, 2)]
    public async Task Handle_PhanTrang_ChuanHoaThamSo(int page, int pageSize, int expectedPage, int expectedSize, int expectedItems)
    {
        for (var i = 1; i <= 5; i++)
        {
            AddJob(i);
            Save(CandidateA, i, new DateTime(2026, 8, 1).AddHours(i));
        }

        var result = await Run(page, pageSize);

        result.Meta.Page.Should().Be(expectedPage);
        result.Meta.PageSize.Should().Be(expectedSize);
        result.Meta.Total.Should().Be(5);
        result.Items.Should().HaveCount(expectedItems);
    }
}
