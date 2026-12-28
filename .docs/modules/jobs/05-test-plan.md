# 05 — Test Plan: Quản lý Tin tuyển dụng (Jobs)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Tin tuyển dụng (đã có + chưa viết + ca code đang sai). Khi triển khai chỉ đổi ký hiệu cột TT, không sửa nội dung ca.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `02-data-model.md`, `03-api-contract.md`, `04-ui-spec.md` (bản 1.0 — nhiều chỗ lệch code, xem mục 9).
> **Phạm vi code**: `backend/src/HR.Application/Jobs/**` (CreateJob, UpdateJob/DeleteJob trong `CommandHandlers.cs`, ChangeJobStatus, ModerateJob, PromoteJob, GetJobs, GetJobById trong `QueryHandlers.cs`, GetJobFacets, GetFraudModerationDashboard, `Common/JobFilteringHelper.cs`, `UpdateJobValidator.cs`), `Common/Behaviors/JobCacheInvalidationBehavior.cs`, `Common/Helpers/SubscriptionLimitHelper.cs` (phần hạn mức tin); `backend/src/HR.API/Controllers/JobsController.cs`; FE `frontend/src/app/core/services/jobs.service.ts`, `moderation.service.ts` (2 method `getDashboard`, `moderateJob`).

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `JOB` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Handler, Validator, `JobFilteringHelper`, `JobCacheInvalidationBehavior` | xUnit + FluentAssertions + NSubstitute + EF Core InMemory (`ApplicationDbContext`) | ✅ |
| Integration (BE) | Mọi endpoint `JobsController`: HTTP → pipeline phân quyền → DB | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `jobs.service.ts`, `moderation.service.ts` | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `JobFormPage`, `JobFilters`, `FraudModerationPage`, `PromoteJobModal` | Vitest + React Testing Library | 🟡 |
| E2E | Đăng tin → duyệt → hiển thị → đóng/xoá; kiểm duyệt; đẩy tin | Thủ công theo mục 6 | ✅ (manual) |

**Mock thật dùng trong unit test**: `IApplicationDbContext` = `ApplicationDbContext` InMemory, `ICurrentUserService` (UserId, IsAdmin), `IFraudScannerService`, `INotificationSender`, `ICacheService`.

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch**. Nhánh không thể xảy ra: `CreateJobCommandHandler` — `employer.Company!` sau khi đã kiểm tra null (không có nhánh thật).
- `JobFilteringHelper`: ≥ 95% line (các nhánh so khớp có dấu dùng collation MySQL `utf8mb4_0900_as_ci` chỉ kiểm được ở integration).
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400/409 tuỳ endpoint).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Lương ≥ 0; nếu có cả hai thì `SalaryFrom ≤ SalaryTo`; không công bố lương (null) hợp lệ | 01-spec BR-01; `CreateJob/CreateJobValidator.cs:24-31`, `UpdateJobValidator.cs:28-35` |
| [BR-02] | Hạn nộp khi tạo: 7–90 ngày kể từ hôm nay; khi sửa: từ hôm nay đến 90 ngày | 01-spec BR-02; `CreateJobValidator.cs:33-35`, `UpdateJobValidator.cs:37-40` |
| [BR-03] | Chỉ NTD có hồ sơ Employer thuộc công ty đã xác minh (`IsVerified`) mới được tạo tin | 01-spec BR-03; `CreateJobCommandHandler.cs:20-38` |
| [BR-04] | Bảng tin công khai (khách/ứng viên, `view=public`) chỉ gồm tin `PUBLISHED` có `ExpiredAt ≥ hôm nay` | 01-spec BR-04; `GetJobsQueryHandler.cs:96-100`, `GetJobFacetsQueryHandler.cs:33-35` |
| [BR-05] | Tin mới luôn ở `PENDING_REVIEW`; quét gian lận rủi ro cao → `REJECTED` + `FLAGGED_RISK`; rủi ro > 0 → ModerationStatus `PENDING_REVIEW`, = 0 → `APPROVED` | `CreateJobCommandHandler.cs:44-51, 90-93` |
| [BR-06] | Chỉ người đăng tin (đúng `EmployerId`) hoặc Admin (`IsAdmin`) được sửa / xoá / đổi trạng thái | `CommandHandlers.cs:27, 104`; `ChangeJobStatusHandler.cs:41-44` |
| [BR-07] | NTD sửa tiêu đề / mô tả / yêu cầu của tin đã được duyệt → phải duyệt lại (không được lách qua PAUSED) | `CommandHandlers.cs:32-38` (BUG-JOB-01) |
| [BR-08] | Bảng chuyển trạng thái của NTD: PUBLISHED↔PAUSED, DRAFT/REJECTED/EXPIRED→PENDING_REVIEW, mọi trạng thái (trừ CLOSED)→CLOSED; còn lại chỉ Admin | `ChangeJobStatusHandler.cs:49-53, 73-82` |
| [BR-09] | Không được xuất bản tin đã quá hạn nộp (`ExpiredAt.Date < hôm nay`) | `ChangeJobStatusHandler.cs:55-58` |
| [BR-10] | Hạn mức "tin đang mở" (PUBLISHED, PENDING_REVIEW, PAUSED) theo gói: áp khi tạo tin và khi NTD mở lại tin đang đóng; Admin không bị chặn | `SubscriptionLimitHelper.cs:14, 33-40`; `ChangeJobStatusHandler.cs:61-64` |
| [BR-11] | Không xoá tin đã có hồ sơ ứng tuyển (`JOB_HAS_APPLICATIONS`); xoá = xoá mềm + `CLOSED` + `DeletedBy` | `CommandHandlers.cs:109-119` |
| [BR-12] | Từ chối tin (`REJECTED`) bắt buộc có lý do và lý do phải được lưu (`ModerationNotes`, `ModeratedAt`) | `ChangeJobStatusValidator.cs:16-19` (BUG-JOB-02) |
| [BR-13] | Kiểm duyệt APPROVE / REJECT_LOCK / FLAG_RISK chỉ dành cho Admin; REJECT_LOCK thông báo NTD; mọi hành động ghi `LogActivity` | `ModerateJobCommand.cs:45-87`; `JobsController.cs:163-169` |
| [BR-14] | Đẩy tin: chỉ NTD cùng công ty có gói trả phí còn hạn (hoặc Admin); thời hạn cộng dồn nếu còn hiệu lực; gói phải thuộc danh sách hợp lệ | `PromoteJobCommand.cs:48-112` (BUG-JOB-04) |
| [BR-15] | Tin chưa công khai và dữ liệu kiểm duyệt (RiskScore, FraudWarningFlags, ModerationStatus) chỉ Admin / NTD của công ty xem được | `QueryHandlers.cs:26-29, 51-53` |
| [BR-16] | Phạm vi danh sách: Admin (`IsAdmin`) thấy mọi tin chưa xoá; NTD thấy tin công ty mình; còn lại thấy bảng tin công khai; tìm theo mã tin (`JOB-0004`, `#4`, `4`) chỉ ở trang quản lý | `GetJobsQueryHandler.cs:30-46, 75-108` (BUG-JOB-05) |
| [BR-17] | Cache bảng tin công khai 2 phút, khoá chứa MỌI tham số; mọi command trong namespace Jobs (và RespondJobOffer, ResolveViolationReport) xoá cache `jobs:public:` | `GetJobsQueryHandler.cs:49-61, 260-263`; `JobCacheInvalidationBehavior.cs` |
| [BR-18] | Facet đếm trên cùng tập lọc với danh sách, gộp mã tỉnh/ngành cũ về mã chuẩn | `GetJobFacetsQueryHandler.cs` |
| [BR-19] | Lượt xem: không tính khi chủ tin tự xem; cùng user/IP trong 10 giây chỉ ghi 1 lần | `JobsController.cs:102-140` |
| [BR-20] | Dashboard gian lận chỉ Admin; tên người báo cáo lấy tên ứng viên → tên tài khoản → "Ứng viên ẩn danh" (chuỗi rỗng coi như không có) | `GetFraudModerationDashboardQuery.cs:105`; `JobsController.cs:152-158` (BUG-JOB-06) |
| [BR-21] | Phân trang: page < 1 → 1; pageSize ≤ 0 → 10; tối đa 200 | `GetJobsQueryHandler.cs:205-206` |

### 2.2 Độ phủ hiện tại (coverlet, 2026-12-17)

| Lớp | Line % (unit + integration) | Line % (chỉ unit) | Ghi chú |
|-----|------|------|---------|
| `CreateJobCommandHandler`, `CreateJobValidator` | 100% | 100% | Nhánh rủi ro gian lận chưa có ca riêng (UT-008, UT-009) |
| `UpdateJobCommandHandler`, `UpdateJobValidator`, `DeleteJobCommandHandler` | 100% | 100% | |
| `ChangeJobStatusHandler`, `ChangeJobStatusValidator` | 100% | 100% | |
| `ModerateJobCommandHandler`, `PromoteJobCommandHandler` | 100% | 100% | `PromoteJobDto` 75% (property `Notes` không dùng) |
| `GetJobsQueryHandler`, `GetJobByIdQueryHandler`, `GetJobFacetsQueryHandler`, `GetFraudModerationDashboardQueryHandler` | 100% | 100% | |
| `JobFilteringHelper` | 80.9% | 80.9% | Thiếu alias lương/chế độ/kinh nghiệm, `ParsePostedDays`, tìm có dấu |
| `JobCacheInvalidationBehavior` | 100% | 0% | Chỉ được chạy gián tiếp qua integration |
| `JobsController` | 15.1% | — | Chỉ có POST, GET list, DELETE qua integration |

Khoảng trống chính: `JobFilteringHelper`, `JobCacheInvalidationBehavior` (unit), gần như toàn bộ integration của `JobsController` (PUT, PATCH status, view, promote, moderate, dashboard, facets, GET by id).

---

## 3. Unit Tests (Backend)

### 3.1 `CreateJobCommandHandler`

**File**: `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobHandlerTests.cs`, `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs` (ca mới đề xuất thêm vào `JobCommandsCoverageTests.cs`)
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService`, `IFraudScannerService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-001` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_ChuaDangNhap_NemForbiddenUnauthorized` | UserId = 0 | `ForbiddenException` code `UNAUTHORIZED`; không có Job nào được lưu | [BR-03] | ✅ |
| `JOB-UT-002` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_KhongCoHoSoNhaTuyenDung_NemForbiddenChuaKichHoat` | User không có bản ghi Employer | `ForbiddenException` code `JOB_EMPLOYER_NOT_ACTIVE`, message "Tài khoản nhà tuyển dụng chưa kích hoạt." | [BR-03] | ✅ |
| `JOB-UT-003` | `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobHandlerTests.cs::Handle_WhenEmployerNotActive_ShouldThrowForbidden` | Employer thuộc công ty `IsVerified = false` | `ForbiddenException` code `JOB_EMPLOYER_NOT_ACTIVE` | [BR-03] | ✅ |
| `JOB-UT-004` | `Create_NhaTuyenDungChuaGanCongTy_NemForbidden` | Employer có `CompanyId = null` | `ForbiddenException` code `JOB_EMPLOYER_NOT_ACTIVE`, message "Tài khoản doanh nghiệp chưa được duyệt (VERIFIED)."; không lưu Job | [BR-03] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_NhaTuyenDungChuaGanCongTy_NemForbidden` |
| `JOB-UT-005` | `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobHandlerTests.cs::Handle_WhenValidInput_ShouldCreatePendingJob` | Công ty đã xác minh, scanner trả RiskScore 0 | Trả `JobDto` đúng tiêu đề, `Status = PENDING_REVIEW`; DB có 1 Job `PENDING_REVIEW` | [BR-05] | ✅ |
| `JOB-UT-006` | `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobHandlerTests.cs::Handle_ShouldSetAuditFields` | Input hợp lệ | `CreatedAt`, `UpdatedAt` gần thời điểm hiện tại; `CompanyId`, `EmployerId` lấy từ hồ sơ NTD | — | ✅ |
| `JOB-UT-007` | `Create_GoiDaDayHanMucTinMo_NemPlanLimit` | Công ty gói FREE đã có số tin mở (PUBLISHED/PENDING_REVIEW/PAUSED) bằng hạn mức | `ForbiddenException` code `PLAN_JOB_LIMIT_REACHED`; số Job không đổi; scanner không được gọi | [BR-10] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_GoiDaDayHanMucTinMo_NemPlanLimit` |
| `JOB-UT-008` | `Create_QuetGianLanRuiRoCao_TuChoiVaGanCoRuiRo` | Scanner trả `IsHighRisk = true`, RiskScore 85, DetectedFlags ["A","B"] | Job `Status = REJECTED`, `ModerationStatus = FLAGGED_RISK`, `RiskScore = 85`, `FraudWarningFlags = "A, B"` | [BR-05] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_QuetGianLanRuiRoCao_TuChoiVaGanCoRuiRo` |
| `JOB-UT-009` | `Create_RuiRoThapLonHon0_ChoDuyetVaDanhDauCanXem` (Theory: RiskScore 0 → `APPROVED`; 20 → `PENDING_REVIEW`) | Scanner trả `IsHighRisk = false` | `Status = PENDING_REVIEW`; `ModerationStatus` theo InlineData; `FraudWarningFlags = null` khi không có cờ | [BR-05] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_RuiRoThapLonHon0_ChoDuyetVaDanhDauCanXem` |
| `JOB-UT-010` | `Create_CheDoVaLoaiLuongKhongHopLe_MacDinhOnsiteVaThoaThuan` | `WorkMode = "abc"`, `SalaryType = null` | `WorkMode = ONSITE`, `SalaryType = NEGOTIABLE` | — | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_CheDoVaLoaiLuongKhongHopLe_MacDinhOnsiteVaThoaThuan` |
| `JOB-UT-011` | `Create_KhongGuiMaTinhVaMaNganh_TuSuyRaTuTen` | City "Hà Nội", Category "IT / Phần mềm", không gửi ProvinceCode/CategoryCode | `ProvinceCode = "ha-noi"`, `CategoryCode = "cong-nghe-thong-tin"`; khi có gửi mã thì giữ mã gửi lên | — | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_KhongGuiMaTinhVaMaNganh_TuSuyRaTuTen` |
| `JOB-UT-012` | `Create_ThieuTruongTuyChon_DungGiaTriMacDinh` | Category, EmploymentType, Country, ExperienceLevel, Openings = null | `Category = ""`, `EmploymentType = "Full-time"`, `Country = "VIETNAM"`, `ExperienceLevel = ""`, `Openings = 1` | — | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Create_ThieuTruongTuyChon_DungGiaTriMacDinh` |

### 3.2 `CreateJobValidator`

**File**: `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-013` | `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_WhenTitleEmpty_ShouldHaveError` | Title = "" | Lỗi trên `Title` | — | ✅ |
| `JOB-UT-014` | `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_WhenSalaryMinGreaterThanMax_ShouldHaveError` | SalaryFrom 30tr, SalaryTo 20tr | Lỗi "Lương tối thiểu không được lớn hơn lương tối đa." | [BR-01] | ✅ |
| `JOB-UT-015` | `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_WhenExpiredAtTooShort_ShouldHaveError` | ExpiredAt = hôm nay + 3 ngày | Lỗi trên `ExpiredAt` | [BR-02] | ✅ |
| `JOB-UT-016` | `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_WhenExpiredAtTooLong_ShouldHaveError` | ExpiredAt = hôm nay + 100 ngày | Lỗi trên `ExpiredAt` | [BR-02] | ✅ |
| `JOB-UT-017` | `Validate_HanNopBien7Va90Ngay_HopLe` (Theory: 7, 90) | ExpiredAt = hôm nay + n ngày | Không có lỗi `ExpiredAt` | [BR-02] | ✅ `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_HanNopBien7Va90Ngay_HopLe` |
| `JOB-UT-018` | `Validate_TruongBatBuocTrong_CoLoiTungTruong` | Description, Requirements, City = "" | Lỗi trên đúng 3 trường với message tương ứng | — | ✅ `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_TruongBatBuocTrong_CoLoiTungTruong` |
| `JOB-UT-019` | `Validate_DoDaiTieuDeVaThanhPho_KiemTraBien` (Theory: 150/50 hợp lệ; 151/51 lỗi) | Title, City theo độ dài | 150/50 hợp lệ; 151 → "Tiêu đề không quá 150 ký tự.", 51 → "Thành phố không quá 50 ký tự." | — | ✅ `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_DoDaiTieuDeVaThanhPho_KiemTraBien` |
| `JOB-UT-020` | `Validate_LuongTuAmKhongCoLuongDen_CoLoi` | SalaryFrom = -5, SalaryTo = null | Lỗi trên `SalaryFrom` "Lương tối thiểu phải >= 0." | [BR-01] | ✅ `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_LuongTuAmKhongCoLuongDen_CoLoi` |
| `JOB-UT-021` | `Validate_LuongDenAm_CoLoi` | SalaryFrom = null, SalaryTo = -1 | Lỗi trên `SalaryTo` "Lương tối đa phải >= 0." | [BR-01] | ✅ `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_LuongDenAm_CoLoi` |
| `JOB-UT-022` | `Validate_KhongCongBoLuong_HopLe` | SalaryFrom = SalaryTo = null, còn lại hợp lệ | `IsValid = true` | [BR-01] | ✅ `HR.UnitTests/Jobs/Commands/CreateJob/CreateJobValidatorTests.cs::Validate_KhongCongBoLuong_HopLe` |

### 3.3 `UpdateJobCommandHandler`

**File**: `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService` (Owner 100/Employer 10, Colleague 300/Employer 30 cùng công ty, Other 200/Employer 20 công ty khác, Admin 999)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-023` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_TinKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` code `JOB_NOT_FOUND` | — | ✅ |
| `JOB-UT-024` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_KhongPhaiNguoiDang_NemForbidden` | InlineData: NTD công ty khác (200), đồng nghiệp cùng công ty (300), người không phải NTD (5555) | `ForbiddenException` code `JOB_FORBIDDEN_MODIFICATION`; dữ liệu không đổi | [BR-06] | ✅ |
| `JOB-UT-025` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_ChuTinSuaNoiDungTinDaDang_ChuyenVeChoDuyet` | Tin PUBLISHED; đổi lần lượt Title / Description / Requirements | `Status = PENDING_REVIEW`, `ModerationStatus = PENDING_REVIEW` | [BR-07] | ✅ |
| `JOB-UT-026` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_ChuTinChiSuaLuongVaHanNop_GiuTrangThaiDaDang` | Tin PUBLISHED; chỉ đổi lương, hạn nộp | Giữ `PUBLISHED`; lương/hạn nộp được cập nhật | [BR-07] | ✅ |
| `JOB-UT-027` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_AdminSuaNoiDungTinDaDang_KhongPhaiDuyetLai` | Admin sửa nội dung tin PUBLISHED công ty khác | Giữ `PUBLISHED`, nội dung đổi | [BR-06] [BR-07] | ✅ |
| `JOB-UT-028` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_SuaNoiDungTinNhap_GiuTrangThaiNhap` | Tin DRAFT, đổi nội dung | Giữ `DRAFT` | [BR-07] | ✅ |
| `JOB-UT-029` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_DayDuTruongTuyChon_GhiDeTatCa` | Gửi đủ Department, Category, CategoryCode, EmploymentType, District, Office, Country, ExperienceLevel, ExperienceYearsMin, Education, ProbationDuration, Openings, WorkMode, SalaryType, ProvinceCode | Mọi trường được ghi đè đúng giá trị | — | ✅ |
| `JOB-UT-030` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_KhongGuiMaTinhVaMaNganh_TuSuyRaTuTen` | Không gửi ProvinceCode/CategoryCode | Suy mã từ City/Category qua `AdministrativeReference` | — | ✅ |
| `JOB-UT-031` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_ChiGuiMaNganhKhongGuiTenNganh_ChiCapNhatMaNganh` | Category rỗng, CategoryCode có giá trị | Chỉ `CategoryCode` đổi, `Category` giữ nguyên | — | ✅ |
| `JOB-UT-032` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_TruongTuyChonTrongHoacKhongHopLe_GiuGiaTriCu` | Trường tuỳ chọn rỗng/khoảng trắng; Openings = 0; WorkMode/SalaryType không parse được | Giữ nguyên toàn bộ giá trị cũ | — | ✅ |
| `JOB-UT-033` | `Update_ChuTinSuaNoiDungTinTamDung_ChuyenVeChoDuyet` | Tin PAUSED (đã được duyệt, ModerationStatus APPROVED); chủ tin đổi Title | `Status = PENDING_REVIEW`, `ModerationStatus = PENDING_REVIEW` (không còn đường PAUSED → PUBLISHED trực tiếp) | [BR-07] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_ChuTinSuaNoiDungTinTamDung_ChuyenVeChoDuyet` |
| `JOB-UT-034` | `Update_TinDaXoaMem_NemNotFound` | Tin có `DeletedAt` ≠ null (query filter toàn cục) | `NotFoundException` code `JOB_NOT_FOUND` | — | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Update_TinDaXoaMem_NemNotFound` |

### 3.4 `UpdateJobValidator`

**File**: `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-035` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_DuLieuHopLe_KhongLoi` | Dữ liệu hợp lệ | `IsValid = true` | — | ✅ |
| `JOB-UT-036` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_HanNopTrongKhoangChoPhep_HopLe` | InlineData 0 (hôm nay, 23h), 90 | Hợp lệ | [BR-02] | ✅ |
| `JOB-UT-037` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_HanNopNgoaiKhoang_CoLoi` | InlineData -1, 91 | Đúng 1 lỗi trên `ExpiredAt` | [BR-02] | ✅ |
| `JOB-UT-038` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_TruongBatBuocTrong_CoLoiTungTruong` | Title, Description, Requirements, City rỗng | Lỗi đúng 4 trường | — | ✅ |
| `JOB-UT-039` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_TieuDeVaThanhPhoQuaDai_CoLoi` | Title 151, City 51 ký tự | 2 lỗi với message độ dài | — | ✅ |
| `JOB-UT-040` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_TieuDeDung150KyTu_HopLe` | Title 150, City 50 ký tự | Hợp lệ | — | ✅ |
| `JOB-UT-041` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_LuongTuLonHonLuongDen_CoLoi` | 30tr > 20tr | Đúng 1 lỗi "Lương tối thiểu không được lớn hơn lương tối đa." | [BR-01] | ✅ |
| `JOB-UT-042` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_LuongAm_CoLoi` | SalaryFrom = SalaryTo = -1 | Lỗi trên cả `SalaryFrom` và `SalaryTo` | [BR-01] | ✅ |
| `JOB-UT-043` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_KhongCongBoLuong_HopLe` | Lương null | Hợp lệ | [BR-01] | ✅ |
| `JOB-UT-044` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_SoLuongTuyen_KiemTraLonHon0` | InlineData 0 ✗, -2 ✗, 1 ✓, null ✓ | Đúng kết quả từng dòng | — | ✅ |
| `JOB-UT-045` | `UpdateValidator_LuongTuAmKhongCoLuongDen_CoLoi` | SalaryFrom = -5, SalaryTo = null | Lỗi trên `SalaryFrom` "Lương tối thiểu phải >= 0." | [BR-01] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::UpdateValidator_LuongTuAmKhongCoLuongDen_CoLoi` |

### 3.5 `DeleteJobCommandHandler`

**File**: `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-046` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Delete_TinKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` code `JOB_NOT_FOUND` | — | ✅ |
| `JOB-UT-047` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Delete_KhongPhaiNguoiDang_NemForbidden` | InlineData: NTD công ty khác, người không phải NTD | `ForbiddenException` code `JOB_FORBIDDEN_MODIFICATION`; `DeletedAt` vẫn null | [BR-06] | ✅ |
| `JOB-UT-048` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Delete_TinDaCoHoSoUngTuyen_NemBadRequestVaKhongXoa` | Tin có ≥ 1 Application | `BadRequestException` code `JOB_HAS_APPLICATIONS`; tin không bị xoá, trạng thái giữ nguyên | [BR-11] | ✅ |
| `JOB-UT-049` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Delete_ChuTinXoaTinChuaCoHoSo_XoaMemVaDongTin` | Chủ tin xoá tin chưa có hồ sơ | Trả `true`; `Status = CLOSED`, `DeletedAt` ≠ null, `DeletedBy = 100` | [BR-11] | ✅ |
| `JOB-UT-050` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Delete_AdminXoaTinCongTyKhac_ThanhCong` | Admin xoá tin công ty khác | Xoá mềm thành công, `DeletedBy = 999` | [BR-06] | ✅ |
| `JOB-UT-051` | `Delete_DongNghiepCungCongTyKhongPhaiNguoiDang_NemForbidden` | NTD 300 (cùng công ty, khác Employer) xoá tin của Employer 10 | `ForbiddenException` code `JOB_FORBIDDEN_MODIFICATION` | [BR-06] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Delete_DongNghiepCungCongTyKhongPhaiNguoiDang_NemForbidden` |

### 3.6 `ChangeJobStatusHandler`

**File**: `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-052` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_TinKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` code `JOB_NOT_FOUND` | — | ✅ |
| `JOB-UT-053` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_NguoiDungKhongPhaiNhaTuyenDung_NemForbidden` | User không có Employer, không Admin | `ForbiddenException` code `JOB_FORBIDDEN_MODIFICATION` | [BR-06] | ✅ |
| `JOB-UT-054` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_TinCuaCongTyKhac_NemForbidden` | NTD công ty khác | `ForbiddenException` code `JOB_FORBIDDEN_MODIFICATION` | [BR-06] | ✅ |
| `JOB-UT-055` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_NhaTuyenDungCungCongTyNhungKhongPhaiNguoiDang_NemForbidden` | Đồng nghiệp cùng công ty | `ForbiddenException` code `JOB_FORBIDDEN_MODIFICATION` | [BR-06] | ✅ |
| `JOB-UT-056` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_ChuTinChuyenTrangThaiHopLe_CapNhatTrangThai` | InlineData: PUBLISHED→PAUSED, PAUSED→PUBLISHED, DRAFT→PENDING_REVIEW, REJECTED→PENDING_REVIEW, EXPIRED→"pending_review", PENDING_REVIEW→CLOSED, PUBLISHED→"closed", DRAFT→CLOSED | Trạng thái mới đúng; không phân biệt hoa thường | [BR-08] | ✅ |
| `JOB-UT-057` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_ChuTinChuyenTrangThaiKhongChoPhep_NemForbidden` | InlineData: PENDING_REVIEW→PUBLISHED, DRAFT→PUBLISHED, REJECTED→PUBLISHED, PUBLISHED→REJECTED, CLOSED→CLOSED, CLOSED→PENDING_REVIEW, PAUSED→DRAFT | `ForbiddenException` code `JOB_INVALID_STATUS_TRANSITION`; trạng thái giữ nguyên | [BR-08] | ✅ |
| `JOB-UT-058` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_AdminDuyetTinChoDuyet_XuatBanKhongCanHoSoNhaTuyenDung` | Admin (không có Employer) PENDING_REVIEW→PUBLISHED | `PUBLISHED` | [BR-08] | ✅ |
| `JOB-UT-059` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_XuatBanTinDaQuaHan_NemBadRequest` | Admin xuất bản tin ExpiredAt = hôm qua | `BadRequestException` code `JOB_ALREADY_EXPIRED` | [BR-09] | ✅ |
| `JOB-UT-060` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_BatLaiTinTamDungDaQuaHan_NemBadRequest` | Chủ tin PAUSED→PUBLISHED, tin quá hạn | `BadRequestException` code `JOB_ALREADY_EXPIRED` | [BR-09] | ✅ |
| `JOB-UT-061` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_XuatBanTinHetHanDungHomNay_VanChoPhep` | ExpiredAt = hôm nay | Cho phép `PUBLISHED` | [BR-09] | ✅ |
| `JOB-UT-062` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_MoLaiTinNhapKhiGoiFreeDaDayHanMuc_NemPlanLimit` | Gói FREE đã đủ tin mở; DRAFT→PENDING_REVIEW | `ForbiddenException` code `PLAN_JOB_LIMIT_REACHED` | [BR-10] | ✅ |
| `JOB-UT-063` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_MoLaiTinNhapKhiConHanMuc_ChoPhep` | Còn hạn mức | Chuyển thành công | [BR-10] | ✅ |
| `JOB-UT-064` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_BatLaiTinTamDungKhiDayHanMuc_KhongTinhThemHanMuc` | PAUSED→PUBLISHED khi đầy hạn mức (PAUSED đã tính là tin mở) | Cho phép | [BR-10] | ✅ |
| `JOB-UT-065` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_AdminMoLaiTinKhiDayHanMuc_KhongBiChanHanMuc` | Admin mở lại khi đầy hạn mức | Cho phép | [BR-10] | ✅ |
| `JOB-UT-066` | `ChangeStatus_AdminTuChoiCoLyDo_LuuGhiChuKiemDuyet` | Admin chuyển PENDING_REVIEW→REJECTED, Note "Sai ngành" | `Status = REJECTED`, `ModerationNotes = "Sai ngành"`, `ModeratedAt` ≈ hiện tại | [BR-12] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_AdminTuChoiCoLyDo_LuuGhiChuKiemDuyet` |
| `JOB-UT-067` | `ChangeStatus_TinTamDungDaSuaNoiDungChuaDuyet_KhongDuocBatLai` | Tin PAUSED, `ModerationStatus = PENDING_REVIEW` (vừa sửa nội dung); chủ tin chuyển → PUBLISHED | `ForbiddenException` code `JOB_INVALID_STATUS_TRANSITION`; trạng thái giữ nguyên | [BR-07] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_TinTamDungDaSuaNoiDungChuaDuyet_KhongDuocBatLai` |
| `JOB-UT-151` | `ChangeStatus_AdminXuatBanTinChoDuyet_GhiNhanDaDuyetVaChuTinBatLaiDuocSauTamDung` | Tin PENDING_REVIEW, `ModerationStatus = PENDING_REVIEW` (NTD vừa sửa nội dung); Admin PATCH → PUBLISHED; chủ tin PAUSED rồi PUBLISHED | `ModerationStatus = APPROVED` sau khi Admin xuất bản; chủ tin bật lại được (không bị chặn bởi kiểm tra của BUG-JOB-01) | [BR-07] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_AdminXuatBanTinChoDuyet_GhiNhanDaDuyetVaChuTinBatLaiDuocSauTamDung` |
| `JOB-UT-152` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::CongTyBiKhoa_NtdKhongBatLaiHoacGuiDuyetTin` | [Theory] công ty `SUSPENDED`; NTD chuyển PAUSED→PUBLISHED, DRAFT→PENDING_REVIEW | 403 `COMPANY_SUSPENDED`; trạng thái tin không đổi | BUG-COMP-05 | ✅ |
| `JOB-UT-153` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::CongTyBiKhoa_NtdVanDongTinDuoc` | Công ty `SUSPENDED`; NTD đóng tin PAUSED | Tin → `CLOSED` | BUG-COMP-05 | ✅ |
| `JOB-UT-154` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::CongTyDaMoKhoa_NtdBatLaiTinDuoc` | Công ty `VERIFIED` (đã mở khoá); NTD bật lại tin PAUSED đã duyệt | Tin → `PUBLISHED` | BUG-COMP-05 | ✅ |

### 3.7 `ChangeJobStatusValidator`

**File**: `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-068` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatusValidator_TrangThaiHopLe_KhongLoi` | InlineData "PUBLISHED", "paused", "Closed" | Hợp lệ | — | ✅ |
| `JOB-UT-069` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatusValidator_TrangThaiKhongHopLe_CoLoi` | InlineData "" (trống), "ABC", "99" (số không định nghĩa) | Message tương ứng "Trạng thái không được để trống." / "Trạng thái công việc không hợp lệ." | — | ✅ |
| `JOB-UT-070` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatusValidator_TuChoiKhongCoLyDo_CoLoi` | "REJECTED" + null; "rejected" + "" | Lỗi trên `Note` | [BR-12] | ✅ |
| `JOB-UT-071` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatusValidator_TuChoiCoLyDo_HopLe` | "REJECTED" + lý do | Hợp lệ | [BR-12] | ✅ |

### 3.8 `ModerateJobCommandHandler`

**File**: `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`  **Phụ thuộc mock**: InMemory, `ICurrentUserService`, `INotificationSender`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-072` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_TinKhongTonTai_NemNotFound` | JobId không tồn tại | `NotFoundException` code `JOB_NOT_FOUND` | — | ✅ |
| `JOB-UT-073` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_PheDuyet_XuatBanVaXoaDiemRuiRo` | InlineData "APPROVE", "  approve ", null (mặc định APPROVE) | `ModerationStatus = APPROVED`, `Status = PUBLISHED`, `RiskScore = 0`, `ModeratedAt` set | [BR-13] | ✅ |
| `JOB-UT-074` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_KhoaTin_DoiTrangThaiVaThongBaoNhaTuyenDung` | REJECT_LOCK; InlineData risk 20→80, 80→80, 95→95 | `REJECTED_FRAUD`, `Status = REJECTED`, RiskScore tối thiểu 80; `SendNotificationAsync` 1 lần tới `Employer.UserId`, type `JOB_ALERT`, link `/employer/jobs` | [BR-13] | ✅ |
| `JOB-UT-075` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_KhoaTinKhongCoGhiChu_ThongBaoDungLyDoMacDinh` | REJECT_LOCK, Note null | Nội dung thông báo chứa "Không phù hợp quy chuẩn HR Portal" | [BR-13] | ✅ |
| `JOB-UT-076` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_KhoaTinNhaTuyenDungKhongCoTaiKhoan_KhongGuiThongBao` | Employer.UserId = 0 | Không gọi `SendNotificationAsync` | [BR-13] | ✅ |
| `JOB-UT-077` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_GanCoRuiRo_ChiDoiTrangThaiKiemDuyet` | FLAG_RISK | `ModerationStatus = FLAGGED_RISK`; Status, RiskScore giữ nguyên | [BR-13] | ✅ |
| `JOB-UT-078` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_HanhDongKhongHopLe_NemBadRequestVaKhongLuu` | Action "DELETE" | `BadRequestException` code `INVALID_ACTION`; không có thay đổi nào được lưu | [BR-13] | ✅ |
| `JOB-UT-079` | `Moderate_HanhDongHopLe_GhiNhatKyKiemDuyet` (Theory: APPROVE, REJECT_LOCK, FLAG_RISK; UserId 999 và 0) | Hành động hợp lệ | 1 `LogActivity` `ModuleName = "JobModeration"`, `EntityId = JobId`, `Action = "MODERATE_<ACTION>"`, `UserId` = 999 hoặc null khi UserId = 0, `AfterValue` chứa ghi chú | [BR-13] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Moderate_HanhDongHopLe_GhiNhatKyKiemDuyet` |

### 3.9 `PromoteJobCommandHandler`

**File**: `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-080` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_TinKhongTonTai_NemNotFound` | JobId không tồn tại | `NotFoundException` code `JOB_NOT_FOUND` | — | ✅ |
| `JOB-UT-081` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_TinDaXoaMem_NemNotFound` | Tin đã xoá mềm | `NotFoundException` code `JOB_NOT_FOUND` | — | ✅ |
| `JOB-UT-082` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_KhongPhaiChuTinVaKhongPhaiAdmin_NemForbidden` | InlineData: NTD công ty khác; người không phải NTD | `ForbiddenException` code `FORBIDDEN` | [BR-14] | ✅ |
| `JOB-UT-083` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_CongTyChuaCoGoi_NemSubscriptionRequired` | Công ty không có gói | `ForbiddenException` code `SUBSCRIPTION_REQUIRED` | [BR-14] | ✅ |
| `JOB-UT-084` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_GoiKhongHopLe_NemSubscriptionRequired` | InlineData: FREE còn hạn; PRO hết hạn hôm qua | `ForbiddenException` code `SUBSCRIPTION_REQUIRED` | [BR-14] | ✅ |
| `JOB-UT-085` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_GoiTraPhiHetHanDungHomNay_VanDuocDayTin` | PRO, EndDate = hôm nay | Thành công | [BR-14] | ✅ |
| `JOB-UT-086` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_TinKhan7NgayChuaTungDay_DatHanTuBayGio` | URGENT_7_DAYS, chưa từng đẩy | `IsUrgent = true`, `UrgentUntil ≈ now + 7 ngày`; DTO trả đúng | [BR-14] | ✅ |
| `JOB-UT-087` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_KhongChonGoi_MacDinhTinKhan7Ngay` | PackageType null | Xử lý như URGENT_7_DAYS | [BR-14] | ✅ |
| `JOB-UT-088` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_TinKhanDangConHan_CongDonThemBayNgay` | UrgentUntil còn 3 ngày | `UrgentUntil` = cũ + 7 ngày | [BR-14] | ✅ |
| `JOB-UT-089` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_TinKhanDaHetHan_TinhLaiTuBayGio` | UrgentUntil đã qua | `UrgentUntil ≈ now + 7 ngày` | [BR-14] | ✅ |
| `JOB-UT-090` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_TinNoiBat14Ngay_DatHanVaNangUuTien` | FEATURED_14_DAYS; InlineData priority 0→10, 25→25 | `IsFeatured`, `FeaturedUntil ≈ now + 14`, `PriorityOrder = max(cũ, 10)` | [BR-14] | ✅ |
| `JOB-UT-091` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_TinNoiBatDangConHan_CongDonMuoiBonNgay` | FeaturedUntil còn hạn | Cộng thêm 14 ngày | [BR-14] | ✅ |
| `JOB-UT-092` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_GoiComboVip_BatCaNoiBatVaKhan30Ngay` | COMBO_VIP_30_DAYS | Featured + Urgent 30 ngày, `PriorityOrder ≥ 50` | [BR-14] | ✅ |
| `JOB-UT-093` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_ComboVipKhiDangConHan_CongDonBaMuoiNgayChoCaHai` | Cả hai còn hạn | Mỗi mốc cộng thêm 30 ngày | [BR-14] | ✅ |
| `JOB-UT-094` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_AdminKhongCanGoiTraPhi_DayTinThanhCong` | Admin, công ty không có gói | Thành công | [BR-14] | ✅ |
| `JOB-UT-095` | `Promote_GoiKhongXacDinh_NemBadRequestVaKhongThayDoi` (Theory: "FOO", "VIP_999") | PackageType không thuộc 3 gói | `BadRequestException` (đề xuất code `INVALID_PACKAGE_TYPE`); IsFeatured/IsUrgent/hạn/Priority không đổi; không ghi LogActivity | [BR-14] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_GoiKhongXacDinh_NemBadRequestVaKhongThayDoi` |
| `JOB-UT-096` | `Promote_DongNghiepCungCongTy_DuocDayTin` | NTD 300 cùng công ty (khác người đăng), công ty có PRO | Thành công (quyền đẩy tin theo công ty) | [BR-14] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_DongNghiepCungCongTy_DuocDayTin` |
| `JOB-UT-097` | `Promote_ThanhCong_GhiNhatKyPromote` | Đẩy tin thành công | 1 `LogActivity` `ModuleName = "Job"`, `Action = "PROMOTE"`, `AfterValue` chứa tên gói | [BR-14] | ✅ `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::Promote_ThanhCong_GhiNhatKyPromote` |

### 3.10 `GetJobByIdQueryHandler`

**File**: `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-098` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_TinKhongTonTai_TraNull` | Id không tồn tại | `null` (controller đổi thành 404) | — | ✅ |
| `JOB-UT-099` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_TinDaXoaMem_TraNull` | Tin đã xoá mềm | `null` | — | ✅ |
| `JOB-UT-100` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_TinCongKhaiNguoiXemKhach_AnDuLieuKiemDuyet` | InlineData PUBLISHED, EXPIRED, CLOSED; khách | Trả DTO; `RiskScore = 0`, `FraudWarningFlags = null`, `ModerationStatus = "APPROVED"` | [BR-15] | ✅ |
| `JOB-UT-101` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_TinChuaCongKhaiNguoiXemKhach_TraNull` | InlineData DRAFT, PENDING_REVIEW, REJECTED, PAUSED | `null` | [BR-15] | ✅ |
| `JOB-UT-102` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_TinNhapNhaTuyenDungCongTyKhac_TraNull` | NTD công ty khác xem tin DRAFT | `null` | [BR-15] | ✅ |
| `JOB-UT-103` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_TinNhapNhaTuyenDungCuaCongTy_ThayDuLieuKiemDuyet` | NTD cùng công ty xem DRAFT | Trả DTO kèm RiskScore/Flags/ModerationStatus thật | [BR-15] | ✅ |
| `JOB-UT-104` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_AdminXemTinChoDuyet_ThayDuLieuKiemDuyet` | Admin xem PENDING_REVIEW | Trả DTO kèm dữ liệu kiểm duyệt | [BR-15] | ✅ |
| `JOB-UT-105` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetById_CoNoiBatVaKhan_TinhTheoThoiHan` | InlineData (cờ, hạn): (true, null)→true; (true, +3)→true; (true, -1)→false; (false, +3)→false | `IsFeatured`/`IsUrgent` theo hạn hiệu lực | — | ✅ |

### 3.11 `GetJobsQueryHandler`

**File**: `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs`  **Phụ thuộc mock**: InMemory, `ICurrentUserService`, `ICacheService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-106` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_KhachVangLai_ChiThayTinCongKhaiConHanVaGhiCache` | Khách; có tin nháp, quá hạn, đã xoá | Chỉ tin PUBLISHED còn hạn; `SetAsync` với khoá `jobs:public:...`, TTL 2 phút | [BR-04] [BR-17] | ✅ |
| `JOB-UT-107` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_KhachVangLai_AnhXaDayDuDto` | Khách | Mọi trường DTO (tên công ty, logo, mã tỉnh/ngành...) ánh xạ đúng; công ty null → "Hệ thống HR" | — | ✅ |
| `JOB-UT-108` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_CacheCoSan_TraKetQuaCacheKhongGhiLai` | Cache có sẵn kết quả | Trả kết quả cache; không truy vấn/không `SetAsync` | [BR-17] | ✅ |
| `JOB-UT-109` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_KhoaCache_KhacNhauTheoBoLoc` | 2 query khác bộ lọc | 2 khoá cache khác nhau | [BR-17] | ✅ |
| `JOB-UT-110` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_SapXep_DungThuTu` | InlineData sort: newest, null, deadline_asc, deadline, salary_desc, salary, urgent, " FEATURED ", relevance (không từ khoá), "khac" (mặc định) | Thứ tự Id đúng từng chế độ | — | ✅ |
| `JOB-UT-111` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_SapXepMacDinh_UuTienTheoPriorityOrder` | Sort mặc định, PriorityOrder khác nhau | PriorityOrder cao lên trước | — | ✅ |
| `JOB-UT-112` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_SapXepLienQuanCoTuKhoa_TieuDeKhopLenTruoc` | sort=relevance + từ khoá | Tin có tiêu đề khớp lên trước | — | ✅ |
| `JOB-UT-113` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_TimBangThamSoQ_KhiKhongCoSearch` | Chỉ gửi `Q` | Lọc theo `Q` | — | ✅ |
| `JOB-UT-114` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_LocTheoCongTy_ChiTinCuaCongTyDo` | CompanyId = 2 | Chỉ tin công ty 2 | — | ✅ |
| `JOB-UT-115` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_PhanTrang_ChuanHoaThamSo` | InlineData (2,2); (0,0)→1/10; (-3,500)→1/200 | Meta.Page/PageSize/Total đúng | [BR-21] | ✅ |
| `JOB-UT-116` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_SuperAdmin_ThayMoiTinChuaXoaVaKhongDungCache` | User vai trò "Super Admin" | Thấy mọi tin chưa xoá; không đọc/ghi cache | [BR-16] | ✅ |
| `JOB-UT-117` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_SuperAdminLocTrangThai_DungKetQua` | InlineData "PENDING_REVIEW"; "xyz", " " (bỏ qua lọc) | Kết quả đúng | [BR-16] | ✅ |
| `JOB-UT-118` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_SuperAdminXemDangPublic_ChiThayBangTinCongKhai` | Admin + `View = "public"` | Chỉ bảng tin công khai | [BR-04] [BR-16] | ✅ |
| `JOB-UT-119` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_NhaTuyenDung_ThayMoiTinCuaCongTyMinh` | NTD | Mọi trạng thái của công ty mình, không thấy công ty khác | [BR-16] | ✅ |
| `JOB-UT-120` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_NhaTuyenDungLocTrangThai_DungKetQua` | InlineData "published", "draft", "khong-hop-le" | Kết quả đúng | [BR-16] | ✅ |
| `JOB-UT-121` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_VaiTroNhaTuyenDungNhungChuaCoHoSo_DanhSachRong` | Vai trò NTD, không có Employer | Danh sách rỗng | [BR-16] | ✅ |
| `JOB-UT-122` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_AdminTimTheoMaTin_TraDungTin` | InlineData "JOB-0004", "job3", "#5", " 6 " | Đúng 1 tin theo Id | [BR-16] | ✅ |
| `JOB-UT-123` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_NhaTuyenDungTimMaTinCongTyKhac_KhongThay` | NTD tìm mã tin công ty khác | Rỗng | [BR-16] | ✅ |
| `JOB-UT-124` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_AdminTimChuoiKhongPhaiMaTin_TimTheoTuKhoa` | Admin tìm "Job" | Tìm theo từ khoá | — | ✅ |
| `JOB-UT-125` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_KhachTimTheoMaTin_KhongDuocHieuLaMaTin` | Khách tìm "JOB-0001" | Rỗng (không lọc theo Id) | [BR-16] | ✅ |
| `JOB-UT-126` | `GetJobs_UsernameAdminNhungKhongPhaiAdmin_ChiThayBangTinCongKhai` | User `Username = "admin"`, không vai trò, `IsAdmin = false`; Status "draft" | Chỉ bảng tin công khai (không thấy tin nháp) | [BR-16] | ✅ `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_UsernameAdminNhungKhongPhaiAdmin_ChiThayBangTinCongKhai` |
| `JOB-UT-127` | `GetJobs_IsAdminKhongCoVaiTroTenSuperAdmin_ThayMoiTin` | `IsAdmin = true`, vai trò quản trị tên khác "Super Admin" | Thấy mọi tin chưa xoá, không dùng cache | [BR-16] | ✅ `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_IsAdminKhongCoVaiTroTenSuperAdmin_ThayMoiTin` |

> Test hiện có `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::GetJobs_TaiKhoanUsernameAdmin_DuocXemNhuSuperAdmin` đang khẳng định HÀNH VI SAI (BUG-JOB-05) nên **không** được đưa vào bảng; xoá/viết lại thành `JOB-UT-126` khi sửa lỗi.

### 3.12 `GetJobFacetsQueryHandler`

**File**: `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-128` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::Facets_KhongLoc_DemDungVaGopMaCu` | 4 tin công khai (mã cũ HN/IT/SALES + mã chuẩn), 1 nháp, 1 quá hạn, 1 đã xoá | Tổng chỉ đếm tin công khai; số đếm tỉnh/ngành gộp mã cũ vào mã chuẩn (HN → `ha-noi`, IT → `cong-nghe-thong-tin`); work mode, hình thức, kinh nghiệm, khoảng lương đúng | [BR-04] [BR-18] | ✅ |
| `JOB-UT-129` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::Facets_CoBoLocCheDoLamViec_DemTrenTapDaLoc` | Lọc WorkMode | Số đếm trên tập đã lọc | [BR-18] | ✅ |
| `JOB-UT-130` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::Facets_LocTheoTinh_NhanCaMaCuVaMaChuan` | Lọc tỉnh "ha-noi" | Đếm cả tin mã "HN" | [BR-18] | ✅ |
| `JOB-UT-131` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::Facets_KhongCoTin_TraSoDemRong` | DB trống | Tổng 0; các nhóm key cố định có giá trị 0 | [BR-18] | ✅ |

### 3.13 `GetFraudModerationDashboardQueryHandler`

**File**: `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-132` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::FraudDashboard_KhongCoDuLieu_TraToanSo0` | DB trống | Mọi số đếm 0, danh sách rỗng | [BR-20] | ✅ |
| `JOB-UT-133` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::FraudDashboard_DemTinTheoMucRuiRoVaTrangThai` | Tin RiskScore ≥ 40 / FLAGGED_RISK / PENDING_REVIEW / sạch / đã xoá | Total, Flagged, PendingReview, Clean đúng; tin xoá không đếm | [BR-20] | ✅ |
| `JOB-UT-134` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::FraudDashboard_CungDiemRuiRo_TinMoiHonLenTruocVaToiDa30` | > 30 tin rủi ro | Tối đa 30, sắp RiskScore giảm dần rồi CreatedAt giảm dần | [BR-20] | ✅ |
| `JOB-UT-135` | `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::FraudDashboard_BaoCaoViPham_DemTheoTrangThaiVaLay20MoiNhat` | > 20 báo cáo các trạng thái | Đếm PENDING/RESOLVED đúng; lấy 20 mới nhất | [BR-20] | ✅ |
| `JOB-UT-136` | `FraudDashboard_TenUngVienRong_DungTenTaiKhoanHoacAnDanh` (Theory: Candidate.FullName "" + User.FullName "Nguyễn A" → "Nguyễn A"; cả hai "" → "Ứng viên ẩn danh"; khoảng trắng "  " → như rỗng) | Báo cáo vi phạm có reporter tên rỗng | `ReporterName` đúng theo InlineData | [BR-20] | ✅ `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs::FraudDashboard_TenUngVienRong_DungTenTaiKhoanHoacAnDanh` |

### 3.14 `JobFilteringHelper`

**File đề xuất**: `HR.UnitTests/Jobs/JobFilteringHelperTests.cs` (dùng `IQueryable` từ List hoặc InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-137` | `ParsePostedDays_CacDinhDang_TraSoNgay` (Theory) | (3, null)→3; (0, "7d")→7; (null,"24h"/"1d"/"1")→1; "3d"→3; "week"→7; "month"/"30d"→30; "14"→14; "abc"→null; "0"→null; (null,null)→null | Đúng giá trị | — | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ParsePostedDays_CacDinhDang_TraSoNgay` |
| `JOB-UT-138` | `ApplySalaryBucket_KeyChuanVaAlias_LocDungKhoang` (Theory) | Tin lương 8–10tr, 15–25tr, 40–45tr, 55–70tr, null; bucket "under-10m"/"duoi-10", "10m-20m"/"10-15", "20m-35m", "35m-50m"/"30-50", "above-50m"/"tren-50", "negotiable"/"thoa-thuan", "xyz" | Đúng tập tin từng bucket; "xyz" không lọc; tin không lương chỉ thuộc "negotiable" | [BR-18] | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ApplySalaryBucket_KeyChuanVaAlias_LocDungKhoang` |
| `JOB-UT-139` | `ApplyWorkMode_TiengVietVaMaChuan_LocDung` (Theory) | "on-site", "Văn phòng", "kết hợp", "tu_xa", "REMOTE", "xyz", null | ONSITE/HYBRID/REMOTE đúng; "xyz"/null không lọc | — | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ApplyWorkMode_TiengVietVaMaChuan_LocDung` |
| `JOB-UT-140` | `ApplyEmploymentType_CacBiDanh_LocDung` (Theory) | "fulltime", "Toàn thời gian", "part-time", "hợp đồng", "thực tập", "freelance" | Lọc theo chuỗi tương ứng; giá trị lạ → Contains | — | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ApplyEmploymentType_CacBiDanh_LocDung` |
| `JOB-UT-141` | `ApplyExperienceLevel_CacMuc_LocDung` (Theory) | "intern", "fresher", "junior" (ExperienceYearsMin 1/2), "middle" (3/4), "senior" (≥5, "5+"), "lead" (theo tiêu đề), "manager" ("giám đốc" trong tiêu đề) | Đúng tập; "senior" KHÔNG khớp tin "3-5 năm" | — | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ApplyExperienceLevel_CacMuc_LocDung` |
| `JOB-UT-142` | `ResolveProvinceCodes_TenTinhVaMaCu_QuyVeMaChuan` | provinces "ha-noi,HCM", province null, city "Đà Nẵng" | Chứa mã chuẩn + mã cũ tương ứng (HN, HCM...), không trùng | [BR-18] | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ResolveProvinceCodes_TenTinhVaMaCu_QuyVeMaChuan` |
| `JOB-UT-143` | `ResolveCategoryCodes_TenNganhVaMaCu_QuyVeMaChuan` | categories "IT", industry "Kế toán - Kiểm toán" | Chứa `cong-nghe-thong-tin`, `ke-toan-kiem-toan` và mã cũ | [BR-18] | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ResolveCategoryCodes_TenNganhVaMaCu_QuyVeMaChuan` |
| `JOB-UT-144` | `ApplyCommonFilters_KhoangLuongTuDen_GiaoNhauVoiKhoangCuaTin` | salaryFrom 20tr, salaryTo 30tr | Lấy tin có khoảng giao [20,30] hoặc không công bố đầu tương ứng | — | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ApplyCommonFilters_KhoangLuongTuDen_GiaoNhauVoiKhoangCuaTin` |
| `JOB-UT-145` | `ApplyCommonFilters_NoiBatVaKhan_ChiTinConHieuLuc` | isFeatured/isUrgent = true; có tin hết hạn nổi bật | Chỉ tin còn hạn (Until null hoặc > now); false/null không lọc | — | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ApplyCommonFilters_NoiBatVaKhan_ChiTinConHieuLuc` |
| `JOB-UT-146` | `ApplyCommonFilters_DangTrongSoNgay_LocTheoCreatedAt` | postedWithinDays 3 | Chỉ tin `CreatedAt ≥ now - 3 ngày` | — | ✅ `HR.UnitTests/Jobs/JobFilteringHelperTests.cs::ApplyCommonFilters_DangTrongSoNgay_LocTheoCreatedAt` |

### 3.15 `JobCacheInvalidationBehavior`

**File đề xuất**: `HR.UnitTests/Jobs/JobCacheInvalidationBehaviorTests.cs`  **Phụ thuộc mock**: `ICacheService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `JOB-UT-147` | `Behavior_CommandTrongNamespaceJobs_XoaCacheBangTinCongKhai` (Theory: `ChangeJobStatusCommand`, `DeleteJobCommand`, `PromoteJobCommand`) | Handler chạy thành công | `RemoveByPrefixAsync("jobs:public:")` đúng 1 lần, trả response của handler | [BR-17] | ✅ `HR.UnitTests/Jobs/JobCacheInvalidationBehaviorTests.cs::Behavior_CommandTrongNamespaceJobs_XoaCacheBangTinCongKhai` |
| `JOB-UT-148` | `Behavior_RespondJobOfferVaResolveViolation_XoaCache` | `RespondJobOfferCommand`, `ResolveViolationReportCommand` | Gọi `RemoveByPrefixAsync` | [BR-17] | ✅ `HR.UnitTests/Jobs/JobCacheInvalidationBehaviorTests.cs::Behavior_RespondJobOfferVaResolveViolation_XoaCache` |
| `JOB-UT-149` | `Behavior_QueryHoacCommandNgoaiDanhSach_KhongXoaCache` | `GetJobsQuery`, `ToggleSaveJobCommand` | Không gọi `RemoveByPrefixAsync` | [BR-17] | ✅ `HR.UnitTests/Jobs/JobCacheInvalidationBehaviorTests.cs::Behavior_QueryHoacCommandNgoaiDanhSach_KhongXoaCache` |
| `JOB-UT-150` | `Behavior_HandlerNemLoi_KhongXoaCacheVaNemLaiLoi` | `next()` ném `ForbiddenException` | Exception lan ra; không gọi `RemoveByPrefixAsync` | [BR-17] | ✅ `HR.UnitTests/Jobs/JobCacheInvalidationBehaviorTests.cs::Behavior_HandlerNemLoi_KhongXoaCacheVaNemLaiLoi` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL 8), `ResetDatabaseAsync()` mỗi test, seed qua `TestDatabaseHelper` (`CreateCompanyAsync`, `CreateEmployerAsync`, `CreateCandidateAsync`, `CreateUserAsync(..., TestRoles.SuperAdmin)`, `NewJob`). Client đăng nhập: `CreateClientForUserAsync(userId)` (quyền theo DataSeeder); khách: `CreateAnonymousClient()`. Lỗi trả theo `ExceptionHandlingMiddleware`: `{ success: false, error: { code, message } }`.
**Lưu ý**: GET `/jobs` và `/jobs/facets` có `ResponseCache` 30 giây → mỗi test dùng query string riêng (ví dụ thêm `&source=<tên-test>`).

### 4.1 `GET /api/v1/jobs` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `JOB-IT-001` | Khách chỉ thấy tin công khai còn hạn | 1 PUBLISHED còn hạn, 1 PENDING_REVIEW, 1 PUBLISHED quá hạn; khách GET | `200`, `data.items` đúng 1 tin "Published Job" — `HR.IntegrationTests/Jobs/JobsControllerIntegrationTests.cs::Get_WhenCandidateSearch_ShouldReturnOnlyPublishedJobs` | [BR-04] | ✅ |
| `JOB-IT-002` | Cấu trúc ApiResponse | Khách GET `?page=1&pageSize=5` | `200`, JSON có `success`, `data.items`, `data.meta` — `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs::GetJobs_KhachVangLai_TraVeJsonDungCauTrucApiResponse` | — | ✅ |
| `JOB-IT-003` | Ma trận quyền: khách gọi được | `/api/v1/jobs?pageSize=1&source=rbac-matrix`, Anonymous | Không 401/403, < 500 — `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` | — | ✅ |
| `JOB-IT-004` | NTD thấy tin công ty mình (mọi trạng thái) | NTD công ty A; tin DRAFT của A, PUBLISHED của B | `200`, chỉ tin của A (kể cả DRAFT) | [BR-16] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::Get_NhaTuyenDung_ChiThayTinCongTyMinhKeCaNhap` |
| `JOB-IT-005` | `view=public` với Admin | Admin GET `?view=public` | `200`, chỉ tin PUBLISHED còn hạn | [BR-04] [BR-16] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::Get_AdminViewPublic_ChiThayTinCongKhaiConHan` |
| `JOB-IT-006` | Tìm kiếm có/không dấu (collation MySQL) | Tin "Kỹ sư Tự động hoá – Hà Nội", "Tu bổ công trình"; tìm "ha noi" và "Tự" | "ha noi" khớp tin Hà Nội; "Tự" chỉ khớp tin có "Tự" (phân biệt dấu) | — | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::Get_TimKiemCoVaKhongDau_DungCollationMySql` |
| `JOB-IT-007` | Cache công khai bị xoá sau khi đổi trạng thái | Khách GET (ghi cache) → NTD PATCH CLOSED → khách GET lại (query khác để tránh ResponseCache) | Lần 2 không còn tin đã đóng | [BR-17] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::Get_SauKhiDongTin_CacheCongKhaiBiXoa` |

### 4.2 `GET /api/v1/jobs/facets` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-008` | Số đếm khớp kết quả lọc | Seed tin nhiều tỉnh/ngành; GET facets và GET `/jobs?provinces=ha-noi` | `200`; `provinces["ha-noi"]` = `meta.total` của danh sách lọc | [BR-18] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::Facets_SoDemTinhKhopKetQuaLoc` |
| `JOB-IT-009` | Bộ lọc khác không dùng chung ResponseCache | GET `?mode=remote` rồi `?mode=hybrid` | `totalJobs` khác nhau theo bộ lọc | [BR-18] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::Facets_BoLocKhacNhau_KhongDungChungResponseCache` |
| `JOB-IT-010` | Không đếm tin không công khai | Chỉ có tin DRAFT/quá hạn | `200`, `totalJobs = 0` | [BR-04] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::Facets_ChiCoTinNhapVaQuaHan_TongBang0` |

### 4.3 `GET /api/v1/jobs/{id}` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-011` | Khách xem tin công khai | Tin PUBLISHED RiskScore 50 | `200`, `data.riskScore = 0`, `moderationStatus = "APPROVED"` | [BR-15] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::GetById_KhachXemTinCongKhai_AnDuLieuKiemDuyet` |
| `JOB-IT-012` | Khách xem tin nháp | Tin DRAFT | `404`, `JOB_NOT_FOUND` | [BR-15] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::GetById_KhachXemTinNhap_TraVe404` |
| `JOB-IT-013` | Id không tồn tại | id = 99999 | `404`, `JOB_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::GetById_IdKhongTonTai_TraVe404` |
| `JOB-IT-014` | NTD công ty xem tin nháp của mình | NTD công ty A, tin DRAFT của A | `200`, kèm dữ liệu kiểm duyệt thật | [BR-15] | ✅ `HR.IntegrationTests/Jobs/JobsQueryIntegrationTests.cs::GetById_NhaTuyenDungXemTinNhapCuaCongTy_ThayDuLieuKiemDuyet` |

### 4.4 `POST /api/v1/jobs` — permission `job:post`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-015` | Tạo thành công | NTD công ty đã xác minh, body hợp lệ | `201`, `data.status = "PENDING_REVIEW"` — `HR.IntegrationTests/Jobs/JobsControllerIntegrationTests.cs::Post_WhenActiveEmployer_ShouldReturn201Created` | [BR-03] [BR-05] | ✅ |
| `JOB-IT-016` | Ứng viên không có quyền | Ứng viên POST | `403`; DB 0 tin — `HR.IntegrationTests/Jobs/JobsControllerIntegrationTests.cs::Post_WhenCandidate_ShouldReturn403Forbidden` | — | ✅ |
| `JOB-IT-017` | Chưa đăng nhập | Không header Authorization | `401` | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Post_ChuaDangNhap_TraVe401` |
| `JOB-IT-018` | Công ty chưa xác minh | Company `verified: false` | `403`, mã `FORBIDDEN` (middleware trả mã chung cho `JOB_EMPLOYER_NOT_ACTIVE`); DB 0 tin | [BR-03] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Post_CongTyChuaXacMinh_TraVe403` |
| `JOB-IT-019` | Hạn nộp dưới 7 ngày | ExpiredAt = hôm nay + 3 | `400`, `VALIDATION_FAILED`, `details` có `ExpiredAt` | [BR-02] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Post_HanNopDuoi7Ngay_TraVe400` |
| `JOB-IT-020` | Lương âm không có lương đến | SalaryFrom = -5, SalaryTo = null | `400`, `VALIDATION_FAILED` (`SalaryFrom`); DB 0 tin | [BR-01] | ✅ `HR.IntegrationTests/Jobs/JobsControllerIntegrationTests.cs::Post_LuongTuAmKhongCoLuongDen_TraVe400` |
| `JOB-IT-021` | Vượt hạn mức gói | Gói FREE đã đủ tin mở | `403`, mã `FORBIDDEN` (middleware trả mã chung cho `PLAN_JOB_LIMIT_REACHED`); số tin không đổi | [BR-10] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Post_GoiFreeDaDuTinMo_TraVe403` |
| `JOB-IT-022` | Tiêu đề 151 ký tự | Title dài | `400`, `VALIDATION_FAILED` (không phải 500 MySQL) | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Post_TieuDe151KyTu_TraVe400` |

### 4.5 `PUT /api/v1/jobs/{id}` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-023` | Chủ tin sửa nội dung tin đã đăng | Tin PUBLISHED của NTD; đổi Title | `200`, `data = true`; DB `status = PENDING_REVIEW` | [BR-07] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Put_ChuTinSuaTieuDeTinDaDang_ChuyenVeChoDuyet` |
| `JOB-IT-024` | Id URL khác body | PUT `/jobs/1` body `id = 2` | `400`, `VALIDATION_FAILED`, details `id` | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Put_IdUrlKhacBody_TraVe400` |
| `JOB-IT-025` | NTD công ty khác | NTD B sửa tin của A | `403`, mã `FORBIDDEN` (middleware trả mã chung cho `JOB_FORBIDDEN_MODIFICATION`); DB không đổi | [BR-06] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Put_NhaTuyenDungCongTyKhac_TraVe403VaKhongDoi` |
| `JOB-IT-026` | Ứng viên | Ứng viên PUT | `403` (thiếu `job:manage`) | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Put_UngVien_TraVe403` |
| `JOB-IT-027` | Tin không tồn tại | id = 99999 (body id khớp) | `404`, `JOB_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Put_TinKhongTonTai_TraVe404` |
| `JOB-IT-028` | Lách kiểm duyệt qua PAUSED | Tin PAUSED đã duyệt → PUT đổi Title → PATCH status PUBLISHED | PUT `200` và DB `PENDING_REVIEW`; PATCH PUBLISHED của NTD bị `403` (mã `FORBIDDEN`, middleware trả mã chung cho `JOB_INVALID_STATUS_TRANSITION`); tin KHÔNG lên PUBLISHED khi chưa Admin duyệt | [BR-07] | ✅ `HR.IntegrationTests/Jobs/JobsControllerIntegrationTests.cs::UpdateThenPublish_TinTamDungSuaNoiDung_KhongLenPublished` |

### 4.6 `DELETE /api/v1/jobs/{id}` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-029` | Chủ tin xoá | NTD sở hữu | Không bị 403 — `HR.IntegrationTests/Authorization/TenantIsolationIntegrationTests.cs::DeleteJob_ChinhNhaTuyenDungSoHuu_KhongBiTuChoi` | [BR-06] | ✅ |
| `JOB-IT-030` | NTD công ty khác | NTD A xoá tin của B | `403`, tin không bị xoá — `HR.IntegrationTests/Authorization/TenantIsolationIntegrationTests.cs::DeleteJob_NhaTuyenDungCongTyKhac_TraVe403VaTinKhongBiXoa` | [BR-06] | ✅ |
| `JOB-IT-031` | Tin đã có hồ sơ | Có 1 Application | `400`, `JOB_HAS_APPLICATIONS`; DB `deleted_at` null | [BR-11] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Delete_TinDaCoHoSo_TraVe400VaKhongXoa` |
| `JOB-IT-032` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Delete_ChuaDangNhap_TraVe401` |
| `JOB-IT-033` | Xoá lần 2 | Tin đã xoá mềm | `404`, `JOB_NOT_FOUND` | [BR-11] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Delete_TinDaXoaMem_TraVe404` |
| `JOB-IT-034` | Xoá thành công ghi DB | Chủ tin, tin chưa có hồ sơ | `200`; DB `status = CLOSED`, `deleted_at`, `deleted_by = userId`; không còn trong GET công khai | [BR-11] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::Delete_ChuTinXoaTinChuaCoHoSo_XoaMemVaAnKhoiBangTin` |

### 4.7 `PATCH /api/v1/jobs/{id}/status` — permission `job:moderate` hoặc `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-035` | Chủ tin tạm dừng tin | Tin PUBLISHED; body `{ id, status: "PAUSED" }` | `200`; DB `PAUSED` | [BR-08] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::ChangeStatus_ChuTinTamDungTinDaDang_ThanhPaused` |
| `JOB-IT-036` | Chủ tin tự xuất bản tin chờ duyệt | PENDING_REVIEW → PUBLISHED | `403`, mã `FORBIDDEN` (middleware trả mã chung cho `JOB_INVALID_STATUS_TRANSITION`); DB giữ PENDING_REVIEW | [BR-08] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::ChangeStatus_ChuTinTuXuatBanTinChoDuyet_TraVe403` |
| `JOB-IT-037` | Từ chối không lý do | Admin, status REJECTED, note rỗng | `400`, `VALIDATION_FAILED` (`Note`) | [BR-12] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::ChangeStatus_AdminTuChoiKhongLyDo_TraVe400` |
| `JOB-IT-038` | Trạng thái không hợp lệ | status "ABC" | `400`, `VALIDATION_FAILED` | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::ChangeStatus_TrangThaiKhongHopLe_TraVe400` |
| `JOB-IT-039` | Id không khớp | URL 1, body id 2 | `400`, `VALIDATION_FAILED` | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::ChangeStatus_IdKhongKhop_TraVe400` |
| `JOB-IT-040` | Ứng viên | Ứng viên PATCH | `403` | — | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::ChangeStatus_UngVien_TraVe403` |
| `JOB-IT-041` | Xuất bản tin quá hạn | Admin PUBLISHED tin ExpiredAt hôm qua | `400`, `JOB_ALREADY_EXPIRED` | [BR-09] | ✅ `HR.IntegrationTests/Jobs/JobsCommandIntegrationTests.cs::ChangeStatus_AdminXuatBanTinQuaHan_TraVe400` |
| `JOB-IT-042` | Admin từ chối có lý do | Admin REJECTED, note "Sai ngành" | `200`; DB `moderation_notes = "Sai ngành"`, `moderated_at` ≠ null | [BR-12] | ✅ `HR.IntegrationTests/Jobs/JobsControllerIntegrationTests.cs::ChangeStatus_AdminTuChoiCoLyDo_LuuGhiChuKiemDuyet` |

### 4.8 `POST /api/v1/jobs/{id}/view` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-043` | Khách xem lần đầu | Khách POST | `200`, `data = true`; DB 1 `job_view_logs` (UserId null, IpAddress) | [BR-19] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::View_KhachXemLanDau_GhiMotLuotXem` |
| `JOB-IT-044` | Gọi lại trong 10 giây | Cùng ứng viên POST 2 lần liên tiếp | Vẫn 1 bản ghi | [BR-19] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::View_UngVienGoiLaiTrong10Giay_ChiGhiMotLan` |
| `JOB-IT-045` | Chủ tin tự xem | NTD đăng tin POST | `200`; 0 bản ghi | [BR-19] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::View_ChuTinTuXem_KhongGhiLuotXem` |
| `JOB-IT-046` | Tin không tồn tại / đã xoá | id = 99999 | `200`, `data = true`; 0 bản ghi | — | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::View_TinKhongTonTai_Tra200VaKhongGhi` |

### 4.9 `POST /api/v1/jobs/{id}/promote` — chỉ `[Authorize]` (phân quyền trong handler)

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-047` | Chủ tin có gói PRO đẩy tin | body `{ packageType: "FEATURED_14_DAYS" }` | `200`, `data.isFeatured = true`, `featuredUntil` ≈ +14 ngày; DB cập nhật | [BR-14] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Promote_ChuTinCoGoiPro_DayTinNoiBat14Ngay` |
| `JOB-IT-048` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Promote_ChuaDangNhap_TraVe401` |
| `JOB-IT-049` | Gói FREE | Công ty chỉ có FREE | `403`, mã `FORBIDDEN` (middleware trả mã chung cho `SUBSCRIPTION_REQUIRED`); DB không đổi | [BR-14] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Promote_CongTyChiCoGoiFree_TraVe403` |
| `JOB-IT-050` | NTD công ty khác | NTD B đẩy tin của A | `403`, `FORBIDDEN` | [BR-14] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Promote_NhaTuyenDungCongTyKhac_TraVe403` |
| `JOB-IT-051` | Gói không xác định | `packageType: "FOO"` | `400`; DB không đổi | [BR-14] | ✅ `HR.IntegrationTests/Jobs/JobsControllerIntegrationTests.cs::Promote_GoiKhongXacDinh_TraVe400VaKhongDoi` |

### 4.10 `GET /api/v1/jobs/moderation-dashboard` — permission `job:moderate` hoặc `user-role:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-052` | Admin xem dashboard | Seed tin rủi ro + báo cáo | `200`, số đếm đúng | [BR-20] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Dashboard_Admin_SoDemDung` |
| `JOB-IT-053` | NTD | NTD GET | `403` | [BR-20] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Dashboard_NhaTuyenDung_TraVe403` |
| `JOB-IT-054` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Dashboard_ChuaDangNhap_TraVe401` |

### 4.11 `POST /api/v1/jobs/{id}/moderate` — permission `job:moderate` hoặc `user-role:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `JOB-IT-055` | Admin khoá tin | `{ action: "REJECT_LOCK", note: "Lừa đảo" }` | `200`; DB `status = REJECTED`, `moderation_status = REJECTED_FRAUD`; 1 notification cho NTD; 1 log `MODERATE_REJECT_LOCK` | [BR-13] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Moderate_AdminKhoaTin_TuChoiThongBaoVaGhiLog` |
| `JOB-IT-056` | NTD tự duyệt | NTD (có `job:manage`) POST APPROVE | `403`; DB không đổi | [BR-13] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Moderate_NhaTuyenDungTuDuyet_TraVe403VaKhongDoi` |
| `JOB-IT-057` | Hành động sai | `{ action: "DELETE" }` | `400`, `INVALID_ACTION` | [BR-13] | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Moderate_HanhDongKhongHopLe_TraVe400` |
| `JOB-IT-058` | Tin không tồn tại | id = 99999 | `404`, `JOB_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Jobs/JobsPromotionModerationIntegrationTests.cs::Moderate_TinKhongTonTai_TraVe404` |

---

## 5. Frontend Tests

### 5.1 `jobs.service.ts`

**File**: `frontend/src/app/core/services/jobs.service.spec.ts` (mock `api.service`)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `JOB-FE-001` | `getJobs(params)` | `app/core/services/jobs.service.spec.ts::getJobs_WhenCalled_ShouldCallApiGetWithParams` | `api.get('/jobs', { params })` | ✅ |
| `JOB-FE-002` | `getJobById(id)` | `getJobById_WhenCalled_ShouldCallApiGetWithId` | `api.get('/jobs/5')` | ✅ `frontend/src/app/core/services/jobs.service.spec.ts::getJobById_WhenCalled_ShouldCallApiGetWithId` |
| `JOB-FE-003` | `createJob(data)` | `app/core/services/jobs.service.spec.ts::createJob_WhenValidDto_ShouldCallApiPostWithPayload` | `api.post('/jobs', data)` | ✅ |
| `JOB-FE-004` | `updateJob(id, data)` | `updateJob_WhenCalled_ShouldCallApiPutWithIdInBody` | `api.put('/jobs/5', { id: 5, ...data })` | ✅ `frontend/src/app/core/services/jobs.service.spec.ts::updateJob_WhenCalled_ShouldCallApiPutWithIdInBody` |
| `JOB-FE-005` | `deleteJob(id)` | `deleteJob_WhenCalled_ShouldCallApiDelete` | `api.delete('/jobs/5')` | ✅ `frontend/src/app/core/services/jobs.service.spec.ts::deleteJob_WhenCalled_ShouldCallApiDelete` |
| `JOB-FE-006` | `updateJobStatus(id, data)` | `app/core/services/jobs.service.spec.ts::updateJobStatus_WhenCalled_ShouldCallApiPatchWithPayload` | `api.patch('/jobs/5/status', { id: 5, ...data })` | ✅ |
| `JOB-FE-007` | `trackJobView(id)` | `trackJobView_WhenCalled_ShouldSkipToastHeaders` | `api.post('/jobs/5/view', null, { headers: { 'X-Skip-Success-Toast': 'true', 'X-Skip-Error-Toast': 'true' } })` | ✅ `frontend/src/app/core/services/jobs.service.spec.ts::trackJobView_WhenCalled_ShouldSkipToastHeaders` |
| `JOB-FE-008` | `promoteJob(id, packageType, notes)` | `promoteJob_WhenCalled_ShouldPostPackageAndNotes` | `api.post('/jobs/5/promote', { packageType, notes })` | ✅ `frontend/src/app/core/services/jobs.service.spec.ts::promoteJob_WhenCalled_ShouldPostPackageAndNotes` |

### 5.2 `moderation.service.ts` (phần thuộc JOB)

**File đề xuất**: `frontend/src/app/core/services/moderation.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `JOB-FE-009` | `getDashboard()` | `getDashboard_WhenCalled_ShouldReturnDataField` | Gọi `api.get('/jobs/moderation-dashboard')`, trả `res.data.data` | ✅ `frontend/src/app/core/services/moderation.service.spec.ts::getDashboard_WhenCalled_ShouldReturnDataField` |
| `JOB-FE-010` | `moderateJob(jobId, action, note)` | `moderateJob_WhenCalled_ShouldPostActionAndNote` | `api.post('/jobs/5/moderate', { action, note })`, trả `res.data.data` | ✅ `frontend/src/app/core/services/moderation.service.spec.ts::moderateJob_WhenCalled_ShouldPostActionAndNote` |

`resolveReport`, `getZaloStatus`, `testSendZns` thuộc VIO / INTG.

### 5.3 Component (khuyến khích)

| ID | Component | Test case | Kỳ vọng | TT |
|----|-----------|-----------|---------|----|
| `JOB-FE-011` | `features/jobs/pages/JobFormPage.tsx` | Nhập lương từ > lương đến / hạn nộp < 7 ngày | Hiện lỗi inline, không gọi `createJob` | 🚫 Trang UI (router/context), dự án chưa có @testing-library — kiểm bằng E2E |
| `JOB-FE-012` | `features/jobs/components/JobFilters.tsx` | Có `facets` | Badge số đếm tỉnh/ngành lấy từ facets theo mã chuẩn | 🚫 Trang UI (router/context), dự án chưa có @testing-library — kiểm bằng E2E |
| `JOB-FE-013` | `features/jobs/pages/FraudModerationPage.tsx` | Bấm "Khoá" một tin | Gọi `moderationService.moderateJob(id, 'REJECT_LOCK', note)` và tải lại dashboard | 🚫 Trang UI (router/context), dự án chưa có @testing-library — kiểm bằng E2E |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (môi trường dev, tạo theo mục 7 nếu chưa có): Admin `admin@hr.local`; NTD A `hr.a@congtya.vn` (công ty A đã xác minh, gói PRO); NTD A2 `hr2.a@congtya.vn` (cùng công ty A); NTD B `hr.b@congtyb.vn` (công ty B gói FREE); NTD C `hr.c@congtyc.vn` (công ty C chưa xác minh); Ứng viên `uv01@gmail.com`.

### JOB-E2E-01 Đăng tin → duyệt → hiển thị công khai [BR-03, BR-04, BR-05, BR-13]
- [ ] Đăng nhập NTD A → "Đăng tin" → nhập đủ trường, lương 20–30tr, hạn nộp +30 ngày → Gửi
- [ ] Tin hiện trong danh sách quản lý ở trạng thái "Chờ duyệt"
- [ ] Đăng xuất → trang `/jobs` KHÔNG có tin; mở `/jobs/{id}` → trang "Không tìm thấy"
- [ ] Đăng nhập Admin → Kiểm duyệt → "Duyệt" tin
- [ ] Khách mở `/jobs` → tin xuất hiện (cache tối đa 2 phút); chi tiết không hiển thị điểm rủi ro
- **Kỳ vọng**: tin chỉ công khai sau khi Admin duyệt.

### JOB-E2E-02 Công ty chưa xác minh không đăng được tin [BR-03]
- [ ] Đăng nhập NTD C → Đăng tin hợp lệ → Gửi
- **Kỳ vọng**: thông báo "Tài khoản doanh nghiệp chưa được duyệt (VERIFIED)."; không có tin mới.

### JOB-E2E-03 Validate form [BR-01, BR-02]
- [ ] Lương từ 30tr, lương đến 20tr → lỗi "Lương tối thiểu không được lớn hơn lương tối đa."
- [ ] Hạn nộp +3 ngày → lỗi khoảng 7–90 ngày; +91 ngày → lỗi
- [ ] Lương từ -5, bỏ trống lương đến → phải báo lỗi "Lương tối thiểu phải >= 0." (BUG-JOB-03)
- **Kỳ vọng**: không request nào tạo được tin sai quy tắc.

### JOB-E2E-04 Sửa tin đã duyệt phải duyệt lại [BR-07]
- [ ] NTD A sửa tiêu đề tin đang PUBLISHED → tin chuyển "Chờ duyệt", biến mất khỏi `/jobs`
- [ ] NTD A chỉ sửa lương của tin PUBLISHED khác → vẫn PUBLISHED
- [ ] (BUG-JOB-01) Tin PUBLISHED → "Tạm dừng" → sửa tiêu đề thành nội dung khác → "Bật lại"
- **Kỳ vọng**: bước cuối KHÔNG được lên PUBLISHED khi Admin chưa duyệt.

### JOB-E2E-05 Vòng đời trạng thái của NTD [BR-08, BR-09, BR-10]
- [ ] Tạm dừng / bật lại tin PUBLISHED → thành công
- [ ] Đóng tin → "Đã đóng"; thử mở lại tin đã đóng → báo không thể chuyển
- [ ] NTD B (FREE, đã đủ hạn mức) gửi duyệt tin nháp → thông báo hết hạn mức gói
- [ ] Bật lại tin PAUSED có hạn nộp đã qua → "Tin đã quá hạn nộp hồ sơ..."
- **Kỳ vọng**: đúng bảng chuyển trạng thái BR-08.

### JOB-E2E-06 Phân quyền sửa/xoá [BR-06, BR-11]
- [ ] NTD A2 (cùng công ty) thử sửa/xoá tin do NTD A đăng → bị từ chối "Bạn không có quyền..."
- [ ] NTD B gọi trực tiếp `DELETE /api/v1/jobs/{id tin A}` → 403
- [ ] NTD A xoá tin đã có hồ sơ → thông báo chuyển sang Đóng; xoá tin chưa có hồ sơ → biến mất khỏi danh sách
- **Kỳ vọng**: chỉ người đăng tin / Admin thao tác được.

### JOB-E2E-07 Kiểm duyệt & dashboard gian lận [BR-12, BR-13, BR-20]
- [ ] Admin mở "Kiểm duyệt gian lận" → số liệu hiển thị; NTD truy cập URL trực tiếp → bị chặn
- [ ] Admin "Khoá" một tin kèm lý do → NTD nhận thông báo chứa lý do; tin trạng thái "Bị từ chối"
- [ ] Admin từ chối tin qua đổi trạng thái kèm lý do → xem lại chi tiết tin: lý do được lưu (BUG-JOB-02)
- [ ] Báo cáo vi phạm từ ứng viên có họ tên rỗng → cột người báo cáo hiển thị tên tài khoản / "Ứng viên ẩn danh", không để trống (BUG-JOB-06)

### JOB-E2E-08 Đẩy tin [BR-14]
- [ ] NTD A (PRO) đẩy "Nổi bật 14 ngày" → tin có nhãn nổi bật, lên đầu sắp xếp "featured"
- [ ] Đẩy lần 2 khi còn hạn → hạn cộng dồn
- [ ] NTD B (FREE) đẩy tin → thông báo cần nâng cấp gói
- [ ] Gọi API với `packageType: "FOO"` → phải 400, tin không đổi (BUG-JOB-04)

### JOB-E2E-09 Tìm kiếm, lọc, facet, phân quyền danh sách [BR-04, BR-16, BR-18]
- [ ] Tìm "ha noi" → ra tin Hà Nội; tìm "Tự" → không ra tin chỉ có "Tu"
- [ ] Chọn tỉnh/ngành/khoảng lương → số badge facet khớp số kết quả
- [ ] Đăng nhập tài khoản có `Username = "admin"` nhưng không phải Admin → danh sách quản lý không thấy tin nháp của công ty khác (BUG-JOB-05)

### JOB-E2E-10 Lượt xem [BR-19]
- [ ] Ứng viên mở chi tiết tin, F5 liên tục trong 10 giây → báo cáo lượt xem chỉ tăng 1
- [ ] NTD A mở tin của mình → không tăng lượt xem

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `user_roles` | 1 Super Admin; NTD A, A2 (công ty A); NTD B (công ty B); NTD C (công ty C); 2 ứng viên; 1 user `Username = "admin"` không vai trò quản trị (BUG-JOB-05) |
| `companies` | A: verified, gói PRO còn hạn; B: verified, gói FREE đã đủ hạn mức tin mở; C: chưa xác minh |
| `employers` | A → Employer 10, A2 → Employer 30 (cùng công ty A), B → Employer 20, C → Employer 40 |
| `company_subscriptions` | A: PRO EndDate +20 ngày; B: FREE |
| `jobs` | Mỗi trạng thái DRAFT, PENDING_REVIEW, PUBLISHED (còn hạn / quá hạn / hết hạn hôm nay), PAUSED (đã duyệt), REJECTED, EXPIRED, CLOSED; 1 tin đã xoá mềm; tin mã tỉnh/ngành cũ (HN, IT) và chuẩn (ha-noi, cong-nghe-thong-tin); tin RiskScore 0/35/85; tin nổi bật/khẩn còn hạn và hết hạn |
| `applications` | 1 hồ sơ cho 1 tin PUBLISHED của A (ca JOB_HAS_APPLICATIONS) |
| `violation_reports` | PENDING và RESOLVED; 1 báo cáo của ứng viên có `full_name = ""` |
| Permissions | DataSeeder: NTD có `job:post`, `job:manage`; Admin có `job:moderate`, `user-role:*`; ứng viên không có quyền job quản lý |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Mọi ca ⏳ trong mục 3 đã viết và pass; mọi ca 🐞 pass sau khi sửa lỗi (đổi sang ✅)
- [ ] Handler + Validator module Jobs 100% line, ≥ 90% branch; `JobFilteringHelper` ≥ 95% line
- [ ] Mọi endpoint mục 4 có ≥ 1 happy + 2 error path và pass trên Testcontainers MySQL
- [ ] Test `GetJobs_TaiKhoanUsernameAdmin_DuocXemNhuSuperAdmin` (khẳng định hành vi sai) đã được xoá/thay
- [ ] E2E mục 6 pass 100%, kể cả bước kiểm thử lại BUG-JOB-01..06
- [ ] Không có `console.error` ở FE khi đi happy path đăng tin / duyệt / tìm kiếm
- [ ] PR được ít nhất 1 dev khác review
- [ ] Mục 9 không còn câu hỏi mở ảnh hưởng tới kỳ vọng test

---

## 9. Open Questions

- [ ] **Mâu thuẫn spec ↔ code (BR-02)**: 01-spec yêu cầu hạn nộp 7–90 ngày cho cả Tạo/Sửa; code khi Sửa cho phép từ hôm nay. Test viết theo code (giữ tin đang chạy còn < 7 ngày vẫn sửa được) — cần PO xác nhận.
- [ ] **01-spec BR-03** nói "chỉ công ty VERIFIED mới được gửi duyệt/xuất bản"; code chỉ kiểm tra khi Tạo. `ChangeJobStatus` (DRAFT→PENDING_REVIEW) không kiểm tra công ty còn VERIFIED hay không (ví dụ công ty bị chuyển về PENDING_VERIFICATION). Có cần thêm kiểm tra?
- [ ] **01-spec BR-06** (tự đóng tin khi đủ chỉ tiêu) nằm ở module JobOffer (`RespondJobOfferCommand`) — test thuộc OFFER, ở đây chỉ kiểm tra cache bị xoá (JOB-UT-148).
- [ ] `GetJobsQueryHandler` trả `RiskScore`, `FraudWarningFlags`, `ModerationStatus` cho cả khách (danh sách công khai), trong khi `GetJobById` ẩn các trường này với khách (BR-15). Có coi là lộ dữ liệu kiểm duyệt cần sửa (thêm BUG) không?
- [ ] `GetJobsQueryHandler` nhận diện NTD bằng tên vai trò `"Nhà tuyển dụng"` (cùng nhóm vấn đề với BUG-JOB-05). Có gộp vào cách sửa BUG-JOB-05 (dựa vào quyền / hồ sơ Employer) không?
- [ ] `ChangeJobStatus` do Admin chuyển → PUBLISHED không cập nhật `ModerationStatus = "APPROVED"` / `RiskScore` như `ModerateJob` APPROVE — có cần thống nhất 2 đường duyệt?
- [ ] `POST /jobs/{id}/promote` không có `[RequirePermission]` (chỉ `[Authorize]`); handler tự kiểm tra. Có thêm `job:manage` ở controller không?
- [ ] BUG-JOB-04: chốt mã lỗi cho gói không hợp lệ (đề xuất `INVALID_PACKAGE_TYPE`, 400) hoặc dùng validator `PromoteJobCommandValidator` (`VALIDATION_FAILED`).
- [ ] BUG-JOB-01: chọn cách sửa — (a) sửa nội dung tin PAUSED cũng chuyển PENDING_REVIEW, hay (b) PAUSED→PUBLISHED chỉ cho phép khi `ModerationStatus = APPROVED`. JOB-UT-033 viết theo (a), JOB-UT-067 theo (b): giữ ca phù hợp phương án chọn, ca còn lại đổi thành 🚫 kèm lý do.
- [ ] `TrackView` và `PromoteJob` truy cập `IApplicationDbContext` trực tiếp trong controller (TrackView) — có tách thành command để unit test được không?
- [ ] `03-api-contract.md` / `05` bản cũ dùng mã lỗi, trạng thái và mock không còn trong code (`IJobRepository`, `ACTIVE`, `PENDING`); cần cập nhật 03 theo mã lỗi ở mục 3/4 của tài liệu này.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `JobsController` (11 endpoint) có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler / Validator / helper trong phạm vi có unit test
- [ ] Mọi BR mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi chuyển trạng thái của BR-08 có test (JOB-UT-056/057)
- [ ] Manual E2E checklist cover hết user story chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-JOB-01` | Cao | `Jobs/CommandHandlers.cs:33-38`; `Commands/ChangeJobStatus/ChangeJobStatusHandler.cs:73-75` | Tin đã duyệt → NTD tạm dừng (PAUSED) → sửa nội dung thành tin lừa đảo (không bị đưa về chờ duyệt vì chỉ kiểm tra `Status == PUBLISHED`) → PAUSED→PUBLISHED | Nội dung đổi khi tin đã được duyệt (PUBLISHED hoặc PAUSED) phải qua duyệt lại; không được PAUSED→PUBLISHED khi nội dung chưa duyệt | JOB-UT-033, JOB-UT-067, JOB-UT-151 (hồi quy: Admin xuất bản qua PATCH status phải ghi APPROVED), JOB-IT-028, JOB-E2E-04 | Đã sửa |
| `BUG-JOB-02` | Trung bình | `Commands/ChangeJobStatus/ChangeJobStatusValidator.cs:16-19`; `ChangeJobStatusHandler.cs:66-67` | Admin chuyển REJECTED kèm Note (bắt buộc) → Note bị bỏ, `ModerationNotes`/`ModeratedAt` không đổi | Handler lưu `ModerationNotes = Note.Trim()`, `ModeratedAt = now` khi REJECTED (cân nhắc mọi thao tác của Admin) | JOB-UT-066, JOB-IT-042, JOB-E2E-07 | Đã sửa |
| `BUG-JOB-03` | Trung bình | `Commands/CreateJob/CreateJobValidator.cs:24-28`; `UpdateJobValidator.cs:28-32` | SalaryFrom = -5, SalaryTo = null → hợp lệ vì `.When(cả hai có giá trị)` áp cho cả `GreaterThanOrEqualTo(0)` | Tách rule: `GreaterThanOrEqualTo(0).When(SalaryFrom.HasValue)` riêng; `LessThanOrEqualTo(SalaryTo).When(cả hai có giá trị)` | JOB-UT-020, JOB-UT-045, JOB-IT-020, JOB-E2E-03 | Đã sửa |
| `BUG-JOB-04` | Trung bình | `Commands/PromoteJob/PromoteJobCommand.cs:95-96` (`case "COMBO_VIP_30_DAYS": default:`) | PackageType "FOO" → được gói COMBO VIP 30 ngày (gói đắt nhất) | `default` ném `BadRequestException` (400); hoặc validator chỉ nhận 3 gói (null → URGENT_7_DAYS giữ nguyên) | JOB-UT-095, JOB-IT-051, JOB-E2E-08 | Đã sửa |
| `BUG-JOB-05` | Cao | `Queries/GetJobs/GetJobsQueryHandler.cs:37-39` | Nhận diện Admin bằng vai trò tên "Super Admin" hoặc `Username == "admin"`: tài khoản tự đặt username "admin" thấy mọi tin nháp/kiểm duyệt; Admin có vai trò tên khác bị coi là khách | Dùng `ICurrentUserService.IsAdmin` (như các handler khác) | JOB-UT-126, JOB-UT-127, JOB-E2E-09 | Đã sửa |
| `BUG-JOB-06` | Thấp | `Queries/GetFraudModerationDashboard/GetFraudModerationDashboardQuery.cs:105` | Candidate.FullName = "" → `??` không fallback → ReporterName rỗng | Dùng `string.IsNullOrWhiteSpace` để fallback tên tài khoản rồi "Ứng viên ẩn danh" | JOB-UT-136, JOB-E2E-07 | Đã sửa |
| `BUG-JOB-07` | Trung bình | `HR.API/Controllers/JobsController.cs:27`, `:37`; `Program.cs` (`UseResponseCaching`) | `GET /jobs` và `GET /jobs/facets` có `[ResponseCache(Duration = 30)]` public nên middleware ResponseCaching giữ nguyên phản hồi 30 giây theo URL phía server, bỏ qua `JobCacheInvalidationBehavior` → tin vừa duyệt / ẩn / đóng không cập nhật ngay trên bảng tin công khai | Đổi sang `Location = ResponseCacheLocation.Client` (chỉ trình duyệt cache, `private`), server không giữ bản sao; cache dữ liệu `jobs:public:*` vẫn được xoá khi tin đổi | `INTG-IT-041` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | JOB-UT-014, 020, 021, 022, 041, 042, 043, 045 | JOB-IT-020 | JOB-E2E-03 |
| [BR-02] | JOB-UT-015, 016, 017, 036, 037 | JOB-IT-019 | JOB-E2E-03 |
| [BR-03] | JOB-UT-001, 002, 003, 004 | JOB-IT-015, 018 | JOB-E2E-01, 02 |
| [BR-04] | JOB-UT-106, 118, 128 | JOB-IT-001, 005, 010 | JOB-E2E-01, 09 |
| [BR-05] | JOB-UT-005, 008, 009 | JOB-IT-015 | JOB-E2E-01 |
| [BR-06] | JOB-UT-024, 027, 047, 050, 051, 053, 054, 055 | JOB-IT-025, 029, 030 | JOB-E2E-06 |
| [BR-07] | JOB-UT-025, 026, 027, 028, 033, 067, 151 | JOB-IT-023, 028 | JOB-E2E-04 |
| [BR-08] | JOB-UT-056, 057, 058 | JOB-IT-035, 036 | JOB-E2E-05 |
| [BR-09] | JOB-UT-059, 060, 061 | JOB-IT-041 | JOB-E2E-05 |
| [BR-10] | JOB-UT-007, 062, 063, 064, 065 | JOB-IT-021 | JOB-E2E-05 |
| [BR-11] | JOB-UT-048, 049 | JOB-IT-031, 033, 034 | JOB-E2E-06 |
| [BR-12] | JOB-UT-066, 070, 071 | JOB-IT-037, 042 | JOB-E2E-07 |
| [BR-13] | JOB-UT-073 → 079 | JOB-IT-055, 056, 057 | JOB-E2E-07 |
| [BR-14] | JOB-UT-082 → 097 | JOB-IT-047, 049, 050, 051 | JOB-E2E-08 |
| [BR-15] | JOB-UT-100 → 104 | JOB-IT-011, 012, 014 | JOB-E2E-01 |
| [BR-16] | JOB-UT-116 → 123, 125, 126, 127 | JOB-IT-004, 005 | JOB-E2E-09 |
| [BR-17] | JOB-UT-106, 108, 109, 147 → 150 | JOB-IT-007 | JOB-E2E-01 |
| [BR-18] | JOB-UT-128 → 131, 138, 142, 143 | JOB-IT-008, 009 | JOB-E2E-09 |
| [BR-19] | — | JOB-IT-043, 044, 045 | JOB-E2E-10 |
| [BR-20] | JOB-UT-132 → 136 | JOB-IT-052, 053 | JOB-E2E-07 |
| [BR-21] | JOB-UT-115 | — | — |
