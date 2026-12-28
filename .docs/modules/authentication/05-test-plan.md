# 05 — Test Plan: Xác thực & Phiên đăng nhập (Authentication)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Xác thực: đăng ký, đăng nhập (mật khẩu / Google), refresh token, đăng xuất, quên / đặt lại mật khẩu, xác thực email, thông tin tài khoản hiện tại, menu theo quyền, quản lý phiên, hồ sơ cá nhân & đổi mật khẩu. Kỳ vọng luôn ghi theo hành vi ĐÚNG; khi hoàn thành chỉ đổi cột TT.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `02-data-model.md`, `03-api-contract.md`, `04-ui-spec.md` (bản 2026-08, nhiều chỗ lệch code — xem mục 9). Hành vi đúng lấy theo code hiện tại + quy tắc bảo mật.
> **Phạm vi code**:
> - `backend/src/HR.Application/Auth/**` (Commands: Login, Logout, RefreshToken, RegisterCandidate, RegisterEmployer, GoogleLogin, ForgotPassword, ResetPasswordWithToken, VerifyEmail, ResendVerificationEmail; Queries: GetCurrentUserInfo, GetAuthorizedMenus; Sessions: GetActiveSessions, RevokeSession, RevokeAllUserSessions)
> - `backend/src/HR.Application/Profile/**` (GetMyProfile, ChangePassword), `Common/Helpers/UserSessionHelper.cs`, `Common/Security/PasswordPolicy.cs`
> - `backend/src/HR.API/Controllers/AuthController.cs`, `ProfileController.cs` (rate limit `AuthLimiter`)
> - FE: `frontend/src/app/core/services/auth.service.ts`, `profile.service.ts`, `realtime-auth.service.ts`, `api.service.ts` (refresh interceptor), route guard `ProtectedRoute` / `GuestRoute` / `PermissionRoute` trong `frontend/src/app/routes.tsx`
> - Ngoài phạm vi (module khác): `RolePermissionHelper`, `RoleLevelHelper`, `CurrentUserService`, `[RequirePermission]` → `rbac_permissions`; CRUD tài khoản, ẩn danh hoá → `users`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `AUTH` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Handler, Validator, helper phiên (`UserSessionHelper`) | xUnit + FluentAssertions + NSubstitute, EF Core InMemory (`IApplicationDbContext`) | ✅ |
| Integration (BE) | Mọi endpoint `AuthController`, `ProfileController`: HTTP → DB, JWT thật + `TestAuthHandler` | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `auth.service`, `profile.service`, `realtime-auth.service`, refresh interceptor, route guard | Vitest (+ React Testing Library cho guard) | ✅ |
| E2E | Luồng đăng ký → đăng nhập → quên mật khẩu → quản lý phiên, Google thật | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch**. Nhánh không thể xảy ra qua HTTP (ví dụ `userId == 0` trong `ChangePasswordCommandHandler`/`GetMyProfileQueryHandler` khi endpoint đã `[Authorize]`) vẫn phải có unit test.
- Integration: mọi endpoint ≥ 1 happy path + 2 error path (401/403/404/400/409 tuỳ endpoint).
- Mock chuẩn: `IApplicationDbContext` (InMemory), `IPasswordHasher`, `IJwtService`, `ICurrentUserService`, `ISessionValidationService`, `IEmailService`, `IConfiguration`, `ILogger<>`; Google token: sau khi sửa BUG-AUTH-01 mock `IGoogleTokenValidator`.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Email đăng ký duy nhất toàn hệ thống; so sánh sau `Trim().ToLower()` | 01-spec BR-01; `RegisterCandidateHandler.cs:26-31`, `RegisterEmployerHandler.cs:27-32` |
| [BR-02] | Mật khẩu mạnh: 8–50 ký tự, có chữ hoa, chữ thường, chữ số (`PasswordPolicy.StrongPassword`); đổi mật khẩu còn yêu cầu ký tự đặc biệt | 01-spec BR-02; `Common/Security/PasswordPolicy.cs`, `Profile/Validators.cs:12-18` |
| [BR-03] | Đăng ký NTD luôn tạo công ty MỚI (`DRAFT`, `IsVerified=false`), user `PENDING_APPROVAL`, Employer `OWNER`; không gắn vào công ty trùng tên | 01-spec BR-03 (đã điều chỉnh); `RegisterEmployerHandler.cs:40-81` |
| [BR-04] | Đăng ký ứng viên: user `ACTIVE`, `AccountType.User`, vai trò CANDIDATE/“Ứng viên”, hồ sơ Candidate, UserRole + UserPermission kế thừa vai trò; site đầu tiên hoặc 1 | `RegisterCandidateHandler.cs:33-82` |
| [BR-05] | Đăng nhập sai email hoặc sai mật khẩu → cùng mã `AUTH_INVALID_CREDENTIALS`, cùng thông điệp (không lộ email tồn tại); kiểm tra mật khẩu TRƯỚC trạng thái khoá | `LoginHandler.cs:41-44` |
| [BR-06] | Tài khoản `BLOCKED`, `IsActive=false` hoặc đã xoá mềm (`DeletedAt != null`) không đăng nhập / refresh được | `LoginHandler.cs:46-49`, `RefreshTokenHandler.cs:41-44`, G2 |
| [BR-07] | Refresh token hạn 7 ngày, dùng một lần (xoay vòng); giữ nguyên `SessionId`; phiên bị thu hồi → `AUTH_SESSION_REVOKED`; dùng lại token đã xoay → thu hồi cả phiên | `RefreshTokenHandler.cs:31-76`, G2 |
| [BR-08] | Đăng xuất thu hồi refresh token + phiên (`sid`), xoá cache phiên → access token còn hạn bị từ chối ngay | `LogoutHandler.cs:24-46` |
| [BR-09] | Quên mật khẩu: luôn trả `true` (không lộ email), token 32 byte hex, hiệu lực 1 giờ, yêu cầu mới thay token cũ; thời gian phản hồi không phụ thuộc email tồn tại | `ForgotPasswordCommand.cs:19-63`, G2 |
| [BR-10] | Đặt lại mật khẩu bằng token: so sánh hằng thời gian, dùng một lần, hết hạn → `TOKEN_EXPIRED`, token không có hạn → không hợp lệ; thành công thu hồi MỌI phiên + refresh token | `ResetPasswordWithTokenCommand.cs:33-64`, G2 |
| [BR-11] | Xác thực email: token hiệu lực 24 giờ, dùng một lần; gửi lại không gửi mail khi đã xác thực hoặc email không tồn tại | `VerifyEmailCommand.cs`, `ResendVerificationEmailCommand.cs` |
| [BR-12] | Đăng nhập Google: token phải được xác minh với Google kể cả `aud` (Client ID của hệ thống) và `iss`; `email_verified` phải true; email mới → tự tạo Ứng viên đã xác thực | `GoogleLoginCommand.cs:35-168`, G2 |
| [BR-13] | Google liên kết vào tài khoản có sẵn CHƯA xác thực email: huỷ mật khẩu cũ + thu hồi mọi phiên; avatar chỉ lấy từ token đã xác minh, không từ `request.AvatarUrl` | G2; `GoogleLoginCommand.cs:169-185` |
| [BR-14] | Token chứa quyền hiệu lực = hợp quyền các vai trò ĐANG kích hoạt (chính + phụ), `minRoleLevel` (mặc định 5), `sid`, `pv` | `LoginHandler.cs:61-81`, `RolePermissionHelper.cs` |
| [BR-15] | Menu: Super Admin thấy tất cả; người khác thấy menu có quyền + toàn bộ menu cha; vai trò bị tắt không cấp menu; menu `IsActive=false` không hiển thị | `GetAuthorizedMenusQueryHandler.cs`, G2 |
| [BR-16] | Quản lý phiên: xem cần `user:view`, thu hồi cần `user:update`; phiên hết hạn tự đánh dấu thu hồi khi liệt kê; không thu hồi được phiên của người cấp cao hơn; thu hồi lại phiên đã thu hồi không ghi đè `RevokedAt/RevokedBy` | `AuthController.cs:130-159`, `Sessions/*.cs`, G2 |
| [BR-17] | Đổi mật khẩu: đúng mật khẩu cũ, mới khác cũ, nhập lại trùng; thu hồi mọi phiên KHÁC, giữ phiên hiện tại | `Profile/CommandHandlers.cs:16-55` |
| [BR-18] | Hồ sơ của tôi chỉ trả cho tài khoản `IsActive`; giá trị mặc định khi thiếu dữ liệu (`Trụ sở chính`, `Chưa cập nhật`, `Nhân viên`) | `Profile/QueryHandlers.cs:13-58` |
| [BR-19] | Rate limit `AuthLimiter`: 20 request/phút/IP cho `/auth/*` (trừ `menus`, `me`, `sessions*` đã `DisableRateLimiting`) | `AuthController.cs:19`, `ApiSecurityIntegrationTests` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17, `report5/Summary.txt`)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `LoginHandler`, `LoginValidator`, `RefreshTokenHandler`, `LogoutHandler` | 100% | Logout chỉ được phủ qua integration, chưa có unit test riêng |
| `RegisterCandidateHandler` / `RegisterEmployerHandler` + Validator | 100% | |
| `ForgotPassword…`, `ResetPasswordWithToken…`, `VerifyEmail…`, `ResendVerificationEmail…` | 100% | |
| `GoogleLoginCommandHandler` | **16.1%** | `new HttpClient()` gọi thẳng Google → không giả lập được nhánh thành công (BUG-AUTH-01) |
| `GetCurrentUserInfoQueryHandler` | 100% | chỉ qua integration (`/auth/me`) |
| `GetAuthorizedMenusQueryHandler` | 100% | |
| `GetActiveSessions…`, `RevokeSession…`, `RevokeAllUserSessions…` | 100% | |
| `ChangePasswordCommandHandler`, `ChangePasswordValidator`, `GetMyProfileQueryHandler` | 100% | |
| `UserSessionHelper`, `PasswordPolicy` | 100% | |
| `AuthController` | 36.9% | chưa có integration cho register/employer, forgot/reset/verify/resend, google, menus, sessions |
| `ProfileController` | 0% | chưa có integration |
| `JwtService` / `PasswordHasher` / `SessionValidationService` (Infrastructure) | 85.4% / 66.6% / 60% | phủ gián tiếp qua integration |

Khoảng trống chính: nhánh thành công của Google login (cần tách `IGoogleTokenValidator`), unit test riêng cho Logout/GetCurrentUserInfo, integration cho 11/15 endpoint, FE chỉ có 5 ca cho `auth.service`.

---

## 3. Unit Tests (Backend)

Thư mục: `backend/tests/HR.UnitTests/Authentication/`, `backend/tests/HR.UnitTests/Profile/`. Đường dẫn trong cột TT tính từ `backend/tests/`.

### 3.1 `LoginHandler` + `LoginValidator`

**File**: `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs` (đề xuất thêm ca mới cùng file)   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `IPasswordHasher`, `IJwtService`, `ICurrentUserService` (ClientIp, UserAgent)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-001` | `DangNhap_EmailKhongTonTai_NemInvalidCredentials` | Không có user với email | `BadRequestException` code `AUTH_INVALID_CREDENTIALS`; không tạo RefreshToken/UserSession | [BR-05] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_EmailKhongTonTai_NemInvalidCredentials` |
| `AUTH-UT-002` | `DangNhap_SaiMatKhau_CungMaLoiVaThongDiepVoiEmailKhongTonTai` | Email đúng, `Verify` trả false | Cùng code + cùng message với AUTH-UT-001 | [BR-05] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_SaiMatKhau_CungMaLoiVaThongDiepVoiEmailKhongTonTai` |
| `AUTH-UT-003` | `DangNhap_TaiKhoanBiKhoaHoacVoHieu_NemForbidden` | [Theory] (`BLOCKED`, IsActive=true), (`ACTIVE`, IsActive=false); mật khẩu đúng | `ForbiddenException` code `AUTH_ACCOUNT_BLOCKED`; không cấp token | [BR-06] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_TaiKhoanBiKhoaHoacVoHieu_NemForbidden` |
| `AUTH-UT-004` | `DangNhap_TaiKhoanBiKhoaNhungSaiMatKhau_VanBaoSaiThongTin` | User BLOCKED, mật khẩu sai | `AUTH_INVALID_CREDENTIALS` (không lộ trạng thái khoá) | [BR-05] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_TaiKhoanBiKhoaNhungSaiMatKhau_VanBaoSaiThongTin` |
| `AUTH-UT-005` | `DangNhap_TaiKhoanDaXoaMem_NemInvalidCredentials` | User `DeletedAt != null`, `IsActive=true`, `Status=ACTIVE`, mật khẩu đúng | `BadRequestException` `AUTH_INVALID_CREDENTIALS` (coi như không tồn tại); không tạo phiên | [BR-06] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_TaiKhoanDaXoaMem_NemInvalidCredentials` |
| `AUTH-UT-006` | `DangNhap_HopLe_TaoRefreshTokenPhienVaAccessTokenVoiQuyenCuaVaiTroDangKichHoat` | User ACTIVE, vai trò chính + 1 vai trò phụ, 1 vai trò tắt | RefreshToken hạn ~7 ngày, `IsRevoked=false`; 1 `UserSession` (SessionId, IP, Browser, DeviceName); `GenerateToken` nhận quyền chỉ của vai trò đang bật, `sessionId`, `permissionsVersion=0`; `User.Permissions` khớp | [BR-14] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_HopLe_TaoRefreshTokenPhienVaAccessTokenVoiQuyenCuaVaiTroDangKichHoat` |
| `AUTH-UT-007` | `DangNhap_EmailHoaThuongVaKhoangTrang_VanDangNhapDuoc` | Lưu `a@x.com`; nhập `"  A@X.COM "` | Đăng nhập thành công (email chuẩn hoá Trim + lower) | [BR-01] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_EmailHoaThuongVaKhoangTrang_VanDangNhapDuoc` |
| `AUTH-UT-008` | `DangNhap_TenHienThi_LayTheoThuTuUuTien` | [Theory/MemberData] FullName → Candidate.FullName → Company.Name → phần trước `@` | `User.FullName` đúng thứ tự ưu tiên (FullName chỉ khoảng trắng bị bỏ qua) | — | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_TenHienThi_LayTheoThuTuUuTien` |
| `AUTH-UT-009` | `DangNhap_AnhDaiDienVaLogoCongTy_LayTheoThuTuUuTien` | [Theory] 4 tổ hợp user/candidate/LogoUrl/Logo | `AvatarUrl` = user → candidate → company.LogoUrl; `CompanyLogoUrl` = LogoUrl → Logo | — | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_AnhDaiDienVaLogoCongTy_LayTheoThuTuUuTien` |
| `AUTH-UT-010` | `DangNhap_KhongCoVaiTroNaoDangKichHoat_MinRoleLevelThapNhatVaKhongCoQuyen` | Mọi vai trò của user bị tắt | `minRoleLevel = 5`, `permissions` rỗng | [BR-14] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_KhongCoVaiTroNaoDangKichHoat_MinRoleLevelThapNhatVaKhongCoQuyen` |
| `AUTH-UT-011` | `DangNhap_NhaTuyenDungChuaGanCongTy_KhongCoThongTinCongTyVaTenLayTuEmail` | Employer không có Company | `CompanyId/CompanyName/CompanyLogoUrl = null` | — | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_NhaTuyenDungChuaGanCongTy_KhongCoThongTinCongTyVaTenLayTuEmail` |
| `AUTH-UT-012` | `DangNhap_HaiLan_TaoHaiPhienVaRefreshTokenKhacNhau` | Đăng nhập 2 lần | 2 SessionId, 2 refresh token khác nhau, phiên 1 không bị thu hồi | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::DangNhap_HaiLan_TaoHaiPhienVaRefreshTokenKhacNhau` |
| `AUTH-UT-013` | `ValidatorDangNhap_EmailHoacMatKhauKhongHopLe_BaoLoiDungTruong` | [Theory] Email rỗng; Email `"abc"`; Password rỗng | Lỗi đúng trường (`Email không được để trống` / `Email không hợp lệ` / `Mật khẩu không được để trống`) | — | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangNhap_EmailHoacMatKhauKhongHopLe_BaoLoiDungTruong` |
| `AUTH-UT-014` | `ValidatorDangNhap_DuLieuHopLe_KhongCoLoi` | Email + mật khẩu hợp lệ | Không lỗi | — | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangNhap_DuLieuHopLe_KhongCoLoi` |

### 3.2 `RefreshTokenHandler` + `RefreshTokenValidator`

**File**: `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IJwtService`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-015` | `LamMoiToken_TokenKhongTonTai_NemUnauthorized` | Token không có trong DB | `UnauthorizedException` `AUTH_INVALID_REFRESH_TOKEN` | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_TokenKhongTonTai_NemUnauthorized` |
| `AUTH-UT-016` | `LamMoiToken_TokenDaThuHoi_NemUnauthorized` | `IsRevoked = true`, phiên KHÔNG liên quan | `AUTH_INVALID_REFRESH_TOKEN` | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_TokenDaThuHoi_NemUnauthorized` |
| `AUTH-UT-017` | `LamMoiToken_TokenHetHan_NemUnauthorized` | `ExpiresAt < UtcNow` | `AUTH_INVALID_REFRESH_TOKEN` | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_TokenHetHan_NemUnauthorized` |
| `AUTH-UT-018` | `LamMoiToken_TaiKhoanBiKhoa_NemForbiddenVaKhongCapTokenMoi` | [Theory] BLOCKED / IsActive=false | `ForbiddenException` `AUTH_ACCOUNT_BLOCKED`; không thêm RefreshToken | [BR-06] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_TaiKhoanBiKhoa_NemForbiddenVaKhongCapTokenMoi` |
| `AUTH-UT-019` | `LamMoiToken_TaiKhoanDaXoaMem_NemUnauthorized` | User `DeletedAt != null`, IsActive=true | `UnauthorizedException` `AUTH_INVALID_REFRESH_TOKEN` hoặc `ForbiddenException` `AUTH_ACCOUNT_BLOCKED`; không cấp token | [BR-06] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_TaiKhoanDaXoaMem_NemUnauthorized` |
| `AUTH-UT-020` | `LamMoiToken_PhienBiThuHoi_NemSessionRevokedVaKhongLuuTokenMoi` | Phiên của token `IsRevoked=true` | `UnauthorizedException` `AUTH_SESSION_REVOKED`; không SaveChanges token mới | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_PhienBiThuHoi_NemSessionRevokedVaKhongLuuTokenMoi` |
| `AUTH-UT-021` | `LamMoiToken_CoPhien_XoayTokenGiuNguyenSessionId` | Token hợp lệ + phiên | Token cũ `IsRevoked=true`; token mới hạn 7 ngày; phiên giữ `SessionId`, cập nhật `RefreshToken`, `ExpiresAt`, `LastActiveAt` | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_CoPhien_XoayTokenGiuNguyenSessionId` |
| `AUTH-UT-022` | `LamMoiToken_KhongCoPhien_TaoPhienMoi` | Token hợp lệ, không có `UserSession` (dữ liệu cũ) | Tạo phiên mới gắn token mới | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_KhongCoPhien_TaoPhienMoi` |
| `AUTH-UT-023` | `LamMoiToken_DungLaiTokenCuSauKhiXoay_NemUnauthorized` | Refresh lần 1 thành công; dùng lại token cũ | `AUTH_INVALID_REFRESH_TOKEN` | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_DungLaiTokenCuSauKhiXoay_NemUnauthorized` |
| `AUTH-UT-024` | `LamMoiToken_DungLaiTokenDaXoay_ThuHoiCaPhienVaTokenMoi` | Refresh A→B; kẻ gian gửi lại A | Ném `AUTH_INVALID_REFRESH_TOKEN` VÀ phiên chứa B bị `IsRevoked=true`, token B bị thu hồi, cache phiên bị xoá (phát hiện đánh cắp token) | [BR-07] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_DungLaiTokenDaXoay_ThuHoiCaPhienVaTokenMoi` |
| `AUTH-UT-025` | `LamMoiToken_TraVeQuyenTheoVaiTroDangKichHoat` | Vai trò phụ vừa bị tắt sau khi đăng nhập | Token mới không còn quyền của vai trò tắt; `permissionsVersion` lấy từ phiên | [BR-14] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::LamMoiToken_TraVeQuyenTheoVaiTroDangKichHoat` |
| `AUTH-UT-026` | `ValidatorLamMoiToken_TokenRong_BaoLoi` | [Theory] `""`, `null` | Lỗi trường `RefreshToken` | — | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorLamMoiToken_TokenRong_BaoLoi` |

### 3.3 `LogoutHandler` + `LogoutValidator`

**File đề xuất**: `HR.UnitTests/Authentication/LogoutHandlerTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService` (SessionId, UserId), `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-027` | `DangXuat_TokenVaPhienHopLe_ThuHoiTokenPhienVaXoaCache` | Có token + phiên, `SessionId` hiện tại khớp | Token `IsRevoked`; phiên `IsRevoked`, `RevokedAt` set, `RevokedBy = UserId`; `InvalidateSessionCache(sid)` gọi 1 lần; trả `true` | [BR-08] | ✅ `HR.UnitTests/Authentication/LogoutHandlerTests.cs::DangXuat_TokenVaPhienHopLe_ThuHoiTokenPhienVaXoaCache` |
| `AUTH-UT-028` | `DangXuat_KhongCoSessionIdTimPhienTheoRefreshToken` | `SessionId = null`, phiên có `RefreshToken` khớp | Phiên đó bị thu hồi | [BR-08] | ✅ `HR.UnitTests/Authentication/LogoutHandlerTests.cs::DangXuat_KhongCoSessionIdTimPhienTheoRefreshToken` |
| `AUTH-UT-029` | `DangXuat_TokenKhongTonTai_VanTraVeTrue` | Token lạ, không có phiên | Trả `true`, không lỗi, không gọi InvalidateSessionCache | [BR-08] | ✅ `HR.UnitTests/Authentication/LogoutHandlerTests.cs::DangXuat_TokenKhongTonTai_VanTraVeTrue` |
| `AUTH-UT-030` | `DangXuat_PhienDaThuHoi_KhongGhiDeThongTinThuHoi` | Phiên đã `IsRevoked`, `RevokedBy = 9` | `RevokedAt/RevokedBy` giữ nguyên; không gọi InvalidateSessionCache | [BR-16] | ✅ `HR.UnitTests/Authentication/LogoutHandlerTests.cs::DangXuat_PhienDaThuHoi_KhongGhiDeThongTinThuHoi` |
| `AUTH-UT-031` | `DangXuat_UserIdBang0_RevokedByLaChuPhien` | `CurrentUser.UserId = 0` | `RevokedBy = session.UserId` | [BR-08] | ✅ `HR.UnitTests/Authentication/LogoutHandlerTests.cs::DangXuat_UserIdBang0_RevokedByLaChuPhien` |
| `AUTH-UT-032` | `ValidatorDangXuat_TokenRong_BaoLoi` | `RefreshToken = ""` | Lỗi `Refresh Token không được để trống` | — | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangXuat_TokenRong_BaoLoi` |

### 3.4 `RegisterCandidateHandler` + `RegisterCandidateValidator`

**File**: `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs`, `HR.UnitTests/Authentication/Commands/RegisterTests.cs`, `HR.UnitTests/Authentication/Commands/RegisterValidatorTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IPasswordHasher`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-033` | `Handle_WhenEmailExists_ShouldThrowConflict` | Email đã có | `ConflictException` `AUTH_EMAIL_ALREADY_EXISTS` | [BR-01] | ✅ `HR.UnitTests/Authentication/Commands/RegisterTests.cs::Handle_WhenEmailExists_ShouldThrowConflict` |
| `AUTH-UT-034` | `DangKyUngVien_EmailDaTonTaiKhacHoaThuong_NemConflict` | DB `a@x.com`, đăng ký `A@X.COM ` | `AUTH_EMAIL_ALREADY_EXISTS` | [BR-01] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyUngVien_EmailDaTonTaiKhacHoaThuong_NemConflict` |
| `AUTH-UT-035` | `DangKyUngVien_ChuaCoVaiTroUngVien_NemNotFound` | Không có role CANDIDATE/“Ứng viên” | `NotFoundException` `ROLE_NOT_FOUND`; không tạo user | [BR-04] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyUngVien_ChuaCoVaiTroUngVien_NemNotFound` |
| `AUTH-UT-036` | `DangKyUngVien_HopLe_TaoUserUngVienVaiTroVaQuyenKeThua` | [Theory] role `CANDIDATE`, `Ứng viên` | User ACTIVE, email lower, mật khẩu đã băm, Candidate, UserRole, UserPermission (`IsCustom=false`, DataScope theo RolePermission); DTO đúng | [BR-04] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyUngVien_HopLe_TaoUserUngVienVaiTroVaQuyenKeThua` |
| `AUTH-UT-037` | `Handle_WhenValidCandidateInput_ShouldCreateUser` | Input hợp lệ | Tạo user + candidate | [BR-04] | ✅ `HR.UnitTests/Authentication/Commands/RegisterTests.cs::Handle_WhenValidCandidateInput_ShouldCreateUser` |
| `AUTH-UT-038` | `DangKyUngVien_ChuaCoSite_DungSiteMacDinh1` | Bảng Sites rỗng | `SiteId = 1` | [BR-04] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyUngVien_ChuaCoSite_DungSiteMacDinh1` |
| `AUTH-UT-039` | `DangKyUngVien_HoTenVaSoDienThoaiCoKhoangTrang_DuocTrim` | FullName `"  An  "`, Phone `" 0901234567 "` | Lưu `"An"`, `"0901234567"` (cả User và Candidate) | — | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyUngVien_HoTenVaSoDienThoaiCoKhoangTrang_DuocTrim` |
| `AUTH-UT-040` | `Validate_WhenEmailInvalid_ShouldHaveError` | Email `invalidemail` (ứng viên + NTD) | Lỗi `Email không hợp lệ` | — | ✅ `HR.UnitTests/Authentication/Commands/RegisterValidatorTests.cs::Validate_WhenEmailInvalid_ShouldHaveError` |
| `AUTH-UT-041` | `Validate_WhenPasswordWeak_ShouldHaveError` | Password `123` (ứng viên + NTD) | Lỗi trường `Password` | [BR-02] | ✅ `HR.UnitTests/Authentication/Commands/RegisterValidatorTests.cs::Validate_WhenPasswordWeak_ShouldHaveError` |
| `AUTH-UT-042` | `ValidatorDangKyUngVien_MatKhauTungQuyTac_BaoDungThongDiep` | [Theory] 7 ký tự (biên); 51 ký tự (biên); thiếu hoa; thiếu thường; thiếu số; 8 ký tự hợp lệ `Abcdefg1` (biên đúng) | Thông điệp tương ứng; ca biên hợp lệ không lỗi | [BR-02] | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangKyUngVien_MatKhauTungQuyTac_BaoDungThongDiep` |
| `AUTH-UT-043` | `ValidatorDangKyUngVien_SoDienThoai_BaoLoiKhiSaiDinhDang` | [Theory] `0123456789` (đầu số 1), `090123456` (9 số), `+84901234567` (hợp lệ), `0901234567` (hợp lệ), rỗng | Sai → `Số điện thoại không hợp lệ`/`không được để trống`; hợp lệ → không lỗi | — | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangKyUngVien_SoDienThoai_BaoLoiKhiSaiDinhDang` |
| `AUTH-UT-044` | `ValidatorDangKyUngVien_DoDaiEmailVaHoTen_BaoLoiKhiVuot100` | Email 101 ký tự; FullName 101 ký tự; FullName rỗng | Lỗi đúng trường; 100 ký tự không lỗi | — | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangKyUngVien_DoDaiEmailVaHoTen_BaoLoiKhiVuot100` |
| `AUTH-UT-169` | `HR.UnitTests/Authentication/RegisterVerificationEmailTests.cs::DangKyUngVien_GuiMotThuXacThucVaLuuHashCuaMa` | Đăng ký ứng viên hợp lệ, `Frontend:BaseUrl = https://hr.test/` | Đúng 1 thư vào `IBackgroundEmailQueue` tới email đã chuẩn hoá, tiêu đề có "Xác thực", liên kết `https://hr.test/auth/verify-email?token=…`; DB lưu SHA-256 của mã, hạn 24 giờ, `IsEmailVerified = false` | [BR-11], BUG-AUTH-15 | ✅ |
| `AUTH-UT-170` | `HR.UnitTests/Authentication/RegisterVerificationEmailTests.cs::LienKetTrongThuDangKy_XacThucDuocEmail` | Lấy mã trong thư đăng ký, gọi `VerifyEmailCommandHandler` | Trả `true`; `IsEmailVerified = true`, mã bị xoá | [BR-11], BUG-AUTH-15 | ✅ |
| `AUTH-UT-171` | `HR.UnitTests/Authentication/RegisterVerificationEmailTests.cs::DangKyTrungEmail_KhongGuiThu` | Email đã tồn tại, đăng ký NTD cùng email | `ConflictException`; không thư nào được gửi | [BR-01] | ✅ |
| `AUTH-UT-172` | `HR.UnitTests/Authentication/RegisterVerificationEmailTests.cs::TenCoKyTuHtml_DuocThoatTrongThu` | Họ tên `<b>Hacker</b> & Co` | Thân thư chứa `&lt;b&gt;Hacker&lt;/b&gt; &amp; Co`, không chứa thẻ HTML gốc; chữ tiếng Việt giữ nguyên | BUG-AUTH-15 | ✅ |
| `AUTH-UT-173` | `HR.UnitTests/Authentication/RegisterVerificationEmailTests.cs::HaiTaiKhoan_NhanHaiMaKhacNhau` | Đăng ký 2 ứng viên | 2 mã xác thực khác nhau | BUG-AUTH-15 | ✅ |

### 3.5 `RegisterEmployerHandler` + `RegisterEmployerValidator`

**File**: `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs`, `HR.UnitTests/Authentication/Commands/RegisterTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IPasswordHasher`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-045` | `DangKyNhaTuyenDung_EmailDaTonTai_NemConflictVaKhongTaoCongTy` | Email đã có | `AUTH_EMAIL_ALREADY_EXISTS`; `Companies` không đổi | [BR-01] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyNhaTuyenDung_EmailDaTonTai_NemConflictVaKhongTaoCongTy` |
| `AUTH-UT-046` | `DangKyNhaTuyenDung_ChuaCoVaiTroNhaTuyenDung_NemNotFoundVaKhongTaoCongTy` | Không có role EMPLOYER/“Nhà tuyển dụng” | `ROLE_NOT_FOUND`; không tạo công ty | [BR-03] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyNhaTuyenDung_ChuaCoVaiTroNhaTuyenDung_NemNotFoundVaKhongTaoCongTy` |
| `AUTH-UT-047` | `DangKyNhaTuyenDung_HopLe_TaoCongTyNhapChoDuyetVaUserChoPheDuyet` | [Theory] role `EMPLOYER`, `Nhà tuyển dụng` | Company `DRAFT`, `IsVerified=false`, Code `COM_XXXXXXXX`; user `PENDING_APPROVAL`; Employer `OWNER`, Position trim; UserRole + UserPermission | [BR-03] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyNhaTuyenDung_HopLe_TaoCongTyNhapChoDuyetVaUserChoPheDuyet` |
| `AUTH-UT-048` | `Handle_WhenValidEmployerInput_ShouldCreatePendingUser` | Input hợp lệ | User `PENDING_APPROVAL` | [BR-03] | ✅ `HR.UnitTests/Authentication/Commands/RegisterTests.cs::Handle_WhenValidEmployerInput_ShouldCreatePendingUser` |
| `AUTH-UT-049` | `DangKyNhaTuyenDung_TenCongTyTrungCongTyCoSan_LuonTaoCongTyMoiKhongGanVaoCongTyCu` | Đã có công ty “FPT” | Tạo công ty mới, Employer không gắn công ty cũ | [BR-03] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangKyNhaTuyenDung_TenCongTyTrungCongTyCoSan_LuonTaoCongTyMoiKhongGanVaoCongTyCu` |
| `AUTH-UT-050` | `ValidatorDangKyNhaTuyenDung_ChucVuVaTenCongTy_BaoLoiKhiRongHoacQuaDai` | [Theory] Position rỗng / 101 ký tự; CompanyName rỗng / 151 ký tự; 100/150 ký tự (biên hợp lệ) | Lỗi đúng trường; biên hợp lệ không lỗi | [BR-03] | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangKyNhaTuyenDung_ChucVuVaTenCongTy_BaoLoiKhiRongHoacQuaDai` |
| `AUTH-UT-051` | `ValidatorDangKyNhaTuyenDung_DuLieuHopLe_KhongCoLoi` | Đủ trường hợp lệ | Không lỗi | — | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDangKyNhaTuyenDung_DuLieuHopLe_KhongCoLoi` |
| `AUTH-UT-174` | `HR.UnitTests/Authentication/RegisterVerificationEmailTests.cs::DangKyNhaTuyenDung_CungGuiThuXacThuc` | Đăng ký NTD hợp lệ | 1 thư xác thực tới email NTD; DB lưu SHA-256 của mã trong thư | [BR-11], BUG-AUTH-15 | ✅ |

### 3.6 `ForgotPasswordCommandHandler`

**File**: `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs`, `HR.UnitTests/Authentication/AuthVerificationTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IEmailService`, `IConfiguration`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-052` | `QuenMatKhau_EmailRong_NemBadRequest` | [Theory] `""`, `" "`, `null` | `BadRequestException` `INVALID_EMAIL` | — | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::QuenMatKhau_EmailRong_NemBadRequest` |
| `AUTH-UT-053` | `QuenMatKhau_EmailKhongTonTai_TraVeTrueVaKhongGuiEmail` | Email lạ | `true`; `SendEmailAsync` không được gọi | [BR-09] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::QuenMatKhau_EmailKhongTonTai_TraVeTrueVaKhongGuiEmail` |
| `AUTH-UT-054` | `QuenMatKhau_TaiKhoanDaXoa_KhongSinhTokenKhongGuiEmail` | User `DeletedAt != null` | `true`; token null; không gửi mail | [BR-09] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::QuenMatKhau_TaiKhoanDaXoa_KhongSinhTokenKhongGuiEmail` |
| `AUTH-UT-055` | `QuenMatKhau_EmailHopLe_SinhTokenNgauNhienHieuLucMotGioVaGuiLienKet` | Email đúng (khác hoa thường) | Token 64 ký tự hex, `ExpiresAt ≈ UtcNow+1h`; mail tới đúng địa chỉ, link `/auth/reset-password?token=…&email=…` (email đã escape) | [BR-09] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::QuenMatKhau_EmailHopLe_SinhTokenNgauNhienHieuLucMotGioVaGuiLienKet` |
| `AUTH-UT-056` | `ForgotPassword_WithExistingEmail_ShouldGenerateTokenAndSendEmail` | Email tồn tại | Sinh token, gửi email | [BR-09] | ✅ `HR.UnitTests/Authentication/AuthVerificationTests.cs::ForgotPassword_WithExistingEmail_ShouldGenerateTokenAndSendEmail` |
| `AUTH-UT-057` | `QuenMatKhau_UserChuaCoHoTen_LoiChaoDungUsername` | `FullName = null` | Nội dung mail chào bằng `Username` | — | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::QuenMatKhau_UserChuaCoHoTen_LoiChaoDungUsername` |
| `AUTH-UT-058` | `QuenMatKhau_GuiYeuCauLanHai_TokenCuMatHieuLuc` | Gọi 2 lần | Token lần 2 khác lần 1, token cũ không còn khớp | [BR-09] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::QuenMatKhau_GuiYeuCauLanHai_TokenCuMatHieuLuc` |
| `AUTH-UT-059` | `QuenMatKhau_GuiEmailKhongDongBo_KhongChoSmtp` | `SendEmailAsync` mô phỏng chậm 2 giây | Handler trả về ngay (mail đưa vào hàng đợi/background), thời gian xử lý email tồn tại ≈ email không tồn tại | [BR-09] | ✅ `HR.UnitTests/Authentication/BackgroundEmailQueueTests.cs::QuenMatKhau_GuiEmailKhongDongBo_KhongChoSmtp` |

### 3.7 `ResetPasswordWithTokenCommandHandler` + `ResetPasswordWithTokenValidator`

**File**: `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs`, `HR.UnitTests/Authentication/AuthVerificationTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IPasswordHasher`, `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-060` | `DatLaiMatKhau_ThieuEmailHoacToken_NemBadRequest` | [Theory] email rỗng/khoảng trắng/null; token rỗng/khoảng trắng/null | `BadRequestException` `INVALID_REQUEST` | — | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_ThieuEmailHoacToken_NemBadRequest` |
| `AUTH-UT-061` | `DatLaiMatKhau_EmailKhongTonTai_NemInvalidToken` | Email lạ | `INVALID_TOKEN` | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_EmailKhongTonTai_NemInvalidToken` |
| `AUTH-UT-062` | `DatLaiMatKhau_UserChuaYeuCauReset_NemInvalidToken` | `PasswordResetToken = null` | `INVALID_TOKEN` | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_UserChuaYeuCauReset_NemInvalidToken` |
| `AUTH-UT-063` | `DatLaiMatKhau_TokenSai_NemInvalidTokenVaKhongDoiMatKhau` | [Theory] token sai / dài hơn 1 ký tự / tiền tố / khác hoa thường | `INVALID_TOKEN`; hash không đổi | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_TokenSai_NemInvalidTokenVaKhongDoiMatKhau` |
| `AUTH-UT-064` | `DatLaiMatKhau_TokenCuaUserKhac_NemInvalidToken` | Token đúng của user B, email user A | `INVALID_TOKEN` | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_TokenCuaUserKhac_NemInvalidToken` |
| `AUTH-UT-065` | `DatLaiMatKhau_TaiKhoanDaXoa_NemInvalidToken` | User `DeletedAt != null` có token | `INVALID_TOKEN` | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_TaiKhoanDaXoa_NemInvalidToken` |
| `AUTH-UT-066` | `DatLaiMatKhau_TokenHetHan_NemTokenExpiredVaKhongDoiMatKhau` | `ExpiresAt < UtcNow` | `TOKEN_EXPIRED`; hash giữ nguyên | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_TokenHetHan_NemTokenExpiredVaKhongDoiMatKhau` |
| `AUTH-UT-067` | `DatLaiMatKhau_TokenKhongCoHanSuDung_NemInvalidToken` | Token đúng nhưng `PasswordResetTokenExpiresAt = null` (dữ liệu cũ/nhập tay) | `BadRequestException` `INVALID_TOKEN` (hoặc `TOKEN_EXPIRED`); mật khẩu không đổi | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_TokenKhongCoHanSuDung_NemInvalidToken` |
| `AUTH-UT-068` | `DatLaiMatKhau_TokenHopLe_DoiMatKhauXoaTokenVaThuHoiMoiPhien` | Token hợp lệ, user có 2 phiên + 2 refresh token | Hash mới; token + hạn = null; mọi phiên `IsRevoked`, `RevokedBy = user.Id`; mọi refresh token thu hồi; `InvalidateSessionCache` cho từng phiên | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_TokenHopLe_DoiMatKhauXoaTokenVaThuHoiMoiPhien` |
| `AUTH-UT-069` | `ResetPasswordWithToken_WithValidToken_ShouldUpdatePasswordHash` | Token hợp lệ | Hash cập nhật | [BR-10] | ✅ `HR.UnitTests/Authentication/AuthVerificationTests.cs::ResetPasswordWithToken_WithValidToken_ShouldUpdatePasswordHash` |
| `AUTH-UT-070` | `DatLaiMatKhau_DungLaiTokenDaSuDung_NemInvalidToken` | Reset thành công rồi dùng lại token | `INVALID_TOKEN` | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_DungLaiTokenDaSuDung_NemInvalidToken` |
| `AUTH-UT-071` | `DatLaiMatKhau_TokenLuuDangBam_SoSanhTheoHash` | Sau sửa BUG-AUTH-03: DB chỉ lưu SHA-256 của token | Token gốc trong mail đặt lại được; giá trị trong DB ≠ token gốc | [BR-10] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::DatLaiMatKhau_TokenLuuDangBam_SoSanhTheoHash` |
| `AUTH-UT-072` | `ValidatorDatLaiMatKhau_DuLieuHopLe_KhongCoLoi` | Hợp lệ | Không lỗi | — | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::ValidatorDatLaiMatKhau_DuLieuHopLe_KhongCoLoi` |
| `AUTH-UT-073` | `ValidatorDatLaiMatKhau_DuLieuKhongHopLe_BaoLoiDungTruong` | [Theory] email rỗng / sai; token rỗng; mật khẩu rỗng / ngắn / thiếu hoa / thiếu thường / thiếu số | Lỗi đúng trường | [BR-02] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::ValidatorDatLaiMatKhau_DuLieuKhongHopLe_BaoLoiDungTruong` |
| `AUTH-UT-074` | `ValidatorDatLaiMatKhau_MatKhauQuaDai_BaoLoi` | 51 ký tự | Lỗi `NewPassword` | [BR-02] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::ValidatorDatLaiMatKhau_MatKhauQuaDai_BaoLoi` |

### 3.8 `VerifyEmailCommandHandler`

**File**: `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs`, `HR.UnitTests/Authentication/AuthVerificationTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-075` | `XacThucEmail_TokenRong_NemBadRequest` | [Theory] `""`, `"  "`, `null` | `INVALID_TOKEN` | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::XacThucEmail_TokenRong_NemBadRequest` |
| `AUTH-UT-076` | `XacThucEmail_TokenKhongTonTai_NemNotFound` | Token lạ | `NotFoundException` `USER_NOT_FOUND` | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::XacThucEmail_TokenKhongTonTai_NemNotFound` |
| `AUTH-UT-077` | `XacThucEmail_TaiKhoanDaXoa_NemNotFound` | User đã xoá mềm có token | `USER_NOT_FOUND` | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::XacThucEmail_TaiKhoanDaXoa_NemNotFound` |
| `AUTH-UT-078` | `XacThucEmail_TokenHetHan_NemTokenExpiredVaChuaXacThuc` | `ExpiresAt < UtcNow` | `TOKEN_EXPIRED`; `IsEmailVerified=false` | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::XacThucEmail_TokenHetHan_NemTokenExpiredVaChuaXacThuc` |
| `AUTH-UT-079` | `VerifyEmail_WithExpiredToken_ShouldThrowBadRequestException` | Token hết hạn | `BadRequestException` | [BR-11] | ✅ `HR.UnitTests/Authentication/AuthVerificationTests.cs::VerifyEmail_WithExpiredToken_ShouldThrowBadRequestException` |
| `AUTH-UT-080` | `VerifyEmail_WithValidToken_ShouldMarkUserVerified` | Token hợp lệ | `IsEmailVerified=true`, token + hạn = null | [BR-11] | ✅ `HR.UnitTests/Authentication/AuthVerificationTests.cs::VerifyEmail_WithValidToken_ShouldMarkUserVerified` |
| `AUTH-UT-081` | `XacThucEmail_DungLaiTokenDaDung_NemNotFound` | Xác thực xong dùng lại token | `USER_NOT_FOUND` | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::XacThucEmail_DungLaiTokenDaDung_NemNotFound` |
| `AUTH-UT-082` | `XacThucEmail_TokenKhongCoHanSuDung_NemTokenKhongHopLe` | Token khớp, `EmailVerificationTokenExpiresAt = null` | `BadRequestException` `INVALID_TOKEN`/`TOKEN_EXPIRED`; `IsEmailVerified` vẫn false | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::XacThucEmail_TokenKhongCoHanSuDung_NemTokenKhongHopLe` |

### 3.9 `ResendVerificationEmailCommandHandler`

**File**: `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IEmailService`, `IConfiguration`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-083` | `GuiLaiEmailXacThuc_EmailRong_NemBadRequest` | [Theory] `""`, `"   "`, `null` | `INVALID_EMAIL` | — | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::GuiLaiEmailXacThuc_EmailRong_NemBadRequest` |
| `AUTH-UT-084` | `GuiLaiEmailXacThuc_EmailKhongTonTai_TraVeTrueVaKhongGuiEmail` | Email lạ | `true`, không gửi mail | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::GuiLaiEmailXacThuc_EmailKhongTonTai_TraVeTrueVaKhongGuiEmail` |
| `AUTH-UT-085` | `GuiLaiEmailXacThuc_TaiKhoanDaXoa_TraVeTrueVaKhongSinhToken` | User đã xoá mềm | `true`, token null | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::GuiLaiEmailXacThuc_TaiKhoanDaXoa_TraVeTrueVaKhongSinhToken` |
| `AUTH-UT-086` | `GuiLaiEmailXacThuc_EmailDaXacThuc_TraVeTrueVaKhongGuiEmail` | `IsEmailVerified=true` | `true`, không gửi | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::GuiLaiEmailXacThuc_EmailDaXacThuc_TraVeTrueVaKhongGuiEmail` |
| `AUTH-UT-087` | `GuiLaiEmailXacThuc_EmailChuaXacThuc_SinhTokenMoiVaGuiEmailChuaLienKet` | Chưa xác thực | Token 64 ký tự, hạn ≈ +24h; mail chứa `/auth/verify-email?token=` | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::GuiLaiEmailXacThuc_EmailChuaXacThuc_SinhTokenMoiVaGuiEmailChuaLienKet` |
| `AUTH-UT-088` | `GuiLaiEmailXacThuc_GoiHaiLan_TokenSauKhacTokenTruoc` | Gọi 2 lần | Token khác nhau | [BR-11] | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::GuiLaiEmailXacThuc_GoiHaiLan_TokenSauKhacTokenTruoc` |
| `AUTH-UT-089` | `GuiLaiEmailXacThuc_CauHinhFrontendKhacNhau_DungDungBaseUrl` | [Theory] `Frontend:BaseUrl` / `FRONTEND_URL` / mặc định `http://localhost:5173` | Link bắt đầu đúng tiền tố, bỏ `/` cuối | — | ✅ `HR.UnitTests/Authentication/EmailTokenFlowsCoverageTests.cs::GuiLaiEmailXacThuc_CauHinhFrontendKhacNhau_DungDungBaseUrl` |
| `AUTH-UT-090` | `GuiLaiEmailXacThuc_GuiEmailKhongDongBo_KhongChoSmtp` | `SendEmailAsync` chậm 2 giây | Handler trả về ngay; thời gian không phụ thuộc email tồn tại | [BR-11] | ✅ `HR.UnitTests/Authentication/BackgroundEmailQueueTests.cs::GuiLaiEmailXacThuc_GuiEmailKhongDongBo_KhongChoSmtp` |

### 3.10 `GoogleLoginCommandHandler`

**File**: `HR.UnitTests/Authentication/GoogleLoginTests.cs`, `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs`; ca mới đề xuất `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext`, `IJwtService`, `IPasswordHasher`, `ILogger<>`, `ICurrentUserService`; **`IGoogleTokenValidator` (chưa tồn tại — cần tách ra khi sửa BUG-AUTH-01)**. Các ca 🐞 dưới đây đều phụ thuộc seam này.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-091` | `DangNhapGoogle_ThieuGoogleToken_NemBadRequestVaKhongTaoUser` | [Theory] `null`, `""`, `"   "` | `BadRequestException` `GOOGLE_TOKEN_REQUIRED`; không tạo user | [BR-12] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangNhapGoogle_ThieuGoogleToken_NemBadRequestVaKhongTaoUser` |
| `AUTH-UT-092` | `GoogleLogin_WithoutGoogleToken_ShouldThrowBadRequestException` | Token null | `BadRequestException` | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginTests.cs::GoogleLogin_WithoutGoogleToken_ShouldThrowBadRequestException` |
| `AUTH-UT-093` | `GoogleLogin_WithInvalidGoogleToken_ShouldThrowUnauthorizedException` | Token rác (hiện gọi mạng thật) | `UnauthorizedException` (`INVALID_GOOGLE_TOKEN` hoặc `GOOGLE_AUTH_FAILED`). Sau khi có seam phải chạy offline | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginTests.cs::GoogleLogin_WithInvalidGoogleToken_ShouldThrowUnauthorizedException` |
| `AUTH-UT-094` | `DangNhapGoogle_LoiKhongMongDoiKhiXacThuc_NemUnauthorizedChungKhongLoChiTiet` | Lỗi bất ngờ khi xác thực | `UnauthorizedException` `GOOGLE_AUTH_FAILED`, message không chứa chi tiết exception | [BR-12] | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::DangNhapGoogle_LoiKhongMongDoiKhiXacThuc_NemUnauthorizedChungKhongLoChiTiet` |
| `AUTH-UT-095` | `LenhDangNhapGoogle_GiuNguyenDuLieuClientGui` | Tạo record | Thuộc tính giữ nguyên | — | ✅ `HR.UnitTests/Authentication/RegisterAndGoogleCoverageTests.cs::LenhDangNhapGoogle_GiuNguyenDuLieuClientGui` |
| `AUTH-UT-096` | `DangNhapGoogle_TokenCapChoClientIdKhac_NemInvalidGoogleToken` | Validator trả `aud = "client-khac"` | `UnauthorizedException` `INVALID_GOOGLE_TOKEN`; không tạo user/phiên | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_TokenCapChoClientIdKhac_NemInvalidGoogleToken` |
| `AUTH-UT-097` | `DangNhapGoogle_IssuerKhongPhaiGoogle_NemInvalidGoogleToken` | `iss = "https://evil.example"` | `INVALID_GOOGLE_TOKEN` | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_IssuerKhongPhaiGoogle_NemInvalidGoogleToken` |
| `AUTH-UT-098` | `DangNhapGoogle_GoogleTraLoiKhongThanhCong_NemInvalidGoogleToken` | Validator báo token hết hạn/sai chữ ký | `INVALID_GOOGLE_TOKEN` | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_GoogleTraLoiKhongThanhCong_NemInvalidGoogleToken` |
| `AUTH-UT-099` | `DangNhapGoogle_TokenKhongCoEmail_NemInvalidGoogleToken` | Payload thiếu `email` | `INVALID_GOOGLE_TOKEN` | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_TokenKhongCoEmail_NemInvalidGoogleToken` |
| `AUTH-UT-100` | `DangNhapGoogle_EmailChuaXacThucTaiGoogle_NemUnverifiedGoogleEmail` | [Theory] `email_verified` = `false` / `"false"` | `UNVERIFIED_GOOGLE_EMAIL` | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_EmailChuaXacThucTaiGoogle_NemUnverifiedGoogleEmail` |
| `AUTH-UT-101` | `DangNhapGoogle_EmailMoi_TaoUngVienDaXacThucVaCapToken` | Email chưa có | User ACTIVE, `IsEmailVerified=true`, `AccountType.User`, mật khẩu ngẫu nhiên đã băm, Candidate (Id = User.Id), UserRole, UserPermission; FullName/Avatar lấy từ token; trả access + refresh token, 1 phiên | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_EmailMoi_TaoUngVienDaXacThucVaCapToken` |
| `AUTH-UT-102` | `DangNhapGoogle_EmailMoiKhongCoTen_TenLayTuPhanTruocAcong` | Token không có `name`, request không FullName | `FullName = "abc"` với `abc@gmail.com` | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_EmailMoiKhongCoTen_TenLayTuPhanTruocAcong` |
| `AUTH-UT-103` | `DangNhapGoogle_ChuaCoVaiTroUngVien_DungVaiTroDauTienHoacNemNotFound` | (a) Không có CANDIDATE nhưng có role khác; (b) bảng Roles rỗng | (a) Theo quyết định ở mục 9 (khuyến nghị: `ROLE_NOT_FOUND`, không gán vai trò tuỳ ý); (b) `NotFoundException` `ROLE_NOT_FOUND` | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_ChuaCoVaiTroUngVien_DungVaiTroDauTienHoacNemNotFound` |
| `AUTH-UT-104` | `DangNhapGoogle_TaiKhoanBiKhoa_NemForbidden` | User có sẵn BLOCKED / IsActive=false | `ForbiddenException` `AUTH_ACCOUNT_BLOCKED` | [BR-06] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_TaiKhoanBiKhoa_NemForbidden` |
| `AUTH-UT-105` | `DangNhapGoogle_TaiKhoanCoSanDaXacThuc_DangNhapKhongDoiMatKhau` | User có sẵn, `IsEmailVerified=true` | Đăng nhập thành công, `PasswordHash` giữ nguyên, phiên cũ không bị đụng | [BR-12] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_TaiKhoanCoSanDaXacThuc_DangNhapKhongDoiMatKhau` |
| `AUTH-UT-106` | `DangNhapGoogle_LienKetTaiKhoanChuaXacThuc_HuyMatKhauCuVaThuHoiMoiPhien` | Kẻ gian đăng ký trước `victim@gmail.com` bằng mật khẩu (chưa xác thực), có 1 phiên; nạn nhân đăng nhập Google | `IsEmailVerified=true`; `PasswordHash` đổi sang giá trị ngẫu nhiên (mật khẩu cũ không dùng được); mọi phiên + refresh token cũ bị thu hồi | [BR-13] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_LienKetTaiKhoanChuaXacThuc_HuyMatKhauCuVaThuHoiMoiPhien` |
| `AUTH-UT-107` | `DangNhapGoogle_AvatarChiLayTuTokenDaXacMinh` | User có sẵn chưa có avatar; request `AvatarUrl = "https://evil/x.png"`, token có `picture` | `AvatarUrl` = `picture` của token; nếu token không có `picture` thì giữ null | [BR-13] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_AvatarChiLayTuTokenDaXacMinh` |
| `AUTH-UT-108` | `DangNhapGoogle_NguoiDungDaXoaMem_KhongDangNhapVaoTaiKhoanCu` | User có email đó `DeletedAt != null` | Không trả token của tài khoản đã xoá (theo mục 9: tạo mới hoặc từ chối) | [BR-06] | ✅ `HR.UnitTests/Authentication/GoogleLoginHandlerTests.cs::DangNhapGoogle_NguoiDungDaXoaMem_KhongDangNhapVaoTaiKhoanCu` |

### 3.11 `GetCurrentUserInfoQueryHandler`

**File đề xuất**: `HR.UnitTests/Authentication/GetCurrentUserInfoTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-109` | `ThongTinToi_UserKhongTonTai_NemUnauthorized` | `UserId` không có trong DB (hoặc 0) | `UnauthorizedException` `AUTH_USER_NOT_FOUND` | — | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::ThongTinToi_UserKhongTonTai_NemUnauthorized` |
| `AUTH-UT-110` | `ThongTinToi_UngVien_TraVeTenAnhVaQuyenHieuLuc` | Candidate có FullName/Avatar, vai trò đang bật | DTO đúng thứ tự ưu tiên tên/ảnh như Login; `Permissions` = quyền hiệu lực | [BR-14] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::ThongTinToi_UngVien_TraVeTenAnhVaQuyenHieuLuc` |
| `AUTH-UT-111` | `ThongTinToi_NhaTuyenDung_TraVeThongTinCongTy` | Employer có Company (LogoUrl null, Logo có) | `CompanyId`, `CompanyName`, `CompanyLogoUrl = Logo` | — | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::ThongTinToi_NhaTuyenDung_TraVeThongTinCongTy` |
| `AUTH-UT-112` | `ThongTinToi_TaiKhoanDaKhoaHoacXoa_NemUnauthorized` | User `IsActive=false` hoặc `DeletedAt != null` | `UnauthorizedException` `AUTH_USER_NOT_FOUND` (không trả hồ sơ tài khoản đã khoá) | [BR-06] | ✅ `HR.UnitTests/Authentication/LoginRefreshCoverageTests.cs::ThongTinToi_TaiKhoanDaKhoaHoacXoa_NemUnauthorized` |

### 3.12 `GetAuthorizedMenusQueryHandler`

**File**: `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-113` | `LayMenu_ChuaDangNhap_TraVeRong` | `UserId = 0` | Danh sách rỗng | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_ChuaDangNhap_TraVeRong` |
| `AUTH-UT-114` | `LayMenu_SuperAdminQuaUserRoles_ThayToanBoCayMenuTheoThuTu` | UserRole Super Admin | Toàn bộ cây, sắp theo `SortOrder` | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_SuperAdminQuaUserRoles_ThayToanBoCayMenuTheoThuTu` |
| `AUTH-UT-115` | `LayMenu_SuperAdminQuaVaiTroChinh_KhongCoUserRoles_ThayToanBoMenu` | Chỉ có `User.RoleId` = Super Admin | Toàn bộ menu | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_SuperAdminQuaVaiTroChinh_KhongCoUserRoles_ThayToanBoMenu` |
| `AUTH-UT-116` | `LayMenu_VaiTroSuperAdminBiVoHieuHoa_KhongDuocXemTatCa` | Role Super Admin `IsActive=false` | Không thấy toàn bộ | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_VaiTroSuperAdminBiVoHieuHoa_KhongDuocXemTatCa` |
| `AUTH-UT-117` | `LayMenu_CoQuyenMenuCon_HienMenuConVaToanBoMenuCha_KhongHienMenuAnhEm` | Quyền gắn menu cấp 3 | Hiện menu đó + cha + ông; không hiện anh em | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_CoQuyenMenuCon_HienMenuConVaToanBoMenuCha_KhongHienMenuAnhEm` |
| `AUTH-UT-118` | `LayMenu_HaiMenuConCungCha_ChaChiXuatHienMotLan` | 2 menu con cùng cha | Cha 1 lần, 2 con | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_HaiMenuConCungCha_ChaChiXuatHienMotLan` |
| `AUTH-UT-119` | `LayMenu_KhongCoUserPermissions_LayQuyenTuCacVaiTroDangKichHoat` | Không có UserPermission; UserRole bật + tắt | Chỉ menu của vai trò bật | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_KhongCoUserPermissions_LayQuyenTuCacVaiTroDangKichHoat` |
| `AUTH-UT-120` | `LayMenu_KhongCoUserPermissionsVaUserRoles_LayQuyenTuVaiTroChinh` | Chỉ vai trò chính (đang bật) | Menu theo RolePermission của vai trò chính | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_KhongCoUserPermissionsVaUserRoles_LayQuyenTuVaiTroChinh` |
| `AUTH-UT-121` | `LayMenu_VaiTroChinhBiTat_KhongCapMenuCuaVaiTroDo` | Không UserPermission, không UserRole, `User.Role.IsActive=false` có RolePermission gắn menu | Danh sách rỗng | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_VaiTroChinhBiTat_KhongCapMenuCuaVaiTroDo` |
| `AUTH-UT-122` | `LayMenu_MenuBiTat_KhongHienThiKeCaSuperAdmin` | Menu `IsActive=false` (có quyền tương ứng); user thường và Super Admin | Menu tắt (và con của nó) không xuất hiện | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_MenuBiTat_KhongHienThiKeCaSuperAdmin` |
| `AUTH-UT-123` | `LayMenu_UserKhongTonTai_TraVeRong` | UserId không có trong DB | Rỗng | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_UserKhongTonTai_TraVeRong` |
| `AUTH-UT-124` | `LayMenu_QuyenKhongGanMenuNao_TraVeRong` | Có quyền nhưng không menu nào gắn | Rỗng | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_QuyenKhongGanMenuNao_TraVeRong` |
| `AUTH-UT-125` | `LayMenu_MenuConTroToiChaKhongTonTai_KhongXuatHienOGoc` | `ParentId` trỏ tới menu không có | Không xuất hiện ở gốc | [BR-15] | ✅ `HR.UnitTests/Authentication/GetAuthorizedMenusCoverageTests.cs::LayMenu_MenuConTroToiChaKhongTonTai_KhongXuatHienOGoc` |

### 3.13 `GetActiveSessionsQueryHandler`

**File**: `HR.UnitTests/Authentication/SessionsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-126` | `LayPhienHoatDong_CoPhienHetHanChuaThuHoi_TuDongThuHoiVaLoaiKhoiKetQua` | Phiên `ExpiresAt <= now`, chưa thu hồi | Được đánh `IsRevoked`, `RevokedAt`; không có trong kết quả | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_CoPhienHetHanChuaThuHoi_TuDongThuHoiVaLoaiKhoiKetQua` |
| `AUTH-UT-127` | `LayPhienHoatDong_KhongCoPhien_TraVeDanhSachRong` | Không có phiên | `Success`, rỗng | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_KhongCoPhien_TraVeDanhSachRong` |
| `AUTH-UT-128` | `LayPhienHoatDong_AnhXaDto_DungGiaTriMacDinhVaDanhDauPhienHienTai` | DeviceName/Browser/IP null; `CurrentSessionId` khớp | Mặc định `Thiết bị lạ`, `Trình duyệt không xác định`, `0.0.0.0`; `IsCurrentSession=true` đúng phiên | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_AnhXaDto_DungGiaTriMacDinhVaDanhDauPhienHienTai` |
| `AUTH-UT-129` | `LayPhienHoatDong_KhongTruyenPhienHienTai_KhongPhienNaoDuocDanhDau` | `CurrentSessionId = null` | Không phiên nào `IsCurrentSession` | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_KhongTruyenPhienHienTai_KhongPhienNaoDuocDanhDau` |
| `AUTH-UT-130` | `LayPhienHoatDong_LocTheoUserId_ChiTraPhienCuaUserDo` | [Theory] UserId 1, 2, 0, -5, 99 | 0/âm = không lọc; 99 = rỗng | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_LocTheoUserId_ChiTraPhienCuaUserDo` |
| `AUTH-UT-131` | `LayPhienHoatDong_TimKiem_KhopTheoNhieuTruong` | [Theory] Username, FullName, IP (có khoảng trắng), DeviceName, Browser | Đúng phiên | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_TimKiem_KhopTheoNhieuTruong` |
| `AUTH-UT-132` | `LayPhienHoatDong_TimKiemKhongKhop_TraVeRong` | Từ khoá không khớp | Rỗng | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_TimKiemKhongKhop_TraVeRong` |
| `AUTH-UT-133` | `LayPhienHoatDong_SapXepTheoLanHoatDongGanNhat` | 3 phiên `LastActiveAt` khác nhau | Giảm dần theo `LastActiveAt` | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::LayPhienHoatDong_SapXepTheoLanHoatDongGanNhat` |

### 3.14 `RevokeSessionCommandHandler`

**File**: `HR.UnitTests/Authentication/SessionsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ISessionValidationService`; sau sửa BUG-AUTH-07 thêm `ICurrentUserService` (MinRoleLevel, IsSuperAdmin)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-134` | `ThuHoiPhien_PhienKhongTonTai_TraVeLoiVaKhongXoaCache` | SessionId lạ | `ApiResponse.Fail` code `SESSION_NOT_FOUND`; không gọi InvalidateSessionCache | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiPhien_PhienKhongTonTai_TraVeLoiVaKhongXoaCache` |
| `AUTH-UT-135` | `ThuHoiPhien_PhienTonTai_DanhDauThuHoiGhiNguoiThuHoiVaXoaCache` | Phiên hoạt động | `IsRevoked`, `RevokedAt`, `RevokedBy = RevokedByUserId`; cache xoá | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiPhien_PhienTonTai_DanhDauThuHoiGhiNguoiThuHoiVaXoaCache` |
| `AUTH-UT-136` | `ThuHoiPhien_SauKhiThuHoi_RefreshTokenCuaPhienBiTuChoi` | Thu hồi rồi refresh bằng token của phiên | `AUTH_SESSION_REVOKED` | [BR-07] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiPhien_SauKhiThuHoi_RefreshTokenCuaPhienBiTuChoi` |
| `AUTH-UT-137` | `ThuHoiPhien_PhienCuaNguoiCapCaoHon_NemForbidden` | Người thu hồi level 2 (không Super Admin), phiên của Super Admin (level 0) | `ForbiddenException` (code đề xuất `ROLE_LEVEL_INVALID`); phiên không đổi | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiPhien_PhienCuaNguoiCapCaoHon_NemForbidden` |
| `AUTH-UT-138` | `ThuHoiPhien_PhienDaThuHoi_KhongGhiDeRevokedAtRevokedBy` | Phiên đã thu hồi bởi user 9 lúc T0 | `RevokedAt = T0`, `RevokedBy = 9` giữ nguyên; trả thành công (idempotent) | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiPhien_PhienDaThuHoi_KhongGhiDeRevokedAtRevokedBy` |

### 3.15 `RevokeAllUserSessionsCommandHandler`

**File**: `HR.UnitTests/Authentication/SessionsCoverageTests.cs`   **Phụ thuộc mock**: như 3.14

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-139` | `ThuHoiMoiPhien_UserKhongCoPhienHoatDong_TraVe0VaKhongXoaCache` | Không có phiên đang hoạt động | `Ok(0)`, không gọi cache | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiMoiPhien_UserKhongCoPhienHoatDong_TraVe0VaKhongXoaCache` |
| `AUTH-UT-140` | `ThuHoiMoiPhien_KhongNgoaiTru_ThuHoiMoiPhienCuaUserDichVaKhongDungUserKhac` | User đích 2 phiên, user khác 1 phiên | `Ok(2)`; phiên user khác giữ nguyên | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiMoiPhien_KhongNgoaiTru_ThuHoiMoiPhienCuaUserDichVaKhongDungUserKhac` |
| `AUTH-UT-141` | `ThuHoiMoiPhien_CoPhienNgoaiTru_GiuLaiPhienDo` | `ExceptSessionId` là phiên của user đích | Phiên đó giữ nguyên | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiMoiPhien_CoPhienNgoaiTru_GiuLaiPhienDo` |
| `AUTH-UT-142` | `ThuHoiMoiPhien_PhienNgoaiTruCuaUserKhac_VanThuHoiToanBoPhienUserDich` | `ExceptSessionId` thuộc user khác | Thu hồi toàn bộ phiên user đích | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiMoiPhien_PhienNgoaiTruCuaUserKhac_VanThuHoiToanBoPhienUserDich` |
| `AUTH-UT-143` | `ThuHoiMoiPhien_UserDichCapCaoHon_NemForbidden` | Người thao tác level 2, user đích Super Admin | `ForbiddenException`; không phiên nào bị thu hồi | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiMoiPhien_UserDichCapCaoHon_NemForbidden` |
| `AUTH-UT-144` | `ThuHoiMoiPhien_ThuHoiCaRefreshTokenCuaUser` | User đích có 2 refresh token còn hạn | Refresh token (trừ của phiên ngoại trừ) bị thu hồi như `RevokeAllSessionsAsync` | [BR-16] | ✅ `HR.UnitTests/Authentication/SessionsCoverageTests.cs::ThuHoiMoiPhien_ThuHoiCaRefreshTokenCuaUser` |

### 3.16 `ChangePasswordCommandHandler` + `ChangePasswordValidator`

**File**: `HR.UnitTests/Profile/ProfileCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService` (UserId, SessionId), `IPasswordHasher`, `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-145` | `DoiMatKhau_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` (code `FORBIDDEN`) | [BR-17] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::DoiMatKhau_ChuaDangNhap_NemForbidden` |
| `AUTH-UT-146` | `DoiMatKhau_UserKhongHopLe_NemNotFound` | [Theory] user bị vô hiệu (IsActive=false); user không tồn tại | `NotFoundException` `USER_NOT_FOUND` | [BR-17] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::DoiMatKhau_UserKhongHopLe_NemNotFound` |
| `AUTH-UT-147` | `DoiMatKhau_SaiMatKhauCu_NemValidationVaKhongDoiHash` | Mật khẩu cũ sai | `ValidationException` key `OldPassword`; hash không đổi | [BR-17] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::DoiMatKhau_SaiMatKhauCu_NemValidationVaKhongDoiHash` |
| `AUTH-UT-148` | `DoiMatKhau_MatKhauMoiTrungMatKhauCu_NemValidation` | Mới = cũ | `ValidationException` key `NewPassword` | [BR-17] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::DoiMatKhau_MatKhauMoiTrungMatKhauCu_NemValidation` |
| `AUTH-UT-149` | `DoiMatKhau_HopLe_DoiHashThuHoiPhienKhacGiuPhienHienTai` | 3 phiên, phiên hiện tại = S1 | Hash mới; S2, S3 thu hồi; S1 + refresh token của S1 giữ nguyên | [BR-17] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::DoiMatKhau_HopLe_DoiHashThuHoiPhienKhacGiuPhienHienTai` |
| `AUTH-UT-150` | `DoiMatKhau_KhongCoSessionIdHienTai_ThuHoiToanBoPhienVaToken` | `SessionId = null` | Mọi phiên + refresh token thu hồi | [BR-17] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::DoiMatKhau_KhongCoSessionIdHienTai_ThuHoiToanBoPhienVaToken` |
| `AUTH-UT-151` | `ValidatorDoiMatKhau_DuLieuHopLe_KhongCoLoi` | Hợp lệ | Không lỗi | [BR-02] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::ValidatorDoiMatKhau_DuLieuHopLe_KhongCoLoi` |
| `AUTH-UT-152` | `ValidatorDoiMatKhau_DuLieuKhongHopLe_BaoDungLoi` | [Theory] cũ rỗng; mới rỗng; < 8; thiếu hoa; thiếu thường; thiếu số; thiếu ký tự đặc biệt; nhập lại rỗng; nhập lại khác | Đúng trường + đúng thông điệp | [BR-02] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::ValidatorDoiMatKhau_DuLieuKhongHopLe_BaoDungLoi` |
| `AUTH-UT-153` | `ValidatorDoiMatKhau_MatKhauMoiQuaDai_BaoLoi` | Mật khẩu mới 51 ký tự (đủ loại ký tự) | Lỗi `NewPassword` (thống nhất giới hạn 50 với `PasswordPolicy`) | [BR-02] | ✅ `HR.UnitTests/Authentication/AuthValidatorsTests.cs::ValidatorDoiMatKhau_MatKhauMoiQuaDai_BaoLoi` |
| `AUTH-UT-154` | `LenhDoiMatKhau_GiuNguyenGiaTri` | Tạo record | Giữ nguyên | — | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::LenhDoiMatKhau_GiuNguyenGiaTri` |

### 3.17 `GetMyProfileQueryHandler`

**File**: `HR.UnitTests/Profile/ProfileCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-155` | `XemHoSo_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_ChuaDangNhap_NemForbidden` |
| `AUTH-UT-156` | `XemHoSo_UserKhongTonTai_NemNotFound` | UserId không có | `USER_NOT_FOUND` | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_UserKhongTonTai_NemNotFound` |
| `AUTH-UT-157` | `XemHoSo_TaiKhoanBiKhoa_NemNotFound` | `IsActive=false` | `USER_NOT_FOUND` | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_TaiKhoanBiKhoa_NemNotFound` |
| `AUTH-UT-158` | `XemHoSo_DayDuThongTin_TraVeDungDuLieuCuaChinhMinh` | Đủ dữ liệu, có user khác | Chỉ dữ liệu của chính mình; `PositionNames` = tên vai trò (distinct) | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_DayDuThongTin_TraVeDungDuLieuCuaChinhMinh` |
| `AUTH-UT-159` | `XemHoSo_ThieuThongTin_DungGiaTriMacDinh` | Không email/phone/role/site | `{Username}@hr.local`, `Chưa cập nhật`, `["Nhân viên"]`, `Trụ sở chính` | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_ThieuThongTin_DungGiaTriMacDinh` |
| `AUTH-UT-160` | `XemHoSo_UngVien_LayTenVaAnhTuHoSoUngVien` | FullName null, Candidate có tên/ảnh | Lấy từ Candidate | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_UngVien_LayTenVaAnhTuHoSoUngVien` |
| `AUTH-UT-161` | `XemHoSo_NhaTuyenDung_LayTenPhongBanTenVaLogoTuCongTy` | Employer có Company, Site không tên | DepartmentName/FullName/Avatar từ Company | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_NhaTuyenDung_LayTenPhongBanTenVaLogoTuCongTy` |
| `AUTH-UT-162` | `XemHoSo_NhaTuyenDungChuaGanCongTy_DungTenMacDinh` | Employer không Company | Giá trị mặc định | [BR-18] | ✅ `HR.UnitTests/Profile/ProfileCoverageTests.cs::XemHoSo_NhaTuyenDungChuaGanCongTy_DungTenMacDinh` |

### 3.18 `UserSessionHelper`

**File đề xuất**: `HR.UnitTests/Authentication/UserSessionHelperTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `AUTH-UT-163` | `TaoPhien_NhanDienThietBiTuUserAgent` | [Theory] UA Windows+Chrome, iPhone+Safari, Android+Chrome, Mac+Firefox, Linux+Edge, UA lạ, UA null | `DeviceName` = `Chrome trên Windows`… `Trình duyệt khác trên Khác`; null khi UA rỗng | [BR-16] | ✅ `HR.UnitTests/Authentication/UserSessionHelperTests.cs::TaoPhien_NhanDienThietBiTuUserAgent` |
| `AUTH-UT-164` | `TaoPhien_CatNganIpVaUserAgentQuaDai` | IP 100 ký tự, UA 600 ký tự | `IpAddress` 64, `Browser` 512 ký tự | [BR-16] | ✅ `HR.UnitTests/Authentication/UserSessionHelperTests.cs::TaoPhien_CatNganIpVaUserAgentQuaDai` |
| `AUTH-UT-165` | `TaoPhien_HanPhienTheoHanRefreshTokenGioDiaPhuong` | `refreshExpiresAtUtc` = UTC+7d | `ExpiresAt = refreshExpiresAtUtc.ToLocalTime()`; `SessionId` 32 ký tự hex | [BR-07] | ✅ `HR.UnitTests/Authentication/UserSessionHelperTests.cs::TaoPhien_HanPhienTheoHanRefreshTokenGioDiaPhuong` |
| `AUTH-UT-166` | `ThuHoiMoiPhien_CoPhienNgoaiTru_GiuRefreshTokenCuaPhienDo` | `exceptSessionId` có refresh token R1 | R1 không bị thu hồi; token khác bị thu hồi | [BR-17] | ✅ `HR.UnitTests/Authentication/UserSessionHelperTests.cs::ThuHoiMoiPhien_CoPhienNgoaiTru_GiuRefreshTokenCuaPhienDo` |
| `AUTH-UT-167` | `TangPhienBanQuyen_DanhSachRong_KhongTruyVan` | `userIds = []` | Trả `[]` | [BR-14] | ✅ `HR.UnitTests/Authentication/UserSessionHelperTests.cs::TangPhienBanQuyen_DanhSachRong_KhongTruyVan` |
| `AUTH-UT-168` | `TangPhienBanQuyen_ChiTangPhienChuaThuHoi` | 2 phiên (1 đã thu hồi) | Chỉ phiên còn hiệu lực `PermissionsVersion + 1`; trả SessionId của phiên đó | [BR-14] | ✅ `HR.UnitTests/Authentication/UserSessionHelperTests.cs::TangPhienBanQuyen_ChiTangPhienChuaThuHoi` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL 8), `TestDatabaseHelper` seed vai trò `Super Admin` (level 0), `Nhà tuyển dụng` (2), `Ứng viên` (5); `ResetDatabaseAsync()` trước mỗi lớp test. Client ẩn danh: `CreateAnonymousClient()`; client theo user: `CreateClientForUserAsync(id)` (header test) hoặc Bearer JWT thật lấy từ `/auth/login`. Mỗi test dùng IP riêng qua `X-Forwarded-For` để không đụng `AuthLimiter`.
**File**: `backend/tests/HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs` (có sẵn); ca mới đề xuất `HR.IntegrationTests/Authentication/AuthFlowsIntegrationTests.cs`, `HR.IntegrationTests/Authentication/SessionsIntegrationTests.cs`, `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs`.
Lưu ý: `ExceptionHandlingMiddleware` luôn trả `error.code = "FORBIDDEN"` cho `ForbiddenException` (mã nội bộ như `AUTH_ACCOUNT_BLOCKED` không ra tới HTTP) — xem mục 9.

### 4.1 `POST /api/v1/auth/register/candidate` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `AUTH-IT-001` | Đăng ký thành công | Body hợp lệ | `201`, `data.email`, `data.role = "Ứng viên"`, DB có user + candidate | [BR-04] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::Post_WhenValidCandidateInput_ShouldReturn201Created` |
| `AUTH-IT-002` | Tự đăng ký không nhận quyền Admin | Đăng ký → đăng nhập → gọi `/reports/admin/summary` | `AccountType = User`; `403` | [BR-04] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::RegisteredCandidate_ShouldNotBeGrantedAdminRights` |
| `AUTH-IT-003` | Email trùng (khác hoa thường) | Đăng ký `A@X.com` khi đã có `a@x.com` | `409`, `AUTH_EMAIL_ALREADY_EXISTS` | [BR-01] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangKyUngVien_EmailTrung_TraVe409` |
| `AUTH-IT-004` | Mật khẩu yếu / SĐT sai | `password = "abc"`, `phoneNumber = "123"` | `400`, `VALIDATION_FAILED`, `details[]` có `Password`, `PhoneNumber`; DB không có user | [BR-02] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangKyUngVien_DuLieuKhongHopLe_TraVe400` |
| `AUTH-IT-068` | Đăng ký cấp mã xác thực email | POST hợp lệ | 201; `email_verification_token` 64 ký tự (SHA-256 hex), hạn ≈ 24 giờ, `IsEmailVerified = false` | BUG-AUTH-15 | ✅ `HR.IntegrationTests/Common/BusinessFlowFixesIntegrationTests.cs::DangKyUngVien_CapMaXacThucEmail` |

### 4.2 `POST /api/v1/auth/register/employer` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-005` | Đăng ký NTD thành công | Body hợp lệ, `companyName = "FPT"` (đã có công ty FPT) | `201`, `data.status = "PENDING_APPROVAL"`; DB: công ty MỚI `DRAFT`, `is_verified = 0`; employer `OWNER` | [BR-03] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangKyNhaTuyenDung_HopLe_TraVe201VaTaoCongTyMoi` |
| `AUTH-IT-006` | Email trùng | Email đã có | `409`, `AUTH_EMAIL_ALREADY_EXISTS`; số công ty không đổi | [BR-01] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangKyNhaTuyenDung_EmailTrung_TraVe409` |
| `AUTH-IT-007` | Thiếu tên công ty | `companyName = ""` | `400`, `VALIDATION_FAILED` (`CompanyName`) | [BR-03] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangKyNhaTuyenDung_ThieuTenCongTy_TraVe400` |
| `AUTH-IT-069` | Đăng ký NTD cấp mã xác thực email | POST hợp lệ | 201; có `email_verification_token`; user `PENDING_APPROVAL` | BUG-AUTH-15 | ✅ `HR.IntegrationTests/Common/BusinessFlowFixesIntegrationTests.cs::DangKyNhaTuyenDung_CapMaXacThucEmail` |

### 4.3 `POST /api/v1/auth/login` — `[AllowAnonymous]`, `AuthLimiter`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-008` | Đăng nhập thành công | Ứng viên mật khẩu BCrypt thật | `200`, `accessToken`, `refreshToken`, `user.role` | [BR-14] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::Post_WhenValidLogin_ShouldReturn200WithTokens` |
| `AUTH-IT-009` | JWT thật mang đúng danh tính/quyền | So với `GetIdentityAsync`; gọi API bằng Bearer | `user.permissions` khớp; `minRoleLevel = 5`; Bearer gọi được `/notifications/unread-count` | [BR-14] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::Login_IssuedAccessToken_ShouldCarrySameIdentityAsTestAuthHandler` |
| `AUTH-IT-010` | Sai mật khẩu | Mật khẩu sai | `400`, `AUTH_INVALID_CREDENTIALS` | [BR-05] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::Post_WhenInvalidPassword_ShouldReturn400WithErrorCode` |
| `AUTH-IT-011` | Thiếu trường bắt buộc | `{email:"", password:""}` | `400` | — | ✅ `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs::Login_ThieuTruongBatBuoc_TraVe400` |
| `AUTH-IT-012` | Vượt rate limit | 25 request/phút cùng IP | 20 request đầu không `429`; có `429` sau đó | [BR-19] | ✅ `HR.IntegrationTests/ApiSecurity/ApiSecurityIntegrationTests.cs::Login_GuiLienTiepVuotNguong_TraVe429TooManyRequests` |
| `AUTH-IT-013` | Tài khoản bị khoá | User `status = BLOCKED` | `403`, `error.code = FORBIDDEN`; không có bản ghi `user_sessions` mới | [BR-06] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangNhap_TaiKhoanBiKhoa_TraVe403` |
| `AUTH-IT-014` | Tài khoản đã xoá mềm | `deleted_at` có giá trị, `is_active = 1` | `400`, `AUTH_INVALID_CREDENTIALS` | [BR-06] | ✅ `HR.IntegrationTests/Authentication/AuthFlowsIntegrationTests.cs::Login_TaiKhoanDaXoaMem_TraVe400InvalidCredentials` |
| `AUTH-IT-015` | Email không tồn tại | Email lạ | `400`, `AUTH_INVALID_CREDENTIALS`, message giống AUTH-IT-010 | [BR-05] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangNhap_EmailKhongTonTai_TraVe400CungThongDiep` |

### 4.4 `POST /api/v1/auth/refresh` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-016` | Refresh giữ phiên | Login → refresh → gọi `/auth/me` bằng token mới | `200`; token mới dùng được | [BR-07] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::Logout_ShouldRevokeAccessTokenImmediately_AndRefreshKeepsSession` |
| `AUTH-IT-017` | Token không hợp lệ | `refreshToken = "khong-ton-tai"` | `401`, `AUTH_INVALID_REFRESH_TOKEN` | [BR-07] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::LamMoiToken_TokenKhongHopLe_TraVe401` |
| `AUTH-IT-018` | Body rỗng | `{}` | `400`, `VALIDATION_FAILED` | — | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::LamMoiToken_ThieuToken_TraVe400` |
| `AUTH-IT-019` | Dùng lại token đã xoay | Login (R1) → refresh (R2) → refresh bằng R1 → refresh bằng R2 | R1: `401` `AUTH_INVALID_REFRESH_TOKEN`; mọi phiên và refresh token của user bị thu hồi → R2 cũng `401`; access token của phiên bị từ chối | [BR-07] | ✅ `HR.IntegrationTests/Authentication/AuthFlowsIntegrationTests.cs::Refresh_DungLaiTokenDaXoay_ThuHoiMoiPhien` |
| `AUTH-IT-020` | Đổi quyền rồi refresh | Admin đổi vai trò → token cũ `401` + header `X-Auth-Reason: permissions-changed` → refresh | Token mới mang quyền mới, không phải đăng nhập lại | [BR-14] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::AssignUserRoles_DoiVaiTro_TokenCuBiTuChoiVaRefreshNhanQuyenMoiKhongCanDangNhapLai` |

### 4.5 `POST /api/v1/auth/logout` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-021` | Đăng xuất thu hồi ngay | Bearer + refresh token | `200`; `/auth/me` bằng access token cũ → `401`; refresh bằng token cũ → `401` | [BR-08] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::Logout_ShouldRevokeAccessTokenImmediately_AndRefreshKeepsSession` |
| `AUTH-IT-022` | Chưa đăng nhập | Không header | `401` | — | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangXuat_ChuaDangNhap_TraVe401` |
| `AUTH-IT-023` | Thiếu refresh token | Bearer hợp lệ, body `{}` | `400`, `VALIDATION_FAILED` | — | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangXuat_ThieuRefreshToken_TraVe400` |
| `AUTH-IT-024` | Đăng xuất 1 thiết bị không ảnh hưởng thiết bị khác | Login 2 lần (A, B); logout A | Token B vẫn `200` ở `/auth/me` | [BR-08] | ✅ `HR.IntegrationTests/Authentication/AuthRegisterLoginIntegrationTests.cs::DangXuat_MotThietBi_ThietBiKhacVanHoatDong` |

### 4.6 `POST /api/v1/auth/forgot-password` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-025` | Email tồn tại | `IEmailService` thay bằng fake (host con `WithWebHostBuilder`) | `200`, `data = true`; DB `password_reset_token` 64 ký tự (SHA-256 hex của token), hạn +1h; fake nhận 1 mail | [BR-09] | ✅ `HR.IntegrationTests/Authentication/AuthEmailDeliveryIntegrationTests.cs::QuenMatKhau_EmailTonTai_TraVe200VaGuiMail` |
| `AUTH-IT-026` | Email không tồn tại | Email lạ | `200`, `data = true` (giống hệt AUTH-IT-025); không gửi mail | [BR-09] | ✅ `HR.IntegrationTests/Authentication/AuthEmailDeliveryIntegrationTests.cs::QuenMatKhau_EmailKhongTonTai_TraVe200GiongNhau` |
| `AUTH-IT-027` | Email rỗng | `{email:""}` | `400`, `INVALID_EMAIL` | — | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::QuenMatKhau_EmailRong_TraVe400` |

### 4.7 `POST /api/v1/auth/reset-password` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-028` | Đặt lại thành công | Token hợp lệ, user có 1 phiên đang đăng nhập | `200`; đăng nhập mật khẩu mới OK, mật khẩu cũ `400`; access token phiên cũ → `401` | [BR-10] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::DatLaiMatKhau_TokenHopLe_DoiMatKhauVaDaMoiPhien` |
| `AUTH-IT-029` | Token sai | Token khác | `400`, `INVALID_TOKEN` | [BR-10] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::DatLaiMatKhau_TokenSai_TraVe400` |
| `AUTH-IT-030` | Token hết hạn | Hạn = now − 1 phút | `400`, `TOKEN_EXPIRED` | [BR-10] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::DatLaiMatKhau_TokenHetHan_TraVe400` |
| `AUTH-IT-031` | Mật khẩu yếu | `newPassword = "abc"` | `400`, `VALIDATION_FAILED` (`NewPassword`) | [BR-02] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::DatLaiMatKhau_MatKhauYeu_TraVe400` |
| `AUTH-IT-032` | Token không có hạn | `password_reset_token_expires_at = NULL` | `400`, `INVALID_TOKEN` | [BR-10] | ✅ `HR.IntegrationTests/Authentication/AuthFlowsIntegrationTests.cs::ResetPassword_TokenKhongCoHan_TraVe400InvalidToken` |

### 4.8 `POST /api/v1/auth/verify-email` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-033` | Xác thực thành công | Token hợp lệ | `200`; DB `is_email_verified = 1`, token null | [BR-11] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::XacThucEmail_TokenHopLe_TraVe200` |
| `AUTH-IT-034` | Token không tồn tại | Token lạ | `404`, `USER_NOT_FOUND` | [BR-11] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::XacThucEmail_TokenKhongTonTai_TraVe404` |
| `AUTH-IT-035` | Token rỗng | `{token:""}` | `400`, `INVALID_TOKEN` | [BR-11] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::XacThucEmail_TokenRong_TraVe400` |
| `AUTH-IT-036` | Token hết hạn | Hạn quá khứ | `400`, `TOKEN_EXPIRED` | [BR-11] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::XacThucEmail_TokenHetHan_TraVe400` |

### 4.9 `POST /api/v1/auth/resend-verification` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-037` | Gửi lại cho tài khoản chưa xác thực | Fake `IEmailService` (host con `WithWebHostBuilder`) | `200`, `true`; token mới (hash 64 ký tự, hạn +24h) trong DB; 1 mail | [BR-11] | ✅ `HR.IntegrationTests/Authentication/AuthEmailDeliveryIntegrationTests.cs::GuiLaiXacThuc_ChuaXacThuc_TraVe200VaGuiMail` |
| `AUTH-IT-038` | Đã xác thực / không tồn tại | 2 request | Cả hai `200`, `true`, không gửi mail | [BR-11] | ✅ `HR.IntegrationTests/Authentication/AuthEmailDeliveryIntegrationTests.cs::GuiLaiXacThuc_DaXacThucHoacKhongTonTai_TraVe200KhongGuiMail` |
| `AUTH-IT-039` | Email rỗng | `{email:""}` | `400`, `INVALID_EMAIL` | — | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::GuiLaiXacThuc_EmailRong_TraVe400` |

### 4.10 `POST /api/v1/auth/google` và `POST /api/v1/auth/google-login` — `[AllowAnonymous]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-040` | Thiếu token | `{googleToken:""}` trên cả 2 route | `400`, `GOOGLE_TOKEN_REQUIRED` | [BR-12] | ✅ `HR.IntegrationTests/Authentication/AuthPasswordEmailIntegrationTests.cs::DangNhapGoogle_ThieuToken_TraVe400CaHaiRoute` |
| `AUTH-IT-041` | Token hợp lệ (fake `IGoogleTokenValidator` đăng ký trong `HrApiFactory`) | Email mới | `200`, có token; DB user Ứng viên `is_email_verified = 1` | [BR-12] | ✅ `HR.IntegrationTests/Authentication/AuthFlowsIntegrationTests.cs::GoogleLogin_TokenHopLeEmailMoi_TaoUngVienDaXacThuc` |
| `AUTH-IT-042` | Token của Client ID khác | Fake ném `UnauthorizedException("GOOGLE_AUTH_FAILED")` như `GoogleTokenValidator` khi `aud` sai | `401`, `GOOGLE_AUTH_FAILED`; không tạo user | [BR-12] | ✅ `HR.IntegrationTests/Authentication/AuthFlowsIntegrationTests.cs::GoogleLogin_TokenClientIdKhac_TraVe401` |
| `AUTH-IT-043` | Chiếm tài khoản đăng ký trước | User chưa xác thực có mật khẩu P + 1 phiên; Google login cùng email | `200`; đăng nhập bằng P → `400`; phiên cũ → `401` | [BR-13] | ✅ `HR.IntegrationTests/Authentication/AuthFlowsIntegrationTests.cs::GoogleLogin_TaiKhoanChuaXacThuc_HuyMatKhauVaPhienCu` |

### 4.11 `GET /api/v1/auth/menus` — `[Authorize]`, không rate limit

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-044` | Ứng viên lấy menu | Menu do DataSeeder tạo (hệ thống không có quyền `job:apply`); kỳ vọng tính từ `user_permissions` của ứng viên | `200`; đúng tập menu có quyền của ứng viên (kèm cha); không có menu quản trị (`user:*`) | [BR-15] | ✅ `HR.IntegrationTests/Authentication/AuthMenusMeIntegrationTests.cs::LayMenu_UngVien_ChiThayMenuDuocPhep` |
| `AUTH-IT-045` | Super Admin | — | `200`; chứa toàn bộ menu đang bật (menu tắt không trả về, `BUG-AUTH-06` đã sửa, kiểm ở `AUTH-UT-122`) | [BR-15] | ✅ `HR.IntegrationTests/Authentication/AuthMenusMeIntegrationTests.cs::LayMenu_SuperAdmin_ThayToanBo` |
| `AUTH-IT-046` | Chưa đăng nhập | Không header | `401` | — | ✅ `HR.IntegrationTests/Authentication/AuthMenusMeIntegrationTests.cs::LayMenu_ChuaDangNhap_TraVe401` |

### 4.12 `GET /api/v1/auth/me` — `[Authorize]`, không rate limit

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-047` | Ẩn danh / Ứng viên | Ma trận RBAC | Ẩn danh `401`; Ứng viên không 401/403/5xx | — | ✅ `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` |
| `AUTH-IT-048` | Nội dung trả về | NTD có công ty | `200`, `data.companyId`, `companyName`, `permissions` = quyền hiệu lực | [BR-14] | ✅ `HR.IntegrationTests/Authentication/AuthMenusMeIntegrationTests.cs::ThongTinToi_NhaTuyenDung_TraVeThongTinCongTyVaQuyen` |
| `AUTH-IT-049` | Access token của phiên đã thu hồi | Admin thu hồi phiên rồi gọi `/auth/me` | `401` | [BR-08] | ✅ `HR.IntegrationTests/Authentication/AuthMenusMeIntegrationTests.cs::ThongTinToi_PhienDaBiThuHoi_TraVe401` |

### 4.13 `GET /api/v1/auth/sessions` — permission `user:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-050` | Admin xem phiên | 2 user đã đăng nhập; `?userId=` và `?search=` | `200`; lọc đúng; phiên của chính admin `isCurrentSession = true` (khi dùng Bearer thật) | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::LayPhien_Admin_TraVeDanhSachLocDung` |
| `AUTH-IT-051` | Thiếu quyền | Ứng viên | `403` | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::LayPhien_UngVien_TraVe403` |
| `AUTH-IT-052` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::LayPhien_ChuaDangNhap_TraVe401` |

### 4.14 `DELETE /api/v1/auth/sessions/{sessionId}` — permission `user:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-053` | Thu hồi thành công | Admin thu hồi phiên của Ứng viên | `200`, `data = true`; access token của ứng viên → `401` ngay | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::ThuHoiPhien_Admin_TraVe200VaTokenBiTuChoi` |
| `AUTH-IT-054` | Phiên không tồn tại | `sessionId = "khong-co"` | `404`, `SESSION_NOT_FOUND` | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::ThuHoiPhien_KhongTonTai_TraVe404` |
| `AUTH-IT-055` | Thiếu quyền | Ứng viên gọi | `403` | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::ThuHoiPhien_UngVien_TraVe403` |
| `AUTH-IT-056` | Thu hồi phiên người cấp cao hơn | Tài khoản level 2 có `user:update` thu hồi phiên Super Admin | `403`; phiên Super Admin còn hiệu lực | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsIntegrationTests.cs::RevokeSession_PhienNguoiCapCaoHon_TraVe403` |

### 4.15 `DELETE /api/v1/auth/sessions/user/{userId}?exceptCurrent=` — permission `user:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-057` | Thu hồi mọi phiên của user | User có 2 phiên | `200`, `data = 2` | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::ThuHoiMoiPhien_Admin_TraVeSoPhienDaThuHoi` |
| `AUTH-IT-058` | Tự đăng xuất các thiết bị khác | Admin gọi với `userId = chính mình`, `exceptCurrent=true` | Phiên hiện tại vẫn `200` ở `/auth/me`; phiên khác `401` | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::ThuHoiMoiPhien_NgoaiTruPhienHienTai_GiuPhienDangDung` |
| `AUTH-IT-059` | Thiếu quyền | Ứng viên | `403` | — | ✅ `HR.IntegrationTests/Authentication/SessionsManagementIntegrationTests.cs::ThuHoiMoiPhien_UngVien_TraVe403` |
| `AUTH-IT-060` | User đích cấp cao hơn | Level 2 thu hồi toàn bộ phiên Super Admin | `403` | [BR-16] | ✅ `HR.IntegrationTests/Authentication/SessionsIntegrationTests.cs::RevokeAllSessions_UserCapCaoHon_TraVe403` |

### 4.16 `GET /api/v1/profile` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-061` | Xem hồ sơ | Ứng viên | `200`, `data.id` = chính mình, `positionNames` | [BR-18] | ✅ `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs::XemHoSo_DaDangNhap_TraVe200` |
| `AUTH-IT-062` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs::XemHoSo_ChuaDangNhap_TraVe401` |
| `AUTH-IT-063` | Tài khoản vừa bị vô hiệu | Header test của user `is_active = 0` | `404`, `USER_NOT_FOUND` | [BR-18] | ✅ `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs::XemHoSo_TaiKhoanVoHieu_TraVe404` |

### 4.17 `PUT /api/v1/profile/change-password` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `AUTH-IT-064` | Đổi mật khẩu thành công | Đăng nhập 2 thiết bị (A, B); A đổi mật khẩu | `200`; A vẫn dùng được; B `401`; mật khẩu mới đăng nhập được | [BR-17] | ✅ `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs::DoiMatKhau_HopLe_GiuPhienHienTaiDaPhienKhac` |
| `AUTH-IT-065` | Sai mật khẩu cũ | — | `400`, `VALIDATION_FAILED`, `details[0].field = OldPassword` | [BR-17] | ✅ `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs::DoiMatKhau_SaiMatKhauCu_TraVe400` |
| `AUTH-IT-066` | Mật khẩu mới không đủ mạnh / nhập lại sai | Thiếu ký tự đặc biệt; confirm khác | `400`, `VALIDATION_FAILED` | [BR-02] | ✅ `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs::DoiMatKhau_MatKhauMoiKhongHopLe_TraVe400` |
| `AUTH-IT-067` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Authentication/ProfileIntegrationTests.cs::DoiMatKhau_ChuaDangNhap_TraVe401` |

---

## 5. Frontend Tests

Đường dẫn tính từ `frontend/src/`. Mock HTTP bằng `vi.mock('./api.service')` như `auth.service.spec.ts` hiện có.

### 5.1 `app/core/services/auth.service.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `AUTH-FE-001` | `registerCandidate(dto)` | DTO hợp lệ | `POST /auth/register/candidate` đúng body; trả `response.data` | ✅ `app/core/services/auth.service.spec.ts::registerCandidate_WhenValidDto_ShouldCallApiPostAndReturnResponse` |
| `AUTH-FE-002` | `registerEmployer(dto)` | DTO hợp lệ | `POST /auth/register/employer` | ✅ `app/core/services/auth.service.spec.ts::registerEmployer_WhenValidDto_ShouldCallApiPostAndReturnResponse` |
| `AUTH-FE-003` | `login(credentials)` | Thành công | Lưu `token`, `refreshToken`, `user` (đã normalize) vào localStorage; phát `app-auth-changed` | ✅ `app/core/services/auth.service.spec.ts::login_WhenSuccessful_ShouldStoreTokensInLocalStorage` |
| `AUTH-FE-004` | `login(credentials)` | API trả `success=false` | Không ghi localStorage, không phát sự kiện; trả nguyên response | ✅ `frontend/src/app/core/services/auth.service.spec.ts::login_WhenFailed_ShouldNotStoreAnything` |
| `AUTH-FE-005` | `refreshToken()` | Có refresh token lưu sẵn | `POST /auth/refresh`; lưu token mới | ✅ `app/core/services/auth.service.spec.ts::refreshToken_WhenStoredTokenExists_ShouldCallApiAndStoreNewTokens` |
| `AUTH-FE-006` | `refreshToken()` | Không có refresh token | Trả `{success:false}`, KHÔNG gọi API | ✅ `frontend/src/app/core/services/auth.service.spec.ts::refreshToken_WhenNoStoredToken_ShouldNotCallApi` |
| `AUTH-FE-007` | `logout()` | Có refresh token | Xoá 6 khoá localStorage TRƯỚC khi gọi API; `POST /auth/logout` kèm header `X-Skip-Success-Toast` | ✅ `app/core/services/auth.service.spec.ts::logout_WhenCalled_ShouldCallApiPostAndClearLocalStorage` |
| `AUTH-FE-008` | `logout()` | API lỗi mạng / không có refresh token | Không ném lỗi; không gọi API khi không có token | ✅ `frontend/src/app/core/services/auth.service.spec.ts::logout_WhenApiFailsOrNoToken_ShouldNotThrow` |
| `AUTH-FE-009` | `forgotPassword`, `resetPassword`, `verifyEmail`, `resendVerificationEmail` | Gọi từng hàm | Đúng URL `/auth/forgot-password`, `/auth/reset-password`, `/auth/verify-email`, `/auth/resend-verification` và body | ✅ `frontend/src/app/core/services/auth.service.spec.ts::emailFlows_ShouldPostToCorrectEndpoints` |
| `AUTH-FE-010` | `googleLogin(data)` | Thành công có `systemConfigs`, `subordinateUserIds` | `POST /auth/google`; lưu token, refreshToken, user, `systemConfigs`, `subordinate_user_ids` | ✅ `frontend/src/app/core/services/auth.service.spec.ts::googleLogin_WhenSuccessful_ShouldStoreSessionData` |
| `AUTH-FE-011` | `getUser()` | User NTD lưu `report:view_all` | Quyền `report:view_all` bị loại; Super Admin giữ nguyên | ✅ `frontend/src/app/core/services/auth.service.spec.ts::getUser_WhenNonAdminHasReportViewAll_ShouldStripIt` |
| `AUTH-FE-012` | `getCurrentUser()` | `/auth/me` thành công / lỗi | Lưu user normalize; lỗi → `null` | ✅ `frontend/src/app/core/services/auth.service.spec.ts::getCurrentUser_ShouldStoreUserOrReturnNull` |
| `AUTH-FE-013` | `getAuthorizedMenus()` | Cây có menu không `code`, `module:` không route, `menu:` lồng nhau | Chỉ giữ `menu:*` và `module:*` có route; lọc đệ quy | ✅ `frontend/src/app/core/services/auth.service.spec.ts::getAuthorizedMenus_ShouldFilterMenusRecursively` |
| `AUTH-FE-014` | `normalizeUser(user)` | `role` = `Ứng viên` / `Nhà tuyển dụng` / `Super Admin`; quyền cũ `jobs:view`… | `role` → `CANDIDATE`/`EMPLOYER`/`ADMIN`; `roles` bổ sung tên tiếng Việt; quyền ánh xạ (`jobs:view` → `job:search`, `job:view`…), không suy ra `report:view_all` | ✅ `frontend/src/app/core/services/auth.service.spec.ts::normalizeUser_ShouldMapRolesAndPermissions` |
| `AUTH-FE-015` | `getPublicConfig()` | API lỗi (endpoint chưa tồn tại ở BE) | Trả cấu hình mặc định, không ném lỗi | ✅ `frontend/src/app/core/services/auth.service.spec.ts::getPublicConfig_WhenApiFails_ShouldReturnDefault` |

### 5.2 `app/core/services/profile.service.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `AUTH-FE-016` | `getProfile()` | Gọi | `GET /profile`, trả `response.data` | ✅ `frontend/src/app/core/services/profile.service.spec.ts::getProfile_ShouldCallApiGet` |
| `AUTH-FE-017` | `changePassword(payload)` | Gọi | `PUT /profile/change-password` đúng body `{oldPassword,newPassword,confirmPassword}` | ✅ `frontend/src/app/core/services/profile.service.spec.ts::changePassword_ShouldCallApiPut` |

### 5.3 `app/core/services/api.service.ts` (refresh interceptor) và `realtime-auth.service.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `AUTH-FE-018` | `refreshAccessToken()` | 3 request đồng thời nhận 401 | Chỉ 1 lần `POST /auth/refresh` (single-flight); cả 3 được gửi lại với token mới | ✅ `frontend/src/app/core/services/api.service.spec.ts::refreshAccessToken_ConcurrentCalls_ShouldRefreshOnce` |
| `AUTH-FE-019` | Interceptor 401 | 401 ở `/auth/login`, `/auth/refresh`; request đã `_retried` | Không thử refresh; khi refresh thất bại xoá sạch 6 khoá localStorage | ✅ `frontend/src/app/core/services/api.service.spec.ts::interceptor_On401ForAuthEndpoints_ShouldNotRetry` |
| `AUTH-FE-020` | Interceptor 401 | Header `x-auth-reason: permissions-changed` | Refresh, gửi lại request, gọi `announcePermissionsChanged` | ✅ `frontend/src/app/core/services/api.service.spec.ts::interceptor_OnPermissionsChanged_ShouldRefreshAndAnnounce` |
| `AUTH-FE-021` | `realtimeAuthService.init()` | Gọi 2 lần; chưa đăng nhập | Chỉ đăng ký listener 1 lần; không mở kết nối khi chưa đăng nhập | ✅ `frontend/src/app/core/services/realtime-auth.service.spec.ts::init_ShouldBeIdempotentAndSkipWhenAnonymous` |
| `AUTH-FE-022` | Sự kiện `PermissionsChanged` | Hub gửi sự kiện; refresh thành công / thất bại | Thành công: gọi `getCurrentUser`, phát `app-auth-changed`; thất bại: không gọi `getCurrentUser` | ✅ `frontend/src/app/core/services/realtime-auth.service.spec.ts::onPermissionsChanged_ShouldRefreshThenReloadUser` |

### 5.4 Route guard (`app/routes.tsx`)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `AUTH-FE-023` | `ProtectedRoute` | Chưa đăng nhập vào `/employer/jobs?x=1` | Điều hướng `/auth/login?redirect=%2Femployer%2Fjobs%3Fx%3D1`, toast nhắc đăng nhập | 🚫 Guard (ProtectedRoute/GuestRoute/PermissionRoute) không được export khỏi `routes.tsx` (file kéo toàn bộ trang), dự án chưa có @testing-library → kiểm bằng E2E (AUTH-E2E-14) |
| `AUTH-FE-024` | `GuestRoute` | Đã đăng nhập, `redirect=//evil.com`, `/\evil.com`, `/auth/x`, `/jobs/1` | 3 giá trị đầu bị bỏ qua (về trang theo vai trò); `/jobs/1` được dùng | 🚫 Guard (ProtectedRoute/GuestRoute/PermissionRoute) không được export khỏi `routes.tsx` (file kéo toàn bộ trang), dự án chưa có @testing-library → kiểm bằng E2E (AUTH-E2E-14) |
| `AUTH-FE-025` | `GuestRoute` | Vai trò CANDIDATE / EMPLOYER / ADMIN | `/jobs` / `/employer/jobs` / `/user-roles` | 🚫 Guard (ProtectedRoute/GuestRoute/PermissionRoute) không được export khỏi `routes.tsx` (file kéo toàn bộ trang), dự án chưa có @testing-library → kiểm bằng E2E (AUTH-E2E-14) |
| `AUTH-FE-026` | `PermissionRoute` | Có / không có quyền; Super Admin; Admin vào `job:save` | Render / `Navigate "/"`; Super Admin luôn render trừ trang việc làm đã lưu | 🚫 Guard (ProtectedRoute/GuestRoute/PermissionRoute) không được export khỏi `routes.tsx` (file kéo toàn bộ trang), dự án chưa có @testing-library → kiểm bằng E2E (AUTH-E2E-14) |

---

## 6. End-to-End (Manual) Test Checklist

Môi trường dev (`docker compose up`), FE `http://localhost:5173`. Tài khoản seed: `admin@hr.local` (Super Admin), `user@hr.local`; tạo thêm theo từng luồng. Mailbox: Mailpit/SMTP dev đã cấu hình trong `appsettings.Development.json`.

### AUTH-E2E-01 Đăng ký Ứng viên rồi đăng nhập [BR-01, BR-02, BR-04]
- [ ] Mở `/auth/register`, chọn “Ứng viên”, nhập `uv.e2e01@example.com`, mật khẩu `Abcdefg1`, SĐT `0901234567`, họ tên.
- [ ] Thử mật khẩu `abcdefgh` → báo lỗi thiếu chữ hoa/chữ số, không gửi request.
- [ ] Đăng ký → thông báo thành công → đăng nhập bằng tài khoản vừa tạo.
- [ ] Đăng ký lại cùng email viết hoa `UV.E2E01@EXAMPLE.COM`.
- **Kỳ vọng**: lần đầu tạo tài khoản `ACTIVE`, vào `/jobs` sau đăng nhập; lần 2 báo “Email đã được sử dụng trên hệ thống” (409).

### AUTH-E2E-02 Đăng ký Nhà tuyển dụng [BR-03]
- [ ] Đăng ký NTD với tên công ty trùng một công ty đã xác minh (ví dụ “FPT Software”).
- [ ] Đăng nhập tài khoản mới, mở trang công ty.
- **Kỳ vọng**: tài khoản `PENDING_APPROVAL`; công ty mới trạng thái nháp, chưa xác minh, KHÔNG thấy tin/ứng viên của công ty có sẵn; không đăng tin được tới khi xác minh.

### AUTH-E2E-03 Đăng nhập sai và tài khoản bị khoá [BR-05, BR-06]
- [ ] Đăng nhập email không tồn tại, rồi email đúng + mật khẩu sai.
- [ ] Admin khoá tài khoản (Quản lý người dùng → bỏ “Hoạt động”), thử đăng nhập lại.
- **Kỳ vọng**: 2 lần đầu cùng thông báo “Email hoặc mật khẩu không chính xác”; sau khi khoá báo “Tài khoản đã bị khóa…” (403), mọi tab đang mở của tài khoản đó bị đưa về trang đăng nhập.

### AUTH-E2E-04 Quên mật khẩu và đặt lại [BR-09, BR-10]
- [ ] Đăng nhập tài khoản X trên 2 trình duyệt.
- [ ] Ở trình duyệt thứ 3: “Quên mật khẩu” với email X → mở mail, bấm link (< 60 phút).
- [ ] Đặt mật khẩu mới hợp lệ; thử dùng lại link lần 2.
- [ ] Gửi “Quên mật khẩu” cho email không tồn tại.
- **Kỳ vọng**: link mở trang `/auth/reset-password?token=…&email=…`; đặt lại thành công; 2 trình duyệt cũ bị đăng xuất ở thao tác kế tiếp; link dùng lại báo “không hợp lệ hoặc đã qua sử dụng”; email không tồn tại vẫn hiện cùng thông báo thành công, không có mail.

### AUTH-E2E-05 Xác thực email [BR-11]
- [ ] Tài khoản chưa xác thực → “Gửi lại email xác thực” 2 lần → dùng link của lần 1, rồi link lần 2.
- **Kỳ vọng**: link lần 1 báo không tồn tại/hết hiệu lực; link lần 2 xác thực thành công; dùng lại link lần 2 báo không tồn tại.

### AUTH-E2E-06 Đăng nhập Google [BR-12, BR-13] (kiểm thử lại BUG-AUTH-01, BUG-AUTH-02)
- [ ] Đăng nhập Google bằng tài khoản Gmail chưa có trên hệ thống → vào thẳng `/jobs`, hồ sơ có tên/ảnh Google.
- [ ] Dùng `curl` gửi `POST /api/v1/auth/google` với `id_token` hợp lệ nhưng cấp cho OAuth Client ID khác (ứng dụng thử nghiệm khác).
- [ ] Đăng ký bằng mật khẩu email `victim.e2e06@gmail.com` (không xác thực), đăng nhập giữ phiên ở trình duyệt A; sau đó chủ thật đăng nhập Google cùng email ở trình duyệt B; quay lại A; thử đăng nhập bằng mật khẩu đã đặt.
- **Kỳ vọng**: (1) thành công; (2) `401 INVALID_GOOGLE_TOKEN`; (3) B thành công, phiên A bị đăng xuất, mật khẩu cũ không còn đăng nhập được; avatar không lấy từ trường `avatarUrl` client gửi.

### AUTH-E2E-07 Tự làm mới phiên [BR-07]
- [ ] Đăng nhập, đợi access token hết hạn (hoặc sửa `exp` ngắn ở môi trường dev), thao tác tiếp ở 2 tab.
- [ ] Sao chép refresh token cũ (DevTools) sau khi đã được xoay, gửi `POST /auth/refresh` bằng Postman.
- **Kỳ vọng**: 2 tab tiếp tục làm việc không phải đăng nhập lại, chỉ 1 lần gọi `/auth/refresh`; refresh token cũ bị từ chối VÀ cả phiên bị thu hồi (2 tab bị đăng xuất) — kiểm thử lại BUG-AUTH-09.

### AUTH-E2E-08 Đăng xuất [BR-08]
- [ ] Đăng nhập trên Chrome và Edge; đăng xuất ở Chrome; dùng access token cũ (Postman) gọi `/api/v1/auth/me`.
- **Kỳ vọng**: Chrome về trang đăng nhập; token cũ nhận `401`; Edge vẫn hoạt động.

### AUTH-E2E-09 Quản lý phiên đăng nhập (Admin) [BR-16] (kiểm thử lại BUG-AUTH-07, BUG-AUTH-08, BUG-AUTH-11)
- [ ] Admin mở Quản lý người dùng → “Phiên đăng nhập” → tìm theo tên, IP, trình duyệt.
- [ ] Thu hồi 1 phiên của ứng viên; thu hồi lại cùng phiên.
- [ ] Đăng nhập tài khoản có `user:update` nhưng không phải Super Admin, thử thu hồi phiên của `admin@hr.local`.
- **Kỳ vọng**: phiên hết hạn không hiển thị; phiên hiện tại có nhãn “phiên này”; thu hồi xong ứng viên bị đăng xuất ngay; thu hồi lần 2 không đổi người/thời điểm thu hồi; tài khoản cấp thấp nhận `403`.

### AUTH-E2E-10 Đổi mật khẩu [BR-02, BR-17]
- [ ] Đăng nhập 2 thiết bị; ở thiết bị 1 vào Hồ sơ → Đổi mật khẩu: nhập sai mật khẩu cũ; mật khẩu mới thiếu ký tự đặc biệt; nhập lại không khớp; cuối cùng hợp lệ.
- **Kỳ vọng**: lỗi hiển thị đúng ô; đổi thành công thiết bị 1 vẫn đăng nhập, thiết bị 2 bị đăng xuất.

### AUTH-E2E-11 Menu theo quyền và đổi quyền thời gian thực [BR-14, BR-15]
- [ ] Đăng nhập NTD, ghi nhận menu; Admin gỡ 1 quyền của vai trò NTD (hoặc tắt menu tương ứng).
- **Kỳ vọng**: không cần đăng nhập lại, NTD thấy banner “Quyền của bạn đã được cập nhật”, menu mất mục tương ứng; menu bị tắt không hiển thị cho cả Super Admin (BUG-AUTH-06).

### AUTH-E2E-12 Rate limit đăng nhập [BR-19]
- [ ] Gửi 25 lần đăng nhập sai liên tiếp trong 1 phút từ cùng máy.
- **Kỳ vọng**: từ lần thứ 21 nhận `429`, FE hiện thông báo thử lại sau; `/auth/me`, `/auth/menus` không bị chặn.

### AUTH-E2E-13 Dò email qua thời gian phản hồi [BR-09, BR-11] (kiểm thử lại BUG-AUTH-04)
- [ ] Đo 20 lần `POST /auth/forgot-password` cho email tồn tại và 20 lần cho email không tồn tại (SMTP thật/chậm).
- **Kỳ vọng**: chênh lệch trung vị < 50 ms; tương tự cho `resend-verification`.

### AUTH-E2E-14 Chuyển hướng sau đăng nhập [FE guard]
- [ ] Chưa đăng nhập mở `/employer/applications?status=APPLIED` → đăng nhập.
- [ ] Đã đăng nhập mở `/auth/login?redirect=//evil.com`.
- **Kỳ vọng**: (1) quay lại đúng URL kèm query; (2) không rời khỏi domain, về trang mặc định theo vai trò.

---

### AUTH-E2E-15 Đăng ký nhận thư xác thực [BR-11, BUG-AUTH-15]

- [ ] Đăng ký ứng viên mới bằng email thật (SMTP đã cấu hình)
- [ ] Mở hộp thư, bấm "Xác Thực Email Ngay"
- [ ] Đăng ký thêm một tài khoản NTD, kiểm tra cũng nhận thư

**Kỳ vọng**: thư tới trong vài phút, liên kết mở trang `/auth/verify-email` và báo xác thực thành công; bấm lại lần hai báo mã không còn hiệu lực.

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `roles` | `Super Admin` (level 0), `Nhà tuyển dụng` (2), `Ứng viên` (5); 1 vai trò phụ đang bật + 1 vai trò bị tắt (`is_active = 0`) |
| `permissions` / `role_permissions` | Toàn bộ mã quyền seed; `user:view`, `user:update` cho Super Admin; `job:apply`, `notification:view` cho Ứng viên |
| `users` | Super Admin `admin@hr.local`; Ứng viên ACTIVE (mật khẩu BCrypt `Password123`); Ứng viên BLOCKED; Ứng viên `is_active = 0`; user `deleted_at` có giá trị; user chưa xác thực email có `email_verification_token`; user có `password_reset_token` (còn hạn / hết hạn / hạn NULL); NTD `PENDING_APPROVAL`; tài khoản quản trị cấp 2 có `user:update` |
| `companies` / `employers` | Công ty “FPT” VERIFIED (để kiểm tra BR-03); NTD gắn công ty + NTD chưa gắn công ty |
| `user_sessions` / `refresh_tokens` | Mỗi user hoạt động 2 phiên; 1 phiên hết hạn chưa thu hồi; 1 phiên đã thu hồi (`revoked_by` = 9) |
| `menus` | Cây 3 cấp: 1 menu gốc admin, 1 menu gốc ứng viên có 2 con, 1 menu `is_active = 0`, 1 menu con trỏ cha không tồn tại |
| `sites` | Site Id = 1 |
| Cấu hình | `Frontend:BaseUrl`; fake `IEmailService`; fake `IGoogleTokenValidator` (sau BUG-AUTH-01); `AuthLimiter` 20 req/phút |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Tất cả unit test mục 3 pass; Handler + Validator 100% line, ≥ 90% branch (riêng `GoogleLoginCommandHandler` ≥ 90% line sau khi tách `IGoogleTokenValidator`)
- [ ] Mọi endpoint mục 4 có ≥ 1 happy + 2 error path và pass
- [ ] Không còn ca 🐞 (BUG-AUTH-01 … BUG-AUTH-12 đã sửa, ca tương ứng ✅)
- [ ] Test Google chạy offline (không gọi `oauth2.googleapis.com` trong CI)
- [ ] FE test mục 5 pass; không `console.error` khi chạy luồng đăng nhập/đăng xuất
- [ ] Manual E2E mục 6 pass 100% trên Chrome + Edge
- [ ] Không log mật khẩu, token reset/verify, refresh token (kiểm tra log Serilog khi chạy E2E)
- [ ] Code review bởi ít nhất 1 dev khác; Swagger hiển thị đủ 15 endpoint
- [ ] Mục 9 đã có quyết định cho mọi câu hỏi

---

## 9. Open Questions

- [ ] **01-spec lệch code**: US-01 ghi “gửi email chào mừng”, nhưng đăng ký không gửi email nào (kể cả email xác thực — `IsEmailVerified` mặc định false và người dùng phải tự bấm “Gửi lại”). Có gửi email xác thực ngay khi đăng ký không? → **Đã xử lý một phần 2026-12-28 (BUG-AUTH-15): đăng ký nay gửi thư xác thực; email chào mừng riêng vẫn chưa có, giữ để chốt spec.**
- [ ] **01-spec US-02** dùng trạng thái `REGISTERED`, `EMAIL_VERIFIED`, `COMPANY_CREATED` không tồn tại trong code (code: user `PENDING_APPROVAL`, công ty `DRAFT`). BR-03 ghi “tạo mới hoặc liên kết” — code chỉ tạo mới vì lý do bảo mật. Cần cập nhật 01-spec.
- [ ] **US-03** ghi access token hạn 15 phút, vai trò COMPANY_OWNER/HR_MANAGER…; thực tế claim role là tên vai trò RBAC (`Ứng viên`, `Nhà tuyển dụng`…) và `RoleInCompany` không có trong token. Thống nhất lại.
- [ ] **Chính sách mật khẩu không thống nhất**: đổi mật khẩu bắt buộc ký tự đặc biệt và không giới hạn 50 ký tự; đăng ký / đặt lại / admin tạo tài khoản dùng `PasswordPolicy` (không cần ký tự đặc biệt). Chọn một chính sách (đề xuất: `ChangePasswordValidator` dùng `StrongPassword()` + rule ký tự đặc biệt nếu muốn áp cho mọi nơi). AUTH-UT-153 viết theo giới hạn 50.
- [ ] **Mã lỗi 403 bị che**: `ExceptionHandlingMiddleware` luôn trả `FORBIDDEN`, FE không phân biệt được “tài khoản bị khoá” (`AUTH_ACCOUNT_BLOCKED`) với thiếu quyền. Có trả mã gốc không? (AUTH-IT-013 hiện kỳ vọng `FORBIDDEN`.)
- [ ] **Google login khi chưa có vai trò Ứng viên** (`GoogleLoginCommand.cs:112-113`) gán vai trò ĐẦU TIÊN trong bảng (có thể là Super Admin). Đề xuất bỏ fallback, ném `ROLE_NOT_FOUND` (AUTH-UT-103).
- [ ] **Google login với email của tài khoản đã xoá mềm**: tạo tài khoản mới (vướng unique email) hay từ chối? (AUTH-UT-108)
- [ ] **FE gọi `GET /auth/public-config`** nhưng `AuthController` không có endpoint này (luôn rơi vào nhánh catch). Bỏ ở FE hay thêm ở BE?
- [ ] `RevokeSession` khi không tìm thấy trả HTTP 200 với `success=false` (BUG-AUTH-11, phát hiện thêm ngoài danh sách G2) — xác nhận chuyển sang `404`.
- [ ] Token reset/verify nên lưu dạng băm (SHA-256) — cần migration xoá token cũ đang lưu dạng rõ.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `AuthController` (13 route) và `ProfileController` (2 route) có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong `Auth/**`, `Profile/**` có unit test
- [ ] Mọi BR mục 2.1 có ít nhất 1 test (xem Phụ lục B)
- [ ] Mọi chuyển trạng thái phiên (hoạt động → hết hạn → thu hồi; xoay refresh token) có test
- [ ] Manual E2E bao phủ đăng ký, đăng nhập, Google, quên mật khẩu, quản lý phiên
- [ ] Definition of Done mục 8 đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-AUTH-01` | Cao | `Auth/Commands/GoogleLogin/GoogleLoginCommand.cs:45-74` | `new HttpClient()` gọi `tokeninfo`, chỉ đọc `email`/`email_verified`, KHÔNG kiểm tra `aud`/`iss` → id_token cấp cho ứng dụng OAuth khác (cùng email) đăng nhập được vào HR Portal | Tách `IGoogleTokenValidator` (dùng `Google.Apis.Auth GoogleJsonWebSignature.ValidateAsync` với `Audience = GoogleClientId`), kiểm `iss ∈ {accounts.google.com, https://accounts.google.com}`; handler chỉ phụ thuộc interface → test được offline (hiện 16% coverage) | `AUTH-UT-096`…`AUTH-UT-105`, `AUTH-UT-108`, `AUTH-IT-041`, `AUTH-IT-042`, `AUTH-E2E-06` | Đã sửa |
| `BUG-AUTH-02` | Cao | `GoogleLoginCommand.cs:169-185` | Kẻ gian đăng ký trước bằng email nạn nhân + mật khẩu (chưa xác thực). Nạn nhân đăng nhập Google → tài khoản được đánh dấu đã xác thực nhưng mật khẩu và phiên của kẻ gian vẫn dùng được (pre-account-takeover); avatar lấy từ `request.AvatarUrl` do client gửi | Khi `!IsEmailVerified`: đặt `PasswordHash` ngẫu nhiên mới, `RevokeAllSessionsAsync`, xoá token reset/verify; avatar chỉ lấy `verifiedAvatarUrl` | `AUTH-UT-106`, `AUTH-UT-107`, `AUTH-IT-043`, `AUTH-E2E-06` | Đã sửa |
| `BUG-AUTH-03` | Trung bình | `ResetPasswordWithTokenCommand.cs:50`, `VerifyEmailCommand.cs:30` | Token có `ExpiresAt = null` (dữ liệu cũ, nhập tay) được coi là còn hạn vĩnh viễn; token lưu dạng rõ trong DB | Thiếu hạn = không hợp lệ (`!ExpiresAt.HasValue` hoặc `ExpiresAt < UtcNow` → lỗi); lưu SHA-256 của token, so sánh hash | `AUTH-UT-067`, `AUTH-UT-071`, `AUTH-UT-082`, `AUTH-IT-032` | Đã sửa |
| `BUG-AUTH-04` | Thấp | `ForgotPasswordCommand.cs:61`, `ResendVerificationEmailCommand.cs:59` | Email tồn tại → chờ SMTP gửi mail đồng bộ (hàng trăm ms); email không tồn tại trả ngay → dò được email qua thời gian phản hồi | Đưa gửi mail vào hàng đợi (Hangfire/background), trả về ngay ở cả 2 nhánh | `AUTH-UT-059`, `AUTH-UT-090`, `AUTH-E2E-13` | Đã sửa |
| `BUG-AUTH-05` | Trung bình | `GetAuthorizedMenusQueryHandler.cs:59-66` | User không có UserPermission và UserRole; vai trò chính đã bị tắt → vẫn lấy RolePermission của `RoleId` chính → thấy menu của vai trò đã tắt | Chỉ thêm `RoleId` khi `Role.IsActive`; dùng chung `GetActiveRoleIdsAsync` | `AUTH-UT-121` | Đã sửa |
| `BUG-AUTH-06` | Thấp | `GetAuthorizedMenusQueryHandler.cs:27-31` | Menu `IsActive = false` vẫn được trả về (kể cả Super Admin) | Lọc `m.IsActive` (và `DeletedAt == null`) khi tải menu; con của menu tắt cũng ẩn | `AUTH-UT-122`, `AUTH-E2E-11` | Đã sửa |
| `BUG-AUTH-07` | Cao | `Sessions/RevokeSessionCommand.cs:18-39`, `Sessions/RevokeAllUserSessionsCommand.cs:19-50` | Tài khoản có `user:update` (không phải Super Admin, cấp thấp) thu hồi được phiên của Super Admin/người cấp cao hơn → đá admin khỏi hệ thống | Gọi `RbacChangeHelper.EnsureCanManageUserAsync` (như UpdateUser) trước khi thu hồi; ném `ForbiddenException` | `AUTH-UT-137`, `AUTH-UT-143`, `AUTH-IT-056`, `AUTH-IT-060`, `AUTH-E2E-09` | Đã sửa |
| `BUG-AUTH-08` | Thấp | `Sessions/RevokeSessionCommand.cs:28-31` | Thu hồi lại phiên đã thu hồi ghi đè `RevokedAt/RevokedBy` → mất dấu vết người thu hồi đầu tiên | Nếu `session.IsRevoked` thì trả thành công, không cập nhật | `AUTH-UT-138`, `AUTH-E2E-09` | Đã sửa |
| `BUG-AUTH-09` | Cao | `Auth/Commands/RefreshToken/RefreshTokenHandler.cs:36-39` | Refresh token đã xoay (IsRevoked) bị dùng lại chỉ nhận 401, phiên vẫn sống → kẻ đánh cắp token đầu tiên dùng không được nhưng nạn nhân/kẻ gian giữ token mới vẫn hoạt động, không phát hiện được rò rỉ | Khi token tồn tại nhưng `IsRevoked`: thu hồi phiên chứa token mới nhất của chuỗi (`UserSessions` theo UserId + RefreshToken hiện hành), thu hồi refresh token còn hạn của phiên, xoá cache; ghi log cảnh báo | `AUTH-UT-024`, `AUTH-IT-019`, `AUTH-E2E-07` | Đã sửa |
| `BUG-AUTH-10` | Trung bình | `Auth/Commands/Login/LoginHandler.cs:34-39`, `RefreshTokenHandler.cs:41`, `GetCurrentUserInfoQuery.cs:19-26` | Tài khoản xoá mềm (`DeletedAt != null`) mà `IsActive` vẫn true đăng nhập/refresh/`/auth/me` được | Lọc `u.DeletedAt == null` ở Login (trả `AUTH_INVALID_CREDENTIALS`), Refresh và GetCurrentUserInfo | `AUTH-UT-005`, `AUTH-UT-019`, `AUTH-UT-112`, `AUTH-IT-014` | Đã sửa |
| `BUG-AUTH-11` | Thấp | `HR.API/Controllers/AuthController.cs:140-148` | (Phát hiện thêm, ngoài G2) Thu hồi phiên không tồn tại: handler trả `ApiResponse.Fail("SESSION_NOT_FOUND")` nhưng controller bọc `Ok(...)` → HTTP 200 | Ném `NotFoundException("SESSION_NOT_FOUND")` hoặc controller trả `404` khi `!result.Success` | `AUTH-IT-054` | Đã sửa |
| `BUG-AUTH-12` | Thấp | `HR.API/Controllers/AuthController.cs` (`RefreshToken`, `Logout`), cấu hình `[ApiController]` trong `Program.cs` | (Phát hiện khi viết IT) Gửi body `{}` tới `/auth/refresh` hoặc `/auth/logout`: model binding của `[ApiController]` chặn trường non-nullable `RefreshToken` và trả `400` ProblemDetails (`errors.RefreshToken`), KHÔNG theo `ApiResponse` (`error.code = VALIDATION_FAILED`) như mọi lỗi validation khác → FE không đọc được `error.code` | Cấu hình `ApiBehaviorOptions.InvalidModelStateResponseFactory` trả `ApiResponse.Fail("VALIDATION_FAILED", …, details)` (hoặc khai báo `string?` để FluentValidation xử lý) | `AUTH-IT-018`, `AUTH-IT-023` | Đã sửa |
| `BUG-AUTH-13` | Thấp | `HR.Application/Profile/Validators.cs:12-18` (`ChangePasswordValidator`) | (Phát hiện khi viết UT) Đổi mật khẩu với mật khẩu mới 51+ ký tự (đủ hoa/thường/số/ký tự đặc biệt) → validator không báo lỗi, trong khi đăng ký / đặt lại mật khẩu (`PasswordPolicy`) giới hạn 50 | Thêm `.MaximumLength(50).WithMessage("Mật khẩu mới tối đa 50 ký tự.")` cho `NewPassword` (thống nhất với `PasswordPolicy`) | `AUTH-UT-153` | Đã sửa |
| `BUG-AUTH-14` | Thấp | `HR.Application/Auth/Sessions/RevokeAllUserSessionsCommand.cs:32-57` | (Phát hiện khi viết UT) Admin thu hồi mọi phiên của user: chỉ đánh dấu `UserSession` đã thu hồi, KHÔNG thu hồi `RefreshToken` của user (khác `UserSessionHelper.RevokeAllSessionsAsync`). Refresh token không gắn phiên nào (dữ liệu cũ) vẫn gọi `/auth/refresh` được và `RefreshTokenHandler` tạo phiên mới | Sau khi thu hồi phiên, thu hồi luôn refresh token còn hiệu lực của user trừ token của phiên `ExceptSessionId` (hoặc gọi lại `RevokeAllSessionsAsync`) | `AUTH-UT-144` | Đã sửa |
| `BUG-AUTH-15` | Trung bình | `Auth/Commands/RegisterCandidate/RegisterCandidateHandler.cs`, `RegisterEmployer/RegisterEmployerHandler.cs` | Đăng ký bằng email/mật khẩu không cấp mã và không gửi thư xác thực; người dùng phải tự bấm "Gửi lại email xác thực" | Cấp mã + đưa thư vào hàng đợi ngay sau khi lưu tài khoản; dùng chung `Auth/Verification/EmailVerificationMailer` với luồng gửi lại | `AUTH-UT-169`…`174`, `AUTH-IT-068`, `AUTH-IT-069`, `AUTH-E2E-15` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `AUTH-UT-007`, `AUTH-UT-033`, `AUTH-UT-034`, `AUTH-UT-045` | `AUTH-IT-003`, `AUTH-IT-006` | `AUTH-E2E-01` |
| [BR-02] | `AUTH-UT-041`, `AUTH-UT-042`, `AUTH-UT-073`, `AUTH-UT-074`, `AUTH-UT-151`…`AUTH-UT-153` | `AUTH-IT-004`, `AUTH-IT-031`, `AUTH-IT-066` | `AUTH-E2E-01`, `AUTH-E2E-10` |
| [BR-03] | `AUTH-UT-046`…`AUTH-UT-050` | `AUTH-IT-005`…`AUTH-IT-007` | `AUTH-E2E-02` |
| [BR-04] | `AUTH-UT-035`…`AUTH-UT-038` | `AUTH-IT-001`, `AUTH-IT-002` | `AUTH-E2E-01` |
| [BR-05] | `AUTH-UT-001`, `AUTH-UT-002`, `AUTH-UT-004` | `AUTH-IT-010`, `AUTH-IT-015` | `AUTH-E2E-03` |
| [BR-06] | `AUTH-UT-003`, `AUTH-UT-005`, `AUTH-UT-018`, `AUTH-UT-019`, `AUTH-UT-104`, `AUTH-UT-108`, `AUTH-UT-112` | `AUTH-IT-013`, `AUTH-IT-014` | `AUTH-E2E-03` |
| [BR-07] | `AUTH-UT-012`, `AUTH-UT-015`…`AUTH-UT-024`, `AUTH-UT-136`, `AUTH-UT-165` | `AUTH-IT-016`…`AUTH-IT-019` | `AUTH-E2E-07` |
| [BR-08] | `AUTH-UT-027`…`AUTH-UT-031` | `AUTH-IT-021`…`AUTH-IT-024`, `AUTH-IT-049` | `AUTH-E2E-08` |
| [BR-09] | `AUTH-UT-053`…`AUTH-UT-059` | `AUTH-IT-025`…`AUTH-IT-027` | `AUTH-E2E-04`, `AUTH-E2E-13` |
| [BR-10] | `AUTH-UT-061`…`AUTH-UT-071` | `AUTH-IT-028`…`AUTH-IT-032` | `AUTH-E2E-04` |
| [BR-11] | `AUTH-UT-075`…`AUTH-UT-090` | `AUTH-IT-033`…`AUTH-IT-039` | `AUTH-E2E-05`, `AUTH-E2E-13` |
| [BR-12] | `AUTH-UT-091`…`AUTH-UT-103` | `AUTH-IT-040`…`AUTH-IT-042` | `AUTH-E2E-06` |
| [BR-13] | `AUTH-UT-106`, `AUTH-UT-107` | `AUTH-IT-043` | `AUTH-E2E-06` |
| [BR-14] | `AUTH-UT-006`, `AUTH-UT-010`, `AUTH-UT-025`, `AUTH-UT-110`, `AUTH-UT-167`, `AUTH-UT-168` | `AUTH-IT-008`, `AUTH-IT-009`, `AUTH-IT-020`, `AUTH-IT-048` | `AUTH-E2E-11` |
| [BR-15] | `AUTH-UT-113`…`AUTH-UT-125` | `AUTH-IT-044`…`AUTH-IT-046` | `AUTH-E2E-11` |
| [BR-16] | `AUTH-UT-030`, `AUTH-UT-126`…`AUTH-UT-144`, `AUTH-UT-163`, `AUTH-UT-164` | `AUTH-IT-050`…`AUTH-IT-060` | `AUTH-E2E-09` |
| [BR-17] | `AUTH-UT-145`…`AUTH-UT-150`, `AUTH-UT-166` | `AUTH-IT-064`…`AUTH-IT-067` | `AUTH-E2E-10` |
| [BR-18] | `AUTH-UT-155`…`AUTH-UT-162` | `AUTH-IT-061`…`AUTH-IT-063` | — |
| [BR-19] | — | `AUTH-IT-012` | `AUTH-E2E-12` |
