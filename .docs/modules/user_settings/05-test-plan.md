# 05 — Test Plan: Cài đặt người dùng & Cấu hình hệ thống (User Settings)

> **Purpose**: Đặc tả đích toàn bộ test case của module Cài đặt người dùng & Cấu hình hệ thống (giao diện sáng/tối, ngôn ngữ, cấu hình cột bảng, cấu hình tích hợp hệ thống và mã hoá bí mật). Dev viết test/sửa code theo tài liệu; khi hoàn thành chỉ đổi ký hiệu cột TT.  
> **Owner**: Dev + QA  
> **Prerequisites**: Chưa có `01-feature-spec.md` … `04-ui-spec.md`; test plan này là nguồn đặc tả hành vi dựa trên code hiện tại.  
> **Phạm vi code**:
> - Backend Application: `backend/src/HR.Application/UserSettings/**` (`UpdateTheme` + `UpdateThemeValidator`, `UpdateLanguage` + `UpdateLanguageValidator`, `UpdateUserColumnSetting`, `GetUserColumnSetting`, `GetMyUserSettings`, `UpdateSystemConfigs`, `GetSystemConfigsGrouped`, `Dtos/UserSettingDto.cs`, `Dtos/UserColumnSettingDto.cs`, `Dtos/UserSavedFilterDto.cs`); `backend/src/HR.Application/Common/Settings/SystemConfigKeys.cs`.
> - Backend Infrastructure: `backend/src/HR.Infrastructure/Services/IntegrationSettings.cs`, `backend/src/HR.Infrastructure/Security/EncryptionService.cs`, `backend/src/HR.Infrastructure/Persistence/DataSeeder.cs` (`TryRepairMojibake`).
> - API: `backend/src/HR.API/Controllers/UserSettingsController.cs` (route `api/v1/user-settings`, `[Authorize]` cấp controller).
> - Frontend: `frontend/src/app/features/user-settings/services/user-setting.service.ts`, `frontend/src/app/features/user-settings/contexts/ThemeContext.tsx`, `frontend/src/app/features/user-settings/pages/SystemSettingsPage/SystemSettingsPage.tsx`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `SET` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 7 Handler, 2 Validator, `IntegrationSettings`, `EncryptionService`, `DataSeeder.TryRepairMojibake` | xUnit + FluentAssertions + NSubstitute + EF Core InMemory (`ApplicationDbContext`) | ✅ |
| Integration (BE) | 7 endpoint `UserSettingsController`: HTTP → `[Authorize]` / `[RequirePermission("system:config")]` → MediatR → MySQL | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `user-setting.service.ts`, `ThemeContext.tsx` | Vitest + React Testing Library | ✅ |
| Component (FE) | `SystemSettingsPage.tsx`, `ThemeToggle.tsx` | Vitest + React Testing Library | 🟡 khuyến khích |
| E2E | Đổi theme/ngôn ngữ giữ trạng thái sau reload; cấu hình cột bảng; admin cập nhật cấu hình SMTP/AI | Manual theo mục 6 | ✅ (manual) |

**Mock thật dùng trong unit test**: `IApplicationDbContext` = `ApplicationDbContext` InMemory, `ICurrentUserService`, `IDateTimeProvider`, `IEncryptionService`, `ISettingService`, `IConfiguration` (`ConfigurationBuilder` InMemory).

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch**.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/400 tuỳ endpoint).
- FE: service bắt buộc có spec.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Lấy cài đặt cá nhân (`GetMyUserSettings`): trả về `ThemeMode` và `Language` của user hiện tại; nếu chưa có bản ghi thì trả về mặc định (`ThemeMode.Light`, `"vi"`) và không tạo bản ghi mới trong DB. | `GetMyUserSettingsHandler.cs:20-43` |
| [BR-02] | Cập nhật theme (`UpdateTheme`): chỉ chấp nhận giá trị trong enum `ThemeMode` (`Light`, `Dark`). Nếu chưa có bản ghi thì tạo mới (mặc định `Language = "vi"`); nếu đã có thì cập nhật `ThemeMode` và trả về đầy đủ `ThemeMode` + `Language` hiện tại (không làm mất `Language`). | `UpdateThemeHandler.cs:23-54`, `UpdateThemeValidator.cs:8-11`, `UserSetting.cs` |
| [BR-03] | Cập nhật ngôn ngữ (`UpdateLanguage`): chỉ chấp nhận `"vi"` hoặc `"en"` (phân biệt hoa thường, không rỗng). Nếu chưa có bản ghi thì tạo mới với `ThemeMode.Light`; nếu đã có thì chỉ đổi `Language`, giữ nguyên `ThemeMode`. | `UpdateLanguageHandler.cs:24-55`, `UpdateLanguageValidator.cs:8-12` |
| [BR-04] | Cấu hình cột bảng (`GetUserColumnSetting`, `UpdateUserColumnSetting`): yêu cầu `UserId > 0` (nếu `<= 0` trả `Fail("UNAUTHORIZED")`). Nếu chưa có cấu hình cho `(UserId, GridKey)` thì GET trả `ColumnSettingsJson = ""`; PUT tạo mới hoặc ghi đè đúng `(UserId, GridKey)` mà không ảnh hưởng bảng/user khác. | `GetUserColumnSettingHandler.cs:21-47`, `UpdateUserColumnSettingHandler.cs:24-62` |
| [BR-05] | Xem cấu hình hệ thống theo nhóm (`GetSystemConfigsGrouped`): chỉ Admin có quyền `system:config`; chỉ đọc các cấu hình toàn hệ thống (`SiteId == null`). Khoá bí mật (`password`, `secret`, `api_key`, `apikey`, `token`) luôn trả `ConfigValue = ""` kèm cờ `IsSecret = true`, `HasValue` (true nếu DB không rỗng/không phải placeholder), `HasFileFallback` (true nếu `IConfiguration` có giá trị dự phòng). Nhóm sắp xếp cố định: `System`, `SMTP`, `AI`, `Zalo ZNS`, `Thanh toán`, sau đó theo alphabet; nhóm trống thành `"Khác"`. | `GetSystemConfigsGroupedQuery.cs:34-69`, `UserSettingsController.cs:62-67`, `SystemConfigKeys.cs:60-73` |
| [BR-06] | Cập nhật cấu hình hệ thống (`UpdateSystemConfigs`): chỉ Admin có quyền `system:config`. Danh sách rỗng/null trả `Fail("INVALID_INPUT")`. Chỉ cập nhật các khoá đã khai báo và có `SiteId == null` (bỏ qua khoá lạ). Khoá bí mật: nếu `Clear = true` thì xoá rỗng; nếu giữ rỗng hoặc `"******"` thì giữ nguyên giá trị cũ; nếu có giá trị mới thì mã hoá qua `IEncryptionService` (riêng `smtp.password` xoá khoảng trắng trước khi mã hoá). Sau khi lưu gọi `ISettingService.ClearCache()` và trả về dictionary trong đó khoá bí mật được che thành `"******"` (hoặc `""` nếu rỗng). | `UpdateSystemConfigsCommand.cs:21-74`, `UserSettingsController.cs:69-74` |
| [BR-07] | Đọc cấu hình tích hợp (`IntegrationSettings.GetAsync`): ưu tiên giá trị trong DB (`SiteId == null`), bỏ qua rỗng/placeholder (`***...`, `******`), giải mã nếu là khoá bí mật; nếu không có thì fallback sang `IConfiguration` theo `SystemConfigKeys.FallbackConfigKeys`. | `IntegrationSettings.cs:16-35`, `SystemConfigKeys.cs:37-58` |
| [BR-08] | Mã hoá đối xứng (`EncryptionService`): dùng AES-256 với key từ `Security:EncryptionKey` hoặc `ENCRYPTION_KEY` (thiếu key ném `InvalidOperationException` khi khởi tạo). `Decrypt` gặp dữ liệu không phải base64/lỗi giải mã thì trả nguyên văn chuỗi đầu vào (hỗ trợ dữ liệu cũ chưa mã hoá). | `EncryptionService.cs:13-82` |
| [BR-09] | Khôi phục lỗi bảng mã seed (`DataSeeder.TryRepairMojibake`): phát hiện và khôi phục chuỗi tiếng Việt bị mã hoá UTF-8 hai lần (mojibake); giữ nguyên chuỗi tiếng Việt hợp lệ, rỗng hoặc null. | `DataSeeder.cs` |

### 2.2 Độ phủ hiện tại

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `UpdateThemeHandler`, `UpdateThemeValidator` | chưa đo | Chưa có số liệu coverlet riêng cho module SET (đã có test cho mọi nhánh chính) |
| `UpdateLanguageHandler`, `UpdateLanguageValidator` | chưa đo | Đã có unit test đầy đủ |
| `GetMyUserSettingsHandler` | chưa đo | Đã có unit test đầy đủ |
| `UpdateUserColumnSettingHandler`, `GetUserColumnSettingHandler` | chưa đo | Đã có unit test đầy đủ |
| `UpdateSystemConfigsCommandHandler`, `GetSystemConfigsGroupedQueryHandler` | chưa đo | Đã có unit test đầy đủ |
| `IntegrationSettings`, `SystemConfigKeys` | chưa đo | Đã có unit test |
| `EncryptionService` | chưa đo | Chưa có unit test riêng |
| `UserSettingsController` | chưa đo | Chưa có integration test |

Tóm tắt khoảng trống: toàn bộ tầng integration (0/7 endpoint `UserSettingsController`), `EncryptionService` unit test, và FE `user-setting.service.ts` / `ThemeContext.tsx` chưa có test tự động.

---

## 3. Unit Tests (Backend)

Thư mục: `backend/tests/HR.UnitTests/UserSettings/`.

### 3.1 `UpdateThemeHandler` & `UpdateThemeValidator`

**File**: `HR.UnitTests/UserSettings/UserPreferenceHandlersTests.cs`  
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService`, `IDateTimeProvider`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SET-UT-001` | `UpdateTheme_ChuaCoCaiDat_TaoMoiVoiNgonNguMacDinh` | User 42 chưa có `UserSetting`; gọi `UpdateThemeCommand(Dark)` | `Success = true`, `ThemeMode = Dark`, `Language = "vi"`, tạo 1 bản ghi mới với `CreatedAt = FixedNow` | [BR-02] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::UpdateTheme_ChuaCoCaiDat_TaoMoiVoiNgonNguMacDinh` |
| `SET-UT-002` | `UpdateTheme_DaCoCaiDat_ChiDoiThemeVaTraVeNgonNguDangDung` | User 42 đã có `(Light, "en")`, user 99 có `(Light, "vi")`; đổi theme user 42 sang `Dark` | `ThemeMode = Dark`, `Language = "en"` (không bị null); bản ghi user 99 giữ nguyên `Light` | [BR-02] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::UpdateTheme_DaCoCaiDat_ChiDoiThemeVaTraVeNgonNguDangDung` |
| `SET-UT-003` | `UpdateThemeValidator_ChiChapNhanGiaTriTrongEnum` | `[Theory]` `Light` → true, `Dark` → true, `(ThemeMode)99` → false | `IsValid` đúng theo từng trường hợp | [BR-02] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::UpdateThemeValidator_ChiChapNhanGiaTriTrongEnum` |

### 3.2 `UpdateLanguageHandler` & `UpdateLanguageValidator`

**File**: `HR.UnitTests/UserSettings/UserPreferenceHandlersTests.cs`  
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService`, `IDateTimeProvider`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SET-UT-004` | `UpdateLanguage_ChuaCoCaiDat_TaoMoiVoiThemeSang` | User 42 chưa có `UserSetting`; gọi `UpdateLanguageCommand("en")` | `Success = true`, `Language = "en"`, `ThemeMode = Light`, tạo bản ghi mới | [BR-03] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::UpdateLanguage_ChuaCoCaiDat_TaoMoiVoiThemeSang` |
| `SET-UT-005` | `UpdateLanguage_DaCoCaiDat_ChiDoiNgonNguGiuTheme` | User 42 đã có `(Dark, "vi")`; gọi `UpdateLanguageCommand("en")` | `Language = "en"`, `ThemeMode = Dark`; DB cập nhật `Language = "en"` | [BR-03] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::UpdateLanguage_DaCoCaiDat_ChiDoiNgonNguGiuTheme` |
| `SET-UT-006` | `UpdateLanguageValidator_ChiChapNhanViHoacEn` | `[Theory]` `"vi"` → true, `"en"` → true, `""` → false, `"EN"` → false, `"fr"` → false | `IsValid` đúng theo từng giá trị | [BR-03] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::UpdateLanguageValidator_ChiChapNhanViHoacEn` |

### 3.3 `GetMyUserSettingsHandler`

**File**: `HR.UnitTests/UserSettings/UserPreferenceHandlersTests.cs`  
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SET-UT-007` | `GetMySettings_ChuaCoCaiDat_TraVeMacDinhSangVaTiengViet` | User 42 chưa có bản ghi | Trả về `ThemeMode = Light`, `Language = "vi"`; không ghi thêm vào DB | [BR-01] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::GetMySettings_ChuaCoCaiDat_TraVeMacDinhSangVaTiengViet` |
| `SET-UT-008` | `GetMySettings_DaCoCaiDat_TraVeCaiDatCuaChinhMinh` | DB có cài đặt của user 99 và user 42 `(Dark, "en")` | Trả về đúng `(Dark, "en")` và `UpdatedAt` của user 42 | [BR-01] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::GetMySettings_DaCoCaiDat_TraVeCaiDatCuaChinhMinh` |

### 3.4 `UpdateUserColumnSettingHandler` & `GetUserColumnSettingHandler`

**File**: `HR.UnitTests/UserSettings/UserPreferenceHandlersTests.cs`  
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `ICurrentUserService`, `IDateTimeProvider`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SET-UT-009` | `ColumnSetting_ChuaDangNhap_TraVeUnauthorized` | `[Theory]` `UserId = 0`, `UserId = -1`; gọi cả Update và Get | Cả hai trả `Success = false`, `Error.Code = "UNAUTHORIZED"`, không ghi DB | [BR-04] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::ColumnSetting_ChuaDangNhap_TraVeUnauthorized` |
| `SET-UT-010` | `ColumnSetting_ChuaLuu_TraVeJsonRong` | User 42 chưa có cấu hình cho `"jobs"` | `Success = true`, `GridKey = "jobs"`, `ColumnSettingsJson = ""` | [BR-04] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::ColumnSetting_ChuaLuu_TraVeJsonRong` |
| `SET-UT-011` | `ColumnSetting_LuuLanDau_TaoMoiRoiDocLaiDuoc` | Lưu `"[\"title\"]"` cho `"jobs"` rồi gọi Get | Tạo mới thành công, đọc lại đúng JSON, `CreatedAt = FixedNow` | [BR-04] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::ColumnSetting_LuuLanDau_TaoMoiRoiDocLaiDuoc` |
| `SET-UT-012` | `ColumnSetting_LuuLai_GhiDeDungBangCuaDungNguoi` | DB có `(42, "jobs")`, `(42, "candidates")`, `(99, "jobs")`; cập nhật `(42, "jobs")` | Chỉ `(42, "jobs")` đổi thành `"new"`, 2 bản ghi còn lại giữ nguyên | [BR-04] | ✅ `UnitTests/UserSettings/UserPreferenceHandlersTests.cs::ColumnSetting_LuuLai_GhiDeDungBangCuaDungNguoi` |

### 3.5 `UpdateSystemConfigsCommandHandler`

**File**: `HR.UnitTests/UserSettings/SystemSettingsTests.cs`  
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `IEncryptionService`, `ISettingService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SET-UT-013` | `UpdateSystemConfigs_WhenUpdatingSmtpPassword_ShouldEncryptStripSpacesAndReturnMaskedValue` | Cập nhật `smtp.password = "abcd efgh ijkl mnop"` | Xoá dấu cách, mã hoá lưu DB `"ENC_abcdefghijklmnop"`, trả về `"******"`, gọi `ClearCache()` 1 lần | [BR-06] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::UpdateSystemConfigs_WhenUpdatingSmtpPassword_ShouldEncryptStripSpacesAndReturnMaskedValue` |
| `SET-UT-014` | `UpdateSystemConfigs_EmptySecret_KeepsSavedValue_ButClearFlagRemovesIt` | Đã có `ENC_old-key`; gửi rỗng → gửi `Clear = true` | Gửi rỗng giữ nguyên `"ENC_old-key"`; `Clear = true` xoá thành `""` | [BR-06] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::UpdateSystemConfigs_EmptySecret_KeepsSavedValue_ButClearFlagRemovesIt` |
| `SET-UT-015` | `UpdateSystemConfigs_DanhSachRongHoacNull_TraVeInvalidInputVaKhongXoaCache` | Gửi `Items = []` và `Items = null!` | `Success = false`, `Error.Code = "INVALID_INPUT"`, không gọi `ClearCache()` | [BR-06] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::UpdateSystemConfigs_DanhSachRongHoacNull_TraVeInvalidInputVaKhongXoaCache` |
| `SET-UT-016` | `UpdateSystemConfigs_KhoaThuong_TrimVaLuuNguyenVan_KhoaLaBiBoQua` | Gửi `SmtpHost = "  smtp.gmail.com  "`, `SmtpPort = null!`, `"khoa.khong.khai.bao" = "hack"` | Trim `SmtpHost`, `SmtpPort = ""`, bỏ qua khoá lạ, không gọi `Encrypt` | [BR-06] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::UpdateSystemConfigs_KhoaThuong_TrimVaLuuNguyenVan_KhoaLaBiBoQua` |
| `SET-UT-017` | `UpdateSystemConfigs_KhoaBiMatKhacSmtp_MaHoaNhungKhongXoaDauCach` | Gửi `ai.gemini_api_key = " key with space "` | Trim hai đầu nhưng giữ khoảng trắng ở giữa, mã hoá thành `"ENC_key with space"`, trả `"******"` | [BR-06] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::UpdateSystemConfigs_KhoaBiMatKhacSmtp_MaHoaNhungKhongXoaDauCach` |
| `SET-UT-018` | `UpdateSystemConfigs_GiuPlaceholderMatKhau_KhongDoiGiaTriVaTraVeMask` | Gửi `smtp.password = "******"` | Giữ nguyên `"ENC_saved"`, không gọi `Encrypt`, trả `"******"` | [BR-06] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::UpdateSystemConfigs_GiuPlaceholderMatKhau_KhongDoiGiaTriVaTraVeMask` |
| `SET-UT-019` | `UpdateSystemConfigs_ChiSuaCauHinhToanHeThong_KhongSuaCauHinhTheoChiNhanh` | Có cả bản ghi `SiteId = 3` và `SiteId = null` cùng key | Chỉ cập nhật `SiteId = null`, bản ghi `SiteId = 3` giữ nguyên | [BR-06] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::UpdateSystemConfigs_ChiSuaCauHinhToanHeThong_KhongSuaCauHinhTheoChiNhanh` |

### 3.6 `GetSystemConfigsGroupedQueryHandler`

**File**: `HR.UnitTests/UserSettings/SystemSettingsTests.cs`  
**Phụ thuộc mock**: `ApplicationDbContext` InMemory, `IConfiguration` InMemory

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SET-UT-020` | `GetSystemConfigsGrouped_NeverReturnsSecret_AndReportsSourceFlags` | DB có `smtp.password = "ENC_SecretValue"` và `ai.gemini_api_key = ""` (có fallback trong file) | `smtp.password`: `ConfigValue = ""`, `IsSecret = true`, `HasValue = true`; `ai.gemini_api_key`: `HasValue = false`, `HasFileFallback = true` | [BR-05] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::GetSystemConfigsGrouped_NeverReturnsSecret_AndReportsSourceFlags` |
| `SET-UT-021` | `GetSystemConfigsGrouped_SapXepNhomTheoThuTuCoDinh_NhomTrongThanhKhac` | Seed đủ nhóm + nhóm rỗng + `SiteId = 2` + placeholder `***REDACTED***` | Thứ tự: `System`, `SMTP`, `AI`, `Zalo ZNS`, `Thanh toán`, `Alpha`, `Khác`, `Zeta`; bỏ qua `SiteId = 2`; placeholder có `ConfigValue = ""` và `HasValue = false` | [BR-05] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::GetSystemConfigsGrouped_SapXepNhomTheoThuTuCoDinh_NhomTrongThanhKhac` |

### 3.7 `IntegrationSettings`, `EncryptionService`, `DataSeeder.TryRepairMojibake`

**File**: `HR.UnitTests/UserSettings/SystemSettingsTests.cs`, `SettingConfigSeedTests.cs`, `EncryptionServiceTests.cs` (đề xuất)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `SET-UT-022` | `IntegrationSettings_PrefersAppValue_ThenFile_IgnoresPlaceholders` | DB có `ai.gemini_api_key` mã hoá, `smtp.password` là placeholder `***...`, `smtp.host` rỗng; file có `Gemini:ApiKey`, `Smtp:Password`, `Smtp:Host` | Ưu tiên DB giải mã cho Gemini; bỏ qua placeholder/rỗng để lấy file cho SMTP; key không có trả `null` | [BR-07] | ✅ `UnitTests/UserSettings/SystemSettingsTests.cs::IntegrationSettings_PrefersAppValue_ThenFile_IgnoresPlaceholders` |
| `SET-UT-023` | `TryRepairMojibake_ChuoiBiMaHoaHaiLan_KhoiPhucDungTiengViet` | `[Theory]` `"CÃ´ng ty TNHH HaMo Group - PhÃ²ng Tuyá»ƒn Dá»¥ng"`, `"MÃ¡y chá»§ SMTP gá»­i mail"` | Trả `true` và khôi phục đúng tiếng Việt có dấu | [BR-09] | ✅ `UnitTests/UserSettings/SettingConfigSeedTests.cs::TryRepairMojibake_ChuoiBiMaHoaHaiLan_KhoiPhucDungTiengViet` |
| `SET-UT-024` | `TryRepairMojibake_ChuoiBinhThuong_GiuNguyen` | `[Theory]` chuỗi tiếng Việt chuẩn, `"NGÃ BA HUẾ"`, email, `""`, `null` | Trả `false`, không biến đổi chuỗi | [BR-09] | ✅ `UnitTests/UserSettings/SettingConfigSeedTests.cs::TryRepairMojibake_ChuoiBinhThuong_GiuNguyen` |
| `SET-UT-025` | `Encrypt_And_Decrypt_ShouldReturnOriginalString` | Khởi tạo `EncryptionService` với `Security:EncryptionKey` hợp lệ; gọi `Encrypt` rồi `Decrypt` | Ciphertext khác plaintext; `Decrypt(ciphertext)` trả về đúng chuỗi gốc | [BR-08] | ✅ `HR.UnitTests/Security/EncryptionServiceTests.cs::Encrypt_And_Decrypt_ShouldReturnOriginalString` |
| `SET-UT-026` | `EncryptionService_ThieuKhoaMaHoa_NemInvalidOperationException` | `IConfiguration` không có cả `Security:EncryptionKey` lẫn `ENCRYPTION_KEY` | Constructor ném `InvalidOperationException` | [BR-08] | ✅ `HR.UnitTests/Security/EncryptionServiceTests.cs::EncryptionService_ThieuKhoaMaHoa_NemInvalidOperationException` |
| `SET-UT-027` | `Decrypt_WithInvalidCipherText_ShouldReturnInputSafely` | Gọi `Decrypt("plain-text-cu")` hoặc `Decrypt("")` | Trả nguyên văn chuỗi đầu vào, không ném exception | [BR-08] | ✅ `HR.UnitTests/Security/EncryptionServiceTests.cs::Decrypt_WithInvalidCipherText_ShouldReturnInputSafely` + `::Decrypt_WithNullOrEmpty_ShouldReturnSameValue` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (`WebApplicationFactory<Program>`) + Testcontainers MySQL (`backend/tests/HR.IntegrationTests/UserSettings/UserSettingsEndpointTests.cs` — đề xuất).

### 4.1 `GET /api/v1/user-settings/me` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SET-IT-001` | Lấy cài đặt mặc định khi chưa cấu hình | User đã đăng nhập, chưa có row trong `user_settings` | `200 OK`, `themeMode = "Light"`, `language = "vi"` | [BR-01] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetMySettings_ChuaCauHinh_TraVeMacDinh` |
| `SET-IT-002` | Lấy cài đặt đã lưu của user | User đã có `(Dark, "en")` trong DB | `200 OK`, `themeMode = "Dark"`, `language = "en"` | [BR-01] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetMySettings_DaLuu_TraVeGiaTriDaLuu` |
| `SET-IT-003` | Chưa đăng nhập | Không gửi token | `401 Unauthorized` | [BR-01] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetMySettings_ChuaDangNhap_TraVe401` |

### 4.2 `PUT /api/v1/user-settings/me/theme` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SET-IT-004` | Đổi theme hợp lệ khi đã có `language = "en"` | Body `{"themeMode": "Dark"}` | `200 OK`, `themeMode = "Dark"`, `language = "en"`, DB cập nhật | [BR-02] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateTheme_HopLe_GiuNgonNguVaCapNhatDb` |
| `SET-IT-005` | `themeMode` không nằm trong enum | Body `{"themeMode": 99}` | `400 Bad Request` (`VALIDATION_FAILED`) | [BR-02] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateTheme_NgoaiEnum_TraVe400` |
| `SET-IT-006` | Chưa đăng nhập | Không gửi token | `401 Unauthorized` | [BR-02] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateTheme_ChuaDangNhap_TraVe401` |

### 4.3 `PUT /api/v1/user-settings/me/language` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SET-IT-007` | Đổi ngôn ngữ sang `"en"` | Body `{"language": "en"}` | `200 OK`, `language = "en"`, DB cập nhật | [BR-03] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateLanguage_HopLe_CapNhatDb` |
| `SET-IT-008` | Ngôn ngữ không hợp lệ (`"fr"` hoặc rỗng) | Body `{"language": "fr"}` | `400 Bad Request` (`VALIDATION_FAILED`) | [BR-03] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateLanguage_KhongHopLe_TraVe400` |
| `SET-IT-009` | Chưa đăng nhập | Không gửi token | `401 Unauthorized` | [BR-03] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateLanguage_ChuaDangNhap_TraVe401` |

### 4.4 `GET /api/v1/user-settings/columns/{gridKey}` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SET-IT-010` | Lấy cấu hình cột đã lưu | User đã lưu cấu hình cột cho `gridKey = "jobs"` | `200 OK`, `gridKey = "jobs"`, đúng `columnSettingsJson` | [BR-04] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetColumnSetting_DaLuu_TraVeDungCauHinh` |
| `SET-IT-011` | Chưa có cấu hình cho `gridKey` | `gridKey = "unknown-grid"` | `200 OK`, `columnSettingsJson = ""` | [BR-04] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetColumnSetting_ChuaCoCauHinh_TraVeChuoiRong` |
| `SET-IT-012` | Chưa đăng nhập | Không gửi token | `401 Unauthorized` | [BR-04] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetColumnSetting_ChuaDangNhap_TraVe401` |

### 4.5 `PUT /api/v1/user-settings/columns/{gridKey}` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SET-IT-013` | Lưu cấu hình cột mới | Body `{"columnSettingsJson": "[\"title\",\"salary\"]"}` | `200 OK`, DB có bản ghi đúng `UserId` + `GridKey` | [BR-04] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateColumnSetting_Moi_LuuDungUserVaGridKey` |
| `SET-IT-014` | Thiếu trường bắt buộc (`columnSettingsJson` null) | Body `{}` | `400 Bad Request` | [BR-04] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateColumnSetting_ThieuTruongBatBuoc_TraVe400` |
| `SET-IT-015` | Chưa đăng nhập | Không gửi token | `401 Unauthorized` | [BR-04] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateColumnSetting_ChuaDangNhap_TraVe401` |

### 4.6 `GET /api/v1/user-settings/system-configs` — permission `system:config`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SET-IT-016` | Admin có `system:config` lấy cấu hình nhóm | Token Admin có quyền `system:config` | `200 OK`, nhóm theo thứ tự, khoá bí mật trả `configValue = ""` và `isSecret = true` | [BR-05] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetSystemConfigs_Admin_TraVeNhomVaCheKhoaBiMat` |
| `SET-IT-017` | User thường không có quyền `system:config` | Token Ứng viên / NTD | `403 Forbidden` | [BR-05] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetSystemConfigs_KhongCoQuyen_TraVe403` |
| `SET-IT-018` | Chưa đăng nhập | Không gửi token | `401 Unauthorized` | [BR-05] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::GetSystemConfigs_ChuaDangNhap_TraVe401` |

### 4.7 `PUT /api/v1/user-settings/system-configs` — permission `system:config`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `SET-IT-019` | Admin cập nhật `smtp.host` và `smtp.password` | Token có `system:config`, body 2 item hợp lệ | `200 OK`, response che `smtp.password = "******"`, DB lưu giá trị đã mã hoá AES | [BR-06] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateSystemConfigs_Admin_CheMatKhauVaMaHoaTrongDb` |
| `SET-IT-020` | Gửi danh sách rỗng | Token có `system:config`, body `{"items": []}` | `200`/`400` với `success = false`, `error.code = "INVALID_INPUT"` | [BR-06] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateSystemConfigs_DanhSachRong_TraVeInvalidInput` |
| `SET-IT-021` | User không có quyền `system:config` | Token user thường | `403 Forbidden`, DB không đổi | [BR-06] | ✅ `HR.IntegrationTests/UserSettings/UserSettingsControllerIntegrationTests.cs::UpdateSystemConfigs_KhongCoQuyen_TraVe403VaDbKhongDoi` |

---

## 5. Frontend Tests

### 5.1 `user-setting.service.ts` (`frontend/src/app/features/user-settings/services/user-setting.service.ts`)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `SET-FE-001` | `getMySettings()` | Gọi API lấy cài đặt cá nhân | `api.get('/user-settings/me')` được gọi đúng URL | ✅ `frontend/src/app/features/user-settings/services/user-setting.service.spec.ts::getMySettings_ShouldCallMeEndpoint` |
| `SET-FE-002` | `updateTheme(dto)` | Gửi `UpdateThemeDto` | `api.put('/user-settings/me/theme', dto)` | ✅ `frontend/src/app/features/user-settings/services/user-setting.service.spec.ts::updateTheme_ShouldPutDto` |
| `SET-FE-003` | `updateLanguage(language)` | Gửi mã ngôn ngữ | `api.put('/user-settings/me/language', { language })` | ✅ `frontend/src/app/features/user-settings/services/user-setting.service.spec.ts::updateLanguage_ShouldPutLanguageBody` |
| `SET-FE-004` | `getColumnSettings(gridKey)` | Gửi `gridKey` | `api.get('/user-settings/columns/' + gridKey)` | ✅ `frontend/src/app/features/user-settings/services/user-setting.service.spec.ts::getColumnSettings_ShouldCallGridKeyUrl` |
| `SET-FE-005` | `updateColumnSettings(gridKey, json)` | Gửi `gridKey` và JSON cột | `api.put('/user-settings/columns/' + gridKey, { columnSettingsJson: json })` | ✅ `frontend/src/app/features/user-settings/services/user-setting.service.spec.ts::updateColumnSettings_ShouldPutJsonBody` |
| `SET-FE-006` | `getSystemConfigsGrouped()` | Gọi API lấy cấu hình hệ thống | `api.get('/user-settings/system-configs')` | ✅ `frontend/src/app/features/user-settings/services/user-setting.service.spec.ts::getSystemConfigsGrouped_ShouldCallSystemConfigs` |
| `SET-FE-007` | `updateSystemConfigs(items)` | Gửi danh sách cấu hình cập nhật | `api.put('/user-settings/system-configs', { items })` | ✅ `frontend/src/app/features/user-settings/services/user-setting.service.spec.ts::updateSystemConfigs_ShouldPutItems` |

### 5.2 `ThemeContext.tsx`

| ID | Test case | Kỳ vọng | TT |
|----|-----------|---------|----|
| `SET-FE-008` | Khởi tạo khi có `token` trong `localStorage` | Gọi `getMySettings()`, đồng bộ `themeMode`, `language` vào state, `localStorage` và `i18n.changeLanguage` | ✅ `frontend/src/app/features/user-settings/contexts/ThemeContext.spec.tsx::init_WithToken_ShouldLoadSettingsFromApi` |
| `SET-FE-009` | `toggleTheme()` khi đang `Light` | Đổi sang `Dark`, thêm class `dark-mode` lên `documentElement`/`body`, gọi `updateTheme({ themeMode: 'Dark' })` nếu có token | ✅ `frontend/src/app/features/user-settings/contexts/ThemeContext.spec.tsx::toggleTheme_FromLight_ShouldSwitchToDarkAndSync` |
| `SET-FE-010` | `changeLanguage('en')` | Cập nhật `localStorage`, gọi `i18n.changeLanguage('en')`, gọi `updateLanguage('en')` nếu có token | ✅ `frontend/src/app/features/user-settings/contexts/ThemeContext.spec.tsx::changeLanguage_ShouldPersistAndSync` |

---

## 6. End-to-End (Manual) Test Checklist

### 6.1 `SET-E2E-01` Đổi giao diện sáng/tối và ngôn ngữ đồng bộ sau reload [BR-01, BR-02, BR-03]

- [ ] Đăng nhập với tài khoản bất kỳ (ví dụ `candidate@example.com`)
- [ ] Bấm nút chuyển theme sang `Dark` → giao diện chuyển nền tối ngay lập tức
- [ ] Chuyển ngôn ngữ sang `en` → nhãn giao diện chuyển sang tiếng Anh
- [ ] Tải lại trang (F5) → giao diện vẫn giữ `Dark` và `en` (đồng bộ từ `/api/v1/user-settings/me`)
- [ ] Đăng xuất và đăng nhập lại trên trình duyệt khác → vẫn giữ `Dark` và `en`

### 6.2 `SET-E2E-02` Lưu cấu hình cột bảng theo từng màn hình [BR-04]

- [ ] Mở trang quản lý bảng có hỗ trợ ẩn/hiện cột (ví dụ danh sách tin tuyển dụng)
- [ ] Ẩn bớt một cột và tải lại trang
- **Kỳ vọng**: Danh sách vẫn giữ nguyên cấu hình cột đã chọn cho đúng `gridKey` của người dùng đó.

### 6.3 `SET-E2E-03` Admin cập nhật cấu hình hệ thống & bí mật [BR-05, BR-06, BR-07]

- [ ] Đăng nhập bằng tài khoản Admin có quyền `system:config`, vào trang Cấu hình hệ thống
- [ ] Kiểm tra các ô bí mật (`smtp.password`, `ai.gemini_api_key`) không lộ giá trị thật
- [ ] Nhập `smtp.password` mới (có khoảng trắng) và bấm Lưu → tải lại trang vẫn báo đã có giá trị (`HasValue = true`), không hiện mật khẩu thật
- [ ] Bấm nút xoá (Clear) giá trị bí mật → hệ thống quay về dùng giá trị từ file cấu hình (`.env`/appsettings) nếu có
- [ ] Thử truy cập API `GET /api/v1/user-settings/system-configs` bằng tài khoản không phải Admin → bị chặn `403`

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` | 1 Admin (có permission `system:config`), 1 User thường (không có `system:config`) |
| `user_settings` | User đã cấu hình `(Dark, "en")` và user chưa có bản ghi |
| `user_column_settings` | 1 bản ghi cho `gridKey = "jobs"` |
| `setting_configs` | Các khoá hệ thống (`SiteId = null`) thuộc các nhóm `System`, `SMTP`, `AI`, `Zalo ZNS`, `Thanh toán` và 1 bản ghi theo chi nhánh (`SiteId != null`) |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ unit test mục 3 pass, không còn ca ⏳ hoặc 🐞
- [ ] Toàn bộ integration test mục 4 (7 endpoint) pass trên MySQL Testcontainers
- [ ] Unit test FE cho `user-setting.service.ts` và `ThemeContext.tsx` pass
- [ ] E2E checklist mục 6 pass 100%, không có `console.error`
- [ ] Không lộ giá trị bí mật trong response API hoặc log

---

## 9. Open Questions

- [ ] **UpdatedAt không theo `IDateTimeProvider`**: `UpdateThemeHandler`, `UpdateLanguageHandler`, `UpdateUserColumnSettingHandler` truyền `_dateTime.Now` nhưng `ApplicationDbContext.SaveChangesAsync` ghi đè `UpdatedAt = DateTime.Now`, khiến test dùng mock clock không kiểm soát được `UpdatedAt` (hiện test phải dùng `BeCloseTo(DateTime.Now, 10s)`). Cần chốt sửa `ApplicationDbContext` dùng `IDateTimeProvider` hay giữ nguyên.
- [ ] **`UserSavedFilterDto` là code chết**: file `backend/src/HR.Application/UserSettings/Dtos/UserSavedFilterDto.cs` chưa có entity, handler hay endpoint nào sử dụng. Cần chốt xoá bỏ hay triển khai tính năng lưu bộ lọc.
- [ ] **Kiểm tra `UserId <= 0` không đồng nhất**: `UpdateUserColumnSettingHandler` và `GetUserColumnSettingHandler` kiểm tra `userId <= 0` trả `Fail("UNAUTHORIZED")`, trong khi `UpdateThemeHandler`, `UpdateLanguageHandler`, `GetMyUserSettingsHandler` không kiểm tra (phụ thuộc `[Authorize]` ở controller).

---

## 10. Checklist hoàn thành

- [x] Mọi endpoint trong `UserSettingsController` (7/7) có ≥ 1 happy + 2 error path
- [x] Mọi Handler & Validator trong `UserSettings` có unit test
- [x] Mọi BR trong 2.1 có truy vết sang test case (Phụ lục B)
- [x] Lỗi đã biết (BUG-SET-01) đã ghi nhận trạng thái Đã sửa ở Phụ lục A
- [x] Không có placeholder, câu cắt dở hay thông tin bịa đặt

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-SET-01` | Trung bình | `UserSettings/Commands/UpdateTheme/UpdateThemeHandler.cs:51` | User đã có cài đặt (`Language = "en"`), gọi `UpdateTheme` → response trả `Language = null` làm FE hiểu nhầm ngôn ngữ | Trả về `Language = setting.Language` trong `UserSettingDto` | `SET-UT-002` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `SET-UT-007`, `SET-UT-008` | `SET-IT-001`..`003` | `SET-E2E-01` |
| [BR-02] | `SET-UT-001`..`003` | `SET-IT-004`..`006` | `SET-E2E-01` |
| [BR-03] | `SET-UT-004`..`006` | `SET-IT-007`..`009` | `SET-E2E-01` |
| [BR-04] | `SET-UT-009`..`012` | `SET-IT-010`..`015` | `SET-E2E-02` |
| [BR-05] | `SET-UT-020`, `SET-UT-021` | `SET-IT-016`..`018` | `SET-E2E-03` |
| [BR-06] | `SET-UT-013`..`019` | `SET-IT-019`..`021` | `SET-E2E-03` |
| [BR-07] | `SET-UT-022` | `SET-IT-016`, `SET-IT-019` | `SET-E2E-03` |
| [BR-08] | `SET-UT-025`..`027` | `SET-IT-019` | — |
| [BR-09] | `SET-UT-023`, `SET-UT-024` | — | — |
