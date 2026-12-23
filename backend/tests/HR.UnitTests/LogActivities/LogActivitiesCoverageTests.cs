using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.LogActivities.Models;
using HR.Application.LogActivities.Queries.GetLogActivities;
using HR.Application.LogActivities.Queries.GetLogActivitiesReport;
using HR.Application.LogActivities.Queries.GetLogActivitiesStats;
using HR.Application.LogActivities.Queries.GetUserPresenceTimeline;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.LogActivities;

/// <summary>
/// Kiểm thử các truy vấn nhật ký hoạt động: lịch sử theo bản ghi, báo cáo phân trang, thống kê và dòng thời gian online.
/// </summary>
public class LogActivitiesCoverageTests : IDisposable
{
    private const int UserAn = 1, UserBinh = 2, UserNoName = 3;

    private readonly ApplicationDbContext _context;

    public LogActivitiesCoverageTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(options);

        _context.Roles.AddRange(new Role { Id = 1, Name = "Quản lý" });
        _context.Users.AddRange(
            new User { Id = UserAn, Username = "an", Email = "an@hr.vn", FullName = "Nguyễn An", RoleId = 1 },
            new User { Id = UserBinh, Username = "binh", Email = "binh@hr.vn", FullName = "Trần Bình", RoleId = 1 },
            new User { Id = UserNoName, Username = "khongten", Email = "kt@hr.vn", FullName = null, RoleId = 1 });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private LogActivity AddLog(string module, string action, int? entityId = null, int? userId = null,
        string? before = null, string? after = null, DateTime? createdAt = null)
    {
        var log = new LogActivity
        {
            ModuleName = module, Action = action, EntityId = entityId, UserId = userId,
            BeforeValue = before, AfterValue = after, CreatedAt = createdAt ?? DateTime.Now,
            IpAddress = "10.0.0.1", Device = "PC", OperatingSystem = "Windows", Browser = "Chrome"
        };
        _context.LogActivities.Add(log);
        // SaveChanges đồng bộ: giữ nguyên CreatedAt đã gán
        _context.SaveChanges();
        return log;
    }

    // ===================== GetLogActivitiesHandler =====================

    private Task<List<LogActivityDto>> GetHistory(string module, int entityId) =>
        new GetLogActivitiesHandler(_context)
            .Handle(new GetLogActivitiesQuery(module, entityId), CancellationToken.None)
            .ContinueWith(t => t.Result.Data!);

    [Fact]
    public async Task GetLogActivities_LocTheoModuleVaBanGhi_SapXepMoiNhatTruoc()
    {
        var t = new DateTime(2026, 12, 1, 8, 0, 0);
        AddLog("jobs", "CREATE", 5, UserAn, after: "{}", createdAt: t);
        AddLog("jobs", "DELETE", 5, UserBinh, createdAt: t.AddHours(2));
        AddLog("jobs", "VIEW", 6, UserAn, createdAt: t.AddHours(1));       // khác bản ghi
        AddLog("companies", "VIEW", 5, UserAn, createdAt: t.AddHours(1));  // khác module

        var result = await GetHistory("jobs", 5);

        result.Select(x => x.Action).Should().Equal("DELETE", "CREATE");
        result[0].CreatedBy.Should().Be("Trần Bình");
        result[0].Changes.Should().ContainSingle(c => c.Field == "Hành động" && c.OldValue == "Hiện hữu" && c.NewValue == "Đã xóa");
        result[1].Changes.Should().ContainSingle(c => c.Field == "Hành động" && c.OldValue == "" && c.NewValue == "Tạo mới dữ liệu");
        result[1].ModuleName.Should().Be("jobs");
        result[1].EntityId.Should().Be(5);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(UserNoName)]
    public async Task GetLogActivities_KhongCoNguoiThucHienHoacKhongCoTen_HienThiHeThong(int? userId)
    {
        AddLog("jobs", "VIEW", 1, userId);

        var result = await GetHistory("jobs", 1);

        result.Single().CreatedBy.Should().Be("Hệ thống");
        result.Single().Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLogActivities_CapNhat_LietKeTruongThayDoiVaBoQuaTruongHeThong()
    {
        AddLog("jobs", "UPDATE", 1, UserAn,
            before: "{\"Title\":\"Cũ\",\"Salary\":10,\"City\":\"HN\",\"UpdatedAt\":\"a\",\"UpdatedBy\":1}",
            after: "{\"Title\":\"Mới\",\"Salary\":10,\"City\":\"HN\",\"Openings\":3,\"UpdatedAt\":\"b\",\"UpdatedBy\":2,\"CreatedAt\":\"x\",\"CreatedBy\":9}");

        var log = (await GetHistory("jobs", 1)).Single();

        log.BeforeValue.Should().Contain("Cũ");
        log.AfterValue.Should().Contain("Mới");
        log.Changes.Should().BeEquivalentTo(new[]
        {
            new LogActivityChangeDto { Field = "Title", OldValue = "Cũ", NewValue = "Mới" },
            new LogActivityChangeDto { Field = "Openings", OldValue = "", NewValue = "3" }   // trường mới: giá trị cũ rỗng
        });
    }

    [Theory]
    [InlineData("{khong-phai-json", "{\"A\":1}")]   // JSON lỗi: bỏ qua, không ném lỗi
    [InlineData("null", "{\"A\":1}")]               // JSON null: không có gì để so sánh
    [InlineData("", "{\"A\":1}")]                   // thiếu giá trị trước
    [InlineData("{\"A\":1}", null)]                 // thiếu giá trị sau
    public async Task GetLogActivities_CapNhatDuLieuKhongHopLe_KhongCoThayDoi(string? before, string? after)
    {
        AddLog("jobs", "UPDATE", 1, UserAn, before, after);

        var log = (await GetHistory("jobs", 1)).Single();

        log.Changes.Should().BeEmpty();
    }

    // ===================== GetLogActivitiesReportQueryHandler =====================

    private async Task<HR.Application.Common.Models.PagedResult<LogActivityDto>> Report(GetLogActivitiesReportQuery query)
    {
        var response = await new GetLogActivitiesReportQueryHandler(_context).Handle(query, CancellationToken.None);
        response.Success.Should().BeTrue();
        return response.Data!;
    }

    [Fact]
    public async Task GetLogActivitiesReport_CacBoLoc_KetHopDung()
    {
        var t = new DateTime(2026, 12, 10, 9, 0, 0);
        AddLog("leads", "UPDATE", 1, UserAn, createdAt: t);
        AddLog("leads", "CREATE", 2, UserAn, createdAt: t.AddDays(1));
        AddLog("leads", "UPDATE", 3, UserBinh, createdAt: t.AddDays(2));
        AddLog("customers", "UPDATE", 4, UserAn, createdAt: t.AddDays(3));

        (await Report(new GetLogActivitiesReportQuery(ModuleName: "leads"))).Meta.Total.Should().Be(3);
        (await Report(new GetLogActivitiesReportQuery(Action: "UPDATE"))).Meta.Total.Should().Be(3);
        (await Report(new GetLogActivitiesReportQuery(UserId: UserBinh))).Items.Single().EntityId.Should().Be(3);
        (await Report(new GetLogActivitiesReportQuery(StartDate: t.AddDays(1), EndDate: t.AddDays(2)))).Items
            .Select(x => x.EntityId).Should().Equal(3, 2);
        (await Report(new GetLogActivitiesReportQuery(ModuleName: "leads", Action: "UPDATE", UserId: UserAn))).Items
            .Single().EntityId.Should().Be(1);
    }

    [Theory]
    [InlineData("NGUYỄN", new[] { 2, 1 })]   // tên người thực hiện, không phân biệt hoa thường
    [InlineData("KhachA", new[] { 1 })]      // nội dung trước khi sửa (phân biệt hoa thường)
    [InlineData("SauB", new[] { 2 })]        // nội dung sau khi sửa
    [InlineData("khongtimthay", new int[0])]
    public async Task GetLogActivitiesReport_TimKiem_TheoTenNguoiDungHoacNoiDung(string search, int[] expectedEntityIds)
    {
        var t = new DateTime(2026, 12, 10, 9, 0, 0);
        AddLog("leads", "UPDATE", 1, UserAn, before: "{\"FullName\":\"KhachA\"}", createdAt: t);
        AddLog("leads", "CREATE", 2, UserAn, after: "{\"FullName\":\"SauB\"}", createdAt: t.AddHours(1));
        AddLog("leads", "VIEW", 3, null, createdAt: t.AddHours(2));

        var result = await Report(new GetLogActivitiesReportQuery(Search: search));

        result.Items.Select(x => x.EntityId!.Value).Should().Equal(expectedEntityIds);
    }

    [Theory]
    [InlineData(0, 0, 1, 20, 5)]       // trang / cỡ trang không hợp lệ => mặc định
    [InlineData(-1, -5, 1, 20, 5)]
    [InlineData(2, 2, 2, 2, 2)]
    [InlineData(3, 2, 3, 2, 1)]
    [InlineData(1, 500, 1, 100, 5)]    // cỡ trang tối đa 100
    public async Task GetLogActivitiesReport_PhanTrang_ChuanHoaThamSo(int page, int pageSize, int expectedPage, int expectedPageSize, int expectedCount)
    {
        var t = new DateTime(2026, 12, 10, 9, 0, 0);
        for (var i = 1; i <= 5; i++) AddLog("auth", "LOGIN", null, UserAn, createdAt: t.AddMinutes(i));

        var result = await Report(new GetLogActivitiesReportQuery(Page: page, PageSize: pageSize));

        result.Meta.Page.Should().Be(expectedPage);
        result.Meta.PageSize.Should().Be(expectedPageSize);
        result.Meta.Total.Should().Be(5);
        result.Items.Should().HaveCount(expectedCount);
    }

    [Fact]
    public async Task GetLogActivitiesReport_TrangHai_BoQuaCacBanGhiTrangDau()
    {
        var t = new DateTime(2026, 12, 10, 9, 0, 0);
        for (var i = 1; i <= 5; i++) AddLog("auth", "LOGIN", i, UserAn, createdAt: t.AddMinutes(i));

        var result = await Report(new GetLogActivitiesReportQuery(Page: 2, PageSize: 2));

        // Mới nhất trước: trang 1 = 5,4; trang 2 = 3,2
        result.Items.Select(x => x.EntityId).Should().Equal(3, 2);
    }

    [Theory]
    [InlineData("leads", "{\"FullName\":\"Khách A\",\"LeadCode\":\"LD01\"}", "LD01", "Khách A")]
    [InlineData("customers", "{\"FullName\":\"Khách B\",\"CustomerCode\":\"KH01\"}", "KH01", "Khách B")]
    [InlineData("customers", "{\"ManagementCode\":\"QL01\"}", "QL01", "Bản ghi #7")]
    [InlineData("lead_tasks", "{\"TaskName\":\"Gọi điện\",\"TaskCode\":\"T01\"}", "T01", "Gọi điện")]
    [InlineData("jobs", "{khong-phai-json", null, "Bản ghi #7")]
    [InlineData("jobs", "[1,2]", null, "Bản ghi #7")]
    [InlineData("jobs", "null", null, "Bản ghi #7")]
    [InlineData("jobs", null, null, "Bản ghi #7")]
    public async Task GetLogActivitiesReport_TenVaMaBanGhi_LayTuDuLieuDaLuuHoacMacDinh(
        string module, string? before, string? expectedCode, string expectedName)
    {
        AddLog(module, "VIEW", 7, UserAn, before: before);

        var item = (await Report(new GetLogActivitiesReportQuery())).Items.Single();

        item.EntityCode.Should().Be(expectedCode);
        item.EntityName.Should().Be(expectedName);
    }

    [Fact]
    public async Task GetLogActivitiesReport_TenBanGhi_UuTienGiaTriTruocRoiDenGiaTriSau()
    {
        AddLog("leads", "CREATE", 8, UserAn, after: "{\"FullName\":\"Từ giá trị sau\"}");

        var item = (await Report(new GetLogActivitiesReportQuery())).Items.Single();

        item.EntityName.Should().Be("Từ giá trị sau");
    }

    [Fact]
    public async Task GetLogActivitiesReport_KhongCoEntityId_KhongCoTenBanGhiVaAnhXaThietBi()
    {
        AddLog("auth", "LOGIN", null, null);

        var item = (await Report(new GetLogActivitiesReportQuery())).Items.Single();

        item.EntityName.Should().BeNull();
        item.EntityCode.Should().BeNull();
        item.CreatedBy.Should().Be("Hệ thống");
        item.IpAddress.Should().Be("10.0.0.1");
        item.Device.Should().Be("PC");
        item.OperatingSystem.Should().Be("Windows");
        item.Browser.Should().Be("Chrome");
        item.Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLogActivitiesReport_CapNhat_DinhDangGiaTriTheoLoaiTruong()
    {
        const string before = "{\"care_staff_id\":1,\"assignee_id\":99,\"gender\":1,\"Note\":null,\"updated_at\":\"x\",\"is_active\":1,\"province_id\":5}";
        const string after = "{\"care_staff_id\":2,\"assignee_id\":98,\"gender\":2,\"Note\":\"ghi chú\",\"updated_at\":\"y\",\"is_active\":0,\"province_id\":6," +
                             "\"source_id\":1,\"referral_source_id\":1,\"occupation_id\":1,\"customer_group_id\":1,\"pipeline_stage_id\":1,\"Salary\":1000,\"Phone\":\"0909\"}";
        AddLog("leads", "UPDATE", 1, UserAn, before, after);

        var changes = (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes;

        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "care_staff_id", OldValue = "1 (Nguyễn An)", NewValue = "2 (Trần Bình)" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "assignee_id", OldValue = "99", NewValue = "98" });   // không có user => giữ số
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "gender", OldValue = "Nam", NewValue = "Nữ" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "Note", OldValue = "trống", NewValue = "ghi chú" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "province_id", OldValue = "5", NewValue = "6" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "source_id", OldValue = "trống", NewValue = "1" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "referral_source_id", OldValue = "trống", NewValue = "1" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "occupation_id", OldValue = "trống", NewValue = "1" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "customer_group_id", OldValue = "trống", NewValue = "1" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "pipeline_stage_id", OldValue = "trống", NewValue = "1" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "Salary", OldValue = "trống", NewValue = "1000" });
        changes.Should().ContainEquivalentOf(new LogActivityChangeDto { Field = "Phone", OldValue = "trống", NewValue = "0909" });
        changes.Should().NotContain(c => c.Field == "updated_at" || c.Field == "is_active");
        changes.Should().HaveCount(12);
    }

    [Fact]
    public async Task GetLogActivitiesReport_CapNhatGiaTriKhongDoi_KhongTinhLaThayDoi()
    {
        AddLog("leads", "UPDATE", 1, UserAn, "{\"gender\":3,\"A\":1}", "{\"gender\":3,\"A\":1}");

        (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{loi", "{\"A\":1}")]
    [InlineData("null", "{\"A\":1}")]
    public async Task GetLogActivitiesReport_CapNhatJsonKhongHopLe_KhongCoThayDoi(string before, string after)
    {
        AddLog("leads", "UPDATE", 1, UserAn, before, after);

        (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLogActivitiesReport_TaoMoi_LietKeTruongBanDauVaBoQuaTruongHeThong()
    {
        AddLog("leads", "CREATE", 1, UserAn,
            after: "{\"Id\":1,\"CreatedBy\":1,\"created_at\":\"x\",\"FullName\":\"Khách\",\"Email\":\"\",\"gender\":9,\"CareStaffId\":2}");

        var changes = (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes;

        changes.Select(c => (c.Field, c.NewValue)).Should().Equal(
            ("Hành động", "Tạo mới dữ liệu"),
            ("FullName", "Khách"),
            ("gender", "Khác"),
            ("CareStaffId", "2 (Trần Bình)"));
    }

    [Theory]
    [InlineData("{loi")]
    [InlineData("[1]")]
    [InlineData(null)]
    public async Task GetLogActivitiesReport_TaoMoiDuLieuKhongDocDuoc_ChiCoDongHanhDong(string? after)
    {
        AddLog("leads", "CREATE", 1, UserAn, after: after);

        var changes = (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes;

        changes.Should().ContainSingle().Which.NewValue.Should().Be("Tạo mới dữ liệu");
    }

    [Fact]
    public async Task GetLogActivitiesReport_Xoa_CoDongDaXoa()
    {
        AddLog("leads", "DELETE", 1, UserAn);

        var changes = (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes;

        changes.Should().ContainSingle().Which.Should().BeEquivalentTo(new LogActivityChangeDto { Field = "Hành động", OldValue = "Hiện hữu", NewValue = "Đã xóa" });
    }

    [Fact]
    public async Task GetLogActivitiesReport_TimKiem_LietKeDieuKienVaSoKetQua()
    {
        AddLog("leads", "SEARCH", null, UserAn, after: "{\"SearchConditions\":{\"Keyword\":\"abc\",\"Status\":\"NEW\"},\"TotalRecords\":12}");

        var changes = (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes;

        changes.Select(c => (c.Field, c.NewValue)).Should().Equal(
            ("Keyword", "abc"),
            ("Status", "NEW"),
            ("Số lượng kết quả", "12 bản ghi"));
    }

    [Theory]
    [InlineData("{\"SearchConditions\":\"chuoi\"}")]   // điều kiện không phải object, không có tổng
    [InlineData("{loi")]
    [InlineData(null)]
    public async Task GetLogActivitiesReport_TimKiemKhongCoDieuKienHopLe_KhongCoThayDoi(string? after)
    {
        AddLog("leads", "SEARCH", null, UserAn, after: after);

        (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes.Should().BeEmpty();
    }

    // ===================== GetLogActivitiesStatsQueryHandler =====================

    private async Task<LogActivitiesStatsDto> Stats(int days = 10, int? userId = null)
    {
        var response = await new GetLogActivitiesStatsQueryHandler(_context)
            .Handle(new GetLogActivitiesStatsQuery(days, userId), CancellationToken.None);
        return response.Data!;
    }

    [Fact]
    public async Task GetLogActivitiesStats_DemTheoNhomHanhDong_ChiTrongSoNgayYeuCau()
    {
        var today = DateTime.Today.AddHours(9);
        foreach (var action in new[] { "VIEW", "SEARCH", "LOGIN", "LOGOUT", "LOGIN_FAILED", "CREATE", "UPDATE", "MERGE", "DELETE", "EXPORT" })
        {
            AddLog("leads", action, null, UserAn, createdAt: today);
        }
        AddLog("leads", "CREATE", null, UserAn, createdAt: DateTime.Today.AddDays(-10));   // ngoài khoảng 10 ngày

        var stats = await Stats();

        stats.TotalCount.Should().Be(10);
        stats.ViewCount.Should().Be(5);
        stats.CreateCount.Should().Be(1);
        stats.UpdateCount.Should().Be(2);
        stats.DeleteCount.Should().Be(1);
    }

    [Fact]
    public async Task GetLogActivitiesStats_ThongKeTheoNguoiDung_SapXepTheoTongVaDungVaiTro()
    {
        _context.UserRoles.Add(new UserRole { UserId = UserBinh, RoleId = 1 });
        _context.SaveChanges();
        var now = DateTime.Today.AddHours(8);
        AddLog("leads", "CREATE", null, UserAn, createdAt: now);
        AddLog("leads", "UPDATE", null, UserBinh, createdAt: now);
        AddLog("leads", "DELETE", null, UserBinh, createdAt: now);
        AddLog("leads", "VIEW", null, UserBinh, createdAt: now);
        AddLog("auth", "LOGIN_FAILED", null, null, createdAt: now);

        var stats = await Stats();

        stats.UserStats.Select(u => u.UserId).Should().Equal(UserBinh, UserAn, null);
        var binh = stats.UserStats[0];
        binh.FullName.Should().Be("Trần Bình");
        binh.Email.Should().Be("binh@hr.vn");
        binh.RoleName.Should().Be("Quản lý");
        (binh.ViewCount, binh.CreateCount, binh.UpdateCount, binh.DeleteCount, binh.TotalCount).Should().Be((1, 0, 1, 1, 3));
        stats.UserStats[1].RoleName.Should().Be("Nhân viên");   // không có vai trò
        var system = stats.UserStats[2];
        system.FullName.Should().Be("Hệ thống");
        system.Email.Should().Be("system@his.vn");
        system.ViewCount.Should().Be(1);
    }

    [Fact]
    public async Task GetLogActivitiesStats_LocTheoNguoiDung_ChiDemLogCuaNguoiDo()
    {
        var now = DateTime.Today.AddHours(8);
        AddLog("leads", "CREATE", null, UserAn, createdAt: now);
        AddLog("leads", "CREATE", null, UserBinh, createdAt: now);

        var stats = await Stats(userId: UserAn);

        stats.TotalCount.Should().Be(1);
        stats.UserStats.Should().ContainSingle().Which.UserId.Should().Be(UserAn);
    }

    [Fact]
    public async Task GetLogActivitiesStats_XuHuongPhanHe_GomModuleVaChiaTheoNgay()
    {
        var today = DateTime.Today;
        AddLog("leads", "CREATE", null, UserAn, createdAt: today.AddHours(1));
        AddLog("leads", "VIEW", null, UserAn, createdAt: today.AddDays(-2).AddHours(1));
        AddLog("lead_tasks", "UPDATE", null, UserAn, createdAt: today.AddHours(2));
        AddLog("crm_task_types", "DELETE", null, UserAn, createdAt: today.AddHours(3));
        AddLog("setting_configs", "UPDATE", null, UserAn, createdAt: today.AddHours(3));
        AddLog("jobs", "UPDATE", null, UserAn, createdAt: today.AddHours(3));   // không thuộc phân hệ nào

        var stats = await Stats(days: 3);

        stats.SubsystemTrends.Select(s => s.ModuleName).Should().Equal("leads", "customers", "lead_tasks", "interaction_logs", "call_center", "auth");
        stats.SubsystemTrends.Should().OnlyContain(s => s.DailyTrend.Count == 3);

        var leads = stats.SubsystemTrends.Single(s => s.ModuleName == "leads");
        leads.SubsystemName.Should().Be("Cơ hội (Leads)");
        (leads.ViewCount, leads.CreateCount, leads.TotalCount).Should().Be((1, 1, 2));
        leads.DailyTrend.Should().Equal(1, 0, 1);   // ngày đầu khoảng = hôm kia, ngày cuối = hôm nay

        var tasks = stats.SubsystemTrends.Single(s => s.ModuleName == "lead_tasks");
        (tasks.UpdateCount, tasks.DeleteCount).Should().Be((1, 1));
        tasks.DailyTrend.Should().Equal(0, 0, 2);

        stats.SubsystemTrends.Single(s => s.ModuleName == "call_center").UpdateCount.Should().Be(1);
        stats.SubsystemTrends.Single(s => s.ModuleName == "customers").DailyTrend.Should().Equal(0, 0, 0);
    }

    // ===================== GetUserPresenceTimelineQueryHandler =====================

    private readonly IUserPresenceService _presence = Substitute.For<IUserPresenceService>();

    private async Task<UserPresenceTimelineDto> Timeline(GetUserPresenceTimelineQuery query)
    {
        var response = await new GetUserPresenceTimelineQueryHandler(_context, _presence).Handle(query, CancellationToken.None);
        return response.Data!;
    }

    [Fact]
    public async Task GetUserPresenceTimeline_TrangThai_OnlineTruocRoiTheoTenVaBoQuaNguoiBiKhoa()
    {
        _context.UserRoles.Add(new UserRole { UserId = UserBinh, RoleId = 1 });
        _context.Users.Add(new User { Id = 4, Username = "bikhoa", Email = "x@hr.vn", RoleId = 1, IsActive = false });
        _context.SaveChanges();
        _presence.GetAllOnlineUsersWithTabCount().Returns(new Dictionary<int, int> { [UserBinh] = 3 });

        var result = await Timeline(new GetUserPresenceTimelineQuery());

        result.UserStatuses.Select(u => u.UserId).Should().Equal(UserBinh, UserNoName, UserAn);   // "khongten" < "Nguyễn An" theo thứ tự chuỗi
        var binh = result.UserStatuses[0];
        binh.IsOnline.Should().BeTrue();
        binh.CurrentTabCount.Should().Be(3);
        binh.RoleName.Should().Be("Quản lý");
        binh.Email.Should().Be("binh@hr.vn");
        binh.AgentStatus.Should().Be("Offline");
        binh.DepartmentName.Should().Be("Chưa phân bộ phận");
        binh.DepartmentId.Should().Be(0);
        binh.Extension.Should().BeNull();
        binh.PauseReason.Should().BeNull();

        var noName = result.UserStatuses[1];
        noName.FullName.Should().Be("khongten");   // không có họ tên => dùng username
        noName.IsOnline.Should().BeFalse();
        noName.CurrentTabCount.Should().Be(0);
        noName.RoleName.Should().Be("Nhân viên");

        result.SelectedUserTimeline.Should().BeEmpty();
        result.HourlyMaxTabs.Should().BeEmpty();
        result.TotalOnlineHoursToday.Should().Be(0);
        _presence.DidNotReceiveWithAnyArgs().GetActiveTabCount(default);
    }

    [Fact]
    public async Task GetUserPresenceTimeline_NguoiDungDuocChon_TinhThoiLuongVaSoTabTheoGio()
    {
        _presence.GetAllOnlineUsersWithTabCount().Returns(new Dictionary<int, int>());
        var day = DateTime.Today.AddDays(-7);
        _context.UserPresenceLogs.AddRange(
            new UserPresenceLog { Id = 1, UserId = UserAn, LoginTime = day.AddHours(8.5), LogoutTime = day.AddHours(10.25), TabCount = 3 },
            new UserPresenceLog { Id = 2, UserId = UserAn, LoginTime = day.AddHours(9), LogoutTime = day.AddHours(9.5), TabCount = 5 },
            new UserPresenceLog { Id = 3, UserId = UserAn, LoginTime = day.AddHours(13), LogoutTime = day.AddHours(13.5), TabCount = 1 },
            new UserPresenceLog { Id = 4, UserId = UserAn, LoginTime = day.AddDays(-1).AddHours(9), LogoutTime = day.AddDays(-1).AddHours(10), TabCount = 9 },  // ngoài khoảng
            new UserPresenceLog { Id = 5, UserId = UserBinh, LoginTime = day.AddHours(9), LogoutTime = day.AddHours(10), TabCount = 9 });             // người khác
        _context.SaveChanges();

        var result = await Timeline(new GetUserPresenceTimelineQuery(UserAn, day, day));

        result.SelectedUserTimeline.Select(x => x.Id).Should().Equal(3, 2, 1);   // mới nhất trước
        result.SelectedUserTimeline.Single(x => x.Id == 1).DurationSeconds.Should().Be(6300);
        result.SelectedUserTimeline.Should().OnlyContain(x => x.CurrentTabCount == 0 && x.LogoutTime != null);
        result.TotalOnlineHoursToday.Should().Be(2.75);   // 1.75h + 0.5h + 0.5h

        result.HourlyMaxTabs.Should().HaveCount(24);
        result.HourlyMaxTabs[8].Should().Be(3);
        result.HourlyMaxTabs[9].Should().Be(5);    // lấy số tab lớn nhất trong giờ
        result.HourlyMaxTabs[10].Should().Be(3);
        result.HourlyMaxTabs[11].Should().Be(0);
        result.HourlyMaxTabs[13].Should().Be(1);
        _presence.DidNotReceiveWithAnyArgs().GetActiveTabCount(default);
    }

    [Fact]
    public async Task GetUserPresenceTimeline_PhienDangMoHomNay_LaySoTabHienTaiVaTinhDenBayGio()
    {
        _presence.GetAllOnlineUsersWithTabCount().Returns(new Dictionary<int, int> { [UserAn] = 2 });
        _presence.GetActiveTabCount(UserAn).Returns(2);
        var login = DateTime.Now.AddMinutes(-2);
        if (login.Date != DateTime.Today) login = DateTime.Today;   // tránh chạy đúng lúc qua ngày
        _context.UserPresenceLogs.Add(new UserPresenceLog { Id = 1, UserId = UserAn, LoginTime = login, LogoutTime = null, TabCount = 4 });
        _context.SaveChanges();

        // Không truyền ngày => mặc định hôm nay
        var result = await Timeline(new GetUserPresenceTimelineQuery(UserAn));

        var entry = result.SelectedUserTimeline.Should().ContainSingle().Subject;
        entry.LogoutTime.Should().BeNull();
        entry.CurrentTabCount.Should().Be(2);
        entry.DurationSeconds.Should().BeInRange(0, 600);
        result.HourlyMaxTabs[login.Hour].Should().Be(4);
        result.HourlyMaxTabs[DateTime.Now.Hour].Should().Be(4);
    }

    [Fact]
    public async Task GetUserPresenceTimeline_PhienChuaDongTrongNgayCu_SoTabTinhDenCuoiNgay()
    {
        _presence.GetAllOnlineUsersWithTabCount().Returns(new Dictionary<int, int>());
        var day = DateTime.Today.AddDays(-3);
        _context.UserPresenceLogs.Add(new UserPresenceLog { Id = 1, UserId = UserAn, LoginTime = day.AddHours(22), LogoutTime = null, TabCount = 2 });
        _context.SaveChanges();

        var result = await Timeline(new GetUserPresenceTimelineQuery(UserAn, day, day));

        // Biểu đồ theo giờ dừng ở cuối ngày được chọn (22h và 23h)
        result.HourlyMaxTabs[21].Should().Be(0);
        result.HourlyMaxTabs[22].Should().Be(2);
        result.HourlyMaxTabs[23].Should().Be(2);
        result.SelectedUserTimeline.Single().LogoutTime.Should().BeNull();
    }

    // LOG-UT-032 [BUG-LOG-01]
    [Fact]
    public async Task GetUserPresenceTimeline_PhienChuaDongTrongNgayCu_ThoiLuongTinhDenCuoiNgay()
    {
        _presence.GetAllOnlineUsersWithTabCount().Returns(new Dictionary<int, int>());
        var day = DateTime.Today.AddDays(-3);
        _context.UserPresenceLogs.Add(new UserPresenceLog { Id = 1, UserId = UserAn, LoginTime = day.AddHours(22), LogoutTime = null, TabCount = 1 });
        _context.SaveChanges();

        var result = await Timeline(new GetUserPresenceTimelineQuery(UserAn, day, day));

        // 22:00 → 23:59:59, không tính tới thời điểm hiện tại (3 ngày sau)
        result.SelectedUserTimeline.Single().DurationSeconds.Should().Be(7199);
        result.TotalOnlineHoursToday.Should().Be(2.0);
    }

    // ===================== Bổ sung (LOG-UT-005, 006, 022, 027, 033) =====================

    // LOG-UT-005
    [Fact]
    public async Task GetLogActivities_TaoMoiVaXoa_CoDongHanhDong()
    {
        var t = new DateTime(2026, 12, 1, 8, 0, 0);
        AddLog("jobs", "CREATE", 9, UserAn, after: "{\"Title\":\"A\"}", createdAt: t);
        AddLog("jobs", "DELETE", 9, UserAn, before: "{\"Title\":\"A\"}", createdAt: t.AddHours(1));

        var result = await GetHistory("jobs", 9);

        result.Single(x => x.Action == "CREATE").Changes.Should().BeEquivalentTo(new[]
        {
            new LogActivityChangeDto { Field = "Hành động", OldValue = "", NewValue = "Tạo mới dữ liệu" }
        });
        result.Single(x => x.Action == "DELETE").Changes.Should().BeEquivalentTo(new[]
        {
            new LogActivityChangeDto { Field = "Hành động", OldValue = "Hiện hữu", NewValue = "Đã xóa" }
        });
    }

    // LOG-UT-006
    [Fact]
    public async Task GetLogActivities_KhongCoLog_TraDanhSachRong()
    {
        AddLog("jobs", "VIEW", 1, UserAn);

        var response = await new GetLogActivitiesHandler(_context)
            .Handle(new GetLogActivitiesQuery("jobs", 999), CancellationToken.None);

        response.Success.Should().BeTrue();
        response.Data.Should().NotBeNull().And.BeEmpty();
    }

    // LOG-UT-022
    [Fact]
    public async Task GetLogActivitiesReport_GioiTinhKhongXacDinh_HienThiKhac()
    {
        AddLog("leads", "UPDATE", 1, UserAn, "{\"gender\":1}", "{\"gender\":9}");

        var changes = (await Report(new GetLogActivitiesReportQuery())).Items.Single().Changes;

        changes.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new LogActivityChangeDto { Field = "gender", OldValue = "Nam", NewValue = "Khác" });
    }

    // LOG-UT-027
    [Fact]
    public async Task GetLogActivitiesStats_KhongTruyenSoNgay_MacDinh10Ngay()
    {
        AddLog("leads", "CREATE", null, UserAn, createdAt: DateTime.Today.AddHours(1));
        AddLog("leads", "CREATE", null, UserAn, createdAt: DateTime.Today.AddDays(-9).AddHours(1));
        AddLog("leads", "CREATE", null, UserAn, createdAt: DateTime.Today.AddDays(-10).AddHours(1));

        var response = await new GetLogActivitiesStatsQueryHandler(_context)
            .Handle(new GetLogActivitiesStatsQuery(), CancellationToken.None);

        response.Data!.TotalCount.Should().Be(2);
        response.Data.CreateCount.Should().Be(2);
        response.Data.SubsystemTrends.Should().OnlyContain(s => s.DailyTrend.Count == 10);
        var leads = response.Data.SubsystemTrends.Single(s => s.ModuleName == "leads").DailyTrend;
        leads.First().Should().Be(1);   // cách 9 ngày = điểm đầu
        leads.Last().Should().Be(1);    // hôm nay = điểm cuối
    }

    // LOG-UT-033
    [Fact]
    public async Task GetUserPresenceTimeline_KhoangNhieuNgay_DenNgayTinhTronNgay()
    {
        _presence.GetAllOnlineUsersWithTabCount().Returns(new Dictionary<int, int>());
        var yesterday = DateTime.Today.AddDays(-1);
        _context.UserPresenceLogs.AddRange(
            new UserPresenceLog { Id = 1, UserId = UserAn, LoginTime = yesterday.AddHours(23.5), LogoutTime = yesterday.AddHours(23.75), TabCount = 1 },
            new UserPresenceLog { Id = 2, UserId = UserAn, LoginTime = DateTime.Today.AddMinutes(10), LogoutTime = DateTime.Today.AddMinutes(20), TabCount = 1 });
        _context.SaveChanges();

        var result = await Timeline(new GetUserPresenceTimelineQuery(UserAn, DateTime.Today.AddDays(-2), yesterday));

        result.SelectedUserTimeline.Select(x => x.Id).Should().Equal(1);
    }
}
