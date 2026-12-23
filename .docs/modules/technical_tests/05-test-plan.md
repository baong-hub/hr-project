# 05 — Test Plan: Bài kiểm tra năng lực trực tuyến (Technical Tests)

> **Purpose**: Đặc tả đích toàn bộ test case của module bài kiểm tra năng lực (đề mẫu theo tin tuyển dụng, AI sinh đề, mời làm bài, làm bài, chấm điểm, xem kết quả). Dev viết test/sửa code theo tài liệu; khi hoàn thành chỉ đổi ký hiệu cột TT.  
> **Owner**: Dev + QA  
> **Prerequisites**: Chưa có `01-feature-spec.md` … `04-ui-spec.md`; test plan này là nguồn đặc tả hành vi. Nguồn nghiệp vụ: `.docs/modules/technical_tests/README.md` + code hiện tại.  
> **Phạm vi code**:
> - Backend: `backend/src/HR.Application/TechnicalTests/**` (Commands: `GenerateAiQuestions`, `InviteCandidateTest`, `SaveAssessmentTemplate` + Validator, `StartTest`, `SubmitTest`; Queries: `GetAssessmentTemplateByJob`, `GetTestForCandidate`, `GetTestResult`, `GetTestsByJob`; `Models/AssessmentDtos.cs`); helper dùng chung `Common/Helpers/RecruitmentAccessHelper.cs` (`IsCompanyRecruiterAsync`, `CanAccessCandidateRecordAsync`), `Common/Helpers/SubscriptionLimitHelper.cs` (`EnsureAiScreeningAsync`).
> - API: `backend/src/HR.API/Controllers/TechnicalTestsController.cs` (route `api/v1/technical-tests`, `[Authorize]` cấp controller) — **chưa có integration test**.
> - Frontend: `frontend/src/app/core/services/technical-test.service.ts`, trang `features/applications/pages/CandidateAssessmentPage.tsx` (route `/candidate/assessment/:testId`, `/assessment/:testId`), `EmployerAssessmentsPage.tsx` (route `/employer/assessments`, `PermissionRoute code="job:manage"`), `components/TestDetailModal.tsx`.
> - Điểm gọi từ module khác: `SubmitApplicationHandler.cs:89-96` (tự mời khi `AutoInviteOnApply`), `ChangeApplicationStatusHandler.cs:146-159` (tự mời khi chuyển SCREENING và `AutoInviteOnScreening`) — test thuộc module APP, ở đây chỉ có E2E.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `TEST` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 9 Handler + `SaveAssessmentTemplateValidator` | xUnit + FluentAssertions + NSubstitute + EF Core InMemory (`IApplicationDbContext` thật trên InMemory; mock `ICurrentUserService`, `INotificationSender`, `IEmailService`, `IAiService`) | ✅ |
| Integration (BE) | 9 endpoint `api/v1/technical-tests/**`: HTTP → MediatR → MySQL | xUnit + WebApplicationFactory (`HrApiFactory`) + Testcontainers MySQL; `IAiService` thay bằng fake; `TestAuthHandler` giả lập người dùng | ✅ |
| Unit (FE) | `technical-test.service.ts` (gồm hàm `unwrap`) | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `CandidateAssessmentPage.tsx` (đồng hồ, tự nộp, nạp kết quả) | Vitest + React Testing Library | 🟡 khuyến khích |
| E2E | Luồng NTD tạo đề → mời → ứng viên làm bài → chấm → chuyển SHORTLISTED | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: 100% line, ≥ 90% branch. Nhánh không thể xảy ra (chấp nhận không phủ): `SaveAssessmentTemplateCommandHandler` nhánh `Title` rỗng khi tạo mới chỉ đạt được nếu bỏ qua validator (validator bắt `Title` NotEmpty) — vẫn được unit test gọi trực tiếp handler nên hiện đã phủ.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400 tuỳ endpoint).
- FE: không đặt target coverage; service bắt buộc có spec.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Đề mẫu (template) gắn 1-1 với tin tuyển dụng; lưu lần 2 cập nhật bản ghi cũ. Giá trị mặc định: thời lượng 30 phút, điểm đạt 70, tiêu đề `Đánh Giá Năng Lực - {Job.Title}`, `TestType` không hợp lệ → `TECHNICAL`; `TotalQuestions` = số câu thực tế, nếu 0 câu → 10 (tạo mới) / giữ giá trị cũ (cập nhật). | `SaveAssessmentTemplateCommand.cs:57-103` |
| [BR-02] | Validator đề mẫu: `JobId > 0`, `Title` không rỗng, `DurationMinutes` ∈ [5, 300], `PassingScore` ∈ [10, 100], `Questions` không null. | `SaveAssessmentTemplateValidator.cs:7-11` |
| [BR-03] | Chỉ NTD thuộc công ty đăng tin hoặc Admin được lưu đề (sai → 403 `FORBIDDEN`), xem đề kèm đáp án / danh sách bài theo tin, sinh đề AI (sai → 404 `JOB_NOT_FOUND`, không lộ tin tồn tại). Endpoint quản trị yêu cầu permission `job:manage`. | `SaveAssessmentTemplateCommand.cs:52-55`, `GetAssessmentTemplateByJobQuery.cs:277`, `GetTestsByJobQuery.cs:551`, `GenerateAiQuestionsCommand.cs:32`, Controller |
| [BR-04] | AI sinh đề là tính năng gói PRO trở lên (Admin bỏ qua kiểm tra gói); gói hết hạn tính như FREE → 403 `PLAN_AI_NOT_INCLUDED`. Số câu kẹp trong [5, 25], không truyền/≤0 → 10; loại đề trống → `TECHNICAL`; câu hỏi đánh số lại 1..n, `Category` thiếu → dùng loại đề. | `GenerateAiQuestionsCommand.cs:38-57`, `SubscriptionLimitHelper.cs:46-54`, README §1 |
| [BR-05] | Mời làm bài: chỉ NTD công ty đăng tin, Admin, hoặc chính ứng viên (luồng tự mời khi nộp đơn) → khác: 404 `APPLICATION_NOT_FOUND`. Lấy cấu hình từ đề mẫu đang bật; tham số request ghi đè thời lượng/điểm đạt; không có đề/đề chưa có câu hỏi → sinh 2 câu mặc định. Đã có bài cho đơn → reset (PENDING, xoá điểm, đáp án, giờ bắt đầu/nộp). | `InviteCandidateTestCommand.cs:38-137` |
| [BR-06] | Mời làm bài gửi thông báo in-app `ASSESSMENT_INVITE` link `/candidate/assessment/{testId}` và email mời (chỉ khi ứng viên có email). | `InviteCandidateTestCommand.cs:141-172`, README §1 |
| [BR-07] | Chỉ chính ứng viên được giao bài (hoặc Admin) xem đề dạng làm bài / bắt đầu / nộp bài; người khác (kể cả NTD) → 404 `TEST_NOT_FOUND`. | `GetTestForCandidateQuery.cs:36`, `StartTestCommand.cs:39`, `SubmitTestCommand.cs:43` |
| [BR-08] | Đề trả cho ứng viên KHÔNG chứa `CorrectOptionIndex` và `Explanation`. | `GetTestForCandidateQuery.cs:51-59`, README §1 |
| [BR-09] | Thời gian tính theo server: `StartTest` ghi `StartTime` lần đầu (PENDING → IN_PROGRESS), gọi lại giữ giờ cũ; hết `DurationMinutes` + 2 phút dự phòng → chuyển EXPIRED và 400 `TEST_TIME_EXPIRED`. Bài đã PASSED/FAILED không bắt đầu lại được (400 `TEST_ALREADY_COMPLETED`). | `StartTestCommand.cs:44-69` |
| [BR-10] | Nộp bài: chỉ khi đã bắt đầu (`TEST_NOT_STARTED`), chưa EXPIRED và chưa quá giờ + 2 phút (`TEST_TIME_EXPIRED`, chuyển EXPIRED, không chấm), chưa có kết quả (`TEST_ALREADY_SUBMITTED`). | `SubmitTestCommand.cs:48-72` |
| [BR-11] | Chấm điểm: `Score = round(đúng × 100 / tổng câu)`; câu không gửi = bỏ trống (-1); gửi trùng `QuestionId` lấy đáp án cuối; không đọc được câu hỏi → tổng = `TotalQuestions` đã lưu (hoặc 1 để tránh chia 0). Lưu audit từng câu vào `AnswersData`. | `SubmitTestCommand.cs:76-133` |
| [BR-12] | `Score >= PassingScore` → bài PASSED, đơn ứng tuyển tự chuyển `SHORTLISTED`, ghi `Notes`; không đạt → FAILED, đơn giữ nguyên trạng thái (đưa vào xem xét thêm). Thông báo `ASSESSMENT_RESULT` cho NTD (nếu tìm được Employer) và ứng viên; email kết quả nếu có email. | `SubmitTestCommand.cs:151-230`, README §4 (xem mục 9 về mâu thuẫn) |
| [BR-13] | Xem kết quả chi tiết (kèm đáp án đúng): chính ứng viên, NTD công ty đăng tin, Admin; người khác/chưa đăng nhập → 404 `TEST_NOT_FOUND`. Dữ liệu audit hỏng không làm lỗi, chỉ trả danh sách review rỗng. | `GetTestResultQuery.cs:23-80` |
| [BR-14] | Danh sách bài theo tin: chỉ bài của đơn thuộc tin đó, sắp xếp `CreatedAt` giảm dần. | `GetTestsByJobQuery.cs:30-36` |

### 2.2 Độ phủ hiện tại

Nguồn: `report5u/Summary.txt` (chỉ unit test, đo 2026-12-17; tổng assembly 89.6% line / 78.5% branch).

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `GenerateAiQuestionsCommandHandler` | 100% | |
| `InviteCandidateTestCommandHandler` | 100% | |
| `SaveAssessmentTemplateCommandHandler` | 100% | |
| `SaveAssessmentTemplateValidator` | 100% | |
| `StartTestCommandHandler` | 100% | |
| `SubmitTestCommandHandler` | 100% | |
| `GetAssessmentTemplateByJobQueryHandler` | 100% | |
| `GetTestForCandidateQueryHandler` | 100% | |
| `GetTestResultQueryHandler` | 100% | |
| `GetTestsByJobQuery` (+ Handler) | 100% | |
| `Models/*` (DTO) | 100% | |
| `RecruitmentAccessHelper`, `SubscriptionLimitHelper` | 100% | dùng chung |

Tóm tắt khoảng trống: tầng Application đã phủ 100% line bằng unit test; khoảng trống nằm ở **integration** (0/9 endpoint có test, chưa kiểm tra permission `job:manage`, 401, mã lỗi qua middleware, ràng buộc MySQL), **frontend** (service + trang làm bài chưa có spec) và một số ca biên/phân quyền Admin chưa có unit test riêng (⏳ trong mục 3).

---

## 3. Unit Tests (Backend)

Thư mục: `backend/tests/HR.UnitTests/TechnicalTests/`. Dữ liệu dựng sẵn (`SeedRecruitment`): công ty `VNG Tech`, tin `Senior .NET Developer` (JobId 5), NTD `EmployerUserId`, NTD công ty khác `OtherEmployerUserId`, ứng viên `CandidateUserId` (`Le Van C`, `candidate@example.com`), đơn ở trạng thái `SCREENING`.

### 3.1 `GenerateAiQuestionsCommandHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs`  **Phụ thuộc mock**: `ICurrentUserService`, `IAiService`; DB InMemory (`CompanySubscriptions` cho gói).

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-001` | `GenerateAi_TinKhongTonTai_NemNotFound` | NTD, JobId 12345 không tồn tại | `NotFoundException` `JOB_NOT_FOUND` | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_TinKhongTonTai_NemNotFound` |
| `TEST-UT-002` | `GenerateAi_NtdCongTyKhac_NemNotFoundVaKhongGoiAi` | NTD công ty khác (dù có gói PRO) | `NotFoundException`; `IAiService` không được gọi | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_NtdCongTyKhac_NemNotFoundVaKhongGoiAi` |
| `TEST-UT-003` | `GenerateAi_GoiFree_NemForbiddenVaKhongGoiAi` | NTD đúng công ty, không có gói (FREE) | `ForbiddenException` `PLAN_AI_NOT_INCLUDED`, message chứa "PRO"; AI không được gọi | [BR-04] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_GoiFree_NemForbiddenVaKhongGoiAi` |
| `TEST-UT-004` | `GenerateAi_GoiProDaHetHan_TinhNhuGoiFree_NemForbidden` | Gói PRO hết hạn hôm qua | `ForbiddenException` | [BR-04] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_GoiProDaHetHan_TinhNhuGoiFree_NemForbidden` |
| `TEST-UT-005` | `GenerateAi_NtdGoiPro_MapCauHoiDanhSoLaiVaDungLoaiDeLamCategoryMacDinh` | NTD gói PRO, loại `LOGIC`, 8 câu; AI trả 3 câu (câu 2 không có Category) | `Success`; 3 câu Id = 1,2,3; Category câu 1 giữ `OOP`, câu 2 = `LOGIC`; map đủ Question/Options/CorrectOptionIndex/Explanation/Difficulty; AI gọi đúng `(JobId, "LOGIC", 8)` | [BR-04] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_NtdGoiPro_MapCauHoiDanhSoLaiVaDungLoaiDeLamCategoryMacDinh` |
| `TEST-UT-006` | `GenerateAi_Admin_BoQuaKiemTraGoi_VaGioiHanSoCauTu5Den25` | [Theory] Admin (không có gói), loại `"  "`; số câu yêu cầu → kỳ vọng: 0→10, -3→10, 2→5, 25→25, 100→25 | Không ném lỗi gói; AI gọi với `"TECHNICAL"` và số câu đã kẹp | [BR-04] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_Admin_BoQuaKiemTraGoi_VaGioiHanSoCauTu5Den25` |
| `TEST-UT-007` | `GenerateAi_UngVienKhongPhaiNtd_NemNotFound` | Người dùng là ứng viên (không thuộc Employers) gọi handler | `NotFoundException` `JOB_NOT_FOUND`; AI không được gọi | [BR-03] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_UngVienKhongPhaiNtd_NemNotFound` |
| `TEST-UT-008` | `GenerateAi_AiTraVeRong_TraDanhSachRong` | NTD gói PRO, AI trả danh sách rỗng | `Success`, `Data` rỗng, không lỗi | [BR-04] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::GenerateAi_AiTraVeRong_TraDanhSachRong` |

### 3.2 `SaveAssessmentTemplateCommandHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs`  **Phụ thuộc mock**: `ICurrentUserService`; DB InMemory.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-009` | `SaveTemplate_TinKhongTonTai_NemNotFound` | JobId 12345 | `NotFoundException` `JOB_NOT_FOUND` | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplate_TinKhongTonTai_NemNotFound` |
| `TEST-UT-010` | `SaveTemplate_KhongPhaiNtdCuaCongTy_NemForbidden` | [Theory] NTD công ty khác; ứng viên (không phải NTD) | `ForbiddenException` (`FORBIDDEN`); không có bản ghi template nào | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplate_KhongPhaiNtdCuaCongTy_NemForbidden` |
| `TEST-UT-011` | `SaveTemplate_NtdTaoMoi_LuuDayDuVaTraVeDto` | NTD đúng công ty, `testType = "coding"`, 3 câu | DTO đủ trường; `TestType = CODING` (không phân biệt hoa thường); `TotalQuestions = 3`; `IsActive = true`; `CreatedBy = EmployerUserId`; JSON câu hỏi lưu đúng thứ tự | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplate_NtdTaoMoi_LuuDayDuVaTraVeDto` |
| `TEST-UT-012` | `SaveTemplate_AdminTaoMoiVoiGiaTriTrong_DungMacDinh` | Admin; title `" "`, testType `KHONG_CO`, duration 0, passing 0, 0 câu | Title `Đánh Giá Năng Lực - Senior .NET Developer`, `TECHNICAL`, 30 phút, 70 điểm, `TotalQuestions = 10` | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplate_AdminTaoMoiVoiGiaTriTrong_DungMacDinh` |
| `TEST-UT-013` | `SaveTemplate_QuestionsNull_DungTotalQuestionsTrongRequestVaLuuMangRong` | `Questions = null`, `TotalQuestions = 7` | `TotalQuestions = 7`, `Questions` rỗng, `QuestionsData = "[]"` | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplate_QuestionsNull_DungTotalQuestionsTrongRequestVaLuuMangRong` |
| `TEST-UT-014` | `SaveTemplate_DaCoDe_CapNhatTrenBanGhiCu` | Đã có đề "Đề cũ" (8 câu); lưu với title rỗng, `ENGLISH`, duration/passing 0, không câu hỏi | Cùng Id 1; giữ tiêu đề cũ; `ENGLISH`; 30/70; giữ 8 câu; `UpdatedBy = EmployerUserId`, `UpdatedAt` ≈ now | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplate_DaCoDe_CapNhatTrenBanGhiCu` |
| `TEST-UT-015` | `SaveTemplate_DaCoDe_CoTieuDeVaCauHoiMoi_GhiDe` | Đã có đề 5 câu; lưu "Đề mới", 90 phút, 50 điểm, 2 câu | Ghi đè: title, 90, 50, `TotalQuestions = 2`; vẫn chỉ 1 bản ghi | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplate_DaCoDe_CoTieuDeVaCauHoiMoi_GhiDe` |

### 3.3 `SaveAssessmentTemplateValidator`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-016` | `SaveTemplateValidator_DuLieuHopLe_Pass` | Command hợp lệ | Không có lỗi | [BR-02] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplateValidator_DuLieuHopLe_Pass` |
| `TEST-UT-017` | `SaveTemplateValidator_KiemTraBienThoiGianVaDiemDat` | [Theory] (duration, passing, hợp lệ?): (5,10,✓), (300,100,✓), (4,70,✗), (301,70,✗), (30,9,✗), (30,101,✗) | Hợp lệ/không đúng như cột kỳ vọng | [BR-02] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplateValidator_KiemTraBienThoiGianVaDiemDat` |
| `TEST-UT-018` | `SaveTemplateValidator_ThieuJobTieuDeVaCauHoi_BaoDuLoi` | `JobId = 0`, `Title = ""`, `Questions = null` | Lỗi đúng 3 thuộc tính `JobId`, `Title`, `Questions` | [BR-02] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::SaveTemplateValidator_ThieuJobTieuDeVaCauHoi_BaoDuLoi` |

### 3.4 `InviteCandidateTestCommandHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs`  **Phụ thuộc mock**: `ICurrentUserService`, `INotificationSender`, `IEmailService`; DB InMemory.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-019` | `Invite_DonKhongTonTai_NemNotFound` | ApplicationId không tồn tại | `NotFoundException` `APPLICATION_NOT_FOUND` | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_DonKhongTonTai_NemNotFound` |
| `TEST-UT-020` | `Invite_NtdCongTyKhac_NemNotFoundVaKhongTaoBai` | NTD công ty khác | `NotFoundException`; không tạo `TechnicalTest`; không gửi thông báo | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_NtdCongTyKhac_NemNotFoundVaKhongTaoBai` |
| `TEST-UT-021` | `Invite_ChuaCoDeMau_TaoBaiVoiCauHoiMacDinhVaGuiThongBaoEmail` | NTD đúng công ty, tin chưa có đề mẫu | Bài PENDING, title `Bài Test Năng Lực - Senior .NET Developer`, `TECHNICAL`, 30 phút, 70 điểm, 2 câu mặc định (câu 1 chứa tên vị trí); thông báo `ASSESSMENT_INVITE` tới ứng viên link `/candidate/assessment/{id}`; email mời đúng tham số | [BR-05] [BR-06] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_ChuaCoDeMau_TaoBaiVoiCauHoiMacDinhVaGuiThongBaoEmail` |
| `TEST-UT-022` | `Invite_CoDeMau_DungCauHoiCuaDe_RequestGhiDeThoiGianVaDiemDat` | Đề mẫu "Đề Logic" 3 câu (TotalQuestions khai 10); request 20 phút/85 điểm | Title/type theo đề; 20 phút, 85 điểm; `TotalQuestions = 3` (số câu thực); `QuestionsData` = JSON của đề | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_CoDeMau_DungCauHoiCuaDe_RequestGhiDeThoiGianVaDiemDat` |
| `TEST-UT-023` | `Invite_CoDeMauKhongTruyenThamSo_DungThoiGianVaDiemDatCuaDe` | Đề mẫu 45 phút/60 điểm; request không truyền | Bài 45 phút, 60 điểm | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_CoDeMauKhongTruyenThamSo_DungThoiGianVaDiemDatCuaDe` |
| `TEST-UT-024` | `Invite_DeMauDaTat_BoQuaDeVaDungMacDinh` | Đề mẫu `IsActive = false` | Dùng mặc định (title mặc định, 30/70, 2 câu mặc định) | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_DeMauDaTat_BoQuaDeVaDungMacDinh` |
| `TEST-UT-025` | `Invite_DeMauChuaCoCauHoi_SinhCauHoiMacDinhNhungGiuTieuDeDe` | [Theory] `QuestionsData` = `""`, `"[]"` | Sinh 2 câu mặc định, giữ tiêu đề đề mẫu | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_DeMauChuaCoCauHoi_SinhCauHoiMacDinhNhungGiuTieuDeDe` |
| `TEST-UT-026` | `Invite_CauHoiCuaDeKhongDocDuoc_GiuTotalQuestionsCuaDe` | [Theory] `QuestionsData` = `"{khong-phai-json"`, `"[ ]"` | Không lỗi; `TotalQuestions` = giá trị khai trong đề | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_CauHoiCuaDeKhongDocDuoc_GiuTotalQuestionsCuaDe` |
| `TEST-UT-027` | `Invite_DaCoBaiCu_ResetDeUngVienLamLai` | Đơn đã có bài (đã chấm, có StartTime/SubmittedAt/AnswersData) | Cùng bản ghi; Status PENDING; Score/Correct = 0; AnswersData, StartTime, SubmittedAt = null | [BR-05] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_DaCoBaiCu_ResetDeUngVienLamLai` |
| `TEST-UT-028` | `Invite_UngVienKhongCoEmail_ChiGuiThongBaoKhongGuiEmail` | User ứng viên không có email | Gửi thông báo in-app; `SendAssessmentInvitationAsync` không được gọi | [BR-06] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_UngVienKhongCoEmail_ChiGuiThongBaoKhongGuiEmail` |
| `TEST-UT-029` | `Invite_ChinhUngVienChuDon_TuMoiKhiNopDon_TaoBai` | `CurrentUser` = ứng viên chủ đơn (luồng `SubmitApplication` gửi `InviteCandidateTestCommand` qua MediatR) | Tạo bài PENDING, gửi thông báo cho ứng viên | [BR-05] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_ChinhUngVienChuDon_TuMoiKhiNopDon_TaoBai` |
| `TEST-UT-030` | `Invite_Admin_MoiDonCuaMoiCongTy` | Admin (không thuộc công ty) | Tạo bài thành công | [BR-05] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Invite_Admin_MoiDonCuaMoiCongTy` |

### 3.5 `StartTestCommandHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs`  **Phụ thuộc mock**: `ICurrentUserService`; DB InMemory.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-031` | `Start_BaiKhongTonTai_NemNotFound` | TestId không tồn tại | `NotFoundException` `TEST_NOT_FOUND` | [BR-07] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_BaiKhongTonTai_NemNotFound` |
| `TEST-UT-032` | `Start_NguoiKhacKhongPhaiUngVien_NemNotFoundVaKhongTinhGio` | Người dùng khác ứng viên được giao | `NotFoundException`; `StartTime` vẫn null | [BR-07] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_NguoiKhacKhongPhaiUngVien_NemNotFoundVaKhongTinhGio` |
| `TEST-UT-033` | `Start_BaiDaCoKetQua_NemBadRequest` | [Theory] Status = PASSED, FAILED | `BadRequestException` `TEST_ALREADY_COMPLETED` | [BR-09] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_BaiDaCoKetQua_NemBadRequest` |
| `TEST-UT-034` | `Start_BaiPending_GhiNhanGioBatDauVaChuyenInProgress` | Bài PENDING | `StartTime` ≈ now, Status IN_PROGRESS; DTO `ExpiresAt = StartTime + Duration`, `ServerCurrentTime` có giá trị | [BR-09] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_BaiPending_GhiNhanGioBatDauVaChuyenInProgress` |
| `TEST-UT-035` | `Start_DangLamBai_GiuNguyenGioBatDauCu` | Bài IN_PROGRESS, StartTime = 10 phút trước | Giữ StartTime cũ (không reset đồng hồ khi F5) | [BR-09] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_DangLamBai_GiuNguyenGioBatDauCu` |
| `TEST-UT-036` | `Start_InProgressNhungChuaCoGioBatDau_GhiNhanGioMoi` | IN_PROGRESS nhưng StartTime null (dữ liệu lỗi) | Ghi StartTime mới | [BR-09] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_InProgressNhungChuaCoGioBatDau_GhiNhanGioMoi` |
| `TEST-UT-037` | `Start_QuaHanNhungConTrongBuffer2Phut_VanChoLam` | Duration 30, bắt đầu 31 phút trước | Trả kết quả, không EXPIRED | [BR-09] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_QuaHanNhungConTrongBuffer2Phut_VanChoLam` |
| `TEST-UT-038` | `Start_HetGioQuaBuffer_ChuyenExpiredVaNemBadRequest` | Duration 30, bắt đầu > 32 phút trước | Status EXPIRED (đã lưu); `BadRequestException` `TEST_TIME_EXPIRED` | [BR-09] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_HetGioQuaBuffer_ChuyenExpiredVaNemBadRequest` |
| `TEST-UT-039` | `Start_NtdCongTyDangTin_NemNotFound` | NTD của chính công ty đăng tin gọi start | `NotFoundException` `TEST_NOT_FOUND`; không ghi StartTime (NTD không được kích hoạt đồng hồ thay ứng viên) | [BR-07] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Start_NtdCongTyDangTin_NemNotFound` |

### 3.6 `SubmitTestCommandHandler`

**File**: `HR.UnitTests/TechnicalTests/SubmitTestCommandHandlerTests.cs` (UT-040…043) và `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs` (còn lại)  **Phụ thuộc mock**: `ICurrentUserService`, `INotificationSender`, `IEmailService`; DB InMemory.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-040` | `Handle_WhenTestDoesNotExist_ShouldThrowNotFoundException` | TestId 999 | `NotFoundException` `TEST_NOT_FOUND` | [BR-07] | ✅ `UnitTests/TechnicalTests/SubmitTestCommandHandlerTests.cs::Handle_WhenTestDoesNotExist_ShouldThrowNotFoundException` |
| `TEST-UT-041` | `Handle_WhenSubmittedByAnotherUser_ShouldThrowNotFoundException` | UserId 999 không phải ứng viên được giao | `NotFoundException` | [BR-07] | ✅ `UnitTests/TechnicalTests/SubmitTestCommandHandlerTests.cs::Handle_WhenSubmittedByAnotherUser_ShouldThrowNotFoundException` |
| `TEST-UT-042` | `Handle_WhenTestAlreadyCompleted_ShouldThrowBadRequestException` | Bài PASSED | `BadRequestException` `TEST_ALREADY_SUBMITTED` (message chứa "đã được nộp") | [BR-10] | ✅ `UnitTests/TechnicalTests/SubmitTestCommandHandlerTests.cs::Handle_WhenTestAlreadyCompleted_ShouldThrowBadRequestException` |
| `TEST-UT-043` | `Handle_WhenValidTestSubmitted_ShouldCalculateScoreAndSaveResult` | IN_PROGRESS, bắt đầu 5 phút trước, 1 câu, trả lời đúng, PassingScore 50 | Score 100, Total 1, Correct 1, `IsPassed`; DB Status PASSED | [BR-11] | ✅ `UnitTests/TechnicalTests/SubmitTestCommandHandlerTests.cs::Handle_WhenValidTestSubmitted_ShouldCalculateScoreAndSaveResult` |
| `TEST-UT-044` | `Submit_Dat_ChuyenShortlistedVaThongBaoChoNtdVaUngVien` | 4 câu, đúng 3, PassingScore 70 | Score 75, PASSED, `ApplicationStatus = SHORTLISTED` (DB), `Notes` chứa "SHORTLISTED"; thông báo `ASSESSMENT_RESULT` cho NTD (`/employer/applications`, tiêu đề chứa "ĐẠT") và ứng viên (`/candidate/applications`, "Chúc mừng"); email kết quả `(…, 75, 70, true)` | [BR-12] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_Dat_ChuyenShortlistedVaThongBaoChoNtdVaUngVien` |
| `TEST-UT-045` | `Submit_KhongDat_GiuTrangThaiDonVaThongBaoXemXetThem` | 4 câu, đúng 1, PassingScore 70 | Score 25, FAILED; đơn giữ `SCREENING`; Notes "Dưới điểm chuẩn 70%"; audit 4 phần tử với `isCorrect` đúng; thông báo NTD/ứng viên; email `(…, 25, 70, false)` | [BR-11] [BR-12] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_KhongDat_GiuTrangThaiDonVaThongBaoXemXetThem` |
| `TEST-UT-046` | `Submit_TinKhongCoNtd_KhongGuiThongBaoChoNtd` | [Theory] đạt / không đạt; `Job.EmployerId` trỏ Employer không tồn tại | Không gửi thông báo cho NTD; vẫn gửi cho ứng viên | [BR-12] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_TinKhongCoNtd_KhongGuiThongBaoChoNtd` |
| `TEST-UT-047` | `Submit_KhongDocDuocCauHoi_ChamDiem0KhongLoi` | [Theory] (`QuestionsData`, TotalQuestions lưu, Total kỳ vọng): (`"{json-hong"`, 5, 5), (null, 0, 1) | Không lỗi; Score 0; Total = kỳ vọng (tránh chia 0) | [BR-11] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_KhongDocDuocCauHoi_ChamDiem0KhongLoi` |
| `TEST-UT-048` | `Submit_UngVienKhongCoEmail_KhongGuiEmailKetQua` | Ứng viên không có email | `SendAssessmentResultEmailAsync` không được gọi | [BR-12] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_UngVienKhongCoEmail_KhongGuiEmailKetQua` |
| `TEST-UT-049` | `Submit_BaiChuaBatDau_NemBadRequestVaKhongChamDiem` | Bài PENDING (chưa gọi start) | `BadRequestException` `TEST_NOT_STARTED`; không chấm, không đổi trạng thái đơn (hồi quy `BUG-TEST-03`) | [BR-10] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_BaiChuaBatDau_NemBadRequestVaKhongChamDiem` |
| `TEST-UT-050` | `Submit_InProgressNhungKhongCoGioBatDau_NemBadRequest` | IN_PROGRESS, StartTime null | `BadRequestException` `TEST_NOT_STARTED` | [BR-10] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_InProgressNhungKhongCoGioBatDau_NemBadRequest` |
| `TEST-UT-051` | `Submit_BaiDaHetHan_NemBadRequest` | Bài EXPIRED | `BadRequestException` `TEST_TIME_EXPIRED`; vẫn EXPIRED (hồi quy `BUG-TEST-03`) | [BR-10] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_BaiDaHetHan_NemBadRequest` |
| `TEST-UT-052` | `Submit_QuaGioCong2PhutDuPhong_ChuyenExpiredVaKhongGhiNhanDiem` | Duration 30, bắt đầu 33 phút trước | `TEST_TIME_EXPIRED`; DB EXPIRED, Score 0, SubmittedAt null; đơn giữ SCREENING; không gửi thông báo (hồi quy `BUG-TEST-03`) | [BR-10] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_QuaGioCong2PhutDuPhong_ChuyenExpiredVaKhongGhiNhanDiem` |
| `TEST-UT-053` | `Submit_TuDongNopKhiHetGioTrongBuffer_VanChamDiem` | Duration 30, bắt đầu 31 phút trước (FE tự nộp khi về 0 + trễ mạng) | Chấm bình thường, Score 100, PASSED | [BR-10] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_TuDongNopKhiHetGioTrongBuffer_VanChamDiem` |
| `TEST-UT-054` | `Submit_CauKhongGuiLen_TinhLaBoTrongKhongPhaiChonA` | 4 câu (câu 4 đáp án đúng là A/0), gửi danh sách rỗng | Correct 0, Score 0; audit mọi `candidateSelectedIndex = -1`; câu 4 `isCorrect = false` (hồi quy `BUG-TEST-02`) | [BR-11] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_CauKhongGuiLen_TinhLaBoTrongKhongPhaiChonA` |
| `TEST-UT-055` | `Submit_ChonDungPhuongAnA_VanDuocTinhDiem` | Chỉ gửi câu 4 chọn 0 (đúng) | Correct 1, Score 25 | [BR-11] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_ChonDungPhuongAnA_VanDuocTinhDiem` |
| `TEST-UT-056` | `Submit_GuiTrungQuestionId_LayDapAnCuoiKhongLoi500` | Câu 1 gửi 2 lần: 3 rồi 1 (đúng) | Không ném `ArgumentException`; Correct 1 (lấy đáp án cuối) (hồi quy `BUG-TEST-02`) | [BR-11] | ✅ `UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_GuiTrungQuestionId_LayDapAnCuoiKhongLoi500` |
| `TEST-UT-057` | `Submit_BaiDaFailed_NemBadRequestTestAlreadySubmitted` | Bài FAILED | `BadRequestException` `TEST_ALREADY_SUBMITTED`; không đổi điểm | [BR-10] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_BaiDaFailed_NemBadRequestTestAlreadySubmitted` |
| `TEST-UT-058` | `Submit_DiemBangDiemChuan_TinhLaDat` | 10 câu đúng 7, PassingScore 70 | Score 70, PASSED, đơn SHORTLISTED (biên `>=`) | [BR-12] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_DiemBangDiemChuan_TinhLaDat` |
| `TEST-UT-059` | `Submit_LamTronDiem_HaiTrenBaBang67` | 3 câu đúng 2, PassingScore 67 | Score 67 (`Math.Round`), PASSED | [BR-11] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_LamTronDiem_HaiTrenBaBang67` |
| `TEST-UT-060` | `Submit_AnswersNull_TinhTatCaBoTrong` | `Answers = null` | Không lỗi; Correct 0, mọi câu `candidateSelectedIndex = -1` | [BR-11] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestCommandHandlersTests.cs::Submit_AnswersNull_TinhTatCaBoTrong` |

### 3.7 `GetAssessmentTemplateByJobQueryHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs`  **Phụ thuộc mock**: `ICurrentUserService`; DB InMemory.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-061` | `Template_TinKhongTonTai_NemNotFound` | JobId không tồn tại | `NotFoundException` `JOB_NOT_FOUND` | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Template_TinKhongTonTai_NemNotFound` |
| `TEST-UT-062` | `Template_KhongPhaiNtdCuaCongTy_NemNotFoundKhongLoDapAn` | [Theory] NTD công ty khác; ứng viên; chưa đăng nhập (UserId 0) | `NotFoundException` `JOB_NOT_FOUND` — không lộ đề kèm đáp án (hồi quy `BUG-TEST-01`) | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Template_KhongPhaiNtdCuaCongTy_NemNotFoundKhongLoDapAn` |
| `TEST-UT-063` | `Template_Admin_XemDuocDeCuaMoiCongTy` | Admin | Trả đề | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Template_Admin_XemDuocDeCuaMoiCongTy` |
| `TEST-UT-064` | `Template_ChuaCoDe_TraVeNull` | Tin chưa có đề | `Success`, `Data = null` | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Template_ChuaCoDe_TraVeNull` |
| `TEST-UT-065` | `Template_DeDaTat_TraVeNull` | Đề `IsActive = false` | `Data = null` | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Template_DeDaTat_TraVeNull` |
| `TEST-UT-066` | `Template_CoDe_TraVeDayDuVaDocJsonKhongPhanBietHoaThuong` | Đề có JSON camelCase | DTO đủ trường, câu hỏi kèm `CorrectOptionIndex` (cho NTD) | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Template_CoDe_TraVeDayDuVaDocJsonKhongPhanBietHoaThuong` |
| `TEST-UT-067` | `Template_CauHoiRongHoacHong_TraVeDanhSachRong` | [Theory] `QuestionsData` = `""`, `"{json-hong"`, `"null"` | Không lỗi, `Questions` rỗng | [BR-01] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Template_CauHoiRongHoacHong_TraVeDanhSachRong` |

### 3.8 `GetTestForCandidateQueryHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-068` | `Take_BaiKhongTonTai_NemNotFound` | TestId không tồn tại | `NotFoundException` `TEST_NOT_FOUND` | [BR-07] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Take_BaiKhongTonTai_NemNotFound` |
| `TEST-UT-069` | `Take_KhongPhaiUngVienDuocGiao_NemNotFound` | [Theory] ứng viên khác; NTD công ty đăng tin | `NotFoundException` | [BR-07] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Take_KhongPhaiUngVienDuocGiao_NemNotFound` |
| `TEST-UT-070` | `Take_UngVien_NhanCauHoiKhongKemDapAnVaGiaiThich` | Ứng viên được giao | DTO có JobTitle, CompanyName, Duration, Status, `ServerCurrentTime`; câu hỏi chỉ có Id/Question/Options/Category/Difficulty — không có đáp án & giải thích | [BR-08] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Take_UngVien_NhanCauHoiKhongKemDapAnVaGiaiThich` |
| `TEST-UT-071` | `Take_KhongDocDuocCauHoi_TraVeRongVaTotalQuestionsDaLuu` | [Theory] `QuestionsData` = null, `"{json-hong"` | Questions rỗng, `TotalQuestions` = giá trị đã lưu | [BR-08] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Take_KhongDocDuocCauHoi_TraVeRongVaTotalQuestionsDaLuu` |
| `TEST-UT-072` | `Take_Admin_XemDuocDeKhongKemDapAn` | Admin | Trả đề, vẫn không kèm đáp án | [BR-07] [BR-08] | ✅ `HR.UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Take_Admin_XemDuocDeKhongKemDapAn` |

### 3.9 `GetTestResultQueryHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-073` | `Result_BaiKhongTonTai_NemNotFound` | TestId không tồn tại | `NotFoundException` `TEST_NOT_FOUND` | [BR-13] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Result_BaiKhongTonTai_NemNotFound` |
| `TEST-UT-074` | `Result_KhongCoQuyen_NemNotFound` | [Theory] NTD công ty khác; ứng viên khác; chưa đăng nhập (0) | `NotFoundException` | [BR-13] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Result_KhongCoQuyen_NemNotFound` |
| `TEST-UT-075` | `Result_NguoiCoQuyen_XemDuocKetQuaKemDapAn` | [Theory] chính ứng viên; NTD công ty đăng tin; Admin | DTO đủ điểm/trạng thái; review kèm Options, đáp án đúng, đáp án đã chọn, giải thích | [BR-13] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Result_NguoiCoQuyen_XemDuocKetQuaKemDapAn` |
| `TEST-UT-076` | `Result_CauHoiKhongConTrongDe_OptionsRong` | Audit có câu không còn trong `QuestionsData` | Review câu đó có `Options` rỗng | [BR-13] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Result_CauHoiKhongConTrongDe_OptionsRong` |
| `TEST-UT-077` | `Result_QuestionsDataLaNull_OptionsRong` | `QuestionsData = null` | Review có `Options` rỗng | [BR-13] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Result_QuestionsDataLaNull_OptionsRong` |
| `TEST-UT-078` | `Result_AnswersDataKhongHopLe_KhongCoReviewNhungVanTraKetQua` | [Theory] AnswersData = null (chưa nộp); object không phải mảng; JSON hỏng; thiếu trường bắt buộc | Không lỗi; `QuestionReviews` rỗng; vẫn trả điểm/trạng thái | [BR-13] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Result_AnswersDataKhongHopLe_KhongCoReviewNhungVanTraKetQua` |
| `TEST-UT-079` | `Result_SauKhiNopBaiThat_DocLaiDungAuditCuaSubmitHandler` | Nộp bằng `SubmitTestCommandHandler` thật rồi đọc kết quả | Review khớp audit do Submit ghi (đảm bảo hợp đồng định dạng `AnswersData`) | [BR-11] [BR-13] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::Result_SauKhiNopBaiThat_DocLaiDungAuditCuaSubmitHandler` |

### 3.10 `GetTestsByJobQueryHandler`

**File**: `HR.UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `TEST-UT-080` | `ByJob_TinKhongTonTai_NemNotFound` | JobId không tồn tại | `NotFoundException` `JOB_NOT_FOUND` | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::ByJob_TinKhongTonTai_NemNotFound` |
| `TEST-UT-081` | `ByJob_KhongPhaiNtdCuaCongTy_NemNotFoundKhongLoUngVien` | [Theory] NTD công ty khác; ứng viên; chưa đăng nhập | `NotFoundException` — không lộ tên/email/điểm ứng viên (hồi quy `BUG-TEST-01`) | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::ByJob_KhongPhaiNtdCuaCongTy_NemNotFoundKhongLoUngVien` |
| `TEST-UT-082` | `ByJob_Admin_XemDuocTinCuaMoiCongTy` | Admin | Trả danh sách | [BR-03] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::ByJob_Admin_XemDuocTinCuaMoiCongTy` |
| `TEST-UT-083` | `ByJob_ChiLayBaiCuaTin_SapXepMoiNhatTruoc` | Có bài của tin này và tin khác | Chỉ bài của tin; `CreatedAt` giảm dần; DTO đủ CandidateName/Email/Score/Status/Notes | [BR-14] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::ByJob_ChiLayBaiCuaTin_SapXepMoiNhatTruoc` |
| `TEST-UT-084` | `ByJob_TinChuaCoBai_TraVeRong` | Tin chưa có bài | Danh sách rỗng | [BR-14] | ✅ `UnitTests/TechnicalTests/TechnicalTestQueryHandlersTests.cs::ByJob_TinChuaCoBai_TraVeRong` |

---

## 4. Integration Tests (Backend)

**Setup**:
- `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL; xác thực giả qua `TestAuthHandler` (thư mục `backend/tests/HR.IntegrationTests/Common/`).
- File đề xuất: `backend/tests/HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs`.
- Thay `IAiService` bằng fake trả 3 câu cố định (không gọi Gemini thật); `IEmailService` thay bằng fake ghi nhận lời gọi.
- Seed theo mục 7. Controller có `[Authorize]` cấp lớp → không token: `401`. Các endpoint quản trị có `[RequirePermission("job:manage")]` → ứng viên: `403`.
- Mã lỗi qua `ExceptionHandlingMiddleware`: `NotFoundException` → 404 + `error.code` của exception; `BadRequestException` → 400 + code; `ForbiddenException` → 403 (middleware hiện luôn ghi `error.code = FORBIDDEN`, xem mục 9); `ValidationException` → 400 `VALIDATION_FAILED`.

**Trạng thái**: `TechnicalTestsController` **chưa có integration test** → mọi ca dưới đây là ⏳.

### 4.1 `POST /api/v1/technical-tests/template` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-001` | Tạo đề thành công | NTD công ty A, body hợp lệ (jobId tin A, 2 câu) | `200`, `data.id > 0`, `data.totalQuestions = 2`; bảng `job_assessment_templates` có 1 bản ghi `job_id` = tin A | [BR-01] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::SaveTemplate_NtdCongTy_TraVe200VaLuuDb` |
| `TEST-IT-002` | Lưu lần 2 cập nhật | Gọi lại với title khác | `200`, cùng `data.id`; DB vẫn 1 bản ghi, title mới | [BR-01] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::SaveTemplate_LuuLanHai_CapNhatBanGhiCu` |
| `TEST-IT-003` | Chưa đăng nhập | Không header Authorization | `401` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::SaveTemplate_ChuaDangNhap_Tra401` |
| `TEST-IT-004` | Thiếu permission | Ứng viên (không có `job:manage`) | `403`; DB không đổi | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::SaveTemplate_UngVien_Tra403` |
| `TEST-IT-005` | NTD công ty khác | NTD công ty B lưu đề cho tin A | `403`, `error.code = FORBIDDEN`; DB không có đề | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::SaveTemplate_NtdCongTyKhac_Tra403` |
| `TEST-IT-006` | Validation | `durationMinutes = 4`, `title = ""` | `400`, `VALIDATION_FAILED`, `details` chứa `DurationMinutes`, `Title` | [BR-02] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::SaveTemplate_DuLieuSai_Tra400ValidationFailed` |
| `TEST-IT-007` | Tin không tồn tại | `jobId = 999999` | `404`, `JOB_NOT_FOUND` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::SaveTemplate_TinKhongTonTai_Tra404` |

### 4.2 `GET /api/v1/technical-tests/template/{jobId}` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-008` | Xem đề của tin mình | NTD công ty A, tin A có đề | `200`, `data.questions[*].correctOptionIndex` có giá trị | [BR-01] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GetTemplate_NtdCongTy_Tra200KemDapAn` |
| `TEST-IT-009` | Tin chưa có đề | NTD công ty A, tin A2 chưa có đề | `200`, `data = null` | [BR-01] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GetTemplate_ChuaCoDe_Tra200DataNull` |
| `TEST-IT-010` | NTD công ty khác | NTD công ty B | `404`, `JOB_NOT_FOUND`; body không chứa câu hỏi | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GetTemplate_NtdCongTyKhac_Tra404` |
| `TEST-IT-011` | Thiếu permission | Ứng viên | `403` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GetTemplate_UngVien_Tra403` |
| `TEST-IT-012` | Chưa đăng nhập | Không token | `401` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GetTemplate_ChuaDangNhap_Tra401` |

### 4.3 `POST /api/v1/technical-tests/generate-questions` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-013` | Sinh đề gói PRO | Công ty A có `company_subscriptions` PRO còn hạn; fake AI trả 3 câu | `200`, `data` 3 câu Id 1..3 | [BR-04] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GenerateAi_GoiPro_Tra200` |
| `TEST-IT-014` | Gói FREE | Công ty A không có gói | `403`, message chứa "PRO"; fake AI không được gọi | [BR-04] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GenerateAi_GoiFree_Tra403` |
| `TEST-IT-015` | NTD công ty khác | NTD công ty B, jobId tin A | `404`, `JOB_NOT_FOUND` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GenerateAi_NtdCongTyKhac_Tra404` |
| `TEST-IT-016` | Thiếu permission | Ứng viên | `403` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::GenerateAi_UngVien_Tra403` |

### 4.4 `POST /api/v1/technical-tests/invite` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-017` | Mời thành công | NTD công ty A, `applicationId` đơn của tin A | `200`, `data.status = PENDING`; DB `technical_tests` 1 bản ghi; bảng `notifications` có bản ghi `ASSESSMENT_INVITE` cho ứng viên | [BR-05] [BR-06] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Invite_NtdCongTy_Tra200TaoBaiVaThongBao` |
| `TEST-IT-018` | Mời lại reset bài | Đơn đã có bài FAILED, có `answers_data` | `200`; DB vẫn 1 bản ghi, status PENDING, score 0, `start_time`/`submitted_at`/`answers_data` null | [BR-05] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Invite_DaCoBai_ResetBaiCu` |
| `TEST-IT-019` | NTD công ty khác | NTD công ty B | `404`, `APPLICATION_NOT_FOUND`; DB không có bài | [BR-05] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Invite_NtdCongTyKhac_Tra404` |
| `TEST-IT-020` | Thiếu permission | Ứng viên tự gọi endpoint | `403` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Invite_UngVien_Tra403` |
| `TEST-IT-021` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Invite_ChuaDangNhap_Tra401` |

### 4.5 `GET /api/v1/technical-tests/{testId}/take` — chỉ `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-022` | Ứng viên lấy đề | Ứng viên được giao | `200`; JSON thô của response KHÔNG chứa khoá `correctOptionIndex`, `explanation` | [BR-08] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Take_UngVienDuocGiao_Tra200KhongLoDapAn` |
| `TEST-IT-023` | Ứng viên khác | Ứng viên B | `404`, `TEST_NOT_FOUND` | [BR-07] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Take_UngVienKhac_Tra404` |
| `TEST-IT-024` | NTD công ty đăng tin | NTD công ty A | `404`, `TEST_NOT_FOUND` | [BR-07] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Take_Ntd_Tra404` |
| `TEST-IT-025` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Take_ChuaDangNhap_Tra401` |

### 4.6 `POST /api/v1/technical-tests/{testId}/start` — chỉ `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-026` | Bắt đầu bài | Ứng viên, bài PENDING | `200`, `data.expiresAt = startTime + duration`; DB status `IN_PROGRESS`, `start_time` có giá trị | [BR-09] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Start_BaiPending_Tra200VaGhiStartTime` |
| `TEST-IT-027` | Bài đã có kết quả | Bài PASSED | `400`, `TEST_ALREADY_COMPLETED` | [BR-09] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Start_BaiDaCoKetQua_Tra400` |
| `TEST-IT-028` | Quá giờ | Bài IN_PROGRESS, `start_time` = now − 40 phút, duration 30 | `400`, `TEST_TIME_EXPIRED`; DB status `EXPIRED` | [BR-09] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Start_QuaGio_Tra400VaChuyenExpired` |
| `TEST-IT-029` | Người khác | Ứng viên B | `404`, `TEST_NOT_FOUND`; DB không đổi | [BR-07] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Start_NguoiKhac_Tra404` |

### 4.7 `POST /api/v1/technical-tests/{testId}/submit` — chỉ `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-030` | Nộp đạt | Bài IN_PROGRESS bắt đầu 5 phút trước, 4 câu, trả lời đúng cả 4, passing 70 | `200`, `data.isPassed = true`, `data.applicationStatus = SHORTLISTED`; DB `technical_tests.status = PASSED`, `applications.status = SHORTLISTED`; `notifications` có `ASSESSMENT_RESULT` cho NTD và ứng viên | [BR-11] [BR-12] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Submit_Dat_Tra200VaDonShortlisted` |
| `TEST-IT-031` | Nộp không đạt | Đúng 1/4 | `200`, `isPassed = false`; DB status `FAILED`, đơn giữ trạng thái cũ | [BR-12] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Submit_KhongDat_Tra200DonGiuNguyen` |
| `TEST-IT-032` | Chưa bắt đầu | Bài PENDING | `400`, `TEST_NOT_STARTED`; DB không đổi | [BR-10] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Submit_ChuaBatDau_Tra400` |
| `TEST-IT-033` | Nộp lại | Bài PASSED | `400`, `TEST_ALREADY_SUBMITTED` | [BR-10] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Submit_DaNop_Tra400` |
| `TEST-IT-034` | Quá giờ | `start_time` = now − 33 phút, duration 30 | `400`, `TEST_TIME_EXPIRED`; DB `EXPIRED`, `score = 0` | [BR-10] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Submit_QuaGio_Tra400VaChuyenExpired` |
| `TEST-IT-035` | Người khác | Ứng viên B | `404`, `TEST_NOT_FOUND` | [BR-07] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Submit_NguoiKhac_Tra404` |
| `TEST-IT-036` | Trùng `questionId` | Body có 2 phần tử cùng `questionId` | `200` (không 500), lấy đáp án cuối | [BR-11] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Submit_TrungQuestionId_Tra200` |

### 4.8 `GET /api/v1/technical-tests/{testId}/result` — chỉ `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-037` | Ứng viên xem kết quả | Bài đã nộp | `200`, `data.questionReviews` đủ số câu, có `correctOptionIndex` | [BR-13] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Result_UngVien_Tra200` |
| `TEST-IT-038` | NTD công ty đăng tin | NTD công ty A | `200` | [BR-13] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Result_NtdCongTy_Tra200` |
| `TEST-IT-039` | NTD công ty khác | NTD công ty B | `404`, `TEST_NOT_FOUND` | [BR-13] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Result_NtdCongTyKhac_Tra404` |
| `TEST-IT-040` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::Result_ChuaDangNhap_Tra401` |

### 4.9 `GET /api/v1/technical-tests/by-job/{jobId}` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `TEST-IT-041` | NTD xem danh sách | NTD công ty A, tin A có 2 bài | `200`, 2 phần tử, mới nhất trước | [BR-14] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::ByJob_NtdCongTy_Tra200` |
| `TEST-IT-042` | NTD công ty khác | NTD công ty B | `404`, `JOB_NOT_FOUND` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::ByJob_NtdCongTyKhac_Tra404` |
| `TEST-IT-043` | Thiếu permission | Ứng viên | `403` | [BR-03] | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::ByJob_UngVien_Tra403` |
| `TEST-IT-044` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/TechnicalTests/TechnicalTestsControllerIntegrationTests.cs::ByJob_ChuaDangNhap_Tra401` |

---

## 5. Frontend Tests

### 5.1 `technical-test.service.ts`

**File đề xuất**: `frontend/src/app/core/services/technical-test.service.spec.ts` (Vitest, `vi.mock('./api.service')`). Service chưa có spec → mọi ca ⏳.

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `TEST-FE-001` | `saveTemplate(data)` | Gọi với body đầy đủ | `api.post('/technical-tests/template', data)`; trả `res.data` = `data` đã bóc lớp `{success, data}` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::saveTemplate_GoiPostVaBocLopBoc` |
| `TEST-FE-002` | `getTemplateByJob(jobId)` | jobId = 5; server trả `{success:true, data:null}` | `api.get('/technical-tests/template/5')`; `res.data = null` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::getTemplateByJob_DataNull_TraNull` |
| `TEST-FE-003` | `generateAiQuestions(data)` | Gọi | `api.post('/technical-tests/generate-questions', data)`; trả mảng câu hỏi | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::generateAiQuestions_GoiPostTraMangCauHoi` |
| `TEST-FE-004` | `inviteCandidate(data)` | Gọi với `applicationId`, `durationMinutes` | `api.post('/technical-tests/invite', data)` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::inviteCandidate_GoiPostInvite` |
| `TEST-FE-005` | `getTestForCandidate(testId)` | testId = 900 | `api.get('/technical-tests/900/take')` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::getTestForCandidate_GoiGetTake` |
| `TEST-FE-006` | `startTest(testId)` | Gọi | `api.post('/technical-tests/900/start')`; trả `startTime`, `expiresAt`, `serverCurrentTime` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::startTest_GoiPostStartTraThoiGian` |
| `TEST-FE-007` | `submitTest(testId, answers)` | Gọi | `api.post('/technical-tests/900/submit', { answers })` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::submitTest_GoiPostSubmitVoiAnswers` |
| `TEST-FE-008` | `getTestResult(testId)` | Gọi | `api.get('/technical-tests/900/result')` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::getTestResult_GoiGetResult` |
| `TEST-FE-009` | `getTestsByJob(jobId)` | Gọi | `api.get('/technical-tests/by-job/5')`; trả mảng | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::getTestsByJob_GoiGetByJobTraMang` |
| `TEST-FE-010` | `inviteCandidateTest(applicationId, testId?)` | Gọi | `api.post('/technical-tests/invite', { applicationId, testId })`; KHÔNG bóc lớp bọc (trả nguyên `ApiResponse`) | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::inviteCandidateTest_KhongBocLopBoc` |
| `TEST-FE-011` | `getTestDetail(testId)` | Gọi | `api.get('/technical-tests/900/result')`; trả nguyên `ApiResponse` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::getTestDetail_TraNguyenApiResponse` |
| `TEST-FE-012` | `unwrap` (qua bất kỳ method) | Server trả `{success:false, data:null, error:{message:'Lỗi X'}}` | Promise reject `Error('Lỗi X')`; thiếu message → `'Yêu cầu không thành công.'` | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::unwrap_SuccessFalse_RejectVoiMessage` |
| `TEST-FE-013` | `unwrap` | Server trả body không có khoá `success`/`data` | Trả nguyên response, không biến đổi | ✅ `frontend/src/app/core/services/technical-test.service.spec.ts::unwrap_BodyKhongCoSuccessData_TraNguyenResponse` |

### 5.2 `CandidateAssessmentPage.tsx` (component, khuyến khích)

**File đề xuất**: `frontend/src/app/features/applications/pages/CandidateAssessmentPage.spec.tsx` (mock `technicalTestService`, fake timers).

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `TEST-FE-014` | `loadTest` | Bài trạng thái PASSED/FAILED | Gọi `getTestResult`, hiển thị kết quả, không hiện nút bắt đầu | ✅ `frontend/src/app/features/applications/pages/CandidateAssessmentPage.spec.tsx::loadTest_BaiDaCoKetQua_GoiGetTestResultVaHienKetQua` |
| `TEST-FE-015` | `loadTest` + `initTimer` | IN_PROGRESS, startTime = server − 10 phút, duration 30, đồng hồ client lệch 2 phút so với `serverCurrentTime` | Đồng hồ hiển thị ~20:00 (tính theo giờ server, không theo giờ client) | ✅ `frontend/src/app/features/applications/pages/CandidateAssessmentPage.spec.tsx::initTimer_DongHoTinhTheoGioServerKhongTheoGioClient` |
| `TEST-FE-016` | `performSubmit` | 3 câu, trả lời 2 | `submitTest` nhận 3 phần tử, câu chưa trả lời có `selectedOptionIndex = -1` | ✅ `frontend/src/app/features/applications/pages/CandidateAssessmentPage.spec.tsx::performSubmit_CauChuaTraLoiGuiMotAm1` |
| `TEST-FE-017` | Đếm ngược | Còn 1 giây, tiến fake timer | Tự gọi `submitTest` đúng 1 lần, toast cảnh báo hết giờ | ✅ `frontend/src/app/features/applications/pages/CandidateAssessmentPage.spec.tsx::demNguoc_HetGio_TuNopBaiMotLanVaCanhBao` |
| `TEST-FE-018` | Lỗi tải | `getTestForCandidate` reject (404) | Toast lỗi; hiển thị "Không tìm thấy bài kiểm tra" + nút về danh sách ứng tuyển | ✅ `frontend/src/app/features/applications/pages/CandidateAssessmentPage.spec.tsx::loadTest_Loi404_HienKhongTimThayVaNutVeDanhSach` |

Guard: route `/employer/assessments` dùng `PermissionRoute code="job:manage"` — test guard thuộc module AUTH/RBAC.

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản (môi trường dev, seed mục 7): NTD `ntd.a@test.local` (công ty A, gói PRO), NTD `ntd.b@test.local` (công ty B, gói FREE), ứng viên `uv.c@test.local` (đã nộp đơn vào tin A "Senior .NET Developer"), ứng viên `uv.d@test.local`, Admin `admin@test.local`.

### TEST-E2E-01 NTD tạo / sửa đề mẫu thủ công [BR-01, BR-02]
- [ ] Đăng nhập `ntd.a` → "Quản lý đề thi" (`/employer/assessments`) → chọn tin A.
- [ ] Nhập tiêu đề, thời lượng 4 phút → Lưu → báo lỗi "Thời gian làm bài phải từ 5 đến 300 phút".
- [ ] Sửa thời lượng 45, điểm đạt 60, thêm 3 câu (chọn đáp án đúng) → Lưu thành công.
- [ ] Tải lại trang → đề hiển thị đúng 3 câu, 45 phút, 60 điểm.
- **Kỳ vọng**: chỉ 1 đề cho tin A; lần lưu sau ghi đè đề cũ.

### TEST-E2E-02 AI sinh đề theo gói [BR-04]
- [ ] `ntd.a` (PRO) bấm "AI sinh đề", loại TECHNICAL, 30 câu → nhận đúng 25 câu (giới hạn tối đa), đánh số 1..25.
- [ ] Đăng nhập `ntd.b` (FREE) → bấm "AI sinh đề" ở tin của công ty B.
- **Kỳ vọng**: `ntd.b` nhận thông báo cần nâng cấp gói PRO (HTTP 403), không có câu hỏi nào được tạo.

### TEST-E2E-03 Mời ứng viên làm bài [BR-05, BR-06]
- [ ] `ntd.a` mở đơn của `uv.c` → "Mời làm bài test".
- [ ] `uv.c` nhận thông báo in-app "Mời bạn làm bài kiểm tra năng lực", bấm vào → mở `/candidate/assessment/{id}`.
- [ ] Hộp thư `uv.c` nhận email mời (tiêu đề đề thi, 45 phút, điểm đạt 60).
- **Kỳ vọng**: bài ở trạng thái PENDING, đồng hồ chưa chạy cho đến khi bấm "Bắt đầu".

### TEST-E2E-04 Ứng viên làm bài đạt → SHORTLISTED [BR-09, BR-11, BR-12]
- [ ] `uv.c` bấm "Bắt đầu" → đồng hồ đếm ngược 45:00.
- [ ] F5 giữa chừng → đồng hồ tiếp tục (không reset về 45:00).
- [ ] Trả lời đúng ≥ 60% → Nộp bài → xác nhận.
- [ ] Màn hình kết quả hiện điểm, đáp án đúng/sai và giải thích.
- [ ] `ntd.a` nhận thông báo "ĐẠT bài test … Đã chuyển Shortlisted"; đơn `uv.c` ở trạng thái SHORTLISTED.
- **Kỳ vọng**: email kết quả gửi `uv.c`; danh sách bài theo tin (`ntd.a`) hiện điểm mới nhất ở đầu.

### TEST-E2E-05 Ứng viên làm bài không đạt [BR-12]
- [ ] Mời `uv.d` (đơn ở SCREENING) → làm bài, trả lời đúng < 60% → nộp.
- **Kỳ vọng**: bài FAILED, đơn vẫn SCREENING (không tự loại), NTD nhận thông báo "đã nộp bài test: x%".

### TEST-E2E-06 Hết giờ [BR-09, BR-10]
- [ ] Đề 5 phút; `uv.c` bắt đầu, để đồng hồ về 0 → hệ thống tự nộp, hiện kết quả.
- [ ] Trường hợp khác: bắt đầu rồi đóng trình duyệt > 7 phút, mở lại link → báo "Thời gian làm bài thi đã kết thúc".
- **Kỳ vọng**: bài thứ hai ở trạng thái EXPIRED, không có điểm, đơn không đổi trạng thái.

### TEST-E2E-07 Bảo mật đề thi [BR-07, BR-08]
- [ ] `uv.c` mở DevTools → Network → response `GET …/{id}/take` không chứa `correctOptionIndex`/`explanation`.
- [ ] `uv.d` mở link bài của `uv.c` → "Không tìm thấy bài kiểm tra".
- [ ] `ntd.a` mở link làm bài của `uv.c` → không thấy đề.
- **Kỳ vọng**: chỉ ứng viên được giao (hoặc Admin) xem/làm bài.

### TEST-E2E-08 Kiểm thử lại BUG-TEST-01 (NTD công ty khác xem đề / danh sách) [BR-03]
- [ ] Đăng nhập `ntd.b`; gọi `GET /api/v1/technical-tests/template/{jobId tin A}` và `GET /api/v1/technical-tests/by-job/{jobId tin A}` (Swagger hoặc Postman).
- **Kỳ vọng**: cả hai trả `404 JOB_NOT_FOUND`, không lộ câu hỏi/đáp án hay tên, email, điểm ứng viên.

### TEST-E2E-09 Kiểm thử lại BUG-TEST-02 (bỏ trống / gửi trùng) [BR-11]
- [ ] Đề có câu mà đáp án đúng là phương án A; `uv.c` bỏ trống câu đó → nộp.
- [ ] Qua Postman gửi `answers` có 2 phần tử cùng `questionId`.
- **Kỳ vọng**: câu bỏ trống tính sai (không được điểm); request trùng trả 200, lấy đáp án cuối (không 500).

### TEST-E2E-10 Kiểm thử lại BUG-TEST-03 (nộp khi chưa bắt đầu / quá giờ) [BR-10]
- [ ] Bài PENDING: gọi `POST …/{id}/submit` trực tiếp (chưa gọi start) → `400 TEST_NOT_STARTED`.
- [ ] Bài EXPIRED: gọi submit → `400 TEST_TIME_EXPIRED`.
- **Kỳ vọng**: điểm và trạng thái đơn không đổi trong cả hai trường hợp.

### TEST-E2E-11 Tự động mời khi nộp đơn / chuyển SCREENING [BR-05]
- [ ] `ntd.a` bật "Tự mời khi ứng tuyển" cho tin A → `uv.d` nộp đơn tin A → nhận thông báo mời ngay.
- [ ] Bật "Tự mời khi chuyển Screening" ở tin A2 → NTD chuyển đơn sang SCREENING → ứng viên nhận lời mời.
- **Kỳ vọng**: mỗi đơn chỉ có 1 bài; đề lấy theo đề mẫu của tin.

### TEST-E2E-12 Mời lại (reset) [BR-05]
- [ ] Bài FAILED của `uv.d` → `ntd.a` mời lại.
- **Kỳ vọng**: bài về PENDING, điểm 0, ứng viên làm lại được từ đầu (xem câu hỏi mở ở mục 9).

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `companies` | Công ty A (`VNG Tech`), công ty B |
| `company_subscriptions` | Công ty A: PRO còn hạn 30 ngày; công ty B: không có (FREE) |
| `users` / `employers` | NTD A (Employer thuộc công ty A), NTD B (công ty B), Admin (`IsAdmin`) |
| `users` / `candidates` | Ứng viên C (có email), ứng viên D (có email), ứng viên E (không email — ca không gửi email) |
| `jobs` | Tin A "Senior .NET Developer" (công ty A, `EmployerId` = NTD A), tin A2 (công ty A, chưa có đề), tin B (công ty B) |
| `applications` | Đơn C → tin A (SCREENING), đơn D → tin A (SCREENING) |
| `job_assessment_templates` | Tin A: đề "Đề Logic" 4 câu, 45 phút, điểm đạt 60, `IsActive = true` |
| `technical_tests` | Bài PENDING (đơn C), IN_PROGRESS bắt đầu 5 phút trước, IN_PROGRESS bắt đầu 40 phút trước (duration 30), PASSED, FAILED, EXPIRED — tạo theo từng test |
| Permissions / Roles | Role NTD có `job:manage`; role ứng viên có `job:apply`, không có `job:manage` |

---

## 8. Acceptance Criteria (Definition of Done)

Module coi là **Done** khi:

- [ ] Toàn bộ unit test mục 3 pass (84 ca, không còn ⏳); Handler + Validator 100% line, ≥ 90% branch.
- [ ] 44 integration test mục 4 pass trên Testcontainers MySQL; mọi endpoint có happy + 401/403/404/400 tương ứng.
- [ ] `technical-test.service.spec.ts` pass (TEST-FE-001…013).
- [ ] E2E mục 6 pass 100%, gồm kiểm thử lại `BUG-TEST-01…03`.
- [ ] Không còn lỗi 🐞 mở trong Phụ lục A.
- [ ] Đáp án đúng không xuất hiện trong bất kỳ response nào dành cho ứng viên trước khi nộp bài.
- [ ] Code đã được ít nhất 1 dev khác review và approve PR.
- [ ] Không có `console.error` trên FE khi thao tác happy path.
- [ ] Các câu hỏi mở ở mục 9 đã được chốt và cập nhật test plan nếu cần.

---

## 9. Open Questions

- [ ] **README ≠ code về trạng thái**: README ghi trạng thái bài `PENDING/IN_PROGRESS/SUBMITTED/EXPIRED` và loại đề `TECHNICAL/LOGIC/LANGUAGE/CULTURE_FIT`; code dùng `PENDING/IN_PROGRESS/PASSED/FAILED/EXPIRED` và `TECHNICAL/LOGIC/ENGLISH/CODING/SYSTEM_DESIGN/TAKE_HOME`. Test plan theo code; cần cập nhật README.
- [ ] **Không đạt có tự loại đơn không?** README §4: không đạt → `REJECTED / REVIEW_REQUIRED`; code giữ nguyên trạng thái đơn (test `Submit_KhongDat_GiuTrangThaiDonVaThongBaoXemXetThem` khẳng định "không tự động loại"). Test plan theo code (an toàn hơn, NTD quyết định) — cần PO xác nhận.
- [ ] **Cho phép mời làm lại khi FAILED?** Hiện `InviteCandidateTest` reset mọi bài (kể cả PASSED/FAILED) về PENDING mà không lưu lịch sử điểm cũ. Cần chốt: cấm mời lại, cho phép nhưng lưu lịch sử, hay giữ như hiện tại.
- [ ] **GenerateAiQuestions yêu cầu gói PRO**: xác nhận đây là hạn mức mong muốn (dùng chung cờ `AiScreening` với "AI sàng lọc ứng viên"). `ExceptionHandlingMiddleware` luôn trả `error.code = FORBIDDEN` cho `ForbiddenException`, làm mất mã `PLAN_AI_NOT_INCLUDED` — FE không phân biệt được "thiếu gói" với "không có quyền" (vấn đề hạ tầng, module INTG).
- [ ] **Nộp đạt khi đơn đã ở trạng thái cuối**: `SubmitTest` luôn gán `SHORTLISTED` khi đạt, kể cả khi đơn đã `WITHDRAWN`/`REJECTED`/`OFFER`/`HIRED` (đơn bị kéo lùi). Tương tự `InviteCandidateTest` không kiểm tra trạng thái đơn. Đề xuất: chỉ chuyển SHORTLISTED khi đơn đang ở `APPLIED`/`SCREENING`; không cho mời khi đơn đã đóng. Cần chốt trước khi thêm test case (có thể thành BUG mới).
- [ ] **Lưu đề cho đề đang tắt**: `SaveAssessmentTemplate` tìm đề theo `JobId` không xét `IsActive` và không bật lại → lưu thành công nhưng `GetTemplate`/`Invite` vẫn coi như không có đề. Cần chốt: lưu thì bật lại, hay có API bật/tắt riêng.
- [ ] **Độ dài Title**: cột `title` (template và bài) `varchar(255)` nhưng validator không giới hạn độ dài → tiêu đề > 255 ký tự sẽ lỗi 500 trên MySQL. Đề xuất thêm `MaximumLength(255)` vào validator.
- [ ] **Không kiểm tra hợp lệ câu hỏi**: validator không kiểm tra `CorrectOptionIndex` nằm trong `Options`, `Options` ≥ 2, `Id` câu hỏi không trùng. Câu có `Id` trùng sẽ chấm sai.
- [ ] **FE**: `inviteCandidateTest(applicationId, testId)` gửi `testId` mà backend bỏ qua; `inviteCandidateTest`/`getTestDetail` không bóc lớp bọc trong khi các method khác có — cần thống nhất (hoặc xoá method trùng).
- [ ] **Admin bắt đầu/nộp bài thay ứng viên**: `StartTest`/`SubmitTest` cho phép Admin — có chủ đích (hỗ trợ) hay nên chỉ cho xem?
- [ ] Nợ kỹ thuật: các khối `catch { }` rỗng khi đọc JSON (Invite, Submit, các Query) và dùng `DateTime.Now` thay vì `IDateTimeProvider` (khó test thời gian chính xác) — theo dõi ở module INTG.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `TechnicalTestsController` (9) có ít nhất 1 happy + 2 error integration test
- [x] Mọi Handler/Validator của module có unit test
- [x] Mọi Business Rule ở mục 2.1 có ít nhất 1 test verify (unit)
- [x] Mọi chuyển trạng thái bài (PENDING→IN_PROGRESS→PASSED/FAILED/EXPIRED, reset về PENDING) có unit test
- [ ] Service FE có spec
- [ ] Manual E2E checklist cover hết luồng chính
- [x] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-TEST-01` | Cao | `TechnicalTests/Queries/GetAssessmentTemplateByJob/GetAssessmentTemplateByJobQuery.cs:277`, `TechnicalTests/Queries/GetTestsByJob/GetTestsByJobQuery.cs:551` | NTD công ty khác (có `job:manage`) gọi `GET template/{jobId}` → xem được đề kèm đáp án; gọi `GET by-job/{jobId}` → xem tên, email, điểm ứng viên công ty khác | Kiểm tra `IsCompanyRecruiterAsync`; không thuộc công ty → `404 JOB_NOT_FOUND` (đã sửa) | `TEST-UT-062`, `TEST-UT-063`, `TEST-UT-081`, `TEST-UT-082`, `TEST-IT-010`, `TEST-IT-042`, `TEST-E2E-08` | Đã sửa |
| `BUG-TEST-02` | Cao | `TechnicalTests/Commands/SubmitTest/SubmitTestCommand.cs:92-106` | (a) Câu không gửi lên được coi là chọn phương án A (0) → câu có đáp án A được điểm dù bỏ trống; (b) gửi trùng `QuestionId` → `ToDictionary` ném `ArgumentException` → 500 | Câu không gửi = -1 (bỏ trống); nhóm theo `QuestionId`, lấy đáp án cuối (đã sửa) | `TEST-UT-054`, `TEST-UT-055`, `TEST-UT-056`, `TEST-IT-036`, `TEST-E2E-09` | Đã sửa |
| `BUG-TEST-03` | Cao | `TechnicalTests/Commands/SubmitTest/SubmitTestCommand.cs:55-72` | Nộp bài khi chưa gọi start (không giới hạn thời gian), khi bài đã EXPIRED, hoặc quá giờ vẫn được chấm và tự chuyển SHORTLISTED | Chặn: chưa bắt đầu → `400 TEST_NOT_STARTED`; EXPIRED hoặc quá `Duration` + 2 phút → chuyển EXPIRED, `400 TEST_TIME_EXPIRED`, không chấm (đã sửa) | `TEST-UT-049`, `TEST-UT-050`, `TEST-UT-051`, `TEST-UT-052`, `TEST-UT-053`, `TEST-IT-032`, `TEST-IT-034`, `TEST-E2E-10` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `TEST-UT-011`…`015`, `TEST-UT-064`…`067` | `TEST-IT-001`, `TEST-IT-002`, `TEST-IT-008`, `TEST-IT-009` | `TEST-E2E-01` |
| [BR-02] | `TEST-UT-016`…`018` | `TEST-IT-006` | `TEST-E2E-01` |
| [BR-03] | `TEST-UT-001`, `002`, `007`, `009`, `010`, `061`…`063`, `080`…`082` | `TEST-IT-003`…`005`, `007`, `010`…`012`, `015`, `016`, `020`, `042`…`044` | `TEST-E2E-02`, `TEST-E2E-08` |
| [BR-04] | `TEST-UT-003`…`006`, `008` | `TEST-IT-013`, `TEST-IT-014` | `TEST-E2E-02` |
| [BR-05] | `TEST-UT-019`…`027`, `029`, `030` | `TEST-IT-017`…`019` | `TEST-E2E-03`, `TEST-E2E-11`, `TEST-E2E-12` |
| [BR-06] | `TEST-UT-021`, `TEST-UT-028` | `TEST-IT-017` | `TEST-E2E-03` |
| [BR-07] | `TEST-UT-031`, `032`, `039`, `040`, `041`, `068`, `069`, `072` | `TEST-IT-023`, `024`, `029`, `035` | `TEST-E2E-07` |
| [BR-08] | `TEST-UT-070`, `071`, `072` | `TEST-IT-022` | `TEST-E2E-07` |
| [BR-09] | `TEST-UT-033`…`038` | `TEST-IT-026`…`028` | `TEST-E2E-04`, `TEST-E2E-06` |
| [BR-10] | `TEST-UT-042`, `049`…`053`, `057` | `TEST-IT-032`…`034` | `TEST-E2E-06`, `TEST-E2E-10` |
| [BR-11] | `TEST-UT-043`, `045`, `047`, `054`…`056`, `059`, `060`, `079` | `TEST-IT-030`, `TEST-IT-036` | `TEST-E2E-04`, `TEST-E2E-09` |
| [BR-12] | `TEST-UT-044`…`046`, `048`, `058` | `TEST-IT-030`, `TEST-IT-031` | `TEST-E2E-04`, `TEST-E2E-05` |
| [BR-13] | `TEST-UT-073`…`079` | `TEST-IT-037`…`040` | `TEST-E2E-04` |
| [BR-14] | `TEST-UT-083`, `TEST-UT-084` | `TEST-IT-041` | `TEST-E2E-04` |
