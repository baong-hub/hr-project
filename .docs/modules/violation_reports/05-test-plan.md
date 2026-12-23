# 05 — Test Plan: Báo cáo vi phạm (Violation Reports)

> **Purpose**: Đặc tả đích toàn bộ test case của chức năng người dùng báo cáo tin tuyển dụng/doanh nghiệp vi phạm và quản trị viên xử lý báo cáo (kèm tuỳ chọn ẩn đối tượng vi phạm). Dev chỉ viết test/sửa code theo tài liệu; khi xong đổi ký hiệu TT.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có bộ 01–04 riêng; yêu cầu gốc nằm ở `.docs/modules/reports/01-feature-spec.md` US-02, US-03. Test plan này là nguồn đặc tả hành vi (BR định nghĩa ở mục 2.1).
> **Phạm vi code**: `backend/src/HR.Application/ViolationReports/**` (CreateViolationReport + Validator, ResolveViolationReport, GetViolationReports), `backend/src/HR.Infrastructure/Persistence/Configurations/ViolationReportConfiguration.cs`; `HR.API/Controllers/ViolationReportsController.cs`; FE `frontend/src/app/core/services/moderation.service.ts` (`resolveReport`), nút "Báo cáo vi phạm" trong `features/jobs/pages/JobDetailPage.tsx`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `VIO` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 3 handler + 1 validator; DbContext = EF Core InMemory, mock `ICurrentUserService` | xUnit + FluentAssertions + NSubstitute | ✅ |
| Integration (BE) | 3 endpoint `/api/v1/violation-reports`; ràng buộc cột/khoá ngoại MySQL (chỉ lộ ra trên DB thật) | xUnit + `HrApiFactory` + Testcontainers MySQL | ✅ |
| Unit (FE) | `moderationService.resolveReport` | Vitest | ✅ |
| Component (FE) | Nút báo cáo trên `JobDetailPage` | Vitest + React Testing Library | 🟡 |
| E2E | Ứng viên báo cáo → Admin xử lý (có/không ẩn đối tượng) | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: 100% line, ≥ 90% branch. Không có nhánh không thể xảy ra.
- Integration: mỗi endpoint ≥ 1 happy + 2 error path (401/403/404/400).
- Các lỗi về độ dài cột và khoá ngoại chỉ tái hiện được trên MySQL → bắt buộc có integration test (InMemory không kiểm tra `HasMaxLength`/FK).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Người dùng đã đăng nhập gửi báo cáo vi phạm cho một tin tuyển dụng (`JOB`) hoặc doanh nghiệp (`COMPANY`); báo cáo tạo ra ở trạng thái `PENDING`, trả `201`. Chưa đăng nhập → 401. | `reports/01-feature-spec.md` US-02; `ViolationReportsController.cs:17-28`, `CreateViolationReportCommand.cs:58-67` |
| [BR-02] | Lý do bắt buộc (không rỗng/khoảng trắng), tối đa 255 ký tự; mô tả tối đa 1000 ký tự; `TargetId > 0`; lý do/mô tả được cắt khoảng trắng hai đầu, mô tả rỗng → null. | `CreateViolationReportValidator.cs`, `CreateViolationReportCommand.cs:25-28, 63-64` |
| [BR-03] | Đối tượng bị báo cáo phải tồn tại và chưa bị ẩn: tin không có/đã xoá → 404 `JOB_NOT_FOUND`; doanh nghiệp không có/đã xoá → 404 `COMPANY_NOT_FOUND`. Người gửi không tồn tại → 404 `USER_NOT_FOUND`. | `CreateViolationReportCommand.cs:30-56` |
| [BR-04] | Chỉ ứng viên (có bản ghi `candidates`) gửi được báo cáo; NTD/Admin nhận `403 VIOLATION_REPORT_CANDIDATE_ONLY` (sửa BUG-VIO-01). Tên người gửi: họ tên ứng viên → họ tên người dùng → username → "Ứng viên". | `CreateViolationReportCommand.cs` |
| [BR-05] | Chỉ người có `job:moderate` hoặc `user-role:view` xem danh sách báo cáo; chỉ người có `job:moderate` hoặc `user-role:manage` xử lý báo cáo (Admin, không phải NTD). Thiếu quyền → 403. | `ViolationReportsController.cs:33-50`, `RequirePermissionAttribute.cs:8` (nhiều mã quyền = chỉ cần một) |
| [BR-06] | Danh sách báo cáo: bỏ báo cáo đã xoá mềm, lọc theo trạng thái, mới nhất trước; `page ≤ 0` → 1, `pageSize ≤ 0` → 20, tối đa 100; tên đối tượng lấy từ tin/doanh nghiệp, không còn thì "Tin tuyển dụng #id"/"Doanh nghiệp #id"; tên người gửi/người xử lý rỗng hoặc null phải lùi về giá trị kế tiếp (họ tên → username → "Ứng viên"). | `GetViolationReportsQuery.cs:23-63` |
| [BR-07] | Xử lý báo cáo: báo cáo không tồn tại/đã xoá → 404 `REPORT_NOT_FOUND`; cập nhật trạng thái, ghi chú xử lý (cắt khoảng trắng), người xử lý = người đăng nhập; `HideTarget = true`: tin → `CLOSED` + xoá mềm, doanh nghiệp → bỏ xác thực + xoá mềm; đối tượng không còn thì vẫn xử lý báo cáo. Ghi chú xử lý tối đa 1000 ký tự (đề xuất, xem BUG-VIO-02). | `ResolveViolationReportCommand.cs:16-50` |
| [BR-08] | Dữ liệu lưu được trên MySQL: độ dài cột `reason`/`resolution` phải ≥ giới hạn validator; khoá ngoại `reporter_id` phải chấp nhận mọi người dùng hợp lệ (BR-04). Không có tình huống nhập hợp lệ nào trả 500. | `ViolationReportConfiguration.cs:35-62` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `CreateViolationReportCommandHandler` | 100% | |
| `CreateViolationReportValidator` | 100% | Chưa có ca biên 255/256, 1000/1001 |
| `ResolveViolationReportCommandHandler` | 100% | |
| `GetViolationReportsQueryHandler` | 100% | |
| `ViolationReportsController` | 0% | Chưa có integration test |

Khoảng trống: handler phủ đủ dòng nhưng cả 3 lỗi đã biết đều chỉ lộ ra trên MySQL hoặc với dữ liệu tên rỗng; toàn bộ endpoint chưa có integration test.

---

## 3. Unit Tests (Backend)

### 3.1 `CreateViolationReportCommandHandler`

**File**: `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs`, `HR.UnitTests/ViolationReports/ViolationReportsTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService` (UserId)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `VIO-UT-001` | `CreateViolationReport_WithValidJobTarget_ShouldCreatePendingReport` | Ứng viên báo cáo tin đang tồn tại | Lưu 1 báo cáo `PENDING`, DTO có TargetTitle = tiêu đề tin | [BR-01] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsTests.cs::CreateViolationReport_WithValidJobTarget_ShouldCreatePendingReport` |
| `VIO-UT-002` | `CreateViolationReport_BaoCaoCongTy_LuuChoXuLyVaTraTenCongTy` | Ứng viên báo cáo doanh nghiệp, lý do/mô tả có khoảng trắng hai đầu | DTO + DB: ReporterId, ReporterName = họ tên ứng viên, TargetTitle = tên công ty, Reason/Description đã trim, `PENDING` | [BR-01] [BR-02] [BR-04] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_BaoCaoCongTy_LuuChoXuLyVaTraTenCongTy` |
| `VIO-UT-003` | `CreateViolationReport_KhongCoMoTa_MoTaNull` | Không truyền mô tả | `Description = null`, TargetTitle đúng | [BR-02] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_KhongCoMoTa_MoTaNull` |
| `VIO-UT-004` | `CreateViolationReport_LyDoRong_NemInvalidReason` | Theory: `""`, `"   "` | `BadRequestException` code `INVALID_REASON`; không lưu | [BR-02] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_LyDoRong_NemInvalidReason` |
| `VIO-UT-005` | `CreateViolationReport_NguoiDungKhongTonTai_NemNotFound` | UserId = 999 không có User/Candidate | `NotFoundException` code `USER_NOT_FOUND`; DB không có báo cáo | [BR-03] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_NguoiDungKhongTonTai_NemNotFound` |
| `VIO-UT-006` | `CreateViolationReport_DoiTuongKhongTonTai_NemNotFound` | Theory: (JOB → `JOB_NOT_FOUND`), (COMPANY → `COMPANY_NOT_FOUND`), TargetId = 12345 | `NotFoundException` đúng code | [BR-03] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_DoiTuongKhongTonTai_NemNotFound` |
| `VIO-UT-007` | `CreateViolationReport_DoiTuongDaBiAn_NemNotFound` | Theory: JOB, COMPANY đã xoá mềm | `NotFoundException` | [BR-03] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_DoiTuongDaBiAn_NemNotFound` |
| `VIO-UT-008` | `CreateViolationReport_KhongPhaiUngVien_NemForbidden` | User NTD/Admin không có bản ghi Candidate | `ForbiddenException` `VIOLATION_REPORT_CANDIDATE_ONLY`; DB không có báo cáo | [BR-04] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_KhongPhaiUngVien_NemForbidden` |
| `VIO-UT-009` | `CreateViolationReport_NguoiDungKhongCoHoTen_TenLaUsername` | Ứng viên có Candidate.FullName = "", User.FullName = null, Username = "hr01" (người không phải ứng viên nay bị chặn 403 theo BUG-VIO-01) | ReporterName = "hr01" | [BR-04] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_NguoiDungKhongCoHoTen_TenLaUsername` |
| `VIO-UT-010` | `CreateViolationReport_UngVienHoTenRong_LuiVeTenNguoiDung` | Candidate.FullName = "", User.FullName = "Phạm Dũng" | ReporterName = "Phạm Dũng" (không trả chuỗi rỗng) | [BR-04] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::CreateViolationReport_UngVienHoTenRong_LuiVeTenNguoiDung` |

### 3.2 `CreateViolationReportValidator`

**File**: `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs`   **Phụ thuộc mock**: không

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `VIO-UT-011` | `Should_Have_Error_When_Reason_Is_Empty` | `Reason = ""` | Lỗi trên `Request.Reason` | [BR-02] | ✅ `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs::Should_Have_Error_When_Reason_Is_Empty` |
| `VIO-UT-012` | `Should_Have_Error_When_TargetId_Is_Zero` | `TargetId = 0` | Lỗi "ID đối tượng báo cáo không hợp lệ." | [BR-02] | ✅ `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs::Should_Have_Error_When_TargetId_Is_Zero` |
| `VIO-UT-013` | `Should_Pass_When_Request_Is_Valid` | Request hợp lệ | Không có lỗi | [BR-02] | ✅ `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs::Should_Pass_When_Request_Is_Valid` |
| `VIO-UT-014` | `Validate_RequestNull_CoLoi` | `Request = null` | Lỗi "Yêu cầu báo cáo vi phạm không được để trống."; không ném NullReferenceException | [BR-02] | ✅ `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs::Validate_RequestNull_CoLoi` |
| `VIO-UT-015` | `Validate_DoDaiLyDo_BienTren` | Theory: 255 ký tự → hợp lệ; 256 ký tự → lỗi "…không được vượt quá 255 ký tự." | Đúng theo độ dài | [BR-02] | ✅ `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs::Validate_DoDaiLyDo_BienTren` |
| `VIO-UT-016` | `Validate_DoDaiMoTa_BienTren` | Theory: 1000 → hợp lệ; 1001 → lỗi; null → hợp lệ | Đúng theo độ dài | [BR-02] | ✅ `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs::Validate_DoDaiMoTa_BienTren` |
| `VIO-UT-017` | `Validate_TargetIdAm_CoLoi` | `TargetId = -1` | Lỗi trên `Request.TargetId` | [BR-02] | ✅ `HR.UnitTests/ViolationReports/CreateViolationReportValidatorTests.cs::Validate_TargetIdAm_CoLoi` |

### 3.3 `ResolveViolationReportCommandHandler`

**File**: `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs`, `HR.UnitTests/ViolationReports/ViolationReportsTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `VIO-UT-018` | `ResolveViolationReport_KhongTonTaiHoacDaXoa_NemNotFound` | Id không có; báo cáo đã xoá mềm | `NotFoundException` code `REPORT_NOT_FOUND` | [BR-07] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::ResolveViolationReport_KhongTonTaiHoacDaXoa_NemNotFound` |
| `VIO-UT-019` | `ResolveViolationReport_KhongAnDoiTuong_ChiCapNhatBaoCao` | `HideTarget = false`, Resolution "  Đã nhắc nhở  " | Trả true; Status RESOLVED, Resolution trim, ResolvedById = Admin; tin giữ PUBLISHED, chưa xoá | [BR-07] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::ResolveViolationReport_KhongAnDoiTuong_ChiCapNhatBaoCao` |
| `VIO-UT-020` | `ResolveViolationReport_WithHideTargetTrue_ShouldCloseJob` | Báo cáo JOB, `HideTarget = true` | Tin → CLOSED, DeletedAt có giá trị | [BR-07] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsTests.cs::ResolveViolationReport_WithHideTargetTrue_ShouldCloseJob` |
| `VIO-UT-021` | `ResolveViolationReport_AnCongTy_BoXacThucVaAnCongTy` | Báo cáo COMPANY, `HideTarget = true`, Resolution null | Công ty IsVerified = false, DeletedAt có giá trị; Resolution null; tin của công ty không bị đụng tới | [BR-07] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::ResolveViolationReport_AnCongTy_BoXacThucVaAnCongTy` |
| `VIO-UT-022` | `ResolveViolationReport_AnDoiTuongKhongConTonTai_VanXuLyBaoCao` | Theory: JOB, COMPANY với TargetId không còn | Trả true, báo cáo RESOLVED; tin/công ty khác không bị xoá | [BR-07] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::ResolveViolationReport_AnDoiTuongKhongConTonTai_VanXuLyBaoCao` |
| `VIO-UT-023` | `ResolveViolationReportValidator_GhiChuQua1000KyTu_CoLoi` | Resolution 1000 → hợp lệ; 1001 → lỗi (qua `ResolveViolationReportValidator`) | `ValidationException` → 400 `VALIDATION_FAILED`; báo cáo không đổi | [BR-07] [BR-08] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::ResolveViolationReportValidator_GhiChuQua1000KyTu_CoLoi` |

### 3.4 `GetViolationReportsQueryHandler`

**File**: `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `VIO-UT-024` | `GetViolationReports_DanhSach_MoiNhatTruocVaAnhXaTenDoiTuong` | 5 báo cáo (1 đã xoá), tin/công ty còn và không còn, người xử lý có/không họ tên | Total 4, mới nhất trước; TargetTitle "Doanh nghiệp #888", "Tin tuyển dụng #777", tên công ty, tiêu đề tin; ResolvedByName = họ tên / username / null | [BR-06] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::GetViolationReports_DanhSach_MoiNhatTruocVaAnhXaTenDoiTuong` |
| `VIO-UT-025` | `GetViolationReports_LocTheoTrangThai_ChiTraTrangThaiDo` | Status = RESOLVED | Chỉ báo cáo RESOLVED | [BR-06] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::GetViolationReports_LocTheoTrangThai_ChiTraTrangThaiDo` |
| `VIO-UT-026` | `GetViolationReports_PhanTrang_ChuanHoaThamSoVaTinhTongTrang` | Theory (page, size → page, size, số item, tổng trang): (2,2→2,2,2,3), (3,2→3,2,1,3), (0,0→1,20,5,1), (−3,−1→1,20,5,1) | Đúng meta | [BR-06] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::GetViolationReports_PhanTrang_ChuanHoaThamSoVaTinhTongTrang` |
| `VIO-UT-027` | `GetViolationReports_KhongCoBaoCao_TraRongVaKhongCoTrang` | DB trống | Items rỗng, Total 0, TotalPages 0 | [BR-06] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::GetViolationReports_KhongCoBaoCao_TraRongVaKhongCoTrang` |
| `VIO-UT-028` | `GetViolationReports_HoTenRong_LuiVeGiaTriKeTiep` | Candidate.FullName = "", User.FullName = "Phạm Dũng"; người xử lý FullName = "", Username = "kiemduyet" | ReporterName = "Phạm Dũng"; ResolvedByName = "kiemduyet" (không trả chuỗi rỗng) | [BR-06] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::GetViolationReports_HoTenRong_LuiVeGiaTriKeTiep` |
| `VIO-UT-029` | `GetViolationReports_PageSizeQuaLon_GioiHan100` | `pageSize = 10000` | PageSize = 100 (đồng nhất với các danh sách khác) | [BR-06] | ✅ `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs::GetViolationReports_PageSizeQuaLon_GioiHan100` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL), `ResetDatabaseAsync`; client theo vai trò từ DataSeeder (Super Admin có `job:moderate`; NTD và ứng viên không có). Thư mục đề xuất: `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs`.

### 4.1 `POST /api/v1/violation-reports` — `[Authorize]` (mọi người dùng đã đăng nhập)

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `VIO-IT-001` | Ứng viên báo cáo tin | Ứng viên; body `{ targetType: "JOB", targetId: <tin PUBLISHED>, reason: "Yêu cầu nộp phí" }` | `201`, `data.status = "PENDING"`, `data.targetTitle` = tiêu đề tin; DB có 1 bản ghi | [BR-01] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::CreateReport_UngVienBaoCaoTin_TraVe201` |
| `VIO-IT-002` | Chưa đăng nhập | Client ẩn danh | `401`; DB không có bản ghi | [BR-01] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::CreateReport_ChuaDangNhap_TraVe401` |
| `VIO-IT-003` | Lý do rỗng | `reason: ""` | `400`, `VALIDATION_FAILED`, `details[].field` chứa `Reason` | [BR-02] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::CreateReport_LyDoRong_TraVe400` |
| `VIO-IT-004` | Tin không tồn tại | `targetId: 999999` | `404`, `JOB_NOT_FOUND` | [BR-03] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::CreateReport_TinKhongTonTai_TraVe404` |
| `VIO-IT-005` | Lý do dài 51–255 ký tự | Ứng viên; `reason` 200 ký tự (hợp lệ theo validator) | `201`, lưu đủ 200 ký tự | [BR-02] [BR-08] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::CreateReport_LyDo200KyTu_LuuDayDu` |
| `VIO-IT-006` | NTD gửi báo cáo | Client NTD (không có bản ghi `candidates`) báo cáo doanh nghiệp khác | `403`, `FORBIDDEN` (middleware trả mã chung; thông điệp "Chỉ ứng viên mới được gửi báo cáo vi phạm."); DB không có báo cáo | [BR-04] [BR-08] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::CreateReport_NhaTuyenDungGui_TraVe403` |
| `VIO-IT-007` | Admin gửi báo cáo | Client Super Admin báo cáo tin | `403`, `FORBIDDEN` (thông điệp "Chỉ ứng viên…"); DB không có báo cáo | [BR-04] [BR-08] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::CreateReport_AdminGui_TraVe403` |

### 4.2 `GET /api/v1/violation-reports` — permission `job:moderate` hoặc `user-role:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `VIO-IT-008` | Admin xem danh sách | Seed 3 báo cáo (2 PENDING, 1 RESOLVED); `?status=PENDING&page=1&pageSize=10` | `200`, `data.items` 2 phần tử, mới nhất trước, `data.totalCount = 2` | [BR-05] [BR-06] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::GetReports_Admin_LocTheoTrangThai` |
| `VIO-IT-009` | Chưa đăng nhập | Client ẩn danh | `401` | [BR-05] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::GetReports_ChuaDangNhap_TraVe401` |
| `VIO-IT-010` | NTD / ứng viên | Client NTD; client ứng viên | `403` cả hai | [BR-05] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::GetReports_KhongPhaiQuanTri_TraVe403` |
| `VIO-IT-011` | Trạng thái không hợp lệ | `?status=FOO` | `400` (model binding enum) | [BR-06] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::GetReports_TrangThaiKhongHopLe_TraVe400` |

### 4.3 `POST /api/v1/violation-reports/{id}/resolve` — permission `job:moderate` hoặc `user-role:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `VIO-IT-012` | Xử lý và ẩn tin | Admin; báo cáo JOB PENDING; body `{ status: "RESOLVED", resolution: "Đã gỡ tin", hideTarget: true }` | `200`, `data = true`; DB: báo cáo RESOLVED, `resolved_by` = Admin; tin `CLOSED` + `deleted_at` có giá trị; `GET /api/v1/jobs/{id}` → 404 | [BR-07] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::ResolveReport_AnTin_TinBiDongVaAn` |
| `VIO-IT-013` | Báo cáo không tồn tại | `POST /violation-reports/999999/resolve` | `404`, `REPORT_NOT_FOUND` | [BR-07] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::ResolveReport_KhongTonTai_TraVe404` |
| `VIO-IT-014` | NTD xử lý báo cáo | Client NTD | `403`; báo cáo giữ PENDING | [BR-05] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::ResolveReport_NhaTuyenDung_TraVe403` |
| `VIO-IT-015` | Chưa đăng nhập | Client ẩn danh | `401` | [BR-05] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::ResolveReport_ChuaDangNhap_TraVe401` |
| `VIO-IT-016` | Ghi chú xử lý dài | Admin; `resolution` 300 ký tự | `200`, lưu đủ 300 ký tự | [BR-08] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::ResolveReport_GhiChu300KyTu_LuuDayDu` |
| `VIO-IT-017` | Ghi chú xử lý vượt giới hạn | Admin; `resolution` 1001 ký tự | `400`, `VALIDATION_FAILED` | [BR-07] | ✅ `HR.IntegrationTests/ViolationReports/ViolationReportsControllerIntegrationTests.cs::ResolveReport_GhiChuQuaDai_TraVe400` |

---

## 5. Frontend Tests

### 5.1 `moderation.service.ts` (phần báo cáo vi phạm)

**File**: đề xuất `frontend/src/app/core/services/moderation.service.spec.ts` (các method còn lại của service thuộc test plan `jobs`/`integrations`)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `VIO-FE-001` | `resolveReport(id, resolution, hideTarget)` | Gọi với `(5, 'Đã gỡ', true)` | `api.post('/violation-reports/5/resolve', { resolution: 'Đã gỡ', status: 'RESOLVED', hideTarget: true })`, trả `res.data.data` | ✅ `frontend/src/app/core/services/moderation.service.spec.ts::resolveReport_WhenCalled_ShouldPostResolvedStatus` |
| `VIO-FE-002` | `resolveReport(id, resolution)` | Không truyền `hideTarget` | Body có `hideTarget: false` | ✅ `frontend/src/app/core/services/moderation.service.spec.ts::resolveReport_WhenHideTargetOmitted_ShouldDefaultFalse` |

### 5.2 Component

| ID | Thành phần | Test case | Kỳ vọng | TT |
|----|------------|-----------|---------|----|
| `VIO-FE-003` | `JobDetailPage.tsx` — nút "Báo cáo vi phạm" | Chưa đăng nhập bấm nút | Toast "Vui lòng đăng nhập…", điều hướng `/auth/login?redirect=<đường dẫn tin>`; không gọi API | ✅ `frontend/src/app/features/jobs/pages/JobDetailPage.spec.tsx::JobDetailPage_ChuaDangNhapBaoCao_ChuyenDenDangNhap` |
| `VIO-FE-004` | `JobDetailPage.tsx` | Đã đăng nhập, nhập lý do "  Lừa đảo  " | `api.post('/violation-reports', { targetType: 'JOB', targetId, reason: 'Lừa đảo' })`; toast thành công | ✅ `frontend/src/app/features/jobs/pages/JobDetailPage.spec.tsx::JobDetailPage_DaDangNhapNhapLyDo_GuiBaoCaoDaTrim` |
| `VIO-FE-005` | `JobDetailPage.tsx` | Đã đăng nhập, huỷ hoặc nhập lý do rỗng | Không gọi API | ✅ `frontend/src/app/features/jobs/pages/JobDetailPage.spec.tsx::JobDetailPage_HuyHoacLyDoRong_KhongGoiApi` |

---

## 6. End-to-End (Manual) Test Checklist

### VIO-E2E-01 Ứng viên báo cáo tin lừa đảo [US-02, BR-01, BR-02]
- [ ] Đăng nhập `candidate@hr.local`, mở một tin PUBLISHED
- [ ] Bấm "Báo cáo vi phạm", nhập "Yêu cầu nộp phí giữ chỗ" → gửi
- **Kỳ vọng**: Toast "Đã gửi báo cáo…"; Admin thấy báo cáo mới ở trạng thái PENDING, đúng tên ứng viên và tiêu đề tin.

### VIO-E2E-02 Khách vãng lai bấm báo cáo [BR-01]
- [ ] Đăng xuất, mở tin, bấm "Báo cáo vi phạm"
- **Kỳ vọng**: Được chuyển tới trang đăng nhập, đăng nhập xong quay lại đúng tin; không tạo báo cáo khi chưa đăng nhập.

### VIO-E2E-03 Lý do dài và NTD gửi báo cáo — kiểm thử lại BUG-VIO-01/02 [BR-04, BR-08]
- [ ] Ứng viên gửi báo cáo với lý do 120 ký tự
- [ ] Đăng nhập `employer@hr.local`, báo cáo một doanh nghiệp khác
- **Kỳ vọng**: Cả hai gửi thành công (không có lỗi "Có lỗi xảy ra trên hệ thống"); lý do hiển thị đầy đủ ở trang Admin.

### VIO-E2E-04 Admin xử lý không ẩn đối tượng [US-03, BR-07]
- [ ] Đăng nhập `admin@hr.local` → trang kiểm duyệt → danh sách báo cáo, lọc PENDING
- [ ] Chọn báo cáo, nhập ghi chú "Đã nhắc nhở doanh nghiệp", không chọn ẩn → xử lý
- **Kỳ vọng**: Báo cáo chuyển RESOLVED, hiển thị người xử lý; tin vẫn hiển thị công khai.

### VIO-E2E-05 Admin xử lý và ẩn tin/doanh nghiệp [US-03, BR-07]
- [ ] Xử lý báo cáo JOB với "ẩn đối tượng"; xử lý báo cáo COMPANY với "ẩn đối tượng"
- **Kỳ vọng**: Tin chuyển CLOSED và biến mất khỏi danh sách việc làm/URL chi tiết trả 404; doanh nghiệp mất huy hiệu xác thực và bị ẩn khỏi danh sách doanh nghiệp.

### VIO-E2E-06 Phân quyền [BR-05]
- [ ] Đăng nhập NTD, gọi `GET /api/v1/violation-reports` và `POST /api/v1/violation-reports/1/resolve`
- **Kỳ vọng**: Cả hai trả 403; menu kiểm duyệt không hiển thị.

### VIO-E2E-07 Tên người gửi rỗng — kiểm thử lại BUG-VIO-03 [BR-06]
- [ ] Sửa họ tên ứng viên thành chuỗi rỗng trong DB, gửi báo cáo, Admin xem danh sách
- **Kỳ vọng**: Cột người gửi hiển thị tên tài khoản/username, không để trống.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `roles` | Super Admin (`job:moderate`), 1 NTD (không có bản ghi `candidates`), 2 ứng viên (1 họ tên rỗng), 1 người kiểm duyệt có họ tên rỗng + username |
| `companies` | Công ty A (đã xác thực), công ty B, 1 công ty đã xoá mềm |
| `jobs` | 2 tin PUBLISHED của công ty A, 1 tin đã xoá mềm |
| `violation_reports` | 2 PENDING (JOB, COMPANY), 1 RESOLVED, 1 trỏ tới tin đã bị xoá cứng (TargetId không tồn tại), 1 báo cáo xoá mềm |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ unit test mục 3 pass; Handler + Validator 100% line, ≥ 90% branch
- [ ] Toàn bộ integration test mục 4 pass; 3 endpoint đều có happy + ≥ 2 error path
- [ ] FE spec mục 5.1 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] BUG-VIO-01..03 đã sửa (kèm migration cho FK và độ dài cột), test 🐞 chuyển ✅
- [ ] Migration chạy được trên DB trống và DB đã có dữ liệu
- [ ] Code được ít nhất 1 dev khác review

---

## 9. Open Questions

- [ ] **Ai được gửi báo cáo (BUG-VIO-01)**: `01-feature-spec` US-02 ghi vai trò Candidate, nhưng endpoint chỉ yêu cầu `[Authorize]` và handler xử lý cả người dùng không phải ứng viên. Test plan chọn "mọi người dùng đã đăng nhập" (đổi FK `reporter_id` → `users`). Nếu chốt chỉ ứng viên: đổi `VIO-IT-006/007` thành `403` và thêm permission vào endpoint.
- [ ] **Danh sách lý do chuẩn**: spec liệt kê Scam / Fake Job / Salary misleading / Personal information request / Other, nhưng FE dùng `window.prompt` nhập tự do và BE không ràng buộc. Có chuyển sang enum (và cột `reason` ngắn + `description` dài) không?
- [ ] **Hành động xử lý**: spec có Warning, Suspend Company (ẩn toàn bộ tin), Ban User; code chỉ có "ẩn đối tượng". Ẩn doanh nghiệp hiện không đụng tới các tin của doanh nghiệp (`VIO-UT-021` khẳng định) — đúng ý đồ hay phải đóng toàn bộ tin?
- [ ] Không chặn xử lý lại báo cáo đã RESOLVED và cho phép đặt `status = PENDING` khi resolve — có cần ràng buộc chuyển trạng thái không?
- [ ] Chống spam: một người có thể báo cáo cùng đối tượng nhiều lần — có cần giới hạn (1 báo cáo PENDING / người / đối tượng)?
- [x] `GetViolationReports` không giới hạn `pageSize` tối đa: đã chốt tối đa 100 như các danh sách khác (`VIO-UT-029`, `BUG-VIO-04`).
- [ ] Handler dùng `DateTime.Now` thay vì `IDateTimeProvider`; `UpdatedAt` bị `SaveChangesAsync` ghi đè.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `ViolationReportsController` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong phạm vi có unit test
- [ ] Mọi BR trong mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi lỗi ở Phụ lục A có test 🐞 tương ứng
- [ ] Manual E2E checklist cover hết user story US-02, US-03
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản | Hành vi đúng / Cách sửa | Test case liên quan | Trạng thái |
|----|--------|--------------------|----------|--------------------------|---------------------|-----------|
| `BUG-VIO-01` | Cao | `backend/src/HR.Application/ViolationReports/Commands/CreateViolationReport/CreateViolationReportCommand.cs:41`; `backend/src/HR.Infrastructure/Persistence/Configurations/ViolationReportConfiguration.cs:59-62` | NTD/Admin (không có bản ghi `candidates`) gửi báo cáo → `reporter_id` = UserId vi phạm FK `reporter_id → candidates` → `500 SERVER_ERROR` | **Đã sửa**: chặn người không phải ứng viên bằng `403 VIOLATION_REPORT_CANDIDATE_ONLY` (giữ nguyên FK `reporter_id → candidates`) | `VIO-UT-008`, `VIO-IT-006`, `VIO-IT-007`, `VIO-E2E-03` | Đã sửa |
| `BUG-VIO-02` | Cao | `backend/src/HR.Infrastructure/Persistence/Configurations/ViolationReportConfiguration.cs:37, 53`; thiếu validator cho `ResolveViolationReportCommand` | Cột `reason`/`resolution` là `varchar(50)` nhưng validator cho Reason 255 ký tự, Resolution không có validator → lý do/ghi chú > 50 ký tự gây `500` trên MySQL (InMemory không phát hiện) | **Đã sửa**: tăng `reason` lên 255, `resolution` lên 1000 (migration); thêm `ResolveViolationReportValidator` (Resolution ≤ 1000, Status hợp lệ) | `VIO-UT-023`, `VIO-IT-005`, `VIO-IT-016`, `VIO-IT-017`, `VIO-E2E-03` | Đã sửa |
| `BUG-VIO-03` | Thấp | `backend/src/HR.Application/ViolationReports/Queries/GetViolationReports/GetViolationReportsQuery.cs:61, 70`; `CreateViolationReportCommand.cs:42` | `FullName = ""` (không null) → toán tử `??` không lùi về giá trị kế tiếp → tên người gửi/người xử lý hiển thị rỗng | Dùng `string.IsNullOrWhiteSpace` để chọn giá trị đầu tiên có nội dung (họ tên ứng viên → họ tên người dùng → username → "Ứng viên") | `VIO-UT-010`, `VIO-UT-028`, `VIO-E2E-07` | Đã sửa |
| `BUG-VIO-04` | Thấp | `backend/src/HR.Application/ViolationReports/Queries/GetViolationReports/GetViolationReportsQuery.cs:36` | Không giới hạn `pageSize` tối đa: `pageSize = 10000` tải toàn bộ bảng báo cáo trong một lần | `Math.Min(pageSize, 100)` như các danh sách khác (thông báo, vai trò…) | `VIO-UT-029` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `VIO-UT-001`, `VIO-UT-002` | `VIO-IT-001`, `VIO-IT-002` | `VIO-E2E-01`, `VIO-E2E-02` |
| [BR-02] | `VIO-UT-002` … `VIO-UT-004`, `VIO-UT-011` … `VIO-UT-017` | `VIO-IT-003`, `VIO-IT-005` | `VIO-E2E-01` |
| [BR-03] | `VIO-UT-005`, `VIO-UT-006`, `VIO-UT-007` | `VIO-IT-004` | — |
| [BR-04] | `VIO-UT-002`, `VIO-UT-008`, `VIO-UT-009`, `VIO-UT-010` | `VIO-IT-006`, `VIO-IT-007` | `VIO-E2E-03` |
| [BR-05] | — | `VIO-IT-008`, `VIO-IT-009`, `VIO-IT-010`, `VIO-IT-014`, `VIO-IT-015` | `VIO-E2E-06` |
| [BR-06] | `VIO-UT-024` … `VIO-UT-029` | `VIO-IT-008`, `VIO-IT-011` | `VIO-E2E-04`, `VIO-E2E-07` |
| [BR-07] | `VIO-UT-018` … `VIO-UT-023` | `VIO-IT-012`, `VIO-IT-013`, `VIO-IT-017` | `VIO-E2E-04`, `VIO-E2E-05` |
| [BR-08] | `VIO-UT-023` | `VIO-IT-005`, `VIO-IT-006`, `VIO-IT-007`, `VIO-IT-016` | `VIO-E2E-03` |
