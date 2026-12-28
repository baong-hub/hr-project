# 05 — Test Plan: Job Applications (Ứng tuyển & Duyệt hồ sơ)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Ứng tuyển: nộp đơn, rút đơn, NTD đổi trạng thái theo pipeline ATS, AI đánh giá hồ sơ, danh sách/chi tiết đơn, điểm phù hợp (match score), timeline. Dev viết test/sửa code theo file này; khi xong chỉ đổi ký hiệu cột TT.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `02-data-model.md`, `03-api-contract.md`, `04-ui-spec.md` (bản 2026-08-19). Lưu ý: 03 dùng bộ trạng thái cũ (SUBMITTED/REVIEWING/ACCEPTED) và thiếu các endpoint `withdraw`, `evaluate-ai` — test plan này theo trạng thái THẬT của code và là nguồn đặc tả hành vi cho các endpoint còn thiếu (xem mục 9).
> **Phạm vi code**:
> - `backend/src/HR.Application/Applications/**` — `Commands/SubmitApplication/*` (Command, Handler, Validator), `Commands/ChangeApplicationStatus/*` (Command, Handler, Validator), `Commands/WithdrawApplication/WithdrawApplicationCommand.cs` (Command, Validator, Handler), `Commands/EvaluateApplicationAi/EvaluateApplicationAiCommand.cs`, `Queries.cs`, `QueryHandlers.cs` (`GetApplicationsQueryHandler` + `CalculateMatchScore` + `BuildTimeline`, `GetApplicationByIdQueryHandler`), `Dtos.cs`
> - Quy tắc chuyển trạng thái: `backend/src/HR.Domain/Rules/ApplicationStatusRules.cs`
> - Helper dùng chung: `Common/Helpers/RecruitmentAccessHelper.cs` (`CanAccessCandidateRecordAsync`, `IsCompanyRecruiterAsync`), `Common/Helpers/SubscriptionLimitHelper.cs` (`EnsureAiScreeningAsync`)
> - `backend/src/HR.API/Controllers/ApplicationsController.cs`
> - FE: `frontend/src/app/core/services/applications.service.ts`; trang `features/applications/pages/ApplicationsPage.tsx`, `CandidateAppHistoryPage.tsx`, `EmployerAppManagePage.tsx`
>
> Trạng thái đơn THẬT (`HR.Domain.Enums.ApplicationStatus`): `APPLIED`, `SCREENING`, `SHORTLISTED`, `INTERVIEW`, `OFFER`, `HIRED`, `REJECTED`, `WITHDRAWN`. Trạng thái cuối: `HIRED`, `REJECTED`, `WITHDRAWN`.
> Phụ thuộc thật trong unit test: `IApplicationDbContext` (EF Core InMemory), `ICurrentUserService`, `INotificationSender`, `IEmailService`, `IMediator`, `IAiService` (NSubstitute). KHÔNG có `IApplicationRepository`/`IJobRepository`/`IMailService`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được
> Với ca ✅: `File::Method` = file ở dòng **File** của mục (ký hiệu (A), (B)… ghi trong cột TT; đường dẫn tương đối từ `backend/tests/` hoặc `frontend/src/`) + tên ở cột *Test method*. Đã kiểm chứng bằng grep ngày 2026-12-17.

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `APP` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 4 Command Handler (Submit, ChangeStatus, Withdraw, EvaluateAi), 2 Query Handler, 3 Validator, helper `CalculateMatchScore`/`BuildTimeline`, domain `ApplicationStatusRules` | xUnit + FluentAssertions + NSubstitute + EF Core InMemory | ✅ |
| Integration (BE) | 6 route của `ApplicationsController`: HTTP → MediatR → MySQL | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `applications.service.ts` | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `CandidateAppHistoryPage`, `EmployerAppManagePage` | Vitest + React Testing Library | 🟡 (khuyến khích) |
| E2E | Luồng ứng viên ↔ NTD xuyên trang | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch**. Nhánh không thể xảy ra qua API: `ChangeApplicationStatusHandler` nhánh `Enum.TryParse` thất bại (`ChangeApplicationStatusHandler.cs:166-169`) — đã bị validator chặn, vẫn giữ 1 ca unit phòng thủ (`APP-UT-034`).
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400/409 tuỳ endpoint).
- FE: mỗi method public của service ≥ 1 ca.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Mỗi ứng viên chỉ nộp 1 đơn cho 1 tin (kể cả đơn đã rút) → `409 APPLICATION_ALREADY_SUBMITTED`; được bảo đảm cả ở DB bằng unique index `uq_applications_candidate_job` (nộp đồng thời cũng phải trả 409, không 500) | 01-spec BR-01; `SubmitApplicationHandler.cs:67-72`; `ApplicationConfiguration.cs:93-95` |
| [BR-02] | Chỉ nộp vào tin `PUBLISHED` và `ExpiredAt >= hôm nay` (hết hạn đúng hôm nay vẫn nộp được) → ngược lại `400 JOB_NOT_ACTIVE`; tin không tồn tại → `404 JOB_NOT_FOUND` | 01-spec BR-02; `SubmitApplicationHandler.cs:45-56` |
| [BR-03] | Phải đính kèm CV thuộc chính ứng viên → ngược lại `404 CV_NOT_FOUND`; chưa có hồ sơ Candidate thì tự tạo (PUBLIC) | 01-spec BR-03; `SubmitApplicationHandler.cs:29-42, 59-64` |
| [BR-04] | Chỉ NTD thuộc công ty sở hữu tin (hoặc Admin `IsAdmin`) được đổi trạng thái / chạy AI đánh giá; xem chi tiết đơn: Admin, chính ứng viên, NTD cùng công ty — người khác nhận 404 (chống IDOR) | 01-spec BR-04; `ChangeApplicationStatusHandler.cs:44-53`; `EvaluateApplicationAiCommand.cs:33-36`; `QueryHandlers.cs:245-247` |
| [BR-05] | Mỗi lần đổi trạng thái lưu `UpdatedAt`, `UpdatedBy` = người thực hiện | 01-spec BR-05 (xem mục 9); `ChangeApplicationStatusHandler.cs:63-65` |
| [BR-06] | Ứng viên chỉ rút được đơn chưa ở trạng thái cuối (`HIRED`/`REJECTED`/`WITHDRAWN`) → ngược lại `400 APPLICATION_STATUS_FINAL`; chỉ rút đơn của chính mình (đơn người khác → 404) | 01-spec BR-06; `WithdrawApplicationCommand.cs:30-39` |
| [BR-07] | Pipeline chỉ đi tiến `APPLIED → SCREENING → SHORTLISTED → INTERVIEW → OFFER → HIRED`; `REJECTED`/`WITHDRAWN` từ mọi trạng thái chưa cuối; `HIRED` chỉ từ `INTERVIEW`/`OFFER`; cùng trạng thái = cho phép; vi phạm → `400 APPLICATION_INVALID_STATUS_TRANSITION`; đơn `HIRED`/`REJECTED` → `400 APPLICATION_STATUS_FINAL` | 01-spec US-02/03; `ApplicationStatusRules.cs:22-37`; `ChangeApplicationStatusHandler.cs:38-42, 55-61` |
| [BR-08] | Đổi trạng thái → notification `APPLICATION_STATUS` (link `/candidate/applications`) cho ứng viên + email theo loại: `SHORTLISTED` → email shortlist, `OFFER` → email thư mời, còn lại → email trạng thái chung; không có email thì chỉ gửi notification; email chạy nền (`CancellationToken.None`) | 01-spec US-03; `ChangeApplicationStatusHandler.cs:69-144` |
| [BR-09] | Rút đơn → huỷ lịch phỏng vấn `INTERVIEW_INVITATION`/`INTERVIEW_SCHEDULED` (ghi chú "[Ứng viên đã rút hồ sơ]"), offer `PENDING`/`NEGOTIATING` → `DECLINED` (kèm lý do), báo NTD đăng tin | `WithdrawApplicationCommand.cs:41-86` |
| [BR-10] | Bài test tự động: nộp đơn khi tin có đề `IsActive && AutoInviteOnApply` → gửi `InviteCandidateTestCommand`; chuyển `SCREENING` khi đề `IsActive && AutoInviteOnScreening` và chưa có bài PENDING/IN_PROGRESS → mời; lỗi khi mời KHÔNG làm hỏng thao tác chính | `SubmitApplicationHandler.cs:89-99`; `ChangeApplicationStatusHandler.cs:146-164` |
| [BR-11] | AI đánh giá hồ sơ: cần gói có `AiScreening` (Admin bỏ qua) → ngược lại `403 PLAN_AI_NOT_INCLUDED`; lưu `MatchScore`, `AiSummary`, `AiStrengthsJson`, `AiGapsJson` (null → `[]`), `AiEvaluatedAt` | `EvaluateApplicationAiCommand.cs:38-52`; `SubscriptionLimitHelper.cs:46-54` |
| [BR-12] | Phạm vi danh sách: ứng viên chỉ thấy đơn của mình; NTD chỉ thấy đơn công ty mình; Super Admin thấy tất cả; người khác danh sách rỗng; lọc `JobId` (>0), `Status` (không phân biệt hoa thường, giá trị sai bị bỏ qua), `Keyword` (mã `#APP-n`/`app-n`, tiêu đề tin, tên, email, tiêu đề CV); mới nộp trước | `QueryHandlers.cs:18-93` |
| [BR-13] | Match score: dùng `MatchScore` đã lưu nếu có; nếu không tính theo từ khoá (khớp > 0 → +45, trần 96; không khớp → theo kỹ năng IT phổ biến 55 + 8×n; trần chung 98; tin không có từ khoá → 100; ứng viên chưa có kỹ năng → 45–64) | `QueryHandlers.cs:129-170` (xem mục 9 — khác 01-spec US-05) |
| [BR-14] | Timeline 6 bước pipeline; bước hiện tại `IsCurrent`, các bước trước `IsCompleted`; `APPLIED` có thời điểm `AppliedAt`, `SCREENING` có `ViewedAt` nếu đã xem; `REJECTED`/`WITHDRAWN` thêm bước cuối | `QueryHandlers.cs:172-229` |

### 2.2 Độ phủ hiện tại (unit + integration, report 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `SubmitApplicationHandler`, `SubmitApplicationValidator` | 100% | Validator chỉ được phủ gián tiếp qua integration, chưa có test riêng từng rule |
| `ChangeApplicationStatusHandler`, `ChangeApplicationStatusValidator` | 100% | Validator chưa có test riêng |
| `WithdrawApplicationCommandHandler`, `WithdrawApplicationValidator` | 100% | Handler chỉ có 3 ca (nằm trong `Subscriptions/PlanLimitsAndWithdrawTests.cs`) |
| `EvaluateApplicationAiCommandHandler` | 100% | |
| `GetApplicationsQueryHandler`, `GetApplicationByIdQueryHandler` | 100% | |
| `RecruitmentAccessHelper` | 100% | Dùng chung nhiều module |
| `ApplicationStatusRules` (Domain) | 100% | Chỉ phủ gián tiếp; chưa có bảng chuyển trạng thái riêng |
| `ApplicationsController` | **32.1%** | Chỉ có POST (2 ca) và PATCH status (3 ca); GET list/detail, withdraw, evaluate-ai chưa có integration test |

Khoảng trống: tầng HTTP của 4/6 endpoint; nộp đơn đồng thời (BUG-APP-01); bảng chuyển trạng thái domain; validator từng rule; các nhánh biên của rút đơn (lý do, trạng thái cuối khác HIRED, NTD không tồn tại); FE service còn 4/8 method chưa có spec.

---

## 3. Unit Tests (Backend)

### 3.1 `SubmitApplicationHandler`

**File**: (A) `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs`; (B) `HR.UnitTests/Applications/Commands/SubmitApplication/SubmitApplicationHandlerTests.cs`; ca ⏳ viết vào (A)
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`, `IMediator`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `APP-UT-001` | `SubmitApplication_ChuaDangNhap_NemUnauthorizedAccess` | `UserId = 0` | Ném `UnauthorizedAccessException`; không tạo Candidate/Application | — | ✅ (A) |
| `APP-UT-002` | `SubmitApplication_TinKhongTonTai_NemNotFound` | JobId không tồn tại | `NotFoundException` code `JOB_NOT_FOUND`; 0 Application | [BR-02] | ✅ (A) |
| `APP-UT-003` | `Handle_WhenJobClosedOrExpired_ShouldThrowBadRequestException` | Tin `PUBLISHED`, `ExpiredAt` = hôm qua | `BadRequestException` code `JOB_NOT_ACTIVE` | [BR-02] | ✅ (B) |
| `APP-UT-004` | `Submit_TinKhongPhaiPublished_NemBadRequestJobNotActive` | [Theory] tin `DRAFT` / `PENDING_REVIEW` / `PAUSED` / `REJECTED` / `EXPIRED` / `CLOSED`, `ExpiredAt` còn hạn | `BadRequestException` `JOB_NOT_ACTIVE`; 0 Application | [BR-02] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::Submit_TinKhongPhaiPublished_NemBadRequestJobNotActive` |
| `APP-UT-005` | `Submit_TinHetHanDungHomNay_VanNopDuoc` | Tin `PUBLISHED`, `ExpiredAt = DateTime.Today` (biên) | Thành công, đơn `APPLIED` | [BR-02] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::Submit_TinHetHanDungHomNay_VanNopDuoc` |
| `APP-UT-006` | `SubmitApplication_CvCuaNguoiKhac_NemNotFoundVaKhongTaoDon` | CandidateCvId thuộc ứng viên khác / không tồn tại | `NotFoundException` `CV_NOT_FOUND`; 0 Application | [BR-03] | ✅ (A) |
| `APP-UT-007` | `Handle_WhenAlreadyApplied_ShouldThrowConflictException` | Đã có đơn `APPLIED` cùng JobId + CandidateId | `ConflictException` `APPLICATION_ALREADY_SUBMITTED` | [BR-01] | ✅ (B) |
| `APP-UT-008` | `Submit_DonCuDaRut_VanNemConflict` | Đơn cũ cùng tin đang `WITHDRAWN` | `ConflictException` `APPLICATION_ALREADY_SUBMITTED`; vẫn 1 bản ghi | [BR-01] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::Submit_DonCuDaRut_VanNemConflict` |
| `APP-UT-009` | `Submit_LuuBiTrungKhoaDuyNhat_NemConflictApplicationAlreadySubmitted` | Mô phỏng nộp đồng thời: kiểm tra trùng qua được nhưng `SaveChangesAsync` ném `DbUpdateException` (vi phạm `uq_applications_candidate_job`) | `ConflictException` `APPLICATION_ALREADY_SUBMITTED` (không để lọt `DbUpdateException` → 500) | [BR-01] | ✅ `HR.UnitTests/Applications/Commands/SubmitApplication/SubmitApplicationHandlerTests.cs::Submit_LuuBiTrungKhoaDuyNhat_NemConflictApplicationAlreadySubmitted` |
| `APP-UT-010` | `SubmitApplication_ChuaCoHoSoUngVien_TuTaoHoSoCongKhaiVaNopDon` | User chưa có Candidate | Tạo Candidate `Id = UserId`, `VisibilityStatus = PUBLIC`; đơn `APPLIED` đúng CV, CoverLetter | [BR-03] | ✅ (A) |
| `APP-UT-011` | `Handle_WhenValidInput_ShouldCreateApplication` | Dữ liệu hợp lệ | `Success = true`, DTO `Status = "APPLIED"`, `JobId` đúng; DB có đơn `APPLIED` | — | ✅ (B) |
| `APP-UT-012` | `SubmitApplication_HopLe_TraDtoDayDuTuQuanHe` | Hợp lệ, có Company/User/CV | DTO: JobTitle, CompanyName, CandidateName (tên tài khoản), CandidateEmail, CvTitle, CvFileUrl, CoverLetter, `MatchScore = 96`, `AiStrengths = null`, timeline bước đầu `IsCurrent`; `IMediator` không được gọi | [BR-13] [BR-14] | ✅ (A) |
| `APP-UT-013` | `SubmitApplication_ThieuQuanHeKhiTaiLai_DungGiaTriDuPhong` | Tin không có Company, Candidate không có User | CompanyName `"Hệ thống HR"`, tên ứng viên dự phòng, email rỗng | — | ✅ (A) |
| `APP-UT-014` | `SubmitApplication_TinCoDeThiTuMoiKhiNop_GuiLenhMoiLamBai` | Đề `IsActive`, `AutoInviteOnApply = true` | `IMediator.Send(InviteCandidateTestCommand(appId))` đúng 1 lần | [BR-10] | ✅ (A) |
| `APP-UT-015` | `SubmitApplication_MoiLamBaiBiLoi_VanNopDonThanhCong` | `IMediator.Send` ném exception | Vẫn trả thành công, đơn đã lưu | [BR-10] | ✅ (A) |
| `APP-UT-016` | `Submit_DeThiTatHoacKhongTuMoi_KhongGuiLenhMoi` | [Theory] đề `IsActive = false` / `AutoInviteOnApply = false` | `IMediator` không nhận lệnh nào; đơn vẫn tạo | [BR-10] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::Submit_DeThiTatHoacKhongTuMoi_KhongGuiLenhMoi` |
| `APP-UT-096` | `HR.UnitTests/Applications/SubmitApplicationNotificationTests.cs::Submit_HopLe_BaoNtdDangTinKemTenUngVienVaViTri` | Ứng viên "Lê Thị Cúc" nộp tin "Backend .NET" của NTD user 200 | `INotificationSender` gọi đúng 1 lần cho user 200: tiêu đề "Hồ sơ ứng tuyển mới", nội dung có tên ứng viên và vị trí, loại `APPLICATION_STATUS`, link `/employer/applications` | BUG-APP-03 | ✅ |
| `APP-UT-097` | `HR.UnitTests/Applications/SubmitApplicationNotificationTests.cs::Submit_HoSoUngVienChuaCoTen_DungTenTaiKhoan` | Hồ sơ ứng viên `FullName` rỗng | Nội dung thông báo bắt đầu bằng họ tên tài khoản | BUG-APP-03 | ✅ |
| `APP-UT-098` | `HR.UnitTests/Applications/SubmitApplicationNotificationTests.cs::Submit_TinKhongConNtd_VanNopDuocVaKhongGuiThongBao` | Tin trỏ tới employer không tồn tại | Nộp thành công, 1 đơn; không gửi thông báo | BUG-APP-03 | ✅ |
| `APP-UT-099` | `HR.UnitTests/Applications/SubmitApplicationNotificationTests.cs::Submit_GuiThongBaoLoi_VanTaoDonThanhCong` | `INotificationSender` ném lỗi | Vẫn trả thành công, đơn `APPLIED` đã lưu | BUG-APP-03 | ✅ |
| `APP-UT-100` | `HR.UnitTests/Applications/SubmitApplicationNotificationTests.cs::Submit_NopTrung_KhongGuiThongBaoLanHai` | Nộp 2 lần cùng tin | Lần 2 `ConflictException`; tổng cộng chỉ 1 thông báo | [BR-01], BUG-APP-03 | ✅ |

### 3.2 `SubmitApplicationValidator`

**File**: đề xuất `HR.UnitTests/Applications/ApplicationValidatorsTests.cs`

| ID | Test method | Kịch bản | Kỳ vọng | Ref | TT |
|----|-------------|----------|---------|-----|----|
| `APP-UT-017` | `SubmitValidator_JobIdKhongDuong_CoLoi` | [Theory] `JobId` = 0 / -1 | Lỗi trên `JobId` ("ID tin tuyển dụng không hợp lệ.") | — | ✅ `HR.UnitTests/Applications/ApplicationValidatorsTests.cs::SubmitValidator_JobIdKhongDuong_CoLoi` |
| `APP-UT-018` | `SubmitValidator_CandidateCvIdKhongDuong_CoLoi` | [Theory] `CandidateCvId` = 0 / -1 | Lỗi trên `CandidateCvId` | [BR-03] | ✅ `HR.UnitTests/Applications/ApplicationValidatorsTests.cs::SubmitValidator_CandidateCvIdKhongDuong_CoLoi` |
| `APP-UT-019` | `SubmitValidator_DoDaiThuXinViec_ToiDa3000` | [Theory] 3000 ký tự → hợp lệ; 3001 → lỗi trên `CoverLetter` | Như mô tả | — | ✅ `HR.UnitTests/Applications/ApplicationValidatorsTests.cs::SubmitValidator_DoDaiThuXinViec_ToiDa3000` |
| `APP-UT-020` | `SubmitValidator_HopLeThuXinViecNull_KhongLoi` | JobId 1, CvId 1, CoverLetter null | Không có lỗi | — | ✅ `HR.UnitTests/Applications/ApplicationValidatorsTests.cs::SubmitValidator_HopLeThuXinViecNull_KhongLoi` |

### 3.3 `ChangeApplicationStatusHandler`

**File**: (A) `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs`; (C) `HR.UnitTests/Applications/Commands/ChangeApplicationStatus/ChangeApplicationStatusHandlerTests.cs`; ca ⏳ viết vào (A)
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`, `INotificationSender`, `IEmailService`, `IMediator`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `APP-UT-021` | `ChangeApplicationStatus_DonKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` `APPLICATION_NOT_FOUND` | — | ✅ (A) |
| `APP-UT-022` | `ChangeApplicationStatus_DonDaBiTuChoi_NemBadRequestTrangThaiCuoi` | Đơn `REJECTED` | `BadRequestException` `APPLICATION_STATUS_FINAL`; không gửi thông báo | [BR-07] | ✅ (A) |
| `APP-UT-023` | `Handle_FromAcceptedToRejected_ShouldThrowBadRequestException` | Đơn `HIRED` (tên test cũ gọi là "Accepted") → `REJECTED` | `BadRequestException` `APPLICATION_STATUS_FINAL` | [BR-07] | ✅ (C) |
| `APP-UT-024` | `ChangeStatus_DonDaRut_NemBadRequestChuyenTrangThaiKhongHopLe` | Đơn `WITHDRAWN` → `SCREENING` | `BadRequestException` `APPLICATION_INVALID_STATUS_TRANSITION`; trạng thái giữ `WITHDRAWN`; không gửi notification/email | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::ChangeStatus_DonDaRut_NemBadRequestChuyenTrangThaiKhongHopLe` |
| `APP-UT-025` | `ChangeApplicationStatus_KhongPhaiNtdCongTyDangTin_NemForbiddenVaKhongDoiTrangThai` | [Theory] NTD công ty B / người ngoài (không phải NTD) / chính ứng viên | `ForbiddenException`; trạng thái không đổi | [BR-04] | ✅ (A) |
| `APP-UT-026` | `ChangeApplicationStatus_AdminKhongPhaiNtd_DuocPhepDoiTrangThai` | `IsAdmin = true`, không có bản ghi Employer | Thành công, trạng thái mới được lưu | [BR-04] | ✅ (A) |
| `APP-UT-027` | `ChangeApplicationStatus_ChuyenLui_NemBadRequestChuyenTrangThaiKhongHopLe` | Đơn ở bước sau chuyển về bước trước | `BadRequestException` `APPLICATION_INVALID_STATUS_TRANSITION` | [BR-07] | ✅ (A) |
| `APP-UT-028` | `ChangeStatus_LenHiredKhiChuaPhongVan_NemBadRequest` | [Theory] đơn `APPLIED` / `SCREENING` / `SHORTLISTED` → `HIRED` | `BadRequestException` `APPLICATION_INVALID_STATUS_TRANSITION` | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::ChangeStatus_LenHiredKhiChuaPhongVan_NemBadRequest` |
| `APP-UT-029` | `Handle_FromSubmittedToReviewing_ShouldSucceed` | Đơn `APPLIED` → `SCREENING`, NTD cùng công ty | `Success = true`, `Data = true`; DB `SCREENING` | [BR-07] | ✅ (C) |
| `APP-UT-030` | `ChangeApplicationStatus_HopLe_LuuTrangThaiGuiThongBaoVaEmailPhuHop` | [Theory] APPLIED→"shortlisted" (không phân biệt hoa thường); INTERVIEW→OFFER; OFFER→HIRED; APPLIED→REJECTED; SHORTLISTED→INTERVIEW; APPLIED→SCREENING | DB trạng thái mới, `UpdatedBy` = NTD; notification `APPLICATION_STATUS` đúng tiêu đề từng trạng thái, link `/candidate/applications`; email: Shortlist / OfferLetter / ApplicationStatus tương ứng, đúng tham số | [BR-05] [BR-08] | ✅ (A) |
| `APP-UT-031` | `ChangeApplicationStatus_UngVienKhongCoEmail_ChiGuiThongBaoKhongGuiEmail` | User ứng viên không có email | Notification 1 lần; `IEmailService` không được gọi | [BR-08] | ✅ (A) |
| `APP-UT-032` | `ChangeApplicationStatus_KhongTimThayHoSoUngVienVaCongTy_KhongGuiThongBaoVaDungTenMacDinh` | Không có Candidate/Company | Vẫn lưu trạng thái; không gửi notification | [BR-08] | ✅ (A) |
| `APP-UT-033` | `ChangeStatus_TuChoi_GuiEmailTrangThaiChungKhongGuiOffer` | Đơn `INTERVIEW` → `REJECTED` | `SendApplicationStatusEmailAsync(..., "REJECTED", ...)` 1 lần; `SendOfferLetterEmailAsync`/`SendShortlistNotificationAsync` không được gọi | [BR-08] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::ChangeStatus_TuChoi_GuiEmailTrangThaiChungKhongGuiOffer` |
| `APP-UT-034` | `ChangeApplicationStatus_TrangThaiKhongParseDuoc_KhongDoiGiVaKhongGuiThongBao` | Status "FOO" (lọt validator — nhánh phòng thủ) | Trả `true`; trạng thái không đổi; không gửi thông báo | — | ✅ (A) |
| `APP-UT-035` | `ChangeApplicationStatus_SangLocVaTinCoDeThiTuDongMoi_GuiLenhMoiLamBai` | → `SCREENING`, đề `IsActive`, `AutoInviteOnScreening` | `InviteCandidateTestCommand(appId)` 1 lần | [BR-10] | ✅ (A) |
| `APP-UT-036` | `ChangeApplicationStatus_SangLocNhungDeThiKhongTuDongMoi_KhongGuiLenhMoi` | [Theory] đề đã tắt / không bật tự mời khi sàng lọc | Không gửi lệnh mời | [BR-10] | ✅ (A) |
| `APP-UT-037` | `ChangeApplicationStatus_SangLocNhungDaCoBaiTestDangMo_KhongMoiLan2` | [Theory] đã có bài `PENDING` / `IN_PROGRESS` | Không gửi lệnh mời | [BR-10] | ✅ (A) |
| `APP-UT-038` | `ChangeApplicationStatus_MoiLamBaiBiLoi_VanTraVeThanhCong` | `IMediator.Send` ném exception | Trả `true`; trạng thái `SCREENING` đã lưu | [BR-10] | ✅ (A) |

### 3.4 `ChangeApplicationStatusValidator`

**File**: đề xuất `HR.UnitTests/Applications/ApplicationValidatorsTests.cs`

| ID | Test method | Kịch bản | Kỳ vọng | Ref | TT |
|----|-------------|----------|---------|-----|----|
| `APP-UT-039` | `ChangeStatusValidator_IdKhongDuong_CoLoi` | [Theory] Id = 0 / -5 | Lỗi trên `Id` | — | ✅ `HR.UnitTests/Applications/ApplicationValidatorsTests.cs::ChangeStatusValidator_IdKhongDuong_CoLoi` |
| `APP-UT-040` | `ChangeStatusValidator_TrangThaiRongHoacKhongHopLe_CoLoi` | [Theory] `""` / null / `"FOO"` / `"99"` (số ngoài enum) / `"SUBMITTED"` (trạng thái cũ của 03) | Lỗi trên `Status` "Trạng thái ứng tuyển không hợp lệ." | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationValidatorsTests.cs::ChangeStatusValidator_TrangThaiRongHoacKhongHopLe_CoLoi` |
| `APP-UT-041` | `ChangeStatusValidator_TrangThaiHopLeKhongPhanBietHoaThuong_KhongLoi` | [Theory] `"screening"` / `"HIRED"` / `"Withdrawn"` | Không có lỗi | — | ✅ `HR.UnitTests/Applications/ApplicationValidatorsTests.cs::ChangeStatusValidator_TrangThaiHopLeKhongPhanBietHoaThuong_KhongLoi` |

### 3.5 `WithdrawApplicationCommandHandler`

**File**: (D) `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs` (ca hiện có); ca ⏳ đề xuất `HR.UnitTests/Applications/WithdrawApplicationHandlerTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`, `INotificationSender`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `APP-UT-042` | `Withdraw_ShouldCancelOpenInterviewsAndOffers` | Đơn `OFFER` của chính ứng viên, có lịch `INTERVIEW_SCHEDULED` và offer `PENDING`, lý do "Đã nhận việc khác" | Trả `true`; đơn `WITHDRAWN`; lịch `CANCELLED`; offer `DECLINED` | [BR-06] [BR-09] | ✅ (D) |
| `APP-UT-043` | `Withdraw_WhenAlreadyHired_ShouldThrow` | Đơn `HIRED` | `BadRequestException` (code phải là `APPLICATION_STATUS_FINAL` — bổ sung assert code khi sửa test) | [BR-06] | ✅ (D) |
| `APP-UT-044` | `Withdraw_ByAnotherCandidate_ShouldNotBeFound` | Đơn thuộc ứng viên khác | `NotFoundException` | [BR-06] | ✅ (D) |
| `APP-UT-045` | `Withdraw_DonKhongTonTai_NemNotFound` | ApplicationId không tồn tại | `NotFoundException` `APPLICATION_NOT_FOUND` | — | ✅ `HR.UnitTests/Applications/WithdrawApplicationHandlerTests.cs::Withdraw_DonKhongTonTai_NemNotFound` |
| `APP-UT-046` | `Withdraw_DonDaTuChoiHoacDaRut_NemBadRequestTrangThaiCuoi` | [Theory] đơn `REJECTED` / `WITHDRAWN` | `BadRequestException` `APPLICATION_STATUS_FINAL`; không gửi thông báo | [BR-06] | ✅ `HR.UnitTests/Applications/WithdrawApplicationHandlerTests.cs::Withdraw_DonDaTuChoiHoacDaRut_NemBadRequestTrangThaiCuoi` |
| `APP-UT-047` | `Withdraw_ChiHuyLichVaOfferConHieuLuc` | Lịch `INTERVIEW_INVITATION` + `INTERVIEW_COMPLETED`; offer `NEGOTIATING` + `EXPIRED` | Chỉ lịch INVITATION → `CANCELLED`, `Notes` kết thúc bằng "[Ứng viên đã rút hồ sơ]"; lịch COMPLETED giữ nguyên; chỉ offer NEGOTIATING → `DECLINED`; offer EXPIRED giữ nguyên | [BR-09] | ✅ `HR.UnitTests/Applications/WithdrawApplicationHandlerTests.cs::Withdraw_ChiHuyLichVaOfferConHieuLuc` |
| `APP-UT-048` | `Withdraw_CoLyDo_GhiLyDoVaoOfferVaThongBaoNtd` | Lý do "  Đã nhận việc khác  " | Offer `CandidateResponseNote` = lý do đã trim; NTD đăng tin (Employer.UserId) nhận notification "Ứng viên đã rút hồ sơ", loại `APPLICATION_STATUS`, link `/employer/applications`, nội dung chứa tên tin và " Lý do: Đã nhận việc khác"; đơn `UpdatedBy` = ứng viên | [BR-05] [BR-09] | ✅ `HR.UnitTests/Applications/WithdrawApplicationHandlerTests.cs::Withdraw_CoLyDo_GhiLyDoVaoOfferVaThongBaoNtd` |
| `APP-UT-049` | `Withdraw_KhongCoLyDo_DungGhiChuMacDinh` | Reason null / "   " | Offer `CandidateResponseNote = "Ứng viên đã rút hồ sơ"`; nội dung thông báo không có "Lý do:" | [BR-09] | ✅ `HR.UnitTests/Applications/WithdrawApplicationHandlerTests.cs::Withdraw_KhongCoLyDo_DungGhiChuMacDinh` |
| `APP-UT-050` | `Withdraw_KhongTimThayNtdDangTin_VanThanhCongKhongGuiThongBao` | `Job.EmployerId` không khớp Employer nào | Trả `true`, đơn `WITHDRAWN`; `INotificationSender` không được gọi | [BR-09] | ✅ `HR.UnitTests/Applications/WithdrawApplicationHandlerTests.cs::Withdraw_KhongTimThayNtdDangTin_VanThanhCongKhongGuiThongBao` |

### 3.6 `WithdrawApplicationValidator`

**File**: (A) `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs`

| ID | Test method | Kịch bản | Kỳ vọng | Ref | TT |
|----|-------------|----------|---------|-----|----|
| `APP-UT-051` | `WithdrawApplicationValidator_DoDaiLyDo_ToiDa500KyTu` | [Theory] null → hợp lệ; "" → hợp lệ; 500 ký tự → hợp lệ; 501 ký tự → lỗi | Như mô tả | [BR-06] | ✅ (A) |

### 3.7 `EvaluateApplicationAiCommandHandler`

**File**: (A) `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory, có bảng Subscriptions), `IAiService`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `APP-UT-052` | `EvaluateApplicationAi_DonKhongTonTai_NemNotFoundVaKhongGoiAi` | ApplicationId không tồn tại | `NotFoundException` `APPLICATION_NOT_FOUND`; `IAiService` không được gọi | — | ✅ (A) |
| `APP-UT-053` | `EvaluateApplicationAi_KhongPhaiNtdCuaCongTyDangTin_NemNotFoundVaKhongGoiAi` | [Theory] NTD công ty B / chính ứng viên / người ngoài | `NotFoundException` (không lộ sự tồn tại); AI không được gọi | [BR-04] | ✅ (A) |
| `APP-UT-054` | `EvaluateApplicationAi_GoiFreeKhongCoAi_NemForbiddenVaKhongGoiAi` | NTD công ty gói FREE | `ForbiddenException` `PLAN_AI_NOT_INCLUDED`; AI không được gọi | [BR-11] | ✅ (A) |
| `APP-UT-055` | `EvaluateApplicationAi_GoiProDaHetHan_NemForbidden` | Gói PRO hết hạn hôm qua | `ForbiddenException` | [BR-11] | ✅ (A) |
| `APP-UT-056` | `EvaluateApplicationAi_NtdGoiProConHan_LuuKetQuaVaTraDto` | Gói PRO còn hạn; AI trả điểm, tóm tắt, điểm mạnh, kỹ năng thiếu | DB lưu MatchScore, AiSummary, JSON điểm mạnh/thiếu, `AiEvaluatedAt`; DTO trả đúng các trường | [BR-11] | ✅ (A) |
| `APP-UT-057` | `EvaluateApplicationAi_AdminKhongCanGoiVaAiTraDanhSachNull_LuuMangRong` | `IsAdmin`, công ty không có gói; AI trả Strengths/MissingSkills null | Thành công; `AiStrengthsJson = "[]"`, `AiGapsJson = "[]"` | [BR-11] | ✅ (A) |
| `APP-UT-058` | `EvaluateAi_DichVuAiNemLoi_KhongLuuKetQuaDoDang` | `AnalyzeJobFitAsync` ném exception | Exception lan ra; `MatchScore`, `AiSummary`, `AiEvaluatedAt` giữ giá trị cũ | [BR-11] | ✅ `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::EvaluateAi_DichVuAiNemLoi_KhongLuuKetQuaDoDang` |

### 3.8 `GetApplicationsQueryHandler`

**File**: (E) `HR.UnitTests/Applications/ApplicationQueriesCoverageTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `APP-UT-059` | `GetApplications_SuperAdminTheoVaiTroChinh_ThayTatCaSapXepMoiNhatTruoc` | Vai trò chính "Super Admin" | Tất cả đơn, `AppliedAt` giảm dần | [BR-12] | ✅ (E) |
| `APP-UT-060` | `GetApplications_UsernameAdminKhongCoVaiTro_DuocXemTatCa` | Username "admin", không có vai trò | Tất cả đơn | [BR-12] | ✅ (E) |
| `APP-UT-061` | `GetApplications_SuperAdminQuaBangUserRoles_KhongTrungLapVaiTro` | "Super Admin" qua UserRoles và vai trò chính | Tất cả đơn | [BR-12] | ✅ (E) |
| `APP-UT-062` | `GetApplications_UngVienTheoVaiTro_ChiThayDonCuaMinh` | [Theory] vai trò "Ứng viên" / "CANDIDATE" | Chỉ đơn của mình | [BR-12] | ✅ (E) |
| `APP-UT-063` | `GetApplications_UngVienChiCoHoSoTrongBangCandidates_ChiThayDonCuaMinh` | Không có vai trò ứng viên nhưng có bản ghi Candidate | Chỉ đơn của mình | [BR-12] | ✅ (E) |
| `APP-UT-064` | `GetApplications_NhaTuyenDung_ChiThayDonCuaCongTyMinh` | NTD công ty A | Chỉ đơn của tin công ty A | [BR-12] | ✅ (E) |
| `APP-UT-065` | `GetApplications_NguoiDungKhongPhaiNtdKhongPhaiUngVien_TraVeRong` | User thường | Danh sách rỗng | [BR-12] | ✅ (E) |
| `APP-UT-066` | `GetApplications_NguoiDungKhongTonTai_TraVeRong` | UserId không tồn tại | Danh sách rỗng | [BR-12] | ✅ (E) |
| `APP-UT-067` | `GetApplications_LocTheoJobId_ChiTraDonCuaTinDo` | `JobId` = 2 | Chỉ đơn của tin 2 | [BR-12] | ✅ (E) |
| `APP-UT-068` | `GetApplications_JobIdBangKhong_BoQuaBoLoc` | `JobId = 0` | Không lọc | [BR-12] | ✅ (E) |
| `APP-UT-069` | `GetApplications_LocTheoTrangThai_KhongPhanBietHoaThuongVaBoQuaGiaTriSai` | [Theory] "screening" → {3}; "REJECTED" → {2}; "khong-hop-le" → tất cả; "   " → tất cả | Như mô tả | [BR-12] | ✅ (E) |
| `APP-UT-070` | `GetApplications_TimTheoTuKhoa_KhopMaDonTieuDeTenEmailHoacCv` | [Theory] "#APP-3"; "app-2"; "  .net  " (trim); "nguyễn văn" (tên tài khoản); "trần bình" (tên hồ sơ); "binh.tran@" (email); "cv backend" (tiêu đề CV); "khongcoketqua" → rỗng | Đúng tập Id | [BR-12] | ✅ (E) |
| `APP-UT-071` | `GetApplications_AnhXaDto_DungTruongVaGiaTriDuPhong` | Đơn có/không quan hệ, có JSON AI | DTO đúng trường; giá trị dự phòng ("Hệ thống HR", "Ứng viên", chuỗi rỗng); giải mã AiStrengths/AiGaps | [BR-13] [BR-14] | ✅ (E) |

### 3.9 `GetApplicationByIdQueryHandler`

**File**: (E) `HR.UnitTests/Applications/ApplicationQueriesCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `APP-UT-072` | `GetApplicationById_KhongTonTai_TraVeNull` | Id 999 (Admin) | `null` (controller đổi thành 404) | — | ✅ (E) |
| `APP-UT-073` | `GetApplicationById_NtdCongTyKhac_TraVeNullChongIdor` | NTD công ty B xem đơn công ty A | `null` | [BR-04] | ✅ (E) |
| `APP-UT-074` | `GetApplicationById_UngVienKhac_TraVeNull` | Ứng viên khác | `null` | [BR-04] | ✅ (E) |
| `APP-UT-075` | `GetApplicationById_ChuaDangNhap_TraVeNull` | `UserId = 0` | `null` | [BR-04] | ✅ (E) |
| `APP-UT-076` | `GetApplicationById_ChinhUngVien_TraVeChiTietDayDu` | Chính ứng viên | DTO đầy đủ (kể cả kết quả AI đã lưu) | [BR-04] | ✅ (E) |
| `APP-UT-077` | `GetApplicationById_NtdCuaCongTy_TraVeVaTinhDiemKhiChuaCo` | NTD cùng công ty, `MatchScore = null` | DTO có điểm tính theo `CalculateMatchScore` | [BR-04] [BR-13] | ✅ (E) |
| `APP-UT-078` | `GetApplicationById_Admin_XemDuocDonBatKy` | `IsAdmin` | DTO | [BR-04] | ✅ (E) |

### 3.10 Helper `CalculateMatchScore` / `BuildTimeline`

**File**: (E) `HR.UnitTests/Applications/ApplicationQueriesCoverageTests.cs`

| ID | Test method | Kịch bản | Kỳ vọng | Ref | TT |
|----|-------------|----------|---------|-----|----|
| `APP-UT-079` | `CalculateMatchScore_UngVienChuaCoKyNang_TraDiemTrongKhoang45Den64` | [Theory] skills null / "   " | 45 ≤ điểm ≤ 64 | [BR-13] | ✅ (E) |
| `APP-UT-080` | `CalculateMatchScore_TinKhongCoTuKhoa_Tra100` | Tiêu đề + yêu cầu không có từ ≥ 2 ký tự | 100 | [BR-13] | ✅ (E) |
| `APP-UT-081` | `CalculateMatchScore_KhopMotPhanTuKhoa_CongThem45` | Khớp một phần | tỉ lệ khớp + 45 | [BR-13] | ✅ (E) |
| `APP-UT-082` | `CalculateMatchScore_KhopToanBo_GioiHan96` | Khớp 100% | 96 | [BR-13] | ✅ (E) |
| `APP-UT-083` | `CalculateMatchScore_KhongKhopNhungCoKyNangIt_TinhTheoSoKyNangIt` | 0 khớp, có n kỹ năng IT phổ biến | 55 + 8n | [BR-13] | ✅ (E) |
| `APP-UT-084` | `CalculateMatchScore_KhongKhopVaKhongCoKyNangIt_TraDiemTrongKhoang50Den69` | 0 khớp, không kỹ năng IT | 50 ≤ điểm ≤ 69 | [BR-13] | ✅ (E) |
| `APP-UT-085` | `CalculateMatchScore_NhieuKyNangIt_GioiHan98` | Nhiều kỹ năng IT | 98 | [BR-13] | ✅ (E) |
| `APP-UT-086` | `BuildTimeline_DangPhongVan_HoanThanhCacBuocTruocVaDanhDauBuocHienTai` | Trạng thái `INTERVIEW` | 4 bước đầu `IsCompleted`, bước INTERVIEW `IsCurrent`; APPLIED có `AppliedAt` | [BR-14] | ✅ (E) |
| `APP-UT-087` | `BuildTimeline_ChuaXem_BuocSangLocKhongCoThoiDiem` | `ViewedAt = null` | Bước SCREENING `AchievedAt = null` | [BR-14] | ✅ (E) |
| `APP-UT-088` | `BuildTimeline_TrangThaiKetThucNgoaiPipeline_ThemBuocCuoiVaKhongBuocNaoHoanThanh` | [Theory] `REJECTED` → "Chưa phù hợp"; `WITHDRAWN` → "Đã rút ứng tuyển" | 7 bước, bước cuối `IsCompleted` + `IsCurrent`; 6 bước pipeline không hoàn thành | [BR-14] | ✅ (E) |
| `APP-UT-089` | `BuildTimeline_DaTuyen_TatCaBuocHoanThanh` | `HIRED` | 6 bước `IsCompleted`, bước HIRED `IsCurrent` | [BR-14] | ✅ (E) |

### 3.11 Domain `ApplicationStatusRules`

**File**: đề xuất `HR.UnitTests/Domain/ApplicationStatusRulesTests.cs` (không cần mock)

| ID | Test method | From → To | Kỳ vọng | Ref | TT |
|----|-------------|-----------|---------|-----|----|
| `APP-UT-090` | `IsFinal_ChiHiredRejectedWithdrawn_LaTrangThaiCuoi` | [Theory] mọi giá trị enum | `true` chỉ với HIRED, REJECTED, WITHDRAWN | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationStatusRulesTests.cs::IsFinal_ChiHiredRejectedWithdrawn_LaTrangThaiCuoi` |
| `APP-UT-091` | `CanTransition_CungTrangThai_TraTrue` | [Theory] X → X (kể cả trạng thái cuối) | `true` | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationStatusRulesTests.cs::CanTransition_CungTrangThai_TraTrue` |
| `APP-UT-092` | `CanTransition_TuTrangThaiCuoi_TraFalse` | [Theory] HIRED/REJECTED/WITHDRAWN → mọi trạng thái khác | `false` | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationStatusRulesTests.cs::CanTransition_TuTrangThaiCuoi_TraFalse` |
| `APP-UT-093` | `CanTransition_SangRejectedHoacWithdrawn_TuTrangThaiChuaCuoi_TraTrue` | [Theory] APPLIED…OFFER → REJECTED / WITHDRAWN | `true` | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationStatusRulesTests.cs::CanTransition_SangRejectedHoacWithdrawn_TuTrangThaiChuaCuoi_TraTrue` |
| `APP-UT-094` | `CanTransition_SangHired_ChiTuInterviewHoacOffer` | [Theory] INTERVIEW/OFFER → HIRED `true`; APPLIED/SCREENING/SHORTLISTED → HIRED `false` | Như mô tả | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationStatusRulesTests.cs::CanTransition_SangHired_ChiTuInterviewHoacOffer` |
| `APP-UT-095` | `CanTransition_TrongPipeline_ChiDiTienKhongLui` | [Theory] APPLIED→SCREENING `true`; APPLIED→INTERVIEW (nhảy bước) `true`; OFFER→SHORTLISTED `false`; SCREENING→APPLIED `false` | Như mô tả | [BR-07] | ✅ `HR.UnitTests/Applications/ApplicationStatusRulesTests.cs::CanTransition_TrongPipeline_ChiDiTienKhongLui` |

---

## 4. Integration Tests (Backend)

**Setup**:
- `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL 8; mỗi test gọi `ResetDatabaseAsync()`; seed bằng `TestDatabaseHelper` (CreateCompanyAsync, CreateEmployerAsync, CreateCandidateAsync, NewJob).
- Đăng nhập giả lập: `CreateClientForUserAsync(userId)` (`TestAuthHandler`); quyền lấy theo vai trò seed (ứng viên có `job:apply`, NTD có `job:manage`).
- `IAiService` thay bằng fake trả kết quả cố định (cho 4.6); `IEmailService`/`INotificationSender` dùng bản no-op của factory.
- Mã lỗi theo `ExceptionHandlingMiddleware`: ValidationException → `400 VALIDATION_FAILED` + `details[]`; ForbiddenException → `403` và `error.code` luôn là `FORBIDDEN` (middleware ~145, xem mục 9); `UnauthorizedAccessException` → `401 UNAUTHORIZED`.
- **File**: (I) `HR.IntegrationTests/Applications/ApplicationsControllerIntegrationTests.cs` (các ca ✅ có ký hiệu (I)); các ca còn lại ở `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs` (ghi đầy đủ `File::Method` ở cột TT). Ca 4.6 (034, 035) dựng host phụ `WithWebHostBuilder` thay `IAiService` bằng NSubstitute.

### 4.1 `GET /api/v1/applications` — permission `applications:view` | `job:apply` | `job:manage` [EP-02]

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `APP-IT-001` | Ứng viên xem đơn của mình — `GetAll_UngVien_ChiTraDonCuaMinh` | Ứng viên C có 2 đơn, ứng viên D có 1 đơn; C gọi | `200`, `data` gồm đúng 2 đơn của C, mới nhất trước | [BR-12] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetAll_UngVien_ChiTraDonCuaMinh` |
| `APP-IT-002` | NTD chỉ thấy đơn công ty mình, có lọc — `GetAll_NtdLocJobIdVaStatus_ChiTraDonCongTyMinh` | Đơn ở tin công ty A và B; NTD A gọi `?jobId=..&status=screening` | `200`, chỉ đơn công ty A khớp bộ lọc | [BR-12] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetAll_NtdLocJobIdVaStatus_ChiTraDonCongTyMinh` |
| `APP-IT-003` | Chưa đăng nhập — `GetAll_ChuaDangNhap_TraVe401` | Không Authorization | `401` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetAll_ChuaDangNhap_TraVe401` |
| `APP-IT-004` | Không có quyền — `GetAll_NguoiDungKhongCoQuyen_TraVe403` | User không có quyền nào trong 3 quyền | `403` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetAll_NguoiDungKhongCoQuyen_TraVe403` |

### 4.2 `GET /api/v1/applications/{id}` — permission `applications:view` | `job:apply` | `job:manage` [EP-03]

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `APP-IT-005` | Ứng viên xem đơn của mình — `GetById_ChinhUngVien_TraVe200` | Đơn của C | `200`, `data.id`, `status`, `timeline` 6 bước | [BR-04] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetById_ChinhUngVien_TraVe200` |
| `APP-IT-006` | NTD công ty khác (IDOR) — `GetById_NtdCongTyKhac_TraVe404` | NTD B xem đơn tin công ty A | `404 APPLICATION_NOT_FOUND` | [BR-04] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetById_NtdCongTyKhac_TraVe404` |
| `APP-IT-007` | Không tồn tại — `GetById_KhongTonTai_TraVe404` | id = 99999 | `404 APPLICATION_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetById_KhongTonTai_TraVe404` |
| `APP-IT-008` | Chưa đăng nhập — `GetById_ChuaDangNhap_TraVe401` | | `401` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::GetById_ChuaDangNhap_TraVe401` |

### 4.3 `POST /api/v1/applications` — permission `job:apply` [EP-01]

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `APP-IT-009` | Nộp thành công | Ứng viên 1 có CV 100; tin 10 PUBLISHED; body `{jobId:10, candidateCvId:100, coverLetter}` | `201`, `data.jobId = 10`, `data.candidateCvId = 100`, `data.status = "APPLIED"` | [BR-01..03] | ✅ (I) `Post_WhenValidRequest_ShouldReturn201Created` |
| `APP-IT-010` | NTD nộp đơn (không có `job:apply`) | NTD user 10 | `403` | — | ✅ (I) `Post_WhenEmployerApplies_ShouldReturn403Forbidden` |
| `APP-IT-011` | Chưa đăng nhập — `Post_ChuaDangNhap_TraVe401` | | `401` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Post_ChuaDangNhap_TraVe401` |
| `APP-IT-012` | Nộp trùng — `Post_NopLanHai_TraVe409` | Đã có đơn cùng tin | `409 APPLICATION_ALREADY_SUBMITTED`; DB vẫn 1 đơn | [BR-01] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Post_NopLanHai_TraVe409` |
| `APP-IT-013` | Nộp đồng thời — `Post_HaiRequestDongThoi_MotThanhCongMotTraVe409` | `Task.WhenAll` 2 POST giống nhau | Một `201`, một `409 APPLICATION_ALREADY_SUBMITTED`; không có `500`; DB đúng 1 đơn | [BR-01] | ✅ `HR.IntegrationTests/Applications/ApplicationsControllerIntegrationTests.cs::Post_HaiRequestDongThoi_MotThanhCongMotTraVe409` |
| `APP-IT-014` | Tin hết hạn / chưa đăng — `Post_TinHetHanHoacChuaDang_TraVe400` | Tin `ExpiredAt` hôm qua; tin `DRAFT` | `400 JOB_NOT_ACTIVE` | [BR-02] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Post_TinHetHanHoacChuaDang_TraVe400` |
| `APP-IT-015` | Tin không tồn tại — `Post_TinKhongTonTai_TraVe404` | jobId = 99999 | `404 JOB_NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Post_TinKhongTonTai_TraVe404` |
| `APP-IT-016` | CV của người khác — `Post_CvCuaNguoiKhac_TraVe404` | candidateCvId thuộc ứng viên D | `404 CV_NOT_FOUND`; không tạo đơn | [BR-03] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Post_CvCuaNguoiKhac_TraVe404` |
| `APP-IT-017` | Validation — `Post_DuLieuKhongHopLe_TraVe400` | `jobId = 0`, coverLetter 3001 ký tự | `400 VALIDATION_FAILED`, `details[]` có `JobId`, `CoverLetter` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Post_DuLieuKhongHopLe_TraVe400` |
| `APP-IT-039` | Nộp đơn báo NTD | Ứng viên POST đơn hợp lệ | 201; bảng `notifications` có đúng 1 bản ghi cho NTD đăng tin: "Hồ sơ ứng tuyển mới", có tên ứng viên + vị trí, `redirect_url = /employer/applications` | BUG-APP-03 | ✅ `HR.IntegrationTests/Common/BusinessFlowFixesIntegrationTests.cs::UngVienNopHoSo_NtdNhanThongBao` |

### 4.4 `PATCH /api/v1/applications/{id}/status` — permission `job:manage` [EP-04]

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `APP-IT-018` | NTD sở hữu đổi trạng thái | Đơn 50 `APPLIED` tin công ty 100; NTD user 20; body `{status:"SCREENING"}` | `200`, `data = true`; DB `SCREENING` | [BR-07] | ✅ (I) `Patch_WhenOwnerEmployerUpdates_ShouldReturn200Ok` |
| `APP-IT-019` | NTD công ty khác | Tin thuộc công ty 200 | `403`; DB giữ `APPLIED` | [BR-04] | ✅ (I) `Patch_WhenNonOwnerEmployerUpdates_ShouldReturn403Forbidden` |
| `APP-IT-020` | Ứng viên gọi (không có `job:manage`) | Ứng viên 2, body `HIRED` | `403` | [BR-04] | ✅ (I) `Patch_WhenCandidateUpdates_ShouldReturn403Forbidden` |
| `APP-IT-021` | Chưa đăng nhập — `Patch_ChuaDangNhap_TraVe401` | | `401` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Patch_ChuaDangNhap_TraVe401` |
| `APP-IT-022` | Đơn không tồn tại — `Patch_DonKhongTonTai_TraVe404` | id = 99999 | `404 APPLICATION_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Patch_DonKhongTonTai_TraVe404` |
| `APP-IT-023` | Trạng thái không hợp lệ — `Patch_TrangThaiKhongHopLe_TraVe400` | `{status:"SUBMITTED"}` / `{status:"99"}` | `400 VALIDATION_FAILED` (field `Status`) | [BR-07] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Patch_TrangThaiKhongHopLe_TraVe400` |
| `APP-IT-024` | Đơn đã chốt — `Patch_DonDaTuyen_TraVe400TrangThaiCuoi` | Đơn `HIRED` → `REJECTED` | `400 APPLICATION_STATUS_FINAL`; DB không đổi | [BR-07] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Patch_DonDaTuyen_TraVe400TrangThaiCuoi` |
| `APP-IT-025` | Chuyển lùi — `Patch_ChuyenLui_TraVe400` | Đơn `INTERVIEW` → `SCREENING` | `400 APPLICATION_INVALID_STATUS_TRANSITION` | [BR-07] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Patch_ChuyenLui_TraVe400` |
| `APP-IT-026` | Admin — `Patch_Admin_TraVe200` | Super Admin, đơn bất kỳ `APPLIED` → `REJECTED` | `200`; DB `REJECTED`, `updated_by` = admin | [BR-04] [BR-05] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Patch_Admin_TraVe200` |

### 4.5 `POST /api/v1/applications/{id}/withdraw` — permission `job:apply`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `APP-IT-027` | Rút thành công — `Withdraw_ChinhUngVien_TraVe200VaHuyLichOffer` | Đơn `INTERVIEW` của C có lịch `INTERVIEW_SCHEDULED`, offer `PENDING`; body `{reason:"Đã nhận việc khác"}` | `200`, `data = true`; DB: đơn `WITHDRAWN`, lịch `CANCELLED`, offer `DECLINED` + `candidate_response_note` = lý do | [BR-06] [BR-09] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Withdraw_ChinhUngVien_TraVe200VaHuyLichOffer` |
| `APP-IT-028` | Không có body — `Withdraw_KhongCoBody_TraVe200` | Body rỗng/null | `200`; offer ghi chú "Ứng viên đã rút hồ sơ" | [BR-09] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Withdraw_KhongCoBody_TraVe200` |
| `APP-IT-029` | Đơn của người khác — `Withdraw_DonNguoiKhac_TraVe404` | D rút đơn của C | `404 APPLICATION_NOT_FOUND`; DB không đổi | [BR-06] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Withdraw_DonNguoiKhac_TraVe404` |
| `APP-IT-030` | Đơn đã chốt — `Withdraw_DonDaTuyen_TraVe400` | Đơn `HIRED` | `400 APPLICATION_STATUS_FINAL` | [BR-06] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Withdraw_DonDaTuyen_TraVe400` |
| `APP-IT-031` | Lý do quá dài — `Withdraw_LyDoQua500KyTu_TraVe400` | reason 501 ký tự | `400 VALIDATION_FAILED` (field `Reason`) | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Withdraw_LyDoQua500KyTu_TraVe400` |
| `APP-IT-032` | NTD gọi — `Withdraw_NhaTuyenDung_TraVe403` | NTD A | `403` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Withdraw_NhaTuyenDung_TraVe403` |
| `APP-IT-033` | Chưa đăng nhập — `Withdraw_ChuaDangNhap_TraVe401` | | `401` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::Withdraw_ChuaDangNhap_TraVe401` |

### 4.6 `POST /api/v1/applications/{id}/evaluate-ai` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `APP-IT-034` | NTD gói PRO — `EvaluateAi_NtdGoiPro_TraVe200VaLuuKetQua` | Công ty A gói PRO còn hạn; fake AI trả điểm 88 | `200`, `data.matchScore = 88`, `aiSummary`; DB `ai_evaluated_at` khác null | [BR-11] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::EvaluateAi_NtdGoiPro_TraVe200VaLuuKetQua` |
| `APP-IT-035` | Gói FREE — `EvaluateAi_GoiFree_TraVe403` | Công ty A gói FREE | `403` (error.code hiện là `FORBIDDEN`); AI không được gọi | [BR-11] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::EvaluateAi_GoiFree_TraVe403` |
| `APP-IT-036` | NTD công ty khác — `EvaluateAi_NtdCongTyKhac_TraVe404` | NTD B | `404 APPLICATION_NOT_FOUND` | [BR-04] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::EvaluateAi_NtdCongTyKhac_TraVe404` |
| `APP-IT-037` | Ứng viên gọi — `EvaluateAi_UngVien_TraVe403` | Ứng viên C | `403` | [BR-04] | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::EvaluateAi_UngVien_TraVe403` |
| `APP-IT-038` | Chưa đăng nhập — `EvaluateAi_ChuaDangNhap_TraVe401` | | `401` | — | ✅ `HR.IntegrationTests/Applications/ApplicationsEndpointsIntegrationTests.cs::EvaluateAi_ChuaDangNhap_TraVe401` |

---

## 5. Frontend Tests

### 5.1 `applications.service.ts`

**File**: `app/core/services/applications.service.spec.ts` (mock `api.service`)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `APP-FE-001` | `getApplications(params)` | `getApplications_WhenCalledWithParams_ShouldCallApiGetWithParams` | `api.get('/applications', { params })`, trả nguyên response | ✅ |
| `APP-FE-002` | `getApplicationById(id)` | `getApplicationById_WhenValidId_ShouldCallApiGetWithId` | `api.get('/applications/5')` | ✅ |
| `APP-FE-003` | `submitApplication(data)` | `submitApplication_WhenValidPayload_ShouldCallApiPostWithPayload` | `api.post('/applications', data)` | ✅ |
| `APP-FE-004` | `changeStatus(id, status)` | `changeStatus_WhenCalled_ShouldCallApiPatchWithStatus` | `api.patch('/applications/5/status', { status })` | ✅ |
| `APP-FE-005` | `submitApplication(data)` | `submitApplication_WhenApiReturns409_ShouldRejectWithError` | Promise reject, giữ `response.data.error.code = APPLICATION_ALREADY_SUBMITTED` | ✅ `frontend/src/app/core/services/applications.service.spec.ts::submitApplication_WhenApiReturns409_ShouldRejectWithError` |
| `APP-FE-006` | `updateStatus(id, status)` | `updateStatus_WhenCalled_ShouldCallApiPatchWithStatus` | `api.patch('/applications/5/status', { status })` | ✅ `frontend/src/app/core/services/applications.service.spec.ts::updateStatus_WhenCalled_ShouldCallApiPatchWithStatus` |
| `APP-FE-007` | `updateApplicationStatus(id, data)` | `updateApplicationStatus_WhenStringOrObject_ShouldSendStatusBody` | Chuỗi `"HIRED"` → body `{ status: "HIRED" }`; object `{ status: "OFFER" }` → gửi nguyên object | ✅ `frontend/src/app/core/services/applications.service.spec.ts::updateApplicationStatus_WhenStringOrObject_ShouldSendStatusBody` |
| `APP-FE-008` | `evaluateAi(id)` | `evaluateAi_WhenCalled_ShouldPostToEvaluateAi` | `api.post('/applications/5/evaluate-ai')` | ✅ `frontend/src/app/core/services/applications.service.spec.ts::evaluateAi_WhenCalled_ShouldPostToEvaluateAi` |
| `APP-FE-009` | `withdraw(id, reason?)` | `withdraw_WhenCalledWithOrWithoutReason_ShouldPostReason` | `api.post('/applications/5/withdraw', { reason })`; không lý do → `{ reason: undefined }` | ✅ `frontend/src/app/core/services/applications.service.spec.ts::withdraw_WhenCalledWithOrWithoutReason_ShouldPostReason` |

### 5.2 Component quan trọng

| ID | Component | Test case | Kỳ vọng | TT |
|----|-----------|-----------|---------|----|
| `APP-FE-010` | `CandidateAppHistoryPage` | `CandidateAppHistoryPage_DonTrangThaiCuoi_AnNutRutHoSo` | Đơn `HIRED`/`REJECTED`/`WITHDRAWN` không có nút "Rút hồ sơ"; đơn khác có; bấm → gọi `withdraw` và tải lại danh sách | 🚫 Trang UI phụ thuộc router/context, dự án chưa có @testing-library — kiểm bằng E2E |
| `APP-FE-011` | `EmployerAppManagePage` | `EmployerAppManagePage_DoiTrangThaiBiTuChoi_HienThongBaoLoi` | API trả `400 APPLICATION_INVALID_STATUS_TRANSITION` → hiện thông báo lỗi, cột/trạng thái trên UI không đổi | 🚫 Trang UI phụ thuộc router/context, dự án chưa có @testing-library — kiểm bằng E2E |
| `APP-FE-012` | `ApplicationsPage` (Kanban) | Lên lịch phỏng vấn thành công | Chỉ gọi `interviewsService.createInterview` 1 lần (applicationId đúng), KHÔNG gọi `applicationsService.updateApplicationStatus`; toast thành công; tải lại danh sách | ✅ `app/features/applications/pages/ApplicationsPage.spec.tsx::tạo lịch thành công: không PATCH trạng thái đơn lần hai` |
| `APP-FE-013` | `ApplicationsPage` (Kanban) | Lên lịch phỏng vấn thất bại | Toast "Lỗi khi lưu lịch phỏng vấn."; không gọi `updateApplicationStatus` | ✅ `app/features/applications/pages/ApplicationsPage.spec.tsx::tạo lịch thất bại: báo lỗi và cũng không PATCH trạng thái đơn` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản dev (seed mục 7): NTD `hr.a@test.local` (công ty A, gói PRO), NTD `hr.b@test.local` (công ty B, gói FREE), ứng viên `c.candidate@test.local` (C, có 2 CV), `d.candidate@test.local` (D), Admin `admin@test.local`. Mật khẩu chung `Test@123`.

### APP-E2E-01 Ứng viên nộp đơn thành công [US-01, BR-02, BR-03]
- [ ] Đăng nhập C → mở tin "Backend .NET" (công ty A, PUBLISHED, còn hạn) → bấm "Ứng tuyển"
- [ ] Modal hiện, CV mặc định được chọn sẵn; nhập thư xin việc → "Nộp hồ sơ"
- [ ] **Kỳ vọng**: thông báo thành công; trang "Lịch sử ứng tuyển" có đơn trạng thái "Nộp hồ sơ" (APPLIED), timeline bước 1 hiện tại
- [ ] Đăng nhập `hr.a` → trang quản lý ứng tuyển thấy đơn mới của C, xem được CV và thư xin việc

### APP-E2E-02 Nộp trùng và bấm đúp [BR-01, BUG-APP-01]
- [ ] C nộp lại vào cùng tin → **Kỳ vọng**: báo "Bạn đã nộp đơn ứng tuyển cho công việc này" (409), không tạo đơn thứ 2
- [ ] Với tin khác, bấm "Nộp hồ sơ" 2 lần thật nhanh (hoặc gửi 2 request song song bằng Postman Runner)
- [ ] **Kỳ vọng**: một request thành công, request còn lại 409 `APPLICATION_ALREADY_SUBMITTED`; không có lỗi 500; DB chỉ 1 đơn

### APP-E2E-03 Không nộp được vào tin đóng/hết hạn [BR-02]
- [ ] Tin "Tin hết hạn" (`ExpiredAt` hôm qua) và tin `PAUSED` → bấm "Ứng tuyển"
- [ ] **Kỳ vọng**: thông báo "Tin tuyển dụng đã đóng hoặc đã hết hạn."; không tạo đơn
- [ ] Tin hết hạn đúng hôm nay → **Kỳ vọng**: vẫn nộp được

### APP-E2E-04 Quy trình ATS đầy đủ [US-02, US-03, BR-07, BR-08]
- [ ] `hr.a` chuyển đơn của C: APPLIED → SCREENING → SHORTLISTED → INTERVIEW → OFFER → HIRED
- [ ] **Kỳ vọng** mỗi bước: trạng thái lưu, C nhận thông báo chuông với tiêu đề tương ứng; email: SHORTLISTED (email shortlist), OFFER (email thư mời), còn lại (email trạng thái)
- [ ] Timeline phía C cập nhật đúng bước hiện tại

### APP-E2E-05 Từ chối và trạng thái cuối [US-03, BR-07]
- [ ] `hr.a` từ chối một đơn đang SCREENING → C nhận email/thông báo "Thông báo kết quả ứng tuyển"
- [ ] Thử đổi đơn REJECTED sang bất kỳ trạng thái nào → **Kỳ vọng**: lỗi "Trạng thái đơn nộp đã hoàn thành, không thể sửa đổi."
- [ ] Thử đổi đơn HIRED → **Kỳ vọng**: cùng lỗi

### APP-E2E-06 Chặn chuyển lùi / nhảy cóc sai [BR-07]
- [ ] Đơn INTERVIEW → chọn SCREENING → **Kỳ vọng**: lỗi `APPLICATION_INVALID_STATUS_TRANSITION`, UI giữ INTERVIEW
- [ ] Đơn SHORTLISTED → HIRED → **Kỳ vọng**: lỗi (HIRED chỉ sau INTERVIEW/OFFER)

### APP-E2E-07 Ứng viên rút hồ sơ [US-04, BR-06, BR-09]
- [ ] Chuẩn bị: đơn của C ở INTERVIEW, có lịch phỏng vấn sắp tới và offer PENDING
- [ ] C vào "Lịch sử ứng tuyển" → "Rút hồ sơ", nhập lý do "Đã nhận việc khác"
- [ ] **Kỳ vọng**: đơn "Đã rút ứng tuyển"; lịch phỏng vấn bị huỷ; offer chuyển "Từ chối"; `hr.a` nhận thông báo "Ứng viên đã rút hồ sơ … Lý do: Đã nhận việc khác"
- [ ] Đơn HIRED/REJECTED/WITHDRAWN không còn nút "Rút hồ sơ"; gọi API trực tiếp → 400 `APPLICATION_STATUS_FINAL`
- [ ] `hr.a` thử đổi trạng thái đơn đã rút → **Kỳ vọng**: bị từ chối

### APP-E2E-08 Phân quyền và phạm vi dữ liệu [BR-04, BR-12]
- [ ] `hr.b` mở URL chi tiết đơn của công ty A (`/api/v1/applications/{id}`) → **Kỳ vọng**: 404
- [ ] `hr.b` PATCH trạng thái đơn công ty A → **Kỳ vọng**: 403
- [ ] D mở chi tiết đơn của C → **Kỳ vọng**: 404; danh sách của D không có đơn của C
- [ ] C gọi PATCH status → **Kỳ vọng**: 403
- [ ] Admin thấy toàn bộ đơn và đổi được trạng thái

### APP-E2E-09 AI đánh giá hồ sơ [BR-11]
- [ ] `hr.a` (PRO) bấm "Đánh giá AI" → **Kỳ vọng**: hiện điểm, tóm tắt, điểm mạnh/kỹ năng thiếu; tải lại trang vẫn còn
- [ ] `hr.b` (FREE) bấm "Đánh giá AI" cho đơn công ty B → **Kỳ vọng**: 403 + gợi ý nâng cấp gói PRO

### APP-E2E-10 Tự động mời làm bài test [BR-10]
- [ ] Tin có đề `AutoInviteOnApply` → C nộp đơn → **Kỳ vọng**: C nhận lời mời làm bài ngay
- [ ] Tin có đề `AutoInviteOnScreening` → `hr.a` chuyển SCREENING → **Kỳ vọng**: C nhận lời mời; chuyển lại lần nữa (đã có bài PENDING) không sinh lời mời thứ 2

### APP-E2E-11 Tìm kiếm và lọc [BR-12]
- [ ] `hr.a` tìm "#APP-{id}", tên ứng viên, email, tiêu đề CV → đúng kết quả
- [ ] Lọc theo tin và theo trạng thái (gõ chữ thường) → đúng kết quả; trạng thái không hợp lệ → không lọc

### APP-E2E-12 Smoke trình duyệt / hiệu năng
- [ ] Chrome, Edge mới nhất: luồng E2E-01, E2E-04 không lỗi console
- [ ] Danh sách 500 đơn của công ty A tải < 2 giây

---

### APP-E2E-13 Thông báo hồ sơ mới và lên lịch phỏng vấn vòng 2 [BUG-APP-03, BUG-APP-04]

- [ ] NTD mở chuông thông báo; ứng viên nộp hồ sơ vào tin của NTD
- [ ] NTD lên lịch phỏng vấn vòng 1 cho đơn SHORTLISTED từ Kanban, rồi lên lịch vòng 2 từ trang quản lý hồ sơ
- [ ] Mở DevTools > Network khi lên lịch

**Kỳ vọng**: chuông NTD hiện "Hồ sơ ứng tuyển mới" ngay (SignalR); mỗi lần lên lịch chỉ có 1 request `POST /interviews`, không có `PATCH /applications/{id}/status`; lên lịch vòng 2 báo thành công.

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `roles` | Super Admin `admin@test.local`; NTD `hr.a@test.local`, `hr.b@test.local` (vai trò NTD có `job:manage`, `applications:view`); ứng viên `c.candidate@test.local`, `d.candidate@test.local` (vai trò ứng viên có `job:apply`); 1 user không có quyền ứng tuyển |
| `companies` / `employers` | Công ty A (NTD hr.a), công ty B (NTD hr.b) |
| `subscriptions` | Công ty A gói PRO còn hạn (có `AiScreening`); công ty B gói FREE |
| `jobs` | Công ty A: "Backend .NET" PUBLISHED còn hạn; "Tin hết hạn" PUBLISHED `ExpiredAt` hôm qua; "Hết hạn hôm nay" `ExpiredAt` = hôm nay; 1 tin DRAFT, 1 tin PAUSED. Công ty B: 1 tin PUBLISHED |
| `candidates` / `candidate_cvs` | C có 2 CV (1 mặc định), kỹ năng "C#, .NET, SQL"; D có 1 CV |
| `applications` | Đơn của C ở từng trạng thái APPLIED, SCREENING, SHORTLISTED, INTERVIEW, OFFER, HIRED, REJECTED, WITHDRAWN (mỗi trạng thái 1 tin khác nhau); 1 đơn của D ở công ty B |
| `interviews` / `job_offers` | Đơn INTERVIEW của C: 1 lịch `INTERVIEW_SCHEDULED` + 1 lịch `INTERVIEW_COMPLETED`; offer `PENDING` |
| `job_assessment_templates` | 1 đề `AutoInviteOnApply`, 1 đề `AutoInviteOnScreening` (cho E2E-10) |
| Permissions | `job:apply`, `job:manage`, `applications:view` theo `DataSeeder` |

---

## 8. Acceptance Criteria (Definition of Done)

Module coi là **Done** khi:

- [ ] Tất cả unit test mục 3 pass; Handler + Validator 100% line, ≥ 90% branch
- [ ] Tất cả integration test mục 4 pass; `ApplicationsController` ≥ 90% line
- [ ] Không còn ca 🐞 (BUG-APP-01 đã sửa, test `APP-UT-009`, `APP-IT-013` chuyển ✅)
- [ ] FE spec `applications.service.spec.ts` phủ đủ 8 method public
- [ ] Manual E2E checklist mục 6 pass 100%
- [ ] 03-api-contract cập nhật trạng thái thật và endpoint `withdraw`, `evaluate-ai` (mục 9)
- [ ] Code đã được ít nhất 1 dev khác review và approve PR
- [ ] Không có console.error trong FE khi thao tác happy path
- [ ] Open Questions mục 9 đã được chốt

---

## 9. Open Questions

- [ ] **03-api-contract lệch code**: 03 ghi trạng thái `SUBMITTED, REVIEWING, SHORTLISTED, ACCEPTED, REJECTED` và trạng thái cuối `ACCEPTED/REJECTED`; code dùng 8 trạng thái thật (mục đầu file), trạng thái cuối `HIRED/REJECTED` (`APPLICATION_STATUS_FINAL`) và `WITHDRAWN` (bị chặn bằng `APPLICATION_INVALID_STATUS_TRANSITION`). 03 thiếu `POST /{id}/withdraw`, `POST /{id}/evaluate-ai`, quyền `applications:view`, và mã `JOB_NOT_FOUND`, `CV_NOT_FOUND`, `APPLICATION_INVALID_STATUS_TRANSITION`, `PLAN_AI_NOT_INCLUDED`. Đánh số BR ở 03 (BR-03 = trạng thái cuối) khác 01 (BR-03 = phải có CV). → Cập nhật 03 theo code.
- [x] **Thông báo cho HR khi có đơn mới** (01-spec US-01 "gửi thông báo SignalR / Email cho HR"): `SubmitApplicationHandler` không gửi gì cho NTD. Bổ sung hay sửa spec? → **Đã xử lý 2026-12-28 (BUG-APP-03): NTD nhận thông báo in-app "Hồ sơ ứng tuyển mới" (chưa gửi email).**
- [ ] **Lịch sử trạng thái** (01-spec BR-05 "ghi log lịch sử trạng thái kèm thời gian và người thực hiện"): code chỉ ghi đè `UpdatedAt`/`UpdatedBy` (và `ActivityLogBehavior` nếu bật cho command này); không có bảng lịch sử, timeline không có thời điểm từng bước ngoài APPLIED/SCREENING. Có cần bảng `application_status_histories`?
- [ ] **Nhận diện Admin trong danh sách**: `GetApplicationsQueryHandler` (`QueryHandlers.cs:32`) nhận diện bằng vai trò "Super Admin" hoặc `Username == "admin"` thay vì `ICurrentUserService.IsAdmin` (cùng loại BUG ở JOB/RPT). Hệ quả: Admin có `IsAdmin` nhưng vai trò khác "Super Admin" thấy danh sách rỗng, trong khi xem chi tiết/đổi trạng thái lại được phép. Nếu chốt là lỗi → thêm `BUG-APP-02` + ca unit `GetApplications_IsAdminKhongPhaiSuperAdmin_ThayTatCa`.
- [ ] **NTD đặt trạng thái `WITHDRAWN` qua PATCH status**: `ApplicationStatusRules.CanTransition` cho phép mọi trạng thái chưa cuối → `WITHDRAWN`, nên NTD "rút hồ sơ thay ứng viên" mà không huỷ lịch/offer như luồng `withdraw`. Có chặn (400) không?
- [ ] **Đổi sang cùng trạng thái** (`from == to`) được coi là hợp lệ → gửi lại notification + email trùng lặp. Có nên bỏ qua (no-op, không gửi) không?
- [ ] **Đơn về `REJECTED`/`HIRED` không đóng offer đang mở**: xem `BUG-OFFER-01` trong `.docs/modules/job_offers/05-test-plan.md` (offer PENDING vẫn chấp nhận được sau khi đơn bị từ chối). Sửa ở `ChangeApplicationStatusHandler` hay ở `RespondJobOffer`?
- [ ] **Danh sách không phân trang**: FE gửi `page/pageSize` và khai báo `PagedResult<ApplicationDto>`, BE trả `List<ApplicationDto>` toàn bộ. Có cần phân trang phía BE?
- [ ] **Match score khác 01-spec US-05** (trọng số Experience 25%, Skills 40%...): code tính theo từ khoá và dùng `new Random(string.GetHashCode())` — `GetHashCode` của chuỗi trong .NET thay đổi theo mỗi lần khởi động tiến trình, nên điểm "ước lượng" của cùng hồ sơ thay đổi sau mỗi lần restart API. Chấp nhận, hay thay bằng hàm băm ổn định / chỉ dùng điểm AI?
- [ ] **Mất mã lỗi gói dịch vụ**: `ExceptionHandlingMiddleware` (~145) luôn trả `error.code = FORBIDDEN` cho `ForbiddenException`, FE không phân biệt "thiếu gói PRO" (`PLAN_AI_NOT_INCLUDED`) với "không có quyền". Vấn đề hạ tầng (module INTG).
- [ ] **`catch {}` rỗng** khi tự mời làm bài test (`SubmitApplicationHandler.cs:99`, `ChangeApplicationStatusHandler.cs:163`): lỗi bị nuốt, không log. Nên log warning (nợ kỹ thuật chung INTG).
- [ ] **`DateTime.Now`/`DateTime.Today`** dùng trực tiếp trong Submit/ChangeStatus/Withdraw/EvaluateAi thay vì `IDateTimeProvider` → khó test biên ngày hết hạn (`APP-UT-005`). Có chuyển sang `IDateTimeProvider` không?

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `ApplicationsController` (6 route) có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong phạm vi có unit test (mục 3.1–3.10)
- [ ] Mọi Business Rule mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi state transition của `ApplicationStatusRules` có test (mục 3.11)
- [ ] Manual E2E checklist cover hết user story US-01..US-05
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-APP-01` | Trung bình | `Applications/Commands/SubmitApplication/SubmitApplicationHandler.cs:67-87` (kiểm tra trùng rồi mới insert, không bắt `DbUpdateException`); tương tự đoạn tự tạo Candidate `:29-42` | Ứng viên bấm "Nộp hồ sơ" 2 lần gần như đồng thời (hoặc 2 request song song): cả hai qua bước `AnyAsync`, request thứ hai vi phạm unique index `uq_applications_candidate_job` → trả `500` (đo ngày 2026-12-17) | Request thứ hai trả `409 APPLICATION_ALREADY_SUBMITTED`, DB 1 đơn. Cách sửa: bọc `SaveChangesAsync` bắt `DbUpdateException` vi phạm unique (MySQL 1062) → ném `ConflictException("APPLICATION_ALREADY_SUBMITTED")`. Ghi chú: `ExceptionHandlingMiddleware` (~156) đã có ánh xạ `DuplicateKeyEntry` → `409 DUPLICATE_ENTRY`, nhưng vẫn ghi nhận 500 — cần xác minh exception có bị bọc lại (execution strategy `EnableRetryOnFailure`, pipeline behavior) trước khi tới middleware; dù vậy mã lỗi đúng nghiệp vụ là `APPLICATION_ALREADY_SUBMITTED` | `APP-UT-009`, `APP-IT-013`, `APP-E2E-02` | Đã sửa |
| `BUG-APP-03` | Trung bình | `Applications/Commands/SubmitApplication/SubmitApplicationHandler.cs` | Ứng viên nộp hồ sơ, NTD đăng tin không nhận thông báo nào | Sau khi lưu đơn gửi thông báo "Hồ sơ ứng tuyển mới" cho user của employer đăng tin; lỗi gửi thông báo không làm hỏng việc nộp đơn | `APP-UT-096`…`100`, `APP-IT-039`, `APP-E2E-13` | Đã sửa |
| `BUG-APP-04` | Thấp | `frontend/src/app/features/applications/pages/ApplicationsPage.tsx` (`handleScheduleInterview`), `EmployerAppManagePage.tsx` (`onSuccess` của `ScheduleInterviewModal`) | Sau `POST /interviews` (backend đã tự chuyển đơn sang INTERVIEW) giao diện gọi thêm `PATCH /applications/{id}/status` INTERVIEW; với đơn đã ở INTERVIEW (lên lịch vòng 2) PATCH bị từ chối → báo "Lỗi khi lưu lịch phỏng vấn" dù lịch đã tạo | Bỏ lời gọi PATCH thừa; chỉ cập nhật giao diện và tải lại danh sách | `APP-FE-012`, `APP-FE-013`, `APP-E2E-13` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `APP-UT-007`, `APP-UT-008`, `APP-UT-009` | `APP-IT-009`, `APP-IT-012`, `APP-IT-013` | `APP-E2E-02` |
| [BR-02] | `APP-UT-002`..`APP-UT-005` | `APP-IT-014`, `APP-IT-015` | `APP-E2E-01`, `APP-E2E-03` |
| [BR-03] | `APP-UT-006`, `APP-UT-010`, `APP-UT-018` | `APP-IT-016` | `APP-E2E-01` |
| [BR-04] | `APP-UT-025`, `APP-UT-026`, `APP-UT-053`, `APP-UT-073`..`APP-UT-078` | `APP-IT-006`, `APP-IT-019`, `APP-IT-020`, `APP-IT-026`, `APP-IT-036`, `APP-IT-037` | `APP-E2E-08` |
| [BR-05] | `APP-UT-030`, `APP-UT-048` | `APP-IT-026` | `APP-E2E-04` |
| [BR-06] | `APP-UT-042`..`APP-UT-046`, `APP-UT-051` | `APP-IT-027`, `APP-IT-029`, `APP-IT-030` | `APP-E2E-07` |
| [BR-07] | `APP-UT-022`..`APP-UT-024`, `APP-UT-027`..`APP-UT-029`, `APP-UT-040`, `APP-UT-090`..`APP-UT-095` | `APP-IT-018`, `APP-IT-023`..`APP-IT-025` | `APP-E2E-04`, `APP-E2E-05`, `APP-E2E-06` |
| [BR-08] | `APP-UT-030`..`APP-UT-033` | — (side-effect kiểm ở unit) | `APP-E2E-04`, `APP-E2E-05` |
| [BR-09] | `APP-UT-042`, `APP-UT-047`..`APP-UT-050` | `APP-IT-027`, `APP-IT-028` | `APP-E2E-07` |
| [BR-10] | `APP-UT-014`..`APP-UT-016`, `APP-UT-035`..`APP-UT-038` | — | `APP-E2E-10` |
| [BR-11] | `APP-UT-054`..`APP-UT-058` | `APP-IT-034`, `APP-IT-035` | `APP-E2E-09` |
| [BR-12] | `APP-UT-059`..`APP-UT-071` | `APP-IT-001`, `APP-IT-002` | `APP-E2E-08`, `APP-E2E-11` |
| [BR-13] | `APP-UT-012`, `APP-UT-071`, `APP-UT-077`, `APP-UT-079`..`APP-UT-085` | — | `APP-E2E-01` |
| [BR-14] | `APP-UT-012`, `APP-UT-071`, `APP-UT-086`..`APP-UT-089` | `APP-IT-005` | `APP-E2E-04` |
