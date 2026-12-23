# 05 — Test Plan: Bài viết / Cẩm nang nghề nghiệp (Articles)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Bài viết (đã có + chưa viết). Khi triển khai chỉ đổi ký hiệu cột TT, không sửa nội dung ca.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có 01–04; test plan này là nguồn đặc tả hành vi (quy tắc lấy từ code hiện tại).
> **Phạm vi code**: `backend/src/HR.Application/Articles/**` (`Commands/ManageArticleCommands.cs` — CreateArticle, UpdateArticle, DeleteArticle; `Queries/GetArticlesQuery.cs`, `Queries/GetArticleBySlugQuery.cs`; `Dtos/ArticleDtos.cs`); entity `HR.Domain/Entities/Article.cs`; `backend/src/HR.API/Controllers/ArticlesController.cs` (GET AllowAnonymous; POST/PUT/DELETE `article:manage`); FE `frontend/src/app/core/services/articles.service.ts`, trang `features/blog/pages/BlogListPage.tsx`, `BlogDetailPage.tsx`, `features/public/LandingPage.tsx` (3 bài mới nhất).

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `ART` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | `CreateArticleHandler`, `UpdateArticleHandler`, `DeleteArticleHandler`, `GetArticlesHandler`, `GetArticleBySlugHandler` | xUnit + FluentAssertions + NSubstitute + EF Core InMemory (`ApplicationDbContext`) | ✅ |
| Integration (BE) | 6 endpoint `ArticlesController` | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `articles.service.ts` | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `BlogListPage`, `BlogDetailPage` (sanitize HTML) | Vitest + React Testing Library | 🟡 |
| E2E | Đọc cẩm nang công khai; Admin quản lý bài qua API | Thủ công theo mục 6 | ✅ (manual) |

**Mock thật dùng trong unit test**: `IApplicationDbContext` = `ApplicationDbContext` InMemory, `ICurrentUserService` (UserId).

**Coverage target**:
- Handler: **100% line, ≥ 90% branch** (không có nhánh không thể xảy ra; module chưa có validator — xem mục 9).
- Integration: endpoint ghi (POST/PUT/DELETE) ≥ 1 happy + 2 error (401/403/404); endpoint đọc công khai ≥ 1 happy + 1 ca dữ liệu bị ẩn / 404.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Đọc công khai (không cần đăng nhập): danh sách, chi tiết theo slug, danh mục; chỉ bài `IsPublished = true` và chưa xoá mềm được hiển thị | `ArticlesController.cs:25-65`; `GetArticlesQuery.cs:36`; `GetArticleBySlugQuery.cs:28` |
| [BR-02] | Thêm / sửa / xoá bài cần quyền `article:manage` (chỉ Admin được cấp) | `ArticlesController.cs:67-68, 75-76, 86-87`; `DataSeeder.cs:703` |
| [BR-03] | Slug: lấy `Slug` gửi lên, nếu trống lấy tiêu đề; chữ thường, bỏ dấu tiếng Việt, bỏ ký tự đặc biệt, khoảng trắng → `-`, bỏ `-` đầu/cuối; không sinh được → chuỗi hex ngẫu nhiên 8 ký tự; trùng (kể cả bài đã xoá) → hậu tố `-1`, `-2`... | `ManageArticleCommands.cs:28-38, 66-80` |
| [BR-04] | Mặc định khi tạo: Category trống → "Kinh nghiệm nghề nghiệp"; AuthorName trống → "Ban Biên Tập HR"; ReadingTime ≤ 0 → 5; `AuthorId` = người tạo (UserId 0 → null); các trường text được trim | `ManageArticleCommands.cs:40-59` |
| [BR-05] | Ngày xuất bản: tạo bài xuất bản → `PublishedAt = now`, nháp → null; sửa sang xuất bản lần đầu → now; đã có ngày xuất bản thì giữ nguyên | `ManageArticleCommands.cs:51-52, 107-111` |
| [BR-06] | Sửa bài: không đổi slug; Category / AuthorName trống giữ giá trị cũ; ReadingTime ≤ 0 → 5; cập nhật `UpdatedAt` | `ManageArticleCommands.cs:96-116` |
| [BR-07] | Xoá = xoá mềm (`DeletedAt`); bài đã xoá biến mất khỏi danh sách / chi tiết / sitemap; Id không tồn tại → `404 NOT_FOUND` | `ManageArticleCommands.cs:134-142`; `ArticlesController.cs:77-80, 88-91` |
| [BR-08] | Danh sách: lọc danh mục (không phân biệt hoa thường, trim; "all"/"tất cả"/rỗng = không lọc), tag (chứa), từ khoá (tiêu đề, tóm tắt, danh mục, tag); sắp `newest` (PublishedAt ?? CreatedAt giảm dần) hoặc `popular` (ViewCount giảm dần rồi PublishedAt); page < 1 → 1, pageSize < 1 → 9, > 50 → 50 | `GetArticlesQuery.cs:36-69` |
| [BR-09] | Xem chi tiết: slug không phân biệt hoa thường, được trim; mỗi lần xem tăng `ViewCount` 1 (bài ẩn không tăng); Tags tách theo `,` `;`, bỏ phần tử rỗng; `PublishedAt` null → dùng `CreatedAt` | `GetArticleBySlugQuery.cs:26-59` |
| [BR-10] | Danh mục bài viết là danh sách cố định 6 mục | `ArticlesController.cs:51-65` |
| [BR-11] | Nội dung HTML được làm sạch (DOMPurify) trước khi hiển thị ở FE | `BlogDetailPage.tsx:163` |

### 2.2 Độ phủ hiện tại (coverlet, 2026-12-17)

| Lớp | Line % (unit + integration) | Line % (chỉ unit) | Ghi chú |
|-----|------|------|---------|
| `CreateArticleHandler`, `UpdateArticleHandler`, `DeleteArticleHandler` | 100% | 100% | `HR.UnitTests/Articles/ArticleHandlersTests.cs` |
| `GetArticlesHandler`, `GetArticleBySlugHandler` | 100% | 100% | |
| `ArticleDetailDto` | 89.4% | 89.4% | Không đáng kể (record tự sinh) |
| `ArticlesController` | 0% | — | Chưa có integration test |

Khoảng trống: toàn bộ integration của `ArticlesController` (phân quyền, 404, route `categories`); FE chưa có spec.

---

## 3. Unit Tests (Backend)

**File chung**: `HR.UnitTests/Articles/ArticleHandlersTests.cs` (ca mới thêm cùng file). **Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService` (UserId = 7).

### 3.1 `CreateArticleHandler`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `ART-UT-001` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_DayDuThongTin_LuuDaTrimVaSlugTuTieuDeTiengViet` | DTO đủ trường có khoảng trắng thừa, xuất bản, slug trống | Trả Id > 0; Title/Summary/Category/Tags/AuthorName/Seo* đã trim; Slug `bi-quyet-phong-van`; `AuthorId = 7`; `PublishedAt ≈ now`; ReadingTime 8 | [BR-03] [BR-04] [BR-05] | ✅ |
| `ART-UT-002` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_SinhSlug_BoDauTiengVietVaKyTuDacBiet` | InlineData: "Đường đến thành công: Lương 2.000$!" → `duong-den-thanh-cong-luong-2000`; "Ứng xử ở Ý, Ở ỹ ỵ" → `ung-xu-o-y-o-y-y`; nhiều khoảng trắng; "--- Gạch đầu ---" → `gach-dau`; chuỗi nguyên âm có dấu | Slug đúng InlineData | [BR-03] | ✅ |
| `ART-UT-003` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_CoSlugRieng_DungSlugDoSauKhiChuanHoa` | Slug "Slug Tự Đặt" | Slug `slug-tu-dat` | [BR-03] | ✅ |
| `ART-UT-004` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_KhongSinhDuocSlug_DungChuoiNgauNhien8KyTu` | InlineData tiêu đề "!!!", "   " | Slug khớp `^[0-9a-f]{8}$` | [BR-03] | ✅ |
| `ART-UT-005` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_SlugTrung_ThemHauToTangDan` | Tạo 3 bài cùng tiêu đề | Slug `x`, `x-1`, `x-2`; Id khác nhau | [BR-03] | ✅ |
| `ART-UT-006` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_ThieuThongTinPhu_DungMacDinh` | UserId 0; Category " ", Tags null, Author "", nháp, ReadingTime 0 | Category "Kinh nghiệm nghề nghiệp", AuthorName "Ban Biên Tập HR", `AuthorId = null`, Tags null, `PublishedAt = null`, ReadingTime 5 | [BR-04] [BR-05] | ✅ |
| `ART-UT-007` | `Create_SlugTrungBaiDaXoaMem_VanThemHauTo` | Đã có bài slug `abc` bị xoá mềm; tạo bài tiêu đề "abc" | Slug `abc-1` (không dùng lại slug của bài đã xoá) | [BR-03] [BR-07] | ✅ `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_SlugTrungBaiDaXoaMem_VanThemHauTo` |
| `ART-UT-008` | `Create_ThoiGianDocAm_MacDinh5Phut` | ReadingTime = -3 | `ReadingTimeMinutes = 5` | [BR-04] | ✅ `HR.UnitTests/Articles/ArticleHandlersTests.cs::Create_ThoiGianDocAm_MacDinh5Phut` |

### 3.2 `UpdateArticleHandler`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `ART-UT-009` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Update_BaiKhongTonTai_TraVeFalse` | Id 999 | `false` (controller trả 404) | [BR-07] | ✅ |
| `ART-UT-010` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Update_CapNhatDayDu_KhongDoiSlug` | Bài nháp slug `slug-cu`; DTO đầy đủ, xuất bản | `true`; slug giữ `slug-cu`; mọi trường được trim và cập nhật; `PublishedAt ≈ now` (xuất bản lần đầu); `UpdatedAt ≈ now` | [BR-05] [BR-06] | ✅ |
| `ART-UT-011` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Update_DaXuatBanTruocDo_GiuNgayXuatBanCu` | Bài có `PublishedAt` cũ; cập nhật vẫn xuất bản | `PublishedAt` giữ nguyên | [BR-05] | ✅ |
| `ART-UT-012` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Update_ChuyenVeNhap_KhongDatNgayXuatBan_VaGiuDanhMucTacGiaCuKhiDeTrong` | Bài xuất bản (PublishedAt null); DTO nháp, Category "", Author " ", ReadingTime -1, Tags null | `IsPublished = false`, `PublishedAt = null`; Category, AuthorName giữ cũ; ReadingTime 5; Tags null | [BR-05] [BR-06] | ✅ |

### 3.3 `DeleteArticleHandler`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `ART-UT-013` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Delete_BaiKhongTonTai_TraVeFalse` | Id 999 | `false` | [BR-07] | ✅ |
| `ART-UT-014` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::Delete_XoaMem_DatDeletedAtVaAnKhoiDanhSach` | Bài xuất bản Id 1 | `true`; `DeletedAt` ≠ null, bản ghi vẫn còn; không còn trong `GetArticles` | [BR-07] | ✅ |

### 3.4 `GetArticlesHandler`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `ART-UT-015` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_MacDinh_ChiBaiDaXuatBanChuaXoa_MoiNhatTruoc` | 3 bài xuất bản, 1 nháp, 1 đã xoá | Chỉ 3 bài xuất bản, mới nhất trước; DTO tóm tắt đúng | [BR-01] [BR-08] | ✅ |
| `ART-UT-016` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_SapXep` | InlineData null (newest) → [1,2,3]; "popular"/"POPULAR" → [2,1,3] | Thứ tự đúng | [BR-08] | ✅ |
| `ART-UT-017` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_LocTheoDanhMuc` | InlineData "kỹ năng", " PHỎNG VẤN ", "all", "Tất cả", "", "Không có" | Đúng tập Id từng dòng | [BR-08] | ✅ |
| `ART-UT-018` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_LocTheoTag` | InlineData "CV" (bài nháp / đã xoá cùng tag không lấy), " kỹ thuật " | Đúng tập Id | [BR-01] [BR-08] | ✅ |
| `ART-UT-019` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_TimKiem` | InlineData theo tiêu đề / danh mục, tóm tắt, tag, không tồn tại | Đúng tập Id | [BR-08] | ✅ |
| `ART-UT-020` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_ChuanHoaPhanTrang` | InlineData (0,0)→1/9; (-5,-1)→1/9; (2,100)→2/50; (3,20)→3/20 | `Meta.Page`, `Meta.PageSize` đúng | [BR-08] | ✅ |
| `ART-UT-021` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_PhanTrang_BoQuaDungSoBai` | 5 bài, trang 2 cỡ 2 | Items [3, 2]; `Meta.Total = 5` | [BR-08] | ✅ |
| `ART-UT-022` | `List_PopularCungLuotXem_UuTienNgayXuatBanMoiHon` | 2 bài cùng ViewCount, PublishedAt khác nhau | Bài xuất bản sau đứng trước | [BR-08] | ✅ `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_PopularCungLuotXem_UuTienNgayXuatBanMoiHon` |
| `ART-UT-023` | `List_TagNhieuDauPhanCach_TachDungVaBoRong` | Bài Tags "a; b,, c" | `Tags = ["a","b","c"]` trong `ArticleSummaryDto` | [BR-08] [BR-09] | ✅ `HR.UnitTests/Articles/ArticleHandlersTests.cs::List_TagNhieuDauPhanCach_TachDungVaBoRong` |

### 3.5 `GetArticleBySlugHandler`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `ART-UT-024` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::BySlug_TimThay_TangLuotXemVaTraVeChiTiet` | Bài slug `viet-cv`, ViewCount 9, Tags "cv ; mẹo,, " | DTO đủ trường, Tags ["cv","mẹo"], ViewCount 10 (DB 10); gọi lại → 11 | [BR-09] | ✅ |
| `ART-UT-025` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::BySlug_ChuaCoNgayXuatBanVaKhongCoTag_DungCreatedAtVaTagRong` | PublishedAt null, Tags null | `PublishedAt = CreatedAt`; Tags rỗng | [BR-09] | ✅ |
| `ART-UT-026` | `HR.UnitTests/Articles/ArticleHandlersTests.cs::BySlug_KhongHienThi_TraVeNullVaKhongTangLuotXem` | InlineData "nhap" (chưa xuất bản), "da-xoa" (xoá mềm), "khong-co" | `null`; tổng ViewCount không đổi | [BR-01] [BR-07] [BR-09] | ✅ |
| `ART-UT-027` | `BySlug_SlugHoaThuongVaKhoangTrang_VanTimThay` | Bài slug `viet-cv`; truy vấn "  VIET-CV " | Trả bài `viet-cv`, ViewCount +1 | [BR-09] | ✅ `HR.UnitTests/Articles/ArticleHandlersTests.cs::BySlug_SlugHoaThuongVaKhoangTrang_VanTimThay` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL 8), `ResetDatabaseAsync()` mỗi test; seed bài viết trực tiếp qua `WithDbAsync(db => db.Articles.Add(...))`; Admin `CreateUserAsync(..., TestRoles.SuperAdmin)` (có `article:manage`), NTD `CreateEmployerAsync`, ứng viên `CreateCandidateAsync`, khách `CreateAnonymousClient()`. Lỗi 404 do controller trả trực tiếp `ApiResponse.Fail("NOT_FOUND", ...)`.
**File đề xuất**: `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs`.

### 4.1 `GET /api/v1/articles` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `ART-IT-001` | Khách xem danh sách | 2 bài xuất bản, 1 nháp, 1 đã xoá | `200`, `data.items` 2 bài, `data.meta.total = 2`, mặc định `pageSize = 9` | [BR-01] [BR-08] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetArticles_Khach_ChiBaiXuatBanChuaXoa` |
| `ART-IT-002` | Lọc + sắp xếp + phân trang qua query string | `?category=Kỹ năng mềm&sortBy=popular&page=1&pageSize=100` | `200`; chỉ bài đúng danh mục, ViewCount giảm dần; `meta.pageSize = 50` | [BR-08] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetArticles_LocSapXepPhanTrangQuaQueryString` |
| `ART-IT-003` | Tìm kiếm tiếng Việt trên MySQL | `?search=phỏng vấn` | `200`, bài có "phỏng vấn" ở tiêu đề / tóm tắt / danh mục / tag | [BR-08] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetArticles_TimKiemTiengViet` |

### 4.2 `GET /api/v1/articles/{slug}` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `ART-IT-004` | Xem bài xuất bản | Bài slug `viet-cv`, ViewCount 0 | `200`, `data.contentHtml`, `data.viewCount = 1`; DB `view_count = 1` | [BR-09] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetBySlug_BaiXuatBan_TangLuotXem` |
| `ART-IT-005` | Bài nháp / đã xoá | slug bài nháp; slug bài đã xoá | `404`, `NOT_FOUND`; DB `view_count` không đổi | [BR-01] [BR-07] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetBySlug_NhapDaXoaHoacKhongTonTai_TraVe404` |
| `ART-IT-006` | Slug không tồn tại | `/articles/khong-co` | `404`, `NOT_FOUND` | — | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetBySlug_NhapDaXoaHoacKhongTonTai_TraVe404` |

### 4.3 `GET /api/v1/articles/categories` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `ART-IT-007` | Khách lấy danh mục | GET | `200`, `data` đúng 6 mục cố định theo thứ tự | [BR-10] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetCategories_Khach_Tra6DanhMucCoDinh` |
| `ART-IT-008` | Route cố định ưu tiên hơn `{slug}` | Có bài slug `categories` | GET `/articles/categories` vẫn trả danh sách danh mục (không phải bài) | [BR-10] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::GetCategories_CoBaiSlugCategories_VanTraDanhMuc` |

### 4.4 `POST /api/v1/articles` — permission `article:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `ART-IT-009` | Admin tạo bài | Body đủ trường, `isPublished: true` | `200`, `data` = Id mới; DB có bài slug sinh từ tiêu đề, `author_id` = Admin, `published_at` ≠ null; GET `/articles/{slug}` trả bài | [BR-02] [BR-03] [BR-05] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Create_Admin_TaoBaiXuatBan` |
| `ART-IT-010` | Chưa đăng nhập | Không token | `401`; DB không đổi | [BR-02] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Create_ChuaDangNhap_TraVe401` |
| `ART-IT-011` | NTD / ứng viên | NTD POST | `403`; DB không đổi | [BR-02] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Create_NtdHoacUngVien_TraVe403` |
| `ART-IT-012` | Thiếu trường bắt buộc kiểu không-null | Body không có `title` (null) | `400` (model validation), không `500` | — | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Create_ThieuTitle_TraVe400` |

### 4.5 `PUT /api/v1/articles/{id}` — permission `article:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `ART-IT-013` | Admin sửa bài | Bài tồn tại; đổi tiêu đề | `200`, `data = true`; DB tiêu đề mới, slug giữ nguyên | [BR-06] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Update_Admin_DoiTieuDeGiuSlug` |
| `ART-IT-014` | Bài không tồn tại | id 99999 | `404`, `NOT_FOUND` "Không tìm thấy bài viết để cập nhật." | [BR-07] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Update_KhongTonTai_TraVe404` |
| `ART-IT-015` | Ứng viên | Ứng viên PUT | `403` | [BR-02] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Update_UngVienHoacKhach_BiChan` |
| `ART-IT-016` | Chưa đăng nhập | Không token | `401` | [BR-02] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Update_UngVienHoacKhach_BiChan` |

### 4.6 `DELETE /api/v1/articles/{id}` — permission `article:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `ART-IT-017` | Admin xoá bài | Bài xuất bản | `200`, `data = true`; DB `deleted_at` ≠ null; GET slug → `404`; không còn trong `/sitemap.xml` | [BR-07] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Delete_Admin_XoaMemVaAnKhoiSitemap` |
| `ART-IT-018` | Bài không tồn tại | id 99999 | `404`, `NOT_FOUND` | [BR-07] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Delete_KhongTonTai_TraVe404` |
| `ART-IT-019` | NTD | NTD DELETE | `403`; DB không đổi | [BR-02] | ✅ `HR.IntegrationTests/Articles/ArticlesControllerIntegrationTests.cs::Delete_NhaTuyenDung_TraVe403` |

---

## 5. Frontend Tests

### 5.1 `articles.service.ts`

**File đề xuất**: `frontend/src/app/core/services/articles.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `ART-FE-001` | `getArticles(params)` | `getArticles_WhenCalled_ShouldCallApiGetWithParams` | `api.get('/articles', { params })`, trả `res.data.data` | ✅ `frontend/src/app/core/services/articles.service.spec.ts::getArticles_WhenCalled_ShouldCallApiGetWithParams` |
| `ART-FE-002` | `getArticles(params)` | `getArticles_KhongCoData_TraKetQuaRongMacDinh` | `res.data.data` undefined → `{ items: [], meta: { page: 1, pageSize: 9, total: 0, totalPages: 0 } }` | ✅ `frontend/src/app/core/services/articles.service.spec.ts::getArticles_KhongCoData_TraKetQuaRongMacDinh` |
| `ART-FE-003` | `getArticleBySlug(slug)` | `getArticleBySlug_WhenCalled_ShouldCallApiGetWithSlug` | `api.get('/articles/viet-cv')`, trả `res.data.data` | ✅ `frontend/src/app/core/services/articles.service.spec.ts::getArticleBySlug_WhenCalled_ShouldCallApiGetWithSlug` |
| `ART-FE-004` | `getCategories()` | `getCategories_WhenCalled_ShouldReturnList` | `api.get('/articles/categories')`, trả mảng; không có data → `[]` | ✅ `frontend/src/app/core/services/articles.service.spec.ts::getCategories_WhenCalled_ShouldReturnList` |

### 5.2 Component (khuyến khích)

| ID | Component | Test case | Kỳ vọng | TT |
|----|-----------|-----------|---------|----|
| `ART-FE-005` | `features/blog/pages/BlogDetailPage.tsx` | `contentHtml` chứa `<script>` và `onerror=` | Nội dung render không chứa script / thuộc tính sự kiện (DOMPurify) | ✅ `frontend/src/app/features/blog/pages/BlogDetailPage.spec.tsx::contentHtmlCoScriptVaOnerror_DuocLamSachTruocKhiRender` |
| `ART-FE-006` | `features/blog/pages/BlogDetailPage.tsx` | API trả 404 | Hiện trạng thái không tìm thấy bài viết, không crash | ✅ `frontend/src/app/features/blog/pages/BlogDetailPage.spec.tsx::api404_HienKhongTimThayBaiViet` |
| `ART-FE-007` | `features/blog/pages/BlogListPage.tsx` | Chọn danh mục / tìm kiếm / đổi trang | Gọi `getArticles` với đúng `category`, `search`, `page` | ✅ `frontend/src/app/features/blog/pages/BlogListPage.spec.tsx::chonDanhMucTimKiemDoiTrang_GoiGetArticlesDungThamSo` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (tạo theo mục 7 nếu chưa có): Admin `admin@hr.local`; NTD `hr.a@congtya.vn`. Chưa có giao diện quản trị bài viết ở FE → thao tác ghi thực hiện qua Swagger / Postman (`/swagger`).

### ART-E2E-01 Đọc cẩm nang công khai [BR-01, BR-08, BR-09, BR-10]
- [ ] Khách (chưa đăng nhập) mở `/blog` → danh sách bài đã xuất bản, mới nhất trước, 9 bài/trang
- [ ] Chọn danh mục "Bí quyết viết CV" → chỉ bài thuộc danh mục; chọn "Tất cả" → toàn bộ
- [ ] Tìm "phỏng vấn" → bài khớp tiêu đề / tóm tắt / tag
- [ ] Đổi sắp xếp "Phổ biến" → bài nhiều lượt xem lên đầu
- [ ] Mở một bài → nội dung, tag, thời gian đọc hiển thị; F5 → lượt xem tăng 1
- [ ] Trang chủ hiển thị 3 bài mới nhất
- **Kỳ vọng**: không hiện bài nháp / đã xoá ở bất kỳ đâu.

### ART-E2E-02 Admin tạo – sửa – xoá bài [BR-02 → BR-07]
- [ ] Admin `POST /api/v1/articles` tiêu đề "Bí quyết phỏng vấn", `isPublished: false` → trả Id; `/blog` chưa có bài
- [ ] `PUT` cùng bài với `isPublished: true` → bài xuất hiện ở `/blog`, URL `/blog/bi-quyet-phong-van`
- [ ] Tạo bài thứ 2 cùng tiêu đề → slug `bi-quyet-phong-van-1`
- [ ] `PUT` đổi tiêu đề bài 1 → URL không đổi
- [ ] `DELETE` bài 1 → `/blog/bi-quyet-phong-van` báo không tồn tại; sitemap không còn URL này

### ART-E2E-03 Phân quyền ghi [BR-02]
- [ ] Không token gọi `POST /api/v1/articles` → `401`
- [ ] Token NTD gọi `POST`, `PUT`, `DELETE` → `403`

### ART-E2E-04 An toàn nội dung [BR-11]
- [ ] Admin tạo bài có `contentHtml` chứa `<img src=x onerror=alert(1)>` và `<script>alert(1)</script>`
- [ ] Mở bài trên `/blog/...`
- **Kỳ vọng**: không có hộp thoại alert; nội dung còn lại hiển thị bình thường.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / roles | 1 Super Admin (có `article:manage`); 1 NTD; 1 ứng viên |
| `articles` | ≥ 10 bài xuất bản thuộc ít nhất 3 danh mục trong 6 danh mục cố định, ViewCount khác nhau, Tags có `,` và `;`; 1 bài nháp; 1 bài đã xoá mềm; 1 bài `PublishedAt = null`; 1 bài slug `categories` (ca ART-IT-008) |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Mọi ca ⏳ mục 3 viết xong và pass; 5 handler giữ 100% line, ≥ 90% branch
- [ ] Mọi ca mục 4 pass trên Testcontainers MySQL (6 endpoint)
- [ ] `articles.service.spec.ts` có đủ ca mục 5.1
- [ ] E2E mục 6 pass 100%, đặc biệt ART-E2E-04 (không thực thi script)
- [ ] Không có `console.error` ở `/blog`, `/blog/:slug`, trang chủ
- [ ] PR được ít nhất 1 dev khác review
- [ ] Các câu hỏi mục 9 đã được chốt

---

## 9. Open Questions

- [ ] **Chưa có validator**: `CreateArticleCommand` / `UpdateArticleCommand` không có FluentValidation. Tiêu đề / tóm tắt rỗng ("") vẫn được lưu (slug ngẫu nhiên); `null` chỉ bị chặn nhờ kiểm tra non-nullable của MVC. Có cần validator (Title, Summary, ContentHtml bắt buộc; độ dài tối đa; ReadingTime ≥ 0; Category thuộc 6 danh mục)? Nếu có → thêm `BUG-ART-NN` và ca 🐞 tương ứng.
- [ ] **Sửa / xoá bài đã xoá mềm**: `Article` không có query filter toàn cục và `UpdateArticleHandler`/`DeleteArticleHandler` không lọc `DeletedAt` → PUT bài đã xoá trả `200`, DELETE lần 2 trả `200` và ghi đè `DeletedAt`. Hành vi mong muốn có phải `404` (giống MasterData, Jobs) không?
- [ ] **Danh mục cố định** trong controller (6 mục) không ràng buộc với `Category` khi tạo bài và khác giá trị mặc định "Kinh nghiệm nghề nghiệp" (không nằm trong 6 mục) → bài mặc định không lọc được theo danh mục nào. Có chuyển danh mục sang `master_data_categories` (type `ARTICLE_CATEGORY`) không?
- [ ] **Slug `categories`** trùng route cố định → bài có slug này không bao giờ mở được. Có chặn slug dành riêng khi tạo không?
- [ ] **Lượt xem**: mỗi lần GET chi tiết tăng ViewCount (kể cả bot, F5 liên tục, request song song có thể mất lượt). Có cần chống đếm trùng như `TrackView` của tin tuyển dụng (10 giây / IP)?
- [ ] `PublishedAt` khi tạo / sửa dùng `DateTime.Now` thay vì `IDateTimeProvider` → unit test phải so gần đúng (`BeCloseTo`). Có chuyển sang `IDateTimeProvider` không?
- [ ] Chưa có trang quản trị bài viết ở FE; `articles.service.ts` không có create/update/delete. Có nằm trong phạm vi phát hành?

---

## 10. Checklist hoàn thành

- [ ] 6 endpoint `ArticlesController` có integration test theo mục 4
- [ ] 5 handler có unit test đầy đủ nhánh
- [ ] Mọi BR mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Vòng đời bài viết (nháp → xuất bản → sửa → xoá mềm) có test
- [ ] Manual E2E checklist cover hết luồng chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

Không có lỗi đã biết cho module ART trong danh sách lỗi chung (Phụ lục G2). Các điểm nghi vấn chờ quyết định ở mục 9 (thiếu validator, sửa / xoá bài đã xoá mềm); khi được xác nhận là lỗi sẽ thêm `BUG-ART-NN` vào bảng dưới.

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| — | — | — | — | — | — | — |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | ART-UT-015, 018, 026 | ART-IT-001, 005 | ART-E2E-01 |
| [BR-02] | — (kiểm ở pipeline phân quyền) | ART-IT-009, 010, 011, 015, 016, 019 | ART-E2E-02, 03 |
| [BR-03] | ART-UT-001 → 005, 007 | ART-IT-009 | ART-E2E-02 |
| [BR-04] | ART-UT-001, 006, 008 | — | — |
| [BR-05] | ART-UT-001, 006, 010, 011, 012 | ART-IT-009 | ART-E2E-02 |
| [BR-06] | ART-UT-010, 012 | ART-IT-013 | ART-E2E-02 |
| [BR-07] | ART-UT-007, 009, 013, 014, 026 | ART-IT-005, 014, 017, 018 | ART-E2E-02 |
| [BR-08] | ART-UT-015 → 023 | ART-IT-001, 002, 003 | ART-E2E-01 |
| [BR-09] | ART-UT-023 → 027 | ART-IT-004 | ART-E2E-01 |
| [BR-10] | — | ART-IT-007, 008 | ART-E2E-01 |
| [BR-11] | — | — | ART-E2E-04 (FE: ART-FE-005) |
