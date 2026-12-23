using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.JobOffers.Commands.CancelJobOffer;
using HR.Application.JobOffers.Commands.RespondJobOffer;
using HR.Application.JobOffers.Dtos;
using HR.Application.JobOffers.Queries.GetJobOfferByApplicationId;
using HR.Application.JobOffers.Queries.GetJobOfferById;
using HR.Application.JobOffers.Queries.GetJobOffersByCandidate;
using HR.Application.JobOffers.Queries.GetJobOffersByEmployer;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.JobOffers;

/// <summary>
/// Thu hồi thư mời, các nhánh lỗi / từ chối khi ứng viên phản hồi, và các truy vấn thư mời theo phạm vi quyền.
/// Dữ liệu: công ty 1 (NTD user 100) gửi offer 1 cho ứng viên 200 (đơn 50, tin 5);
///          công ty 2 (NTD user 300) gửi offer 2 cho ứng viên 201 (đơn 51, tin 6).
/// </summary>
public class JobOfferLifecycleAndQueryTests : IDisposable
{
    private const int EmployerUserId = 100;
    private const int OtherEmployerUserId = 300;
    private const int CandidateUserId = 200;
    private const int OtherCandidateUserId = 201;
    private const int StrangerUserId = 999;
    private const int OfferId = 1;
    private const int OtherOfferId = 2;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();

    public JobOfferLifecycleAndQueryTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void Seed(
        JobOfferStatus offerStatus = JobOfferStatus.PENDING,
        ApplicationStatus applicationStatus = ApplicationStatus.OFFER,
        DateTime? expiryDate = null,
        int openings = 1)
    {
        var company = new Company { Id = 1, Name = "VNG Tech" };
        var otherCompany = new Company { Id = 2, Name = "Other Co" };
        var employerUser = new User { Id = EmployerUserId, Email = "hr@vng.vn", FullName = "Tran Thi HR" };
        var otherEmployerUser = new User { Id = OtherEmployerUserId, Email = "hr@other.vn", FullName = "Other HR" };
        var candidateUser = new User { Id = CandidateUserId, Email = "candidate@example.com", FullName = "Le Van C" };
        var otherCandidateUser = new User { Id = OtherCandidateUserId, Email = "other@example.com", FullName = "Pham Van D" };
        var employer = new Employer { Id = 10, UserId = EmployerUserId, CompanyId = 1, User = employerUser };
        var otherEmployer = new Employer { Id = 30, UserId = OtherEmployerUserId, CompanyId = 2, User = otherEmployerUser };
        var candidate = new Candidate { Id = CandidateUserId, FullName = "Le Van C", User = candidateUser };
        var otherCandidate = new Candidate { Id = OtherCandidateUserId, FullName = "Pham Van D", User = otherCandidateUser };
        var job = new Job { Id = 5, CompanyId = 1, EmployerId = 10, Title = "Senior .NET Developer", Company = company, Status = JobStatus.PUBLISHED, Openings = openings };
        var otherJob = new Job { Id = 6, CompanyId = 2, EmployerId = 30, Title = "Marketing Lead", Company = otherCompany, Status = JobStatus.PUBLISHED };
        var application = new ApplicationEntity { Id = 50, JobId = 5, CandidateId = CandidateUserId, Status = applicationStatus, Job = job, Candidate = candidate };
        var otherApplication = new ApplicationEntity { Id = 51, JobId = 6, CandidateId = OtherCandidateUserId, Status = ApplicationStatus.OFFER, Job = otherJob, Candidate = otherCandidate };

        _context.AddRange(company, otherCompany, employerUser, otherEmployerUser, candidateUser, otherCandidateUser,
            employer, otherEmployer, candidate, otherCandidate, job, otherJob, application, otherApplication);
        _context.JobOffers.AddRange(
            new JobOffer
            {
                Id = OfferId, ApplicationId = 50, JobId = 5, CandidateId = CandidateUserId, CreatedByEmployerId = 10,
                PositionTitle = "Senior .NET Developer", BasicSalary = 30_000_000, Notes = "Offer vòng cuối",
                StartDate = DateTime.Now.AddDays(30), ExpiryDate = expiryDate ?? DateTime.Now.AddDays(7),
                Status = offerStatus, CreatedAt = DateTime.Now.AddDays(-1),
                Application = application, Job = job, Candidate = candidate, CreatedByEmployer = employer
            },
            new JobOffer
            {
                Id = OtherOfferId, ApplicationId = 51, JobId = 6, CandidateId = OtherCandidateUserId, CreatedByEmployerId = 30,
                PositionTitle = "Marketing Lead", BasicSalary = 25_000_000,
                StartDate = DateTime.Now.AddDays(30), ExpiryDate = DateTime.Now.AddDays(7),
                Status = JobOfferStatus.ACCEPTED, CreatedAt = DateTime.Now,
                Application = otherApplication, Job = otherJob, Candidate = otherCandidate, CreatedByEmployer = otherEmployer
            });
        _context.SaveChanges();
    }

    // ───────────── CancelJobOffer ─────────────

    private CancelJobOfferCommandHandler CancelHandler() => new(_context, _notificationSender, _currentUser);

    [Fact]
    public async Task Cancel_KhiKhongTonTai_NemNotFound()
    {
        _currentUser.IsAdmin.Returns(true);

        var act = () => CancelHandler().Handle(new CancelJobOfferCommand(12345), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("OFFER_NOT_FOUND");
    }

    [Theory]
    [InlineData(OtherEmployerUserId)]
    [InlineData(CandidateUserId)]
    public async Task Cancel_KhongPhaiNtdCuaCongTy_NemNotFoundDeKhongLoThongTin(int userId)
    {
        Seed();
        _currentUser.UserId.Returns(userId);

        var act = () => CancelHandler().Handle(new CancelJobOfferCommand(OfferId), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
        (await _context.JobOffers.FindAsync(OfferId))!.Status.Should().Be(JobOfferStatus.PENDING);
    }

    [Theory]
    [InlineData(JobOfferStatus.ACCEPTED)]
    [InlineData(JobOfferStatus.DECLINED)]
    [InlineData(JobOfferStatus.CANCELLED)]
    [InlineData(JobOfferStatus.EXPIRED)]
    public async Task Cancel_ThuMoiDaKetThuc_NemCannotCancel(JobOfferStatus status)
    {
        Seed(status);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => CancelHandler().Handle(new CancelJobOfferCommand(OfferId), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("CANNOT_CANCEL");
    }

    [Fact]
    public async Task Cancel_ThuMoiDangCho_ThuHoiGhiLyDoTraDonVeInterviewVaBaoUngVien()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await CancelHandler().Handle(new CancelJobOfferCommand(OfferId, "  Đã tuyển đủ người  "), CancellationToken.None);

        result.Status.Should().Be(JobOfferStatus.CANCELLED);
        var offer = (await _context.JobOffers.FindAsync(OfferId))!;
        offer.Status.Should().Be(JobOfferStatus.CANCELLED);
        offer.Notes.Should().Be("Offer vòng cuối\n[Lý do thu hồi: Đã tuyển đủ người]");
        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.INTERVIEW);
        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateUserId, Arg.Is<string>(t => t.Contains("thu hồi")), Arg.Is<string>(c => c.Contains("VNG Tech")),
            NotificationType.OFFER_DECLINED, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cancel_KhongCoLyDo_GiuNguyenGhiChu()
    {
        Seed(JobOfferStatus.NEGOTIATING);
        _currentUser.UserId.Returns(EmployerUserId);

        await CancelHandler().Handle(new CancelJobOfferCommand(OfferId, "   "), CancellationToken.None);

        (await _context.JobOffers.FindAsync(OfferId))!.Notes.Should().Be("Offer vòng cuối");
    }

    [Fact]
    public async Task Cancel_DonKhongODuocBuocOffer_KhongDoiTrangThaiDon()
    {
        Seed(applicationStatus: ApplicationStatus.REJECTED);
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);

        await CancelHandler().Handle(new CancelJobOfferCommand(OfferId), CancellationToken.None);

        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.REJECTED);
    }

    // ───────────── RespondJobOffer: nhánh lỗi và từ chối ─────────────

    private RespondJobOfferCommandHandler RespondHandler() => new(_context, _currentUser, _emailService, _notificationSender);

    private static RespondJobOfferCommand Respond(string action, int offerId = OfferId) =>
        new(offerId, new RespondJobOfferRequest { Action = action, Note = " Cảm ơn công ty ", DeclineReason = " Lương chưa phù hợp " });

    [Fact]
    public async Task Respond_KhiKhongTonTai_NemNotFound()
    {
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT", 12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    // OFFER-UT-037 [BUG-OFFER-03]
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Respond_ThuongLuongLuongAm_NemBadRequest(int desiredSalary)
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);
        var command = new RespondJobOfferCommand(OfferId, new RespondJobOfferRequest { Action = "NEGOTIATE", DesiredSalary = desiredSalary });

        var act = () => RespondHandler().Handle(command, CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_DESIRED_SALARY");
        var offer = await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId);
        offer.Status.Should().Be(JobOfferStatus.PENDING);
        offer.CandidateDesiredSalary.Should().BeNull();
    }

    [Fact]
    public async Task Respond_ThuongLuongKhongNeuLuong_VanHopLe()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);
        var command = new RespondJobOfferCommand(OfferId, new RespondJobOfferRequest { Action = "NEGOTIATE", DesiredSalary = null, Note = "Trao đổi thêm" });

        await RespondHandler().Handle(command, CancellationToken.None);

        (await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId)).Status.Should().Be(JobOfferStatus.NEGOTIATING);
    }

    [Fact]
    public async Task Respond_UngVienKhac_NemForbidden()
    {
        Seed();
        _currentUser.UserId.Returns(OtherCandidateUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.OFFER);
    }

    [Theory]
    [InlineData(JobOfferStatus.ACCEPTED)]
    [InlineData(JobOfferStatus.CANCELLED)]
    public async Task Respond_ThuMoiDaKetThuc_NemAlreadyResolved(JobOfferStatus status)
    {
        Seed(status);
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("OFFER_ALREADY_RESOLVED");
    }

    [Fact]
    public async Task Respond_ThuMoiQuaHan_ChuyenExpiredVaNemOfferExpired()
    {
        Seed(expiryDate: DateTime.Now.AddMinutes(-1));
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("OFFER_EXPIRED");
        (await _context.JobOffers.FindAsync(OfferId))!.Status.Should().Be(JobOfferStatus.EXPIRED);
        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.OFFER);
    }

    [Theory]
    [InlineData("")]
    [InlineData("MAYBE")]
    public async Task Respond_HanhDongKhongHopLe_NemInvalidAction(string action)
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond(action), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_ACTION");
        (await _context.JobOffers.FindAsync(OfferId))!.Status.Should().Be(JobOfferStatus.PENDING);
    }

    [Fact]
    public async Task Respond_TuChoi_LuuLyDoChuyenDonRejectedVaBaoNtd()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await RespondHandler().Handle(Respond(" decline "), CancellationToken.None);

        result.Status.Should().Be(JobOfferStatus.DECLINED);
        var offer = (await _context.JobOffers.FindAsync(OfferId))!;
        offer.DeclineReason.Should().Be("Lương chưa phù hợp");
        offer.CandidateResponseNote.Should().Be("Cảm ơn công ty");
        offer.RespondedAt.Should().NotBeNull();
        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.REJECTED);
        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId, Arg.Is<string>(t => t.Contains("TỪ CHỐI")), Arg.Is<string>(c => c.Contains("Lương chưa phù hợp")),
            NotificationType.OFFER_DECLINED, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Respond_ChapNhanKhiDonDaBiTuChoi_KhongChuyenDonSangHired()
    {
        Seed(applicationStatus: ApplicationStatus.REJECTED);
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_STATUS_FINAL");
        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.REJECTED);
        (await _context.Jobs.FindAsync(5))!.HiredCount.Should().Be(0);
        (await _context.JobOffers.FindAsync(OfferId))!.Status.Should().Be(JobOfferStatus.PENDING);
    }

    [Fact]
    public async Task Respond_TuChoiKhiDonDaHired_KhongChuyenDonSangRejected()
    {
        Seed(applicationStatus: ApplicationStatus.HIRED);
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond("DECLINE"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_STATUS_FINAL");
        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.HIRED);
        (await _context.JobOffers.FindAsync(OfferId))!.Status.Should().Be(JobOfferStatus.PENDING);
    }

    [Fact]
    public async Task Respond_ChapNhanDuChiTieu_DongTinTuyenDungVaGhiAuditLogKySo()
    {
        Seed(openings: 1);
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        var job = (await _context.Jobs.FindAsync(5))!;
        job.HiredCount.Should().Be(1);
        job.Status.Should().Be(JobStatus.CLOSED);
        var offer = (await _context.JobOffers.FindAsync(OfferId))!;
        offer.SignerFullName.Should().Be("Le Van C");
        offer.SignedAt.Should().NotBeNull();
        (await _context.LogActivities.SingleAsync()).Action.Should().Be("OFFER_E_SIGNED");
    }

    [Fact]
    public async Task Respond_ChapNhanChuaDuChiTieu_TinVanMo()
    {
        Seed(openings: 3);
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        var job = (await _context.Jobs.FindAsync(5))!;
        job.HiredCount.Should().Be(1);
        job.Status.Should().Be(JobStatus.PUBLISHED);
    }

    // ───────────── Truy vấn ─────────────

    [Theory]
    [InlineData(CandidateUserId, true)]
    [InlineData(EmployerUserId, true)]
    [InlineData(OtherEmployerUserId, false)]
    [InlineData(OtherCandidateUserId, false)]
    public async Task GetById_ChiUngVienVaNtdCuaCongTyXemDuoc(int userId, bool canView)
    {
        Seed();
        _currentUser.UserId.Returns(userId);

        var act = () => new GetJobOfferByIdQueryHandler(_context, _currentUser).Handle(new GetJobOfferByIdQuery(OfferId), CancellationToken.None);

        if (canView)
            (await act()).CompanyName.Should().Be("VNG Tech");
        else
            await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task GetByApplicationId_TraVeThuMoiMoiNhatCuaDon()
    {
        Seed(JobOfferStatus.CANCELLED);
        _context.JobOffers.Add(new JobOffer
        {
            Id = 3, ApplicationId = 50, JobId = 5, CandidateId = CandidateUserId, CreatedByEmployerId = 10,
            PositionTitle = "Senior .NET Developer (điều chỉnh)", BasicSalary = 32_000_000,
            StartDate = DateTime.Now.AddDays(30), ExpiryDate = DateTime.Now.AddDays(7), CreatedAt = DateTime.Now
        });
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await new GetJobOfferByApplicationIdQueryHandler(_context, _currentUser)
            .Handle(new GetJobOfferByApplicationIdQuery(50), CancellationToken.None);

        result!.Id.Should().Be(3);
        result.BasicSalary.Should().Be(32_000_000);
    }

    [Theory]
    [InlineData(12345, CandidateUserId)]   // đơn không có thư mời
    [InlineData(50, OtherCandidateUserId)] // không có quyền xem
    public async Task GetByApplicationId_KhongCoHoacKhongCoQuyen_TraVeNull(int applicationId, int userId)
    {
        Seed();
        _currentUser.UserId.Returns(userId);

        var result = await new GetJobOfferByApplicationIdQueryHandler(_context, _currentUser)
            .Handle(new GetJobOfferByApplicationIdQuery(applicationId), CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetByCandidate_ChiTraVeThuMoiCuaUngVienDangNhap()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await new GetJobOffersByCandidateQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByCandidateQuery(), CancellationToken.None);

        result.Should().ContainSingle().Which.Id.Should().Be(OfferId);
    }

    [Theory]
    [InlineData(JobOfferStatus.PENDING, 1)]
    [InlineData(JobOfferStatus.ACCEPTED, 0)]
    public async Task GetByCandidate_LocTheoTrangThai(JobOfferStatus status, int expectedCount)
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await new GetJobOffersByCandidateQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByCandidateQuery(status), CancellationToken.None);

        result.Should().HaveCount(expectedCount);
    }

    [Fact]
    public async Task GetByEmployer_NtdChiThayThuMoiCuaCongTyMinh()
    {
        Seed();
        _currentUser.UserId.Returns(OtherEmployerUserId);

        var result = await new GetJobOffersByEmployerQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByEmployerQuery(), CancellationToken.None);

        result.Should().ContainSingle().Which.Id.Should().Be(OtherOfferId);
    }

    [Fact]
    public async Task GetByEmployer_NguoiKhongPhaiNtdKhongPhaiAdmin_KhongThayGi()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await new GetJobOffersByEmployerQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByEmployerQuery(), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByEmployer_SuperAdmin_ThayTatCaMoiNhatTruoc()
    {
        Seed();
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await new GetJobOffersByEmployerQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByEmployerQuery(), CancellationToken.None);

        result.Select(o => o.Id).Should().Equal(OtherOfferId, OfferId);
    }

    [Theory]
    [InlineData(5, null, new[] { OfferId })]
    [InlineData(6, null, new[] { OtherOfferId })]
    [InlineData(7, null, new int[0])]
    [InlineData(null, JobOfferStatus.ACCEPTED, new[] { OtherOfferId })]
    [InlineData(5, JobOfferStatus.ACCEPTED, new int[0])]
    public async Task GetByEmployer_LocTheoTinVaTrangThai(int? jobId, JobOfferStatus? status, int[] expectedIds)
    {
        Seed();
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await new GetJobOffersByEmployerQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByEmployerQuery(jobId, status), CancellationToken.None);

        result.Select(o => o.Id).Should().BeEquivalentTo(expectedIds);
    }

    // ───────────── Bổ sung theo test plan ─────────────

    private object?[]? OfferResponseEmailCall() => _emailService.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IEmailService.SendOfferResponseNotificationAsync))
        .Select(c => c.GetArguments())
        .SingleOrDefault();

    // OFFER-UT-021
    [Fact]
    public async Task Respond_NtdCuaCongTy_NemForbidden()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        (await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId)).Status.Should().Be(JobOfferStatus.PENDING);
    }

    // OFFER-UT-023
    [Theory]
    [InlineData(JobOfferStatus.DECLINED)]
    [InlineData(JobOfferStatus.EXPIRED)]
    public async Task Respond_ThuMoiDaTuChoiHoacHetHan_NemAlreadyResolved(JobOfferStatus status)
    {
        Seed(status);
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("OFFER_ALREADY_RESOLVED");
    }

    // OFFER-UT-025
    [Fact]
    public async Task Respond_ThuMoiDangThuongLuongDaQuaHan_ChuyenExpired()
    {
        Seed(JobOfferStatus.NEGOTIATING, expiryDate: DateTime.Now.AddMinutes(-1));
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("OFFER_EXPIRED");
        (await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId)).Status.Should().Be(JobOfferStatus.EXPIRED);
    }

    // OFFER-UT-027
    [Fact]
    public async Task Respond_HanhDongChuThuongCoKhoangTrang_DuocChapNhan()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await RespondHandler().Handle(Respond("  accept "), CancellationToken.None);

        result.Status.Should().Be(JobOfferStatus.ACCEPTED);
        (await _context.Applications.FindAsync(50))!.Status.Should().Be(ApplicationStatus.HIRED);
    }

    // OFFER-UT-031
    [Fact]
    public async Task Respond_ChapNhanTinDaTamDung_KhongDoiTrangThaiTin()
    {
        Seed(openings: 1);
        (await _context.Jobs.FindAsync(5))!.Status = JobStatus.PAUSED;
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        var job = await _context.Jobs.AsNoTracking().SingleAsync(j => j.Id == 5);
        job.HiredCount.Should().Be(1);
        job.Status.Should().Be(JobStatus.PAUSED);
    }

    // OFFER-UT-032
    [Fact]
    public async Task Respond_ChapNhanKhongNhapTenKy_DungTenUngVien()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);
        var command = new RespondJobOfferCommand(OfferId, new RespondJobOfferRequest
        {
            Action = "ACCEPT", SignerFullName = null, SignatureData = " data:image/png;base64,AAA= ",
        });

        await RespondHandler().Handle(command, CancellationToken.None);

        var offer = await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId);
        offer.SignerFullName.Should().Be("Le Van C");
        offer.CandidateSignature.Should().Be("data:image/png;base64,AAA=");
    }

    // OFFER-UT-033
    [Fact]
    public async Task Respond_ChapNhan_BaoNtdQuaThongBaoVaEmail()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId, Arg.Any<string>(), Arg.Any<string>(), NotificationType.OFFER_ACCEPTED, "/employer/applications", Arg.Any<CancellationToken>());
        var args = OfferResponseEmailCall();
        args.Should().NotBeNull();
        args![0].Should().Be("hr@vng.vn");
        args[5].Should().Be("ACCEPT");
    }

    // OFFER-UT-035
    [Fact]
    public async Task Respond_ThuongLuong_KhongDoiTrangThaiDonVaBaoNtd()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);
        var command = new RespondJobOfferCommand(OfferId, new RespondJobOfferRequest { Action = "NEGOTIATE", DesiredSalary = 40_000_000, Note = "Xin thêm" });

        await RespondHandler().Handle(command, CancellationToken.None);

        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.OFFER);
        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId, Arg.Any<string>(), Arg.Is<string>(c => c.Contains("Mức lương mong muốn")),
            NotificationType.OFFER_NEGOTIATING, Arg.Any<string>(), Arg.Any<CancellationToken>());
        var args = OfferResponseEmailCall();
        args![5].Should().Be("NEGOTIATE");
        args[6].Should().Be(40_000_000m);
    }

    // OFFER-UT-036
    [Fact]
    public async Task Respond_ThuongLuongKhongNhapLuong_ThongBaoKhongCoMucLuong()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);
        var command = new RespondJobOfferCommand(OfferId, new RespondJobOfferRequest { Action = "NEGOTIATE", DesiredSalary = null, Note = "Trao đổi" });

        await RespondHandler().Handle(command, CancellationToken.None);

        var offer = await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId);
        offer.Status.Should().Be(JobOfferStatus.NEGOTIATING);
        offer.CandidateDesiredSalary.Should().BeNull();
        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId, Arg.Any<string>(), Arg.Is<string>(c => !c.Contains("Mức lương mong muốn")),
            NotificationType.OFFER_NEGOTIATING, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // OFFER-UT-038
    [Fact]
    public async Task Respond_ThuongLuongLanHai_TuNegotiatingVanPhanHoiDuoc()
    {
        Seed(JobOfferStatus.NEGOTIATING);
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await RespondHandler().Handle(Respond("ACCEPT"), CancellationToken.None);

        result.Status.Should().Be(JobOfferStatus.ACCEPTED);
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.HIRED);
    }

    // OFFER-UT-040
    [Fact]
    public async Task Respond_TuChoiKhongLyDo_ThongBaoLyDoCaNhan()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);
        var command = new RespondJobOfferCommand(OfferId, new RespondJobOfferRequest { Action = "DECLINE", DeclineReason = null });

        await RespondHandler().Handle(command, CancellationToken.None);

        await _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId, Arg.Any<string>(), Arg.Is<string>(c => c.Contains("Lý do cá nhân")),
            NotificationType.OFFER_DECLINED, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // OFFER-UT-041
    [Theory]
    [InlineData("ACCEPT", JobOfferStatus.ACCEPTED)]
    [InlineData("NEGOTIATE", JobOfferStatus.NEGOTIATING)]
    [InlineData("DECLINE", JobOfferStatus.DECLINED)]
    public async Task Respond_NtdKhongCoEmail_KhongGuiEmail(string action, JobOfferStatus expected)
    {
        Seed();
        (await _context.Users.FindAsync(EmployerUserId))!.Email = "";
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(Respond(action), CancellationToken.None);

        OfferResponseEmailCall().Should().BeNull();
        (await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId)).Status.Should().Be(expected);
    }

    // OFFER-UT-046
    [Fact]
    public async Task Cancel_Admin_ThuHoiDuocThuMoiCongTyBatKy()
    {
        Seed();
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);

        var result = await CancelHandler().Handle(new CancelJobOfferCommand(OfferId), CancellationToken.None);

        result.Status.Should().Be(JobOfferStatus.CANCELLED);
        (await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId)).Status.Should().Be(JobOfferStatus.CANCELLED);
    }

    // OFFER-UT-051
    [Fact]
    public async Task Cancel_ThuMoiDangThuongLuong_ThuHoiDuoc()
    {
        Seed(JobOfferStatus.NEGOTIATING);
        _currentUser.UserId.Returns(EmployerUserId);

        await CancelHandler().Handle(new CancelJobOfferCommand(OfferId), CancellationToken.None);

        (await _context.JobOffers.AsNoTracking().SingleAsync(o => o.Id == OfferId)).Status.Should().Be(JobOfferStatus.CANCELLED);
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.INTERVIEW);
    }

    // OFFER-UT-053
    [Fact]
    public async Task GetById_Admin_XemDuocMoiThuMoi()
    {
        Seed();
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);

        var result = await new GetJobOfferByIdQueryHandler(_context, _currentUser).Handle(new GetJobOfferByIdQuery(OtherOfferId), CancellationToken.None);

        result.Id.Should().Be(OtherOfferId);
        result.CompanyName.Should().Be("Other Co");
    }

    // OFFER-UT-054
    [Fact]
    public async Task GetById_KhongTonTai_NemNotFound()
    {
        Seed();
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => new GetJobOfferByIdQueryHandler(_context, _currentUser).Handle(new GetJobOfferByIdQuery(999), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("OFFER_NOT_FOUND");
    }

    // OFFER-UT-061
    [Fact]
    public async Task GetByEmployer_NtdKhongThuocCongTy_ChiThayThuMoiMinhTao()
    {
        Seed();
        var freelancerUser = new User { Id = 400, Email = "free@hr.vn", FullName = "Freelancer" };
        var freelancer = new Employer { Id = 40, UserId = 400, CompanyId = null, User = freelancerUser };
        _context.AddRange(freelancerUser, freelancer);
        _context.JobOffers.Add(new JobOffer
        {
            Id = 3, ApplicationId = 50, JobId = 5, CandidateId = CandidateUserId, CreatedByEmployerId = 40,
            PositionTitle = "Freelance offer", BasicSalary = 10_000_000,
            StartDate = DateTime.Now.AddDays(30), ExpiryDate = DateTime.Now.AddDays(7), Status = JobOfferStatus.CANCELLED,
        });
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(400);

        var result = await new GetJobOffersByEmployerQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByEmployerQuery(), CancellationToken.None);

        result.Should().ContainSingle().Which.Id.Should().Be(3);
    }

    // OFFER-UT-062 [BUG-OFFER-04]
    [Fact]
    public async Task GetByEmployer_AdminKhongPhaiSuperAdmin_ThayTatCa()
    {
        Seed();
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);
        _currentUser.IsSuperAdmin.Returns(false);

        var result = await new GetJobOffersByEmployerQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByEmployerQuery(), CancellationToken.None);

        result.Select(o => o.Id).Should().BeEquivalentTo(new[] { OfferId, OtherOfferId });
    }

    // OFFER-UT-065
    [Fact]
    public async Task GetByCandidate_NhieuThuMoi_MoiNhatTruoc()
    {
        Seed(JobOfferStatus.CANCELLED);
        _context.JobOffers.Add(new JobOffer
        {
            Id = 3, ApplicationId = 50, JobId = 5, CandidateId = CandidateUserId, CreatedByEmployerId = 10,
            PositionTitle = "Senior .NET Developer (mới)", BasicSalary = 32_000_000,
            StartDate = DateTime.Now.AddDays(30), ExpiryDate = DateTime.Now.AddDays(7), CreatedAt = DateTime.Now.AddHours(1),
        });
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await new GetJobOffersByCandidateQueryHandler(_context, _currentUser)
            .Handle(new GetJobOffersByCandidateQuery(), CancellationToken.None);

        result.Select(o => o.Id).Should().Equal(3, OfferId);
    }
}
