using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.JobOffers.Commands.CreateJobOffer;
using HR.Application.JobOffers.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.JobOffers;

/// <summary>
/// Các nhánh của <see cref="CreateJobOfferCommandHandler"/>.
/// Dữ liệu: công ty 1 "VNG Tech" (NTD user 100, employer 10), công ty 2 (NTD user 300, employer 30);
/// ứng viên 200 có đơn 50 vào tin 5 (công ty 1, EmployerId 10).
/// </summary>
public class CreateJobOfferHandlerTests : IDisposable
{
    private const int EmployerUserId = 100;
    private const int OtherEmployerUserId = 300;
    private const int CandidateUserId = 200;
    private const int ApplicationId = 50;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();
    private readonly IZaloZnsService _zaloZnsService = Substitute.For<IZaloZnsService>();

    public CreateJobOfferHandlerTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString(), o => o.EnableNullChecks(false)) // cho phép Company.Name = null (OFFER-UT-018)
            .Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void Seed(
        ApplicationStatus applicationStatus = ApplicationStatus.INTERVIEW,
        string email = "candidate@example.com",
        string? phone = null,
        string phoneNumber = "",
        string? companyName = "VNG Tech",
        string? office = null)
    {
        var company = new Company { Id = 1, Name = companyName! };
        var otherCompany = new Company { Id = 2, Name = "Other Co" };
        var employerUser = new User { Id = EmployerUserId, Email = "hr@vng.vn", FullName = "HR VNG" };
        var otherEmployerUser = new User { Id = OtherEmployerUserId, Email = "hr@other.vn", FullName = "HR Other" };
        var candidateUser = new User { Id = CandidateUserId, Email = email, FullName = "Le Van C", Phone = phone, PhoneNumber = phoneNumber };
        var employer = new Employer { Id = 10, UserId = EmployerUserId, CompanyId = 1 };
        var otherEmployer = new Employer { Id = 30, UserId = OtherEmployerUserId, CompanyId = 2 };
        var candidate = new Candidate { Id = CandidateUserId, FullName = "Le Van C", User = candidateUser };
        var job = new Job { Id = 5, CompanyId = 1, EmployerId = 10, Title = "Senior .NET Developer", City = "Hà Nội", Office = office };
        var application = new ApplicationEntity { Id = ApplicationId, JobId = 5, CandidateId = CandidateUserId, Status = applicationStatus, Job = job, Candidate = candidate };

        _context.AddRange(company, otherCompany, employerUser, otherEmployerUser, candidateUser, employer, otherEmployer, candidate, job, application);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    private CreateJobOfferCommandHandler Handler() =>
        new(_context, _currentUser, _emailService, _notificationSender, _zaloZnsService);

    private static CreateJobOfferRequest ValidRequest() => new()
    {
        ApplicationId = ApplicationId,
        PositionTitle = "Senior .NET Developer",
        BasicSalary = 30_000_000,
        Allowance = 2_000_000,
        SalaryType = OfferSalaryType.GROSS,
        Currency = "VND",
        StartDate = DateTime.Today.AddDays(14),
        ExpiryDate = DateTime.Now.AddDays(7),
    };

    private Task<JobOfferDto> Create(CreateJobOfferRequest request) =>
        Handler().Handle(new CreateJobOfferCommand(request), CancellationToken.None);

    private object?[]? DetailedEmailCall() => _emailService.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IEmailService.SendDetailedOfferLetterEmailAsync))
        .Select(c => c.GetArguments())
        .SingleOrDefault();

    private object?[]? ZnsCall() => _zaloZnsService.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IZaloZnsService.SendOfferIssuedZnsAsync))
        .Select(c => c.GetArguments())
        .SingleOrDefault();

    // OFFER-UT-002
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Create_LuongCoBanKhongDuong_NemInvalidSalary(int salary)
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.BasicSalary = salary;

        var act = () => Create(request);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_SALARY");
        (await _context.JobOffers.CountAsync()).Should().Be(0);
        (await _context.Applications.AsNoTracking().SingleAsync()).Status.Should().Be(ApplicationStatus.INTERVIEW);
    }

    // OFFER-UT-003
    [Theory]
    [InlineData(1)]
    [InlineData(60 * 24)]
    public async Task Create_HanPhanHoiKhongOTuongLai_NemInvalidExpiryDate(int minutesAgo)
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.ExpiryDate = DateTime.Now.AddMinutes(-minutesAgo);

        var act = () => Create(request);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_EXPIRY_DATE");
    }

    // OFFER-UT-004
    [Fact]
    public async Task Create_NgayBatDauTrongQuaKhu_NemInvalidStartDate()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.StartDate = DateTime.Today.AddDays(-1);

        var act = () => Create(request);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_START_DATE");
    }

    // OFFER-UT-005 [BUG-OFFER-02]
    [Fact]
    public async Task Create_NgayBatDauLaHomNay_TaoThanhCong()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.StartDate = DateTime.Today;

        var result = await Create(request);

        result.Status.Should().Be(JobOfferStatus.PENDING);
        result.StartDate.Should().Be(DateTime.Today);
        (await _context.JobOffers.CountAsync()).Should().Be(1);
    }

    // OFFER-UT-007
    [Fact]
    public async Task Create_DonKhongTonTai_NemApplicationNotFound()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.ApplicationId = 999;

        var act = () => Create(request);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("APPLICATION_NOT_FOUND");
    }

    // OFFER-UT-008
    [Theory]
    [InlineData(OtherEmployerUserId)]
    [InlineData(CandidateUserId)]
    public async Task Create_NtdCongTyKhacHoacUngVien_NemApplicationNotFound(int userId)
    {
        Seed();
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(false);

        var act = () => Create(ValidRequest());

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("APPLICATION_NOT_FOUND");
        (await _context.JobOffers.CountAsync()).Should().Be(0);
        _notificationSender.ReceivedCalls().Should().BeEmpty();
    }

    // OFFER-UT-009
    [Fact]
    public async Task Create_AdminKhongPhaiNtd_GhiNhanChoNtdSoHuuTin()
    {
        Seed();
        _currentUser.UserId.Returns(1);
        _currentUser.IsAdmin.Returns(true);

        await Create(ValidRequest());

        (await _context.JobOffers.SingleAsync()).CreatedByEmployerId.Should().Be(10);
    }

    // OFFER-UT-010
    [Theory]
    [InlineData(ApplicationStatus.HIRED)]
    [InlineData(ApplicationStatus.REJECTED)]
    [InlineData(ApplicationStatus.WITHDRAWN)]
    public async Task Create_DonODaKetThuc_NemApplicationStatusFinal(ApplicationStatus status)
    {
        Seed(status);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => Create(ValidRequest());

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("APPLICATION_STATUS_FINAL");
        (await _context.JobOffers.CountAsync()).Should().Be(0);
    }

    // OFFER-UT-011
    [Fact]
    public async Task Create_DonDangOfferCoThuMoiCu_HuyThuMoiCuVaTaoMoi()
    {
        Seed(ApplicationStatus.OFFER);
        JobOffer Old(int id, JobOfferStatus status) => new()
        {
            Id = id, ApplicationId = ApplicationId, JobId = 5, CandidateId = CandidateUserId, CreatedByEmployerId = 10,
            PositionTitle = "Old", BasicSalary = 20_000_000, StartDate = DateTime.Today.AddDays(10),
            ExpiryDate = DateTime.Now.AddDays(3), Status = status,
        };
        _context.JobOffers.AddRange(Old(1, JobOfferStatus.PENDING), Old(2, JobOfferStatus.NEGOTIATING), Old(3, JobOfferStatus.DECLINED));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await Create(ValidRequest());

        var offers = await _context.JobOffers.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Status);
        offers[1].Should().Be(JobOfferStatus.CANCELLED);
        offers[2].Should().Be(JobOfferStatus.CANCELLED);
        offers[3].Should().Be(JobOfferStatus.DECLINED);
        offers[result.Id].Should().Be(JobOfferStatus.PENDING);
        (await _context.Applications.AsNoTracking().SingleAsync()).Status.Should().Be(ApplicationStatus.OFFER);
    }

    // OFFER-UT-012
    [Fact]
    public async Task Create_ThieuThongTinTuyChon_DungGiaTriMacDinh()
    {
        Seed(office: null);
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.PositionTitle = "  ";
        request.WorkLocation = null;
        request.WorkingHours = null;
        request.Currency = "";
        request.ProbationPeriodMonths = 0;
        request.ProbationSalaryPercentage = 0;

        await Create(request);

        var offer = await _context.JobOffers.SingleAsync();
        offer.PositionTitle.Should().Be("Senior .NET Developer");
        offer.WorkLocation.Should().Be("Hà Nội");
        offer.WorkingHours.Should().Be("Thứ 2 - Thứ 6: 08:30 - 17:30");
        offer.Currency.Should().Be("VND");
        offer.ProbationPeriodMonths.Should().Be(2);
        offer.ProbationSalaryPercentage.Should().Be(85);
    }

    // OFFER-UT-013
    [Fact]
    public async Task Create_CoGiaTriCoKhoangTrang_TrimTruocKhiLuu()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.PositionTitle = "  Dev  ";
        request.DepartmentName = "  Kỹ thuật ";
        request.Benefits = " BHXH ";
        request.SpecialTerms = " NDA ";
        request.Notes = " Ghi chú ";
        request.OfferLetterFileUrl = "/uploads/offers/Offer_x.pdf";
        request.OfferLetterFileName = " offer.pdf ";

        await Create(request);

        var offer = await _context.JobOffers.SingleAsync();
        offer.PositionTitle.Should().Be("Dev");
        offer.DepartmentName.Should().Be("Kỹ thuật");
        offer.Benefits.Should().Be("BHXH");
        offer.SpecialTerms.Should().Be("NDA");
        offer.Notes.Should().Be("Ghi chú");
        offer.IssuedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(30));
        offer.OfferLetterFileUrl.Should().Be("/uploads/offers/Offer_x.pdf");
        offer.OfferLetterFileName.Should().Be(" offer.pdf ");
    }

    // OFFER-UT-014
    [Fact]
    public async Task Create_CoCandidateEmail_GuiEmailToiDiaChiTrongRequest()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.CandidateEmail = " other@mail.vn ";

        var result = await Create(request);

        var args = DetailedEmailCall();
        args.Should().NotBeNull();
        args![0].Should().Be("other@mail.vn");
        args[4].Should().Be(result.Id);
    }

    // OFFER-UT-015
    [Fact]
    public async Task Create_KhongCoCandidateEmail_GuiEmailTaiKhoanUngVien()
    {
        Seed();
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();
        request.CandidateEmail = null;

        await Create(request);

        DetailedEmailCall()![0].Should().Be("candidate@example.com");
    }

    // OFFER-UT-016
    [Fact]
    public async Task Create_UngVienKhongCoEmailVaSoDienThoai_KhongGuiEmailVaZns()
    {
        Seed(email: "", phone: null, phoneNumber: "");
        _currentUser.UserId.Returns(EmployerUserId);

        await Create(ValidRequest());

        DetailedEmailCall().Should().BeNull();
        ZnsCall().Should().BeNull();
        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateUserId, Arg.Any<string>(), Arg.Any<string>(), NotificationType.OFFER_RECEIVED, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // OFFER-UT-017
    [Theory]
    [InlineData("0901000001", "", "0901000001")]
    [InlineData(null, "0902000002", "0902000002")]
    public async Task Create_UngVienCoSoDienThoai_GuiZnsVoiTongThuNhap(string? phone, string phoneNumber, string expectedPhone)
    {
        Seed(phone: phone, phoneNumber: phoneNumber);
        _currentUser.UserId.Returns(EmployerUserId);
        var request = ValidRequest();

        await Create(request);

        var args = ZnsCall();
        args.Should().NotBeNull();
        args![0].Should().Be(expectedPhone);
        args[1].Should().Be("Le Van C");
        args[2].Should().Be("Senior .NET Developer");
        args[3].Should().Be("VNG Tech");
        args[4].Should().Be(request.ExpiryDate);
        args[5].Should().Be(32_000_000m);
    }

    // OFFER-UT-018
    [Fact]
    public async Task Create_CongTyKhongCoTen_DungTenMacDinhTrongThongBao()
    {
        Seed(companyName: null); // công ty không có tên: dùng tên mặc định
        _currentUser.UserId.Returns(1);
        _currentUser.IsAdmin.Returns(true);

        await Create(ValidRequest());

        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateUserId, Arg.Any<string>(), Arg.Is<string>(c => c.Contains("Công ty tuyển dụng")),
            NotificationType.OFFER_RECEIVED, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
