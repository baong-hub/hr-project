# 05 — Test Plan: Danh mục dùng chung (Master Data)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Danh mục dùng chung (đã có + chưa viết + ca code đang sai). Khi triển khai chỉ đổi ký hiệu cột TT, không sửa nội dung ca.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có 01–04; nguồn quy tắc là `.docs/modules/master_data/README.md` + code hiện tại. Test plan này là nguồn đặc tả hành vi.
> **Phạm vi code**: `backend/src/HR.Application/Sites/**` (`Queries/GetSites/GetSitesQuery.cs`); danh mục hành chính / ngành nghề `backend/src/HR.Domain/Reference/AdministrativeReference.cs` (+ `vn-provinces.json`, `job-categories.json`); entity `HR.Domain/Entities/MasterDataCategory.cs`, `Site.cs`; Controller `MasterDataController.cs`, `MetaController.cs`, `SitesController.cs`, `SitemapController.cs` (trong `backend/src/HR.API/Controllers`); FE `frontend/src/app/core/services/master-data.service.ts`, `frontend/src/app/features/master-data/services/master-data.service.ts`, `frontend/src/app/core/services/meta.service.ts`, trang `features/master-data/pages/MasterDataPage/MasterDataPage.tsx`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `MD` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | `GetSitesHandler`, `AdministrativeReference`; logic trong `MasterDataController`, `MetaController`, `SitemapController` (controller truy cập DbContext trực tiếp → test controller với `ApplicationDbContext` InMemory như `HR.UnitTests/Messages/MessagesControllerTests.cs`) | xUnit + FluentAssertions + NSubstitute + EF Core InMemory | ✅ |
| Integration (BE) | `/api/v1/master-data/*`, `/api/v1/meta/*`, `/api/v1/sites`, `/sitemap.xml` | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `master-data.service.ts` (2 file), `meta.service.ts` | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `MasterDataPage`, `UserFormModal` (danh sách chi nhánh) | Vitest + React Testing Library | 🟡 |
| E2E | Quản trị danh mục; trang công khai dùng danh mục tỉnh/ngành; sitemap | Thủ công theo mục 6 | ✅ (manual) |

**Mock thật dùng trong unit test**: `ApplicationDbContext` / `IApplicationDbContext` InMemory, `ICacheService` (GetAsync / SetAsync / RemoveByPrefixAsync), `IConfiguration` (Sitemap, dùng `ConfigurationBuilder().AddInMemoryCollection`).

**Coverage target**:
- `GetSitesHandler`, logic 4 controller: **100% line, ≥ 90% branch**.
- `AdministrativeReference`: ≥ 95% line (nhánh từ khoá ngành dài — mỗi nhóm từ khoá ≥ 1 ca; vòng so khớp một phần theo tên ngành chỉ cần 1 ca khớp + 1 ca không khớp).
- Integration: endpoint có phân quyền ≥ 1 happy + 2 error path; endpoint công khai (`/meta/*`, `/sitemap.xml`) ≥ 1 happy + 1 ca dữ liệu bị loại (không có error path theo quyền).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Đọc danh mục cần `master-data:view`; thêm / sửa / xoá cần lần lượt `master-data:create` / `:update` / `:delete` (mặc định chỉ Admin) | README §3–4; `MasterDataController.cs:23, 44, 66, 85, 105, 125` |
| [BR-02] | Xoá = xoá mềm (`DeletedAt`); mục đã xoá không xuất hiện ở danh sách / loại / chi tiết và không sửa / xoá lại được (`404 NOT_FOUND`) | README §3; `MasterDataController.cs:33, 55, 77, 109, 129-132` |
| [BR-03] | Lọc theo `type`; sắp xếp theo `Type` rồi `SortOrder`; `/types` trả các loại không trùng, tăng dần | README §3; `MasterDataController.cs:34-37, 54-59` |
| [BR-04] | Kết quả đọc được cache 1 giờ (tiền tố `masterdata`); mọi thêm / sửa / xoá xoá toàn bộ cache tiền tố đó | README §4; `MasterDataController.cs:26-38, 100, 120, 135` |
| [BR-05] | Mục mới luôn `IsActive = true`; sửa được đổi `IsActive` (ẩn / hiện) | README §2; `MasterDataController.cs:95, 117` |
| [BR-06] | `Type`, `Code`, `Name` bắt buộc; `Type`, `Code` ≤ 50 ký tự; `Name` ≤ 255; `Description` ≤ 500 | README §2 (BUG-MD-01) |
| [BR-07] | `Code` duy nhất trong cùng `Type` (giữa các mục chưa xoá) | README §2 (BUG-MD-02) |
| [BR-08] | Danh mục tỉnh (34 tỉnh/thành sau sáp nhập) và ngành (36 ngành) chuẩn lấy từ `AdministrativeReference`; mã cũ (HN, HCM, IT, SALES...) quy về mã chuẩn; so khớp tên không dấu, alias, tên cũ, chuỗi địa chỉ; từ khoá ngành khớp nguyên từ | `AdministrativeReference.cs:29-200` |
| [BR-09] | `/meta/provinces`, `/meta/industries` công khai, trả đủ danh mục chuẩn kèm số tin `PUBLISHED` còn hạn (gộp mã cũ) | `MetaController.cs:36-91` |
| [BR-10] | `/sites` chỉ cho người có `site:view` hoặc `user:view`; chỉ chi nhánh `IsActive`, sắp theo Id, kèm tên / mô tả công ty | `SitesController.cs:13`; `GetSitesQuery.cs:31-43` |
| [BR-11] | Sitemap công khai (`/sitemap.xml`, `/api/v1/sitemap.xml`): 10 trang tĩnh + ≤ 1000 tin PUBLISHED còn hạn chưa xoá + ≤ 500 công ty đã xác minh chưa xoá + ≤ 500 bài viết đã xuất bản chưa xoá; base URL lấy `Frontend:BaseUrl` → `App:FrontendUrl` → mặc định, bỏ `/` cuối | `SitemapController.cs:19-104` |

### 2.2 Độ phủ hiện tại (coverlet, 2026-12-17)

| Lớp | Line % (unit + integration) | Line % (chỉ unit) | Ghi chú |
|-----|------|------|---------|
| `GetSitesHandler` | 100% | 0% | Chỉ chạy qua ma trận RBAC integration |
| `SitesController` | 100% | — | |
| `AdministrativeReference` | 78.7% | — | Thiếu Canonical*/Legacy*/Normalize, nhiều nhóm từ khoá ngành, so khớp chuỗi địa chỉ |
| `MasterDataCategory` (entity) | 83.3% | — | |
| `MasterDataController` | 0% | — | Chưa có test nào |
| `MetaController` | 0% | — | Chưa có test nào |
| `SitemapController` | 0% | — | Chưa có test nào |

Khoảng trống: toàn bộ `MasterDataController`, `MetaController`, `SitemapController`; unit test `GetSitesHandler`; FE chưa có spec nào.

---

## 3. Unit Tests (Backend)

### 3.1 `GetSitesHandler`

**File đề xuất**: `HR.UnitTests/Sites/GetSitesHandlerTests.cs`  **Phụ thuộc mock**: `ApplicationDbContext` InMemory

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MD-UT-001` | `Handle_ChiLayChiNhanhDangHoatDong_SapXepTheoId` | 3 Site (Id 3 active, Id 1 active, Id 2 `IsActive = false`) | `Success = true`; `Data` = [1, 3] đúng thứ tự | [BR-10] | ✅ `HR.UnitTests/Sites/GetSitesHandlerTests.cs::Handle_ChiLayChiNhanhDangHoatDong_SapXepTheoId` |
| `MD-UT-002` | `Handle_AnhXaDayDuThongTinVaCongTy` | Site có Code, Name, Address, RegisteredName; Company Name/Description | `SiteDto` đúng mọi trường, `CompanyName`/`CompanyDesc` lấy từ Company | [BR-10] | ✅ `HR.UnitTests/Sites/GetSitesHandlerTests.cs::Handle_AnhXaDayDuThongTinVaCongTy` |
| `MD-UT-003` | `Handle_KhongCoChiNhanh_TraDanhSachRong` | DB trống | `Success = true`, `Data` rỗng (không null) | [BR-10] | ✅ `HR.UnitTests/Sites/GetSitesHandlerTests.cs::Handle_KhongCoChiNhanh_TraDanhSachRong` |

### 3.2 `AdministrativeReference`

**File**: `HR.UnitTests/Jobs/AdministrativeReferenceTests.cs` (ca mới thêm cùng file)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MD-UT-004` | `HR.UnitTests/Jobs/AdministrativeReferenceTests.cs::MatchProvince_KnownNamesAndLegacyMergedNames_ShouldReturnCorrectCode` | InlineData: "Bình Dương", "TP.HCM", "Sài Gòn", "Bà Rịa - Vũng Tàu" → `ho-chi-minh`; "Hải Dương" → `hai-phong`; "Nam Định" → `ninh-binh`; "Ha Noi"/"Hà Nội" → `ha-noi`; "Đà Nẵng"/"Quảng Nam" → `da-nang`; "Kiên Giang" → `an-giang` | Đúng mã chuẩn | [BR-08] | ✅ |
| `MD-UT-005` | `HR.UnitTests/Jobs/AdministrativeReferenceTests.cs::MatchProvince_UnmatchedOrInvalid_ShouldReturnNull` | "Tokyo", "California", "UnknownCity12345", "", "   ", null | `null` | [BR-08] | ✅ |
| `MD-UT-006` | `HR.UnitTests/Jobs/AdministrativeReferenceTests.cs::Provinces_ShouldContainExactly34ProvincesAndCities` | Đọc `Provinces` | Đúng 34 mục | [BR-08] | ✅ |
| `MD-UT-007` | `HR.UnitTests/Jobs/AdministrativeReferenceTests.cs::Categories_ShouldContain36Categories` | Đọc `Categories` | Đúng 36 mục | [BR-08] | ✅ |
| `MD-UT-008` | `HR.UnitTests/Jobs/AdministrativeReferenceTests.cs::MatchCategory_CommonSynonyms_ShouldReturnCorrectCategoryCode` | "IT / Phần mềm", "Kế toán - Kiểm toán", "Sales / Bán hàng", "Tuyển dụng & HR" | Mã ngành chuẩn tương ứng | [BR-08] | ✅ |
| `MD-UT-009` | `MatchProvince_MaChuanVaMaCu_TraMaChuan` (Theory) | "ha-noi", "HA-NOI", "HN", "hcm" | `ha-noi`, `ha-noi`, `ha-noi`, `ho-chi-minh` | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::MatchProvince_MaChuanVaMaCu_TraMaChuan` |
| `MD-UT-010` | `MatchProvince_ChuoiDiaChi_KhopTheoChuoiCon` (Theory) | "Quận 1, TP. Hồ Chí Minh"; "Khu công nghiệp VSIP Bình Dương"; "Số 5 Cầu Giấy, Hà Nội" | `ho-chi-minh`, `ho-chi-minh`, `ha-noi` | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::MatchProvince_ChuoiDiaChi_KhopTheoChuoiCon` |
| `MD-UT-011` | `MatchCategory_MaChuanMaCuVaRong` (Theory) | "cong-nghe-thong-tin" → giữ; "SALES" → `kinh-doanh-ban-hang`; "Hospitality" → `nha-hang-khach-san`; null / "" / "   " → null | Đúng giá trị | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::MatchCategory_MaChuanMaCuVaRong` |
| `MD-UT-012` | `MatchCategory_TuKhoaKhopNguyenTu_KhongKhopNham` (Theory) | "Lập trình viên .NET" → `cong-nghe-thong-tin`; "Kế toán tổng hợp" → `ke-toan-kiem-toan`; "Bác sĩ đa khoa" → `y-te-duoc`; "Nhân viên kho vận" → `van-tai-kho-van-logistics`; "Edit video" (có "it" trong từ) → KHÔNG phải `cong-nghe-thong-tin` | Đúng giá trị | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::MatchCategory_TuKhoaKhopNguyenTu_KhongKhopNham` |
| `MD-UT-013` | `MatchCategory_ChuoiVoNghia_TraNull` | "zzqq xxww" | `null` | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::MatchCategory_ChuoiVoNghia_TraNull` |
| `MD-UT-014` | `CanonicalProvinceCode_MaCuMaChuanVaMaLa` (Theory) | "HN" → `ha-noi`; "HA-NOI" → `ha-noi`; "abc" → "abc" | Đúng giá trị | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::CanonicalProvinceCode_MaCuMaChuanVaMaLa` |
| `MD-UT-015` | `CanonicalCategoryCode_MaCuMaChuanVaMaLa` (Theory) | "IT" → `cong-nghe-thong-tin`; "Cong-Nghe-Thong-Tin" → `cong-nghe-thong-tin`; "abc" → "abc" | Đúng giá trị | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::CanonicalCategoryCode_MaCuMaChuanVaMaLa` |
| `MD-UT-016` | `LegacyCodesOf_TraVeMaCuTuongUng` (Theory) | `LegacyProvinceCodesOf("ha-noi")` → ["HN"]; `LegacyCategoryCodesOf("cong-nghe-thong-tin")` → ["IT","SOFTWARE"]; mã không có mã cũ → rỗng | Đúng tập | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::LegacyCodesOf_TraVeMaCuTuongUng` |
| `MD-UT-017` | `Normalize_BoDauKyTuDacBietVaKhoangTrang` (Theory) | "  Hà   Nội! " → "ha noi"; "Đà-Nẵng" → "da nang"; "TP.HCM" → "tp hcm"; null → "" | Đúng giá trị | [BR-08] | ✅ `HR.UnitTests/MasterData/AdministrativeReferenceMasterDataTests.cs::Normalize_BoDauKyTuDacBietVaKhoangTrang` |

### 3.3 `MasterDataController`

**File đề xuất**: `HR.UnitTests/MasterData/MasterDataControllerTests.cs`  **Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICacheService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MD-UT-018` | `GetAll_ChuaCoCache_BoMucDaXoaSapXepVaGhiCache` | Cache trả null; 4 mục (2 SKILL, 1 JOB_LEVEL, 1 SKILL đã xoá) | `200`, `ApiResponse.Data` gồm 3 mục chưa xoá, sắp `Type` rồi `SortOrder`; `SetAsync("masterdata:all:all", ..., 1 giờ)` | [BR-02] [BR-03] [BR-04] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetAll_ChuaCoCache_BoMucDaXoaSapXepVaGhiCache` |
| `MD-UT-019` | `GetAll_LocTheoType_ChiTraDungLoaiVaKhoaCacheRieng` | `type = "SKILL"` | Chỉ mục SKILL; khoá cache `masterdata:all:SKILL` | [BR-03] [BR-04] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetAll_LocTheoType_ChiTraDungLoaiVaKhoaCacheRieng` |
| `MD-UT-020` | `GetAll_CoCache_TraCacheKhongTruyVan` | Cache trả danh sách | Trả đúng danh sách cache; không gọi `SetAsync` | [BR-04] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetAll_CoCache_TraCacheKhongTruyVan` |
| `MD-UT-021` | `GetTypes_TraLoaiKhongTrungTangDanBoMucDaXoa` | Mục SKILL×2, JOB_LEVEL, LOCATION (đã xoá) | ["JOB_LEVEL", "SKILL"]; ghi cache `masterdata:types` | [BR-02] [BR-03] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetTypes_TraLoaiKhongTrungTangDanBoMucDaXoa` |
| `MD-UT-022` | `GetTypes_CoCache_TraCache` | Cache có ["A"] | Trả ["A"], không `SetAsync` | [BR-04] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetTypes_CoCache_TraCache` |
| `MD-UT-023` | `GetById_TonTai_TraVaGhiCache` | Mục Id 5 | `200`, đúng mục; `SetAsync("masterdata:5", ...)` | [BR-04] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetById_TonTai_TraVaGhiCache` |
| `MD-UT-024` | `GetById_KhongTonTaiHoacDaXoa_TraNotFound` (Theory: id 999; id mục đã xoá) | Cache null | `404`, `error.code = NOT_FOUND`, message "Không tìm thấy danh mục"; không ghi cache | [BR-02] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetById_KhongTonTaiHoacDaXoa_TraNotFound` |
| `MD-UT-025` | `GetById_CoCache_TraCache` | Cache có mục Id 5 | Trả mục cache, không truy vấn DB | [BR-04] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::GetById_CoCache_TraCache` |
| `MD-UT-026` | `Create_HopLe_LuuIsActiveTrueVaXoaCache` | DTO hợp lệ có `IsActive = false` | `200`; DB 1 mục đúng Type/Code/Name/Description/SortOrder, `IsActive = true`; `RemoveByPrefixAsync("masterdata")` 1 lần | [BR-04] [BR-05] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Create_HopLe_LuuIsActiveTrueVaXoaCache` |
| `MD-UT-027` | `Update_TonTai_CapNhatMoiTruongVaXoaCache` | Mục Id 5; DTO đổi mọi trường, `IsActive = false` | `200`; DB cập nhật đủ, `IsActive = false`; `RemoveByPrefixAsync("masterdata")` | [BR-04] [BR-05] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Update_TonTai_CapNhatMoiTruongVaXoaCache` |
| `MD-UT-028` | `Update_KhongTonTaiHoacDaXoa_TraNotFound` (Theory) | Id 999; mục đã xoá | `404 NOT_FOUND`; không xoá cache | [BR-02] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Update_KhongTonTaiHoacDaXoa_TraNotFound` |
| `MD-UT-029` | `Delete_TonTai_XoaMemVaXoaCache` | Mục Id 5 | `200`, `data = true`; `DeletedAt` ≠ null (bản ghi vẫn còn); `RemoveByPrefixAsync("masterdata")` | [BR-02] [BR-04] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Delete_TonTai_XoaMemVaXoaCache` |
| `MD-UT-030` | `Delete_KhongTonTaiHoacDaXoa_TraNotFound` (Theory) | Id 999; mục đã xoá | `404 NOT_FOUND`; `DeletedAt` của mục đã xoá không bị ghi đè | [BR-02] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Delete_KhongTonTaiHoacDaXoa_TraNotFound` |
| `MD-UT-031` | `Create_ThieuTruongBatBuoc_TraLoiValidation` (Theory: Type ""; Code "  "; Name "") | DTO thiếu trường | `400 VALIDATION_FAILED` (details theo trường); không lưu, không xoá cache | [BR-06] | ✅ `HR.UnitTests/MasterData/MasterDataValidationTests.cs::Create_ThieuTruongBatBuoc_TraLoiValidation` |
| `MD-UT-032` | `Create_VuotDoDai_TraLoiValidation` (Theory: Type 51; Code 51; Name 256; Description 501 ký tự) | DTO quá dài | `400 VALIDATION_FAILED`; không lưu | [BR-06] | ✅ `HR.UnitTests/MasterData/MasterDataValidationTests.cs::Create_VuotDoDai_TraLoiValidation` |
| `MD-UT-033` | `Update_ThieuTruongBatBuoc_TraLoiValidation` | Update với Name "" | `400 VALIDATION_FAILED`; DB không đổi | [BR-06] | ✅ `HR.UnitTests/MasterData/MasterDataValidationTests.cs::Update_ThieuTruongBatBuoc_TraLoiValidation` |
| `MD-UT-034` | `Create_TrungCodeTrongCungType_TraConflict` | Đã có SKILL/REACT (chưa xoá); tạo SKILL/REACT | `409` (đề xuất code `MASTER_DATA_CODE_DUPLICATED`); không lưu | [BR-07] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Create_TrungCodeTrongCungType_TraConflict` |
| `MD-UT-035` | `Create_TrungCodeKhacTypeHoacMucCuDaXoa_ChoPhep` (Theory) | JOB_LEVEL/REACT khi có SKILL/REACT; SKILL/REACT khi mục SKILL/REACT cũ đã xoá | `200`, lưu thành công | [BR-07] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Create_TrungCodeKhacTypeHoacMucCuDaXoa_ChoPhep` |
| `MD-UT-036` | `Update_DoiCodeTrungMucKhac_TraConflict` | Sửa SKILL/VUE thành SKILL/REACT (đã tồn tại) | `409`; DB không đổi | [BR-07] | ✅ `HR.UnitTests/MasterData/MasterDataControllerTests.cs::Update_DoiCodeTrungMucKhac_TraConflict` |

### 3.4 `MetaController`

**File đề xuất**: `HR.UnitTests/MasterData/MetaControllerTests.cs`  **Phụ thuộc mock**: `ApplicationDbContext` InMemory (qua `IApplicationDbContext`)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MD-UT-037` | `GetProvinces_DuDanhMucVaDemTinGopMaCu` | Tin PUBLISHED còn hạn: 1 "HN", 1 "ha-noi", 1 "ho-chi-minh"; 1 DRAFT "ha-noi"; 1 PUBLISHED quá hạn "ha-noi"; 1 tin `ProvinceCode = null` | `200`; 34 mục theo thứ tự `AdministrativeReference.Provinces`; `ha-noi.JobCount = 2`, `ho-chi-minh.JobCount = 1`; các tỉnh khác 0; mỗi mục có `LegacyNames`, `Aliases`, `Type` | [BR-08] [BR-09] | ✅ `HR.UnitTests/MasterData/MetaControllerTests.cs::GetProvinces_DuDanhMucVaDemTinGopMaCu` |
| `MD-UT-038` | `GetProvinces_MaKhongThuocDanhMuc_KhongLamLoi` | Tin mã "xyz" | Không có mục "xyz"; tổng 34 mục | [BR-09] | ✅ `HR.UnitTests/MasterData/MetaControllerTests.cs::GetProvinces_MaKhongThuocDanhMuc_KhongLamLoi` |
| `MD-UT-039` | `GetIndustries_DuDanhMucVaDemTinGopMaCu` | Tin "IT", "SOFTWARE", "cong-nghe-thong-tin" (công khai), 1 tin đã xoá mềm "IT" | 36 mục; `cong-nghe-thong-tin.JobCount = 3` (tin xoá không đếm) | [BR-08] [BR-09] | ✅ `HR.UnitTests/MasterData/MetaControllerTests.cs::GetIndustries_DuDanhMucVaDemTinGopMaCu` |
| `MD-UT-040` | `GetIndustries_KhongCoTin_MoiNganhBang0` | DB trống | 36 mục, mọi `JobCount = 0` | [BR-09] | ✅ `HR.UnitTests/MasterData/MetaControllerTests.cs::GetIndustries_KhongCoTin_MoiNganhBang0` |

### 3.5 `SitemapController`

**File đề xuất**: `HR.UnitTests/MasterData/SitemapControllerTests.cs`  **Phụ thuộc mock**: `ApplicationDbContext` InMemory, `IConfiguration` in-memory

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MD-UT-041` | `GetSitemap_CoTrangTinhVaUrlDong` | 1 tin PUBLISHED còn hạn (Id 7), 1 công ty verified (Id 3), 1 bài viết đã xuất bản slug `cv-dep` | `ContentResult` `application/xml`; XML hợp lệ (parse được) gồm 10 URL tĩnh + `/jobs/7`, `/companies/3`, `/blog/cv-dep` | [BR-11] | ✅ `HR.UnitTests/MasterData/SitemapControllerTests.cs::GetSitemap_CoTrangTinhVaUrlDong` |
| `MD-UT-042` | `GetSitemap_LoaiDuLieuKhongCongKhai` | Tin DRAFT / quá hạn / đã xoá; công ty chưa xác minh / đã xoá; bài nháp / đã xoá | Không có URL nào của các bản ghi này | [BR-11] | ✅ `HR.UnitTests/MasterData/SitemapControllerTests.cs::GetSitemap_LoaiDuLieuKhongCongKhai` |
| `MD-UT-043` | `GetSitemap_BaseUrlTheoCauHinh` (Theory: `Frontend:BaseUrl = "https://a.vn/"` → `https://a.vn`; chỉ `App:FrontendUrl = "https://b.vn"` → `https://b.vn`; không cấu hình → `https://tuyendung.hamo.vn`) | Cấu hình theo InlineData | Mọi `<loc>` bắt đầu bằng base URL đúng, không có `//` thừa | [BR-11] | ✅ `HR.UnitTests/MasterData/SitemapControllerTests.cs::GetSitemap_BaseUrlTheoCauHinh` |
| `MD-UT-044` | `GetSitemap_LastmodLayUpdatedAtHoacCreatedAt` | Tin có `UpdatedAt` = default; bài viết có `PublishedAt` | `lastmod` = `CreatedAt` (tin) / `PublishedAt` (bài) dạng `yyyy-MM-dd` | [BR-11] | ✅ `HR.UnitTests/MasterData/SitemapControllerTests.cs::GetSitemap_LastmodLayUpdatedAtHoacCreatedAt` |
| `MD-UT-045` | `GetSitemap_GioiHanSoLuongVaThuTuMoiNhat` | 1001 tin công khai | Đúng 1000 URL tin, bỏ tin cũ nhất | [BR-11] | ✅ `HR.UnitTests/MasterData/SitemapControllerTests.cs::GetSitemap_GioiHanSoLuongVaThuTuMoiNhat` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL 8), `ResetDatabaseAsync()` mỗi test; seed `MasterDataCategories` trực tiếp qua `WithDbAsync`; client `CreateClientForUserAsync` (Admin = `TestRoles.SuperAdmin`, NTD = `CreateEmployerAsync`, ứng viên = `CreateCandidateAsync`), khách `CreateAnonymousClient()`. Lỗi `NOT_FOUND` của MasterData do controller trả trực tiếp: `{ success: false, error: { code: "NOT_FOUND" } }`.

### 4.1 `GET /api/v1/master-data` — permission `master-data:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MD-IT-001` | Admin xem danh sách | 3 mục (1 đã xoá) | `200`, 2 mục, đúng thứ tự Type → SortOrder | [BR-01] [BR-02] [BR-03] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::GetAll_Admin_BoMucDaXoaVaSapXepTheoTypeSortOrder` |
| `MD-IT-002` | Lọc theo loại | `?type=SKILL` | `200`, chỉ mục SKILL | [BR-03] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::GetAll_LocTheoType_ChiTraDungLoai` |
| `MD-IT-003` | Chưa đăng nhập | Không token | `401` | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_ChuaDangNhap_TraVe401` |
| `MD-IT-004` | NTD không có quyền | NTD GET | `403` | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_KhongCoQuyen_TraVe403VaDbKhongDoi` |

### 4.2 `GET /api/v1/master-data/types` — permission `master-data:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-005` | Admin lấy loại | Mục SKILL, JOB_LEVEL | `200`, `["JOB_LEVEL","SKILL"]` | [BR-03] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::GetTypes_Admin_TraLoaiKhongTrungTangDan` |
| `MD-IT-006` | Ứng viên | Ứng viên GET | `403` | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_KhongCoQuyen_TraVe403VaDbKhongDoi` |
| `MD-IT-007` | Chưa đăng nhập | Không token | `401` | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_ChuaDangNhap_TraVe401` |

### 4.3 `GET /api/v1/master-data/{id}` — permission `master-data:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-008` | Admin xem chi tiết | Mục tồn tại | `200`, đúng mục | — | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::GetById_Admin_TraDungMuc` |
| `MD-IT-009` | Mục đã xoá / không tồn tại | Id mục đã xoá; id 99999 | `404`, `NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::GetById_DaXoaHoacKhongTonTai_TraVe404` |
| `MD-IT-010` | Id không phải số | GET `/master-data/abc` | `400` (model binding) — không `500` | — | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::GetById_IdKhongPhaiSo_TraVe400` |
| `MD-IT-011` | NTD | NTD GET | `403` | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_KhongCoQuyen_TraVe403VaDbKhongDoi` |

### 4.4 `POST /api/v1/master-data` — permission `master-data:create`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-012` | Admin tạo mục, cache được làm mới | GET danh sách (ghi cache) → POST `{ type: "SKILL", code: "GO", name: "Go" }` → GET lại | POST `200`, `data.isActive = true`; DB có bản ghi; GET lần 2 có "GO" | [BR-04] [BR-05] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::Create_Admin_LuuVaLamMoiCache` |
| `MD-IT-013` | NTD | NTD POST | `403`; DB không đổi | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_KhongCoQuyen_TraVe403VaDbKhongDoi` |
| `MD-IT-014` | Chưa đăng nhập | Không token | `401` | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_ChuaDangNhap_TraVe401` |
| `MD-IT-015` | Thiếu trường bắt buộc | `{ type: "", code: "", name: "" }` | `400`, `VALIDATION_FAILED`; DB không đổi | [BR-06] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::Create_ThieuTruongBatBuoc_TraVe400` |
| `MD-IT-016` | Trùng Code trong Type | Đã có SKILL/GO; POST SKILL/GO | `409`; DB vẫn 1 bản ghi SKILL/GO | [BR-07] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::Create_TrungCodeTrongType_TraVe409` |

### 4.5 `PUT /api/v1/master-data/{id}` — permission `master-data:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-017` | Admin sửa và ẩn mục | Body đổi Name, `isActive: false` | `200`; DB cập nhật; GET danh sách phản ánh ngay (cache đã xoá) | [BR-04] [BR-05] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::Update_Admin_SuaVaAnMuc_DanhSachPhanAnhNgay` |
| `MD-IT-018` | Mục không tồn tại / đã xoá | id 99999 | `404`, `NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::Update_KhongTonTaiHoacDaXoa_TraVe404` |
| `MD-IT-019` | Ứng viên | Ứng viên PUT | `403` | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_KhongCoQuyen_TraVe403VaDbKhongDoi` |

### 4.6 `DELETE /api/v1/master-data/{id}` — permission `master-data:delete`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-020` | Admin xoá | Mục tồn tại | `200`, `data = true`; DB `deleted_at` ≠ null; GET danh sách không còn mục | [BR-02] [BR-04] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::Delete_Admin_XoaMemVaAnKhoiDanhSach` |
| `MD-IT-021` | Xoá lần 2 | Mục đã xoá | `404`, `NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::Delete_LanHai_TraVe404` |
| `MD-IT-022` | NTD | NTD DELETE | `403`; DB không đổi | [BR-01] | ✅ `HR.IntegrationTests/MasterData/MasterDataControllerIntegrationTests.cs::MasterData_KhongCoQuyen_TraVe403VaDbKhongDoi` |

### 4.7 `GET /api/v1/meta/provinces` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-023` | Khách lấy danh mục tỉnh | Tin PUBLISHED còn hạn mã "HN" và "ha-noi"; 1 tin DRAFT | `200`, 34 mục; `ha-noi.jobCount = 2` | [BR-09] | ✅ `HR.IntegrationTests/MasterData/MetaSitesSitemapIntegrationTests.cs::GetProvinces_Khach_DemTinCongKhaiGopMaCu` |
| `MD-IT-024` | Không có tin | DB không có tin | `200`, 34 mục, `jobCount = 0` | [BR-09] | ✅ `HR.IntegrationTests/MasterData/MetaSitesSitemapIntegrationTests.cs::GetProvinces_KhongCoTin_MoiTinhBang0` |

### 4.8 `GET /api/v1/meta/industries` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-025` | Khách lấy danh mục ngành | Tin công khai mã "IT" và "cong-nghe-thong-tin"; 1 tin quá hạn "IT" | `200`, 36 mục; `cong-nghe-thong-tin.jobCount = 2` | [BR-09] | ✅ `HR.IntegrationTests/MasterData/MetaSitesSitemapIntegrationTests.cs::GetIndustries_Khach_DemTinCongKhaiGopMaCu` |

### 4.9 `GET /api/v1/sites` — permission `site:view` hoặc `user:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-026` | Ma trận quyền | Khách → `401`; ứng viên, NTD → `403`; Super Admin → được phép | Đúng theo vai trò — `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` | [BR-10] | ✅ |
| `MD-IT-027` | Chỉ chi nhánh đang hoạt động | 2 Site active, 1 inactive; Admin GET | `200`, `data` 2 mục theo Id, có `companyName` | [BR-10] | ✅ `HR.IntegrationTests/MasterData/MetaSitesSitemapIntegrationTests.cs::GetSites_ChiChiNhanhDangHoatDong` |
| `MD-IT-028` | Người chỉ có `user:view` | User có vai trò chỉ gồm `user:view` | `200` | [BR-10] | ✅ `HR.IntegrationTests/MasterData/MetaSitesSitemapIntegrationTests.cs::GetSites_NguoiChiCoQuyenUserView_DuocPhep` |

### 4.10 `GET /sitemap.xml` và `GET /api/v1/sitemap.xml` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `MD-IT-029` | Khách lấy sitemap | 1 tin công khai, 1 tin DRAFT | `200`, `Content-Type: application/xml; charset=utf-8`; XML hợp lệ; có `/jobs/{id công khai}`, không có tin DRAFT | [BR-11] | ✅ `HR.IntegrationTests/MasterData/MetaSitesSitemapIntegrationTests.cs::GetSitemap_Khach_XmlHopLeChiCoTinCongKhai` |
| `MD-IT-030` | Hai route trả cùng nội dung | GET `/sitemap.xml` và `/api/v1/sitemap.xml` | Cùng status 200 và nội dung giống nhau | [BR-11] | ✅ `HR.IntegrationTests/MasterData/MetaSitesSitemapIntegrationTests.cs::GetSitemap_HaiRouteTraCungNoiDung` |

---

## 5. Frontend Tests

### 5.1 `core/services/master-data.service.ts`

**File đề xuất**: `frontend/src/app/core/services/master-data.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `MD-FE-001` | `getSites()` | `getSites_WhenCalled_ShouldCallApiGetSites` | `api.get('/sites')` (dùng ở `UserFormModal`) | ✅ `frontend/src/app/core/services/master-data.service.spec.ts::getSites_WhenCalled_ShouldCallApiGetSites` |
| `MD-FE-002` | `getCustomerTypes()` | — | Endpoint `/master-data/customer-types` không tồn tại ở backend (mã thừa) — đề xuất xoá, xem mục 9 | 🚫 |
| `MD-FE-003` | `getCustomerSources()` | — | Như trên (`/master-data/customer-sources`) | 🚫 |
| `MD-FE-004` | `getReferralSources()` | — | Như trên (`/master-data/referral-sources`) | 🚫 |
| `MD-FE-005` | `getOccupations()` | — | Như trên (`/master-data/occupations`) | 🚫 |
| `MD-FE-006` | `getCustomerGroups()` | — | Như trên (`/master-data/customer-groups`) | 🚫 |
| `MD-FE-007` | `getEthnicities()` | — | Như trên (`/master-data/ethnicities`) | 🚫 |
| `MD-FE-008` | `getLoyaltyLevels()` | — | Như trên (`/master-data/loyalty-levels`) | 🚫 |
| `MD-FE-009` | `getServices()` | — | Như trên (`/master-data/services`) | 🚫 |
| `MD-FE-010` | `getRooms(params)` | — | Như trên (`/master-data/rooms`) | 🚫 |
| `MD-FE-011` | `getProvinces()` | — | Endpoint `/locations/provinces` không tồn tại (dùng `metaService.getProvinces`) | 🚫 |
| `MD-FE-012` | `getWards(provinceId)` | — | Endpoint `/locations/wards/{id}` không tồn tại | 🚫 |
| `MD-FE-013` | `getUnits()` | — | Endpoint `/inventory/units` không tồn tại | 🚫 |

### 5.2 `features/master-data/services/master-data.service.ts`

**File đề xuất**: `frontend/src/app/features/master-data/services/master-data.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `MD-FE-014` | `getAll(type?)` | `getAll_CoVaKhongCoType_GuiDungParams` | Có type → `api.get('/master-data', { params: { type } })`; không → `{ params: {} }` | ✅ `frontend/src/app/features/master-data/services/master-data.service.spec.ts::getAll_CoVaKhongCoType_GuiDungParams` |
| `MD-FE-015` | `getTypes()` | `getTypes_WhenCalled_ShouldCallApiGetTypes` | `api.get('/master-data/types')` | ✅ `frontend/src/app/features/master-data/services/master-data.service.spec.ts::getTypes_WhenCalled_ShouldCallApiGetTypes` |
| `MD-FE-016` | `getById(id)` | `getById_WhenCalled_ShouldCallApiGetWithId` | `api.get('/master-data/5')` | ✅ `frontend/src/app/features/master-data/services/master-data.service.spec.ts::getById_WhenCalled_ShouldCallApiGetWithId` |
| `MD-FE-017` | `create(data)` | `create_WhenCalled_ShouldPostData` | `api.post('/master-data', data)` | ✅ `frontend/src/app/features/master-data/services/master-data.service.spec.ts::create_WhenCalled_ShouldPostData` |
| `MD-FE-018` | `update(id, data)` | `update_WhenCalled_ShouldPutData` | `api.put('/master-data/5', data)` | ✅ `frontend/src/app/features/master-data/services/master-data.service.spec.ts::update_WhenCalled_ShouldPutData` |
| `MD-FE-019` | `delete(id)` | `delete_WhenCalled_ShouldCallApiDelete` | `api.delete('/master-data/5')` | ✅ `frontend/src/app/features/master-data/services/master-data.service.spec.ts::delete_WhenCalled_ShouldCallApiDelete` |

### 5.3 `core/services/meta.service.ts`

**File đề xuất**: `frontend/src/app/core/services/meta.service.spec.ts` (reset module giữa các test vì có cache cấp module)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `MD-FE-020` | `getProvinces()` | `getProvinces_ApiTraDuLieu_LuuCacheVaKhongGoiLai` | Lần 1 gọi `api.get('/meta/provinces')` trả `res.data.data`; lần 2 không gọi API | ✅ `frontend/src/app/core/services/meta.service.spec.ts::getProvinces_ApiTraDuLieu_LuuCacheVaKhongGoiLai` |
| `MD-FE-021` | `getProvinces()` | `getProvinces_ApiLoiHoacRong_DungDanhSachTinh` | API reject hoặc trả `[]` → trả `STATIC_PROVINCES`, không ném lỗi | ✅ `frontend/src/app/core/services/meta.service.spec.ts::getProvinces_ApiLoiHoacRong_DungDanhSachTinh` |
| `MD-FE-022` | `getIndustries()` | `getIndustries_ApiTraDuLieu_LuuCacheVaKhongGoiLai` | Như MD-FE-020 với `/meta/industries` | ✅ `frontend/src/app/core/services/meta.service.spec.ts::getIndustries_ApiTraDuLieu_LuuCacheVaKhongGoiLai` |
| `MD-FE-023` | `getIndustries()` | `getIndustries_ApiLoiHoacRong_DungDanhSachTinh` | Trả `STATIC_INDUSTRIES` | ✅ `frontend/src/app/core/services/meta.service.spec.ts::getIndustries_ApiLoiHoacRong_DungDanhSachTinh` |
| `MD-FE-024` | `getJobFacets(params)` | `getJobFacets_WhenCalled_ShouldReturnDataField` | `api.get('/jobs/facets', { params })`, trả `res.data.data` (hoặc `res.data` nếu không bọc) | ✅ `frontend/src/app/core/services/meta.service.spec.ts::getJobFacets_WhenCalled_ShouldReturnDataField` |
| `MD-FE-025` | `canonicalProvinceCode(code)` | `canonicalProvinceCode_MaCu_TraMaChuan` | "HN" → `ha-noi`; "ha-noi" → giữ; "" → "" | ✅ `frontend/src/app/core/services/meta.service.spec.ts::canonicalProvinceCode_MaCu_TraMaChuan` |
| `MD-FE-026` | `canonicalIndustryCode(code)` | `canonicalIndustryCode_MaCu_TraMaChuan` | "IT" → `cong-nghe-thong-tin`; mã lạ → giữ | ✅ `frontend/src/app/core/services/meta.service.spec.ts::canonicalIndustryCode_MaCu_TraMaChuan` |
| `MD-FE-027` | `normalizeText(text)` | `normalizeText_BoDau_ChuThuong` | "Hà Nội" → "ha noi"; "" → "" | ✅ `frontend/src/app/core/services/meta.service.spec.ts::normalizeText_BoDau_ChuThuong` |
| `MD-FE-028` | `matchProvince(input)` | `matchProvince_MaTenAliasTenCu_TraDungTinh` | "HN", "Hà Nội", "Sài Gòn", "Quận 1, TP. Hồ Chí Minh" → tỉnh đúng; "Tokyo" → undefined | ✅ `frontend/src/app/core/services/meta.service.spec.ts::matchProvince_MaTenAliasTenCu_TraDungTinh` |
| `MD-FE-029` | `matchIndustry(input)` | `matchIndustry_MaTenVaMaCu_TraDungNganh` | "IT", "Công nghệ thông tin" → ngành CNTT; chuỗi lạ → undefined | ✅ `frontend/src/app/core/services/meta.service.spec.ts::matchIndustry_MaTenVaMaCu_TraDungNganh` |

### 5.4 Component (khuyến khích)

| ID | Component | Test case | Kỳ vọng | TT |
|----|-----------|-----------|---------|----|
| `MD-FE-030` | `features/master-data/pages/MasterDataPage/MasterDataPage.tsx` | Tạo / sửa / xoá một mục | Gọi đúng `create` / `update(editingId, form)` / `delete(id)` rồi tải lại danh sách | ✅ `frontend/src/app/features/master-data/pages/MasterDataPage/MasterDataPage.spec.tsx::taoSuaXoa_GoiDungServiceRoiTaiLaiDanhSach` |
| `MD-FE-031` | `features/user-management/components/UserFormModal/UserFormModal.tsx` | Mở form | Gọi `masterDataService.getSites()` và hiển thị chi nhánh trong dropdown | ✅ `frontend/src/app/features/user-management/components/UserFormModal/UserFormModal.sites.spec.tsx::moForm_GoiGetSitesVaHienChiNhanhTrongDropdown` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (tạo theo mục 7 nếu chưa có): Admin `admin@hr.local`; NTD `hr.a@congtya.vn`; Ứng viên `uv01@gmail.com`.

### MD-E2E-01 Quản trị danh mục [BR-01, BR-03, BR-04, BR-05]
- [ ] Đăng nhập Admin → menu "Danh mục dùng chung" (`/master-data`)
- [ ] Thêm SKILL / `GO` / "Go" → mục xuất hiện ngay trong bảng (không phải chờ cache 1 giờ)
- [ ] Lọc loại SKILL → chỉ mục SKILL, đúng thứ tự SortOrder
- [ ] Sửa tên "Golang", bỏ tích "Đang dùng" → bảng phản ánh ngay
- **Kỳ vọng**: mọi thao tác thành công, dữ liệu hiển thị khớp DB.

### MD-E2E-02 Xoá mềm [BR-02]
- [ ] Xoá mục `GO` → biến mất khỏi bảng và khỏi danh sách loại (nếu là mục cuối của loại)
- [ ] Kiểm tra DB: bản ghi còn, `deleted_at` có giá trị
- [ ] Gọi `PUT /api/v1/master-data/{id}` cho mục vừa xoá → `404 NOT_FOUND`

### MD-E2E-03 Ràng buộc dữ liệu [BR-06, BR-07]
- [ ] Thêm mục để trống Type/Code/Name → phải báo lỗi, không lưu (BUG-MD-01)
- [ ] Thêm SKILL / `REACT` khi đã có SKILL / `REACT` → phải báo trùng mã (BUG-MD-02)
- [ ] Thêm JOB_LEVEL / `REACT` → được phép

### MD-E2E-04 Phân quyền [BR-01, BR-10]
- [ ] NTD và ứng viên không thấy menu "Danh mục dùng chung"; truy cập trực tiếp `/master-data` → bị chặn; gọi API → `403`
- [ ] Ứng viên gọi `GET /api/v1/sites` → `403`; Admin mở form tạo người dùng → dropdown chi nhánh chỉ có chi nhánh đang hoạt động

### MD-E2E-05 Danh mục tỉnh / ngành công khai [BR-08, BR-09]
- [ ] Khách mở `/jobs` → bộ lọc Tỉnh có đủ 34 tỉnh/thành, Ngành đủ 36 ngành, kèm số tin
- [ ] Số tin của "Hà Nội" bằng tổng tin công khai có mã `HN` + `ha-noi`
- [ ] Tắt backend `/meta/*` (hoặc chặn request) → trang vẫn hiện danh mục tĩnh, không lỗi
- [ ] NTD đăng tin nhập thành phố "TP.HCM" → tin được gán tỉnh "Hồ Chí Minh" (lọc theo tỉnh ra tin này)

### MD-E2E-06 Sitemap [BR-11]
- [ ] Mở `https://<api>/sitemap.xml` → XML hợp lệ (trình duyệt hiển thị cây XML)
- [ ] Có URL tin công khai, công ty đã xác minh, bài viết đã xuất bản; KHÔNG có tin nháp / bài nháp
- [ ] Base URL đúng giá trị cấu hình `Frontend:BaseUrl` của môi trường

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / roles | 1 Super Admin (mọi quyền `master-data:*`, `site:view`); 1 user chỉ có `user:view`; 1 NTD; 1 ứng viên |
| `master_data_categories` | SKILL: REACT (SortOrder 2), DOTNET (1), VUE; JOB_LEVEL: SENIOR; LOCATION: 1 mục đã xoá mềm; 1 mục `IsActive = false` |
| `sites` / `companies` | 2 Site active + 1 inactive thuộc công ty có Name/Description |
| `jobs` | Tin PUBLISHED còn hạn mã tỉnh/ngành cũ (HN, IT, SOFTWARE) và chuẩn (ha-noi, cong-nghe-thong-tin); 1 DRAFT; 1 quá hạn; 1 xoá mềm; 1 tin `ProvinceCode = null` |
| `companies` | 1 verified, 1 chưa xác minh, 1 verified đã xoá mềm (sitemap) |
| `articles` | 1 đã xuất bản, 1 nháp, 1 đã xoá mềm (sitemap) |
| Cấu hình | `Frontend:BaseUrl` cho môi trường test |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Mọi ca ⏳ mục 3 viết xong và pass; ca 🐞 pass sau khi sửa BUG-MD-01/02 (đổi sang ✅)
- [ ] `GetSitesHandler` và logic 4 controller 100% line, ≥ 90% branch; `AdministrativeReference` ≥ 95% line
- [ ] Mọi endpoint mục 4 pass trên Testcontainers MySQL
- [ ] Đã quyết định xử lý 12 method thừa trong `core/services/master-data.service.ts` (mục 9)
- [ ] E2E mục 6 pass 100%
- [ ] Không có `console.error` ở FE trang `/master-data` và bộ lọc `/jobs`
- [ ] PR được ít nhất 1 dev khác review

---

## 9. Open Questions

- [ ] **README ↔ code (BR-06, BR-07)**: README mô tả `Type`/`Code` `varchar(50)`, `Name` `nvarchar(255)`, `Description` `nvarchar(500)`, Code duy nhất trong loại; DB thực tế (`ApplicationDbContextModelSnapshot.cs`) là `longtext`, không có unique index, controller không validate. Test viết theo README (BUG-MD-01/02) — cần xác nhận README là đúng; nếu chấp nhận hành vi hiện tại thì đổi các ca 🐞 thành 🚫 kèm lý do và cập nhật README.
- [ ] Mã lỗi cho Code trùng: đề xuất `409 MASTER_DATA_CODE_DUPLICATED` (hoặc unique index `(type, code, deleted_at)` + `DUPLICATE_ENTRY` của middleware).
- [ ] `GET /master-data` trả cả mục `IsActive = false`. Màn quản trị cần thấy, nhưng nếu sau này dropdown công khai dùng API này thì phải lọc — có cần tham số `activeOnly`?
- [ ] `MasterDataController`, `SitemapController` dùng thẳng `ApplicationDbContext` (vi phạm Clean Architecture như `MessagesController`). Có tách thành Query/Command MediatR không? Nếu tách, chuyển các ca MD-UT-018 → 036 sang handler tương ứng, giữ nguyên ID.
- [ ] `frontend/src/app/core/services/master-data.service.ts` chứa 12 method gọi endpoint không tồn tại (customer-types, rooms, locations, inventory/units...) — mã thừa từ dự án khác. Đề xuất xoá, chỉ giữ `getSites` (hoặc chuyển `getSites` sang service user-management).
- [ ] Hạn tin không thống nhất: `/meta/*` dùng `ExpiredAt >= DateTime.Now`, sitemap dùng `ExpiredAt > DateTime.Now`, trong khi danh sách việc làm (JOB BR-04) dùng `ExpiredAt >= hôm nay` → tin hết hạn trong ngày hôm nay có trong danh sách nhưng không được đếm ở facet tỉnh/ngành và không có trong sitemap. Có cần thống nhất về `DateTime.Today`?
- [ ] Bảng `master_data_categories` chưa được dùng làm nguồn cho bộ lọc tỉnh/ngành (đang dùng `AdministrativeReference` JSON). Có kế hoạch hợp nhất hai nguồn danh mục không?
- [ ] Quyền `site:manage` đã seed nhưng không có endpoint quản lý chi nhánh — có nằm trong phạm vi module?

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint (MasterData 6, Meta 2, Sites 1, Sitemap 2 route) có test integration theo mục 4
- [ ] Mọi handler / controller logic / helper trong phạm vi có unit test
- [ ] Mọi BR mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Vòng đời mục danh mục (tạo → sửa / ẩn → xoá mềm) có test
- [ ] Manual E2E checklist cover hết luồng chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

> Module MD không có lỗi trong danh sách lỗi chung (Phụ lục G2). Hai lỗi dưới đây phát hiện khi đối chiếu README với code lúc viết test plan — **cần người xác nhận** (mục 9).

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-MD-01` | Trung bình | `HR.API/Controllers/MasterDataController.cs:86-101, 106-121`; `MasterDataCategoryDto` (dòng 140-148) | POST `{ type: "", code: "", name: "" }` → `200`, lưu mục rỗng; chuỗi rất dài cũng được lưu (cột `longtext`) | Thêm validator (FluentValidation hoặc DataAnnotations) theo README: Type/Code/Name bắt buộc, độ dài 50/50/255/500 → `400 VALIDATION_FAILED`; cân nhắc migration giới hạn độ dài cột | MD-UT-031, 032, 033, MD-IT-015, MD-E2E-03 | Đã sửa |
| `BUG-MD-02` | Thấp | `MasterDataController.cs:86-101, 106-121`; không có unique index trong `ApplicationDbContextModelSnapshot.cs` | Tạo 2 mục SKILL/REACT → cả hai được lưu | Kiểm tra trùng `(Type, Code)` giữa các mục chưa xoá → `409`; hoặc unique index | MD-UT-034, 036, MD-IT-016, MD-E2E-03 | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | — (kiểm ở pipeline phân quyền) | MD-IT-001, 003, 004, 006, 007, 011, 013, 014, 019, 022 | MD-E2E-01, 04 |
| [BR-02] | MD-UT-018, 021, 024, 028, 029, 030 | MD-IT-001, 009, 018, 020, 021 | MD-E2E-02 |
| [BR-03] | MD-UT-018, 019, 021 | MD-IT-001, 002, 005 | MD-E2E-01 |
| [BR-04] | MD-UT-018 → 020, 022, 023, 025 → 027, 029 | MD-IT-012, 017, 020 | MD-E2E-01 |
| [BR-05] | MD-UT-026, 027 | MD-IT-012, 017 | MD-E2E-01 |
| [BR-06] | MD-UT-031, 032, 033 | MD-IT-015 | MD-E2E-03 |
| [BR-07] | MD-UT-034, 035, 036 | MD-IT-016 | MD-E2E-03 |
| [BR-08] | MD-UT-004 → 017, 037, 039 | MD-IT-023, 025 | MD-E2E-05 |
| [BR-09] | MD-UT-037 → 040 | MD-IT-023, 024, 025 | MD-E2E-05 |
| [BR-10] | MD-UT-001, 002, 003 | MD-IT-026, 027, 028 | MD-E2E-04 |
| [BR-11] | MD-UT-041 → 045 | MD-IT-029, 030 | MD-E2E-06 |
