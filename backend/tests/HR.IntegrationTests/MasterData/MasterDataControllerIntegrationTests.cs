using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.MasterData;

/// <summary>
/// /api/v1/master-data. master_data_categories là dữ liệu tham chiếu (không bị ResetDatabaseAsync xoá, có sẵn dữ liệu seed),
/// nên test chỉ dùng các Type bắt đầu bằng <see cref="TypePrefix"/> và tự dọn chúng + cache "masterdata" ở đầu mỗi test.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class MasterDataControllerIntegrationTests : IAsyncLifetime
{
    private const int AdminId = 750;
    private const int EmployerUserId = 751;
    private const int CandidateId = 752;
    private const string TypePrefix = "ITMD_";
    private const string Skill = TypePrefix + "SKILL";
    private const string Level = TypePrefix + "LEVEL";

    private readonly HrApiFactory _factory;

    public MasterDataControllerIntegrationTests(HrApiFactory factory) => _factory = factory;

    public sealed record MdItem(int Id, string Type, string Code, string Name, string? Description, int SortOrder, bool IsActive);

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            db.MasterDataCategories.RemoveRange(await db.MasterDataCategories.Where(m => m.Type.StartsWith(TypePrefix)).ToListAsync());
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "admin750@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Công ty MD");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, 751, 100);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateId);
        });
        await ClearCacheAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.MasterDataCategories.RemoveRange(await db.MasterDataCategories.Where(m => m.Type.StartsWith(TypePrefix)).ToListAsync());
            await db.SaveChangesAsync();
        });
        await ClearCacheAsync();
    }

    private Task ClearCacheAsync() => _factory.Services.GetRequiredService<ICacheService>().RemoveByPrefixAsync("masterdata");

    private Task<int> SeedAsync(string type, string code, int sort = 0, bool deleted = false) => _factory.WithDbAsync(async db =>
    {
        var item = new MasterDataCategory
        {
            Type = type, Code = code, Name = code + " name", SortOrder = sort, IsActive = true,
            DeletedAt = deleted ? DateTime.Now : null
        };
        db.MasterDataCategories.Add(item);
        await db.SaveChangesAsync();
        return item.Id;
    });

    private Task<int> CountAsync(string type, string? code = null) => _factory.WithDbAsync(db =>
        db.MasterDataCategories.CountAsync(m => m.Type == type && (code == null || m.Code == code) && m.DeletedAt == null));

    private Task<HttpClient> Admin() => _factory.CreateClientForUserAsync(AdminId);

    private static async Task<T> DataAsync<T>(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<T>>();
        body!.Success.Should().BeTrue();
        return body.Data!;
    }

    private static async Task ShouldBeNotFoundAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("NOT_FOUND");
    }

    // ------------------------------------------------------------------ GET /master-data

    // MD-IT-001
    [Fact]
    public async Task GetAll_Admin_BoMucDaXoaVaSapXepTheoTypeSortOrder()
    {
        var react = await SeedAsync(Skill, "REACT", sort: 2);
        var senior = await SeedAsync(Level, "SENIOR", sort: 1);
        await SeedAsync(Skill, "OLD", sort: 0, deleted: true);

        var items = await DataAsync<List<MdItem>>(await (await Admin()).GetAsync("/api/v1/master-data"));

        items.Where(i => i.Type.StartsWith(TypePrefix)).Select(i => i.Id).Should().Equal(senior, react);
        items.Should().NotContain(i => i.Code == "OLD" && i.Type == Skill);
    }

    // MD-IT-002
    [Fact]
    public async Task GetAll_LocTheoType_ChiTraDungLoai()
    {
        await SeedAsync(Skill, "REACT", sort: 2);
        await SeedAsync(Skill, "DOTNET", sort: 1);
        await SeedAsync(Level, "SENIOR");

        var items = await DataAsync<List<MdItem>>(await (await Admin()).GetAsync($"/api/v1/master-data?type={Skill}"));

        items.Select(i => i.Code).Should().Equal("DOTNET", "REACT");
        items.Should().OnlyContain(i => i.Type == Skill);
    }

    // MD-IT-003, MD-IT-007, MD-IT-014
    [Theory]
    [InlineData("GET", "/api/v1/master-data")]
    [InlineData("GET", "/api/v1/master-data/types")]
    [InlineData("POST", "/api/v1/master-data")]
    public async Task MasterData_ChuaDangNhap_TraVe401(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "POST") request.Content = JsonContent.Create(new { type = Skill, code = "GO", name = "Go" });

        var response = await _factory.CreateAnonymousClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CountAsync(Skill)).Should().Be(0);
    }

    // MD-IT-004, MD-IT-006, MD-IT-011, MD-IT-013, MD-IT-019, MD-IT-022
    [Theory]
    [InlineData(EmployerUserId, "GET", "")]
    [InlineData(CandidateId, "GET", "/types")]
    [InlineData(EmployerUserId, "GET", "/{id}")]
    [InlineData(EmployerUserId, "POST", "")]
    [InlineData(CandidateId, "PUT", "/{id}")]
    [InlineData(EmployerUserId, "DELETE", "/{id}")]
    public async Task MasterData_KhongCoQuyen_TraVe403VaDbKhongDoi(int userId, string method, string path)
    {
        var id = await SeedAsync(Skill, "REACT");
        var client = await _factory.CreateClientForUserAsync(userId);
        var request = new HttpRequestMessage(new HttpMethod(method), "/api/v1/master-data" + path.Replace("{id}", id.ToString()));
        if (method is "POST" or "PUT") request.Content = JsonContent.Create(new { type = Skill, code = "HACK", name = "Hack" });

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var rows = await _factory.WithDbAsync(db => db.MasterDataCategories.AsNoTracking().Where(m => m.Type == Skill).ToListAsync());
        rows.Should().ContainSingle().Which.Should().Match<MasterDataCategory>(m => m.Code == "REACT" && m.DeletedAt == null);
    }

    // ------------------------------------------------------------------ GET /master-data/types

    // MD-IT-005
    [Fact]
    public async Task GetTypes_Admin_TraLoaiKhongTrungTangDan()
    {
        await SeedAsync(Skill, "A");
        await SeedAsync(Skill, "B");
        await SeedAsync(Level, "C");
        await SeedAsync(TypePrefix + "ZDELETED", "D", deleted: true);

        var types = await DataAsync<List<string>>(await (await Admin()).GetAsync("/api/v1/master-data/types"));

        types.Where(t => t.StartsWith(TypePrefix)).Should().Equal(Level, Skill);
        types.Should().OnlyHaveUniqueItems();
    }

    // ------------------------------------------------------------------ GET /master-data/{id}

    // MD-IT-008
    [Fact]
    public async Task GetById_Admin_TraDungMuc()
    {
        var id = await SeedAsync(Skill, "REACT", sort: 4);

        var item = await DataAsync<MdItem>(await (await Admin()).GetAsync($"/api/v1/master-data/{id}"));

        item.Id.Should().Be(id);
        item.Type.Should().Be(Skill);
        item.Code.Should().Be("REACT");
        item.SortOrder.Should().Be(4);
    }

    // MD-IT-009
    [Fact]
    public async Task GetById_DaXoaHoacKhongTonTai_TraVe404()
    {
        var deletedId = await SeedAsync(Skill, "OLD", deleted: true);
        var admin = await Admin();

        await ShouldBeNotFoundAsync(await admin.GetAsync($"/api/v1/master-data/{deletedId}"));
        await ShouldBeNotFoundAsync(await admin.GetAsync("/api/v1/master-data/99999"));
    }

    // MD-IT-010
    [Fact]
    public async Task GetById_IdKhongPhaiSo_TraVe400()
    {
        var response = await (await Admin()).GetAsync("/api/v1/master-data/abc");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ------------------------------------------------------------------ POST /master-data

    // MD-IT-012
    [Fact]
    public async Task Create_Admin_LuuVaLamMoiCache()
    {
        var admin = await Admin();
        var before = await DataAsync<List<MdItem>>(await admin.GetAsync($"/api/v1/master-data?type={Skill}")); // ghi cache
        before.Should().BeEmpty();

        var created = await DataAsync<MdItem>(await admin.PostAsJsonAsync("/api/v1/master-data",
            new { type = Skill, code = "GO", name = "Go", isActive = false }));

        created.IsActive.Should().BeTrue();
        (await CountAsync(Skill, "GO")).Should().Be(1);
        var after = await DataAsync<List<MdItem>>(await admin.GetAsync($"/api/v1/master-data?type={Skill}"));
        after.Select(i => i.Code).Should().Equal("GO");
    }

    // MD-IT-015 [BUG-MD-01]
    [Fact]
    public async Task Create_ThieuTruongBatBuoc_TraVe400()
    {
        var before = await _factory.WithDbAsync(db => db.MasterDataCategories.CountAsync());
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/master-data", new { type = "", code = "", name = "" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("VALIDATION_FAILED");
        (await _factory.WithDbAsync(db => db.MasterDataCategories.CountAsync())).Should().Be(before);
    }

    // MD-IT-016 [BUG-MD-02]
    [Fact]
    public async Task Create_TrungCodeTrongType_TraVe409()
    {
        await SeedAsync(Skill, "GO");

        var response = await (await Admin()).PostAsJsonAsync("/api/v1/master-data", new { type = Skill, code = "GO", name = "Go 2" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("MASTER_DATA_CODE_DUPLICATED");
        (await CountAsync(Skill, "GO")).Should().Be(1);
    }

    // ------------------------------------------------------------------ PUT /master-data/{id}

    // MD-IT-017
    [Fact]
    public async Task Update_Admin_SuaVaAnMuc_DanhSachPhanAnhNgay()
    {
        var id = await SeedAsync(Skill, "GO");
        var admin = await Admin();
        await DataAsync<List<MdItem>>(await admin.GetAsync($"/api/v1/master-data?type={Skill}")); // ghi cache

        var updated = await DataAsync<MdItem>(await admin.PutAsJsonAsync($"/api/v1/master-data/{id}",
            new { type = Skill, code = "GO", name = "Golang", isActive = false }));

        updated.Name.Should().Be("Golang");
        var db = await _factory.WithDbAsync(d => d.MasterDataCategories.AsNoTracking().SingleAsync(m => m.Id == id));
        db.Name.Should().Be("Golang");
        db.IsActive.Should().BeFalse();
        var list = await DataAsync<List<MdItem>>(await admin.GetAsync($"/api/v1/master-data?type={Skill}"));
        list.Should().ContainSingle().Which.Should().Match<MdItem>(i => i.Name == "Golang" && !i.IsActive);
    }

    // MD-IT-018
    [Fact]
    public async Task Update_KhongTonTaiHoacDaXoa_TraVe404()
    {
        var deletedId = await SeedAsync(Skill, "OLD", deleted: true);
        var admin = await Admin();
        var body = new { type = Skill, code = "X", name = "X" };

        await ShouldBeNotFoundAsync(await admin.PutAsJsonAsync("/api/v1/master-data/99999", body));
        await ShouldBeNotFoundAsync(await admin.PutAsJsonAsync($"/api/v1/master-data/{deletedId}", body));
    }

    // ------------------------------------------------------------------ DELETE /master-data/{id}

    // MD-IT-020
    [Fact]
    public async Task Delete_Admin_XoaMemVaAnKhoiDanhSach()
    {
        var id = await SeedAsync(Skill, "GO");
        var admin = await Admin();
        await DataAsync<List<MdItem>>(await admin.GetAsync($"/api/v1/master-data?type={Skill}")); // ghi cache

        (await DataAsync<bool>(await admin.DeleteAsync($"/api/v1/master-data/{id}"))).Should().BeTrue();

        (await _factory.WithDbAsync(d => d.MasterDataCategories.AsNoTracking().SingleAsync(m => m.Id == id)))
            .DeletedAt.Should().NotBeNull();
        (await DataAsync<List<MdItem>>(await admin.GetAsync($"/api/v1/master-data?type={Skill}"))).Should().BeEmpty();
    }

    // MD-IT-021
    [Fact]
    public async Task Delete_LanHai_TraVe404()
    {
        var id = await SeedAsync(Skill, "GO");
        var admin = await Admin();
        (await admin.DeleteAsync($"/api/v1/master-data/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        await ShouldBeNotFoundAsync(await admin.DeleteAsync($"/api/v1/master-data/{id}"));
    }
}
