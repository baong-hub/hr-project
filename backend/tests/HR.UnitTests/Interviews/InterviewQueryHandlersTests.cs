using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Interviews;
using HR.Application.Interviews.Queries;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using NSubstitute;
using Xunit;
using static HR.UnitTests.Interviews.InterviewTestData;

namespace HR.UnitTests.Interviews;

public class InterviewQueryHandlersTests : IDisposable
{
    private readonly ApplicationDbContext _context = CreateContext();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public InterviewQueryHandlersTests()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private GetInterviewsQueryHandler ListHandler() => new(_context, _currentUser);

    // ───────────── GetInterviews: phạm vi dữ liệu ─────────────

    [Fact]
    public async Task GetInterviews_UngVien_ChiThayLichCuaMinh()
    {
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await ListHandler().Handle(new GetInterviewsQuery(), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(InterviewId);
        result.Meta.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetInterviews_Ntd_ChiThayLichCuaCongTyMinh()
    {
        _currentUser.UserId.Returns(OtherEmployerUserId);

        var result = await ListHandler().Handle(new GetInterviewsQuery(), CancellationToken.None);

        var item = result.Items.Should().ContainSingle().Subject;
        item.Id.Should().Be(OtherInterviewId);
        item.CompanyName.Should().Be("Other Co");
        item.EmployerName.Should().Be("Other HR");
    }

    [Fact]
    public async Task GetInterviews_NguoiKhongPhaiUngVienHayNtd_KhongThayGi()
    {
        _currentUser.UserId.Returns(StrangerUserId);

        var result = await ListHandler().Handle(new GetInterviewsQuery(), CancellationToken.None);

        result.Items.Should().BeEmpty();
        result.Meta.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetInterviews_SuperAdmin_ThayTatCa()
    {
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await ListHandler().Handle(new GetInterviewsQuery(), CancellationToken.None);

        result.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { InterviewId, OtherInterviewId });
    }

    // ───────────── GetInterviews: lọc, tìm kiếm, sắp xếp, phân trang ─────────────

    [Fact]
    public async Task GetInterviews_LocTheoTrangThai_KhongPhanBietHoaThuong()
    {
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await ListHandler().Handle(new GetInterviewsQuery(Status: "interview_scheduled"), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(OtherInterviewId);
    }

    [Theory]
    [InlineData("marketing", OtherInterviewId)]   // tên vị trí
    [InlineData("LE VAN", InterviewId)]          // tên ứng viên
    [InlineData("tran thi", InterviewId)]        // tên người phỏng vấn
    [InlineData(" other co ", OtherInterviewId)]  // tên công ty, có khoảng trắng thừa
    public async Task GetInterviews_TimKiem_KhopNhieuTruong(string search, int expectedId)
    {
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await ListHandler().Handle(new GetInterviewsQuery(Search: search), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(expectedId);
    }

    [Theory]
    [InlineData("startTime", new[] { InterviewId, OtherInterviewId })]
    [InlineData("-startTime", new[] { OtherInterviewId, InterviewId })]
    [InlineData("createdAt", new[] { InterviewId, OtherInterviewId })]
    [InlineData("-createdAt", new[] { OtherInterviewId, InterviewId })]
    [InlineData(null, new[] { OtherInterviewId, InterviewId })]
    public async Task GetInterviews_SapXep_DungThuTu(string? sort, int[] expectedOrder)
    {
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await ListHandler().Handle(new GetInterviewsQuery(Sort: sort), CancellationToken.None);

        result.Items.Select(i => i.Id).Should().Equal(expectedOrder);
    }

    [Fact]
    public async Task GetInterviews_PhanTrang_GioiHanThamSoKhongHopLe()
    {
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await ListHandler().Handle(new GetInterviewsQuery(Page: 0, PageSize: 1000), CancellationToken.None);

        result.Meta.Page.Should().Be(1);
        result.Meta.PageSize.Should().Be(100);
        result.Meta.Total.Should().Be(2);
    }

    [Fact]
    public async Task GetInterviews_Trang2KichThuoc1_TraVePhanTuThuHai()
    {
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await ListHandler().Handle(new GetInterviewsQuery(Page: 2, PageSize: 1, Sort: "startTime"), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(OtherInterviewId);
        result.Meta.TotalPages.Should().Be(2);
    }

    // ───────────── GetInterviewById ─────────────

    private GetInterviewByIdQueryHandler DetailHandler() => new(_context, _currentUser);

    [Fact]
    public async Task GetById_KhiKhongTonTai_TraVeNull()
    {
        _currentUser.IsAdmin.Returns(true);

        (await DetailHandler().Handle(new GetInterviewByIdQuery(12345), CancellationToken.None)).Should().BeNull();
    }

    [Theory]
    [InlineData(OtherCandidateUserId)]
    [InlineData(OtherEmployerUserId)]
    [InlineData(StrangerUserId)]
    public async Task GetById_NguoiKhongLienQuan_TraVeNull(int userId)
    {
        _currentUser.UserId.Returns(userId);

        (await DetailHandler().Handle(new GetInterviewByIdQuery(InterviewId), CancellationToken.None)).Should().BeNull();
    }

    [Theory]
    [InlineData(CandidateUserId)]
    [InlineData(EmployerUserId)]
    public async Task GetById_UngVienHoacNtdCuaCongTy_XemDuocChiTiet(int userId)
    {
        _currentUser.UserId.Returns(userId);

        var dto = await DetailHandler().Handle(new GetInterviewByIdQuery(InterviewId), CancellationToken.None);

        dto.Should().NotBeNull();
        dto!.JobTitle.Should().Be("Senior .NET Developer");
        dto.CandidateName.Should().Be("Le Van C");
        dto.CandidateEmail.Should().Be("candidate@example.com");
        dto.LocationOrLink.Should().Be("https://meet.example.com/abc");
        dto.EmployerName.Should().Be("Tran Thi HR");
    }

    [Fact]
    public async Task GetById_NguoiPhongVanKhongCoTen_DungTenCongTy()
    {
        var employerUser = await _context.Users.FindAsync(EmployerUserId);
        employerUser!.FullName = " ";
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        var dto = await DetailHandler().Handle(new GetInterviewByIdQuery(InterviewId), CancellationToken.None);

        dto!.EmployerName.Should().Be("VNG Tech");
    }

    // ───────────── GetInterviewEvaluations ─────────────

    private async Task SeedEvaluationsAsync()
    {
        _context.InterviewEvaluations.AddRange(
            new InterviewEvaluation { Id = 1, InterviewId = InterviewId, OverallScore = 6, Result = EvaluationResult.NEXT_ROUND, CreatedAt = DateTime.Now.AddDays(-1) },
            new InterviewEvaluation { Id = 2, InterviewId = InterviewId, OverallScore = 8.5m, Result = EvaluationResult.PASS, CreatedAt = DateTime.Now },
            new InterviewEvaluation { Id = 3, InterviewId = OtherInterviewId, OverallScore = 3, Result = EvaluationResult.FAIL, CreatedAt = DateTime.Now });
        await _context.SaveChangesAsync();
    }

    [Fact]
    public async Task GetEvaluations_NtdCuaCongTy_ThayDanhGiaMoiNhatTruoc()
    {
        await SeedEvaluationsAsync();
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await new GetInterviewEvaluationsQueryHandler(_context, _currentUser)
            .Handle(new GetInterviewEvaluationsQuery(InterviewId), CancellationToken.None);

        result.Select(e => e.Id).Should().Equal(2, 1);
        result[0].Result.Should().Be("PASS");
    }

    [Theory]
    [InlineData(CandidateUserId)]       // ứng viên không được xem đánh giá nội bộ
    [InlineData(OtherEmployerUserId)]   // NTD công ty khác
    public async Task GetEvaluations_KhongPhaiNtdCuaCongTy_TraVeRong(int userId)
    {
        await SeedEvaluationsAsync();
        _currentUser.UserId.Returns(userId);

        var result = await new GetInterviewEvaluationsQueryHandler(_context, _currentUser)
            .Handle(new GetInterviewEvaluationsQuery(InterviewId), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetEvaluations_KhiLichKhongTonTai_TraVeRong()
    {
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await new GetInterviewEvaluationsQueryHandler(_context, _currentUser)
            .Handle(new GetInterviewEvaluationsQuery(12345), CancellationToken.None);

        result.Should().BeEmpty();
    }

    // ───────────── GetInterviewCalendarSync (.ics + Google Calendar) ─────────────

    private GetInterviewCalendarSyncHandler CalendarHandler(IUrlSigner? signer = null)
    {
        signer ??= Substitute.For<IUrlSigner>();
        return new GetInterviewCalendarSyncHandler(_context, _currentUser, signer);
    }

    [Fact]
    public async Task CalendarSync_KhiKhongTonTai_TraVeNull()
    {
        _currentUser.IsAdmin.Returns(true);

        (await CalendarHandler().Handle(new GetInterviewCalendarSyncQuery(12345), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task CalendarSync_NguoiKhongLienQuanKhongCoToken_TraVeNull()
    {
        _currentUser.UserId.Returns(StrangerUserId);

        (await CalendarHandler().Handle(new GetInterviewCalendarSyncQuery(InterviewId), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task CalendarSync_CoTokenKySo_KhongCanDangNhapVanLayDuoc()
    {
        _currentUser.UserId.Returns(0);

        var result = await CalendarHandler().Handle(new GetInterviewCalendarSyncQuery(InterviewId, AuthorizedByToken: true), CancellationToken.None);

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task CalendarSync_UngVien_SinhFileIcsVaLinkGoogleCalendarDung()
    {
        _currentUser.UserId.Returns(CandidateUserId);
        var signer = Substitute.For<IUrlSigner>();
        signer.Sign(GetInterviewCalendarSyncHandler.IcsLinkPurpose, InterviewId).Returns("signed-token");
        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        var expectedStart = interview.StartTime.ToUniversalTime().ToString("yyyyMMdd\\THHmmss\\Z");

        var result = await CalendarHandler(signer).Handle(new GetInterviewCalendarSyncQuery(InterviewId), CancellationToken.None);

        result!.Title.Should().Be("[Phỏng vấn] Senior .NET Developer - VNG Tech");
        result.FileName.Should().Be($"Lich_phong_van_{InterviewId}.ics");
        result.IcsUrl.Should().Be($"/api/v1/interviews/{InterviewId}/calendar.ics?token=signed-token");
        result.IcsContent.Should().StartWith("BEGIN:VCALENDAR")
            .And.Contain($"DTSTART:{expectedStart}")
            .And.Contain("LOCATION:https://meet.example.com/abc")
            .And.Contain("TRIGGER:-PT30M")
            .And.Contain("END:VCALENDAR");
        result.GoogleCalendarUrl.Should().StartWith("https://calendar.google.com/calendar/render?action=TEMPLATE")
            .And.Contain($"&dates={expectedStart}/");
    }

    [Fact]
    public async Task CalendarSync_GioKetThucKhongHopLe_TuDatThoiLuong1Gio()
    {
        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.EndTime = interview.StartTime.AddMinutes(-30);
        interview.LocationOrLink = null;
        await _context.SaveChangesAsync();
        _currentUser.IsAdmin.Returns(true);
        var expectedEnd = interview.StartTime.ToUniversalTime().AddHours(1).ToString("yyyyMMdd\\THHmmss\\Z");

        var result = await CalendarHandler().Handle(new GetInterviewCalendarSyncQuery(InterviewId), CancellationToken.None);

        result!.IcsContent.Should().Contain($"DTEND:{expectedEnd}").And.Contain("LOCATION:Trực tuyến");
    }

    // INT-UT-059
    [Fact]
    public async Task GetById_Admin_XemDuocMoiLich()
    {
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);

        var dto = await DetailHandler().Handle(new GetInterviewByIdQuery(OtherInterviewId), CancellationToken.None);

        dto.Should().NotBeNull();
        dto!.Id.Should().Be(OtherInterviewId);
        dto.CompanyName.Should().Be("Other Co");
    }

    // INT-UT-063
    [Fact]
    public async Task GetEvaluations_Admin_ThayDanhGia()
    {
        await SeedEvaluationsAsync();
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);

        var result = await new GetInterviewEvaluationsQueryHandler(_context, _currentUser)
            .Handle(new GetInterviewEvaluationsQuery(InterviewId), CancellationToken.None);

        result.Select(e => e.Id).Should().Equal(2, 1);
    }

    // INT-UT-069
    [Theory]
    [InlineData(true, false)]  // Admin
    [InlineData(false, true)]  // có token ký số
    public async Task CalendarSync_LichDaXoaMem_TraVeNull(bool isAdmin, bool byToken)
    {
        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.DeletedAt = DateTime.Now;
        await _context.SaveChangesAsync();
        _currentUser.IsAdmin.Returns(isAdmin);
        _currentUser.UserId.Returns(isAdmin ? StrangerUserId : 0);

        var result = await CalendarHandler().Handle(new GetInterviewCalendarSyncQuery(InterviewId, byToken), CancellationToken.None);

        result.Should().BeNull();
    }

    // INT-UT-070
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CalendarSync_KhongCoDiaDiem_DungTrucTuyen(string location)
    {
        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.LocationOrLink = location;
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await CalendarHandler().Handle(new GetInterviewCalendarSyncQuery(InterviewId), CancellationToken.None);

        result!.IcsContent.Should().Contain("LOCATION:Trực tuyến");
        result.GoogleCalendarUrl.Should().EndWith($"&location={Uri.EscapeDataString("Trực tuyến")}");
    }
}
