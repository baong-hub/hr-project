# 05 — Test Plan: Việc làm đã lưu (Saved Jobs)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Việc làm đã lưu (đã có + chưa viết). Khi triển khai chỉ đổi ký hiệu cột TT, không sửa nội dung ca.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `02-data-model.md`, `03-api-contract.md`, `04-ui-spec.md` (bản 1.0; mã module trong 03 là `SAV`, tài liệu này dùng `SAVE` theo quy chuẩn chung — xem mục 9).
> **Phạm vi code**: `backend/src/HR.Application/SavedJobs/**` (`Commands/ToggleSaveJob` — handler + validator, `Queries/GetSavedJobs`, `Dtos/SavedJobDtos.cs`); `backend/src/HR.API/Controllers/SavedJobsController.cs`; bảng `saved_jobs` (`SavedJobConfiguration.cs`, khoá chính `(CandidateId, JobId)`); FE `frontend/src/app/core/services/saved-job.service.ts`, trang `features/saved-jobs/pages/SavedJobListPage.tsx`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `SAVE` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | `ToggleSaveJobHandler`, `ToggleSaveJobValidator`, `GetSavedJobsHandler` | xUnit + FluentAssertions + NSubstitute + EF Core InMemory (`ApplicationDbContext`) | ✅ |
| Integration (BE) | `POST /api/v1/jobs/{id}/save`, `GET /api/v1/jobs/saved` | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `saved-job.service.ts` | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `SavedJobListPage`, nút lưu tin ở `JobListPage` / `JobDetailPage` | Vitest + React Testing Library | 🟡 |
| E2E | Lưu / bỏ lưu / xem danh sách / tin hết hạn | Thủ công theo mục 6 | ✅ (manual) |

**Mock thật dùng trong unit test**: `IApplicationDbContext` = `ApplicationDbContext` InMemory, `ICurrentUserService` (UserId), `IDateTimeProvider` (Now).

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch** (không có nhánh không thể xảy ra).
- Integration: mỗi endpoint ≥ 1 happy + 2 error path (401/403/404/400).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Chỉ ứng viên đã đăng nhập (có quyền `job:save` và có hồ sơ Candidate) được lưu tin / xem danh sách đã lưu | 01-spec BR-01; `SavedJobsController.cs:24-25, 35-36`; `ToggleSaveJobHandler.cs:32-38`; `GetSavedJobsHandler.cs:30-36` |
| [BR-02] | Tin đã lưu bị hết hạn, bị đóng hoặc bị ẩn vẫn hiển thị trong danh sách đã lưu kèm trạng thái thật (`JobStatus`) | 01-spec BR-02; `GetSavedJobsHandler.cs:42` (`IgnoreQueryFilters`) |
| [BR-03] | Toggle: chưa lưu → thêm bản ghi với `SavedAt = IDateTimeProvider.Now`, trả `IsSaved = true`; đã lưu → xoá vật lý, trả `IsSaved = false` | `ToggleSaveJobHandler.cs:49-76` |
| [BR-04] | Chỉ lưu được tin đang tồn tại (chưa xoá mềm) → `404 JOB_NOT_FOUND` | `ToggleSaveJobHandler.cs:40-47` (query filter toàn cục `DeletedAt == null` của Job) |
| [BR-05] | Danh sách chỉ gồm tin của ứng viên hiện tại, sắp xếp `SavedAt` giảm dần; `page < 1 → 1`, `pageSize` kẹp trong [1, 100] | `GetSavedJobsHandler.cs:39-58` |
| [BR-06] | `JobId` phải > 0 | `ToggleSaveJobValidator.cs:9-11` |
| [BR-07] | Mỗi cặp (ứng viên, tin) có tối đa 1 bản ghi; ghi trùng đồng thời → `409 DUPLICATE_ENTRY` (không 500) | `SavedJobConfiguration.cs:14` (PK composite); `ExceptionHandlingMiddleware.cs:156-158` |

### 2.2 Độ phủ hiện tại (coverlet, 2026-12-17)

| Lớp | Line % (unit + integration) | Line % (chỉ unit) | Ghi chú |
|-----|------|------|---------|
| `ToggleSaveJobHandler` | 100% | 95% | Nhánh `JOB_NOT_FOUND` chỉ chạy qua integration |
| `ToggleSaveJobValidator` | 100% | 0% | Chưa có unit test validator |
| `GetSavedJobsHandler` | 96.5% | 0% | Thiếu nhánh `PERMISSION_DENIED` (người có quyền nhưng không phải ứng viên); không có unit test |
| `SavedJobsController` | 80% | — | Chưa có integration cho POST lưu thành công |

Khoảng trống: toàn bộ unit test của `GetSavedJobsHandler` và validator; integration cho lưu/bỏ lưu thành công, phân quyền NTD/Admin, phân trang.

---

## 3. Unit Tests (Backend)

### 3.1 `ToggleSaveJobHandler`

**File**: `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs`
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService`, `IDateTimeProvider`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SAVE-UT-001` | `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_WhenUserNotCandidate_ShouldThrowForbidden` | UserId = 999 không có bản ghi Candidate | `ForbiddenException` code `PERMISSION_DENIED`; không thêm SavedJob | [BR-01] | ✅ |
| `SAVE-UT-002` | `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_WhenJobNotSaved_ShouldSaveJob` | Ứng viên chưa lưu tin PUBLISHED #1; `IDateTimeProvider.Now = 2026-08-27 12:00` | Trả `{ JobId: 1, IsSaved: true }`; DB có 1 bản ghi `SavedAt = 2026-08-27 12:00` | [BR-03] | ✅ |
| `SAVE-UT-003` | `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_WhenJobAlreadySaved_ShouldUnsaveJob` | Đã lưu tin #1 | Trả `{ JobId: 1, IsSaved: false }`; bản ghi bị xoá khỏi DB | [BR-03] | ✅ |
| `SAVE-UT-004` | `Handle_TinKhongTonTai_NemNotFound` | Ứng viên hợp lệ, JobId = 99999 | `NotFoundException` code `JOB_NOT_FOUND`; không thêm SavedJob | [BR-04] | ✅ `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_TinKhongTonTai_NemNotFound` |
| `SAVE-UT-005` | `Handle_TinDaXoaMem_NemNotFound` | Tin #1 có `DeletedAt` ≠ null | `NotFoundException` code `JOB_NOT_FOUND` | [BR-04] | ✅ `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_TinDaXoaMem_NemNotFound` |
| `SAVE-UT-006` | `Handle_LuuHaiLan_TroVeChuaLuu` | Gọi toggle 2 lần liên tiếp cho cùng tin | Lần 1 `IsSaved = true`, lần 2 `IsSaved = false`; DB 0 bản ghi | [BR-03] | ✅ `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_LuuHaiLan_TroVeChuaLuu` |
| `SAVE-UT-007` | `Handle_BoLuu_KhongAnhHuongUngVienKhac` | Ứng viên A và B cùng lưu tin #1; A bỏ lưu | Chỉ bản ghi của A bị xoá; bản ghi của B còn nguyên | [BR-03] [BR-05] | ✅ `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_BoLuu_KhongAnhHuongUngVienKhac` |
| `SAVE-UT-008` | `Handle_LuuTinHetHanHoacDaDong_VanLuuDuoc` (Theory: EXPIRED, CLOSED, PAUSED) | Tin tồn tại, chưa xoá mềm, trạng thái theo InlineData | `IsSaved = true` (handler chỉ kiểm tra tồn tại) | [BR-04] | ✅ `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobHandlerTests.cs::Handle_LuuTinHetHanHoacDaDong_VanLuuDuoc` |

### 3.2 `ToggleSaveJobValidator`

**File đề xuất**: `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobValidatorTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SAVE-UT-009` | `Validate_JobIdKhongDuong_CoLoi` (Theory: 0, -1) | `JobId` ≤ 0 | Lỗi trên `JobId` "ID tin tuyển dụng không hợp lệ." | [BR-06] | ✅ `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobValidatorTests.cs::Validate_JobIdKhongDuong_CoLoi` |
| `SAVE-UT-010` | `Validate_JobIdDuong_HopLe` (Theory: 1, int.MaxValue) | `JobId` > 0 | `IsValid = true` | [BR-06] | ✅ `HR.UnitTests/SavedJobs/Commands/ToggleSaveJob/ToggleSaveJobValidatorTests.cs::Validate_JobIdDuong_HopLe` |

### 3.3 `GetSavedJobsHandler`

**File đề xuất**: `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs`
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SAVE-UT-011` | `Handle_KhongPhaiUngVien_NemForbidden` | UserId không có Candidate (ví dụ Admin / NTD) | `ForbiddenException` code `PERMISSION_DENIED` | [BR-01] | ✅ `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs::Handle_KhongPhaiUngVien_NemForbidden` |
| `SAVE-UT-012` | `Handle_UngVienChuaLuuTin_TraDanhSachRong` | Ứng viên chưa lưu tin nào | `Items` rỗng, `Meta.Total = 0`, `Page = 1`, `PageSize = 10` | [BR-05] | ✅ `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs::Handle_UngVienChuaLuuTin_TraDanhSachRong` |
| `SAVE-UT-013` | `Handle_CoTinDaLuu_AnhXaDayDuDto` | Lưu tin có lương 10–20tr, City "Hà Nội", công ty có logo | DTO đúng: `JobId`, `Title`, `CompanyName`, `CompanyLogoUrl`, `SalaryFrom/To`, `City`, `ExpiredAt` dạng `yyyy-MM-dd`, `JobStatus` chuỗi enum, `SavedAt` dạng `yyyy-MM-ddTHH:mm:ss` | [BR-05] | ✅ `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs::Handle_CoTinDaLuu_AnhXaDayDuDto` |
| `SAVE-UT-014` | `Handle_NhieuTinDaLuu_SapXepMoiLuuTruoc` | 3 tin lưu ở 3 thời điểm khác nhau | Thứ tự theo `SavedAt` giảm dần | [BR-05] | ✅ `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs::Handle_NhieuTinDaLuu_SapXepMoiLuuTruoc` |
| `SAVE-UT-015` | `Handle_ChiTraTinCuaUngVienHienTai` | Ứng viên A lưu tin 1, B lưu tin 2; A gọi | Chỉ tin 1 | [BR-05] | ✅ `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs::Handle_ChiTraTinCuaUngVienHienTai` |
| `SAVE-UT-016` | `Handle_TinHetHanDongHoacDaXoaMem_VanHienThiKemTrangThai` (Theory: EXPIRED, CLOSED, REJECTED, tin `DeletedAt` ≠ null) | Tin đã lưu chuyển trạng thái / bị ẩn | Vẫn có trong danh sách, `JobStatus` đúng trạng thái thật | [BR-02] | ✅ `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs::Handle_TinHetHanDongHoacDaXoaMem_VanHienThiKemTrangThai` |
| `SAVE-UT-017` | `Handle_PhanTrang_ChuanHoaThamSo` (Theory: (0,0)→1/1; (-2,500)→1/100; (2,2)→2/2 với 5 tin → 2 item) | Page/PageSize theo InlineData | `Meta.Page`, `Meta.PageSize` đúng; `Meta.Total` = tổng số tin đã lưu; số item đúng trang | [BR-05] | ✅ `HR.UnitTests/SavedJobs/Queries/GetSavedJobs/GetSavedJobsHandlerTests.cs::Handle_PhanTrang_ChuanHoaThamSo` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL 8), `ResetDatabaseAsync()` mỗi test; seed bằng `TestDatabaseHelper.CreateCandidateAsync`, `CreateCompanyAsync`, `CreateEmployerAsync`, `NewJob`; client `CreateClientForUserAsync(userId)` (quyền theo DataSeeder: `job:save` ↔ alias `saved-jobs:view`, chỉ vai trò ứng viên có), `CreateAnonymousClient()`.

### 4.1 `POST /api/v1/jobs/{id}/save` — permission `job:save`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SAVE-IT-001` | Tin không tồn tại | Ứng viên POST `/jobs/99999/save` | `404` — `HR.IntegrationTests/SavedJobs/SavedJobsControllerIntegrationTests.cs::ToggleSave_NonExistentJob_ShouldReturn404NotFound` | [BR-04] | ✅ |
| `SAVE-IT-002` | Lưu thành công | Ứng viên, tin PUBLISHED #1 | `200`, `data = { jobId: 1, isSaved: true }`; DB 1 bản ghi `saved_jobs` | [BR-03] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_UngVien_LuuThanhCong` |
| `SAVE-IT-003` | Bỏ lưu | Đã có bản ghi; POST lần nữa | `200`, `isSaved: false`; DB 0 bản ghi | [BR-03] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_DaLuu_BoLuu` |
| `SAVE-IT-004` | Chưa đăng nhập | Không token | `401` | [BR-01] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_ChuaDangNhap_TraVe401` |
| `SAVE-IT-005` | NTD không có quyền | NTD POST | `403`; DB không đổi | [BR-01] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_NhaTuyenDung_TraVe403` |
| `SAVE-IT-006` | Có quyền nhưng không phải ứng viên | Super Admin (có mọi quyền, không có Candidate) POST | `403`, `FORBIDDEN` (middleware dùng mã chung cho ForbiddenException) | [BR-01] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_AdminKhongPhaiUngVien_TraVe403` |
| `SAVE-IT-007` | Tin đã xoá mềm | Tin #1 `deleted_at` ≠ null | `404`, `JOB_NOT_FOUND` | [BR-04] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_TinDaXoaMem_TraVe404` |
| `SAVE-IT-008` | Id ≤ 0 | POST `/jobs/0/save` | `400`, `VALIDATION_FAILED` (`JobId`) | [BR-06] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_IdKhongDuong_TraVe400` |

### 4.2 `GET /api/v1/jobs/saved` — permission `job:save`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `SAVE-IT-009` | Tin đã lưu hết hạn vẫn hiển thị | Ứng viên lưu tin EXPIRED | `200`, 1 item, `jobStatus = "EXPIRED"` — `HR.IntegrationTests/SavedJobs/SavedJobsControllerIntegrationTests.cs::GetSavedJobs_WithExpiredJob_ShouldReturn200OKAndStatusExpired` | [BR-02] | ✅ |
| `SAVE-IT-010` | Chưa đăng nhập | Không token | `401` — `HR.IntegrationTests/SavedJobs/SavedJobsControllerIntegrationTests.cs::GetSavedJobs_WhenAnonymous_ShouldReturn401Unauthorized` | [BR-01] | ✅ |
| `SAVE-IT-011` | Ma trận quyền: khách 401, ứng viên được, NTD 403 | `/api/v1/jobs/saved` theo vai trò | Đúng kết quả — `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` | [BR-01] | ✅ |
| `SAVE-IT-012` | Admin không phải ứng viên | Super Admin GET | `403`, `FORBIDDEN` (middleware dùng mã chung cho ForbiddenException) | [BR-01] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::GetSavedJobs_AdminKhongPhaiUngVien_TraVe403` |
| `SAVE-IT-013` | Tin bị ẩn (xoá mềm) vẫn hiển thị | Tin đã lưu bị đặt `deleted_at` | `200`, vẫn có item, `jobStatus` đúng | [BR-02] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::GetSavedJobs_TinBiXoaMem_VanHienThi` |
| `SAVE-IT-014` | Phân trang + thứ tự | Lưu 3 tin; GET `?page=1&pageSize=2` | `200`, 2 item mới lưu nhất; `meta.total = 3`; `?pageSize=500` → `meta.pageSize = 100` | [BR-05] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::GetSavedJobs_PhanTrangVaThuTu` |
| `SAVE-IT-015` | Không lộ dữ liệu ứng viên khác | Ứng viên A, B mỗi người lưu 1 tin; A GET | Chỉ tin của A | [BR-05] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::GetSavedJobs_KhongLoTinCuaUngVienKhac` |
| `SAVE-IT-016` | Lưu trùng đồng thời | Gửi song song 2 POST `/jobs/1/save` từ cùng ứng viên chưa lưu | Không có response 500; nếu xung đột PK → `409 DUPLICATE_ENTRY`; DB tối đa 1 bản ghi | [BR-07] | ✅ `HR.IntegrationTests/SavedJobs/SavedJobsEndpointsIntegrationTests.cs::ToggleSave_HaiRequestDongThoi_KhongLoi500VaToiDaMotBanGhi` |

---

## 5. Frontend Tests

### 5.1 `saved-job.service.ts`

**File**: `frontend/src/app/core/services/saved-job.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `SAVE-FE-001` | `toggleSave(id)` | `app/core/services/saved-job.service.spec.ts::toggleSave_WhenCalled_ShouldCallApiPost` | `api.post('/jobs/{id}/save')` | ✅ |
| `SAVE-FE-002` | `getSavedJobs(params)` | `app/core/services/saved-job.service.spec.ts::getSavedJobs_WhenCalled_ShouldCallApiGetWithParams` | `api.get('/jobs/saved', { params })` | ✅ |
| `SAVE-FE-003` | `getSavedJobs()` | `getSavedJobs_KhongTruyenThamSo_GoiApiParamsUndefined` | `api.get('/jobs/saved', { params: undefined })` | ✅ `frontend/src/app/core/services/saved-job.service.spec.ts::getSavedJobs_KhongTruyenThamSo_GoiApiParamsUndefined` |
| `SAVE-FE-004` | `toggleSave(id)` | `toggleSave_ApiLoi_NemLoiChoNoiGoi` | Promise reject với lỗi từ `api.post` (không nuốt lỗi) | ✅ `frontend/src/app/core/services/saved-job.service.spec.ts::toggleSave_ApiLoi_NemLoiChoNoiGoi` |

### 5.2 Component (khuyến khích)

| ID | Component | Test case | Kỳ vọng | TT |
|----|-----------|-----------|---------|----|
| `SAVE-FE-005` | `features/saved-jobs/pages/SavedJobListPage.tsx` | Item `jobStatus = EXPIRED`/`CLOSED` | Hiện badge ngưng tuyển, nút "Ứng tuyển" bị vô hiệu hoá | ✅ `frontend/src/app/features/saved-jobs/pages/SavedJobListPage.spec.tsx::jobStatusEXPIREDHoacCLOSED_HienBadgeVaVoHieuNutUngTuyen` |
| `SAVE-FE-006` | `features/saved-jobs/pages/SavedJobListPage.tsx` | Bấm bỏ lưu | Gọi `toggleSave(jobId)`, item biến mất khỏi danh sách | ✅ `frontend/src/app/features/saved-jobs/pages/SavedJobListPage.spec.tsx::bamBoLuu_GoiToggleSaveVaXoaKhoiDanhSach` |
| `SAVE-FE-007` | `features/jobs/pages/JobDetailPage.tsx` | Khách bấm "Lưu tin" | Điều hướng đăng nhập, không gọi API | ✅ `frontend/src/app/features/jobs/pages/JobDetailPage.saveJob.spec.tsx::khachBamLuuTin_DieuHuongDangNhapKhongGoiApi` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (tạo theo mục 7 nếu chưa có): Ứng viên `uv01@gmail.com`, Ứng viên `uv02@gmail.com`, NTD `hr.a@congtya.vn`, Admin `admin@hr.local`.

### SAVE-E2E-01 Lưu và bỏ lưu tin [BR-01, BR-03]
- [ ] Đăng nhập `uv01` → `/jobs` → bấm biểu tượng lưu ở tin "Backend Developer"
- [ ] Biểu tượng chuyển trạng thái "đã lưu"; vào "Việc làm đã lưu" → tin xuất hiện đầu danh sách
- [ ] Bấm lại biểu tượng ở trang chi tiết → tin biến mất khỏi "Việc làm đã lưu"
- **Kỳ vọng**: trạng thái lưu đồng bộ giữa danh sách, chi tiết và trang đã lưu.

### SAVE-E2E-02 Tin đã lưu hết hạn / đóng [BR-02]
- [ ] `uv01` lưu tin X; NTD A đóng tin X (hoặc chờ hết hạn)
- [ ] `uv01` mở "Việc làm đã lưu"
- **Kỳ vọng**: tin X vẫn hiển thị, có badge ngưng tuyển, nút "Ứng tuyển ngay" bị vô hiệu hoá.

### SAVE-E2E-03 Phân quyền [BR-01]
- [ ] Khách bấm lưu tin → chuyển tới trang đăng nhập
- [ ] NTD A gọi `POST /api/v1/jobs/{id}/save` → `403`; menu "Việc làm đã lưu" không hiển thị với NTD
- [ ] Admin gọi `GET /api/v1/jobs/saved` → `403 PERMISSION_DENIED`

### SAVE-E2E-04 Cô lập dữ liệu và phân trang [BR-05]
- [ ] `uv01` lưu 12 tin, `uv02` lưu 1 tin khác
- [ ] `uv01` xem danh sách: trang 1 có 10 tin mới lưu nhất, trang 2 có 2 tin; không thấy tin của `uv02`

### SAVE-E2E-05 Bấm lưu liên tục [BR-07]
- [ ] Bấm nút lưu 5 lần thật nhanh
- **Kỳ vọng**: không có thông báo lỗi hệ thống (500); trạng thái cuối khớp số lần bấm (lẻ = đã lưu).

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `candidates` | 2 ứng viên (`uv01`, `uv02`) |
| `users` / `employers` / `companies` | 1 NTD công ty A (verified); 1 Super Admin (không có Candidate) |
| `jobs` | ≥ 12 tin PUBLISHED còn hạn của công ty A; 1 EXPIRED; 1 CLOSED; 1 tin đã xoá mềm (`deleted_at`) |
| `saved_jobs` | `uv01` đã lưu tin EXPIRED và tin đã xoá mềm (ca BR-02) |
| Permissions | DataSeeder: vai trò ứng viên có `saved-jobs:view` (alias của `job:save`); NTD không có |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Mọi ca ⏳ ở mục 3 đã viết và pass; `ToggleSaveJobHandler`, `ToggleSaveJobValidator`, `GetSavedJobsHandler` 100% line, ≥ 90% branch ở unit test
- [ ] Mọi ca mục 4 pass trên Testcontainers MySQL (2 endpoint, mỗi endpoint ≥ 1 happy + 2 error)
- [ ] E2E mục 6 pass 100%
- [ ] Không có `console.error` ở FE khi lưu / bỏ lưu / xem danh sách
- [ ] PR được ít nhất 1 dev khác review
- [ ] Mục 9 đã được chốt

---

## 9. Open Questions

- [ ] **Mã module**: `03-api-contract.md` dùng `SAV`, quy chuẩn test plan dùng `SAVE`. Đề xuất cập nhật 03 sang `SAVE`.
- [ ] **Lưu tin chưa công khai**: `ToggleSaveJobHandler` chỉ kiểm tra tin tồn tại, nên ứng viên lưu được tin DRAFT / PENDING_REVIEW / REJECTED của bất kỳ công ty nào (đoán Id) và thấy tiêu đề, lương, tên công ty qua `GET /jobs/saved` — lộ tin chưa duyệt. Có nên chỉ cho lưu tin `PUBLISHED` (hoặc PUBLISHED/EXPIRED/CLOSED) và trả `404 JOB_NOT_FOUND` cho tin chưa công khai? Nếu đồng ý → thêm `BUG-SAVE-01` + ca UT/IT tương ứng; SAVE-UT-008 giữ nguyên cho EXPIRED/CLOSED.
- [ ] **Công ty bị xoá mềm**: `GetSavedJobsHandler` join `Companies` có query filter → tin của công ty đã bị ẩn biến mất khỏi danh sách đã lưu, trái với BR-02 ("bị ẩn bởi Admin vẫn hiển thị"). Có coi là lỗi không?
- [ ] **Tin bị xoá mềm**: BR-02 cho hiển thị tin bị ẩn, nhưng trang chi tiết (`GET /jobs/{id}`) trả 404 cho tin đó → FE cần xử lý link chết. Có cần ẩn link/hiển thị "Tin không còn tồn tại"?
- [ ] DTO trả `ExpiredAt`, `SavedAt` dạng chuỗi (không có múi giờ) trong khi các module khác trả `DateTime` — có thống nhất định dạng?

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint trong `03` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler / Validator có unit test
- [ ] Mọi BR mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Chuyển trạng thái lưu ↔ chưa lưu có test (SAVE-UT-002, 003, 006)
- [ ] Manual E2E checklist cover hết user story chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

Không có lỗi đã biết trong danh sách lỗi chung (Phụ lục G2) cho module này. Các điểm nghi vấn chờ quyết định ở mục 9 (lưu tin chưa công khai, công ty bị xoá mềm); khi được xác nhận là lỗi sẽ thêm `BUG-SAVE-NN` vào bảng dưới.

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| — | — | — | — | — | — | — |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | SAVE-UT-001, 011 | SAVE-IT-004, 005, 006, 010, 011, 012 | SAVE-E2E-03 |
| [BR-02] | SAVE-UT-016 | SAVE-IT-009, 013 | SAVE-E2E-02 |
| [BR-03] | SAVE-UT-002, 003, 006, 007 | SAVE-IT-002, 003 | SAVE-E2E-01 |
| [BR-04] | SAVE-UT-004, 005, 008 | SAVE-IT-001, 007 | — |
| [BR-05] | SAVE-UT-007, 012 → 015, 017 | SAVE-IT-014, 015 | SAVE-E2E-04 |
| [BR-06] | SAVE-UT-009, 010 | SAVE-IT-008 | — |
| [BR-07] | — | SAVE-IT-016 | SAVE-E2E-05 |
