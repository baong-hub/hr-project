# Quy chuẩn viết `05-test-plan.md` cho dự án HR Portal (bắt buộc tuân theo)

Mục đích: mỗi module có MỘT file `.docs/modules/<module>/05-test-plan.md` mô tả ĐẦY ĐỦ bộ test case đích
(target) của module — gồm cả test đã có lẫn test chưa viết, và cả các ca mà code hiện đang sai.
Sau này dev chỉ việc viết test/sửa code theo tài liệu, KHÔNG phải sửa nội dung test case; việc duy nhất
khi hoàn thành là đổi ký hiệu trạng thái ⏳/🐞 → ✅.

## Nguồn sự thật
- Hành vi đúng = code hiện tại (src/) + quy tắc nghiệp vụ trong `01-feature-spec.md` / `03-api-contract.md`
  của module (nếu có). Khi code và tài liệu 01/03 mâu thuẫn: test case theo hành vi ĐÚNG về nghiệp vụ/bảo mật;
  ghi mâu thuẫn vào mục 9 (Open Questions).
- Các tài liệu 05 cũ hiện có nhiều chỗ SAI so với code (ví dụ trạng thái SUBMITTED/REVIEWING/ACCEPTED,
  mock IApplicationRepository/IJobRepository/IMailService không tồn tại). VIẾT LẠI TOÀN BỘ file, không chắp vá.
  Code thật dùng `IApplicationDbContext` (EF Core InMemory trong unit test), `IEmailService`,
  `INotificationSender`, `ICurrentUserService`, `IDateTimeProvider`...
- Ngôn ngữ: tiếng Việt có dấu. Tên test method: giữ nguyên tên thật nếu đã có; tên đề xuất mới theo quy ước
  `PhuongThuc_DieuKien_KetQua` (tiếng Việt KHÔNG dấu, giống test hiện có, ví dụ `Submit_BaiChuaBatDau_NemBadRequestVaKhongChamDiem`).

## Bắt buộc kiểm chứng (không được bịa)
- Mỗi ca ✅ phải trỏ tới test THẬT: grep tên method trong `backend/tests/HR.UnitTests/**`,
  `backend/tests/HR.IntegrationTests/**`, `frontend/src/**/*.spec.ts`. Ghi `File::Method` (đường dẫn tương đối
  từ `backend/tests/` hoặc `frontend/src/`). Với [Theory] ghi tên method một lần, liệt kê các InlineData chính
  trong cột kịch bản.
- Mã lỗi (`error.code`), HTTP status, permission (`[RequirePermission("...")]`), route lấy từ code thật
  (Controller trong `backend/src/HR.API/Controllers`, exception trong handler, `ExceptionHandlingMiddleware`).
- Không chạy `dotnet build`/`dotnet test`/`npm` (agent khác đang làm việc song song). Chỉ đọc file và grep.
- Độ phủ hiện tại: đo theo hướng dẫn trong `.docs/TESTING.md` (coverlet + reportgenerator). Số liệu tại 2026-12-17: xem cuối Phụ lục G2.

## Ký hiệu trạng thái (cột "TT")
- ✅ Đã có test tự động và đang pass (ghi `File::Method`).
- ⏳ Chưa có test — cần viết (ghi tên method đề xuất + file đề xuất).
- 🐞 Lỗi đã biết: code hiện tại SAI, test viết theo hành vi ĐÚNG sẽ fail cho tới khi sửa code. Ghi mã `BUG-<CODE>-NN`
  và liệt kê trong mục "Lỗi đã biết" (file:dòng, kịch bản, cách sửa). Không bao giờ viết kỳ vọng theo hành vi sai.
- 🚫 Không tự động hoá được ở mức này (ví dụ cần gọi Google thật) — nêu lý do và chuyển sang mức test phù hợp/E2E.

## Mã định danh test case
`<CODE>-UT-NNN` (unit BE), `<CODE>-IT-NNN` (integration BE), `<CODE>-FE-NNN` (frontend), `<CODE>-E2E-NNN` (thủ công).
CODE = Module code ở mục 1 (ví dụ APP, AUTH, JOB, TEST...). Đánh số liên tục, không tái sử dụng.
Quy tắc nghiệp vụ: `[BR-NN]` (lấy từ 01-feature-spec nếu có; nếu module chưa có 01 thì tự định nghĩa trong mục 2.1).

## Cấu trúc file (theo `.docs/module_templates/05-test-plan.template.md`, giữ đúng thứ tự 10 mục)

```
# 05 — Test Plan: <Tên module>

> **Purpose**: ...  **Owner**: Dev + QA  **Prerequisites**: ... (nếu module chưa có 01–04 thì ghi rõ "Chưa có; test plan này là nguồn đặc tả hành vi")
> **Phạm vi code**: liệt kê thư mục src/HR.Application/<...>, Controller, service FE liên quan.

## 1. Meta  (bảng: Module code | Version 2.0 | Status: In Review | Author: Team IT | Last updated: 2026-12-17)

## 2. Test scope & strategy
  bảng loại test như template (Unit BE / Integration BE / Unit FE / E2E).
  Coverage target: Handler + Validator 100% line, ≥ 90% branch (trừ nhánh không thể xảy ra phải liệt kê lý do).
  Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400/409 tuỳ endpoint).
  ### 2.1 Quy tắc nghiệp vụ được kiểm thử — bảng | BR | Mô tả | Nguồn (01-spec hoặc file:dòng code) |
  ### 2.2 Độ phủ hiện tại — bảng | Lớp | Line % | Ghi chú | (lấy từ report) và 1 câu tóm tắt khoảng trống.

## 3. Unit Tests (Backend)
  ### 3.x `<TenHandler>` (mỗi handler/validator/helper của module một mục)
  **File**: `HR.UnitTests/<...>.cs`   **Phụ thuộc mock**: ...
  | ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
  Bao phủ: happy path, mọi nhánh lỗi/ném exception (ghi rõ loại exception + error code), phân quyền
  (chủ sở hữu / công ty khác / admin / chưa đăng nhập), giá trị mặc định, biên (Theory), side-effect
  (notification/email/cache/log được gọi hay không), dữ liệu bị lọc (DeletedAt, IsActive, phạm vi dữ liệu).
  Validator: mỗi rule ít nhất 1 ca sai + ca biên + ca hợp lệ.

## 4. Integration Tests (Backend)
  **Setup**: WebApplicationFactory + Testcontainers MySQL (thư mục `backend/tests/HR.IntegrationTests/...`).
  ### 4.x `<METHOD> /api/v1/<route>` — permission `<perm>` (MỖI endpoint của Controller module một mục, kể cả endpoint chưa có test)
  | ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |

## 5. Frontend Tests
  ### 5.x `<service>.ts` (service FE của module, trong frontend/src/app/core/services) — mỗi method public 1 dòng
  | ID | Method | Test case | Kỳ vọng | TT |
  (8 service đã có spec: applications, auth, companies, cvs, jobs, notification, report, saved-job → ✅ cho case có thật)
  Guard/component quan trọng của module (nếu có) → ⏳.

## 6. End-to-End (Manual) Test Checklist
  Mỗi luồng: `### <CODE>-E2E-NN <Tên luồng> [US/BR]` + checklist `- [ ]` các bước + **Kỳ vọng** rõ ràng,
  có tài khoản/dữ liệu cụ thể. Bao gồm happy path, lỗi nghiệp vụ, phân quyền, và kiểm thử lại các BUG.

## 7. Test Data Seed  (bảng Entity | Record) — dữ liệu tối thiểu cho integration + E2E.

## 8. Acceptance Criteria (Definition of Done) — checklist như template, áp cho module.

## 9. Open Questions — mâu thuẫn spec/code, quyết định thiết kế cần chốt.

## 10. Checklist hoàn thành — như template.

## Phụ lục A. Lỗi đã biết
  | Mã | Mức độ (Cao/TB/Thấp) | Vị trí (file:dòng) | Kịch bản | Hành vi đúng / Cách sửa | Test case liên quan |

## Phụ lục B. Truy vết BR → Test case
  | BR | Unit | Integration | E2E |
```

## Lưu ý kỹ thuật đã biết (để mô tả kỳ vọng cho đúng)
- `ApplicationDbContext.SaveChangesAsync` ghi đè `UpdatedAt = DateTime.Now` (và `CreatedAt` nếu default), và ép
  `IsActive = true` cho entity mới thêm (ApplicationDbContext.cs ~170).
- Unit test dùng EF Core InMemory: `Include` navigation bắt buộc hoạt động như inner join.
- `Candidate.Id == User.Id`. `Employer` có Id riêng + UserId + CompanyId; `Job.EmployerId` → Employer.Id.
- Exception → HTTP: NotFoundException 404, ForbiddenException 403, BadRequestException 400, ConflictException 409,
  ValidationException 400 (`VALIDATION_FAILED` hoặc theo middleware — kiểm tra ExceptionHandlingMiddleware).

## Đầu ra cuối cùng của agent (báo cáo ngắn)
- Danh sách file đã tạo/ghi đè.
- Mỗi module: số test case theo loại và theo trạng thái (✅/⏳/🐞/🚫), số BUG.
- Điểm cần người quyết định (nếu có).

---

# Phụ lục G1. Phạm vi từng file test plan (module tài liệu → code)

| Thư mục `.docs/modules/` | Code | Phạm vi code (backend/src/HR.Application, Controller, FE service) |
|---|---|---|
| authentication | AUTH | `Auth/**` (Login, Logout, RefreshToken, RegisterCandidate/Employer, GoogleLogin, ForgotPassword, ResetPasswordWithToken, VerifyEmail, ResendVerificationEmail, GetCurrentUserInfo, GetAuthorizedMenus, Sessions), `Profile/**`; `AuthController`, `ProfileController`; FE auth.service, profile.service, realtime-auth.service, route guard |
| users | USER | `Users/**` (CRUD, khoá/mở, avatar, ExportUserData, AnonymizeUser); `UsersController`; FE user.service |
| rbac_permissions | RBAC | `UserRoles/**`, helper phân quyền (RbacChangeHelper, RolePermissionHelper), `[RequirePermission]`, `CurrentUserService` (IsAdmin, DataScope ALL/SITE/DEPARTMENT_TREE/DEPARTMENT/OWN); `RolesController`, `PermissionsController`, `DepartmentsController`; FE user-role.service |
| user_settings | SET | `UserSettings/**` (theme, ngôn ngữ, cột bảng, SystemConfigs, mã hoá bí mật, IntegrationSettings); `UserSettingsController` |
| jobs | JOB | `Jobs/**` (Create/Update/Delete, ChangeJobStatus, ModerateJob, PromoteJob, GetJobs, GetJobById, GetJobFacets, GetFraudModerationDashboard, cache invalidation); `JobsController`; FE jobs.service, moderation.service |
| saved_jobs | SAVE | `SavedJobs/**`; `SavedJobsController`; FE saved-job.service |
| master_data | MD | `Sites/**`, danh mục hành chính/ngành nghề; `MasterDataController`, `MetaController`, `SitesController`, `SitemapController`; FE master-data.service, meta.service |
| articles | ART | `Articles/**`; `ArticlesController` (GET AllowAnonymous, POST/PUT/DELETE `article:manage`); FE articles.service |
| applications | APP | `Applications/**` (Submit, Withdraw, ChangeStatus, EvaluateApplicationAi, GetApplications, GetApplicationById, match score, timeline); `ApplicationsController`; FE applications.service. Trạng thái thật: APPLIED, SCREENING, SHORTLISTED, INTERVIEW, OFFER, HIRED, REJECTED, WITHDRAWN |
| interviews | INT | `Interviews/**`; `InterviewsController`; FE interviews.service |
| job_offers | OFFER | `JobOffers/**`; `JobOffersController`; FE job-offer.service |
| technical_tests | TEST | `TechnicalTests/**`; `TechnicalTestsController` (chưa có integration test); FE technical-test.service, trang CandidateAssessmentPage.tsx |
| companies | COMP | `Companies/**` (UpdateCompany, VerifyCompany, FollowCompany, GetCompanies, GetCompanyById, Team Add/Remove/GetMyRecruiterTeam); `CompaniesController`; FE companies.service |
| cv_profiles | CV | `Cvs/**` (UploadCv, DeleteCv, SetDefaultCv, UpdateProfile, InviteCandidateToJob, GetCandidateCvs, GetMyCandidateProfile, SearchCandidates), `Common/Helpers/PdfFileValidator`; `CandidatesController`; FE cvs.service |
| subscriptions | SUB | `Subscriptions/**`, `SubscriptionLimitHelper`, `HR.Domain/Rules/SubscriptionPlanCatalog`; `SubscriptionsController`; FE subscription.service |
| contact | CONT | `Contact/**`; `ContactController` |
| reports | RPT | `Reports/**`, `Dashboard/**`, `SalaryInsights/**`; `ReportsController`, `DashboardController`, `SalaryInsightsController`; FE report.service, salary-insights.service |
| log_activities | LOG | `LogActivities/**`, ActivityLog behavior; `LogActivitiesController`; FE logActivity.service |
| violation_reports | VIO | `ViolationReports/**`, `Infrastructure/Persistence/Configurations/ViolationReportConfiguration.cs`; `ViolationReportsController` |
| notifications | NOTI | `Notifications/**`, INotificationSender + SignalR hub, EmailService; `NotificationsController`; FE notification.service, signalr.service |
| messages | MSG | `MessagesController` (truy cập DbContext trực tiếp — vi phạm Clean Architecture) |
| integrations | INTG | `AiController` + IAiService (Gemini), `ZaloController`, Hangfire background jobs, `/health/ready`, FE ai.service; mục "Hạ tầng dùng chung": SaveChangesAsync, pipeline behaviors (Validation, Logging, ActivityLog, JobCacheInvalidation), ExceptionHandlingMiddleware, EncryptionService |

Các thư mục job_offers, master_data, messages, rbac_permissions, technical_tests chỉ có README.md: đọc README làm nguồn BR.
Các thư mục users, user_settings, articles, subscriptions, contact, log_activities, violation_reports, integrations: tạo mới.

# Phụ lục G2. Lỗi đã biết theo module (ghi vào Phụ lục A của từng test plan)

Ký hiệu: 🐞 = chưa sửa (test case viết theo hành vi đúng); ✅ = đã sửa kèm test.

**AUTH**
- ✅ GoogleLogin không kiểm tra audience/issuer (GoogleLoginCommand.cs, `IGoogleTokenValidator`) — đã sửa kèm test `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs`.
- ✅ Chiếm tài khoản đăng ký trước (GoogleLoginCommand.cs) — đã sửa kèm test `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs`.
- ✅ Token reset/verify có ExpiresAt = null được coi là còn hạn vĩnh viễn (ResetPasswordWithTokenCommand.cs ~50, VerifyEmailCommand.cs ~30). Nên lưu hash token. — đã sửa kèm unit test + integration test (BUG-AUTH-03 (kèm lưu token dạng SHA-256)).
- 🐞 Lộ email tồn tại qua thời gian phản hồi (ForgotPassword, ResendVerification gửi mail đồng bộ) — ca E2E/perf.
- ✅ GetAuthorizedMenus (~65) dùng RoleId chính khi role đã tắt — đã sửa kèm test (BUG-AUTH-05). 🐞 Menu IsActive=false không bị lọc (~27-31) vẫn mở (BUG-AUTH-06, mức Thấp).
- ✅ RevokeSession/RevokeAllUserSessions không kiểm tra cấp vai trò; thu hồi lại phiên đã thu hồi ghi đè RevokedAt/RevokedBy — đã sửa kèm test `HR.UnitTests/Authentication/SessionsCoverageTests.cs`.
- ✅ RefreshToken (~36) không phát hiện dùng lại token đã xoay (thu hồi toàn bộ phiên và token) — đã sửa kèm test `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs`.
- ✅ LoginHandler (~39) không lọc DeletedAt. — đã sửa kèm unit test + integration test (BUG-AUTH-10 (Login, Refresh, /auth/me)).

**USER**
- ✅ AnonymizeUser sót dữ liệu cá nhân (Username, Phone, Address, token, GoogleId…) — đã sửa, test `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs`.
- ✅ File đã upload (CV, avatar) không bị xoá khỏi đĩa khi ẩn danh hoá. — đã sửa kèm unit test + integration test (BUG-USER-02 (đăng ký thêm IStorageService vào DI)).
- Open Question: tài khoản đã ẩn danh trước bản sửa vẫn còn dữ liệu cũ (cần script migrate).

**RBAC / hạ tầng**
- ✅ `ApplicationDbContext.SaveChangesAsync` (~170-173) ép IsActive=true cho mọi entity mới. — đã sửa kèm unit test + integration test (BUG-INTG-01 / BUG-RBAC-01).

**SET**
- ✅ UpdateTheme trả Language = null — đã sửa, test `HR.UnitTests/UserSettings/UserPreferenceHandlersTests.cs`.
- Ghi chú: UpdatedAt không theo IDateTimeProvider vì DbContext ghi đè; `UserSavedFilterDto` là code chết.

**JOB**
- ✅ Lách kiểm duyệt (Jobs/CommandHandlers.cs, ChangeJobStatusHandler.cs) (gồm cả hồi quy: Admin xuất bản qua PATCH status phải ghi `ModerationStatus = APPROVED`) — đã sửa kèm test `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs`.
- ✅ ChangeJobStatusValidator (~16) bắt buộc Note khi REJECTED nhưng handler không lưu (ModerationNotes, ModeratedAt). — đã sửa kèm unit test + integration test (BUG-JOB-02).
- ✅ Lương âm qua validator (UpdateJobValidator ~31, CreateJobValidator ~27): SalaryFrom=-5, SalaryTo=null phải lỗi. — đã sửa kèm unit test + integration test (BUG-JOB-03).
- ✅ PromoteJob PackageType không xác định rơi vào gói COMBO_VIP_30_DAYS → phải 400. — đã sửa kèm unit test + integration test (BUG-JOB-04 (400 INVALID_PACKAGE_TYPE)).
- ✅ GetJobsQueryHandler (~38) nhận diện Admin bằng `ICurrentUserService.IsAdmin` — đã sửa kèm test `HR.UnitTests/Jobs/JobQueriesCoverageTests.cs`.
- 🐞 GetFraudModerationDashboard (~105) ReporterName rỗng khi Candidate.FullName = "".

**APP**
- ✅ Nộp đơn trùng đồng thời trả 500 thay vì 409. — đã sửa kèm unit test + integration test (BUG-APP-01).

**TEST** (đã sửa kèm test, `HR.UnitTests/TechnicalTests/**`)
- ✅ GetAssessmentTemplateByJob / GetTestsByJob: NTD công ty khác xem được đề kèm đáp án / danh sách ứng viên → nay 404.
- ✅ SubmitTest: câu không gửi = bỏ trống (-1); gửi trùng QuestionId lấy đáp án cuối (trước 500).
- ✅ SubmitTest: chặn bài chưa bắt đầu (TEST_NOT_STARTED), đã EXPIRED hoặc quá giờ + 2 phút (TEST_TIME_EXPIRED).
- Open Question: cho phép mời làm lại khi FAILED? GenerateAiQuestions yêu cầu gói PRO.

**COMP**
- ✅ VerifyCompany (~40-46): công ty VERIFIED đổi mã số thuế → PENDING_VERIFICATION nhưng IsVerified vẫn true. — đã sửa kèm unit test + integration test (BUG-COMP-01).
- ✅ VerifyCompany: action không hợp lệ ("FOO") vẫn lưu và trả thành công → phải 400. — đã sửa kèm unit test + integration test (BUG-COMP-02).
- Open Question: UpdateCompany (~53)/VerifyCompany REQUEST cho cả RECRUITER, trong khi quản lý team chỉ OWNER/HR_MANAGER.

**CV**
- ✅ UpdateProfileHandler (~69-105): Skills trùng tên ("Java, java") → 500; phải khử trùng. — đã sửa kèm unit test + integration test (BUG-CV-01).
- Ghi chú: UploadCvHandler ghi cứng `<cwd>/wwwroot/uploads/cvs`; PdfFileValidator 80.5%.

**SUB**
- ✅ HandlePaymentWebhook chống trùng theo OrderId qua bảng `payment_transactions` (unique index), `CreateCheckout` sinh mã đơn duy nhất — đã sửa kèm test `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs`.
- ✅ GetCurrentSubscription (~41): công ty bị ẩn → mỗi lần gọi sinh thêm gói FREE. — đã sửa kèm unit test + integration test (BUG-SUB-02).
- 🐞 CreateCheckoutValidator cho 1–36 tháng nhưng handler cắt 24 không báo.

**RPT**
- ✅ Dashboard/QueryHandlers.cs ~61: `employer?.CompanyId ?? 1` → Admin thấy số liệu công ty #1. — đã sửa kèm unit test + integration test (BUG-RPT-01).
- ✅ Dashboard/QueryHandlers.cs ~24: nhận diện Admin không dùng `IsAdmin`. — đã sửa kèm unit test + integration test (BUG-RPT-02).
- 🐞 GetSalaryInsightsQuery.cs ~45: "java" khớp "javascript".

**LOG**
- ✅ GetUserPresenceTimelineQuery.cs ~148: phiên không LogoutTime ở ngày đã qua tính duration tới DateTime.Now. — đã sửa kèm unit test + integration test (BUG-LOG-01).
- Open Question: code chết GetLogActivitiesReportQuery.cs ~77-79, ~151-164 (handler 95.5%).

**VIO**
- ✅ CreateViolationReportCommand.cs chặn người không phải ứng viên bằng `403 VIOLATION_REPORT_CANDIDATE_ONLY` — đã sửa kèm test `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs`.
- ✅ Cột reason/resolution mở rộng lên varchar(255)/varchar(1000) (migration) và thêm `ResolveViolationReportValidator` — đã sửa kèm test `HR.UnitTests/ViolationReports/ViolationReportsCoverageTests.cs`.
- 🐞 GetViolationReports: không fallback tên khi FullName = "".

**MSG**
- ✅ BUG-MSG-01: "Shortlist & Chat" (MessagesController) kéo đơn HIRED/REJECTED/WITHDRAWN/INTERVIEW/OFFER về SHORTLISTED — đã sửa kèm test `HR.UnitTests/Messages/MessagesControllerTests.cs`, `HR.IntegrationTests/Messages/MessagesControllerIntegrationTests.cs`; frontend chỉ hiện nút ở cột APPLIED/SCREENING.
- ✅ BUG-MSG-02: hội thoại từ đơn luôn gắn employer đầu tiên của công ty. — đã sửa kèm unit test + integration test (BUG-MSG-02).
- ✅ BUG-MSG-03: `get-or-create-direct` chấp nhận User không phải ứng viên. — đã sửa kèm unit test + integration test (BUG-MSG-03).
- ✅ Đã sửa thêm (không có dòng riêng ở trên): BUG-OFFER-03 (phụ cấp âm, lương mong muốn ≤ 0), BUG-MD-01 (validate Type/Code/Name), BUG-NOTI-02 (mã hoá HTML dữ liệu trong email), BUG-NOTI-03 (liên kết email lấy `Frontend:BaseUrl`).

**INTG / nợ kỹ thuật (Open Questions, không phải test case)**: 22 khối `catch {}` rỗng; ~179 chỗ dùng DateTime.Now thay vì IDateTimeProvider.

**Lớp còn dưới 100% line (unit + integration)**: GoogleLoginCommandHandler 16%, PdfFileValidator 80.5%, CancelInterviewCommandHandler 88%, CreateJobOfferCommandHandler 80.8%, GetLogActivitiesReportQueryHandler 95.5%, GetSavedJobsHandler 96.5%, UpdateUserCommandHandler 98.6%.
