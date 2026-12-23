# 05 — Test Plan: Báo cáo, Dashboard & Báo cáo mức lương (Reports)

> **Purpose**: Đặc tả đích toàn bộ test case của phân hệ báo cáo thống kê: báo cáo Nhà tuyển dụng (tổng hợp + phễu tuyển dụng), báo cáo hệ thống cho Admin, số liệu Dashboard theo vai trò và báo cáo mức lương công khai. Dev chỉ viết test/sửa code theo tài liệu; khi xong đổi ký hiệu TT.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `03-api-contract.md` của module (BR-01, BR-02, BR-04). Phần Dashboard và SalaryInsights chưa có đặc tả 01–04: test plan này là nguồn đặc tả hành vi (BR-05 trở đi định nghĩa ở mục 2.1).
> **Phạm vi code**: `backend/src/HR.Application/Reports/**` (GetEmployerSummary + Validator, GetRecruitmentFunnel, GetAdminSummary), `backend/src/HR.Application/Dashboard/**` (GetDashboardStatsQueryHandler), `backend/src/HR.Application/SalaryInsights/**` (GetSalaryInsightsHandler); `HR.API/Controllers/ReportsController.cs`, `DashboardController.cs`, `SalaryInsightsController.cs`; FE `frontend/src/app/core/services/report.service.ts`, `salary-insights.service.ts`, trang `features/reports/pages/EmployerDashboardPage.tsx`, `AdminDashboardPage.tsx`, `features/salary/pages/SalaryInsightsPage.tsx`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `RPT` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 4 query handler + 1 validator; `IApplicationDbContext` = EF Core InMemory, mock `ICurrentUserService` | xUnit + FluentAssertions + NSubstitute | ✅ |
| Integration (BE) | 5 endpoint: `/reports/employer/summary`, `/reports/employer/funnel`, `/reports/admin/summary`, `/dashboard/stats`, `/salary-insights` | xUnit + WebApplicationFactory (`HrApiFactory`) + Testcontainers MySQL | ✅ |
| Unit (FE) | `reportService`, `salaryInsightsService` | Vitest | ✅ |
| Component (FE) | Trang dashboard NTD/Admin, trang báo cáo lương | Vitest + React Testing Library | 🟡 |
| E2E | Dashboard NTD, Admin, Dashboard theo vai trò, trang lương | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: 100% line, ≥ 90% branch. Nhánh không thể xảy ra: không có.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/400 tuỳ endpoint; `/salary-insights` là công khai nên error path là tham số lạ/không có dữ liệu).
- Không được viết kỳ vọng theo hành vi sai (xem Phụ lục A).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Khoảng thời gian mặc định của báo cáo là 30 ngày gần nhất; cho phép tuỳ chỉnh `from`/`to`. | `01-feature-spec.md` BR-01; `GetEmployerSummaryQueryHandler.cs:36-42`, `GetAdminSummaryQueryHandler.cs:73-79` |
| [BR-02] | Nhà tuyển dụng chỉ xem số liệu thuộc sở hữu của mình; Admin (`report:view_all`) xem toàn hệ thống. Báo cáo NTD tính theo tin của chính Employer (`Job.EmployerId`); Dashboard tính theo công ty (`Job.CompanyId`). | `01-feature-spec.md` BR-02; `GetEmployerSummaryQueryHandler.cs:28-46`, `GetAdminSummaryQueryHandler.cs:25-29`, `Dashboard/QueryHandlers.cs:56-66` |
| [BR-04] | Tin/đơn/lịch phỏng vấn/offer đã xoá mềm (`DeletedAt != null`) không được tính vào báo cáo. | `01-feature-spec.md` BR-04; các điều kiện `DeletedAt == null` trong handler |
| [BR-05] | Tham số "đến ngày" dạng `yyyy-MM-dd` được tính trọn ngày (tới 23:59:59.9999999). Ngày `from`/`to` sai định dạng ở báo cáo NTD → 400 `VALIDATION_FAILED`. | `GetEmployerSummaryQueryValidator.cs`, `GetRecruitmentFunnelQueryHandler.cs:62-64`, `GetAdminSummaryQueryHandler.cs:66` |
| [BR-06] | Báo cáo Admin so sánh với kỳ trước cùng độ dài (`range` = `7` / `30` / `month` / khoảng tuỳ chọn; giá trị lạ → 30 ngày); `to < from` tự đảo; % xu hướng = (hiện tại − trước)/trước, kỳ trước = 0 thì 100% nếu hiện tại > 0, ngược lại 0%; nhãn: ≥20 "Tăng trưởng nhanh", >0 "Tăng trưởng ổn định", =0 "Ổn định", ≥−20 "Giảm nhẹ", còn lại "Cần thúc đẩy". | `GetAdminSummaryQueryHandler.cs:37-137` |
| [BR-07] | "Tin đang hoạt động" là ảnh chụp hiện tại (PUBLISHED và `ExpiredAt >= now`), không lọc theo kỳ; tỷ lệ = đang hoạt động / tổng tin chưa xoá (0 khi không có tin). | `GetAdminSummaryQueryHandler.cs:91-112` |
| [BR-08] | Phễu tuyển dụng tính luỹ kế: đơn ở giai đoạn sau được tính vào mọi giai đoạn trước; bằng chứng Interview/JobOffer (chưa xoá) đẩy đơn lên INTERVIEW/OFFER; offer ACCEPTED hoặc trạng thái HIRED → HIRED. Không có tin/không có đơn → 7 giai đoạn đều 0. | `GetRecruitmentFunnelQueryHandler.cs:43-165` |
| [BR-09] | Báo cáo NTD: không có offer trong kỳ thì đếm offer/tuyển theo trạng thái đơn (OFFER/HIRED); thời gian tuyển = thời điểm ứng viên chấp nhận offer (`RespondedAt ?? SignedAt`), không có thì `UpdatedAt` của đơn HIRED; không ép giá trị tối thiểu; Top 5 tin theo số đơn rồi lượt xem trong cùng kỳ. | `GetEmployerSummaryQueryHandler.cs:85-166` |
| [BR-10] | Dashboard theo vai trò: ADMIN thấy số liệu toàn hệ thống (+ số liệu NTD của công ty mình nếu có hồ sơ NTD, + số liệu ứng viên nếu có hồ sơ UV); EMPLOYER thấy số liệu công ty mình; CANDIDATE chỉ thấy số liệu của chính mình. Ưu tiên vai trò: ADMIN > EMPLOYER > CANDIDATE. Nhận diện Admin phải dùng `ICurrentUserService.IsAdmin`. | `Dashboard/QueryHandlers.cs:15-94` |
| [BR-11] | Báo cáo mức lương chỉ dùng tin thật trong 12 tháng gần nhất, trạng thái PUBLISHED/EXPIRED/CLOSED/PAUSED, chưa xoá, có công bố lương; lương quy về triệu VNĐ (≥ 1.000.000 thì chia 1 triệu), chỉ giữ giá trị 3–300 triệu; phân vị = phần tử `floor((n−1)·p)`. | `GetSalaryInsightsQuery.cs:27-37, 62-99, 148-178` |
| [BR-12] | Nhóm kinh nghiệm suy từ `ExperienceYearsMin`, nếu không có thì từ mô tả cấp bậc; Top 6 ngành theo số mẫu rồi trung vị; Top 8 kỹ năng theo trung vị; từ khoá kỹ năng khớp nguyên từ (không khớp chuỗi con: "java" không khớp "javascript", "ai" không khớp "email"). | `GetSalaryInsightsQuery.cs:39-53, 101-123, 158-171` |
| [BR-13] | `/salary-insights` công khai (AllowAnonymous); bộ lọc `all`/`tất cả`/`toàn quốc`/rỗng = không lọc; nhận cả mã slug lẫn tên ngành/tỉnh (dùng chung `JobFilteringHelper`). | `SalaryInsightsController.cs`, `GetSalaryInsightsQuery.cs:64-79, 139-146` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `GetEmployerSummaryQueryHandler` | 100% | |
| `GetEmployerSummaryQueryValidator` | 100% | Chưa có test validator riêng (phủ gián tiếp) |
| `GetRecruitmentFunnelQueryHandler` | 100% | Không có validator ngày → BUG-RPT-04 |
| `GetAdminSummaryQueryHandler` | 100% | |
| `GetDashboardStatsQueryHandler` | 100% | Test hiện có không khẳng định nhánh `?? 1` (BUG-RPT-01) |
| `GetSalaryInsightsHandler` | 100% | DTO `CategorySalaryDto` 42.8%, `SalaryBenchmarkDto` 55.5%, `SkillSalaryDto` 60% (getter không được đọc) |
| `ReportsController` | 69.2% | Chưa có IT cho `/employer/funnel` |
| `DashboardController` | 0% | Chưa có integration test |
| `SalaryInsightsController` | 0% | Chưa có integration test |

Khoảng trống: handler đã phủ đủ dòng, nhưng còn thiếu test validator, test cho 3 lỗi đã biết, và toàn bộ integration test của Dashboard, SalaryInsights, phễu tuyển dụng và báo cáo Admin (ngoài ma trận phân quyền).

---

## 3. Unit Tests (Backend)

### 3.1 `GetEmployerSummaryQueryHandler`

**File**: `HR.UnitTests/Reports/ReportsCoverageTests.cs` (và `HR.UnitTests/Reports/Queries/GetEmployerSummary/GetEmployerSummaryHandlerTests.cs`)   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService` (UserId)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RPT-UT-001` | `GetEmployerSummary_KhongPhaiNhaTuyenDung_NemForbidden` | UserId không có bản ghi Employer | Ném `ForbiddenException` (HTTP 403 `FORBIDDEN`) | [BR-02] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_KhongPhaiNhaTuyenDung_NemForbidden` |
| `RPT-UT-002` | `GetEmployerSummary_ChuaCoTin_TraToanSoKhong` | Employer chưa có tin (chỉ NTD khác có tin) | Trả `EmployerSummaryDto(0, 0, 0, 0.0)`, không truy vấn tiếp | [BR-02] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_ChuaCoTin_TraToanSoKhong` |
| `RPT-UT-003` | `GetEmployerSummary_DayDu_TinhPhongVanOfferVaThoiGianTuyen` | 3 tin (PUBLISHED/CLOSED/DRAFT) + tin NTD khác; đơn trong/ngoài kỳ; PV đã xoá; offer trong/ngoài kỳ; lượt xem trong/ngoài kỳ; khoảng `today-10..today` | TotalActiveJobs=1, Applications=3, Views=2, ApplyRate=150.0, Interviews=2, Completed=1, Offers=2, Hired=1, AcceptanceRate=50.0, TimeToHire=4.0; TopJobs đúng thứ tự (đơn rồi lượt xem), cùng kỳ | [BR-02] [BR-04] [BR-09] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_DayDu_TinhPhongVanOfferVaThoiGianTuyen` |
| `RPT-UT-004` | `GetEmployerSummary_KhongCoOfferTrongKy_DemTheoTrangThaiDon` | Không có offer trong kỳ; đơn HIRED + OFFER + APPLIED; offer ACCEPTED phát hành ngoài kỳ, không có RespondedAt/SignedAt | Offers=2, Hired=1, AcceptanceRate=50.0, TimeToHire=2.0 (dùng UpdatedAt); Views=0 nên ApplyRate=100.0 | [BR-09] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_KhongCoOfferTrongKy_DemTheoTrangThaiDon` |
| `RPT-UT-005` | `GetEmployerSummary_KhongCoDonTrongKy_CacChiSoBangKhong` | Có 1 tin PUBLISHED, đơn duy nhất cách 100 ngày, không truyền from/to | TotalActiveJobs=1, mọi chỉ số khác = 0 | [BR-01] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_KhongCoDonTrongKy_CacChiSoBangKhong` |
| `RPT-UT-006` | `GetEmployerSummary_OfferDaKyMaChuaPhanHoi_DungThoiDiemKy` | Offer ACCEPTED có SignedAt, RespondedAt = null | TimeToHire tính tới SignedAt (3.0 ngày) | [BR-09] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_OfferDaKyMaChuaPhanHoi_DungThoiDiemKy` |
| `RPT-UT-007` | `Handle_WhenValidEmployer_ShouldReturnSummary` | Employer có 1 tin PUBLISHED, 1 đơn, 1 lượt xem | Active=1, Applications=1, Views=1, ApplyRate=100.0 | [BR-02] | ✅ `HR.UnitTests/Reports/Queries/GetEmployerSummary/GetEmployerSummaryHandlerTests.cs::Handle_WhenValidEmployer_ShouldReturnSummary` |
| `RPT-UT-008` | `Handle_ShouldEnforceEmployerDataIsolation` | 2 Employer cùng dữ liệu; Employer A truy vấn | Chỉ tính tin/đơn/lượt xem của Employer A | [BR-02] | ✅ `HR.UnitTests/Reports/Queries/GetEmployerSummary/GetEmployerSummaryHandlerTests.cs::Handle_ShouldEnforceEmployerDataIsolation` |
| `RPT-UT-009` | `GetEmployerSummary_KhongTruyenNgay_Mac30NgayTinhDenHetHomNay` | Đơn ngày `Today-30` (00:00), `Today-31`, hôm nay 23:00; không truyền from/to | Đếm đơn `Today-30` và hôm nay 23:00, không đếm `Today-31` | [BR-01] [BR-05] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_KhongTruyenNgay_Mac30NgayTinhDenHetHomNay` |
| `RPT-UT-010` | `GetEmployerSummary_TinDaXoaMem_KhongTinhVaoTopJobsVaSoTinHoatDong` | Tin PUBLISHED có DeletedAt + đơn của tin đó | Không xuất hiện trong TopJobs, không tính vào TotalActiveJobs/Applications | [BR-04] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_TinDaXoaMem_KhongTinhVaoTopJobsVaSoTinHoatDong` |
| `RPT-UT-011` | `GetEmployerSummary_HonNamTin_TopJobsChiLay5` | 7 tin, số đơn khác nhau | TopJobs có đúng 5 phần tử, giảm dần theo Applications rồi Views | [BR-09] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetEmployerSummary_HonNamTin_TopJobsChiLay5` |

### 3.2 `GetEmployerSummaryQueryValidator`

**File**: đề xuất `HR.UnitTests/Reports/GetEmployerSummaryQueryValidatorTests.cs`   **Phụ thuộc mock**: không

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RPT-UT-012` | `Validate_TuNgaySaiDinhDang_CoLoiTruongFrom` | `From = "2026-13-45"` | Lỗi trên `From`, message "Ngày bắt đầu không đúng định dạng YYYY-MM-DD" | [BR-05] | ✅ `HR.UnitTests/Reports/GetEmployerSummaryQueryValidatorTests.cs::Validate_TuNgaySaiDinhDang_CoLoiTruongFrom` |
| `RPT-UT-013` | `Validate_DenNgaySaiDinhDang_CoLoiTruongTo` | `To = "abc"` | Lỗi trên `To`, message "Ngày kết thúc không đúng định dạng YYYY-MM-DD" | [BR-05] | ✅ `HR.UnitTests/Reports/GetEmployerSummaryQueryValidatorTests.cs::Validate_DenNgaySaiDinhDang_CoLoiTruongTo` |
| `RPT-UT-014` | `Validate_KhongTruyenNgay_HopLe` | Theory: `(null, null)`, `("", "")` | Không có lỗi (rule chỉ áp dụng khi có giá trị) | [BR-01] | ✅ `HR.UnitTests/Reports/GetEmployerSummaryQueryValidatorTests.cs::Validate_KhongTruyenNgay_HopLe` |
| `RPT-UT-015` | `Validate_NgayHopLe_KhongCoLoi` | `From = "2026-12-01"`, `To = "2026-12-31"` | Không có lỗi | [BR-05] | ✅ `HR.UnitTests/Reports/GetEmployerSummaryQueryValidatorTests.cs::Validate_NgayHopLe_KhongCoLoi` |

### 3.3 `GetRecruitmentFunnelQueryHandler`

**File**: `HR.UnitTests/Reports/ReportsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RPT-UT-016` | `GetRecruitmentFunnel_KhongPhaiNhaTuyenDung_NemForbidden` | UserId không có Employer | Ném `ForbiddenException` | [BR-02] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetRecruitmentFunnel_KhongPhaiNhaTuyenDung_NemForbidden` |
| `RPT-UT-017` | `GetRecruitmentFunnel_ChuaCoTin_TraPheuToanSoKhong` | Employer chưa có tin | 7 giai đoạn APPLIED…REJECTED đều = 0, đúng thứ tự | [BR-08] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetRecruitmentFunnel_ChuaCoTin_TraPheuToanSoKhong` |
| `RPT-UT-018` | `GetRecruitmentFunnel_KhongCoDonTrongKhoang_TraPheuToanSoKhong` | Có tin, đơn nằm ngoài khoảng lọc | 7 giai đoạn đều = 0 | [BR-08] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetRecruitmentFunnel_KhongCoDonTrongKhoang_TraPheuToanSoKhong` |
| `RPT-UT-019` | `GetRecruitmentFunnel_CoDuLieu_TinhLuyKeTheoGiaiDoanVaBangChung` | 10 đơn hợp lệ với đủ trạng thái; đơn APPLIED có PV; đơn SCREENING có offer; đơn OFFER có offer ACCEPTED; PV/offer/đơn đã xoá; đơn của NTD khác | APPLIED=10, SCREENING=8, SHORTLISTED=7, INTERVIEW=6, OFFER=3, HIRED=2, REJECTED=1 | [BR-02] [BR-04] [BR-08] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetRecruitmentFunnel_CoDuLieu_TinhLuyKeTheoGiaiDoanVaBangChung` |
| `RPT-UT-020` | `GetRecruitmentFunnel_LocTheoNgay_DenNgayTinhTronNgay` | Đơn trước/đầu/cuối ngày "đến"/sau khoảng; gọi với cả 2 ngày, chỉ from, chỉ to | both: APPLIED=2, HIRED=1; chỉ from: 3; chỉ to: 1 | [BR-05] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetRecruitmentFunnel_LocTheoNgay_DenNgayTinhTronNgay` |
| `RPT-UT-021` | `GetRecruitmentFunnel_NgaySaiDinhDang_NemValidationException` | `From = "abc"` (qua `ValidationBehavior` với validator mới) | Ném `ValidationException` (400 `VALIDATION_FAILED`), không phải `FormatException` | [BR-05] | ✅ `HR.UnitTests/Reports/GetRecruitmentFunnelQueryValidatorTests.cs::GetRecruitmentFunnel_NgaySaiDinhDang_NemValidationException` |

### 3.4 `GetAdminSummaryQueryHandler`

**File**: `HR.UnitTests/Reports/ReportsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService` (`HasPermission("report:view_all")`)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RPT-UT-022` | `GetAdminSummary_KhongCoQuyenXemBaoCaoHeThong_NemForbidden` | `HasPermission("report:view_all") = false` | Ném `ForbiddenException` | [BR-02] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_KhongCoQuyenXemBaoCaoHeThong_NemForbidden` |
| `RPT-UT-023` | `GetAdminSummary_KhoangTuyChon_DemKyHienTaiVaKyTruocCungDoDai` | from/to tuỳ chọn; dữ liệu trong kỳ, kỳ trước, đã xoá | Đếm đúng 4 chỉ số kỳ hiện tại; kỳ trước cùng độ dài, bản ghi xoá mềm không tính | [BR-04] [BR-06] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_KhoangTuyChon_DemKyHienTaiVaKyTruocCungDoDai` |
| `RPT-UT-024` | `GetAdminSummary_XuHuongTinDang_TinhPhanTramVaNhan` | Theory (hiện tại, trước → %, nhãn): (6,5→20 "Tăng trưởng nhanh"), (11,10→10 "Tăng trưởng ổn định"), (5,5→0 "Ổn định"), (0,0→0), (4,5→−20 "Giảm nhẹ"), (3,5→−40 "Cần thúc đẩy"), (0,3→−100) | `JobsTrendPercentage`, `JobsTrendLabel` đúng | [BR-06] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_XuHuongTinDang_TinhPhanTramVaNhan` |
| `RPT-UT-025` | `GetAdminSummary_DenNgayTruocTuNgay_TuDongDaoNguoc` | `to < from` | Hai mốc được đảo, số liệu như khi truyền đúng thứ tự | [BR-06] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_DenNgayTruocTuNgay_TuDongDaoNguoc` |
| `RPT-UT-026` | `GetAdminSummary_DenNgayCoGio_KhongMoRongDenCuoiNgay` | `to` có phần giờ | Dùng đúng mốc giờ, không cộng tới cuối ngày | [BR-05] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_DenNgayCoGio_KhongMoRongDenCuoiNgay` |
| `RPT-UT-027` | `GetAdminSummary_ChiCoTuNgay_TinhDenHienTai` | Chỉ có `from` | `to` = thời điểm hiện tại | [BR-01] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_ChiCoTuNgay_TinhDenHienTai` |
| `RPT-UT-028` | `GetAdminSummary_Mac30Ngay_DemTrong30NgayVaSoVoi30NgayTruoc` | Theory (from, range): (null,null), ("khong-phai-ngay",null), (null,"30"), (null,"abc") | Kỳ = 30 ngày gần nhất, kỳ trước = 30 ngày trước đó | [BR-01] [BR-06] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_Mac30Ngay_DemTrong30NgayVaSoVoi30NgayTruoc` |
| `RPT-UT-029` | `GetAdminSummary_Khoang7Ngay_SoVoi7NgayTruocDo` | `range = "7"` | Kỳ 7 ngày, kỳ trước 7 ngày liền trước | [BR-06] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_Khoang7Ngay_SoVoi7NgayTruocDo` |
| `RPT-UT-030` | `GetAdminSummary_KhoangThang_TuDauThangSoVoiThangTruoc` | `range = "month"` | Từ ngày 1 tháng hiện tại; kỳ trước = tháng trước | [BR-06] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_KhoangThang_TuDauThangSoVoiThangTruoc` |
| `RPT-UT-031` | `GetAdminSummary_TinDangHoatDong_LaAnhChupHienTaiKhongTheoKy` | Tin PUBLISHED tạo từ lâu còn hạn; tin hết hạn; tin DRAFT | ActiveJobs đếm tin PUBLISHED còn hạn bất kể ngày tạo; ActiveJobsRate làm tròn 1 chữ số; TotalJobsAllTime = tổng tin chưa xoá | [BR-07] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_TinDangHoatDong_LaAnhChupHienTaiKhongTheoKy` |
| `RPT-UT-032` | `GetAdminSummary_KhongCoTinNao_TyLeHoatDongBangKhong` | DB không có tin | ActiveJobsRate = 0 (không chia cho 0) | [BR-07] | ✅ `HR.UnitTests/Reports/ReportsCoverageTests.cs::GetAdminSummary_KhongCoTinNao_TyLeHoatDongBangKhong` |

### 3.5 `GetDashboardStatsQueryHandler`

**File**: `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory, seed Users/UserRoles/Roles), `ICurrentUserService` (UserId, IsAdmin)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RPT-UT-033` | `Handle_NguoiDungKhongTonTai_VaiTroUngVienVaToanSo0` | UserId = 0 (không có User) | `UserRole = "CANDIDATE"`, mọi số = 0 | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_NguoiDungKhongTonTai_VaiTroUngVienVaToanSo0` |
| `RPT-UT-034` | `Handle_UngVien_ChiDemDuLieuCuaChinhMinh` | Ứng viên có 3 đơn, 2 PV SCHEDULED + 1 PV huỷ, 2 tin đã lưu | Applied=3, InterviewsScheduled=2, Saved=2; số liệu NTD/Admin = 0 | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_UngVien_ChiDemDuLieuCuaChinhMinh` |
| `RPT-UT-035` | `Handle_VaiTroUngVienNhungChuaCoHoSo_SoLieuBang0` | Có role Ứng viên, chưa có Candidate | CANDIDATE, mọi số = 0 | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_VaiTroUngVienNhungChuaCoHoSo_SoLieuBang0` |
| `RPT-UT-036` | `Handle_NhaTuyenDung_DemTinVaHoSoCuaCongTyMinh` | NTD công ty 1; có tin DRAFT và đơn vào công ty khác | EMPLOYER; ActiveJobs=2, TotalApplicants=4, Shortlisted=2, Hired=1; số liệu toàn hệ thống = 0 | [BR-02] [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_NhaTuyenDung_DemTinVaHoSoCuaCongTyMinh` |
| `RPT-UT-037` | `Handle_VaiTroNhaTuyenDungNhungChuaCoHoSoCongTy_SoLieuBang0` | Role NTD, chưa có Employer | EMPLOYER, số liệu tuyển dụng = 0 | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_VaiTroNhaTuyenDungNhungChuaCoHoSoCongTy_SoLieuBang0` |
| `RPT-UT-038` | `Handle_VuaLaNhaTuyenDungVuaLaUngVien_UuTienVaiTroNhaTuyenDungVaCoCaHaiSoLieu` | User có cả 2 role và cả 2 hồ sơ | `UserRole = "EMPLOYER"`, có cả số liệu tuyển dụng và số tin đã lưu | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_VuaLaNhaTuyenDungVuaLaUngVien_UuTienVaiTroNhaTuyenDungVaCoCaHaiSoLieu` |
| `RPT-UT-039` | `Handle_SuperAdmin_DemToanHeThong` | Role Super Admin, không có hồ sơ NTD/UV | ADMIN; TotalCandidates=2, Employers=2, Jobs=4, Companies=3, VerificationRequests=2; Applied=0 | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_SuperAdmin_DemToanHeThong` |
| `RPT-UT-040` | `Handle_TaiKhoanUsernameAdmin_LaAdminVaCoSoLieuTuyenDungCuaCongTyMinh` | Username "admin", là NTD công ty 2 | ADMIN; số liệu tuyển dụng theo công ty 2 | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_TaiKhoanUsernameAdmin_LaAdminVaCoSoLieuTuyenDungCuaCongTyMinh` |
| `RPT-UT-041` | `Handle_SuperAdminCoHoSoUngVien_CoSoLieuUngVien` | Admin có hồ sơ ứng viên | ADMIN, có Applied/Interviews/Saved của chính họ | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_SuperAdminCoHoSoUngVien_CoSoLieuUngVien` |
| `RPT-UT-042` | `Handle_HoSoDaXoaMem_KhongDuocDem` | Đơn vào công ty NTD bị xoá mềm | TotalApplicants=3, Hired=0 | [BR-04] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_HoSoDaXoaMem_KhongDuocDem` |
| `RPT-UT-043` | `Handle_AdminKhongCoHoSoNhaTuyenDung_KhongLaySoLieuCongTySo1` | Admin không có Employer; công ty #1 có 2 tin PUBLISHED, 4 đơn | ActiveJobs = TotalApplicants = Shortlisted = Hired = 0 (không mượn công ty #1) | [BR-02] [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_AdminKhongCoHoSoNhaTuyenDung_KhongLaySoLieuCongTySo1` |
| `RPT-UT-044` | `Handle_IsAdminTheoCurrentUser_LaAdmin` | User có role "Admin" (không phải "Super Admin"), `IsAdmin = true` | `UserRole = "ADMIN"`, có số liệu toàn hệ thống | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_IsAdminTheoCurrentUser_LaAdmin` |
| `RPT-UT-045` | `Handle_UsernameAdminNhungKhongPhaiAdmin_KhongLaAdmin` | Username "admin" nhưng `IsAdmin = false`, role Ứng viên | `UserRole = "CANDIDATE"`, số liệu toàn hệ thống = 0 | [BR-10] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_UsernameAdminNhungKhongPhaiAdmin_KhongLaAdmin` |
| `RPT-UT-046` | `Handle_TinDaXoaMem_KhongTinhVaoTinDangHoatDong` | Tin PUBLISHED của công ty NTD có DeletedAt | Không tính vào ActiveJobs; Admin TotalJobs cũng không tính | [BR-04] | ✅ `HR.UnitTests/Dashboard/DashboardStatsCoverageTests.cs::Handle_TinDaXoaMem_KhongTinhVaoTinDangHoatDong` |

### 3.6 `GetSalaryInsightsHandler`

**File**: `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RPT-UT-047` | `Handle_KhongCoDuLieu_TraSo0VaDanhSachRong` | Không có tin | Mọi số = 0, 3 danh sách rỗng, QueryCategory "Tất cả ngành nghề", QueryLocation "Toàn quốc" | [BR-11] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_KhongCoDuLieu_TraSo0VaDanhSachRong` |
| `RPT-UT-048` | `Handle_BaTinCoLuong_TinhTrungBinhVaPhanVi` | 3 tin có lương | Average làm tròn 1 chữ số, Median/P25/P75 theo `floor((n−1)p)` | [BR-11] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_BaTinCoLuong_TinhTrungBinhVaPhanVi` |
| `RPT-UT-049` | `Handle_TrangThaiTin_ChiTinDaCongBoLaDuLieuThiTruong` | Theory: PUBLISHED/EXPIRED/CLOSED/PAUSED → tính; DRAFT/PENDING_REVIEW/REJECTED → không | Đúng theo trạng thái | [BR-11] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_TrangThaiTin_ChiTinDaCongBoLaDuLieuThiTruong` |
| `RPT-UT-050` | `Handle_TinCuHon12ThangHoacDaXoaHoacKhongCoLuong_BiLoai` | Tin > 12 tháng, tin xoá mềm, tin không có lương | Không vào mẫu | [BR-04] [BR-11] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_TinCuHon12ThangHoacDaXoaHoacKhongCoLuong_BiLoai` |
| `RPT-UT-051` | `Handle_QuyDoiLuong_RaTrieuVnd` | Theory: (18e6,null→18), (null,22e6→22), (12,18→15), (12.5e6,13e6→12.8), (3e6→3 biên dưới), (300e6→300 biên trên) | Lương mẫu đúng triệu VNĐ | [BR-11] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_QuyDoiLuong_RaTrieuVnd` |
| `RPT-UT-052` | `Handle_LuongBatThuong_BiLoaiKhoiMau` | Theory: 2e6, 500e6, (500e3, 900e3), (0, 0) | Không vào mẫu | [BR-11] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_LuongBatThuong_BiLoaiKhoiMau` |
| `RPT-UT-053` | `Handle_NhomKinhNghiem_SuyRaDungNhom` | Theory 18 bộ: số năm ưu tiên hơn mô tả; "Intern", "Fresher", "Thực tập sinh", "Không yêu cầu kinh nghiệm", "Dưới 1 năm", "Junior", "2 năm kinh nghiệm", "Middle", "Mid-level", "Senior", "Trên 5 năm", "Team Lead", "Manager", "Trưởng phòng", "Giám đốc", 10 năm | Vào đúng nhóm | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_NhomKinhNghiem_SuyRaDungNhom` |
| `RPT-UT-054` | `Handle_KhongXacDinhDuocKinhNghiem_KhongVaoNhomNao` | Theory: "", "Không rõ", "150 năm" | Không vào nhóm nào (vẫn tính vào tổng) | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_KhongXacDinhDuocKinhNghiem_KhongVaoNhomNao` |
| `RPT-UT-055` | `Handle_NhomKinhNghiem_TinhMinMaxVaPhanVi` | Nhiều tin cùng nhóm | Min/Max/Median/P25/P75/SampleCount đúng | [BR-11] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_NhomKinhNghiem_TinhMinMaxVaPhanVi` |
| `RPT-UT-056` | `Handle_NhomTheoNganh_SapXepTheoSoMauRoiTrungViVaGanKhac` | Ngành rỗng → "Khác"; nhiều ngành | Sắp theo số mẫu giảm dần rồi trung vị | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_NhomTheoNganh_SapXepTheoSoMauRoiTrungViVaGanKhac` |
| `RPT-UT-057` | `Handle_NhomTheoNganh_ToiDa6Nganh` | 8 ngành | ByCategory có 6 phần tử | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_NhomTheoNganh_ToiDa6Nganh` |
| `RPT-UT-058` | `Handle_KyNang_TimTheoTieuDeVaYeuCauSapXepTheoTrungVi` | Từ khoá ở Title và Requirements | Kỹ năng được nhận diện, sắp theo trung vị giảm dần | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_KyNang_TimTheoTieuDeVaYeuCauSapXepTheoTrungVi` |
| `RPT-UT-059` | `Handle_KyNangAiCanTachTu_KhongKhopChuoiCon` | Tin "Kỹ sư" yêu cầu "maintain hệ thống" + tin "Kỹ sư AI" | Chỉ tin "Kỹ sư AI" vào "AI / Machine Learning" (60 triệu, 1 tin) | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_KyNangAiCanTachTu_KhongKhopChuoiCon` |
| `RPT-UT-060` | `Handle_KyNang_ToiDa8KyNang` | Tin khớp > 8 kỹ năng | TopPayingSkills có 8 phần tử | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_KyNang_ToiDa8KyNang` |
| `RPT-UT-061` | `Handle_BoLocTatCa_KhongLoc` | Theory: (null,null), ("all","ALL"), ("Tất cả","toàn quốc"), ("  ","") | Không lọc; nhãn mặc định | [BR-13] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_BoLocTatCa_KhongLoc` |
| `RPT-UT-062` | `Handle_LocTheoNganhVaTinh_NhanCaMaCu` | Lọc ngành + tỉnh theo slug và theo tên | Chỉ tin khớp; QueryCategory/QueryLocation = giá trị truyền vào | [BR-13] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_LocTheoNganhVaTinh_NhanCaMaCu` |
| `RPT-UT-063` | `Handle_KyNangJavaScript_KhongTinhVaoJava` | 1 tin "ReactJS / JavaScript Developer" (không có "java" đứng riêng) | Tin chỉ vào "React / Frontend", KHÔNG vào "Java / Spring" | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_KyNangJavaScript_KhongTinhVaoJava` |
| `RPT-UT-064` | `Handle_KyNangJavaDungRieng_VanTinhVaoJava` | Tin "Java Developer (Spring Boot)" | Vào "Java / Spring" (bản sửa BUG-RPT-03 không làm mất ca đúng) | [BR-12] | ✅ `HR.UnitTests/SalaryInsights/SalaryInsightsCoverageTests.cs::Handle_KyNangJavaDungRieng_VanTinhVaoJava` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL, `backend/tests/HR.IntegrationTests/Common`), `ResetDatabaseAsync` mỗi lớp test; client đăng nhập qua `CreateClientForUserAsync(userId)` với quyền lấy từ DataSeeder; `CreateAnonymousClient()` cho ca chưa đăng nhập. Thư mục đề xuất: `HR.IntegrationTests/Reports/`.

### 4.1 `GET /api/v1/reports/employer/summary` — permission `report:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `RPT-IT-001` | Mặc định 30 ngày | NTD có tin; 1 lượt xem cách 5 ngày, 1 lượt xem cách 45 ngày; không truyền from/to | `200`, `data.totalViews = 1` | [BR-01] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerSummary_WithoutDateRange_ShouldReturnDefault30DaysData` |
| `RPT-IT-002` | Có khoảng ngày | `?from=2026-08-01&to=2026-08-31` | `200`, `success = true` | [BR-01] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerSummary_WhenSuccessful_ShouldReturn200OK` |
| `RPT-IT-003` | Ứng viên gọi | Client ứng viên (không có `report:view`) | `403` | [BR-02] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerSummary_WhenCandidate_ShouldReturn403Forbidden` |
| `RPT-IT-004` | Ma trận phân quyền | Ứng viên → 403; NTD → không 401/403/5xx | Như cột kỳ vọng | [BR-02] | ✅ `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` |
| `RPT-IT-005` | Cô lập dữ liệu công ty | NTD công ty A (chưa có tin), công ty B có tin PUBLISHED | `200`, `data.totalActiveJobs = 0` | [BR-02] | ✅ `HR.IntegrationTests/Authorization/TenantIsolationIntegrationTests.cs::GetEmployerSummary_ChiTinhDuLieuCongTyMinh` |
| `RPT-IT-006` | Chưa đăng nhập | Client ẩn danh | `401` | — | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerSummary_ChuaDangNhap_TraVe401` |
| `RPT-IT-007` | Ngày sai định dạng | `?from=2026-13-45` | `400`, `error.code = VALIDATION_FAILED`, `details[].field = From` | [BR-05] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerSummary_NgaySaiDinhDang_TraVe400` |
| `RPT-IT-008` | Có quyền nhưng không phải NTD | Admin (có `report:view`) không có bản ghi Employer | `403`, `error.code = FORBIDDEN` | [BR-02] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerSummary_AdminKhongCoHoSoNhaTuyenDung_TraVe403` |

### 4.2 `GET /api/v1/reports/employer/funnel` — permission `report:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `RPT-IT-009` | Phễu có dữ liệu | NTD có tin, 3 đơn APPLIED/INTERVIEW/HIRED | `200`, `data.stages` đủ 7 giai đoạn theo thứ tự, APPLIED=3, INTERVIEW=2, HIRED=1 | [BR-08] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerFunnel_CoDuLieu_TraPheuLuyKe` |
| `RPT-IT-010` | Chưa đăng nhập | Client ẩn danh | `401` | — | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerFunnel_ChuaDangNhap_TraVe401` |
| `RPT-IT-011` | Ứng viên gọi | Client ứng viên | `403` | [BR-02] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerFunnel_UngVien_TraVe403` |
| `RPT-IT-012` | Ngày sai định dạng | `?from=abc` | `400`, `VALIDATION_FAILED` (hiện trả `500 SERVER_ERROR`) | [BR-05] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerFunnel_NgaySaiDinhDang_TraVe400` |
| `RPT-IT-013` | Cô lập dữ liệu | NTD A gọi khi chỉ NTD B có đơn | `200`, mọi giai đoạn = 0 | [BR-02] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetEmployerFunnel_ChiTinhDonCuaMinh` |

### 4.3 `GET /api/v1/reports/admin/summary` — permission `report:view_all`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `RPT-IT-014` | Ma trận phân quyền | NTD → 403; Super Admin → không 401/403/5xx | Như cột kỳ vọng | [BR-02] | ✅ `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` |
| `RPT-IT-015` | Ứng viên mới đăng ký không có quyền quản trị | Đăng ký ứng viên, dùng token thật gọi endpoint | `403` | [BR-02] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::RegisteredCandidate_ShouldNotBeGrantedAdminRights` |
| `RPT-IT-016` | Số liệu theo `range` | Admin; seed 2 công ty tạo trong 7 ngày, 1 công ty cách 10 ngày; `?range=7` | `200`, `totalCompanies = 2`, `companiesTrendPercentage` tính theo 7 ngày trước | [BR-06] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetAdminSummary_Range7_TraSoLieu7Ngay` |
| `RPT-IT-017` | Chưa đăng nhập | Client ẩn danh | `401` | — | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetAdminSummary_ChuaDangNhap_TraVe401` |
| `RPT-IT-018` | Ngày sai định dạng | `?from=abc` | `200`, xử lý như mặc định 30 ngày (không 500) | [BR-01] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetAdminSummary_NgaySai_DungMacDinh30Ngay` |

### 4.4 `GET /api/v1/dashboard/stats` — `[Authorize]` (không yêu cầu permission cụ thể)

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `RPT-IT-019` | Ứng viên | Ứng viên có 2 đơn, 1 tin đã lưu | `200`, `data.userRole = CANDIDATE`, `appliedJobsCount = 2`, `savedJobsCount = 1`, số liệu NTD/Admin = 0 | [BR-10] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetDashboardStats_UngVien_TraSoLieuCuaMinh` |
| `RPT-IT-020` | Nhà tuyển dụng | NTD công ty mặc định có 1 tin PUBLISHED, 1 đơn | `200`, `userRole = EMPLOYER`, `activeJobsCount = 1`, `totalApplicantsCount = 1` | [BR-02] [BR-10] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetDashboardStats_NhaTuyenDung_TraSoLieuCongTyMinh` |
| `RPT-IT-021` | Super Admin không có hồ sơ NTD | Admin; công ty #1 có tin | `200`, `userRole = ADMIN`, có số liệu toàn hệ thống, `activeJobsCount = 0` | [BR-10] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetDashboardStats_Admin_KhongLaySoLieuCongTySo1` |
| `RPT-IT-022` | Chưa đăng nhập | Client ẩn danh | `401` | — | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetDashboardStats_ChuaDangNhap_TraVe401` |

### 4.5 `GET /api/v1/salary-insights` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `RPT-IT-023` | Khách vãng lai xem báo cáo | 3 tin PUBLISHED có lương, client ẩn danh, không tham số | `200`, `data.totalJobsAnalyzed = 3`, `queryCategory = "Tất cả ngành nghề"`, `queryLocation = "Toàn quốc"` | [BR-11] [BR-13] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetSalaryInsights_KhachVangLai_TraVe200` |
| `RPT-IT-024` | Lọc theo ngành + tỉnh | `?category=<slug ngành>&location=<slug tỉnh>` | `200`, chỉ đếm tin khớp | [BR-13] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetSalaryInsights_LocNganhVaTinh_ChiDemTinKhop` |
| `RPT-IT-025` | Bộ lọc không khớp tin nào | `?category=khong-ton-tai` | `200`, `totalJobsAnalyzed = 0`, danh sách rỗng (không 404/500) | [BR-11] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetSalaryInsights_KhongCoTinKhop_TraSo0` |
| `RPT-IT-026` | Tin nháp/đã xoá không lộ ra | Seed tin DRAFT có lương và tin PUBLISHED xoá mềm | `200`, `totalJobsAnalyzed` không tính 2 tin này | [BR-04] [BR-11] | ✅ `HR.IntegrationTests/Reports/ReportsControllerIntegrationTests.cs::GetSalaryInsights_TinNhapVaDaXoa_KhongDuocTinh` |

---

## 5. Frontend Tests

### 5.1 `report.service.ts`

**File**: `frontend/src/app/core/services/report.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `RPT-FE-001` | `getEmployerSummary(params)` | Gọi với `{ from, to }` | `api.get('/reports/employer/summary', { params })`, trả nguyên response | ✅ `app/core/services/report.service.spec.ts::getEmployerSummary_WhenCalled_ShouldCallApiGetWithParams` |
| `RPT-FE-002` | `getEmployerFunnel(params)` | Gọi với `{ from, to }` | `api.get('/reports/employer/funnel', { params })` | ✅ `app/core/services/report.service.spec.ts::getEmployerFunnel_WhenCalled_ShouldCallApiGetWithParams` |
| `RPT-FE-003` | `getAdminSummary()` | Không tham số | `api.get('/reports/admin/summary', { params: undefined })` | ✅ `app/core/services/report.service.spec.ts::getAdminSummary_WhenCalled_ShouldCallApiGet` |
| `RPT-FE-004` | `getAdminSummary(params)` | `{ from, to }` | Truyền đúng query params | ✅ `app/core/services/report.service.spec.ts::getAdminSummary_WhenDateRangeGiven_ShouldPassQueryParams` |
| `RPT-FE-005` | `getAdminSummary(params)` | `{ range: '7' }` | Truyền `range` trong params | ✅ `frontend/src/app/core/services/report.service.spec.ts::getAdminSummary_WhenRangeGiven_ShouldPassRange` |
| `RPT-FE-006` | `getEmployerSummary()` | API reject 403 | Promise reject, lỗi được đẩy lên trang gọi | ✅ `frontend/src/app/core/services/report.service.spec.ts::getEmployerSummary_WhenApiFails_ShouldReject` |

### 5.2 `salary-insights.service.ts`

**File**: đề xuất `frontend/src/app/core/services/salary-insights.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `RPT-FE-007` | `getSalaryInsights(category, location)` | Gọi với ngành + tỉnh | `api.get('/salary-insights', { params: { category, location } })`, trả `res.data.data` | ✅ `frontend/src/app/core/services/salary-insights.service.spec.ts::getSalaryInsights_WhenCalled_ShouldReturnData` |
| `RPT-FE-008` | `getSalaryInsights()` | Response không có `data` | Trả `undefined`, không ném lỗi | ✅ `frontend/src/app/core/services/salary-insights.service.spec.ts::getSalaryInsights_WhenNoData_ShouldReturnUndefined` |

### 5.3 Component

| ID | Thành phần | Test case | Kỳ vọng | TT |
|----|------------|-----------|---------|----|
| `RPT-FE-009` | `EmployerDashboardPage.tsx` | Đổi khoảng ngày | Gọi đồng thời `getEmployerSummary` và `getEmployerFunnel` với cùng `from`/`to` | ✅ `frontend/src/app/features/reports/pages/EmployerDashboardPage.spec.tsx::EmployerDashboardPage_WhenDateRangeChanges_ShouldFetchSummaryAndFunnelWithSameRange` |
| `RPT-FE-010` | `AdminDashboardPage.tsx` | Chọn "7 ngày" | Gọi `getAdminSummary` với `range = '7'`; hiển thị nhãn xu hướng | ✅ `frontend/src/app/features/reports/pages/AdminDashboardPage.spec.tsx::AdminDashboardPage_WhenSelecting7Days_ShouldRequestRange7AndShowTrendLabel` |
| `RPT-FE-011` | `SalaryInsightsPage.tsx` | `totalJobsAnalyzed = 0` | Hiển thị trạng thái "chưa đủ dữ liệu", không vẽ biểu đồ trống | ✅ `frontend/src/app/features/salary/pages/SalaryInsightsPage.spec.tsx::SalaryInsightsPage_WhenNoJobsAnalyzed_ShouldShowNotEnoughData` |

---

## 6. End-to-End (Manual) Test Checklist

### RPT-E2E-01 Dashboard NTD hiển thị đúng số liệu 30 ngày [US-01, BR-01, BR-02]
- [ ] Đăng nhập `employer@hr.local` (NTD công ty A, có 2 tin PUBLISHED, 15 đơn trong 30 ngày)
- [ ] Vào `/employer/dashboard`, không chọn khoảng ngày
- [ ] Đối chiếu thẻ "Tổng hồ sơ" với số đơn trong `/employer/applications` lọc 30 ngày
- [ ] Từ tài khoản ứng viên `candidate@hr.local` nộp thêm 1 đơn vào tin của công ty A → quay lại dashboard, F5
- **Kỳ vọng**: Thẻ "Tổng hồ sơ" = 15 rồi tăng lên 16; biểu đồ phễu APPLIED tăng 1; Top tin hiển thị tối đa 5 tin, cùng kỳ với các thẻ.

### RPT-E2E-02 Lọc khoảng ngày và ngày sai [BR-01, BR-05]
- [ ] Chọn khoảng ngày không có đơn nào
- [ ] Chọn "đến ngày" = hôm nay, có đơn nộp lúc 23:00 hôm nay
- [ ] Gọi trực tiếp `GET /api/v1/reports/employer/funnel?from=abc` bằng token NTD
- **Kỳ vọng**: Khoảng trống → các KPI = 0, phễu 7 giai đoạn = 0 (trạng thái trống); đơn 23:00 được tính; ngày sai → `400 VALIDATION_FAILED` (kiểm thử lại BUG-RPT-04).

### RPT-E2E-03 Cô lập dữ liệu giữa NTD [BR-02]
- [ ] Đăng nhập NTD công ty B → dashboard
- **Kỳ vọng**: Không thấy tin/đơn của công ty A; số liệu Dashboard `/dashboard/stats` chỉ theo công ty B.

### RPT-E2E-04 Báo cáo hệ thống cho Admin [BR-06, BR-07]
- [ ] Đăng nhập `admin@hr.local` → `/admin/dashboard`
- [ ] Lần lượt chọn 7 ngày / 30 ngày / Tháng này / khoảng tuỳ chọn có "đến" < "từ"
- **Kỳ vọng**: Số liệu thay đổi theo kỳ; % và nhãn xu hướng đúng quy tắc BR-06; "Tin đang hoạt động" không đổi khi đổi kỳ (ảnh chụp hiện tại); khoảng đảo ngược vẫn hiển thị đúng.

### RPT-E2E-05 Phân quyền báo cáo [BR-02]
- [ ] Đăng nhập ứng viên, truy cập `/employer/dashboard` và gọi `GET /api/v1/reports/employer/summary`
- [ ] Đăng nhập NTD, gọi `GET /api/v1/reports/admin/summary`
- **Kỳ vọng**: Ứng viên bị chặn (UI chuyển trang/ẩn menu, API 403); NTD gọi API Admin → 403.

### RPT-E2E-06 Dashboard theo vai trò và kiểm thử lại BUG-RPT-01/02 [BR-10]
- [ ] Đăng nhập Super Admin không có hồ sơ NTD → trang chủ dashboard
- [ ] Đăng nhập tài khoản role "Admin" (không phải "Super Admin")
- **Kỳ vọng**: Super Admin thấy thẻ toàn hệ thống; thẻ tuyển dụng KHÔNG hiển thị số của công ty #1 (= 0 hoặc ẩn); tài khoản role Admin cũng được nhận là ADMIN.

### RPT-E2E-07 Báo cáo mức lương công khai [BR-11, BR-12, BR-13]
- [ ] Mở `/salary-insights` khi chưa đăng nhập
- [ ] Chọn ngành "Công nghệ thông tin", tỉnh "Hà Nội"; rồi chọn "Tất cả"
- [ ] Tạo tin "Senior ReactJS / JavaScript Developer" lương 40–50 triệu (đã duyệt)
- **Kỳ vọng**: Trang hiển thị không cần đăng nhập; lọc thay đổi số mẫu; "Tất cả" bỏ lọc; tin JavaScript chỉ được tính vào "React / Frontend", không vào "Java / Spring" (kiểm thử lại BUG-RPT-03); không có dữ liệu → thông báo "chưa đủ dữ liệu".

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `roles` | 1 Super Admin, 1 Admin (role "Admin"), 2 NTD (công ty A, B), 2 ứng viên; quyền từ DataSeeder (`report:view` cho NTD/Admin, `report:view_all` cho Admin) |
| `companies` | Công ty #1 (mặc định, có dữ liệu — để phát hiện BUG-RPT-01), công ty A, công ty B (1 chưa xác minh) |
| `employers` | NTD A (công ty A), NTD B (công ty B) |
| `jobs` | Mỗi công ty: 1 PUBLISHED còn hạn, 1 PUBLISHED hết hạn, 1 CLOSED, 1 DRAFT, 1 xoá mềm; có lương; ngành/tỉnh khác nhau; 1 tin > 12 tháng |
| `applications` | Đủ 8 trạng thái, AppliedAt rải trong 0–100 ngày, 1 đơn xoá mềm, 1 đơn lúc 23:00 hôm nay |
| `interviews` / `job_offers` | PV SCHEDULED/COMPLETED/đã xoá; offer PENDING/ACCEPTED (có RespondedAt, chỉ có SignedAt) |
| `job_view_logs` | Lượt xem trong và ngoài 30 ngày |
| `saved_jobs` | 1–2 tin đã lưu cho mỗi ứng viên |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ unit test mục 3 pass; Handler + Validator 100% line, ≥ 90% branch
- [ ] Toàn bộ integration test mục 4 pass; mỗi endpoint ≥ 1 happy + 2 error path
- [ ] FE spec mục 5.1–5.2 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] BUG-RPT-01..04 đã sửa, test 🐞 chuyển ✅
- [ ] Không có số liệu "ảo" (giá trị tối thiểu ép, số liệu mẫu chèn thêm)
- [ ] Không có `console.error` trên FE khi thao tác happy path
- [ ] Code được ít nhất 1 dev khác review

---

## 9. Open Questions

- [ ] **Phạm vi báo cáo NTD**: `/reports/employer/*` tính theo tin của chính Employer (`Job.EmployerId`), còn `/dashboard/stats` tính theo cả công ty (`Job.CompanyId`); `01-feature-spec` BR-02 ghi "của công ty mình". Recruiter cùng công ty có được xem số liệu toàn công ty ở trang báo cáo không? Hiện test viết theo code (theo Employer).
- [ ] **BR-04 công ty bị khoá (Suspend)**: spec yêu cầu loại dữ liệu công ty bị khoá khỏi báo cáo, code chưa lọc theo trạng thái công ty. Cần chốt có triển khai không, khi đó bổ sung test.
- [ ] **BUG-RPT-01 – hành vi đúng cho Admin**: thẻ tuyển dụng của Admin không có hồ sơ NTD nên = 0 (đề xuất trong test) hay hiển thị tổng toàn hệ thống?
- [ ] `GetAdminSummary` ngày sai định dạng âm thầm dùng mặc định 30 ngày, còn báo cáo NTD trả 400 — có thống nhất trả 400 không?
- [ ] `01-feature-spec` của reports chứa US-02/US-03 (báo cáo vi phạm) và US-04/BR-03 (gói dịch vụ): đã chuyển sang test plan `violation_reports` và `subscriptions`, không test ở đây.
- [ ] Các handler dùng `DateTime.Now`/`DateTime.Today` thay vì `IDateTimeProvider` → test phụ thuộc giờ máy (nợ kỹ thuật chung, xem test plan integrations).

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của 3 controller có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong phạm vi có unit test
- [ ] Mọi BR trong mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi lỗi ở Phụ lục A có test 🐞 tương ứng
- [ ] Manual E2E checklist cover hết luồng chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản | Hành vi đúng / Cách sửa | Test case liên quan | Trạng thái |
|----|--------|--------------------|----------|--------------------------|---------------------|-----------|
| `BUG-RPT-01` | Trung bình | `backend/src/HR.Application/Dashboard/QueryHandlers.cs:61` | Admin không có hồ sơ NTD mở dashboard → `employer?.CompanyId ?? 1` khiến thẻ tuyển dụng hiển thị số liệu công ty #1 (lộ dữ liệu công ty khác, số liệu sai) | Chỉ tính số liệu tuyển dụng khi có Employer; Admin không có Employer → 0 (bỏ `?? 1`) | `RPT-UT-043`, `RPT-IT-021`, `RPT-E2E-06` | Đã sửa |
| `BUG-RPT-02` | Trung bình | `backend/src/HR.Application/Dashboard/QueryHandlers.cs:24` | Nhận diện Admin bằng role tên "Super Admin" hoặc `Username == "admin"`: role "Admin" không được nhận; người dùng tự đặt username "admin" (nếu cho phép) được coi là Admin | Dùng `ICurrentUserService.IsAdmin` | `RPT-UT-044`, `RPT-UT-045`, `RPT-E2E-06` | Đã sửa |
| `BUG-RPT-03` | Thấp | `backend/src/HR.Application/SalaryInsights/Queries/GetSalaryInsightsQuery.cs:45` | Từ khoá "java" khớp chuỗi con "javascript" → tin JavaScript bị tính vào "Java / Spring" | Khớp theo ranh giới từ (regex `\bjava\b` hoặc tách token), giống cách xử lý " ai " | `RPT-UT-063`, `RPT-UT-064`, `RPT-E2E-07` | Đã sửa |
| `BUG-RPT-04` | Thấp | `backend/src/HR.Application/Reports/Queries/GetRecruitmentFunnel/GetRecruitmentFunnelQueryHandler.cs:58-64` | `GET /reports/employer/funnel?from=abc` → `DateTime.Parse` ném `FormatException` → `500 SERVER_ERROR`. (Phát hiện khi viết test plan, chưa có trong danh sách G2.) | Thêm `GetRecruitmentFunnelQueryValidator` giống `GetEmployerSummaryQueryValidator` → `400 VALIDATION_FAILED` | `RPT-UT-021`, `RPT-IT-012`, `RPT-E2E-02` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `RPT-UT-005`, `RPT-UT-009`, `RPT-UT-014`, `RPT-UT-027`, `RPT-UT-028` | `RPT-IT-001`, `RPT-IT-002`, `RPT-IT-018` | `RPT-E2E-01`, `RPT-E2E-02` |
| [BR-02] | `RPT-UT-001`, `RPT-UT-002`, `RPT-UT-003`, `RPT-UT-007`, `RPT-UT-008`, `RPT-UT-016`, `RPT-UT-019`, `RPT-UT-022`, `RPT-UT-036`, `RPT-UT-043` | `RPT-IT-003`, `RPT-IT-004`, `RPT-IT-005`, `RPT-IT-008`, `RPT-IT-011`, `RPT-IT-013`, `RPT-IT-014`, `RPT-IT-015`, `RPT-IT-020` | `RPT-E2E-03`, `RPT-E2E-05` |
| [BR-04] | `RPT-UT-003`, `RPT-UT-010`, `RPT-UT-019`, `RPT-UT-023`, `RPT-UT-042`, `RPT-UT-046`, `RPT-UT-050` | `RPT-IT-026` | — |
| [BR-05] | `RPT-UT-009`, `RPT-UT-012`, `RPT-UT-013`, `RPT-UT-015`, `RPT-UT-020`, `RPT-UT-021`, `RPT-UT-026` | `RPT-IT-007`, `RPT-IT-012` | `RPT-E2E-02` |
| [BR-06] | `RPT-UT-023`, `RPT-UT-024`, `RPT-UT-025`, `RPT-UT-028`, `RPT-UT-029`, `RPT-UT-030` | `RPT-IT-016` | `RPT-E2E-04` |
| [BR-07] | `RPT-UT-031`, `RPT-UT-032` | — | `RPT-E2E-04` |
| [BR-08] | `RPT-UT-017`, `RPT-UT-018`, `RPT-UT-019` | `RPT-IT-009` | `RPT-E2E-01` |
| [BR-09] | `RPT-UT-003`, `RPT-UT-004`, `RPT-UT-006`, `RPT-UT-011` | — | `RPT-E2E-01` |
| [BR-10] | `RPT-UT-033` … `RPT-UT-045` | `RPT-IT-019`, `RPT-IT-020`, `RPT-IT-021` | `RPT-E2E-06` |
| [BR-11] | `RPT-UT-047` … `RPT-UT-052`, `RPT-UT-055` | `RPT-IT-023`, `RPT-IT-025`, `RPT-IT-026` | `RPT-E2E-07` |
| [BR-12] | `RPT-UT-053`, `RPT-UT-054`, `RPT-UT-056` … `RPT-UT-060`, `RPT-UT-063`, `RPT-UT-064` | — | `RPT-E2E-07` |
| [BR-13] | `RPT-UT-061`, `RPT-UT-062` | `RPT-IT-023`, `RPT-IT-024` | `RPT-E2E-07` |
