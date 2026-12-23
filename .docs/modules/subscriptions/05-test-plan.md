# 05 — Test Plan: Gói dịch vụ & Thanh toán (Subscriptions)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Gói dịch vụ (danh mục gói, gói hiện tại, tạo đơn thanh toán VietQR, webhook kích hoạt gói, áp hạn mức gói). Dev viết test/sửa code theo tài liệu; khi xong chỉ đổi ký hiệu ⏳/🐞 → ✅.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có `01-feature-spec.md` → `04-ui-spec.md`; test plan này là nguồn đặc tả hành vi (BR định nghĩa ở mục 2.1 theo code hiện tại + yêu cầu bảo mật thanh toán).
> **Phạm vi code**:
> - `backend/src/HR.Application/Subscriptions/**`: `Commands/CreateCheckout` (Command + Handler, Validator), `Commands/HandlePaymentWebhook`, `Queries/GetAvailablePlans`, `Queries/GetCurrentSubscription`, `Dtos/SubscriptionDtos.cs`.
> - `backend/src/HR.Application/Common/Helpers/SubscriptionLimitHelper.cs` (gói hiệu lực, hạn mức tin/AI/lượt mở khoá).
> - `backend/src/HR.Domain/Rules/SubscriptionPlanCatalog.cs` (`PlanLimits`, giá, giảm giá năm).
> - `backend/src/HR.API/Controllers/SubscriptionsController.cs`.
> - FE: `frontend/src/app/core/services/subscription.service.ts` (trang dùng: `frontend/src/app/features/public/PricingPage.tsx`).
> - Ngoài phạm vi (chỉ tham chiếu E2E): hạ cấp gói hết hạn trong `HR.Infrastructure/Services/HRBackgroundWorkerService.cs` (thuộc test plan `integrations`).

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `SUB` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Handler, Validator, `SubscriptionPlanCatalog`, `SubscriptionLimitHelper` | xUnit + FluentAssertions + NSubstitute, EF Core InMemory cho `IApplicationDbContext` | ✅ |
| Integration (BE) | Full endpoint `SubscriptionsController`: HTTP → DB (kể cả webhook ẩn danh có chữ ký) | xUnit + WebApplicationFactory + Testcontainers MySQL | ✅ |
| Unit (FE) | `subscription.service.ts` (`getPlans`, `getCurrentSubscription`, `createCheckout`, `planCode`) | Vitest (mock `api.service`) | ✅ |
| E2E | Xem bảng giá → thanh toán VietQR (giả lập webhook) → gói được kích hoạt → hạn mức áp dụng | Manual theo checklist mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator + Catalog + Helper: **100% line, ≥ 90% branch**. Không có nhánh nào được miễn.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (riêng `GET /plans` công khai, không tham số: 1 happy + kiểm tra truy cập ẩn danh).
- FE: mỗi method/hàm export ≥ 1 test.

**Mock/phụ thuộc chuẩn (unit)**: `IApplicationDbContext` (EF Core InMemory), `ICurrentUserService`, `IConfiguration` (`Frontend:BaseUrl`, `FRONTEND_URL`, `Payment:WebhookSecret`, `PAYMENT_WEBHOOK_SECRET`), `IIntegrationSettings` (`SystemConfigKeys.PaymentWebhookSecret`), `IEmailService`, `ILogger<HandlePaymentWebhookCommandHandler>`. Chữ ký webhook: `HMAC-SHA256(secret, "{OrderId}|{Amount}|{Status}")` dạng hex thường.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Danh mục gói là nguồn duy nhất cho giá và hạn mức: FREE 0đ / 3 tin / 10 lượt mở hồ sơ / 1 tài khoản / không AI; PRO 1.990.000đ / 15 / 100 / 5 / AI; BUSINESS 4.990.000đ / 50 / 500 / 15 / AI; ENTERPRISE 9.990.000đ / 9999 / 2500 / 50 / AI. Gói không xác định → hạn mức FREE. | `SubscriptionPlanCatalog.cs:24-34`; `GetAvailablePlansQuery.cs:79-88` |
| [BR-02] | Tổng tiền N tháng = đơn giá × N; từ 12 tháng giảm 20% (làm tròn tới đồng). Số tháng mua hợp lệ là 1–24 (validator, handler, webhook phải thống nhất). | `SubscriptionPlanCatalog.cs:36-55`; `CreateCheckoutCommand.cs:40`; `CreateCheckoutValidator.cs:16-17` |
| [BR-03] | Tạo đơn: chỉ NTD đang hoạt động đã liên kết công ty còn tồn tại (khác → 400 `COMPANY_REQUIRED`); không thanh toán gói FREE / gói ngoài danh mục (validator → 400 `VALIDATION_FAILED`; handler → 400 `INVALID_PLAN`). | `CreateCheckoutCommand.cs:23-37`; `CreateCheckoutValidator.cs` |
| [BR-04] | Kết quả đơn: `OrderId` dạng `HR_SUB_{companyId}_{unixSeconds}_{PLAN}` và DUY NHẤT cho mỗi lần tạo; QR VietQR chứa số tiền + mã đơn; `PaymentUrl` = `<Frontend:BaseUrl → FRONTEND_URL → http://localhost:5173>/pricing?orderId=…`; nội dung chuyển khoản ≤ 50 ký tự; hết hạn sau 30 phút; KHÔNG trả chữ ký webhook về client. | `CreateCheckoutCommand.cs:40-67` |
| [BR-05] | Webhook xác thực fail-closed: secret lấy theo thứ tự Cấu hình hệ thống → `Payment:WebhookSecret` → `PAYMENT_WEBHOOK_SECRET`, không có → từ chối (exception, không kích hoạt); hợp lệ khi header `X-Webhook-Secret` khớp HOẶC chữ ký HMAC khớp (Amount dạng nguyên hoặc thập phân, không phân biệt hoa thường); sai → 401 `INVALID_WEBHOOK_SIGNATURE`. | `HandlePaymentWebhookCommand.cs:35-65` |
| [BR-06] | Chỉ `Status` = `PAID` hoặc `SUCCESS` (phân biệt hoa thường) mới kích hoạt; trạng thái khác → trả `false`, không đổi dữ liệu. | `HandlePaymentWebhookCommand.cs:67-71` |
| [BR-07] | Webhook kiểm tra: mã đơn đúng định dạng (400 `INVALID_ORDER_ID`); số tiền khớp đúng giá N tháng (1–24) của gói trả phí (400 `INVALID_PAYMENT_AMOUNT`); công ty tồn tại và chưa xoá (404 `COMPANY_NOT_FOUND`). | `HandlePaymentWebhookCommand.cs:73-96` |
| [BR-08] | Kích hoạt: chưa có gói → tạo gói hạn N tháng từ hôm nay; gói còn hạn → cộng nối tiếp từ `EndDate`; gói hết hạn → tính từ hôm nay; hạn mức cập nhật theo gói mới; lưu `LastPaymentOrderId`; gửi email xác nhận cho NTD của công ty (nếu có). | `HandlePaymentWebhookCommand.cs:114-172` |
| [BR-09] | Idempotent: mỗi `OrderId` được ghi nhận đúng 1 lần bất kể thứ tự webhook đến; gửi lại cùng mã đơn → trả `true` (để cổng ngừng retry), không gia hạn thêm, không gửi email. | `HandlePaymentWebhookCommand.cs:98-112` |
| [BR-10] | Gói hiện tại: không phải NTD → 404 `EMPLOYER_NOT_FOUND`; chưa liên kết công ty → 400 `COMPANY_REQUIRED`; chưa có gói → tạo đúng MỘT gói FREE hạn 1 năm; hạn mức trả về = gói hiệu lực (hết hạn → FREE); `IsActive` tới hết ngày `EndDate`; đếm tin đang mở và lượt mở khoá trong tháng. | `GetCurrentSubscriptionQuery.cs` |
| [BR-11] | Áp hạn mức: gói hiệu lực = gói có `EndDate ≥ hôm nay`, lấy `EndDate` muộn nhất, không có → FREE; tin đang mở = PUBLISHED/PENDING_REVIEW/PAUSED chưa xoá, vượt → 403 `PLAN_JOB_LIMIT_REACHED`; AI khi gói không có → 403 `PLAN_AI_NOT_INCLUDED`; lượt mở khoá đếm từ ngày 1 của tháng; số tài khoản tuyển dụng theo `MaxRecruiters`. | `SubscriptionLimitHelper.cs` |

### 2.2 Độ phủ hiện tại (unit + integration, đo 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `CreateCheckoutCommandHandler`, `CreateCheckoutValidator` | 100% | Validator cho phép 1–36 tháng (BUG-SUB-03) |
| `HandlePaymentWebhookCommandHandler` | 100% | Chống replay theo timestamp sai (BUG-SUB-01) |
| `GetAvailablePlansQueryHandler`, `GetCurrentSubscriptionQueryHandler` | 100% | Thiếu ca công ty đã ẩn (BUG-SUB-02) |
| `SubscriptionLimitHelper`, `SubscriptionPlanCatalog`, `PlanLimits` | 100% | Catalog chỉ được phủ gián tiếp |
| `CreateCheckoutRequest` (DTO) | 66.6% | |
| `SubscriptionsController` | 27.7% | Chỉ có kiểm tra truy cập ẩn danh `GET /plans` trong ma trận RBAC |

Khoảng trống chính: line đã 100% ở Application nhưng 3 lỗi nghiệp vụ chưa có ca đúng; chưa có integration test cho `current`, `checkout`, `webhook`; FE service chưa có spec.

---

## 3. Unit Tests (Backend)

Đường dẫn tương đối từ `backend/tests/`. Ca ✅ ghi `File::Method`; ca ⏳/🐞 ghi tên đề xuất, viết vào file đề xuất của mục.

### 3.1 `SubscriptionPlanCatalog`

**File đề xuất**: `HR.UnitTests/Subscriptions/SubscriptionPlanCatalogTests.cs`   **Phụ thuộc**: không (static)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SUB-UT-001` | `Get_MoiGoi_TraDungGiaVaHanMuc` | [Theory] FREE, PRO, BUSINESS, ENTERPRISE | Giá/MaxJobs/MaxCvViews/MaxRecruiters/AiScreening đúng bảng [BR-01] | [BR-01] | ✅ `HR.UnitTests/Subscriptions/SubscriptionPlanCatalogTests.cs::Get_MoiGoi_TraDungGiaVaHanMuc` |
| `SUB-UT-002` | `Get_GoiNgoaiDanhMuc_TraHanMucFree` | `(SubscriptionPlan)99` | Trả `Free` | [BR-01] | ✅ `HR.UnitTests/Subscriptions/SubscriptionPlanCatalogTests.cs::Get_GoiNgoaiDanhMuc_TraHanMucFree` |
| `SUB-UT-003` | `TotalPrice_TheoSoThang_GiamGia20TuThang12` | [Theory] PRO 1 → 1.990.000; 11 → 21.890.000; 12 → 19.104.000; 24 → 38.208.000 | Đúng số tiền | [BR-02] | ✅ `HR.UnitTests/Subscriptions/SubscriptionPlanCatalogTests.cs::TotalPrice_TheoSoThang_GiamGia20TuThang12` |
| `SUB-UT-004` | `MonthsForAmount_SoTienKhopGia_TraSoThang` | [Theory] PRO 1.990.000 → 1; 19.104.000 → 12; 38.208.000 → 24 | Đúng số tháng | [BR-02] | ✅ `HR.UnitTests/Subscriptions/SubscriptionPlanCatalogTests.cs::MonthsForAmount_SoTienKhopGia_TraSoThang` |
| `SUB-UT-005` | `MonthsForAmount_GoiFreeHoacSoTienLechHoacQua24Thang_TraNull` | [Theory] FREE bất kỳ; PRO 1.990.001; PRO giá 25 tháng | `null` | [BR-02] | ✅ `HR.UnitTests/Subscriptions/SubscriptionPlanCatalogTests.cs::MonthsForAmount_GoiFreeHoacSoTienLechHoacQua24Thang_TraNull` |

### 3.2 `GetAvailablePlansQueryHandler`

**File**: `HR.UnitTests/Subscriptions/SubscriptionsTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SUB-UT-006` | `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::GetAvailablePlansQuery_ShouldReturn4PlansWithCorrectPricing` | Gọi handler | 4 gói FREE→ENTERPRISE, giá đúng | [BR-01] | ✅ |
| `SUB-UT-007` | `GetAvailablePlans_HanMucMoiGoi_KhopDanhMucGoi` | Gọi handler | Với mỗi gói: MaxJobs/MaxCvViews/MaxRecruiters/AiScreening = `SubscriptionPlanCatalog.Get(plan)`; Highlights không rỗng | [BR-01] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::GetAvailablePlans_HanMucMoiGoi_KhopDanhMucGoi` |

### 3.3 `CreateCheckoutValidator`

**File**: `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SUB-UT-008` | `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Should_Have_Error_When_Request_Is_Null` | `Request = null` | Lỗi trên `Request` | [BR-03] | ✅ |
| `SUB-UT-009` | `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Should_Have_Error_When_Plan_Is_Free` | `Plan = FREE` | Lỗi trên `Request.Plan` | [BR-03] | ✅ |
| `SUB-UT-010` | `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Should_Have_Error_When_Months_Is_Invalid` | `Months = 0` | Lỗi trên `Request.Months` | [BR-02] | ✅ |
| `SUB-UT-011` | `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Should_Pass_When_Command_Is_Valid` | PRO, hợp lệ | Không lỗi | [BR-03] | ✅ |
| `SUB-UT-012` | `Validate_GoiNgoaiEnum_BaoLoi` | `Plan = (SubscriptionPlan)99` | Lỗi trên `Request.Plan` | [BR-03] | ✅ `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Validate_GoiNgoaiEnum_BaoLoi` |
| `SUB-UT-013` | `Validate_SoThangBien_HopLe` | [Theory] Months 1, 24 | Không lỗi | [BR-02] | ✅ `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Validate_SoThangBien_HopLe` |
| `SUB-UT-014` | `Validate_SoThangLonHon24_BaoLoi` | [Theory] Months 25, 30, 36 | Lỗi trên `Request.Months` (message "Số tháng đăng ký phải từ 1 đến 24 tháng.") | [BR-02] | ✅ `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Validate_SoThangLonHon24_BaoLoi` |
| `SUB-UT-015` | `Validate_SoThangAm_BaoLoi` | Months -1 | Lỗi trên `Request.Months` | [BR-02] | ✅ `HR.UnitTests/Subscriptions/CreateCheckoutValidatorTests.cs::Validate_SoThangAm_BaoLoi` |

### 3.4 `CreateCheckoutCommandHandler`

**File**: `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `IConfiguration`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SUB-UT-016` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_KhongPhaiNhaTuyenDung_NemCompanyRequired` | User không có Employer | `BadRequestException` `COMPANY_REQUIRED` | [BR-03] | ✅ |
| `SUB-UT-017` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_NhaTuyenDungDaBiXoa_NemCompanyRequired` | Employer đã xoá mềm | `BadRequestException` `COMPANY_REQUIRED` | [BR-03] | ✅ |
| `SUB-UT-018` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_ChuaLienKetCongTy_NemCompanyRequired` | Employer `CompanyId = null` | `BadRequestException` `COMPANY_REQUIRED` | [BR-03] | ✅ |
| `SUB-UT-019` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_CongTyKhongTonTai_NemCompanyRequired` | `CompanyId` trỏ tới công ty không tồn tại | `BadRequestException` `COMPANY_REQUIRED` | [BR-03] | ✅ |
| `SUB-UT-020` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_GoiMienPhiHoacKhongHopLe_NemInvalidPlan` | [Theory] FREE, `(SubscriptionPlan)99` | `BadRequestException` `INVALID_PLAN` | [BR-03] | ✅ |
| `SUB-UT-021` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_HopLe_TinhTienTheoSoThangDaChan` | [Theory] (PRO,1)→1.990.000; (PRO,12)→19.104.000; (BUSINESS,0)→1 tháng; (ENTERPRISE,-5)→1 tháng; (PRO,30)→24 tháng | `Months`, `AmountVnd` đúng (handler kẹp phòng thủ 1–24 khi bị gọi ngoài pipeline validation) | [BR-02] | ✅ |
| `SUB-UT-022` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_KhongTraVeChuKyWebhook_KhongLoThongTinBiMat` | Đơn hợp lệ | DTO không chứa chữ ký/secret | [BR-04] | ✅ |
| `SUB-UT-023` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_DuongDanThanhToan_UuTienCauHinhFrontend` | [Theory] `Frontend:BaseUrl` có `/` cuối; chỉ `FRONTEND_URL`; không cấu hình | Prefix `https://hr.vn/pricing?orderId=`, `https://fe.hr.vn/pricing?orderId=`, `http://localhost:5173/pricing?orderId=` | [BR-04] | ✅ |
| `SUB-UT-024` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_NoiDungChuyenKhoan_ToiDa50KyTu` | [Theory] tên công ty ngắn / rất dài | `Description.Length ≤ 50` | [BR-04] | ✅ |
| `SUB-UT-025` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_DonVuaTao_WebhookChapNhanVaKichHoatDungSoThang` | Tạo đơn rồi gửi webhook đúng OrderId/AmountVnd | Webhook chấp nhận, gia hạn đúng `Months` | [BR-02][BR-04] | ✅ |
| `SUB-UT-026` | `CreateCheckout_HopLe_QrChuaSoTienVaMaDonHetHan30Phut` | Đơn PRO 1 tháng | `OrderId` khớp `^HR_SUB_{companyId}_\d+_PRO_[0-9a-f]{8}$` (hậu tố ngẫu nhiên từ bản sửa BUG-SUB-01); `QrCodeUrl` chứa `amount=1990000` và `addInfo=<OrderId escape>`; `ExpireAt` ≈ now + 30 phút | [BR-04] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_HopLe_QrChuaSoTienVaMaDonHetHan30Phut` |
| `SUB-UT-027` | `CreateCheckout_HaiDonLienTiepCungGiay_MaDonKhacNhau` | Gọi 2 lần liên tiếp (cùng giây, cùng gói) | 2 `OrderId` khác nhau | [BR-04][BR-09] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::CreateCheckout_HaiDonLienTiepCungGiay_MaDonKhacNhau` |

### 3.5 `HandlePaymentWebhookCommandHandler`

**File**: `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs`, `HR.UnitTests/Subscriptions/SubscriptionsTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IEmailService`, `IConfiguration`, `ILogger`, `IIntegrationSettings`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SUB-UT-028` | `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::HandlePaymentWebhook_WithoutValidSignatureOrSecret_ShouldThrowUnauthorized` | Không header, chữ ký sai | `UnauthorizedException` `INVALID_WEBHOOK_SIGNATURE`; không tạo gói | [BR-05] | ✅ |
| `SUB-UT-029` | `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::HandlePaymentWebhook_WithValidHmacSignature_ShouldActivateSubscription` | Chữ ký HMAC đúng | Kích hoạt gói | [BR-05][BR-08] | ✅ |
| `SUB-UT-030` | `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::HandlePaymentWebhook_WithValidSecretHeader_ShouldActivateSubscription` | Header secret đúng, không chữ ký | Kích hoạt gói | [BR-05] | ✅ |
| `SUB-UT-031` | `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::HandlePaymentWebhook_WhenSecretNotConfigured_ShouldFailClosed` | Không cấu hình secret ở đâu cả | Ném exception (`InvalidOperationException`); không kích hoạt | [BR-05] | ✅ |
| `SUB-UT-032` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_SecretTrongCauHinhHeThong_UuTienHonFileCauHinh` | Secret DB ≠ secret file | Header bằng secret file → `UnauthorizedException`; header `"  secret_tu_db  "` (có khoảng trắng) → chấp nhận | [BR-05] | ✅ |
| `SUB-UT-033` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_CauHinhHeThongTrong_DungSecretBienMoiTruong` | DB rỗng, chỉ `PAYMENT_WEBHOOK_SECRET` | Dùng secret biến môi trường | [BR-05] | ✅ |
| `SUB-UT-034` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_ChuKySoTienDangThapPhan_DuocChapNhan` | Chữ ký tính trên `Amount` dạng gốc `1990000.00`, hex viết HOA | Chấp nhận | [BR-05] | ✅ |
| `SUB-UT-035` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_ChuKyKyBangSecretKhac_NemUnauthorized` | Ký bằng secret khác | `UnauthorizedException` `INVALID_WEBHOOK_SIGNATURE` | [BR-05] | ✅ |
| `SUB-UT-036` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_ChuKyDungNhungSuaSoTien_NemUnauthorized` | Ký đúng rồi sửa `Amount` | `UnauthorizedException` | [BR-05] | ✅ |
| `SUB-UT-037` | `HandlePaymentWebhook_ChuKyCoKhoangTrangDauCuoi_DuocChapNhan` | Chữ ký HMAC đúng nhưng có khoảng trắng đầu/cuối, không header | Chấp nhận (chữ ký được trim) | [BR-05] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_ChuKyCoKhoangTrangDauCuoi_DuocChapNhan` |
| `SUB-UT-038` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_TrangThaiKhongPhaiDaThanhToan_TraFalseVaKhongKichHoat` | [Theory] `FAILED`, `CANCELLED`, `paid` | Trả `false`; không tạo/gia hạn gói; không gửi email | [BR-06] | ✅ |
| `SUB-UT-039` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_TrangThaiSuccess_DuocKichHoat` | `Status = SUCCESS` | Kích hoạt | [BR-06] | ✅ |
| `SUB-UT-040` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_MaDonSaiDinhDang_NemInvalidOrderId` | [Theory] `ABC`, `HR_SUB_7_1000`, `HR_SUB_x_1000_PRO`, `HR_SUB_7_abc_PRO`, `HR_SUB_7_1000_GOLD` | `BadRequestException` `INVALID_ORDER_ID` | [BR-07] | ✅ |
| `SUB-UT-041` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_SoTienKhongKhopGoi_NemInvalidPaymentAmount` | [Theory] gói FREE; mã gói số 99; lệch 1 đồng; 3.000.000; số âm | `BadRequestException` `INVALID_PAYMENT_AMOUNT` | [BR-07] | ✅ |
| `SUB-UT-042` | `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::HandlePaymentWebhook_WhenAmountDoesNotMatchPlan_ShouldThrowBadRequest` | ENTERPRISE trả 1.000đ | `BadRequestException` | [BR-07] | ✅ |
| `SUB-UT-043` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_CongTyKhongTonTaiHoacDaXoa_NemNotFound` | [Theory] không seed / seed đã xoá mềm | `NotFoundException` `COMPANY_NOT_FOUND` | [BR-07] | ✅ |
| `SUB-UT-044` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_Tra12Thang_KichHoat12ThangVoiGiaGiam` | ENTERPRISE trả đúng giá 12 tháng | Hạn 12 tháng, hạn mức ENTERPRISE | [BR-02][BR-08] | ✅ |
| `SUB-UT-045` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_GoiConHan_GiaHanNoiTiepNgayHetHan` | Gói còn 15 ngày | `EndDate` = EndDate cũ + N tháng | [BR-08] | ✅ |
| `SUB-UT-046` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_GoiDaHetHan_TinhTuHomNay` | Gói đã hết hạn | `EndDate` = hôm nay + N tháng | [BR-08] | ✅ |
| `SUB-UT-047` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_MaDonCuKhongDungDinhDang_VanXuLyDonMoi` | `LastPaymentOrderId = "MANUAL"` | Xử lý đơn mới, cập nhật `LastPaymentOrderId` | [BR-08][BR-09] | ✅ |
| `SUB-UT-048` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_CoNhaTuyenDung_GuiEmailXacNhan` | Công ty có NTD có email | `SendEmailAsync` 1 lần tới email NTD | [BR-08] | ✅ |
| `SUB-UT-049` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_KhongCoNhaTuyenDung_KhongGuiEmail` | Công ty không có NTD | Không gửi email, vẫn trả `true` | [BR-08] | ✅ |
| `SUB-UT-050` | `HandlePaymentWebhook_DoiGoiKhiConHan_CapNhatHanMucTheoGoiMoi` | Đang PRO còn hạn, thanh toán BUSINESS 1 tháng | `PlanName = BUSINESS`, hạn mức BUSINESS, `EndDate` nối tiếp | [BR-08] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_DoiGoiKhiConHan_CapNhatHanMucTheoGoiMoi` |
| `SUB-UT-051` | `HR.UnitTests/Subscriptions/SubscriptionsTests.cs::HandlePaymentWebhook_WhenReplayed_ShouldNotExtendSubscriptionTwice` | Gửi cùng webhook 2 lần | Lần 2 trả `true`, `EndDate` không đổi | [BR-09] | ✅ |
| `SUB-UT-052` | `HandlePaymentWebhook_DonDaXuLyHoacCuHon_BoQuaVaKhongGiaHan` | InlineData `HR_SUB_7_1000_PRO` (cùng mã đơn đã xử lý) | Trả `true`, `EndDate` không đổi, không gửi email | [BR-09] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_DonDaXuLyHoacCuHon_BoQuaVaKhongGiaHan` |
| `SUB-UT-053` | `HandlePaymentWebhook_DonCuHonChuaTungXuLy_VanGiaHan` | Đã xử lý `HR_SUB_7_1000_PRO`; webhook `HR_SUB_7_999_PRO` (đơn khác, chưa xử lý, đúng giá) | Trả `true`, gia hạn thêm N tháng, gửi email | [BR-09] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_DonCuHonChuaTungXuLy_VanGiaHan` |
| `SUB-UT-054` | `HandlePaymentWebhook_DonCuDaXuLyGuiLaiSauDonMoi_KhongGiaHanLanHai` | Xử lý 999 → 1000 → 999 (retry) | Chỉ gia hạn 2 lần (999, 1000); lần retry trả `true`, không email | [BR-09] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_DonCuDaXuLyGuiLaiSauDonMoi_KhongGiaHanLanHai` |
| `SUB-UT-055` | `HandlePaymentWebhook_HaiDonKhacGoiCungGiay_GhiNhanCaHai` | `HR_SUB_7_1000_PRO` rồi `HR_SUB_7_1000_BUSINESS` (cùng timestamp) | Cả 2 đơn được ghi nhận | [BR-09] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::HandlePaymentWebhook_HaiDonKhacGoiCungGiay_GhiNhanCaHai` |

### 3.6 `GetCurrentSubscriptionQueryHandler`

**File**: `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SUB-UT-056` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_KhongPhaiNhaTuyenDung_NemNotFound` | User không có Employer | `NotFoundException` `EMPLOYER_NOT_FOUND` | [BR-10] | ✅ |
| `SUB-UT-057` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_ChuaLienKetCongTy_NemCompanyRequired` | Employer `CompanyId = null` | `BadRequestException` `COMPANY_REQUIRED` | [BR-10] | ✅ |
| `SUB-UT-058` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_ChuaCoGoi_TuTaoGoiFreeMotNam` | Công ty chưa có gói | Tạo gói FREE hạn 1 năm, hạn mức FREE, `IsActive = true` | [BR-10] | ✅ |
| `SUB-UT-059` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_GoiProConHan_DemTinDangMoVaLuotMoKhoaTrongThang` | PRO còn hạn; tin nhiều trạng thái; lượt mở khoá tháng này và tháng trước | `CurrentJobCount` chỉ tin đang mở; `CurrentCvViews` chỉ tháng này; hạn mức PRO; `DaysRemaining` đúng | [BR-10][BR-11] | ✅ |
| `SUB-UT-060` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_GoiProDaHetHan_ApDungHanMucFreeVaKhongConHieuLuc` | PRO hết hạn hôm qua | `PlanName = PRO` nhưng hạn mức FREE, `IsActive = false`, `DaysRemaining = 0` | [BR-10] | ✅ |
| `SUB-UT-061` | `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_HetHanCuoiNgayHomNay_VanConHieuLuc` | `EndDate = hôm nay` | `IsActive = true`, hạn mức gói | [BR-10] | ✅ |
| `SUB-UT-062` | `GetCurrentSubscription_ChuaCoGoiGoiHaiLan_ChiTaoMotGoiFree` | Gọi 2 lần liên tiếp | Đúng 1 bản ghi `CompanySubscription`, 2 lần trả cùng `Id` | [BR-10] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_ChuaCoGoiGoiHaiLan_ChiTaoMotGoiFree` |
| `SUB-UT-063` | `GetCurrentSubscription_CongTyDaAn_GoiNhieuLanKhongTaoThemGoi` | Công ty đã xoá mềm (`DeletedAt ≠ null`) đã có 1 gói; gọi 3 lần | Không tạo thêm gói (vẫn 1 bản ghi); trả gói hiện có (hoặc lỗi nghiệp vụ rõ ràng theo quyết định mục 9) — tuyệt đối không sinh gói FREE mới mỗi lần | [BR-10] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_CongTyDaAn_GoiNhieuLanKhongTaoThemGoi` |
| `SUB-UT-064` | `GetCurrentSubscription_NhaTuyenDungDaBiXoa_NemNotFound` | Employer `DeletedAt ≠ null` | `NotFoundException` `EMPLOYER_NOT_FOUND` | [BR-10] | ✅ `HR.UnitTests/Subscriptions/SubscriptionsCoverageTests.cs::GetCurrentSubscription_NhaTuyenDungDaBiXoa_NemNotFound` |

### 3.7 `SubscriptionLimitHelper`

**File**: `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs` (ca mới viết vào file này)   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SUB-UT-065` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::EnsureCanOpenJob_WhenFreePlanHasThreeOpenJobs_ShouldThrow` | FREE; 3 tin PUBLISHED/PENDING_REVIEW/PAUSED + 1 CLOSED | `ForbiddenException` `PLAN_JOB_LIMIT_REACHED` (tin CLOSED không tính) | [BR-11] | ✅ |
| `SUB-UT-066` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::EnsureCanOpenJob_WhenPaidPlanActive_ShouldUsePaidLimit` | PRO còn hạn, 5 tin mở | Không ném lỗi | [BR-11] | ✅ |
| `SUB-UT-067` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::EffectivePlan_WhenSubscriptionExpired_ShouldFallBackToFree` | ENTERPRISE hết hạn hôm qua | Trả `Free` | [BR-11] | ✅ |
| `SUB-UT-068` | `HR.UnitTests/Applications/ApplicationCommandsCoverageTests.cs::EvaluateApplicationAi_GoiFreeKhongCoAi_NemForbiddenVaKhongGoiAi` | Gói FREE dùng AI chấm hồ sơ | `ForbiddenException` `PLAN_AI_NOT_INCLUDED`; không gọi AI | [BR-11] | ✅ |
| `SUB-UT-069` | `HR.UnitTests/Jobs/JobCommandsCoverageTests.cs::ChangeStatus_MoLaiTinNhapKhiGoiFreeDaDayHanMuc_NemPlanLimit` | FREE đã đủ tin, mở lại tin nháp | `ForbiddenException` `PLAN_JOB_LIMIT_REACHED` | [BR-11] | ✅ |
| `SUB-UT-070` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::AddRecruiter_WhenFreePlanAlreadyHasOneMember_ShouldThrow` | FREE đã có 1 tài khoản | `ForbiddenException` `PLAN_RECRUITER_LIMIT_REACHED` | [BR-11] | ✅ |
| `SUB-UT-071` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::UnlockContact_WhenMonthlyQuotaUsed_ShouldThrow` | FREE đã mở khoá đủ `MaxCvViews` | `ForbiddenException` `PLAN_CV_VIEW_LIMIT_REACHED` | [BR-11] | ✅ |
| `SUB-UT-072` | `GetEffectivePlan_NhieuGoiConHan_LayGoiHetHanMuonNhat` | 2 bản ghi còn hạn (PRO hết hạn tháng sau, BUSINESS hết hạn năm sau) | Trả BUSINESS | [BR-11] | ✅ `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::GetEffectivePlan_NhieuGoiConHan_LayGoiHetHanMuonNhat` |
| `SUB-UT-073` | `GetEffectivePlan_HetHanDungHomNay_VanConHieuLuc` | `EndDate = DateTime.Today` | Trả gói đó | [BR-11] | ✅ `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::GetEffectivePlan_HetHanDungHomNay_VanConHieuLuc` |
| `SUB-UT-074` | `CountOpenJobs_TinDaXoaMemHoacCongTyKhac_KhongTinh` | Tin PUBLISHED đã xoá mềm; tin của công ty khác | Không được đếm | [BR-11] | ✅ `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::CountOpenJobs_TinDaXoaMemHoacCongTyKhac_KhongTinh` |
| `SUB-UT-075` | `CountCvUnlocksThisMonth_ChiDemTuNgayDauThang` | Lượt ngày cuối tháng trước và ngày 1 tháng này | Chỉ đếm lượt từ ngày 1 | [BR-11] | ✅ `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::CountCvUnlocksThisMonth_ChiDemTuNgayDauThang` |
| `SUB-UT-076` | `EnsureAiScreening_GoiProConHan_KhongNemLoi` | PRO còn hạn | Không ném lỗi | [BR-11] | ✅ `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::EnsureAiScreening_GoiProConHan_KhongNemLoi` |
| `SUB-UT-077` | `GetCurrentEmployerCompanyId_EmployerDaXoaHoacKhongPhaiNtd_TraNull` | [Theory] Employer đã xoá mềm; user không có Employer | `null` | [BR-11] | ✅ `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::GetCurrentEmployerCompanyId_EmployerDaXoaHoacKhongPhaiNtd_TraNull` |

---

## 4. Integration Tests (Backend)

**Setup**: `WebApplicationFactory` + Testcontainers MySQL; file đề xuất `backend/tests/HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs`; `ResetDatabaseAsync` mỗi test; cấu hình `Payment:WebhookSecret = "it-secret"` cho factory (và một factory không cấu hình secret cho ca fail-closed); thay `IEmailService` bằng fake. Lỗi trả `ApiResponse` với `error.code`; riêng webhook thành công trả `{ success, message }`.

### 4.1 `GET /api/v1/subscriptions/plans` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SUB-IT-001` | Khách truy cập được | Không token | `2xx` — `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` (dòng `/api/v1/subscriptions/plans`, Anonymous, true) | [BR-01] | ✅ |
| `SUB-IT-002` | Nội dung bảng giá | Không token | `200`, 4 gói, `monthlyPriceVnd` PRO = 1990000, `plan` trả dạng chuỗi enum | [BR-01] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::GetPlans_Khach_Tra4GoiDungGia` |

### 4.2 `GET /api/v1/subscriptions/current` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `SUB-IT-003` | NTD chưa có gói | NTD công ty 30 | `200`, `planName = FREE`, `maxJobs = 3`; DB có đúng 1 `company_subscriptions` | [BR-10] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::GetCurrent_NtdChuaCoGoi_Tra200VaTaoGoiFree` |
| `SUB-IT-004` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::GetCurrent_ChuaDangNhap_Tra401` |
| `SUB-IT-005` | Ứng viên | Ứng viên (không có `job:manage`) | `403` | — | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::GetCurrent_UngVien_Tra403` |
| `SUB-IT-006` | NTD chưa liên kết công ty | Employer `company_id = null` | `400`, `COMPANY_REQUIRED` | [BR-10] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::GetCurrent_NtdChuaLienKetCongTy_Tra400` |
| `SUB-IT-007` | Công ty đã ẩn | Công ty `deleted_at ≠ null` có 1 gói; gọi 3 lần | Số bản ghi `company_subscriptions` của công ty không tăng | [BR-10] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::GetCurrent_CongTyDaAn_KhongTaoThemGoi` |

### 4.3 `POST /api/v1/subscriptions/checkout` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `SUB-IT-008` | Tạo đơn PRO 12 tháng | `{plan:"PRO", months:12}` | `200`, `amountVnd = 19104000`, `months = 12`, `orderId` khớp `HR_SUB_30_\d+_PRO`; body không có trường chữ ký | [BR-02][BR-04] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostCheckout_Pro12Thang_Tra200GiamGia` |
| `SUB-IT-009` | Gói FREE | `{plan:"FREE", months:1}` | `400`, `VALIDATION_FAILED` | [BR-03] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostCheckout_GoiFree_Tra400` |
| `SUB-IT-010` | Quá 24 tháng | `{plan:"PRO", months:30}` | `400`, `VALIDATION_FAILED` field `Request.Months` (không âm thầm cắt còn 24) | [BR-02] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostCheckout_SoThang30_Tra400` |
| `SUB-IT-011` | NTD chưa liên kết công ty | Employer `company_id = null` | `400`, `COMPANY_REQUIRED` | [BR-03] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostCheckout_NtdChuaLienKetCongTy_Tra400` |
| `SUB-IT-012` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostCheckout_ChuaDangNhap_Tra401` |
| `SUB-IT-013` | Ứng viên | Ứng viên | `403` | — | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostCheckout_UngVien_Tra403` |

### 4.4 `POST /api/v1/subscriptions/webhook` — AllowAnonymous (xác thực bằng chữ ký / `X-Webhook-Secret`)

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `SUB-IT-014` | Chữ ký hợp lệ | Đơn tạo từ `SUB-IT-008`, `Status = PAID`, chữ ký HMAC đúng | `200`, `{success:true}`; DB gói PRO, `end_date` = hôm nay + 12 tháng, `last_payment_order_id` = OrderId; fake email nhận 1 thư | [BR-05][BR-08] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_ChuKyHopLe_Tra200VaKichHoat` |
| `SUB-IT-015` | Header secret hợp lệ | Không chữ ký, header `X-Webhook-Secret: it-secret` | `200`, `{success:true}` | [BR-05] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_HeaderSecretHopLe_Tra200` |
| `SUB-IT-016` | Sai chữ ký | Chữ ký ngẫu nhiên, không header | `401`, `INVALID_WEBHOOK_SIGNATURE`; DB không đổi | [BR-05] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_SaiChuKy_Tra401` |
| `SUB-IT-017` | Số tiền không khớp | Chữ ký đúng, `Amount = 1000` | `400`, `INVALID_PAYMENT_AMOUNT` | [BR-07] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_SoTienKhongKhop_Tra400` |
| `SUB-IT-018` | Mã đơn sai định dạng | `OrderId = "ABC"`, chữ ký đúng | `400`, `INVALID_ORDER_ID` | [BR-07] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_MaDonSai_Tra400` |
| `SUB-IT-019` | Công ty không tồn tại | `HR_SUB_99999_…_PRO` | `404`, `COMPANY_NOT_FOUND` | [BR-07] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_CongTyKhongTonTai_Tra404` |
| `SUB-IT-020` | Thanh toán thất bại | `Status = FAILED`, chữ ký đúng | `200`, `{success:false}`; DB không đổi | [BR-06] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_TrangThaiFailed_Tra200SuccessFalse` |
| `SUB-IT-021` | Retry cùng mã đơn | Gửi `SUB-IT-014` 2 lần | Lần 2 `200 {success:true}`, `end_date` không đổi, không thêm email | [BR-09] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_GuiLaiCungMaDon_KhongGiaHanLanHai` |
| `SUB-IT-022` | Đơn cũ thanh toán sau đơn mới | Tạo đơn A rồi đơn B (khác giây); webhook B rồi A | Cả A và B đều được cộng tháng | [BR-09] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_DonCuThanhToanSauDonMoi_VanGiaHan` |
| `SUB-IT-023` | Chưa cấu hình secret | Factory không có secret | Từ chối (`5xx`, không lộ chi tiết), DB không đổi | [BR-05] | ✅ `HR.IntegrationTests/Subscriptions/SubscriptionsControllerIntegrationTests.cs::PostWebhook_ChuaCauHinhSecret_TuChoiVaKhongKichHoat` |

---

## 5. Frontend Tests

### 5.1 `subscription.service.ts`

**File đề xuất**: `frontend/src/app/core/services/subscription.service.spec.ts` (chưa có spec)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `SUB-FE-001` | `getPlans()` | `getPlans_WhenCalled_ShouldCallApiGetAndReturnBody` | `api.get('/subscriptions/plans')`, trả `response.data` | ✅ `frontend/src/app/core/services/subscription.service.spec.ts::getPlans_WhenCalled_ShouldCallApiGetAndReturnBody` |
| `SUB-FE-002` | `getCurrentSubscription()` | `getCurrentSubscription_WhenCalled_ShouldSkipErrorToast` | `api.get('/subscriptions/current', { headers: { 'X-Skip-Error-Toast': 'true' } })` | ✅ `frontend/src/app/core/services/subscription.service.spec.ts::getCurrentSubscription_WhenCalled_ShouldSkipErrorToast` |
| `SUB-FE-003` | `createCheckout(data)` | `createCheckout_WhenCalled_ShouldPostWithSkipSuccessToast` | `api.post('/subscriptions/checkout', { plan, months }, { headers: { 'X-Skip-Success-Toast': 'true' } })` | ✅ `frontend/src/app/core/services/subscription.service.spec.ts::createCheckout_WhenCalled_ShouldPostWithSkipSuccessToast` |
| `SUB-FE-004` | `planCode(number)` | `planCode_WhenNumber_ShouldMapToCode` | 0→`FREE`, 1→`PRO`, 3→`ENTERPRISE`, 9→`FREE` | ✅ `frontend/src/app/core/services/subscription.service.spec.ts::planCode_WhenNumber_ShouldMapToCode` |
| `SUB-FE-005` | `planCode(string)` | `planCode_WhenString_ShouldUppercase` | `'pro'` → `'PRO'` | ✅ `frontend/src/app/core/services/subscription.service.spec.ts::planCode_WhenString_ShouldUppercase` |
| `SUB-FE-006` | `YEARLY_DISCOUNT_RATE` | `yearlyDiscountRate_ShouldMatchBackend` | `= 0.2` (khớp `SubscriptionPlanCatalog.YearlyDiscountRate`) | ✅ `frontend/src/app/core/services/subscription.service.spec.ts::yearlyDiscountRate_ShouldMatchBackend` |
| `SUB-FE-007` | Mọi method | `subscriptionService_WhenApiRejects_ShouldPropagateError` | Lỗi từ `api` được ném tiếp | ✅ `frontend/src/app/core/services/subscription.service.spec.ts::subscriptionService_WhenApiRejects_ShouldPropagateError` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (mục 7): `ntd.free@acme.test` (NTD công ty ACME, chưa có gói), `ntd.pro@beta.test` (BETA, PRO còn 10 ngày), `ntd.nocompany@hr.test` (NTD chưa liên kết công ty), `uv01@hr.test` (ứng viên), `admin@hr.test`. Mật khẩu chung `Test@123`. Webhook giả lập bằng Postman: tính chữ ký `HMAC-SHA256(secret, "{orderId}|{amount}|PAID")` với secret ở Cấu hình hệ thống → nhóm Thanh toán.

### SUB-E2E-01 Xem bảng giá [BR-01, BR-02]
- [ ] Khách mở `/pricing`.
- [ ] Chuyển "Thanh toán theo năm".
- **Kỳ vọng**: 4 gói với giá/hạn mức đúng [BR-01]; giá năm PRO hiển thị 19.104.000đ (giảm 20%).

### SUB-E2E-02 Gói mặc định và hạn mức FREE [BR-10, BR-11]
- [ ] Đăng nhập `ntd.free@acme.test` → mở trang Gói dịch vụ.
- [ ] Đăng 3 tin (chờ duyệt cũng tính) → thử đăng tin thứ 4.
- [ ] Mở khoá liên hệ 10 ứng viên → thử ứng viên thứ 11.
- [ ] Dùng tính năng AI chấm hồ sơ.
- **Kỳ vọng**: trang hiển thị gói FREE, 0/3 tin, 0/10 lượt; tin thứ 4 báo vượt hạn mức; lượt thứ 11 báo hết lượt; AI báo cần gói PRO. Tải lại trang nhiều lần không tạo thêm gói (kiểm tra DB `company_subscriptions` chỉ 1 dòng).

### SUB-E2E-03 Mua gói PRO theo năm (happy path) [BR-03, BR-04, BR-05, BR-08]
- [ ] `ntd.free@acme.test` chọn PRO → "Theo năm" → Thanh toán.
- [ ] Modal VietQR hiển thị số tiền 19.104.000đ, nội dung chuyển khoản, đếm ngược 30 phút; DevTools: response checkout KHÔNG có chữ ký.
- [ ] Gửi webhook `PAID` đúng chữ ký với `orderId`, `amount` của đơn.
- **Kỳ vọng**: trang Gói dịch vụ hiển thị PRO, hết hạn sau 12 tháng, hạn mức 15 tin / 100 lượt / 5 tài khoản / có AI; email xác nhận gửi tới NTD; đăng được tin thứ 4.

### SUB-E2E-04 Gia hạn nối tiếp [BR-08]
- [ ] `ntd.pro@beta.test` (còn 10 ngày) mua thêm PRO 1 tháng, gửi webhook.
- **Kỳ vọng**: ngày hết hạn = ngày hết hạn cũ + 1 tháng (không tính từ hôm nay).

### SUB-E2E-05 Webhook giả mạo / sai [BR-05, BR-06, BR-07]
- [ ] Gửi webhook không chữ ký, không header → 401.
- [ ] Gửi webhook chữ ký đúng nhưng sửa `amount` → 401.
- [ ] Gửi webhook `Status = FAILED` → `success:false`, gói không đổi.
- [ ] Gửi webhook số tiền 1.000đ (ký lại đúng) → 400 `INVALID_PAYMENT_AMOUNT`.
- **Kỳ vọng**: không trường hợp nào làm thay đổi gói.

### SUB-E2E-06 Retry và thứ tự webhook (kiểm thử lại BUG-SUB-01)
- [ ] Gửi lại webhook của SUB-E2E-03 lần 2 → hạn không đổi.
- [ ] `ntd.free@acme.test` tạo đơn A, chờ vài giây tạo đơn B (cùng gói 1 tháng); gửi webhook B rồi A.
- [ ] Bấm "Thanh toán" 2 lần thật nhanh (cùng giây) → so sánh 2 `orderId`.
- **Kỳ vọng**: retry không cộng thêm; cả A và B đều được cộng 1 tháng (tổng +2 tháng); 2 đơn cùng giây có mã khác nhau.

### SUB-E2E-07 Giới hạn số tháng (kiểm thử lại BUG-SUB-03)
- [ ] Gọi `POST /api/v1/subscriptions/checkout` body `{plan:"PRO", months:30}`.
- **Kỳ vọng**: `400 VALIDATION_FAILED` "Số tháng đăng ký phải từ 1 đến 24 tháng."; không trả đơn 24 tháng.

### SUB-E2E-08 Công ty bị ẩn (kiểm thử lại BUG-SUB-02)
- [ ] Admin ẩn (xoá mềm) công ty ACME; `ntd.free@acme.test` mở trang Gói dịch vụ 3 lần.
- **Kỳ vọng**: DB không phát sinh thêm dòng `company_subscriptions` nào cho ACME.

### SUB-E2E-09 Phân quyền và hết hạn
- [ ] `uv01@hr.test` gọi `/subscriptions/current`, `/subscriptions/checkout` → 403.
- [ ] `ntd.nocompany@hr.test` mở trang Gói dịch vụ → thông báo cần liên kết doanh nghiệp (400 `COMPANY_REQUIRED`), không bật toast lỗi kép.
- [ ] Đặt `end_date` gói BETA = hôm qua, chạy background worker → trang hiển thị FREE, hạn mức FREE áp dụng ngay.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `roles` / permissions | Nhà tuyển dụng có `job:manage`; Ứng viên không có |
| `users`, `employers` | ntd.free (ACME, id 30), ntd.pro (BETA, id 31), ntd.nocompany (`company_id = null`), 1 employer đã xoá mềm |
| `companies` | ACME (chưa có gói), BETA, 1 công ty đã xoá mềm có 1 gói |
| `company_subscriptions` | BETA: PRO `end_date` = hôm nay + 10 ngày, `last_payment_order_id = "HR_SUB_31_1000_PRO"`; 1 gói ENTERPRISE đã hết hạn |
| `jobs` | ACME: 3 tin (PUBLISHED, PENDING_REVIEW, PAUSED) + 1 CLOSED + 1 đã xoá mềm |
| `candidate_contact_unlocks` | ACME: 10 lượt tháng này, 3 lượt tháng trước |
| `system_configs` | `PaymentWebhookSecret` = `it-secret` (và bản không cấu hình cho ca fail-closed) |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ ca ⏳ mục 3 đã viết và pass; Handler + Validator + Catalog + Helper 100% line, ≥ 90% branch.
- [ ] Mọi endpoint mục 4 (4 endpoint) có đủ happy + error path pass trên Testcontainers MySQL.
- [ ] BUG-SUB-01, BUG-SUB-02, BUG-SUB-03 đã sửa; ca 🐞 chuyển ✅; InlineData `HR_SUB_7_999_PRO` ở `SUB-UT-052` đã gỡ.
- [ ] Spec FE `subscription.service.spec.ts` có và pass.
- [ ] Checklist E2E mục 6 pass 100%.
- [ ] Không lộ secret/chữ ký webhook trong response, log mức Information hay email.
- [ ] Code review bởi ít nhất 1 dev khác; Open Question mục 9 đã có quyết định.

---

## 9. Open Questions

- [ ] **Chống trùng theo OrderId (BUG-SUB-01)**: cần bảng `payment_transactions` (OrderId UNIQUE, CompanyId, Plan, Months, Amount, Status, PaidAt) để ghi nhận mỗi đơn đúng 1 lần, thay vì so timestamp với `LastPaymentOrderId`. Đồng thời đổi định dạng `OrderId` để bảo đảm duy nhất (thêm hậu tố ngẫu nhiên / id đơn lưu DB) — cần thống nhất với cổng thanh toán vì `OrderId` đang được parse để lấy companyId/plan.
- [ ] **Số tháng tối đa (BUG-SUB-03)**: chọn 24 (sửa validator) hay 36 (sửa handler + `MonthsForAmount`)? Tài liệu này chọn 24 vì webhook chỉ nhận 1–24.
- [ ] **Công ty bị ẩn (BUG-SUB-02)**: khi công ty đã xoá mềm, `GET /current` nên trả gói hiện có hay lỗi (`COMPANY_REQUIRED`/404)? Thêm unique index `company_subscriptions(company_id)`?
- [ ] **Đơn checkout không được lưu**: `CreateCheckout` không ghi đơn vào DB → không đối soát được, không biết đơn nào hết hạn 30 phút; webhook vẫn chấp nhận đơn quá hạn. Có lưu đơn chờ thanh toán?
- [ ] **Thiếu secret webhook → HTTP 500** (`InvalidOperationException`): có nên trả 503 kèm log cảnh báo cấu hình?
- [ ] **Email xác nhận**: `company.Name` chèn vào HTML không encode (khác `RecruiterTeam` có `HtmlEncode`); chỉ gửi cho NTD đầu tiên tìm được (không ưu tiên OWNER). Có sửa?
- [ ] Thông tin tài khoản nhận tiền (`bankBin`, `accountNumber`, `accountName`) đang ghi cứng trong `CreateCheckoutCommand.cs:45-47` — chuyển vào Cấu hình hệ thống?
- [ ] Highlights của `GetAvailablePlans` ghi cứng số liệu ("Đăng tối đa 3 tin…") có thể lệch với Catalog khi đổi hạn mức — sinh từ Catalog?
- [ ] `DateTime.Now`/`DateTime.Today` dùng trực tiếp (không qua `IDateTimeProvider`) ở checkout, webhook, helper → ca biên ngày/tháng (`SUB-UT-073`, `075`) khó cố định thời gian (nợ kỹ thuật chung).

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint trong `SubscriptionsController` có integration test (happy + error path)
- [ ] Mọi Handler/Validator trong `Subscriptions/**`, `SubscriptionLimitHelper`, `SubscriptionPlanCatalog` có unit test
- [ ] Mọi Business Rule mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi chuyển trạng thái gói (chưa có → FREE, FREE → trả phí, còn hạn → gia hạn, hết hạn → FREE, đổi gói) có test
- [ ] Manual E2E checklist cover luồng mua gói, webhook và hạn mức
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-SUB-01` | Cao | `backend/src/HR.Application/Subscriptions/Commands/HandlePaymentWebhook/HandlePaymentWebhookCommand.cs:101-112`; `backend/src/HR.Application/Subscriptions/Commands/CreateCheckout/CreateCheckoutCommand.cs:42` | (1) NTD tạo đơn A rồi đơn B, thanh toán B trước, A sau → webhook A có timestamp ≤ đơn đã xử lý nên bị bỏ qua: khách mất tiền mà không được cộng tháng. (2) 2 checkout cùng giây: cùng gói → trùng `OrderId`; khác gói → đơn sau bị coi là replay | Ghi nhận theo tập `OrderId` đã xử lý (bảng `payment_transactions`, `order_id` unique), không so sánh timestamp; sinh `OrderId` duy nhất cho mỗi checkout | `SUB-UT-027`, `SUB-UT-053`, `SUB-UT-054`, `SUB-UT-055`, `SUB-IT-022`, `SUB-E2E-06` | Đã sửa |
| `BUG-SUB-02` | Trung bình | `backend/src/HR.Application/Subscriptions/Queries/GetCurrentSubscription/GetCurrentSubscriptionQuery.cs:40-60` | Công ty đã xoá mềm: `.Include(s => s.Company)` + query filter `DeletedAt` của Company làm truy vấn không thấy gói hiện có → mỗi lần gọi `GET /current` lại thêm 1 gói FREE | Bỏ `Include(s => s.Company)` (không dùng tới) hoặc xử lý công ty đã ẩn trước khi tạo gói; thêm unique index `company_id`; không bao giờ tạo gói thứ hai cho cùng công ty | `SUB-UT-063`, `SUB-IT-007`, `SUB-E2E-08` | Đã sửa |
| `BUG-SUB-03` | Thấp | `backend/src/HR.Application/Subscriptions/Commands/CreateCheckout/CreateCheckoutValidator.cs:16-17` (so với `CreateCheckoutCommand.cs:40`, `SubscriptionPlanCatalog.cs:50`) | `POST /checkout` `months = 30` qua validator (cho 1–36) nhưng handler âm thầm cắt còn 24 → khách tưởng mua 30 tháng | Validator `InclusiveBetween(1, 24)` + message "Số tháng đăng ký phải từ 1 đến 24 tháng." (hoặc nâng toàn hệ thống lên 36 — xem mục 9) | `SUB-UT-014`, `SUB-IT-010`, `SUB-E2E-07` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `SUB-UT-001`, `002`, `006`, `007` | `SUB-IT-001`, `002` | `SUB-E2E-01` |
| [BR-02] | `SUB-UT-003`–`005`, `010`, `013`–`015`, `021`, `025`, `044` | `SUB-IT-008`, `010` | `SUB-E2E-01`, `03`, `07` |
| [BR-03] | `SUB-UT-008`, `009`, `011`, `012`, `016`–`020` | `SUB-IT-009`, `011` | `SUB-E2E-03`, `09` |
| [BR-04] | `SUB-UT-022`–`027` | `SUB-IT-008` | `SUB-E2E-03`, `06` |
| [BR-05] | `SUB-UT-028`–`037` | `SUB-IT-014`–`016`, `023` | `SUB-E2E-05` |
| [BR-06] | `SUB-UT-038`, `039` | `SUB-IT-020` | `SUB-E2E-05` |
| [BR-07] | `SUB-UT-040`–`043` | `SUB-IT-017`–`019` | `SUB-E2E-05` |
| [BR-08] | `SUB-UT-029`, `044`–`050` | `SUB-IT-014` | `SUB-E2E-03`, `04` |
| [BR-09] | `SUB-UT-027`, `047`, `051`–`055` | `SUB-IT-021`, `022` | `SUB-E2E-06` |
| [BR-10] | `SUB-UT-056`–`064` | `SUB-IT-003`, `006`, `007` | `SUB-E2E-02`, `08`, `09` |
| [BR-11] | `SUB-UT-059`, `065`–`077` | — (đã phủ qua integration của module jobs/companies/cv_profiles) | `SUB-E2E-02`, `09` |
