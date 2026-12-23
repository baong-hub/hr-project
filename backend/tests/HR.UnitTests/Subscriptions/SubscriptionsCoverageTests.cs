using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Settings;
using HR.Application.Subscriptions.Commands.CreateCheckout;
using HR.Application.Subscriptions.Commands.HandlePaymentWebhook;
using HR.Application.Subscriptions.Dtos;
using HR.Application.Subscriptions.Queries.GetCurrentSubscription;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Rules;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Subscriptions;

/// <summary>
/// Kiểm thử tạo đơn thanh toán, xem gói hiện tại và các nhánh còn lại của webhook thanh toán
/// (nguồn secret, chữ ký, mã đơn, số tiền, gia hạn, chống replay, email xác nhận).
/// </summary>
public class SubscriptionsCoverageTests : IDisposable
{
    private const string Secret = "bi_mat_webhook_123";
    private const int CompanyId = 7;
    private const int EmployerUserId = 70;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;

    public SubscriptionsCoverageTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(options);
        _currentUser = Substitute.For<ICurrentUserService>();
        _currentUser.UserId.Returns(EmployerUserId);
        _configuration = Substitute.For<IConfiguration>();
        _configuration["Payment:WebhookSecret"].Returns(Secret);
        _emailService = Substitute.For<IEmailService>();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void SeedEmployer(string companyName = "Công ty Bảy", int? companyId = CompanyId, bool seedCompany = true,
        string email = "ntd@bay.vn", DateTime? employerDeletedAt = null)
    {
        _context.Roles.Add(new Role { Id = 1, Name = "NTD" });
        _context.Users.Add(new User { Id = EmployerUserId, Username = "ntd", Email = email, RoleId = 1 });
        if (seedCompany) _context.Companies.Add(new Company { Id = CompanyId, Name = companyName });
        _context.Employers.Add(new Employer { Id = 1, UserId = EmployerUserId, CompanyId = companyId, DeletedAt = employerDeletedAt });
        _context.SaveChanges();
    }

    // ===================== CreateCheckoutCommandHandler =====================

    private Task<CheckoutResultDto> Checkout(SubscriptionPlan plan, int months) =>
        new CreateCheckoutCommandHandler(_context, _currentUser, _configuration)
            .Handle(new CreateCheckoutCommand(new CreateCheckoutRequest { Plan = plan, Months = months }), CancellationToken.None);

    [Fact]
    public async Task CreateCheckout_KhongPhaiNhaTuyenDung_NemCompanyRequired()
    {
        var act = () => Checkout(SubscriptionPlan.PRO, 1);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("COMPANY_REQUIRED");
    }

    [Fact]
    public async Task CreateCheckout_NhaTuyenDungDaBiXoa_NemCompanyRequired()
    {
        SeedEmployer(employerDeletedAt: DateTime.Now.AddDays(-1));

        var act = () => Checkout(SubscriptionPlan.PRO, 1);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("COMPANY_REQUIRED");
    }

    [Fact]
    public async Task CreateCheckout_ChuaLienKetCongTy_NemCompanyRequired()
    {
        SeedEmployer(companyId: null);

        var act = () => Checkout(SubscriptionPlan.PRO, 1);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("COMPANY_REQUIRED");
    }

    [Fact]
    public async Task CreateCheckout_CongTyKhongTonTai_NemCompanyRequired()
    {
        SeedEmployer(seedCompany: false);

        var act = () => Checkout(SubscriptionPlan.PRO, 1);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("COMPANY_REQUIRED");
    }

    [Theory]
    [InlineData(SubscriptionPlan.FREE)]
    [InlineData((SubscriptionPlan)99)]
    public async Task CreateCheckout_GoiMienPhiHoacKhongHopLe_NemInvalidPlan(SubscriptionPlan plan)
    {
        SeedEmployer();

        var act = () => Checkout(plan, 1);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_PLAN");
    }

    [Theory]
    [InlineData(SubscriptionPlan.PRO, 1, 1, 1_990_000)]
    [InlineData(SubscriptionPlan.PRO, 12, 12, 19_104_000)]        // từ 12 tháng giảm 20%
    [InlineData(SubscriptionPlan.BUSINESS, 0, 1, 4_990_000)]      // số tháng < 1 bị chặn về 1
    [InlineData(SubscriptionPlan.ENTERPRISE, -5, 1, 9_990_000)]
    [InlineData(SubscriptionPlan.PRO, 30, 24, 38_208_000)]        // số tháng > 24 bị chặn về 24
    public async Task CreateCheckout_HopLe_TinhTienTheoSoThangDaChan(SubscriptionPlan plan, int months, int expectedMonths, long expectedAmount)
    {
        SeedEmployer();

        var result = await Checkout(plan, months);

        result.Months.Should().Be(expectedMonths);
        result.AmountVnd.Should().Be(expectedAmount);
        result.AmountVnd.Should().Be(SubscriptionPlanCatalog.TotalPrice(plan, expectedMonths));
        result.OrderId.Should().MatchRegex($"^HR_SUB_{CompanyId}_\\d+_{plan}(_[0-9a-f]{{8}})?$");
        result.QrCodeUrl.Should().StartWith("https://img.vietqr.io/image/970422-0888999999-compact2.png?amount=" + expectedAmount)
            .And.Contain("addInfo=" + Uri.EscapeDataString(result.OrderId))
            .And.Contain("accountName=HR%20RECRUITMENT%20PORTAL");
        result.ExpireAt.Should().BeCloseTo(DateTime.Now.AddMinutes(30), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task CreateCheckout_KhongTraVeChuKyWebhook_KhongLoThongTinBiMat()
    {
        SeedEmployer();

        var result = await Checkout(SubscriptionPlan.PRO, 1);

        // Chữ ký/secret chỉ cổng thanh toán được biết; nếu lộ ra client có thể tự kích hoạt gói
        result.PaymentUrl.Should().NotContain(Secret);
        result.QrCodeUrl.Should().NotContain(Secret);
        result.PaymentUrl.Should().NotContainEquivalentOf("signature");
    }

    [Theory]
    [InlineData("https://hr.vn/", null, "https://hr.vn/pricing?orderId=")]
    [InlineData(null, "https://fe.hr.vn", "https://fe.hr.vn/pricing?orderId=")]
    [InlineData(null, null, "http://localhost:5173/pricing?orderId=")]
    public async Task CreateCheckout_DuongDanThanhToan_UuTienCauHinhFrontend(string? baseUrl, string? frontendUrl, string expectedPrefix)
    {
        _configuration["Frontend:BaseUrl"].Returns(baseUrl);
        _configuration["FRONTEND_URL"].Returns(frontendUrl);
        SeedEmployer();

        var result = await Checkout(SubscriptionPlan.PRO, 1);

        result.PaymentUrl.Should().Be(expectedPrefix + result.OrderId);
    }

    [Theory]
    [InlineData("Công ty Bảy")]
    [InlineData("Tập đoàn công nghệ thông tin và truyền thông rất dài")]
    public async Task CreateCheckout_NoiDungChuyenKhoan_ToiDa50KyTu(string companyName)
    {
        var full = "Thanh toan goi PRO cong ty " + companyName;
        var expected = full.Length > 50 ? full[..50] : full;
        SeedEmployer(companyName);

        var result = await Checkout(SubscriptionPlan.PRO, 1);

        result.Description.Should().Be(expected);
        result.Description.Length.Should().BeLessOrEqualTo(50);
    }

    [Fact]
    public async Task CreateCheckout_DonVuaTao_WebhookChapNhanVaKichHoatDungSoThang()
    {
        // Mã đơn và số tiền do checkout sinh ra phải được webhook hiểu đúng (cùng công thức giá)
        SeedEmployer();
        var checkout = await Checkout(SubscriptionPlan.BUSINESS, 12);

        var ok = await Webhook(new PaymentWebhookRequest { OrderId = checkout.OrderId, Amount = checkout.AmountVnd, Status = "PAID" }, Secret);

        ok.Should().BeTrue();
        var sub = await _context.CompanySubscriptions.SingleAsync(s => s.CompanyId == CompanyId);
        sub.PlanName.Should().Be(SubscriptionPlan.BUSINESS);
        sub.EndDate.Should().BeCloseTo(DateTime.Now.AddMonths(12), TimeSpan.FromMinutes(1));
        sub.LastPaymentOrderId.Should().Be(checkout.OrderId);
    }

    [Fact]
    public async Task CreateCheckout_HaiDonLienTiepCungGiay_MaDonKhacNhau()
    {
        SeedEmployer();

        var first = await Checkout(SubscriptionPlan.PRO, 1);
        var second = await Checkout(SubscriptionPlan.PRO, 1);

        first.OrderId.Should().NotBe(second.OrderId);
    }

    // ===================== GetCurrentSubscriptionQueryHandler =====================

    private Task<CompanySubscriptionStatusDto> Current() =>
        new GetCurrentSubscriptionQueryHandler(_context, _currentUser).Handle(new GetCurrentSubscriptionQuery(), CancellationToken.None);

    [Fact]
    public async Task GetCurrentSubscription_KhongPhaiNhaTuyenDung_NemNotFound()
    {
        var act = Current;

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("EMPLOYER_NOT_FOUND");
    }

    [Fact]
    public async Task GetCurrentSubscription_ChuaLienKetCongTy_NemCompanyRequired()
    {
        SeedEmployer(companyId: null);

        var act = Current;

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("COMPANY_REQUIRED");
    }

    [Fact]
    public async Task GetCurrentSubscription_ChuaCoGoi_TuTaoGoiFreeMotNam()
    {
        SeedEmployer();

        var result = await Current();

        result.PlanName.Should().Be(SubscriptionPlan.FREE);
        result.CompanyId.Should().Be(CompanyId);
        result.CompanyName.Should().Be("Công ty Bảy");
        result.MaxJobs.Should().Be(SubscriptionPlanCatalog.Free.MaxJobs);
        result.MaxCvViews.Should().Be(SubscriptionPlanCatalog.Free.MaxCvViews);
        result.MaxRecruiters.Should().Be(SubscriptionPlanCatalog.Free.MaxRecruiters);
        result.AiScreening.Should().BeFalse();
        result.IsActive.Should().BeTrue();
        result.DaysRemaining.Should().BeInRange(363, 366);
        result.Id.Should().BeGreaterThan(0);

        var saved = await _context.CompanySubscriptions.SingleAsync();
        saved.PlanName.Should().Be(SubscriptionPlan.FREE);
        saved.EndDate.Should().BeCloseTo(DateTime.Now.AddYears(1), TimeSpan.FromMinutes(1));

        // Gọi lần 2 không tạo thêm gói
        await Current();
        (await _context.CompanySubscriptions.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task GetCurrentSubscription_GoiProConHan_DemTinDangMoVaLuotMoKhoaTrongThang()
    {
        SeedEmployer();
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.PRO, StartDate = DateTime.Today.AddDays(-5), EndDate = DateTime.Today.AddDays(10)
        });
        _context.Jobs.AddRange(
            new Job { Id = 1, CompanyId = CompanyId, Status = JobStatus.PUBLISHED },
            new Job { Id = 2, CompanyId = CompanyId, Status = JobStatus.PENDING_REVIEW },
            new Job { Id = 3, CompanyId = CompanyId, Status = JobStatus.PAUSED },
            new Job { Id = 4, CompanyId = CompanyId, Status = JobStatus.CLOSED },                              // đã đóng
            new Job { Id = 5, CompanyId = CompanyId, Status = JobStatus.PUBLISHED, DeletedAt = DateTime.Now }, // đã xóa
            new Job { Id = 6, CompanyId = 99, Status = JobStatus.PUBLISHED });                                 // công ty khác
        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _context.CandidateContactUnlocks.AddRange(
            new CandidateContactUnlock { CompanyId = CompanyId, CandidateId = 1, UnlockedByUserId = EmployerUserId, UnlockedAt = monthStart },
            new CandidateContactUnlock { CompanyId = CompanyId, CandidateId = 2, UnlockedByUserId = EmployerUserId, UnlockedAt = DateTime.Now },
            new CandidateContactUnlock { CompanyId = CompanyId, CandidateId = 3, UnlockedByUserId = EmployerUserId, UnlockedAt = monthStart.AddDays(-1) }, // tháng trước
            new CandidateContactUnlock { CompanyId = 99, CandidateId = 4, UnlockedByUserId = 1, UnlockedAt = DateTime.Now });
        _context.SaveChanges();

        var result = await Current();

        result.PlanName.Should().Be(SubscriptionPlan.PRO);
        result.MaxJobs.Should().Be(15);
        result.MaxCvViews.Should().Be(100);
        result.MaxRecruiters.Should().Be(5);
        result.AiScreening.Should().BeTrue();
        result.CurrentJobCount.Should().Be(3);
        result.CurrentCvViews.Should().Be(2);
        result.IsActive.Should().BeTrue();
        result.DaysRemaining.Should().BeInRange(9, 10);
    }

    [Fact]
    public async Task GetCurrentSubscription_GoiProDaHetHan_ApDungHanMucFreeVaKhongConHieuLuc()
    {
        SeedEmployer();
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.PRO, MaxJobs = 15, AiScreening = true,
            StartDate = DateTime.Today.AddMonths(-2), EndDate = DateTime.Today.AddDays(-1)
        });
        _context.SaveChanges();

        var result = await Current();

        result.PlanName.Should().Be(SubscriptionPlan.PRO);
        result.IsActive.Should().BeFalse();
        result.DaysRemaining.Should().Be(0);
        result.MaxJobs.Should().Be(SubscriptionPlanCatalog.Free.MaxJobs);
        result.AiScreening.Should().BeFalse();
    }

    [Fact]
    public async Task GetCurrentSubscription_HetHanCuoiNgayHomNay_VanConHieuLuc()
    {
        SeedEmployer();
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.BUSINESS, StartDate = DateTime.Today.AddMonths(-1), EndDate = DateTime.Today
        });
        _context.SaveChanges();

        var result = await Current();

        result.IsActive.Should().BeTrue();
        result.DaysRemaining.Should().Be(0);
        result.MaxJobs.Should().Be(50);
    }

    // SUB-UT-063 [BUG-SUB-02]
    [Fact]
    public async Task GetCurrentSubscription_CongTyDaAn_GoiNhieuLanKhongTaoThemGoi()
    {
        SeedEmployer();
        _context.Companies.Single(c => c.Id == CompanyId).DeletedAt = DateTime.Now;
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.PRO, StartDate = DateTime.Today.AddMonths(-1), EndDate = DateTime.Today.AddMonths(1)
        });
        _context.SaveChanges();

        for (var i = 0; i < 3; i++)
        {
            var result = await Current();
            result.PlanName.Should().Be(SubscriptionPlan.PRO, "trả gói hiện có, không tạo gói FREE mới");
        }

        (await _context.CompanySubscriptions.IgnoreQueryFilters().CountAsync(s => s.CompanyId == CompanyId)).Should().Be(1);
    }

    // ===================== HandlePaymentWebhookCommandHandler =====================

    private Task<bool> Webhook(PaymentWebhookRequest request, string? header = null, IConfiguration? config = null, IIntegrationSettings? settings = null) =>
        new HandlePaymentWebhookCommandHandler(_context, _emailService, config ?? _configuration,
                NullLogger<HandlePaymentWebhookCommandHandler>.Instance, settings)
            .Handle(new HandlePaymentWebhookCommand(request, header), CancellationToken.None);

    private static string Sign(string data, string secret = Secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(data))).ToLowerInvariant();
    }

    private void SeedCompany(int id = CompanyId) => _context.Companies.Add(new Company { Id = id, Name = "Công ty Bảy" });

    private static PaymentWebhookRequest Paid(string orderId = "HR_SUB_7_1000_PRO", decimal amount = 1_990_000, string status = "PAID") =>
        new() { OrderId = orderId, Amount = amount, Status = status };

    [Fact]
    public async Task HandlePaymentWebhook_SecretTrongCauHinhHeThong_UuTienHonFileCauHinh()
    {
        SeedCompany(); _context.SaveChanges();
        var settings = Substitute.For<IIntegrationSettings>();
        settings.GetAsync(SystemConfigKeys.PaymentWebhookSecret, Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns("secret_tu_db");

        // Secret của file cấu hình không còn hợp lệ khi đã nhập secret trên trang cấu hình
        var actOld = () => Webhook(Paid(), Secret, settings: settings);
        await actOld.Should().ThrowAsync<UnauthorizedException>();

        (await Webhook(Paid(), "  secret_tu_db  ", settings: settings)).Should().BeTrue();
    }

    [Fact]
    public async Task HandlePaymentWebhook_CauHinhHeThongTrong_DungSecretBienMoiTruong()
    {
        SeedCompany(); _context.SaveChanges();
        var settings = Substitute.For<IIntegrationSettings>();
        settings.GetAsync(default!, default, default).ReturnsForAnyArgs((string?)"  ");
        var config = Substitute.For<IConfiguration>();
        config["PAYMENT_WEBHOOK_SECRET"].Returns("secret_env");

        (await Webhook(Paid(), "secret_env", config, settings)).Should().BeTrue();
    }

    [Fact]
    public async Task HandlePaymentWebhook_ChuKySoTienDangThapPhan_DuocChapNhan()
    {
        SeedCompany(); _context.SaveChanges();
        var req = Paid(amount: 1_990_000.00m);
        req.Signature = Sign($"{req.OrderId}|{req.Amount}|{req.Status}").ToUpperInvariant();   // chữ hoa + định dạng số gốc

        (await Webhook(req)).Should().BeTrue();
    }

    [Fact]
    public async Task HandlePaymentWebhook_ChuKyKyBangSecretKhac_NemUnauthorized()
    {
        SeedCompany(); _context.SaveChanges();
        var req = Paid();
        req.Signature = Sign($"{req.OrderId}|{req.Amount:0}|{req.Status}", "secret_gia");

        var act = () => Webhook(req, "sai_secret");

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("INVALID_WEBHOOK_SIGNATURE");
        (await _context.CompanySubscriptions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task HandlePaymentWebhook_ChuKyDungNhungSuaSoTien_NemUnauthorized()
    {
        // Chữ ký ký cho 1.990.000 nhưng gửi kèm số tiền khác => chữ ký không khớp
        SeedCompany(); _context.SaveChanges();
        var req = Paid(orderId: "HR_SUB_7_1000_ENTERPRISE", amount: 9_990_000);
        req.Signature = Sign($"{req.OrderId}|1990000|{req.Status}");

        var act = () => Webhook(req);

        await act.Should().ThrowAsync<UnauthorizedException>();
    }

    [Theory]
    [InlineData("FAILED")]
    [InlineData("CANCELLED")]
    [InlineData("paid")]
    public async Task HandlePaymentWebhook_TrangThaiKhongPhaiDaThanhToan_TraFalseVaKhongKichHoat(string status)
    {
        SeedCompany(); _context.SaveChanges();

        var result = await Webhook(Paid(status: status), Secret);

        result.Should().BeFalse();
        (await _context.CompanySubscriptions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task HandlePaymentWebhook_TrangThaiSuccess_DuocKichHoat()
    {
        SeedCompany(); _context.SaveChanges();

        (await Webhook(Paid(status: "SUCCESS"), Secret)).Should().BeTrue();
        (await _context.CompanySubscriptions.SingleAsync()).PlanName.Should().Be(SubscriptionPlan.PRO);
    }

    [Theory]
    [InlineData("ABC")]
    [InlineData("HR_SUB_7_1000")]
    [InlineData("HR_SUB_x_1000_PRO")]
    [InlineData("HR_SUB_7_abc_PRO")]
    [InlineData("HR_SUB_7_1000_GOLD")]
    public async Task HandlePaymentWebhook_MaDonSaiDinhDang_NemInvalidOrderId(string orderId)
    {
        var act = () => Webhook(Paid(orderId: orderId), Secret);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_ORDER_ID");
    }

    [Theory]
    [InlineData("HR_SUB_7_1000_FREE", 0)]              // gói miễn phí không thanh toán
    [InlineData("HR_SUB_7_1000_99", 1_990_000)]        // mã gói dạng số không tồn tại
    [InlineData("HR_SUB_7_1000_PRO", 1_990_001)]       // lệch 1 đồng
    [InlineData("HR_SUB_7_1000_PRO", 3_000_000)]       // không ứng với số tháng nào
    [InlineData("HR_SUB_7_1000_PRO", -1_990_000)]
    public async Task HandlePaymentWebhook_SoTienKhongKhopGoi_NemInvalidPaymentAmount(string orderId, long amount)
    {
        SeedCompany(); _context.SaveChanges();

        var act = () => Webhook(Paid(orderId: orderId, amount: amount), Secret);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_PAYMENT_AMOUNT");
        (await _context.CompanySubscriptions.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandlePaymentWebhook_CongTyKhongTonTaiHoacDaXoa_NemNotFound(bool seedDeleted)
    {
        if (seedDeleted)
        {
            _context.Companies.Add(new Company { Id = CompanyId, Name = "Đã xóa", DeletedAt = DateTime.Now });
            _context.SaveChanges();
        }

        var act = () => Webhook(Paid(), Secret);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("COMPANY_NOT_FOUND");
    }

    [Fact]
    public async Task HandlePaymentWebhook_Tra12Thang_KichHoat12ThangVoiGiaGiam()
    {
        SeedCompany(); _context.SaveChanges();

        (await Webhook(Paid(orderId: "HR_SUB_7_1000_ENTERPRISE", amount: SubscriptionPlanCatalog.TotalPrice(SubscriptionPlan.ENTERPRISE, 12)), Secret))
            .Should().BeTrue();

        var sub = await _context.CompanySubscriptions.SingleAsync();
        sub.PlanName.Should().Be(SubscriptionPlan.ENTERPRISE);
        sub.MaxJobs.Should().Be(9999);
        sub.MaxCvViews.Should().Be(2500);
        sub.MaxRecruiters.Should().Be(50);
        sub.AiScreening.Should().BeTrue();
        sub.EndDate.Should().BeCloseTo(DateTime.Now.AddMonths(12), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task HandlePaymentWebhook_GoiConHan_GiaHanNoiTiepNgayHetHan()
    {
        SeedCompany();
        var currentEnd = DateTime.Now.AddDays(20);
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.FREE, StartDate = DateTime.Today, EndDate = currentEnd, LastPaymentOrderId = "HR_SUB_7_500_PRO"
        });
        _context.SaveChanges();

        (await Webhook(Paid(orderId: "HR_SUB_7_1000_BUSINESS", amount: 4_990_000), Secret)).Should().BeTrue();

        var sub = await _context.CompanySubscriptions.SingleAsync();
        sub.PlanName.Should().Be(SubscriptionPlan.BUSINESS);
        sub.MaxJobs.Should().Be(50);
        sub.AiScreening.Should().BeTrue();
        sub.EndDate.Should().Be(currentEnd.AddMonths(1));
        sub.LastPaymentOrderId.Should().Be("HR_SUB_7_1000_BUSINESS");
    }

    [Fact]
    public async Task HandlePaymentWebhook_GoiDaHetHan_TinhTuHomNay()
    {
        SeedCompany();
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.PRO, StartDate = DateTime.Today.AddMonths(-3), EndDate = DateTime.Today.AddMonths(-1)
        });
        _context.SaveChanges();

        (await Webhook(Paid(), Secret)).Should().BeTrue();

        (await _context.CompanySubscriptions.SingleAsync()).EndDate.Should().BeCloseTo(DateTime.Now.AddMonths(1), TimeSpan.FromMinutes(1));
    }

    [Theory]
    [InlineData("HR_SUB_7_1000_PRO")]   // cùng mã đơn
    public async Task HandlePaymentWebhook_DonDaXuLyHoacCuHon_BoQuaVaKhongGiaHan(string orderId)
    {
        SeedCompany();
        var end = DateTime.Now.AddDays(15);
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.PRO, StartDate = DateTime.Today, EndDate = end, LastPaymentOrderId = "HR_SUB_7_1000_PRO"
        });
        _context.SaveChanges();

        var result = await Webhook(Paid(orderId: orderId), Secret);

        result.Should().BeTrue();   // trả true để cổng thanh toán ngừng gửi lại
        (await _context.CompanySubscriptions.AsNoTracking().SingleAsync()).EndDate.Should().Be(end);
        _emailService.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task HandlePaymentWebhook_DonCuHonChuaTungXuLy_VanGiaHan()
    {
        SeedEmployer();
        await Webhook(Paid(orderId: "HR_SUB_7_1000_PRO"), Secret);
        var endAfterFirst = (await _context.CompanySubscriptions.AsNoTracking().SingleAsync()).EndDate;

        var result = await Webhook(Paid(orderId: "HR_SUB_7_999_PRO"), Secret);

        result.Should().BeTrue();
        var sub = await _context.CompanySubscriptions.AsNoTracking().SingleAsync();
        sub.EndDate.Should().BeCloseTo(endAfterFirst.AddMonths(1), TimeSpan.FromSeconds(5));
        await _emailService.Received(2).SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandlePaymentWebhook_DonCuDaXuLyGuiLaiSauDonMoi_KhongGiaHanLanHai()
    {
        SeedEmployer();
        await Webhook(Paid(orderId: "HR_SUB_7_999_PRO"), Secret);
        await Webhook(Paid(orderId: "HR_SUB_7_1000_PRO"), Secret);
        var endAfterTwo = (await _context.CompanySubscriptions.AsNoTracking().SingleAsync()).EndDate;

        var retry = await Webhook(Paid(orderId: "HR_SUB_7_999_PRO"), Secret);

        retry.Should().BeTrue();
        (await _context.CompanySubscriptions.AsNoTracking().SingleAsync()).EndDate.Should().Be(endAfterTwo);
        await _emailService.Received(2).SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandlePaymentWebhook_HaiDonKhacGoiCungGiay_GhiNhanCaHai()
    {
        SeedEmployer();
        await Webhook(Paid(orderId: "HR_SUB_7_1000_PRO"), Secret);
        var endAfterFirst = (await _context.CompanySubscriptions.AsNoTracking().SingleAsync()).EndDate;

        var second = await Webhook(Paid(orderId: "HR_SUB_7_1000_BUSINESS", amount: 4_990_000m), Secret);

        second.Should().BeTrue();
        var sub = await _context.CompanySubscriptions.AsNoTracking().SingleAsync();
        sub.PlanName.Should().Be(SubscriptionPlan.BUSINESS);
        sub.EndDate.Should().BeCloseTo(endAfterFirst.AddMonths(1), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HandlePaymentWebhook_MaDonCuKhongDungDinhDang_VanXuLyDonMoi()
    {
        SeedCompany();
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.FREE, StartDate = DateTime.Today, EndDate = DateTime.Today, LastPaymentOrderId = "MANUAL"
        });
        _context.SaveChanges();

        (await Webhook(Paid(), Secret)).Should().BeTrue();

        (await _context.CompanySubscriptions.SingleAsync()).LastPaymentOrderId.Should().Be("HR_SUB_7_1000_PRO");
    }

    [Fact]
    public async Task HandlePaymentWebhook_CoNhaTuyenDung_GuiEmailXacNhan()
    {
        SeedEmployer();

        (await Webhook(Paid(), Secret)).Should().BeTrue();

        await _emailService.Received(1).SendEmailAsync(
            "ntd@bay.vn",
            "[HR Portal] Xác nhận kích hoạt gói dịch vụ tuyển dụng",
            Arg.Is<string>(b => b.Contains("HR_SUB_7_1000_PRO") && b.Contains("PRO") && b.Contains("Công ty Bảy")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandlePaymentWebhook_KhongCoNhaTuyenDung_KhongGuiEmail()
    {
        SeedCompany(); _context.SaveChanges();

        (await Webhook(Paid(), Secret)).Should().BeTrue();

        _emailService.ReceivedCalls().Should().BeEmpty();
    }

    // SUB-UT-026
    [Fact]
    public async Task CreateCheckout_HopLe_QrChuaSoTienVaMaDonHetHan30Phut()
    {
        SeedEmployer();

        var result = await Checkout(SubscriptionPlan.PRO, 1);

        result.OrderId.Should().MatchRegex($"^HR_SUB_{CompanyId}_\\d+_PRO_[0-9a-f]{{8}}$");
        result.QrCodeUrl.Should().Contain("amount=1990000").And.Contain("addInfo=" + Uri.EscapeDataString(result.OrderId));
        result.ExpireAt.Should().BeCloseTo(DateTime.Now.AddMinutes(30), TimeSpan.FromMinutes(1));
    }

    // SUB-UT-037
    [Fact]
    public async Task HandlePaymentWebhook_ChuKyCoKhoangTrangDauCuoi_DuocChapNhan()
    {
        SeedCompany(); _context.SaveChanges();
        var req = Paid();
        req.Signature = "  " + Sign($"{req.OrderId}|{req.Amount:0}|{req.Status}") + " \t";

        (await Webhook(req)).Should().BeTrue();
        (await _context.CompanySubscriptions.SingleAsync()).PlanName.Should().Be(SubscriptionPlan.PRO);
    }

    // SUB-UT-050
    [Fact]
    public async Task HandlePaymentWebhook_DoiGoiKhiConHan_CapNhatHanMucTheoGoiMoi()
    {
        SeedCompany();
        var pro = SubscriptionPlanCatalog.Get(SubscriptionPlan.PRO);
        var currentEnd = DateTime.Now.AddDays(15);
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId, PlanName = SubscriptionPlan.PRO, MaxJobs = pro.MaxJobs, MaxCvViews = pro.MaxCvViews,
            MaxRecruiters = pro.MaxRecruiters, AiScreening = true, StartDate = DateTime.Today.AddDays(-15), EndDate = currentEnd
        });
        _context.SaveChanges();

        (await Webhook(Paid(orderId: "HR_SUB_7_2000_BUSINESS", amount: 4_990_000), Secret)).Should().BeTrue();

        var business = SubscriptionPlanCatalog.Get(SubscriptionPlan.BUSINESS);
        var sub = await _context.CompanySubscriptions.SingleAsync();
        sub.PlanName.Should().Be(SubscriptionPlan.BUSINESS);
        sub.MaxJobs.Should().Be(business.MaxJobs);
        sub.MaxCvViews.Should().Be(business.MaxCvViews);
        sub.MaxRecruiters.Should().Be(business.MaxRecruiters);
        sub.AiScreening.Should().Be(business.AiScreening);
        sub.EndDate.Should().Be(currentEnd.AddMonths(1));
    }

    // SUB-UT-062
    [Fact]
    public async Task GetCurrentSubscription_ChuaCoGoiGoiHaiLan_ChiTaoMotGoiFree()
    {
        SeedEmployer();

        var first = await Current();
        var second = await Current();

        (await _context.CompanySubscriptions.CountAsync()).Should().Be(1);
        second.Id.Should().Be(first.Id);
    }

    // SUB-UT-064
    [Fact]
    public async Task GetCurrentSubscription_NhaTuyenDungDaBiXoa_NemNotFound()
    {
        SeedEmployer(employerDeletedAt: DateTime.Now.AddDays(-1));

        var act = Current;

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("EMPLOYER_NOT_FOUND");
    }
}
