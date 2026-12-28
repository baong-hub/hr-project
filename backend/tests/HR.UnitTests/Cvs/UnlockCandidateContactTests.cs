using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Cvs.Commands.UnlockCandidateContact;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Cvs;

/// <summary>UnlockCandidateContactCommandHandler (CV-UT-084 … CV-UT-089). Gói FREE: 10 lượt mở khoá/tháng.</summary>
public class UnlockCandidateContactTests : IDisposable
{
    private const int CompanyId = 1;
    private const int EmployerUserId = 100;
    private const int CandidateId = 200;
    private const int FreeLimit = 10;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public UnlockCandidateContactTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _context.Companies.Add(new Company { Id = CompanyId, Code = "C1", Name = "Tech Corp", IsVerified = true });
        _context.Users.Add(new User { Id = EmployerUserId, Email = "hr@techcorp.vn", FullName = "HR" });
        _context.Employers.Add(new Employer { Id = 10, UserId = EmployerUserId, CompanyId = CompanyId });
        _context.Candidates.Add(new Candidate
        {
            Id = CandidateId, FullName = "Ứng viên", VisibilityStatus = CandidateVisibilityStatus.PUBLIC,
            User = new User { Id = CandidateId, Email = "uv@mail.vn", PhoneNumber = "0900000001" }
        });
        _context.SaveChanges();
        LoginAs(EmployerUserId);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void LoginAs(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
    }

    private UnlockCandidateContactCommandHandler Handler => new(_context, _currentUser, Substitute.For<IStorageService>());

    /// <summary>Công ty đã mở khoá <paramref name="count"/> ứng viên khác vào thời điểm <paramref name="at"/>.</summary>
    private void AddUnlocks(int count, DateTime at)
    {
        for (var i = 0; i < count; i++)
        {
            _context.CandidateContactUnlocks.Add(new CandidateContactUnlock
            {
                CompanyId = CompanyId, CandidateId = 500 + i, UnlockedByUserId = EmployerUserId, UnlockedAt = at
            });
        }
        _context.SaveChanges();
    }

    // CV-UT-084
    [Fact]
    public async Task UnlockContact_UngVienKhongTonTai_NemNotFound()
    {
        var act = () => Handler.Handle(new UnlockCandidateContactCommand(99999), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("CANDIDATE_NOT_FOUND");
    }

    // CV-UT-085
    [Fact]
    public async Task UnlockContact_NtdChuaLienKetCongTy_NemCompanyRequired()
    {
        LoginAs(777);

        var act = () => Handler.Handle(new UnlockCandidateContactCommand(CandidateId), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_REQUIRED");
        (await _context.CandidateContactUnlocks.CountAsync()).Should().Be(0);
    }

    // CV-UT-086
    [Fact]
    public async Task UnlockContact_UngVienDaUngTuyenVaoCongTy_KhongTruLuotKeCaKhiHetLuot()
    {
        AddUnlocks(FreeLimit, DateTime.Now);
        _context.Jobs.Add(new Job { Id = 5, CompanyId = CompanyId, EmployerId = 10, Title = "Dev", ExpiredAt = DateTime.Today.AddDays(10) });
        _context.Applications.Add(new ApplicationEntity { Id = 50, JobId = 5, CandidateId = CandidateId, Status = ApplicationStatus.APPLIED });
        _context.SaveChanges();

        var dto = await Handler.Handle(new UnlockCandidateContactCommand(CandidateId), CancellationToken.None);

        dto.Email.Should().Be("uv@mail.vn");
        dto.ChargedThisTime.Should().BeFalse();
        (await _context.CandidateContactUnlocks.CountAsync()).Should().Be(FreeLimit);
    }

    // CV-UT-087
    [Fact]
    public async Task UnlockContact_Admin_KhongGioiHanVaKhongGhiNhanLuot()
    {
        LoginAs(1, isAdmin: true);

        var dto = await Handler.Handle(new UnlockCandidateContactCommand(CandidateId), CancellationToken.None);

        dto.ChargedThisTime.Should().BeFalse();
        dto.UsedThisMonth.Should().Be(0);
        dto.MonthlyLimit.Should().Be(int.MaxValue);
        (await _context.CandidateContactUnlocks.CountAsync()).Should().Be(0);
    }

    // CV-UT-088
    [Fact]
    public async Task UnlockContact_KhongCoCvMacDinhVaPhoneNumberRong_LayCvMoiNhatVaPhone()
    {
        var user = await _context.Users.FindAsync(CandidateId);
        user!.PhoneNumber = null!;
        user.Phone = "0912345678";
        _context.CandidateCvs.AddRange(
            new CandidateCv { Id = 31, CandidateId = CandidateId, CvTitle = "CV cũ", FileUrl = "/uploads/cvs/old.pdf" },
            new CandidateCv { Id = 32, CandidateId = CandidateId, CvTitle = "CV mới", FileUrl = "/uploads/cvs/new.pdf" });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();

        var dto = await Handler.Handle(new UnlockCandidateContactCommand(CandidateId), CancellationToken.None);

        dto.DefaultCvUrl.Should().Be("/uploads/cvs/new.pdf");
        dto.DefaultCvTitle.Should().Be("CV mới");
        dto.PhoneNumber.Should().Be("0912345678");
        dto.UsedThisMonth.Should().Be(1);
        dto.MonthlyLimit.Should().Be(FreeLimit);
    }

    // CV-UT-089
    [Fact]
    public async Task UnlockContact_LuotThangTruoc_KhongTinhVaoThangNay()
    {
        var lastMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddDays(-1);
        AddUnlocks(FreeLimit, lastMonth);

        var dto = await Handler.Handle(new UnlockCandidateContactCommand(CandidateId), CancellationToken.None);

        dto.ChargedThisTime.Should().BeTrue();
        dto.UsedThisMonth.Should().Be(1);
    }
}
