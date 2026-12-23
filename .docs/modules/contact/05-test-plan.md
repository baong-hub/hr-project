# 05 — Test Plan: Liên hệ & Hỗ trợ (Contact)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Liên hệ (form "Liên hệ" công khai: lưu yêu cầu, gửi email cho bộ phận hỗ trợ, giới hạn tần suất). Dev viết test/sửa code theo tài liệu; khi xong chỉ đổi ký hiệu ⏳/🐞 → ✅.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có `01-feature-spec.md` → `04-ui-spec.md`; test plan này là nguồn đặc tả hành vi (BR định nghĩa ở mục 2.1 theo code hiện tại).
> **Phạm vi code**:
> - `backend/src/HR.Application/Contact/SubmitContactRequestCommand.cs` (Command, `SubmitContactRequestValidator`, `SubmitContactRequestCommandHandler`, `SubmitContactRequestResult`).
> - `backend/src/HR.API/Controllers/ContactController.cs` (rate limit `AuthLimiter` cấu hình tại `backend/src/HR.API/Program.cs:127-139`).
> - Lưu trữ: entity `ContactRequest`, `backend/src/HR.Infrastructure/Persistence/Configurations/ContactRequestConfiguration.cs`.
> - FE: không có service riêng; trang `frontend/src/app/features/public/ContactPage.tsx` gọi thẳng `api.post('/contact')`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `CONT` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | `SubmitContactRequestCommandHandler`, `SubmitContactRequestValidator` | xUnit + FluentAssertions + NSubstitute, EF Core InMemory cho `IApplicationDbContext` | ✅ |
| Integration (BE) | `POST /api/v1/contact`: HTTP → DB, validation, rate limit | xUnit + WebApplicationFactory + Testcontainers MySQL | ✅ |
| Component (FE) | `ContactPage.tsx` (điền sẵn, chủ đề từ query, gửi, hiển thị lỗi) | Vitest + React Testing Library (mock `api.service`) | 🟡 (khuyến khích) |
| E2E | Gửi liên hệ khi là khách / đã đăng nhập; nhận email hỗ trợ | Manual theo checklist mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch**. Không có nhánh nào được miễn.
- Integration: endpoint duy nhất có ≥ 1 happy + các error path 400 (validation) và 429 (rate limit). Không có 401/403/404 vì endpoint công khai, không tham chiếu bản ghi.

**Mock/phụ thuộc chuẩn (unit)**: `IApplicationDbContext` (EF Core InMemory), `ICurrentUserService` (`UserId`, `ClientIp`), `IEmailService` (`SendEmailAsync` trả `bool`), `IConfiguration` (`Support:Email`, `Smtp:FromEmail`), `ILogger<SubmitContactRequestCommandHandler>`.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Gửi liên hệ không cần đăng nhập; giới hạn 20 yêu cầu/phút/IP (fixed window, không hàng đợi) → vượt trả 429. | `ContactController.cs:16-18`; `Program.cs:127-139` |
| [BR-02] | Validation: FullName bắt buộc ≤ 100; Email bắt buộc, đúng định dạng, ≤ 255; Phone tuỳ chọn ≤ 20, chỉ gồm số, `+ - ( )` và khoảng trắng; Topic ∈ {SUPPORT, SALES, REPORT, PRIVACY} (phân biệt hoa thường); Message bắt buộc, 10–4000 ký tự. Sai → 400 `VALIDATION_FAILED` kèm `details[]` theo trường. | `SubmitContactRequestCommand.cs:16-28` |
| [BR-03] | Lưu yêu cầu đã chuẩn hoá: trim họ tên/SĐT/nội dung, email trim + chữ thường; `UserId` = người đăng nhập (khách → null); lưu `IpAddress`; `Status = NEW`. | `SubmitContactRequestCommand.cs:47-59` |
| [BR-04] | Gửi email thông báo tới `Support:Email` (rỗng → `Smtp:FromEmail`); tiêu đề `[HR Portal][Liên hệ #{id}] {tên chủ đề tiếng Việt}` (chủ đề lạ → giữ nguyên mã); mọi giá trị người dùng nhập được HTML-encode trong nội dung. | `SubmitContactRequestCommand.cs:37-84` |
| [BR-05] | Gửi email thất bại hoặc chưa cấu hình email nhận → yêu cầu VẪN được lưu, trả `emailSent = false` và ghi log cảnh báo; response luôn `{ id, emailSent }`. | `SubmitContactRequestCommand.cs:67-91`; `ContactController.cs:21-22` |

### 2.2 Độ phủ hiện tại (unit + integration, đo 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `SubmitContactRequestCommandHandler` | 100% | |
| `SubmitContactRequestValidator` | 100% | Thiếu ca biên hợp lệ (đúng 100/10/4000/20 ký tự) |
| `SubmitContactRequestCommand`, `SubmitContactRequestResult` | 100% | |
| `ContactController` | 0% | Chưa có integration test |

Khoảng trống chính: tầng Application đã đủ; chưa có integration test nào cho `POST /api/v1/contact` (validation qua pipeline, lưu MySQL, rate limit) và chưa có test component trang Liên hệ.

---

## 3. Unit Tests (Backend)

Đường dẫn tương đối từ `backend/tests/`. Ca ✅ ghi `File::Method`; ca ⏳ ghi tên đề xuất, viết vào file đề xuất của mục.

### 3.1 `SubmitContactRequestCommandHandler`

**File**: `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `IEmailService`, `IConfiguration`, `ILogger`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CONT-UT-001` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_KhachChuaDangNhap_LuuYeuCauDaChuanHoaVaGuiEmailHoTro` | Khách (`UserId = 0`), IP `10.0.0.1`, có `Support:Email` và `Smtp:FromEmail`, chủ đề PRIVACY | Lưu 1 bản ghi đã trim, email chữ thường, `UserId = null`, `IpAddress = 10.0.0.1`, `Status = NEW`; gửi 1 email tới `support@hr.vn`, tiêu đề `[HR Portal][Liên hệ #{id}] Yêu cầu quyền dữ liệu (Nghị định 13)`, nội dung có email + SĐT; `EmailSent = true`, `Id` = id đã lưu | [BR-03][BR-04] | ✅ |
| `CONT-UT-002` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_NguoiDungDaDangNhap_GanUserId` | `UserId = 42` | Bản ghi `UserId = 42` | [BR-03] | ✅ |
| `CONT-UT-003` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_KhongCoSupportEmail_DungSmtpFromEmail` | Chỉ có `Smtp:FromEmail` | Email gửi tới `Smtp:FromEmail` | [BR-04] | ✅ |
| `CONT-UT-004` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_KhongCauHinhEmailNao_VanLuuNhungKhongGuiEmail` | Không cấu hình email nào | Vẫn lưu; không gọi `SendEmailAsync`; `EmailSent = false` | [BR-05] | ✅ |
| `CONT-UT-005` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_GuiEmailThatBai_TraVeEmailSentFalse` | `SendEmailAsync` trả `false` | Vẫn lưu; `EmailSent = false` | [BR-05] | ✅ |
| `CONT-UT-006` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_NoiDungChuaHtml_DuocMaHoaTrongEmail` | Họ tên `<b>Hacker</b>`, nội dung chứa `<script>`, chủ đề REPORT | Nội dung email chứa `&lt;script&gt;`, `&lt;b&gt;Hacker&lt;/b&gt;`, không chứa `<script>`; tiêu đề kết thúc "Báo cáo vi phạm / Tin giả mạo" | [BR-04] | ✅ |
| `CONT-UT-007` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_ChuDeKhongCoTrongDanhMuc_DungNguyenMaChuDe` | Gọi handler trực tiếp với Topic ngoài danh mục | Tiêu đề email dùng nguyên mã chủ đề | [BR-04] | ✅ |
| `CONT-UT-008` | `Handle_KhongGuiDuocEmail_GhiLogCanhBao` | [Theory] không cấu hình email / `SendEmailAsync` trả `false` | `ILogger` nhận 1 log mức Warning có Id yêu cầu; khi gửi thành công không có log Warning | [BR-05] | ✅ `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_KhongGuiDuocEmail_GhiLogCanhBao` |
| `CONT-UT-009` | `Handle_SupportEmailChiCoKhoangTrang_DungSmtpFromEmail` | `Support:Email = "   "`, có `Smtp:FromEmail` | Gửi tới `Smtp:FromEmail` | [BR-04] | ✅ `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_SupportEmailChiCoKhoangTrang_DungSmtpFromEmail` |
| `CONT-UT-010` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Handle_NoiDungChuaHtml_DuocMaHoaTrongEmail` | `Phone = null` (cùng test với `CONT-UT-006`) | Bản ghi `Phone = null`; email vẫn gửi 1 lần (không exception) | [BR-03][BR-04] | ✅ |

### 3.2 `SubmitContactRequestValidator`

**File**: `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CONT-UT-011` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Validate_DuLieuHopLe_KhongCoLoi` | [Theory] Topic SUPPORT, SALES, REPORT, PRIVACY | Không lỗi | [BR-02] | ✅ |
| `CONT-UT-012` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Validate_PhoneNull_HopLe` | `Phone = null` | Không lỗi | [BR-02] | ✅ |
| `CONT-UT-013` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Validate_DuLieuKhongHopLe_BaoLoiDungTruong` | [Theory] FullName rỗng; Email `khong-phai-email` / rỗng; Phone `abc-xyz` / 21 ký tự; Topic `support` / `OTHER`; Message rỗng / `ngắn` | Lỗi đúng trường tương ứng | [BR-02] | ✅ |
| `CONT-UT-014` | `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Validate_VuotDoDaiToiDa_BaoLoi` | FullName 101, Email > 255, Message 4001 ký tự | Lỗi trên `FullName`, `Email`, `Message` | [BR-02] | ✅ |
| `CONT-UT-015` | `Validate_DungGioiHan_HopLe` | FullName 100; Message đúng 10 và đúng 4000 ký tự; Phone 20 ký tự `"+84 (90) 123-45 678"` | Không lỗi | [BR-02] | ✅ `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Validate_DungGioiHan_HopLe` |
| `CONT-UT-016` | `Validate_TruongChiCoKhoangTrang_BaoLoi` | [Theory] FullName `"   "`; Message 12 dấu cách | Lỗi trên `FullName` / `Message` | [BR-02] | ✅ `HR.UnitTests/Contact/SubmitContactRequestCoverageTests.cs::Validate_TruongChiCoKhoangTrang_BaoLoi` |

---

## 4. Integration Tests (Backend)

**Setup**: `WebApplicationFactory` + Testcontainers MySQL; file đề xuất `backend/tests/HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs`; `ResetDatabaseAsync` mỗi test; thay `IEmailService` bằng fake ghi nhận cuộc gọi (cấu hình trả `true`/`false` theo ca); cấu hình `Support:Email = support@hr.test`. Ca rate limit dùng factory riêng (không chia sẻ cửa sổ đếm với test khác), tham khảo `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs`.

### 4.1 `POST /api/v1/contact` — AllowAnonymous, rate limit `AuthLimiter`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `CONT-IT-001` | Khách gửi hợp lệ | Không token; body `{fullName:" Nguyễn Văn A ", email:"User@Example.com", phone:"0901 234 567", topic:"SUPPORT", message:"Tôi cần hỗ trợ đăng nhập."}` | `200`, `data.id > 0`, `data.emailSent = true`; DB `contact_requests` 1 dòng: tên đã trim, email `user@example.com`, `user_id` NULL, `status = NEW`, `ip_address` có giá trị; fake email nhận 1 thư tới `support@hr.test` | [BR-01][BR-03][BR-04] | ✅ `HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs::Post_KhachGuiHopLe_Tra200VaLuuDb` |
| `CONT-IT-002` | Người dùng đã đăng nhập | Token ứng viên id 50 | `200`; DB `user_id = 50` | [BR-03] | ✅ `HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs::Post_NguoiDungDaDangNhap_GanUserId` |
| `CONT-IT-003` | Dữ liệu không hợp lệ | email `"abc"`, message `"ngắn"`, topic `"OTHER"` | `400`, `VALIDATION_FAILED`, `details[]` chứa `Email`, `Message`, `Topic`; DB không có bản ghi | [BR-02] | ✅ `HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs::Post_DuLieuKhongHopLe_Tra400VaKhongLuu` |
| `CONT-IT-004` | Nội dung quá dài so với cột DB | message 4001 ký tự | `400`, `VALIDATION_FAILED` (không phải 500 do vượt `varchar`) | [BR-02] | ✅ `HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs::Post_NoiDungQua4000KyTu_Tra400` |
| `CONT-IT-005` | Gửi email thất bại | Fake email trả `false` | `200`, `data.emailSent = false`; DB vẫn có bản ghi | [BR-05] | ✅ `HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs::Post_GuiEmailThatBai_Tra200EmailSentFalse` |
| `CONT-IT-006` | Vượt giới hạn tần suất | Cùng IP gửi 21 yêu cầu hợp lệ trong 1 phút | 20 yêu cầu đầu `200`; yêu cầu thứ 21 `429`; DB đúng 20 bản ghi | [BR-01] | ✅ `HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs::Post_Vuot20YeuCauMotPhut_Tra429` |
| `CONT-IT-007` | Body rỗng / JSON sai | Body `{}` | `400` (`VALIDATION_FAILED` hoặc lỗi binding), không 500 | [BR-02] | ✅ `HR.IntegrationTests/Contact/ContactControllerIntegrationTests.cs::Post_BodyRong_Tra400` |

---

## 5. Frontend Tests

Không có service FE riêng cho module (trang gọi trực tiếp `api.post('/contact', …)`). Kiểm thử ở mức component.

### 5.1 `ContactPage.tsx`

**File đề xuất**: `frontend/src/app/features/public/ContactPage.spec.tsx`   **Mock**: `api.service` (`post`), `authService.getUser`, router (`useSearchParams`)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `CONT-FE-001` | Khởi tạo form | `ContactPage_NguoiDungDaDangNhap_DienSanHoTenVaEmail` | `authService.getUser()` có `fullName`, `email` → ô Họ tên/Email được điền sẵn; khách → để trống | ✅ `frontend/src/app/features/public/ContactPage.spec.tsx::ContactPage_NguoiDungDaDangNhap_DienSanHoTenVaEmail` |
| `CONT-FE-002` | Chủ đề từ URL | `ContactPage_QueryTopic_ChonSanChuDe` | `?topic=sales` → chọn `SALES`; `?topic=abc` → `SUPPORT` | ✅ `frontend/src/app/features/public/ContactPage.spec.tsx::ContactPage_QueryTopic_ChonSanChuDe` |
| `CONT-FE-003` | Gửi thành công | `ContactPage_GuiThanhCong_HienMaYeuCau` | Gọi `api.post('/contact', formData, { headers: { 'X-Skip-Success-Toast': 'true', 'X-Skip-Error-Toast': 'true' } })`; hiển thị mã yêu cầu `#id`; `emailSent = false` → hiển thị thông điệp tương ứng | ✅ `frontend/src/app/features/public/ContactPage.spec.tsx::ContactPage_GuiThanhCong_HienMaYeuCau` |
| `CONT-FE-004` | Lỗi validation | `ContactPage_LoiValidation_HienChiTietTheoNhanTruong` | Response 400 có `error.details` → hiển thị "Nhãn trường: thông điệp" ghép lại | ✅ `frontend/src/app/features/public/ContactPage.spec.tsx::ContactPage_LoiValidation_HienChiTietTheoNhanTruong` |
| `CONT-FE-005` | Lỗi không có chi tiết | `ContactPage_LoiKhongCoChiTiet_HienThongBaoChung` | 429/500 không `details` → hiển thị `error.message` hoặc "Không thể gửi yêu cầu. Vui lòng thử lại." | ✅ `frontend/src/app/features/public/ContactPage.spec.tsx::ContactPage_LoiKhongCoChiTiet_HienThongBaoChung` |
| `CONT-FE-006` | Đang gửi | `ContactPage_DangGui_VoHieuHoaNutGui` | Trong lúc chờ API nút Gửi bị vô hiệu, không gửi trùng; xong thì bật lại | ✅ `frontend/src/app/features/public/ContactPage.spec.tsx::ContactPage_DangGui_VoHieuHoaNutGui` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu: `uv01@hr.test` (ứng viên), mật khẩu `Test@123`. Môi trường dev cấu hình `Support:Email` trỏ tới hộp thư dev (Mailpit/SMTP test).

### CONT-E2E-01 Khách gửi liên hệ (happy path) [BR-01, BR-03, BR-04]
- [ ] Mở `/contact` khi chưa đăng nhập.
- [ ] Nhập họ tên, email `Khach@Example.com`, SĐT `0901 234 567`, chủ đề "Tư vấn gói tuyển dụng", nội dung ≥ 10 ký tự → Gửi.
- [ ] Mở hộp thư hỗ trợ.
- **Kỳ vọng**: màn hình cảm ơn hiển thị mã yêu cầu `#id`; hộp thư hỗ trợ nhận email tiêu đề `[HR Portal][Liên hệ #id] Tư vấn gói tuyển dụng doanh nghiệp`, chứa email `khach@example.com` (chữ thường) và SĐT; DB `contact_requests` có bản ghi `status = NEW`, `user_id` NULL.

### CONT-E2E-02 Người dùng đã đăng nhập [BR-03]
- [ ] Đăng nhập `uv01@hr.test` → mở `/contact?topic=privacy`.
- **Kỳ vọng**: họ tên/email điền sẵn, chủ đề "Yêu cầu quyền dữ liệu (Nghị định 13)" được chọn; gửi xong DB `user_id` = id của uv01.

### CONT-E2E-03 Lỗi nhập liệu [BR-02]
- [ ] Gửi với email `abc`, nội dung `ngắn`, SĐT `abc-xyz`.
- **Kỳ vọng**: không gửi được; thông báo lỗi hiển thị theo từng trường (Email, Nội dung, Số điện thoại); không có bản ghi mới.

### CONT-E2E-04 Nội dung chứa HTML [BR-04]
- [ ] Gửi nội dung `<b>đậm</b><script>alert(1)</script> cần hỗ trợ`.
- **Kỳ vọng**: email hỗ trợ hiển thị nguyên văn ký tự `<b>`, `<script>` (đã mã hoá), không thực thi/định dạng.

### CONT-E2E-05 Email hỗ trợ lỗi [BR-05]
- [ ] Tắt SMTP (sai cấu hình) rồi gửi liên hệ hợp lệ.
- **Kỳ vọng**: người dùng vẫn thấy mã yêu cầu (kèm thông điệp email chưa gửi được nếu UI có); DB có bản ghi; log server có cảnh báo "email notification was not sent".

### CONT-E2E-06 Chống spam [BR-01]
- [ ] Từ một IP gửi liên tục 21 lần trong 1 phút (script hoặc Postman Runner).
- **Kỳ vọng**: lần 21 nhận `429`, trang hiển thị thông báo lỗi chung; sau 1 phút gửi lại được.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` | 1 ứng viên `uv01@hr.test` (id 50) cho ca đã đăng nhập |
| `contact_requests` | Rỗng trước mỗi test integration |
| Cấu hình | `Support:Email = support@hr.test`; biến thể chỉ có `Smtp:FromEmail`; biến thể không có email nào |
| Fake `IEmailService` | Trả `true` (mặc định) / `false` (ca gửi lỗi), ghi lại người nhận, tiêu đề, nội dung |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ ca ⏳ mục 3 đã viết và pass; Handler + Validator 100% line, ≥ 90% branch.
- [ ] Endpoint `POST /api/v1/contact` có đủ ca mục 4 pass trên Testcontainers MySQL (happy, 400, 429, email lỗi).
- [ ] Test component `ContactPage` (khuyến khích) pass.
- [ ] Checklist E2E mục 6 pass 100%.
- [ ] Không có `console.error` ở FE khi gửi liên hệ thành công.
- [ ] Code review bởi ít nhất 1 dev khác; Open Question mục 9 đã có quyết định.

---

## 9. Open Questions

- [ ] **Chưa có màn hình xử lý yêu cầu liên hệ**: `contact_requests.status` luôn `NEW`, không có API/admin page để xem, đổi trạng thái, phản hồi. Có cần bổ sung (khi đó thêm endpoint + test case vào tài liệu này)?
- [ ] **Không gửi email xác nhận cho người gửi** — có cần (lưu ý chống lạm dụng gửi mail tới địa chỉ bất kỳ)?
- [ ] **Độ dài nội dung kiểm tra trước khi trim**: `MinimumLength(10)` áp lên chuỗi gốc, handler mới `Trim()` → nội dung `" a        "` qua validation nhưng lưu thành `"a"`. Có chuẩn hoá trim trước khi validate?
- [ ] **Rate limit dùng chung policy `AuthLimiter`** (20/phút/IP) với đăng nhập/đăng ký: người dùng spam form liên hệ có thể tự khoá luôn chức năng đăng nhập trên cùng IP (và ngược lại). Có tách policy riêng (ví dụ 5/phút) không?
- [ ] **Không có CAPTCHA**: endpoint công khai có thể bị bot gửi hàng loạt từ nhiều IP. Có bổ sung CAPTCHA/honeypot?
- [ ] **`IEmailService.SendEmailAsync` ném exception** (thay vì trả `false`): handler không bắt → HTTP 500 dù yêu cầu đã được lưu. Xác nhận `EmailService` luôn bắt lỗi nội bộ, hoặc bọc try/catch trong handler.
- [ ] Chủ đề REPORT trùng chức năng với module Báo cáo vi phạm (`violation_reports`) — có chuyển tiếp/gộp không?
- [ ] `CreatedAt = DateTime.Now` không qua `IDateTimeProvider` và bị `SaveChangesAsync` ghi đè (nợ kỹ thuật chung).

---

## 10. Checklist hoàn thành

- [ ] Endpoint trong `ContactController` có integration test (happy + 400 + 429)
- [ ] Handler và Validator có unit test cho mọi rule
- [ ] Mọi Business Rule mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Không có chuyển trạng thái trong phạm vi hiện tại (Status chỉ NEW) — cập nhật khi có màn hình xử lý
- [ ] Manual E2E checklist cover khách, người đăng nhập, lỗi, chống spam
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

Chưa ghi nhận lỗi nào cho module này (Phụ lục G2 không có mục CONT). Các điểm nghi vấn được ghi ở mục 9 để chốt trước khi chuyển thành `BUG-CONT-NN`.

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| — | — | — | — | — | — | — |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | — (rate limit ở tầng HTTP) | `CONT-IT-001`, `006` | `CONT-E2E-01`, `06` |
| [BR-02] | `CONT-UT-011`–`016` | `CONT-IT-003`, `004`, `007` | `CONT-E2E-03` |
| [BR-03] | `CONT-UT-001`, `002`, `010` | `CONT-IT-001`, `002` | `CONT-E2E-01`, `02` |
| [BR-04] | `CONT-UT-001`, `003`, `006`, `007`, `009`, `010` | `CONT-IT-001` | `CONT-E2E-01`, `04` |
| [BR-05] | `CONT-UT-004`, `005`, `008` | `CONT-IT-005` | `CONT-E2E-05` |
