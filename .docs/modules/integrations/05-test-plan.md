# 05 — Test Plan: Tích hợp & Hạ tầng dùng chung (Integrations)

> **Purpose**: Đặc tả đích toàn bộ test case của các tích hợp bên ngoài (AI Gemini, Zalo ZNS), tác vụ nền định kỳ, health check và phần hạ tầng dùng chung mà mọi module dựa vào (audit `SaveChangesAsync`, pipeline behavior MediatR, ánh xạ lỗi HTTP, mã hoá). Dev chỉ viết test/sửa code theo tài liệu; khi xong đổi ký hiệu TT.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có bộ 01–04 riêng cho module này. Test plan này là nguồn đặc tả hành vi (BR định nghĩa ở mục 2.1). Quy ước mã lỗi chung: `.docs/TESTING.md`.
> **Phạm vi code**:
> - AI: `backend/src/HR.API/Controllers/AiController.cs`, `backend/src/HR.Infrastructure/Services/GeminiAiService.cs` (`IAiService`), `HR.Application/Common/Helpers/SubscriptionLimitHelper.cs` (`EnsureAiScreeningAsync`); FE `frontend/src/app/core/services/ai.service.ts`, `shared/ui/AiChatWidget/AiChatWidget.tsx`, `features/jobs/components/AiJobFitModal.tsx`, `features/applications/components/{AiMatchModal,AiQuestionsModal,RankingModal}.tsx`.
> - Zalo: `HR.API/Controllers/ZaloController.cs`, `HR.Infrastructure/Services/ZaloZnsService.cs`; FE `moderation.service.ts` (`getZaloStatus`, `testSendZns`).
> - Tác vụ nền: `HR.Infrastructure/Services/HRBackgroundWorkerService.cs` (thay thế Hangfire, đăng ký tại `HR.Infrastructure/DependencyInjection.cs:139`), `JobExpiryService`, `InterviewReminderService`.
> - Health: `HR.API/Services/DatabaseHealthCheck.cs`, `HR.API/Program.cs:150-154, 212-217`.
> - Hạ tầng dùng chung: `HR.Infrastructure/Persistence/ApplicationDbContext.cs` (`SaveChangesAsync`), `HR.Application/Common/Behaviors/{ValidationBehavior,LoggingBehavior,JobCacheInvalidationBehavior}.cs` (`ActivityLogBehavior` đặc tả ở `log_activities/05-test-plan.md`), `HR.API/Middleware/ExceptionHandlingMiddleware.cs`, `HR.Infrastructure/Security/EncryptionService.cs`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `INTG` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | `GeminiAiService` (giả lập `HttpMessageHandler`, `IIntegrationSettings`, DbContext InMemory), `ZaloZnsService`, các bước của `HRBackgroundWorkerService`, `DatabaseHealthCheck`, `SaveChangesAsync`, 3 pipeline behavior, `ExceptionHandlingMiddleware` (`DefaultHttpContext`), `EncryptionService` | xUnit + FluentAssertions + NSubstitute | ✅ |
| Integration (BE) | 6 endpoint `/api/v1/ai/*`, 2 endpoint `/api/v1/zalo/*`, `/health`, `/health/ready`; ánh xạ lỗi MySQL (trùng khoá, khoá ngoại) trên DB thật | xUnit + `HrApiFactory` + Testcontainers MySQL (không cấu hình Gemini key → chạy engine dự phòng; Zalo ở chế độ giả lập) | ✅ |
| Unit (FE) | `ai.service.ts`, phần Zalo của `moderation.service.ts` | Vitest | ✅ |
| Component (FE) | `AiChatWidget`, `AiJobFitModal`, `RankingModal`/`AiQuestionsModal` | Vitest + React Testing Library | 🟡 |
| E2E | Luồng AI của ứng viên/NTD, cấu hình Zalo, health check, tác vụ nền | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: 100% line, ≥ 90% branch (module này chủ yếu là service/controller: áp cùng mức cho `GeminiAiService` phần gọi API/retry, `ZaloZnsService`, các bước worker, `DatabaseHealthCheck`, 3 behavior, `ExceptionHandlingMiddleware`).
- Integration: mỗi endpoint ≥ 1 happy + 2 error path (401/403/404/400).
- Không gọi Gemini/Zalo thật trong test tự động: mọi lời gọi HTTP ra ngoài phải đi qua handler giả lập.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Mọi endpoint AI yêu cầu đăng nhập (401 nếu chưa). `generate-jd`, `generate-interview-questions`, `rank-candidates` yêu cầu thêm `job:manage` (thiếu → 403). | `AiController.cs` (`[Authorize]`, `[RequirePermission]`) |
| [BR-02] | Truy cập dữ liệu qua AI: ứng viên chỉ phân tích chính mình; phân tích ứng viên khác chỉ khi người gọi sở hữu tin **và** ứng viên đã nộp vào tin đó. Sinh câu hỏi phỏng vấn/xếp hạng chỉ trên tin của công ty mình; câu hỏi phỏng vấn chỉ cho ứng viên đã nộp vào tin đó. Vi phạm → 404 (không lộ sự tồn tại). Admin bỏ qua kiểm tra sở hữu. | `AiController.cs:29-35, 69-83, 122-134, 152-162` |
| [BR-03] | Sinh câu hỏi phỏng vấn và xếp hạng ứng viên chỉ dành cho gói có `AiScreening` (PRO trở lên); gói khác → 403 `FORBIDDEN`. Admin bỏ qua. | `AiController.cs:20-26`, `SubscriptionLimitHelper.EnsureAiScreeningAsync` |
| [BR-04] | Kiểm tra đầu vào AI: tiêu đề rỗng → 400 `INVALID_TITLE`; tin nhắn rỗng → 400 `INVALID_MESSAGE`; `JobId ≤ 0` → 400 `INVALID_JOB_ID`; `limit` của gợi ý việc làm được giới hạn (đề xuất 1..50, xem mục 9). | `AiController.cs:96, 111, 128, 142, 158` |
| [BR-05] | Khả năng chịu lỗi của Gemini: không có API key → dùng engine dự phòng nội bộ; lần lượt thử `GeminiModel` → `GeminiFallbackModel` → `gemini-flash-lite-latest` (không trùng) khi gặp 404/429/≥500, phản hồi rỗng, lỗi mạng hoặc quá thời gian 30 giây; dừng ngay khi 400/401/403; huỷ từ phía người gọi được ném lại. Lỗi nhà cung cấp AI không bao giờ thành 500 với người dùng. API key không được ghi ra log. | `GeminiAiService.cs` (`CallGeminiApiAsync`, `CallGeminiModelAsync`) |
| [BR-06] | Zalo ZNS: chỉ người có `system:config` xem trạng thái/gửi thử. Dịch vụ tắt → kết quả `DISABLED`; chế độ giả lập hoặc access token rỗng/chứa `sandbox` → gửi giả lập (`ZNS_SIM_…`); số điện thoại chuẩn hoá về dạng `84…`, số không hợp lệ → kết quả lỗi 400; lỗi khi gọi Zalo thật được bắt và trả kết quả lỗi, không ném exception. | `ZaloController.cs`, `ZaloZnsService.cs:93-267` |
| [BR-07] | Tác vụ nền chạy mỗi 15 phút, mỗi bước trong scope + try/catch riêng (lỗi một bước không chặn bước khác): đóng tin hết hạn; gói dịch vụ có `EndDate < hôm nay` (khác FREE, chưa xoá) hạ về FREE với hạn mức của gói FREE; xoá refresh token đã thu hồi hoặc hết hạn quá 7 ngày; xoá token đặt lại mật khẩu đã hết hạn; nhắc lịch phỏng vấn; dọn log cũ mỗi ngày một lần. | `HRBackgroundWorkerService.cs:40-135` |
| [BR-08] | `/health` (liveness) không kiểm tra DB, luôn 200 khi tiến trình sống; `/health/ready` kiểm tra kết nối MySQL, mất kết nối → 503 `Unhealthy`. Cả hai không yêu cầu đăng nhập. Khởi động: migrate/seed lỗi → tiến trình dừng (exit code 1) thay vì chạy với schema hỏng. | `Program.cs:150-154, 212-217`, `DatabaseHealthCheck.cs` |
| [BR-09] | `SaveChangesAsync`: bản ghi mới được gán `CreatedAt` (nếu chưa có) và `UpdatedAt`; bản ghi sửa được cập nhật `UpdatedAt`; giá trị `IsActive` do nghiệp vụ gán tường minh (kể cả `false`) phải được giữ nguyên. | `ApplicationDbContext.cs:150-180` |
| [BR-10] | Pipeline MediatR: `ValidationBehavior` chạy mọi validator trước handler, có lỗi → `ValidationException` (handler không chạy); `LoggingBehavior` không làm đổi kết quả và **không ghi dữ liệu nhạy cảm** (mật khẩu, token) vào log; `JobCacheInvalidationBehavior` xoá cache tin công khai sau khi một command thuộc `HR.Application.Jobs` (hoặc danh sách bổ sung) chạy thành công. | `HR.Application/Common/Behaviors/*.cs` |
| [BR-11] | Ánh xạ lỗi HTTP thống nhất (`ApiResponse` camelCase): `ValidationException` → 400 `VALIDATION_FAILED` kèm danh sách lỗi; `NotFound` → 404, `Conflict` → 409, `BadRequest` → 400, `Unauthorized` → 401 (giữ mã của exception); `ForbiddenException` → 403 `FORBIDDEN`; `UnauthorizedAccessException` → 401 `UNAUTHORIZED`; MySQL trùng khoá → 409 `DUPLICATE_ENTRY`; vướng khoá ngoại → 409 `RECORD_IN_USE`; còn lại → 500 `SERVER_ERROR` (chỉ môi trường Development mới kèm chi tiết exception/stack trace). `Accept-Language: en…` → thông điệp tiếng Anh, mặc định tiếng Việt. | `ExceptionHandlingMiddleware.cs:20-175` |
| [BR-12] | `EncryptionService`: mã hoá rồi giải mã trả lại chuỗi gốc; null/rỗng trả nguyên; chuỗi mã hoá không hợp lệ không ném lỗi mà trả lại đầu vào. | `EncryptionService.cs` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `AiController` | 0% | Chưa có integration test |
| `GeminiAiService` | 0% | 1303 dòng, chưa có test |
| `ZaloController` / `ZaloZnsService` | 0% / 0% | |
| `HRBackgroundWorkerService` | 0% | `JobExpiryService` 100%, `InterviewReminderService` 75% (test riêng) |
| `DatabaseHealthCheck` | 0% | |
| `ApplicationDbContext` | 91.6% | Nhánh `IsActive` chưa được kiểm chứng đúng hành vi |
| `ValidationBehavior` / `LoggingBehavior` / `JobCacheInvalidationBehavior` | 100% / 100% / 100% | Chỉ phủ gián tiếp qua test khác, chưa có test khẳng định hành vi |
| `ActivityLogBehavior` | 7.6% | Xem `log_activities/05-test-plan.md` |
| `ExceptionHandlingMiddleware` | 53.9% | Chưa phủ nhánh 409 MySQL, 401, Development/Production |
| `EncryptionService` | 97.8% | |
| `CurrentUserService` / `DateTimeProvider` / `UrlSigner` | 79.8% / 0% / 0% | Ngoài phạm vi test case của tài liệu này (xem mục 9) |

---

## 3. Unit Tests (Backend)

### 3.1 `GeminiAiService`

**File**: `HR.UnitTests/Integrations/GeminiAiServiceTests.cs` (đề xuất)   **Phụ thuộc mock**: `HttpMessageHandler` giả lập (đếm số lời gọi, trả mã/nội dung theo model), `IIntegrationSettings` (GeminiApiKey, GeminiModel, GeminiFallbackModel), `IApplicationDbContext` (InMemory), `ILogger` (ghi lại message)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-001` | `AnalyzeJobFit_KhongCoApiKey_DungEngineDuPhong` | `GeminiApiKey` rỗng, ứng viên và tin tồn tại | Không có lời gọi HTTP; trả kết quả khác null, `MatchScore` trong 0..100, có `Summary` | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::AnalyzeJobFit_KhongCoApiKey_DungEngineDuPhong` |
| `INTG-UT-002` | `AnalyzeJobFit_TinKhongTonTai_TraDiem50ChuaXacDinh` | JobId không có trong DB | `MatchScore = 50`, `MatchLevel = "Chưa xác định"`, không ném lỗi | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::AnalyzeJobFit_TinKhongTonTai_TraDiem50ChuaXacDinh` |
| `INTG-UT-003` | `CallGemini_ModelDauTra429_ThuModelKeTiep` | Model 1 trả 429, model 2 trả JSON hợp lệ | 2 lời gọi theo đúng thứ tự model; kết quả lấy từ model 2 | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_ModelDauTra429_ThuModelKeTiep` |
| `INTG-UT-004` | `CallGemini_Loi404Hoac5xx_ThuModelKeTiep` | Theory: 404, 500, 503 ở model 1 | Chuyển sang model 2 | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_Loi404Hoac5xx_ThuModelKeTiep` |
| `INTG-UT-005` | `CallGemini_PhanHoiRong_ThuModelKeTiep` | Model 1 trả 200 nhưng không có `candidates`/text rỗng | Chuyển sang model 2 | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_PhanHoiRong_ThuModelKeTiep` |
| `INTG-UT-006` | `CallGemini_Loi400_401_403_DungNgayVaDuPhong` | Theory: 400, 401, 403 ở model 1 | Chỉ 1 lời gọi; dịch vụ trả kết quả dự phòng (không ném lỗi) | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_Loi400_401_403_DungNgayVaDuPhong` |
| `INTG-UT-007` | `CallGemini_LoiMangHoacQuaThoiGian_ThuModelKeTiep` | Model 1 ném `HttpRequestException`; ca khác ném `TaskCanceledException` (timeout, token người gọi chưa huỷ) | Chuyển sang model 2 | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_LoiMangHoacQuaThoiGian_ThuModelKeTiep` |
| `INTG-UT-008` | `CallGemini_NguoiGoiHuy_NemLaiOperationCanceled` | `CancellationToken` của người gọi bị huỷ khi đang gọi | Ném `OperationCanceledException`, không thử model tiếp theo | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_NguoiGoiHuy_NemLaiOperationCanceled` |
| `INTG-UT-009` | `CallGemini_TatCaModelLoi_TraKetQuaDuPhong` | Cả 3 model trả 503 | Đúng 3 lời gọi; dịch vụ trả kết quả dự phòng, không ném lỗi | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_TatCaModelLoi_TraKetQuaDuPhong` |
| `INTG-UT-010` | `CallGemini_CauHinhModelTrungNhau_KhongGoiLap` | `GeminiModel = GeminiFallbackModel = "gemini-flash-lite-latest"`, mọi lời gọi trả 503 | Chỉ 1 lời gọi (danh sách model đã loại trùng) | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_CauHinhModelTrungNhau_KhongGoiLap` |
| `INTG-UT-011` | `CallGemini_CoLoi_KhongGhiApiKeyVaoLog` | API key = `"SECRET-KEY-123"`, model 1 trả 500 | Không message log nào chứa `"SECRET-KEY-123"` | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::CallGemini_CoLoi_KhongGhiApiKeyVaoLog` |
| `INTG-UT-012` | `GenerateJobDescription_GeminiTraJson_DienDuTruong` | Gemini trả JSON (có thể bọc trong ```json … ```) chứa description/requirements/benefits | Ba trường khớp nội dung trả về | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::GenerateJobDescription_GeminiTraJson_DienDuTruong` |
| `INTG-UT-013` | `GenerateJobDescription_GeminiTraNoiDungKhongPhaiJson_KhongNemLoi` | Gemini trả văn bản tự do | Không ném lỗi; trả kết quả dự phòng có đủ 3 trường không rỗng | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::GenerateJobDescription_GeminiTraNoiDungKhongPhaiJson_KhongNemLoi` |
| `INTG-UT-014` | `ChatWithAssistant_KhongCoApiKey_TraLoiDuPhongKhongRong` | Không có key, message "Làm sao viết CV?" | Trả chuỗi không rỗng | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::ChatWithAssistant_KhongCoApiKey_TraLoiDuPhongKhongRong` |
| `INTG-UT-015` | `GenerateInterviewQuestions_KhongCoApiKey_TraBoCauHoiTheoNhom` | Tin + ứng viên tồn tại | `JobTitle`, `CandidateName` đúng; ≥ 1 nhóm, mỗi nhóm ≥ 1 câu hỏi có `Difficulty` ∈ {Easy, Medium, Hard} | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::GenerateInterviewQuestions_KhongCoApiKey_TraBoCauHoiTheoNhom` |
| `INTG-UT-016` | `GetRecommendedJobs_ChiTraTinDangMo_SapXepTheoDiem` | 3 tin PUBLISHED, 1 CLOSED, 1 đã xoá, 1 hết hạn; ứng viên có kỹ năng khớp 1 tin | Không có tin CLOSED/đã xoá/hết hạn; số phần tử ≤ `limit`; `MatchScore` giảm dần | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::GetRecommendedJobs_ChiTraTinDangMo_SapXepTheoDiem` |
| `INTG-UT-017` | `GetRecommendedJobs_UngVienChuaCoKyNang_KhongNemLoi` | Ứng viên chưa có hồ sơ/kỹ năng | Trả danh sách (có thể rỗng), không ném lỗi | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::GetRecommendedJobs_UngVienChuaCoKyNang_KhongNemLoi` |
| `INTG-UT-018` | `RankCandidatesForJob_ChiXepHangUngVienCuaTin_HangLienTuc` | Tin A có 3 hồ sơ, tin B có 1 hồ sơ | Trả 3 phần tử thuộc tin A; `Rank` = 1..3 theo `MatchScore` giảm dần | [BR-02] [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::RankCandidatesForJob_ChiXepHangUngVienCuaTin_HangLienTuc` |
| `INTG-UT-019` | `RankCandidatesForJob_TinChuaCoHoSo_TraDanhSachRong` | Tin không có hồ sơ | Danh sách rỗng, không gọi Gemini | [BR-05] | ✅ `HR.UnitTests/Integrations/GeminiAiServiceTests.cs::RankCandidatesForJob_TinChuaCoHoSo_TraDanhSachRong` |

### 3.2 `ZaloZnsService`

**File**: `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs` (đề xuất)   **Phụ thuộc mock**: `HttpMessageHandler` giả lập, nguồn cấu hình hệ thống (`ZaloEnabled`, `ZaloSimulationMode`, `ZaloAccessToken`, `ZaloOaId`, `ZaloAppId`), `ILogger`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-020` | `SendTestZns_DichVuBiTat_TraKetQuaDisabled` | `ZaloEnabled = false` | `Success = false`, `ErrorCode = -1`, `Mode = "DISABLED"`; không gọi HTTP | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_DichVuBiTat_TraKetQuaDisabled` |
| `INTG-UT-021` | `SendTestZns_ChuanHoaSoDienThoai_VeDang84` | Theory: `"+84 912 345 678"`, `"0912.345.678"`, `"0912-345-678"`, `"84912345678"` | `RecipientPhone = "84912345678"` | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_ChuanHoaSoDienThoai_VeDang84` |
| `INTG-UT-022` | `SendTestZns_SoDienThoaiRong_TraLoi400` | Theory: `""`, `"   "` | `Success = false`, `ErrorCode = 400`, `Mode = "ERROR"` | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_SoDienThoaiRong_TraLoi400` |
| `INTG-UT-023` | `SendTestZns_SoDienThoaiKhongHopLe_TraLoi400` | Theory: `"abc"`, `"123"`, `"0912abc678"` | `Success = false`, `ErrorCode = 400`, `Mode = "ERROR"` (không gửi giả lập thành công) | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_SoDienThoaiKhongHopLe_TraLoi400` |
| `INTG-UT-024` | `SendTestZns_CheDoGiaLap_TraMaTinNhanGiaLap` | `ZaloSimulationMode = true` | `Success = true`, `Mode = "SIMULATION"`, `MessageId` bắt đầu `ZNS_SIM_`; không gọi HTTP; `GetServiceStatus().LastSentAt` được cập nhật | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_CheDoGiaLap_TraMaTinNhanGiaLap` |
| `INTG-UT-025` | `SendTestZns_TokenRongHoacSandbox_ChuyenSangGiaLap` | Theory: `ZaloSimulationMode = false` và token `null` / `"sandbox-abc"` | `Mode = "SIMULATION"`; không gọi HTTP | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_TokenRongHoacSandbox_ChuyenSangGiaLap` |
| `INTG-UT-026` | `SendTestZns_GuiThatThanhCong_TraMsgId` | Live, Zalo trả `{"error":0,"data":{"msg_id":"m1"}}` | `Success = true`, `Mode = "LIVE"`, `MessageId = "m1"`; request có header `access_token`, body có `phone`, `template_id` | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_GuiThatThanhCong_TraMsgId` |
| `INTG-UT-027` | `SendTestZns_ZaloTraMaLoi_TraKetQuaThatBai` | Live, Zalo trả `{"error":-124,"message":"Invalid token"}` | `Success = false`, `ErrorCode = -124`, `ErrorMessage = "Invalid token"` | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_ZaloTraMaLoi_TraKetQuaThatBai` |
| `INTG-UT-028` | `SendTestZns_LoiMang_KhongNemLoi` | Live, handler ném `HttpRequestException` | `Success = false`, `ErrorCode = 500`, `Mode = "LIVE"`; không ném exception | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendTestZns_LoiMang_KhongNemLoi` |
| `INTG-UT-029` | `GetServiceStatus_ChuaCauHinh_TraGiaTriMacDinh` | Không có cấu hình nào | `IsEnabled = true`, `IsSimulationMode = true`, 3 template (`ZNS_INTERVIEW_INVITE_V1`, `ZNS_OFFER_ISSUED_V1`, `ZNS_APPLICATION_STATUS_V1`) | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::GetServiceStatus_ChuaCauHinh_TraGiaTriMacDinh` |
| `INTG-UT-030` | `SendInterviewInvitationZns_DuThamSoTemplate` | Gọi với tên ứng viên, công ty, vị trí, giờ, link | `templateData` có đủ 5 khoá `candidate_name`, `company_name`, `job_title`, `interview_time`, `location_link` | [BR-06] | ✅ `HR.UnitTests/Integrations/ZaloZnsServiceTests.cs::SendInterviewInvitationZns_DuThamSoTemplate` |

### 3.3 Tác vụ nền (`HRBackgroundWorkerService`, `JobExpiryService`, `InterviewReminderService`)

**File**: `HR.UnitTests/BackgroundServices/BackgroundServicesTests.cs`; `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs` (đề xuất)   **Phụ thuộc mock**: `IServiceScopeFactory`, `IApplicationDbContext` (InMemory), `IJobExpiryService`, `IInterviewReminderService`, `ILogger`. Đề xuất tách các bước private thành phương thức `internal` (hoặc lớp riêng) để test trực tiếp.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-031` | `JobExpiryService_Should_Close_Only_Expired_Published_Jobs` | Tin PUBLISHED quá hạn, tin còn hạn, tin DRAFT | Chỉ tin PUBLISHED quá hạn chuyển CLOSED | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/BackgroundServicesTests.cs::JobExpiryService_Should_Close_Only_Expired_Published_Jobs` |
| `INTG-UT-032` | `InterviewReminderService_Should_Send_Email_For_Upcoming_Interviews` | Có lịch phỏng vấn sắp diễn ra | Gửi email nhắc | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/BackgroundServicesTests.cs::InterviewReminderService_Should_Send_Email_For_Upcoming_Interviews` |
| `INTG-UT-033` | `ProcessExpiredSubscriptions_GoiHetHan_HaVeFreeVoiHanMucFree` | Gói PRO `EndDate = hôm qua` | `PlanName = FREE`; `MaxJobs`, `MaxCvViews`, `MaxRecruiters`, `AiScreening` = giá trị `SubscriptionPlanCatalog.Free` | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ProcessExpiredSubscriptions_GoiHetHan_HaVeFreeVoiHanMucFree` |
| `INTG-UT-034` | `ProcessExpiredSubscriptions_HetHanHomNay_ChuaHaCap` | Gói PRO `EndDate = hôm nay` | Giữ nguyên PRO (gói còn hiệu lực hết ngày `EndDate`) | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ProcessExpiredSubscriptions_HetHanHomNay_ChuaHaCap` |
| `INTG-UT-035` | `ProcessExpiredSubscriptions_GoiFreeHoacDaXoa_BoQua` | Gói FREE hết hạn; gói PRO hết hạn đã xoá mềm | Không thay đổi bản ghi nào | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ProcessExpiredSubscriptions_GoiFreeHoacDaXoa_BoQua` |
| `INTG-UT-036` | `ProcessTokenCleanup_XoaTokenThuHoiVaHetHanQua7Ngay` | Token: đã thu hồi; hết hạn 8 ngày; hết hạn 3 ngày; còn hạn | Xoá 2 token đầu, giữ 2 token sau | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ProcessTokenCleanup_XoaTokenThuHoiVaHetHanQua7Ngay` |
| `INTG-UT-037` | `ProcessTokenCleanup_XoaTokenDatLaiMatKhauHetHan` | User A token đặt lại hết hạn 1 phút trước (UTC); user B còn 30 phút | A: `PasswordResetToken` và `ExpiresAt` = null; B giữ nguyên | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ProcessTokenCleanup_XoaTokenDatLaiMatKhauHetHan` |
| `INTG-UT-038` | `ExecuteAsync_MotBuocLoi_CacBuocSauVanChay` | `IJobExpiryService` ném exception | Bước gói dịch vụ, nhắc phỏng vấn, dọn token vẫn được gọi; lỗi được ghi log | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ExecuteAsync_MotBuocLoi_CacBuocSauVanChay` |
| `INTG-UT-039` | `ExecuteAsync_DonLogCu_ChiChayMotLanMoiNgay` | Chạy 2 vòng lặp trong cùng ngày | `CleanOldLogActivitiesJob` chạy đúng 1 lần | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ExecuteAsync_DonLogCu_ChiChayMotLanMoiNgay` |
| `INTG-UT-040` | `ExecuteAsync_HuyKhiDangCho_DungKhongNemLoi` | Huỷ `stoppingToken` trong lúc chờ 15 phút | `ExecuteAsync` kết thúc, không ném exception | [BR-07] | ✅ `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ExecuteAsync_HuyKhiDangCho_DungKhongNemLoi` |

### 3.4 `DatabaseHealthCheck`

**File**: `HR.UnitTests/Integrations/DatabaseHealthCheckTests.cs` (đề xuất)   **Phụ thuộc mock**: DbContext có `Database.CanConnectAsync` giả lập (hoặc SQLite/InMemory provider)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-041` | `CheckHealth_KetNoiDuoc_TraHealthy` | `CanConnectAsync` = true | `HealthStatus.Healthy` | [BR-08] | ✅ `HR.UnitTests/Integrations/DatabaseHealthCheckTests.cs::CheckHealth_KetNoiDuoc_TraHealthy` |
| `INTG-UT-042` | `CheckHealth_KhongKetNoiDuoc_TraUnhealthy` | `CanConnectAsync` = false | `HealthStatus.Unhealthy` | [BR-08] | ✅ `HR.UnitTests/Integrations/DatabaseHealthCheckTests.cs::CheckHealth_KhongKetNoiDuoc_TraUnhealthy` |
| `INTG-UT-043` | `CheckHealth_NemException_TraUnhealthyKhongNemLoi` | `CanConnectAsync` ném `MySqlException` | `Unhealthy`, `Exception` được gắn vào kết quả; không ném ra ngoài | [BR-08] | ✅ `HR.UnitTests/Integrations/DatabaseHealthCheckTests.cs::CheckHealth_NemException_TraUnhealthyKhongNemLoi` |

### 3.5 Hạ tầng dùng chung — `ApplicationDbContext.SaveChangesAsync`

**File**: `HR.UnitTests/Infrastructure/ApplicationDbContextAuditTests.cs` (đề xuất)   **Phụ thuộc mock**: `ApplicationDbContext` với InMemory provider

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-044` | `SaveChanges_ThemMoiChuaCoCreatedAt_GanCreatedAtVaUpdatedAt` | Thêm entity `BaseEntity`, `CreatedAt = default` | `CreatedAt` và `UpdatedAt` ≈ thời điểm lưu | [BR-09] | ✅ `HR.UnitTests/Infrastructure/ApplicationDbContextAuditTests.cs::SaveChanges_ThemMoiChuaCoCreatedAt_GanCreatedAtVaUpdatedAt` |
| `INTG-UT-045` | `SaveChanges_ThemMoiCoCreatedAt_GiuNguyenCreatedAt` | `CreatedAt = 2025-01-01` | `CreatedAt` giữ nguyên 2025-01-01 | [BR-09] | ✅ `HR.UnitTests/Infrastructure/ApplicationDbContextAuditTests.cs::SaveChanges_ThemMoiCoCreatedAt_GiuNguyenCreatedAt` |
| `INTG-UT-046` | `SaveChanges_SuaBanGhi_CapNhatUpdatedAtGiuCreatedAt` | Sửa bản ghi đã lưu | `UpdatedAt` tăng, `CreatedAt` không đổi | [BR-09] | ✅ `HR.UnitTests/Infrastructure/ApplicationDbContextAuditTests.cs::SaveChanges_SuaBanGhi_CapNhatUpdatedAtGiuCreatedAt` |
| `INTG-UT-047` | `SaveChanges_ThemMoiIsActiveFalse_GiuNguyenFalse` | Thêm entity có `IsActive = false` gán tường minh (vd. tài khoản chờ kích hoạt) | Sau khi lưu `IsActive = false` | [BR-09] | ✅ `HR.UnitTests/Infrastructure/ApplicationDbContextAuditTests.cs::SaveChanges_ThemMoiIsActiveFalse_GiuNguyenFalse` |
| `INTG-UT-048` | `SaveChanges_ThemMoiKhongGanIsActive_LayMacDinhEntity` | Entity có `IsActive` mặc định `true`, không gán | Sau khi lưu `IsActive = true` | [BR-09] | ✅ `HR.UnitTests/Infrastructure/ApplicationDbContextAuditTests.cs::SaveChanges_ThemMoiKhongGanIsActive_LayMacDinhEntity` |

### 3.6 Hạ tầng dùng chung — Pipeline behaviors

**File**: `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs` (đề xuất)   **Phụ thuộc mock**: `IValidator<T>` (NSubstitute hoặc validator thật), `ILogger<T>` (ghi lại message + tham số), `ICacheService`, `RequestHandlerDelegate<T>` đếm số lần gọi

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-049` | `ValidationBehavior_KhongCoValidator_GoiHandler` | Request không có validator | `next` được gọi 1 lần, trả đúng response | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::ValidationBehavior_KhongCoValidator_GoiHandler` |
| `INTG-UT-050` | `ValidationBehavior_DuLieuSai_NemValidationExceptionKhongGoiHandler` | 1 validator trả 2 lỗi | `ValidationException` chứa đủ 2 lỗi; `next` không được gọi | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::ValidationBehavior_DuLieuSai_NemValidationExceptionKhongGoiHandler` |
| `INTG-UT-051` | `ValidationBehavior_NhieuValidator_GopTatCaLoi` | 2 validator, mỗi cái 1 lỗi | `ValidationException` chứa cả 2 lỗi | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::ValidationBehavior_NhieuValidator_GopTatCaLoi` |
| `INTG-UT-052` | `LoggingBehavior_TraNguyenKetQuaHandler` | Handler trả object X | Behavior trả đúng X, `next` gọi 1 lần | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::LoggingBehavior_TraNguyenKetQuaHandler` |
| `INTG-UT-053` | `LoggingBehavior_LenhChuaMatKhau_KhongGhiMatKhauVaoLog` | Theory: `LoginCommand { Password = "P@ss-123" }`, lệnh đổi mật khẩu, lệnh đặt lại mật khẩu bằng token | Không message/tham số log nào chứa `"P@ss-123"` hoặc token | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::LoggingBehavior_LenhChuaMatKhau_KhongGhiMatKhauVaoLog` |
| `INTG-UT-054` | `JobCacheInvalidation_CommandThuocJobs_XoaCacheTinCongKhai` | Command trong namespace `HR.Application.Jobs…` chạy thành công | `RemoveByPrefixAsync(<prefix tin công khai>)` được gọi 1 lần, sau `next` | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::JobCacheInvalidation_CommandThuocJobs_XoaCacheTinCongKhai` |
| `INTG-UT-055` | `JobCacheInvalidation_Query_KhongXoaCache` | Query trong `HR.Application.Jobs` | `RemoveByPrefixAsync` không được gọi | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::JobCacheInvalidation_Query_KhongXoaCache` |
| `INTG-UT-056` | `JobCacheInvalidation_CommandTrongDanhSachBoSung_XoaCache` | Command nằm ngoài namespace Jobs nhưng có trong `ExtraJobMutations` (vd. xử lý báo cáo vi phạm ẩn tin) | `RemoveByPrefixAsync` được gọi | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::JobCacheInvalidation_CommandTrongDanhSachBoSung_XoaCache` |
| `INTG-UT-057` | `JobCacheInvalidation_HandlerNemLoi_KhongXoaCache` | `next` ném exception | Exception được ném lại; `RemoveByPrefixAsync` không được gọi | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::JobCacheInvalidation_HandlerNemLoi_KhongXoaCache` |
| `INTG-UT-070` | `Behavior_LenhKhongTraVeGiaTri_VanApDungDuoc` | Theory 4 behavior (`Validation`, `Logging`, `ActivityLog`, `JobCacheInvalidation`) đóng kiểu với lệnh `IRequest` (`ResetPasswordCommand`, `TResponse = Unit`) | Không ném lỗi ràng buộc kiểu → DI áp behavior cho lệnh không trả về giá trị (BUG-INTG-08) | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::Behavior_LenhKhongTraVeGiaTri_VanApDungDuoc` |
| `INTG-UT-071` | `ValidationBehavior_LenhKhongTraVeGiaTri_MatKhauYeu_NemValidationException` | `ResetPasswordCommand(5, "abc")` + `ResetPasswordValidator` thật | `ValidationException`; `next` không được gọi (BUG-INTG-08) | [BR-10] | ✅ `HR.UnitTests/Infrastructure/PipelineBehaviorTests.cs::ValidationBehavior_LenhKhongTraVeGiaTri_MatKhauYeu_NemValidationException` |

### 3.7 Hạ tầng dùng chung — `ExceptionHandlingMiddleware`

**File**: `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs` (đề xuất)   **Phụ thuộc mock**: `DefaultHttpContext` (Response.Body = MemoryStream), `RequestDelegate` ném exception theo ca, `IWebHostEnvironment` (Development/Production), `ILogger`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-058` | `Invoke_ValidationException_Tra400ValidationFailedKemDanhSachLoi` | Ném `ValidationException` có 2 lỗi | 400, `code = VALIDATION_FAILED`, `errors` có 2 phần tử; JSON camelCase | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_ValidationException_Tra400ValidationFailedKemDanhSachLoi` |
| `INTG-UT-059` | `Invoke_ExceptionNghiepVu_TraDungMaVaHttpStatus` | Theory: `NotFoundException("JOB_NOT_FOUND")` → 404; `ConflictException("X")` → 409; `BadRequestException("Y")` → 400; `UnauthorizedException("Z")` → 401 | Status đúng; `code` giữ nguyên mã của exception | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_ExceptionNghiepVu_TraDungMaVaHttpStatus` |
| `INTG-UT-060` | `Invoke_ForbiddenException_Tra403Forbidden` | Ném `ForbiddenException` có thông điệp riêng | 403, `code = FORBIDDEN` | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_ForbiddenException_Tra403Forbidden` |
| `INTG-UT-061` | `Invoke_UnauthorizedAccessException_Tra401Unauthorized` | Ném `UnauthorizedAccessException` | 401, `code = UNAUTHORIZED`, thông điệp "Vui lòng đăng nhập để tiếp tục." | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_UnauthorizedAccessException_Tra401Unauthorized` |
| `INTG-UT-062` | `Invoke_LoiKhongXacDinhMoiTruongProduction_Tra500KhongLoChiTiet` | Production, ném `InvalidOperationException("db password=…")` | 500, `code = SERVER_ERROR`; body không chứa thông điệp exception lẫn stack trace | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_LoiKhongXacDinhMoiTruongProduction_Tra500KhongLoChiTiet` |
| `INTG-UT-063` | `Invoke_LoiKhongXacDinhMoiTruongDevelopment_KemChiTietException` | Development, exception có `InnerException` | 500; `errors` có `Exception`, `StackTrace`, `InnerException` | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_LoiKhongXacDinhMoiTruongDevelopment_KemChiTietException` |
| `INTG-UT-064` | `Invoke_AcceptLanguage_ChonNgonNguThongDiep` | Theory: `"en-US,en;q=0.9"` → tiếng Anh; `""` → tiếng Việt; `"fr-FR"` → tiếng Việt (với `ForbiddenException`) | Thông điệp đúng ngôn ngữ ("You do not have permission…" / thông điệp gốc) | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_AcceptLanguage_ChonNgonNguThongDiep` |
| `INTG-UT-065` | `Invoke_KhongCoLoi_KhongThayDoiResponse` | `next` chạy bình thường, đặt 200 | Status 200, body do `next` ghi, không ghi log lỗi | [BR-11] | ✅ `HR.UnitTests/Infrastructure/ExceptionHandlingMiddlewareTests.cs::Invoke_KhongCoLoi_KhongThayDoiResponse` |

### 3.8 Hạ tầng dùng chung — `EncryptionService`

**File**: `HR.UnitTests/Security/EncryptionServiceTests.cs`   **Phụ thuộc mock**: cấu hình khoá mã hoá

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INTG-UT-066` | `Encrypt_And_Decrypt_ShouldReturnOriginalString` | Mã hoá rồi giải mã chuỗi có dấu tiếng Việt | Bằng chuỗi gốc; bản mã khác bản rõ | [BR-12] | ✅ `HR.UnitTests/Security/EncryptionServiceTests.cs::Encrypt_And_Decrypt_ShouldReturnOriginalString` |
| `INTG-UT-067` | `Encrypt_WithNullOrEmpty_ShouldReturnSameValue` | null, `""` | Trả nguyên đầu vào | [BR-12] | ✅ `HR.UnitTests/Security/EncryptionServiceTests.cs::Encrypt_WithNullOrEmpty_ShouldReturnSameValue` |
| `INTG-UT-068` | `Decrypt_WithNullOrEmpty_ShouldReturnSameValue` | null, `""` | Trả nguyên đầu vào | [BR-12] | ✅ `HR.UnitTests/Security/EncryptionServiceTests.cs::Decrypt_WithNullOrEmpty_ShouldReturnSameValue` |
| `INTG-UT-069` | `Decrypt_WithInvalidCipherText_ShouldReturnInputSafely` | Chuỗi không phải bản mã | Không ném lỗi, trả lại đầu vào | [BR-12] | ✅ `HR.UnitTests/Security/EncryptionServiceTests.cs::Decrypt_WithInvalidCipherText_ShouldReturnInputSafely` |

---

## 4. Integration Tests (Backend)

**File chung**: `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs`, `ZaloControllerIntegrationTests.cs`, `HealthCheckIntegrationTests.cs`, `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs`. Mỗi test gọi `ResetDatabaseAsync`; client qua `CreateClientForUserAsync` / `CreateAnonymousClient`. Gemini key để trống (engine dự phòng), Zalo ở chế độ giả lập.

### 4.1 `POST /api/v1/ai/analyze-job-fit` — `[Authorize]`

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-001` | Ứng viên phân tích chính mình với một tin PUBLISHED (`AnalyzeJobFit_UngVienTuPhanTich_Tra200`) | 200, `matchScore` trong 0..100, có `summary` | [BR-01] [BR-05] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::AnalyzeJobFit_UngVienTuPhanTich_Tra200` |
| `INTG-IT-002` | Chưa đăng nhập (`AnalyzeJobFit_ChuaDangNhap_Tra401`) | 401 | [BR-01] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::AnalyzeJobFit_ChuaDangNhap_Tra401` |
| `INTG-IT-003` | NTD sở hữu tin, ứng viên đã nộp vào tin đó (`AnalyzeJobFit_NtdPhanTichUngVienDaNop_Tra200`) | 200 | [BR-02] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::AnalyzeJobFit_NtdPhanTichUngVienDaNop_Tra200` |
| `INTG-IT-004` | NTD phân tích ứng viên chưa nộp vào tin, hoặc tin thuộc công ty khác (`AnalyzeJobFit_NtdPhanTichUngVienKhongLienQuan_Tra404`) | 404 `NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::AnalyzeJobFit_NtdPhanTichUngVienKhongLienQuan_Tra404` |
| `INTG-IT-005` | Ứng viên A truyền `candidateId` của ứng viên B (`AnalyzeJobFit_UngVienXemNguoiKhac_Tra404`) | 404 `NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::AnalyzeJobFit_UngVienXemNguoiKhac_Tra404` |

### 4.2 `POST /api/v1/ai/generate-jd` — permission `job:manage`

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-006` | NTD gửi `title = "Kỹ sư .NET"` (`GenerateJd_NtdHopLe_Tra200`) | 200, `description`/`requirements`/`benefits` không rỗng | [BR-01] [BR-05] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateJd_NtdHopLe_Tra200` |
| `INTG-IT-007` | Tiêu đề rỗng/khoảng trắng (`GenerateJd_TieuDeRong_Tra400`) | 400 `INVALID_TITLE` | [BR-04] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateJd_TieuDeRong_Tra400` |
| `INTG-IT-008` | Ứng viên gọi (`GenerateJd_UngVien_Tra403`) | 403 | [BR-01] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateJd_UngVien_Tra403` |

### 4.3 `POST /api/v1/ai/chat` — `[Authorize]`

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-009` | Ứng viên hỏi "Làm sao viết CV?" (`Chat_TinNhanHopLe_Tra200`) | 200, `data` là chuỗi không rỗng | [BR-05] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::Chat_TinNhanHopLe_Tra200` |
| `INTG-IT-010` | Tin nhắn rỗng (`Chat_TinNhanRong_Tra400`) | 400 `INVALID_MESSAGE` | [BR-04] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::Chat_TinNhanRong_Tra400` |
| `INTG-IT-011` | Chưa đăng nhập (`Chat_ChuaDangNhap_Tra401`) | 401 | [BR-01] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::Chat_ChuaDangNhap_Tra401` |

### 4.4 `POST /api/v1/ai/generate-interview-questions` — permission `job:manage` + gói có `AiScreening`

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-012` | NTD gói PRO, tin của mình, ứng viên đã nộp (`GenerateInterviewQuestions_GoiProHopLe_Tra200`) | 200, `categories` ≥ 1 nhóm | [BR-02] [BR-03] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateInterviewQuestions_GoiProHopLe_Tra200` |
| `INTG-IT-013` | `jobId = 0` (`GenerateInterviewQuestions_JobIdKhongHopLe_Tra400`) | 400 `INVALID_JOB_ID` | [BR-04] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateInterviewQuestions_JobIdKhongHopLe_Tra400` |
| `INTG-IT-014` | Tin của công ty khác (`GenerateInterviewQuestions_TinCongTyKhac_Tra404`) | 404 `JOB_NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateInterviewQuestions_TinCongTyKhac_Tra404` |
| `INTG-IT-015` | NTD gói FREE (`GenerateInterviewQuestions_GoiFree_Tra403`) | 403 `FORBIDDEN` | [BR-03] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateInterviewQuestions_GoiFree_Tra403` |
| `INTG-IT-016` | NTD gói PRO, tin của mình, `candidateId` là ứng viên **chưa** nộp vào tin (`GenerateInterviewQuestions_UngVienChuaNop_Tra404`) | 404 `NOT_FOUND`; không trả tên/hồ sơ ứng viên | [BR-02] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateInterviewQuestions_UngVienChuaNop_Tra404` |
| `INTG-IT-017` | Admin, công ty của tin ở gói FREE (`GenerateInterviewQuestions_Admin_BoQuaGoi_Tra200`) | 200 | [BR-02] [BR-03] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GenerateInterviewQuestions_Admin_BoQuaGoi_Tra200` |

### 4.5 `GET /api/v1/ai/recommended-jobs?limit=` — `[Authorize]`

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-018` | Ứng viên, không truyền `limit`, có 10 tin PUBLISHED (`GetRecommendedJobs_MacDinh_Tra200ToiDa6`) | 200, ≤ 6 phần tử, chỉ tin PUBLISHED | [BR-05] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GetRecommendedJobs_MacDinh_Tra200ToiDa6` |
| `INTG-IT-019` | `limit = 1000` và `limit = 0`/`-1` (`GetRecommendedJobs_LimitNgoaiKhoang_BiChanVeKhoangHopLe`) | 200; số phần tử ≤ 50; `limit ≤ 0` được hiểu là mặc định 6 (đề xuất, mục 9) | [BR-04] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GetRecommendedJobs_LimitNgoaiKhoang_BiChanVeKhoangHopLe` |
| `INTG-IT-020` | Chưa đăng nhập (`GetRecommendedJobs_ChuaDangNhap_Tra401`) | 401 | [BR-01] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::GetRecommendedJobs_ChuaDangNhap_Tra401` |

### 4.6 `POST /api/v1/ai/rank-candidates` — permission `job:manage` + gói có `AiScreening`

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-021` | NTD gói PRO, tin có 3 hồ sơ (`RankCandidates_GoiPro_Tra200XepHang`) | 200, 3 phần tử, `rank` 1..3 | [BR-02] [BR-03] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::RankCandidates_GoiPro_Tra200XepHang` |
| `INTG-IT-022` | NTD gói FREE (`RankCandidates_GoiFree_Tra403`) | 403 `FORBIDDEN` | [BR-03] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::RankCandidates_GoiFree_Tra403` |
| `INTG-IT-023` | Tin công ty khác hoặc `jobId = 0` (`RankCandidates_TinKhongThuocCongTy_Tra404`) | 404 `JOB_NOT_FOUND` / 400 `INVALID_JOB_ID` | [BR-02] [BR-04] | ✅ `HR.IntegrationTests/Integrations/AiControllerIntegrationTests.cs::RankCandidates_TinKhongThuocCongTy_Tra404` |

### 4.7 `/api/v1/zalo/*` — permission `system:config`

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-024` | Admin `GET /zalo/status` (`GetStatus_Admin_Tra200`) | 200, `isSimulationMode = true`, 3 template | [BR-06] | ✅ `HR.IntegrationTests/Integrations/ZaloControllerIntegrationTests.cs::GetStatus_Admin_Tra200` |
| `INTG-IT-025` | NTD `GET /zalo/status` (`GetStatus_NhaTuyenDung_Tra403`) | 403 | [BR-06] | ✅ `HR.IntegrationTests/Integrations/ZaloControllerIntegrationTests.cs::GetStatus_NhaTuyenDung_Tra403` |
| `INTG-IT-026` | Chưa đăng nhập `GET /zalo/status` (`GetStatus_ChuaDangNhap_Tra401`) | 401 | [BR-06] | ✅ `HR.IntegrationTests/Integrations/ZaloControllerIntegrationTests.cs::GetStatus_ChuaDangNhap_Tra401` |
| `INTG-IT-027` | Admin `POST /zalo/test-send` với `phone = "0912345678"`, không truyền template (`TestSend_Admin_GiaLapThanhCong`) | 200, `success = true`, `mode = "SIMULATION"`, `templateId = "ZNS_INTERVIEW_INVITE_V1"`, `recipientPhone = "84912345678"` | [BR-06] | ✅ `HR.IntegrationTests/Integrations/ZaloControllerIntegrationTests.cs::TestSend_Admin_GiaLapThanhCong` |
| `INTG-IT-028` | `phone` rỗng (`TestSend_SoDienThoaiRong_Tra400`) | 400 `VALIDATION_FAILED` | [BR-06] | ✅ `HR.IntegrationTests/Integrations/ZaloControllerIntegrationTests.cs::TestSend_SoDienThoaiRong_Tra400` |
| `INTG-IT-029` | NTD `POST /zalo/test-send` (`TestSend_NhaTuyenDung_Tra403`) | 403 | [BR-06] | ✅ `HR.IntegrationTests/Integrations/ZaloControllerIntegrationTests.cs::TestSend_NhaTuyenDung_Tra403` |

### 4.8 Health check

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-030` | Khách vãng lai `GET /health` (`Health_Liveness_Tra200`) | 200, nội dung `Healthy` | [BR-08] | ✅ `HR.IntegrationTests/Integrations/HealthCheckIntegrationTests.cs::Health_Liveness_Tra200` |
| `INTG-IT-031` | Khách vãng lai `GET /health/ready`, MySQL đang chạy (`Health_Ready_CoDb_Tra200`) | 200 `Healthy` | [BR-08] | ✅ `HR.IntegrationTests/Integrations/HealthCheckIntegrationTests.cs::Health_Ready_CoDb_Tra200` |
| `INTG-IT-032` | Dừng container MySQL rồi gọi `/health/ready` và `/health` (`Health_Ready_MatDb_Tra503`) | `/health/ready` → 503 `Unhealthy`; `/health` vẫn 200 | [BR-08] | ✅ `HR.IntegrationTests/Integrations/HealthCheckIntegrationTests.cs::Health_Ready_MatDb_Tra503` |

### 4.9 Hạ tầng dùng chung (qua API thật)

| ID | Kịch bản | Kỳ vọng | Ref | TT |
|----|----------|---------|-----|----|
| `INTG-IT-033` | Đăng nhập thiếu trường bắt buộc | 400 | [BR-10] [BR-11] | ✅ `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs::Login_ThieuTruongBatBuoc_TraVe400` |
| `INTG-IT-034` | Gửi đăng nhập liên tiếp vượt ngưỡng | 429 Too Many Requests | [BR-11] | ✅ `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs::Login_GuiLienTiepVuotNguong_TraVe429TooManyRequests` |
| `INTG-IT-035` | Swagger JSON ở môi trường Development | Có khai báo Bearer JWT | [BR-11] | ✅ `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs::SwaggerJson_MoiTruongDevelopment_CoKhaiBaoBearerJwt` |
| `INTG-IT-036` | Khách vãng lai `GET /api/v1/jobs` | JSON đúng cấu trúc `ApiResponse` (camelCase) | [BR-11] | ✅ `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs::GetJobs_KhachVangLai_TraVeJsonDungCauTrucApiResponse` |
| `INTG-IT-037` | Ghi trùng unique index trên MySQL (vd. hai lần lưu cùng một tin vào danh sách đã lưu, bỏ qua kiểm tra handler bằng ghi thẳng) (`DbUpdate_TrungKhoa_Tra409DuplicateEntry`) | 409 `DUPLICATE_ENTRY` | [BR-11] | ✅ `HR.IntegrationTests/Integrations/InfrastructureErrorMappingIntegrationTests.cs::DbUpdate_TrungKhoa_Tra409DuplicateEntry` |
| `INTG-IT-038` | Xoá bản ghi đang bị bảng khác tham chiếu bằng khoá ngoại RESTRICT (`DbUpdate_ViPhamKhoaNgoai_Tra409RecordInUse`) | 409 `RECORD_IN_USE` | [BR-11] | ✅ `HR.IntegrationTests/Integrations/InfrastructureErrorMappingIntegrationTests.cs::DbUpdate_ViPhamKhoaNgoai_Tra409RecordInUse` |
| `INTG-IT-039` | Môi trường Production, endpoint gây lỗi không xác định (`LoiHeThong_Production_KhongLoStackTrace`) | 500 `SERVER_ERROR`; body không có `StackTrace`/`Exception` | [BR-11] | ✅ `HR.IntegrationTests/Integrations/InfrastructureErrorMappingIntegrationTests.cs::LoiHeThong_Production_KhongLoStackTrace` |
| `INTG-IT-040` | NTD gọi endpoint chỉ dành cho Admin với `Accept-Language: en-US` (`Forbidden_AcceptLanguageEn_ThongDiepTiengAnh`) | 403 `FORBIDDEN`, message "You do not have permission to perform this action." | [BR-11] | ✅ `HR.IntegrationTests/Integrations/InfrastructureErrorMappingIntegrationTests.cs::Forbidden_AcceptLanguageEn_ThongDiepTiengAnh` |
| `INTG-IT-041` | Gọi `GET /api/v1/jobs` (được cache), NTD đăng tin mới, gọi lại (`JobCache_DangTinMoi_DanhSachCongKhaiCapNhatNgay`) | Lần gọi sau có tin mới (cache đã bị xoá) | [BR-10] | ✅ `HR.IntegrationTests/Integrations/InfrastructureErrorMappingIntegrationTests.cs::JobCache_DangTinMoi_DanhSachCongKhaiCapNhatNgay` |

---

## 5. Frontend Tests

### 5.1 `ai.service.ts` và phần Zalo của `moderation.service.ts`

**File**: `frontend/src/app/core/services/ai.service.spec.ts`, `frontend/src/app/core/services/moderation.service.spec.ts` (đề xuất) — mock `api` (axios instance)

| ID | Test | Kịch bản | Kỳ vọng | Ref | TT |
|----|------|----------|---------|-----|----|
| `INTG-FE-001` | `analyzeJobFit gọi đúng endpoint` | Gọi với jobId (và candidateId khi NTD phân tích) | `api.post('/ai/analyze-job-fit', { jobId, candidateId? })` | [BR-02] | ✅ `frontend/src/app/core/services/ai.service.spec.ts::analyzeJobFit gọi đúng endpoint` |
| `INTG-FE-002` | `generateJd gửi title và keywords` | `{ title: 'Kỹ sư .NET', keywords: 'C#' }` | `api.post('/ai/generate-jd', data)` | [BR-04] | ✅ `frontend/src/app/core/services/ai.service.spec.ts::generateJd gửi title và keywords` |
| `INTG-FE-003` | `chat gửi message và jobId` | `{ message, jobId }` | `api.post('/ai/chat', data)` | [BR-04] | ✅ `frontend/src/app/core/services/ai.service.spec.ts::chat gửi message và jobId` |
| `INTG-FE-004` | `generateInterviewQuestions gửi jobId và candidateId` | `(5, 9)` | `api.post('/ai/generate-interview-questions', { jobId: 5, candidateId: 9 })` | [BR-02] | ✅ `frontend/src/app/core/services/ai.service.spec.ts::generateInterviewQuestions gửi jobId và candidateId` |
| `INTG-FE-005` | `getRecommendedJobs mặc định limit 6` | Gọi không tham số; gọi với 3 | `api.get('/ai/recommended-jobs', { params: { limit: 6 } })`; lần 2 `limit: 3` | [BR-04] | ✅ `frontend/src/app/core/services/ai.service.spec.ts::getRecommendedJobs mặc định limit 6` |
| `INTG-FE-006` | `rankCandidates gửi jobId` | `(5)` | `api.post('/ai/rank-candidates', { jobId: 5 })` | [BR-03] | ✅ `frontend/src/app/core/services/ai.service.spec.ts::rankCandidates gửi jobId` |
| `INTG-FE-007` | `getZaloStatus và testSendZns gọi đúng endpoint` | Gọi hai hàm | `GET /zalo/status`; `POST /zalo/test-send` với phone/template | [BR-06] | ✅ `frontend/src/app/core/services/moderation.service.spec.ts::getZaloStatus và testSendZns gọi đúng endpoint` |

### 5.2 Component

| ID | Test | Kịch bản | Kỳ vọng | Ref | TT |
|----|------|----------|---------|-----|----|
| `INTG-FE-008` | `AiChatWidget không gửi tin nhắn rỗng` | Ô nhập rỗng/khoảng trắng, bấm gửi | Không gọi `aiService.chat`; nút gửi bị vô hiệu | [BR-04] | ✅ `frontend/src/app/shared/ui/AiChatWidget/AiChatWidget.spec.tsx::AiChatWidget không gửi tin nhắn rỗng` |
| `INTG-FE-009` | `AiChatWidget hiển thị câu trả lời và trạng thái đang tải` | `chat` resolve sau 100ms | Có chỉ báo đang tải, sau đó hiển thị câu trả lời | [BR-05] | ✅ `frontend/src/app/shared/ui/AiChatWidget/AiChatWidget.spec.tsx::AiChatWidget hiển thị câu trả lời và trạng thái đang tải` |
| `INTG-FE-010` | `AiJobFitModal lỗi API hiển thị thông báo` | `analyzeJobFit` reject 500/404 | Hiển thị thông báo lỗi thân thiện, không crash, cho phép đóng modal | [BR-05] | ✅ `frontend/src/app/features/jobs/components/AiJobFitModal.spec.tsx::AiJobFitModal lỗi API hiển thị thông báo` |
| `INTG-FE-011` | `RankingModal gói FREE hiển thị gợi ý nâng cấp` | `rankCandidates` reject 403 `FORBIDDEN` | Hiển thị thông báo cần gói PRO (kèm link nâng cấp), không hiển thị bảng rỗng | [BR-03] | 🚫 (BUG-INTG-06 đã sửa, kiểm bằng E2E) — chưa tự động hoá: lời gọi `rankCandidates` và xử lý lỗi nằm trong `EmployerAppManagePage.tsx` (trang lớn, nhiều phụ thuộc), `RankingModal` chỉ hiển thị dữ liệu truyền vào |

---

## 6. End-to-End (Manual) Test Checklist

### INTG-E2E-01 Ứng viên phân tích mức độ phù hợp và nhận gợi ý việc làm [BR-02, BR-05]
- [ ] Đăng nhập `candidate@hr.local`, mở một tin PUBLISHED → "Phân tích độ phù hợp bằng AI"
- [ ] Mở trang danh sách việc làm, xem khối "Gợi ý cho bạn"
- **Kỳ vọng**: Hiển thị điểm 0–100, điểm mạnh, kỹ năng thiếu; tối đa 6 gợi ý, đều là tin đang mở. Khi chưa cấu hình Gemini key vẫn có kết quả (engine dự phòng).

### INTG-E2E-02 NTD sinh mô tả công việc bằng AI [BR-01, BR-04]
- [ ] Đăng nhập `employer@hr.local` → tạo tin mới → nhập tiêu đề "Kỹ sư .NET" → "Sinh JD bằng AI"
- [ ] Xoá tiêu đề, bấm lại
- **Kỳ vọng**: Lần 1 điền mô tả/yêu cầu/quyền lợi; lần 2 báo "Vui lòng cung cấp tiêu đề công việc."

### INTG-E2E-03 Sàng lọc AI theo gói dịch vụ [BR-02, BR-03]
- [ ] NTD gói FREE → trang quản lý hồ sơ của một tin → "Xếp hạng AI" và "Sinh câu hỏi phỏng vấn"
- [ ] Nâng cấp lên PRO (hoặc dùng tài khoản PRO), làm lại
- **Kỳ vọng**: Gói FREE nhận thông báo cần nâng cấp gói (403); gói PRO thấy bảng xếp hạng và bộ câu hỏi theo nhóm. Không thể sinh câu hỏi cho ứng viên không nộp vào tin (kiểm thử lại BUG-INTG-03 bằng cách sửa `candidateId` trong request).

### INTG-E2E-04 Trợ lý AI (chat) [BR-04, BR-05]
- [ ] Mở widget chat, gửi câu hỏi; thử gửi tin rỗng
- [ ] Ngắt mạng tới Gemini (hoặc cấu hình key sai), hỏi lại
- **Kỳ vọng**: Có câu trả lời; tin rỗng không gửi được; khi Gemini lỗi vẫn có câu trả lời dự phòng, không hiện lỗi hệ thống.

### INTG-E2E-05 Cấu hình và gửi thử Zalo ZNS [BR-06]
- [ ] Đăng nhập `admin@hr.local` → trang cấu hình Zalo → xem trạng thái
- [ ] Gửi thử tới `0912 345 678`; gửi thử với số rỗng; gửi thử với `abc`
- [ ] Đăng nhập NTD, mở URL trang cấu hình Zalo
- **Kỳ vọng**: Trạng thái hiển thị chế độ giả lập + 3 template; gửi thử thành công với số đã chuẩn hoá `84912345678`; số rỗng và `abc` báo số điện thoại không hợp lệ; NTD không truy cập được (403/ẩn menu).

### INTG-E2E-06 Health check khi mất cơ sở dữ liệu [BR-08]
- [ ] `docker compose up`, gọi `/health` và `/health/ready`
- [ ] `docker compose stop mysql`, gọi lại cả hai
- **Kỳ vọng**: Ban đầu cả hai 200; sau khi dừng MySQL `/health/ready` trả 503 `Unhealthy`, `/health` vẫn 200. Khởi động API khi MySQL chưa chạy → tiến trình dừng với exit code 1.

### INTG-E2E-07 Tác vụ nền định kỳ [BR-07]
- [ ] Trong DB: đặt một gói PRO `end_date = hôm qua`, một tin PUBLISHED `deadline = hôm qua`, một refresh token `is_revoked = 1`
- [ ] Khởi động lại API, chờ ~10 giây (vòng chạy đầu sau 5 giây)
- **Kỳ vọng**: Gói chuyển FREE với hạn mức FREE; tin chuyển CLOSED; token bị xoá; log có dòng "Background Worker: …".

### INTG-E2E-08 Log không chứa dữ liệu nhạy cảm — kiểm thử lại BUG-INTG-04 [BR-10]
- [ ] Đăng nhập với mật khẩu `P@ss-E2E-08`, đổi mật khẩu, yêu cầu đặt lại mật khẩu
- [ ] Tìm chuỗi `P@ss-E2E-08` và token đặt lại trong log console/file của API
- **Kỳ vọng**: Không tìm thấy.

### INTG-E2E-09 Thông báo lỗi thống nhất [BR-11]
- [ ] Ở môi trường Production (`ASPNETCORE_ENVIRONMENT=Production`), gây một lỗi 500 (vd. dừng MySQL rồi gọi API nghiệp vụ)
- [ ] Gửi một request NTD vào endpoint Admin với header `Accept-Language: en`
- **Kỳ vọng**: 500 chỉ có `SERVER_ERROR` + thông điệp chung, không lộ stack trace/chuỗi kết nối; 403 có thông điệp tiếng Anh.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `roles` | Super Admin (`system:config`, `job:manage`), NTD công ty A (gói PRO), NTD công ty B (gói FREE), 2 ứng viên (A có hồ sơ + kỹ năng "C#", B chưa có hồ sơ) |
| `company_subscriptions` | A: PRO còn hạn; B: FREE; C: PRO `end_date = hôm qua`; D: PRO `end_date = hôm nay`; E: PRO hết hạn đã xoá mềm |
| `jobs` | 10 tin PUBLISHED (công ty A, B), 1 CLOSED, 1 đã xoá mềm, 1 PUBLISHED quá hạn |
| `applications` | Ứng viên A nộp vào tin 1 của công ty A; ứng viên B nộp vào tin của công ty B |
| `refresh_tokens` | 1 đã thu hồi, 1 hết hạn 8 ngày, 1 hết hạn 3 ngày, 1 còn hạn |
| `users.password_reset_token` | 1 hết hạn, 1 còn hạn |
| `system_configs` | Không có Gemini key; Zalo: `ZaloEnabled = true`, `ZaloSimulationMode = true` |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ unit test mục 3 pass; `GeminiAiService` (phần gọi API/retry/dự phòng), `ZaloZnsService`, các bước worker, `DatabaseHealthCheck`, 3 behavior, `ExceptionHandlingMiddleware` đạt 100% line, ≥ 90% branch
- [ ] Toàn bộ integration test mục 4 pass; 8 endpoint AI/Zalo + 2 endpoint health đều có happy + ≥ 2 error path (health: happy + mất DB)
- [ ] FE spec mục 5 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] BUG-INTG-01..04 đã sửa, test 🐞 chuyển ✅
- [ ] Không test tự động nào gọi Gemini/Zalo thật (kiểm tra bằng handler giả lập chặn mọi host ngoài)
- [ ] Code được ít nhất 1 dev khác review

---

## 9. Open Questions

- [ ] **Hangfire không tồn tại**: GUIDE G1 và tài liệu cũ ghi "Hangfire background jobs", nhưng code đã thay bằng `HRBackgroundWorkerService` (`DependencyInjection.cs:139`) — không có dashboard, không retry, không chống chạy trùng khi scale nhiều instance. Cập nhật tài liệu kiến trúc, hay cần đưa Hangfire (hoặc khoá phân tán) trở lại?
- [ ] **Giới hạn `limit` của gợi ý việc làm**: hiện không chặn (`limit = 100000` quét toàn bộ tin). Test plan đề xuất 1..50, `≤ 0` → 6 (`INTG-IT-019`) — cần chốt.
- [ ] **Gemini API key nằm trên query string** (`?key=`): dễ lộ qua log proxy/HTTP client. Có chuyển sang header `x-goog-api-key` không?
- [ ] `ZaloZnsService` gọi `_httpClient.DefaultRequestHeaders.Clear()` trên HttpClient dùng chung — không an toàn khi gửi đồng thời; nên đặt header trên từng `HttpRequestMessage`. `_lastSentAt` là trường instance, mất khi service khởi tạo lại.
- [ ] `ZaloZnsStatusDto` trả OA ID/App ID mặc định cứng (`184920481029148`, `hr-portal-zalo-app`) khi chưa cấu hình — có nên trả rỗng để Admin biết chưa cấu hình?
- [ ] `ExceptionHandlingMiddleware` còn từ điển dịch thông điệp của hệ thống CRM cũ ("Số điện thoại khách hàng hoặc người thân…", "Nguồn giới thiệu…"); `LoggingBehavior` ghi tiền tố "HIS Request". Dọn dẹp không?
- [ ] `ForbiddenException` luôn bị đổi mã thành `FORBIDDEN` (mã riêng của exception bị mất, vd. hợp đồng `NOTIFICATION_FORBIDDEN`) — giữ nguyên hay trả mã của exception như các loại khác?
- [ ] **Nợ kỹ thuật (không phải test case)**: 22 khối `catch {}` rỗng nuốt lỗi; ~179 chỗ dùng `DateTime.Now` thay vì `IDateTimeProvider` (khó test theo thời gian, lệch múi giờ giữa `DateTime.Now`/`UtcNow` như ở worker dọn token). `DateTimeProvider`, `UrlSigner`, `LocalStorageService`, `SettingService` đang 0% — có cần test plan riêng?
- [ ] `ActivityLogBehavior` thuộc hạ tầng dùng chung nhưng đặc tả ở `log_activities/05-test-plan.md` để tránh trùng.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `AiController`, `ZaloController` và `/health`, `/health/ready` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi service/behavior/middleware trong phạm vi có unit test
- [ ] Mọi BR trong mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi lỗi ở Phụ lục A có test 🐞 tương ứng
- [ ] Manual E2E checklist cover hết luồng AI, Zalo, health, tác vụ nền, xử lý lỗi
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản | Hành vi đúng / Cách sửa | Test case liên quan | Trạng thái |
|----|--------|--------------------|----------|--------------------------|---------------------|-----------|
| `BUG-INTG-01` | Trung bình | `backend/src/HR.Infrastructure/Persistence/ApplicationDbContext.cs:168-175` | Mọi bản ghi mới có cột `IsActive` bị ép `IsActive = true` khi lưu → nghiệp vụ tạo bản ghi ở trạng thái không hoạt động (tài khoản chờ kích hoạt, cấu hình tắt sẵn…) bị lặng lẽ bật lên | Bỏ đoạn ép `true`; giá trị mặc định đặt ở entity/cấu hình cột (`HasDefaultValue(true)`) | `INTG-UT-047`, `INTG-UT-048` | Đã sửa |
| `BUG-INTG-02` | Thấp | `backend/src/HR.Infrastructure/Services/ZaloZnsService.cs:258-266` | `NormalizePhoneNumber` chỉ bỏ dấu cách/chấm/gạch và đổi tiền tố, không kiểm tra định dạng → `"abc"`, `"123"` được gửi (giả lập báo thành công, LIVE tốn lượt gọi Zalo) | Sau chuẩn hoá phải khớp `^84\d{9}$` (số di động VN), sai → `ErrorCode = 400`, `Mode = "ERROR"` | `INTG-UT-023`, `INTG-E2E-05` | Đã sửa |
| `BUG-INTG-03` | Cao | `backend/src/HR.API/Controllers/AiController.cs:122-134` | `generate-interview-questions` chỉ kiểm tra NTD sở hữu tin, không kiểm tra `candidateId` đã nộp vào tin → NTD gói PRO lấy được tên/hồ sơ (qua câu hỏi do AI sinh) của bất kỳ ứng viên nào trong hệ thống | **Đã sửa**: kiểm tra `Applications.Any(a => a.JobId == JobId && a.CandidateId == CandidateId)` (Admin bỏ qua), sai → 404 `NOT_FOUND` | `INTG-IT-016`, `INTG-E2E-03` | Đã sửa |
| `BUG-INTG-04` | Cao | `backend/src/HR.Application/Common/Behaviors/LoggingBehavior.cs:20` | `LogInformation("HIS Request: {Name} {@Request}", …)` ghi toàn bộ request ở mức Information (mặc định đang bật) → mật khẩu của `LoginCommand`, lệnh đổi/đặt lại mật khẩu, token đặt lại… nằm dạng rõ trong log | **Đã sửa**: chỉ ghi tên request (`{Name}`), không serialize `{@Request}` | `INTG-UT-053`, `INTG-E2E-08` | Đã sửa |
| `BUG-INTG-05` | Thấp | `backend/src/HR.Infrastructure/Services/GeminiAiService.cs:1102-1107` | `GetRecommendedJobsAsync` chỉ lọc `DeletedAt == null && Status == PUBLISHED`, không lọc `ExpiredAt` → tin đã quá hạn nhưng tác vụ nền chưa kịp đóng (tối đa 15 phút, hoặc khi worker lỗi) vẫn được gợi ý cho ứng viên | Thêm điều kiện `j.ExpiredAt == null \|\| j.ExpiredAt >= DateTime.Today` (đồng nhất với danh sách tin công khai) | `INTG-UT-016` | Đã sửa |
| `BUG-INTG-06` | Thấp | `frontend/src/app/features/applications/pages/EmployerAppManagePage.tsx:369-371` | Gói FREE bấm "AI Ranking" → API trả 403 `FORBIDDEN` nhưng khối `catch` chỉ hiện toast chung "Lỗi khi chạy AI Ranking. Vui lòng thử lại." — không báo cần gói PRO, không có link nâng cấp | Trong `catch` kiểm tra `err.response?.status === 403` / `error.code === 'FORBIDDEN'` → hiện thông báo cần nâng cấp gói kèm link tới trang gói dịch vụ | `INTG-FE-011`, `INTG-E2E-03` | Đã sửa |
| `BUG-INTG-07` | Thấp | `backend/src/HR.Application/Common/Behaviors/ValidationBehavior.cs:21-25` | Một `ValidationContext` dùng chung cho mọi validator của request; FluentValidation gom lỗi vào `context.Failures` nên khi có ≥ 2 validator mỗi lỗi xuất hiện 2 lần trong `ValidationException` (400 trả danh sách lỗi lặp) | Tạo `ValidationContext` riêng cho từng validator (hoặc `Distinct()` theo `PropertyName`+`ErrorMessage`) | `INTG-UT-051` | Đã sửa |
| `BUG-INTG-08` | Cao | `backend/src/HR.Application/Common/Behaviors/ValidationBehavior.cs:8`, `LoggingBehavior.cs:7`, `ActivityLogBehavior.cs:10`, `JobCacheInvalidationBehavior.cs:11` | Ràng buộc `where TRequest : IRequest<TResponse>`: với MediatR 14 lệnh không trả về giá trị (`IRequest`, `TResponse = Unit`) không thoả nên DI bỏ qua cả 4 behavior → validator không chạy (VD admin đặt lại mật khẩu `"abc"` vẫn `200`), không ghi log / nhật ký hoạt động, không xoá cache tin | Đổi ràng buộc thành `where TRequest : notnull` cho cả 4 behavior | `INTG-UT-070`, `INTG-UT-071`, `USER-IT-022` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | — | `INTG-IT-001`, `INTG-IT-002`, `INTG-IT-006`, `INTG-IT-008`, `INTG-IT-011`, `INTG-IT-020` | `INTG-E2E-02` |
| [BR-02] | `INTG-UT-018` | `INTG-IT-003` … `INTG-IT-005`, `INTG-IT-012`, `INTG-IT-014`, `INTG-IT-016`, `INTG-IT-017`, `INTG-IT-021`, `INTG-IT-023` | `INTG-E2E-01`, `INTG-E2E-03` |
| [BR-03] | — | `INTG-IT-012`, `INTG-IT-015`, `INTG-IT-017`, `INTG-IT-021`, `INTG-IT-022` | `INTG-E2E-03` |
| [BR-04] | — | `INTG-IT-007`, `INTG-IT-010`, `INTG-IT-013`, `INTG-IT-019`, `INTG-IT-023` | `INTG-E2E-02`, `INTG-E2E-04` |
| [BR-05] | `INTG-UT-001` … `INTG-UT-019` | `INTG-IT-001`, `INTG-IT-006`, `INTG-IT-009`, `INTG-IT-018` | `INTG-E2E-01`, `INTG-E2E-04` |
| [BR-06] | `INTG-UT-020` … `INTG-UT-030` | `INTG-IT-024` … `INTG-IT-029` | `INTG-E2E-05` |
| [BR-07] | `INTG-UT-031` … `INTG-UT-040` | — | `INTG-E2E-07` |
| [BR-08] | `INTG-UT-041` … `INTG-UT-043` | `INTG-IT-030` … `INTG-IT-032` | `INTG-E2E-06` |
| [BR-09] | `INTG-UT-044` … `INTG-UT-048` | — | — |
| [BR-10] | `INTG-UT-049` … `INTG-UT-057`, `INTG-UT-070`, `INTG-UT-071` | `INTG-IT-033`, `INTG-IT-041` | `INTG-E2E-08` |
| [BR-11] | `INTG-UT-058` … `INTG-UT-065` | `INTG-IT-033` … `INTG-IT-040` | `INTG-E2E-09` |
| [BR-12] | `INTG-UT-066` … `INTG-UT-069` | — | — |
