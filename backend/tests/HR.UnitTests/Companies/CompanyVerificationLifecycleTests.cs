using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Companies.Commands.VerifyCompany;
using HR.Application.Jobs.Commands.ChangeJobStatus;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Companies;

/// <summary>
/// BUG-FLOW-02: tài khoản NTD tự đăng ký (PENDING_APPROVAL) được kích hoạt khi Admin xác minh doanh nghiệp.
/// BUG-FLOW-05: Admin khóa (SUSPEND) / mở khóa (REACTIVATE) doanh nghiệp; doanh nghiệp bị khóa không đăng / bật lại tin.
/// </summary>
public class CompanyVerificationLifecycleTests : IDisposable
{
    private const int CompanyId = 1, OtherCompanyId = 2;
    private const int OwnerUserId = 100, RecruiterUserId = 101, BlockedUserId = 102, OtherOwnerUserId = 200, AdminUserId = 1;
    private const int OwnerEmployerId = 10;

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public CompanyVerificationLifecycleTests()
    {
        _context.Companies.AddRange(
            new Company { Id = CompanyId, Code = "C1", Name = "ABC", VerificationStatus = CompanyVerificationStatus.PENDING_VERIFICATION },
            new Company { Id = OtherCompanyId, Code = "C2", Name = "XYZ", VerificationStatus = CompanyVerificationStatus.PENDING_VERIFICATION });
        _context.Users.AddRange(
            new User { Id = OwnerUserId, Email = "owner@abc.vn", Status = UserStatus.PENDING_APPROVAL },
            new User { Id = RecruiterUserId, Email = "rec@abc.vn", Status = UserStatus.ACTIVE },
            new User { Id = BlockedUserId, Email = "blocked@abc.vn", Status = UserStatus.BLOCKED },
            new User { Id = OtherOwnerUserId, Email = "owner@xyz.vn", Status = UserStatus.PENDING_APPROVAL });
        _context.Employers.AddRange(
            new Employer { Id = OwnerEmployerId, UserId = OwnerUserId, CompanyId = CompanyId, RoleInCompany = RoleInCompany.OWNER },
            new Employer { Id = 11, UserId = RecruiterUserId, CompanyId = CompanyId, RoleInCompany = RoleInCompany.RECRUITER },
            new Employer { Id = 12, UserId = BlockedUserId, CompanyId = CompanyId, RoleInCompany = RoleInCompany.RECRUITER },
            new Employer { Id = 20, UserId = OtherOwnerUserId, CompanyId = OtherCompanyId, RoleInCompany = RoleInCompany.OWNER });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private VerifyCompanyCommandHandler Handler() => new(_context, _currentUser);

    private void AsAdmin()
    {
        _currentUser.UserId.Returns(AdminUserId);
        _currentUser.IsAdmin.Returns(true);
    }

    private void AsOwner()
    {
        _currentUser.UserId.Returns(OwnerUserId);
        _currentUser.IsAdmin.Returns(false);
    }

    private UserStatus StatusOf(int userId) => _context.Users.AsNoTracking().Single(u => u.Id == userId).Status;

    private Company Company(int id = CompanyId) => _context.Companies.AsNoTracking().Single(c => c.Id == id);

    private void SetCompanyStatus(CompanyVerificationStatus status, int id = CompanyId)
    {
        var c = _context.Companies.Single(x => x.Id == id);
        c.VerificationStatus = status;
        c.IsVerified = status == CompanyVerificationStatus.VERIFIED;
        _context.SaveChanges();
    }

    private void AddJob(int id, JobStatus status, int companyId = CompanyId)
    {
        _context.Jobs.Add(new Job
        {
            Id = id, CompanyId = companyId, EmployerId = companyId == CompanyId ? OwnerEmployerId : 20, Title = $"Job {id}",
            Status = status, ModerationStatus = "APPROVED", ExpiredAt = DateTime.Today.AddDays(30)
        });
        _context.SaveChanges();
    }

    private JobStatus JobStatusOf(int id) => _context.Jobs.AsNoTracking().Single(j => j.Id == id).Status;

    // ───────────── PENDING_APPROVAL -> ACTIVE ─────────────

    [Theory]
    [InlineData("APPROVE")]
    [InlineData("VERIFY")]
    public async Task AdminXacMinh_KichHoatNtdChoDuyetCuaCongTyDo(string action)
    {
        AsAdmin();

        var dto = await Handler().Handle(new VerifyCompanyCommand(CompanyId, action), CancellationToken.None);

        dto.VerificationStatus.Should().Be("VERIFIED");
        StatusOf(OwnerUserId).Should().Be(UserStatus.ACTIVE);
        StatusOf(RecruiterUserId).Should().Be(UserStatus.ACTIVE);
        StatusOf(BlockedUserId).Should().Be(UserStatus.BLOCKED, "tài khoản bị khóa không tự mở");
        StatusOf(OtherOwnerUserId).Should().Be(UserStatus.PENDING_APPROVAL, "công ty khác chưa được xác minh");
    }

    [Fact]
    public async Task AdminTuChoi_NtdVanChoDuyet()
    {
        AsAdmin();

        await Handler().Handle(new VerifyCompanyCommand(CompanyId, "REJECT"), CancellationToken.None);

        Company().VerificationStatus.Should().Be(CompanyVerificationStatus.REJECTED);
        StatusOf(OwnerUserId).Should().Be(UserStatus.PENDING_APPROVAL);
    }

    [Fact]
    public async Task NtdGuiYeuCau_KhongTuKichHoatTaiKhoan()
    {
        AsOwner();

        await Handler().Handle(new VerifyCompanyCommand(CompanyId, "REQUEST", "0101234567"), CancellationToken.None);

        StatusOf(OwnerUserId).Should().Be(UserStatus.PENDING_APPROVAL);
    }

    // ───────────── SUSPEND ─────────────

    [Fact]
    public async Task AdminKhoa_ChuyenSuspendedVaTamDungTinDangDang()
    {
        AsAdmin();
        SetCompanyStatus(CompanyVerificationStatus.VERIFIED);
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.DRAFT);
        AddJob(3, JobStatus.CLOSED);
        AddJob(4, JobStatus.PUBLISHED, OtherCompanyId);

        var dto = await Handler().Handle(new VerifyCompanyCommand(CompanyId, "suspend"), CancellationToken.None);

        dto.VerificationStatus.Should().Be("SUSPENDED");
        dto.IsVerified.Should().BeFalse();
        Company().IsVerified.Should().BeFalse();
        JobStatusOf(1).Should().Be(JobStatus.PAUSED);
        JobStatusOf(2).Should().Be(JobStatus.DRAFT);
        JobStatusOf(3).Should().Be(JobStatus.CLOSED);
        JobStatusOf(4).Should().Be(JobStatus.PUBLISHED, "tin của công ty khác không bị ảnh hưởng");
    }

    [Theory]
    [InlineData("SUSPEND")]
    [InlineData("REACTIVATE")]
    public async Task NtdKhongDuocKhoaHoacMoKhoa(string action)
    {
        AsOwner();
        SetCompanyStatus(CompanyVerificationStatus.VERIFIED);

        var act = () => Handler().Handle(new VerifyCompanyCommand(CompanyId, action), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_VERIFY_FORBIDDEN");
        Company().VerificationStatus.Should().Be(CompanyVerificationStatus.VERIFIED);
    }

    [Fact]
    public async Task CongTyBiKhoa_NtdKhongTuGuiLaiYeuCauXacMinh()
    {
        AsOwner();
        SetCompanyStatus(CompanyVerificationStatus.SUSPENDED);

        var act = () => Handler().Handle(new VerifyCompanyCommand(CompanyId, "REQUEST"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_SUSPENDED");
        Company().VerificationStatus.Should().Be(CompanyVerificationStatus.SUSPENDED);
    }

    // ───────────── REACTIVATE ─────────────

    [Theory]
    [InlineData("REACTIVATE")]
    [InlineData("UNSUSPEND")]
    public async Task AdminMoKhoa_VeVerifiedVaKichHoatNtdChoDuyet(string action)
    {
        AsAdmin();
        SetCompanyStatus(CompanyVerificationStatus.SUSPENDED);
        AddJob(1, JobStatus.PAUSED);

        var dto = await Handler().Handle(new VerifyCompanyCommand(CompanyId, action), CancellationToken.None);

        dto.VerificationStatus.Should().Be("VERIFIED");
        Company().IsVerified.Should().BeTrue();
        StatusOf(OwnerUserId).Should().Be(UserStatus.ACTIVE);
        JobStatusOf(1).Should().Be(JobStatus.PAUSED, "NTD tự bật lại tin sau khi được mở khóa");
    }

    [Theory]
    [InlineData(CompanyVerificationStatus.VERIFIED)]
    [InlineData(CompanyVerificationStatus.PENDING_VERIFICATION)]
    [InlineData(CompanyVerificationStatus.REJECTED)]
    public async Task MoKhoaCongTyKhongBiKhoa_NemBadRequest(CompanyVerificationStatus status)
    {
        AsAdmin();
        SetCompanyStatus(status);

        var act = () => Handler().Handle(new VerifyCompanyCommand(CompanyId, "REACTIVATE"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("COMPANY_NOT_SUSPENDED");
        Company().VerificationStatus.Should().Be(status);
    }

    // ───────────── Tin của doanh nghiệp bị khóa ─────────────

    [Theory]
    [InlineData(JobStatus.PAUSED, "PUBLISHED")]
    [InlineData(JobStatus.DRAFT, "PENDING_REVIEW")]
    public async Task CongTyBiKhoa_NtdKhongBatLaiHoacGuiDuyetTin(JobStatus from, string to)
    {
        SetCompanyStatus(CompanyVerificationStatus.SUSPENDED);
        AddJob(1, from);
        AsOwner();

        var act = () => new ChangeJobStatusHandler(_context, _currentUser)
            .Handle(new ChangeJobStatusCommand(1, to), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_SUSPENDED");
        JobStatusOf(1).Should().Be(from);
    }

    [Fact]
    public async Task CongTyBiKhoa_NtdVanDongTinDuoc()
    {
        SetCompanyStatus(CompanyVerificationStatus.SUSPENDED);
        AddJob(1, JobStatus.PAUSED);
        AsOwner();

        await new ChangeJobStatusHandler(_context, _currentUser).Handle(new ChangeJobStatusCommand(1, "CLOSED"), CancellationToken.None);

        JobStatusOf(1).Should().Be(JobStatus.CLOSED);
    }

    [Fact]
    public async Task CongTyDaMoKhoa_NtdBatLaiTinDuoc()
    {
        SetCompanyStatus(CompanyVerificationStatus.VERIFIED);
        AddJob(1, JobStatus.PAUSED);
        AsOwner();

        await new ChangeJobStatusHandler(_context, _currentUser).Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);

        JobStatusOf(1).Should().Be(JobStatus.PUBLISHED);
    }
}
