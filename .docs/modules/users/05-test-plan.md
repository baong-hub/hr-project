# 05 — Test Plan: Quản lý tài khoản người dùng (Users)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Quản lý tài khoản: danh sách / chi tiết, tạo, sửa (kể cả khoá/mở và đổi vai trò), xoá mềm, admin đặt lại mật khẩu, ảnh đại diện, quyền gán trực tiếp, xuất dữ liệu cá nhân và ẩn danh hoá theo NĐ 13/2023. Kỳ vọng luôn ghi theo hành vi ĐÚNG; khi hoàn thành chỉ đổi cột TT.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có 01–04 cho module này; **test plan này là nguồn đặc tả hành vi** (BR tự định nghĩa ở mục 2.1 từ code).
> **Phạm vi code**:
> - `backend/src/HR.Application/Users/**` (`CommandHandlers.cs`: CreateUser, UpdateUser, DeleteUser, ResetPassword, UploadUserAvatar, AssignUserDirectPermissions; `QueryHandlers.cs`: GetUsers, GetUserById, GetUserDirectPermissions; `Validators.cs`; `Commands/UserPrivacyCommands.cs`: ExportUserData, AnonymizeUser), `Common/Helpers/AvatarImageProcessor.cs`
> - `backend/src/HR.API/Controllers/UsersController.cs` (14 endpoint; các endpoint `/users/{id}/roles`, `/permissions-summary` dùng handler của `UserRoles/**` — unit test nằm ở `rbac_permissions/05-test-plan.md`, integration test ghi ở đây)
> - FE: `frontend/src/app/core/services/user.service.ts`, `frontend/src/app/features/user-management/services/user.service.ts`, `frontend/src/app/features/user-management/services/userSession.service.ts`, trang `features/user-management/pages/UserManagementPage`
> - Ngoài phạm vi: phân cấp vai trò / `RbacChangeHelper` / `CurrentUserService` → `rbac_permissions`; phiên đăng nhập (`/auth/sessions`) → `authentication`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `USER` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Handler, Validator trong `Users/**` | xUnit + FluentAssertions + NSubstitute, EF Core InMemory qua `RbacTestBase` | ✅ |
| Integration (BE) | 14 endpoint `UsersController`: HTTP → DB | xUnit + `HrApiFactory` + Testcontainers MySQL | ✅ |
| Unit (FE) | `user.service` (core + feature), `userSession.service` | Vitest | ✅ |
| E2E | Trang Quản lý người dùng, quyền riêng tư | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch**. Nhánh “không chọn vai trò → vai trò mặc định” của `CreateUserCommandHandler` không đạt được qua HTTP (validator bắt buộc `RoleIds`) nhưng vẫn phải có unit test.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400/409).
- Mock chuẩn: `IApplicationDbContext` (InMemory), `IPasswordHasher`, `ICurrentUserService` (IsSuperAdmin, MinRoleLevel, GetDataScope, SiteId, AllowedSites), `ISessionValidationService`, `IRealtimeUserNotifier`, `IWebHostEnvironmentAccessor` (thư mục tạm). Sau sửa BUG-USER-02: `IStorageService`/`IFileSystem` để kiểm tra xoá file.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Tên đăng nhập duy nhất (`USER_EXISTS`); email duy nhất khi tạo và khi sửa (trừ chính mình) (`EMAIL_EXISTS`) | `Users/CommandHandlers.cs:15-19`, `:144-145` |
| [BR-02] | Mật khẩu (tạo / admin đặt lại) theo `PasswordPolicy.StrongPassword` (8–50, hoa, thường, số); chỉ lưu BCrypt hash, không lưu bản mã hoá 2 chiều | `Users/Validators.cs:9-35`, `CommandHandlers.cs:54`, `:109` |
| [BR-03] | Chống leo thang đặc quyền: chỉ Super Admin tạo / đổi `AccountType.Admin`; không gán vai trò cấp cao hơn cấp mình; không thao tác (sửa, khoá, xoá, đặt lại mật khẩu, đổi ảnh) tài khoản của người cấp cao hơn | `CommandHandlers.cs:23-37`, `:125-142`; phát hiện thêm ngoài G2 (BUG-USER-03, BUG-USER-04) |
| [BR-04] | Tài khoản phải có ≥ 1 vai trò (validator); nếu handler nhận danh sách rỗng → vai trò ĐANG BẬT có cấp lớn nhất (ít quyền nhất); không có vai trò nào → `ROLE_NOT_CONFIGURED` | `Validators.cs:13,24`, `CommandHandlers.cs:39-49` |
| [BR-05] | Vai trò chính (`users.role_id`) = vai trò cấp cao nhất trong danh sách; khi đổi vai trò mà vai trò chính bị gỡ thì chuyển sang vai trò cao nhất còn lại; quyền kế thừa chỉ từ vai trò đang bật | `CommandHandlers.cs:62`, `:88-105`, `:193-195` |
| [BR-06] | Chi nhánh truy cập = danh sách gửi lên, rỗng → chỉ site chính; sửa = xoá hết rồi thêm lại | `CommandHandlers.cs:68-80`, `:157-172` |
| [BR-07] | Khoá tài khoản (`IsActive=false`) hoặc xoá (xoá mềm = `IsActive=false`) → thu hồi mọi phiên + refresh token, ghi `RevokedBy` = người thao tác | `CommandHandlers.cs:153-155`, `:224-226` |
| [BR-08] | Admin đặt lại mật khẩu → băm mật khẩu mới, thu hồi mọi phiên của tài khoản | `CommandHandlers.cs:238-241` |
| [BR-09] | Đổi vai trò qua UpdateUser: ghi `RoleChangeLog` USER_ASSIGNED / USER_REVOKED, đồng bộ `user_permissions` (giữ quyền IsCustom), tăng `PermissionsVersion`, báo realtime; gửi lại đúng bộ vai trò cũ → không log, không đồng bộ | `CommandHandlers.cs:174-212` |
| [BR-10] | Danh sách: phạm vi dữ liệu theo `user-role:view` (fallback `user:view` khi OWN); ALL thấy mọi site (lọc `siteId` tuỳ chọn); SITE chỉ site được phép; tìm theo username/họ tên/email (không phân biệt hoa thường) / SĐT; page ≥ 1, pageSize 1–200 (mặc định 20); mới nhất trước | `QueryHandlers.cs:10-83` |
| [BR-11] | Ảnh đại diện: file ≤ 5 MB, phải là ảnh hợp lệ, cắt vuông giữa 300×300, luôn lưu PNG tại `/uploads/avatars/{userId}/avatar_{timestamp}.png` | `UsersController.cs:64-75`, `CommandHandlers.cs:245-270` |
| [BR-12] | Quyền gán trực tiếp chỉ Super Admin; thay toàn bộ quyền của tài khoản, đánh dấu `IsCustom = true` | `CommandHandlers.cs:272-303` |
| [BR-13] | Xuất dữ liệu cá nhân (NĐ 13/2023): chỉ chính chủ; gồm thông tin liên hệ, hồ sơ ứng viên (học vấn, kinh nghiệm, kỹ năng), đơn ứng tuyển CHƯA xoá, việc đã lưu, ghi chú pháp lý; tài khoản đã xoá → không có dữ liệu | `Commands/UserPrivacyCommands.cs:30-114` |
| [BR-14] | Ẩn danh hoá: thay mọi định danh (họ tên, username, email ngẫu nhiên duy nhất, SĐT, địa chỉ, avatar, GoogleId, token xác thực/đặt lại), hồ sơ ứng viên PRIVATE + xoá trường cá nhân, thu hồi refresh token, xoá phiên + cache phiên, `IsActive=false`, `DeletedAt`; xoá file đã upload (CV, avatar) khỏi đĩa | `UserPrivacyCommands.cs:116-179`, G2 |

### 2.2 Độ phủ hiện tại (2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `CreateUserCommandHandler`, `CreateUserValidator` | 100% | |
| `UpdateUserCommandHandler` | 98.6% | còn 1 dòng chưa phủ (xem báo cáo HTML coverlet); các ca ⏳ ở mục 3.2 bổ sung nhánh thiếu |
| `UpdateUserValidator`, `ResetPasswordValidator`, `DeleteUserCommandHandler`, `ResetPasswordCommandHandler`, `UploadUserAvatarCommandHandler`, `AssignUserDirectPermissionsCommandHandler` | 100% | |
| `GetUsersQueryHandler`, `GetUserByIdQueryHandler`, `GetUserDirectPermissionsQueryHandler` | 100% | |
| `ExportUserDataHandler` / `AnonymizeUserHandler` | 100% / 100% (chỉ unit, `report5u`) | Báo cáo unit+integration cũ ghi 85.5% / 80.3% do khác bản build — tin số unit |
| `UserDetailDto` / `UserListItemDto` | 38.8% / 43.7% | DTO, thuộc tính SIP không dùng |
| `UsersController` | 10.3% | chỉ `GET /users` có integration (ma trận phân quyền) + `PUT /users/{id}/roles` (RoleChange) |

Khoảng trống chính: integration cho 12/14 endpoint, kiểm tra phân cấp ở Delete/ResetPassword/UploadAvatar, xoá file khi ẩn danh hoá, FE service chưa có spec.

---

## 3. Unit Tests (Backend)

Thư mục: `backend/tests/HR.UnitTests/Users/` (kế thừa `HR.UnitTests/UserRoles/RbacTestBase.cs`). Đường dẫn trong cột TT tính từ `backend/tests/`.

### 3.1 `CreateUserCommandHandler`

**File**: `HR.UnitTests/Users/UserCommandHandlersTests.cs`, `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IPasswordHasher`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-001` | `Create_TrungTenDangNhap_NemConflict` | Username đã có | `ConflictException` `USER_EXISTS`; không thêm user | [BR-01] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_TrungTenDangNhap_NemConflict` |
| `USER-UT-002` | `Create_TrungEmail_NemConflict` | Email đã có | `EMAIL_EXISTS` | [BR-01] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_TrungEmail_NemConflict` |
| `USER-UT-003` | `Create_VaiTroKhongTonTai_NemNotFoundVaKhongTaoTaiKhoan` | RoleIds chứa id không có | `NotFoundException` `ROLE_NOT_FOUND`; không tạo user | [BR-04] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_VaiTroKhongTonTai_NemNotFoundVaKhongTaoTaiKhoan` |
| `USER-UT-004` | `Create_ChuaCauHinhVaiTroNaoDangHoatDong_NemConflict` | RoleIds rỗng, mọi vai trò tắt | `ConflictException` `ROLE_NOT_CONFIGURED` | [BR-04] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_ChuaCauHinhVaiTroNaoDangHoatDong_NemConflict` |
| `USER-UT-005` | `CreateUser_KhongChonVaiTro_NhanVaiTroItQuyenNhat` | RoleIds null | Vai trò đang bật có `Level` lớn nhất (cùng cấp → Id nhỏ hơn) | [BR-04] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::CreateUser_KhongChonVaiTro_NhanVaiTroItQuyenNhat` |
| `USER-UT-006` | `Create_NhieuVaiTro_LuuMatKhauBamVaiTroChinhCaoNhatVaHopQuyen` | 2 vai trò khác cấp, trùng 1 quyền với DataScope khác nhau | Hash (không lưu mật khẩu rõ); `RoleId` = vai trò cấp nhỏ nhất; UserRole đủ; UserPermission gộp theo quyền, DataScope rộng nhất | [BR-02] [BR-05] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_NhieuVaiTro_LuuMatKhauBamVaiTroChinhCaoNhatVaHopQuyen` |
| `USER-UT-007` | `Create_KhongChonChiNhanh_MacDinhDuocVaoChiNhanhChinh` | `AccessibleSiteIds` rỗng | 1 `UserSite` = `SiteId` | [BR-06] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_KhongChonChiNhanh_MacDinhDuocVaoChiNhanhChinh` |
| `USER-UT-008` | `Create_NhieuChiNhanh_TaoDuUserSite` | `AccessibleSiteIds = [1,2,3]` | 3 `UserSite` | [BR-06] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_NhieuChiNhanh_TaoDuUserSite` |
| `USER-UT-009` | `Create_VaiTroDaTat_KhongCapQuyenCuaVaiTroDo` | Gán vai trò đang tắt | Có UserRole nhưng không có UserPermission của vai trò đó | [BR-05] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_VaiTroDaTat_KhongCapQuyenCuaVaiTroDo` |
| `USER-UT-010` | `CreateUser_KhongPhaiSuperAdminTaoTaiKhoanAdmin_NemForbidden` | `IsSuperAdmin=false`, `AccountType.Admin` | `ForbiddenException` `ACCOUNT_TYPE_FORBIDDEN` | [BR-03] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::CreateUser_KhongPhaiSuperAdminTaoTaiKhoanAdmin_NemForbidden` |
| `USER-UT-011` | `CreateUser_KhongPhaiSuperAdminGanVaiTroCapCao_NemForbidden` | MinRoleLevel 2, gán vai trò cấp 0 | `ROLE_LEVEL_INVALID` | [BR-03] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::CreateUser_KhongPhaiSuperAdminGanVaiTroCapCao_NemForbidden` |
| `USER-UT-012` | `Create_SuperAdminTaoTaiKhoanAdmin_DuocPhep` | Super Admin tạo Admin + vai trò cấp 0 | Thành công | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_SuperAdminTaoTaiKhoanAdmin_DuocPhep` |
| `USER-UT-013` | `Create_GanVaiTroCungCapVoiMinh_DuocPhep` | MinRoleLevel 2, gán vai trò cấp 2 | Thành công (biên: chỉ chặn cấp NHỎ hơn) | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_GanVaiTroCungCapVoiMinh_DuocPhep` |
| `USER-UT-014` | `Create_EmailNull_LuuChuoiRong` | `Email = null` (bỏ qua validator) | `Email = ""`, không kiểm tra trùng | [BR-01] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Create_EmailNull_LuuChuoiRong` |

### 3.2 `UpdateUserCommandHandler`

**File**: `HR.UnitTests/Users/UserCommandHandlersTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `ISessionValidationService`, `IRealtimeUserNotifier`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-015` | `Update_TaiKhoanKhongTonTai_NemNotFound` | Id không có | `NotFoundException` `USER_NOT_FOUND` | — | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_TaiKhoanKhongTonTai_NemNotFound` |
| `USER-UT-016` | `Update_KhongPhaiSuperAdminDoiLoaiTaiKhoan_NemForbidden` | Đổi `User` → `Admin` | `ACCOUNT_TYPE_FORBIDDEN` | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_KhongPhaiSuperAdminDoiLoaiTaiKhoan_NemForbidden` |
| `USER-UT-017` | `Update_KhongPhaiSuperAdminSuaNguoiCapCaoHon_NemForbidden` | Người sửa cấp 2, đích cấp 0 | `ROLE_LEVEL_INVALID`; dữ liệu không đổi | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_KhongPhaiSuperAdminSuaNguoiCapCaoHon_NemForbidden` |
| `USER-UT-018` | `Update_KhongPhaiSuperAdminGanVaiTroCapCaoHon_NemForbidden` | Gán vai trò cấp 0 | `ROLE_LEVEL_INVALID` | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_KhongPhaiSuperAdminGanVaiTroCapCaoHon_NemForbidden` |
| `USER-UT-019` | `Update_EmailDaThuocNguoiKhac_NemConflict` | Email của user khác | `EMAIL_EXISTS` | [BR-01] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_EmailDaThuocNguoiKhac_NemConflict` |
| `USER-UT-020` | `Update_GiuNguyenEmailCuaChinhMinh_KhongBaoTrung` | Email không đổi | Thành công | [BR-01] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_GiuNguyenEmailCuaChinhMinh_KhongBaoTrung` |
| `USER-UT-021` | `Update_VaiTroMoiKhongTonTai_NemNotFound` | RoleIds có id lạ | `ROLE_NOT_FOUND`; không lưu | [BR-05] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_VaiTroMoiKhongTonTai_NemNotFound` |
| `USER-UT-022` | `Update_ThongTinCoBan_CapNhatVaThayChiNhanh` | Đổi họ tên, SĐT, địa chỉ, site, 2 chi nhánh | Lưu đúng; UserSite cũ bị thay | [BR-06] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_ThongTinCoBan_CapNhatVaThayChiNhanh` |
| `USER-UT-023` | `Update_KhongGuiChiNhanh_MacDinhChiNhanhChinh` | `AccessibleSiteIds` rỗng | 1 UserSite = SiteId | [BR-06] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_KhongGuiChiNhanh_MacDinhChiNhanhChinh` |
| `USER-UT-024` | `Update_EmailNull_GiuEmailCu` | `Email = null` | Email giữ nguyên | — | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_EmailNull_GiuEmailCu` |
| `USER-UT-025` | `Update_KhoaTaiKhoan_ThuHoiMoiPhienDangNhap` | `IsActive=false` | Mọi phiên + refresh token thu hồi, `RevokedBy` = người sửa, xoá cache | [BR-07] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_KhoaTaiKhoan_ThuHoiMoiPhienDangNhap` |
| `USER-UT-026` | `Update_MoKhoaTaiKhoan_KhongThuHoiPhien` | `IsActive` false → true | Không gọi thu hồi, phiên giữ nguyên | [BR-07] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_MoKhoaTaiKhoan_KhongThuHoiPhien` |
| `USER-UT-027` | `Update_DoiVaiTro_DoiVaiTroChinhGhiAuditLogVaDongBoQuyen` | Gỡ vai trò chính, thêm vai trò mới | `RoleId` chuyển; log USER_ASSIGNED + USER_REVOKED; UserPermission dựng lại; `PermissionsVersion+1`; notify realtime | [BR-05] [BR-09] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_DoiVaiTro_DoiVaiTroChinhGhiAuditLogVaDongBoQuyen` |
| `USER-UT-028` | `Update_GuiLaiDungVaiTroCu_KhongGhiLogKhongDongBoQuyen` | Cùng bộ vai trò | Không log, không bump, không notify | [BR-09] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_GuiLaiDungVaiTroCu_KhongGhiLogKhongDongBoQuyen` |
| `USER-UT-029` | `Update_KhongGuiVaiTro_GiuNguyenVaiTro` | `RoleIds = null` (bỏ qua validator) | UserRoles không đổi | [BR-09] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_KhongGuiVaiTro_GiuNguyenVaiTro` |
| `USER-UT-030` | `Update_SuperAdminDoiLoaiTaiKhoanVaSuaNguoiCapCao_DuocPhep` | `IsSuperAdmin=true` | Thành công | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Update_SuperAdminDoiLoaiTaiKhoanVaSuaNguoiCapCao_DuocPhep` |

### 3.3 `DeleteUserCommandHandler`

**File**: `HR.UnitTests/Users/UserCommandHandlersTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-031` | `Delete_TaiKhoanKhongTonTai_NemNotFound` | Id lạ | `USER_NOT_FOUND` | — | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Delete_TaiKhoanKhongTonTai_NemNotFound` |
| `USER-UT-032` | `Delete_XoaMem_KhoaTaiKhoanVaThuHoiPhien` | Tài khoản có phiên | `IsActive=false` (không xoá vật lý); phiên + token thu hồi | [BR-07] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Delete_XoaMem_KhoaTaiKhoanVaThuHoiPhien` |
| `USER-UT-033` | `Delete_NguoiCapThapXoaNguoiCapCao_NemForbidden` | Người thao tác cấp 2 (không Super Admin), đích Super Admin | `ForbiddenException` `ROLE_LEVEL_INVALID`; đích vẫn `IsActive=true`, phiên không bị thu hồi | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Delete_NguoiCapThapXoaNguoiCapCao_NemForbidden` |
| `USER-UT-034` | `Delete_TuXoaChinhMinh_NemBadRequest` | `Id == CurrentUser.UserId` | Từ chối (đề xuất `BadRequestException` `CANNOT_DELETE_SELF`) — theo quyết định mục 9 | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::Delete_TuXoaChinhMinh_NemBadRequest` |

### 3.4 `ResetPasswordCommandHandler` (admin đặt lại mật khẩu)

**File**: `HR.UnitTests/Users/UserCommandHandlersTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IPasswordHasher`, `ICurrentUserService`, `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-035` | `ResetPassword_TaiKhoanKhongTonTai_NemNotFound` | Id lạ | `USER_NOT_FOUND` | — | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::ResetPassword_TaiKhoanKhongTonTai_NemNotFound` |
| `USER-UT-036` | `ResetPassword_DoiMatKhauBamVaBuocDangNhapLai` | Tài khoản có 2 phiên | Hash mới; mọi phiên + refresh token thu hồi | [BR-08] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::ResetPassword_DoiMatKhauBamVaBuocDangNhapLai` |
| `USER-UT-037` | `ResetPassword_NguoiCapThapDatLaiMatKhauNguoiCapCao_NemForbidden` | Người thao tác cấp 2 có `user:update`, đích Super Admin | `ForbiddenException` `ROLE_LEVEL_INVALID`; hash và phiên của đích không đổi | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::ResetPassword_NguoiCapThapDatLaiMatKhauNguoiCapCao_NemForbidden` |

### 3.5 `UploadUserAvatarCommandHandler`

**File**: `HR.UnitTests/Users/UserCommandHandlersTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `IWebHostEnvironmentAccessor` (WebRootPath = thư mục tạm)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-038` | `UploadAvatar_TaiKhoanKhongTonTai_NemNotFound` | Id lạ | `USER_NOT_FOUND`; không tạo file | — | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::UploadAvatar_TaiKhoanKhongTonTai_NemNotFound` |
| `USER-UT-039` | `UploadAvatar_FileKhongPhaiAnh_NemInvalidImage` | Stream văn bản đổi đuôi `.png` | `BadRequestException` `INVALID_IMAGE`; `AvatarUrl` không đổi | [BR-11] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::UploadAvatar_FileKhongPhaiAnh_NemInvalidImage` |
| `USER-UT-040` | `UploadAvatar_AnhHopLe_CatVuong300LuuPngVaCapNhatUrl` | Ảnh JPEG 600×400 tên `x.exe` | File PNG 300×300 trong `uploads/avatars/{id}/`; `AvatarUrl` = `/uploads/avatars/{id}/avatar_*.png` | [BR-11] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::UploadAvatar_AnhHopLe_CatVuong300LuuPngVaCapNhatUrl` |
| `USER-UT-041` | `UploadAvatar_NguoiCapThapDoiAnhNguoiCapCao_NemForbidden` | Người thao tác cấp 2, đích Super Admin | `ForbiddenException`; không ghi file | [BR-03] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::UploadAvatar_NguoiCapThapDoiAnhNguoiCapCao_NemForbidden` |
| `USER-UT-042` | `UploadAvatar_DoiAnhLanHai_XoaAnhCu` | Đã có avatar cũ trên đĩa | File cũ bị xoá, chỉ còn file mới (tránh rác) — theo quyết định mục 9 | [BR-11] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::UploadAvatar_DoiAnhLanHai_XoaAnhCu` |

### 3.6 `AssignUserDirectPermissionsCommandHandler`

**File**: `HR.UnitTests/Users/UserCommandHandlersTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-043` | `DirectPermissions_KhongPhaiSuperAdmin_NemForbidden` | `IsSuperAdmin=false` | `ForbiddenException` `PERMISSION_ASSIGN_FORBIDDEN` | [BR-12] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::DirectPermissions_KhongPhaiSuperAdmin_NemForbidden` |
| `USER-UT-044` | `DirectPermissions_TaiKhoanKhongTonTai_NemNotFound` | Id lạ | `USER_NOT_FOUND` | [BR-12] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::DirectPermissions_TaiKhoanKhongTonTai_NemNotFound` |
| `USER-UT-045` | `DirectPermissions_ThayToanBoQuyenCuBangQuyenGanRieng` | Có quyền kế thừa + quyền riêng | Chỉ còn quyền trong request, tất cả `IsCustom=true` | [BR-12] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::DirectPermissions_ThayToanBoQuyenCuBangQuyenGanRieng` |
| `USER-UT-046` | `DirectPermissions_DanhSachRong_XoaHetQuyenGanRieng` | `Permissions = []` | Không còn UserPermission nào của tài khoản | [BR-12] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::DirectPermissions_DanhSachRong_XoaHetQuyenGanRieng` |
| `USER-UT-047` | `DirectPermissions_QuyenKhongTonTai_NemNotFound` | PermissionId lạ | `NotFoundException` `PERMISSION_NOT_FOUND` (như AssignRolePermissions); không lưu | [BR-12] | ✅ `HR.UnitTests/Users/UserCommandHandlersTests.cs::DirectPermissions_QuyenKhongTonTai_NemNotFound` |

### 3.7 `GetUsersQueryHandler`

**File**: `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService` (GetDataScope, SiteId, AllowedSites)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-048` | `GetUsers_PhamViAll_ThayTatCaMoiNhatTruocKemVaiTro` | Scope ALL | Mọi user, `CreatedAt` giảm dần, có `Roles`, `RoleIds`, `SiteName` | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_PhamViAll_ThayTatCaMoiNhatTruocKemVaiTro` |
| `USER-UT-049` | `GetUsers_PhamViAllLocTheoChiNhanh` | ALL + `SiteId=2` | Chỉ site 2 | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_PhamViAllLocTheoChiNhanh` |
| `USER-UT-050` | `GetUsers_TimKiemNhieuTruong` | [Theory] username (hoa thường), họ tên, email, SĐT | Đúng user | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_TimKiemNhieuTruong` |
| `USER-UT-051` | `GetUsers_PhamViSite_ChiThayChiNhanhCuaMinh` | SITE, site hiện tại được phép | Chỉ site hiện tại | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_PhamViSite_ChiThayChiNhanhCuaMinh` |
| `USER-UT-052` | `GetUsers_PhamViSiteXemChiNhanhKhongDuocPhep_KhongThayGi` | SITE, `SiteId` không thuộc AllowedSites | Rỗng, `Total = 0` | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_PhamViSiteXemChiNhanhKhongDuocPhep_KhongThayGi` |
| `USER-UT-053` | `GetUsers_PhamViSiteKhongXacDinhChiNhanh_DungDanhSachChiNhanhDuocPhep` | SITE, SiteId = 0 | User thuộc AllowedSites | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_PhamViSiteKhongXacDinhChiNhanh_DungDanhSachChiNhanhDuocPhep` |
| `USER-UT-054` | `GetUsers_QuyenUserRoleChiOwn_DungPhamViCuaQuyenUserView` | `user-role:view` = OWN, `user:view` = SITE | Áp phạm vi SITE | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_QuyenUserRoleChiOwn_DungPhamViCuaQuyenUserView` |
| `USER-UT-055` | `GetUsers_ThamSoPhanTrangKhongHopLe_DuocChuanHoa` | [Theory] (0,0)→(1,20); (-5,5000)→(1,200); (2,2)→(2,2) | `Meta.Page/PageSize` chuẩn hoá, không lỗi | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_ThamSoPhanTrangKhongHopLe_DuocChuanHoa` |
| `USER-UT-056` | `GetUsers_PhamViOwnCaHaiQuyen_ChiThayChinhMinh` | Cả `user-role:view` và `user:view` đều OWN | Chỉ tài khoản của chính mình (hiện rơi vào nhánh ALL — xem mục 9) | [BR-10] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_PhamViOwnCaHaiQuyen_ChiThayChinhMinh` |
| `USER-UT-057` | `GetUsers_KhongTraVeTaiKhoanDaAnDanh` | Có user `DeletedAt != null` | Không xuất hiện trong danh sách (hoặc có cờ) — theo quyết định mục 9 | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetUsers_KhongTraVeTaiKhoanDaAnDanh` |

### 3.8 `GetUserByIdQueryHandler`, `GetUserDirectPermissionsQueryHandler`

**File**: `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-058` | `GetById_KhongTonTai_TraVeNull` | Id lạ | `null` | — | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetById_KhongTonTai_TraVeNull` |
| `USER-UT-059` | `GetById_TraVeChiTietChiNhanhVaVaiTro` | User 2 chi nhánh, 2 vai trò | `AccessibleSiteIds`, `RoleIds`, `SiteName`; `SipPassword = null` | — | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetById_TraVeChiTietChiNhanhVaVaiTro` |
| `USER-UT-060` | `GetById_KhongTraVeMatKhauHayToken` | User có PasswordHash, token reset | DTO không có trường nào chứa hash/token | [BR-02] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetById_KhongTraVeMatKhauHayToken` |
| `USER-UT-061` | `GetDirectPermissions_ChiTraQuyenCuaTaiKhoanDo` | 2 user có quyền | Chỉ quyền của user được hỏi, `DataScope` dạng chuỗi | [BR-12] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::GetDirectPermissions_ChiTraQuyenCuaTaiKhoanDo` |

### 3.9 `ExportUserDataHandler`

**File**: `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-062` | `Export_TaiKhoanKhongTonTai_TraVeNull` | Id lạ | `null` | [BR-13] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Export_TaiKhoanKhongTonTai_TraVeNull` |
| `USER-UT-063` | `Export_UngVien_GomHoSoDonUngTuyenChuaXoaVaViecDaLuu` | Ứng viên có học vấn, kinh nghiệm, kỹ năng, 2 đơn (1 đã xoá), 1 việc đã lưu | Hồ sơ đủ; chỉ đơn chưa xoá (mới nhất trước); việc đã lưu; `Phone`, `Address`, `LegalNotice`, `ExportedAt` ISO | [BR-13] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Export_UngVien_GomHoSoDonUngTuyenChuaXoaVaViecDaLuu` |
| `USER-UT-064` | `Export_TaiKhoanKhongPhaiUngVien_KhongCoHoSo` | NTD | `CandidateProfile = null`, danh sách rỗng | [BR-13] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Export_TaiKhoanKhongPhaiUngVien_KhongCoHoSo` |
| `USER-UT-065` | `Anonymize_SauKhiAnDanh_KhongConXuatDuocDuLieu` | Ẩn danh xong gọi xuất | `null` | [BR-13] [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_SauKhiAnDanh_KhongConXuatDuocDuLieu` |

### 3.10 `AnonymizeUserHandler`

**File**: `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`; sau sửa BUG-USER-02/05: `IStorageService` (hoặc `IWebHostEnvironmentAccessor` + thư mục tạm), `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-066` | `Anonymize_TaiKhoanKhongTonTai_TraVeFalse` | Id lạ | `false` | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_TaiKhoanKhongTonTai_TraVeFalse` |
| `USER-UT-067` | `Anonymize_XoaThongTinDinhDanhThuHoiTokenVaXoaPhien` | Ứng viên đủ dữ liệu, 2 refresh token, 2 phiên | Họ tên `Ẩn danh #{id}`, hồ sơ PRIVATE + xoá trường cá nhân, token thu hồi, phiên bị xoá, `IsActive=false`, `DeletedAt` | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_XoaThongTinDinhDanhThuHoiTokenVaXoaPhien` |
| `USER-UT-068` | `Anonymize_KhongConGiaTriCaNhanGocNaoTrongTaiKhoan` | Username/Email/Phone/Address/GoogleId/token có giá trị gốc | Không trường nào còn chứa giá trị gốc | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_KhongConGiaTriCaNhanGocNaoTrongTaiKhoan` |
| `USER-UT-069` | `Anonymize_HaiLanAnDanh_UsernameVaEmailVanDuyNhat` | Ẩn danh 2 tài khoản | Username/Email khác nhau, dạng `deleted_{id}_xxxxxx`, `anonymized_{id}_xxxxxx@deleted.local` | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_HaiLanAnDanh_UsernameVaEmailVanDuyNhat` |
| `USER-UT-070` | `Anonymize_XoaFileCvVaAnhDaiDienKhoiDia` | Ứng viên có 2 file CV + avatar trên đĩa (thư mục tạm) | Các file bị xoá; bản ghi CV không còn đường dẫn tới file; xoá lỗi 1 file không làm hỏng giao dịch (ghi log) | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_XoaFileCvVaAnhDaiDienKhoiDia` |
| `USER-UT-071` | `Anonymize_XoaCachePhienDeAccessTokenBiTuChoiNgay` | 2 phiên đang hoạt động | `InvalidateSessionCache` được gọi cho từng SessionId | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_XoaCachePhienDeAccessTokenBiTuChoiNgay` |
| `USER-UT-072` | `Anonymize_TaiKhoanKhongPhaiUngVien_VanAnDanhUser` | NTD (không Candidate) | Trường user được ẩn danh, không lỗi | [BR-14] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::Anonymize_TaiKhoanKhongPhaiUngVien_VanAnDanhUser` |

### 3.11 Validators (`CreateUserValidator`, `UpdateUserValidator`, `ResetPasswordValidator`)

**File**: `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `USER-UT-073` | `CreateValidator_DuLieuHopLe_KhongCoLoi` | Hợp lệ | Không lỗi | — | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::CreateValidator_DuLieuHopLe_KhongCoLoi` |
| `USER-UT-074` | `CreateValidator_TenDangNhapQuaNgan_BaoLoi` | [Theory] `"ab"`, `""` | Lỗi `Username` | — | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::CreateValidator_TenDangNhapQuaNgan_BaoLoi` |
| `USER-UT-075` | `CreateValidator_MatKhauYeu_BaoLoi` | [Theory] < 8; thiếu hoa; thiếu thường; thiếu số | Lỗi `Password` | [BR-02] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::CreateValidator_MatKhauYeu_BaoLoi` |
| `USER-UT-076` | `CreateValidator_EmailKhongHopLe_BaoLoi` | [Theory] null; `khong-phai-email` | Lỗi `Email` | — | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::CreateValidator_EmailKhongHopLe_BaoLoi` |
| `USER-UT-077` | `CreateValidator_KhongChonVaiTro_BaoLoi` | RoleIds rỗng | `Vui lòng chọn ít nhất một vai trò` | [BR-04] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::CreateValidator_KhongChonVaiTro_BaoLoi` |
| `USER-UT-078` | `CreateValidator_BienDoDai_TenDangNhap3KyTuMatKhau8Va50KyTuHopLe` | Username 3 ký tự; mật khẩu 8 và 50 ký tự đủ loại; mật khẩu 51 ký tự | 3 ca đầu hợp lệ; 51 ký tự lỗi | [BR-02] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::CreateValidator_BienDoDai_TenDangNhap3KyTuMatKhau8Va50KyTuHopLe` |
| `USER-UT-079` | `UpdateValidator_IdEmailVaVaiTroKhongHopLe_BaoDuBaLoi` | Id 0, email sai, RoleIds rỗng | 3 lỗi | — | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::UpdateValidator_IdEmailVaVaiTroKhongHopLe_BaoDuBaLoi` |
| `USER-UT-080` | `ResetPasswordValidator_KiemTraIdVaDoManhMatKhau` | Id 0 / mật khẩu yếu / hợp lệ | Lỗi đúng trường; hợp lệ không lỗi | [BR-02] | ✅ `HR.UnitTests/Users/UserQueriesAndPrivacyTests.cs::ResetPasswordValidator_KiemTraIdVaDoManhMatKhau` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL 8), seed vai trò `Super Admin` (0), `Nhà tuyển dụng` (2), `Ứng viên` (5) + 1 vai trò “Quản trị chi nhánh” (cấp 2) có `user:view`, `user:create`, `user:update`, `user:delete` (để kiểm tra phân cấp). Client: `CreateClientForUserAsync(id)`; ẩn danh: `CreateAnonymousClient()`. `WebRootPath` trỏ thư mục tạm cho test avatar/ẩn danh.
**File**: có sẵn `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs`, `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs`; ca mới đề xuất `HR.IntegrationTests/Users/UsersControllerIntegrationTests.cs`, `HR.IntegrationTests/Users/UserPrivacyIntegrationTests.cs`.

### 4.1 `GET /api/v1/users` — permission `user:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `USER-IT-001` | Ma trận phân quyền | Ẩn danh / Ứng viên / NTD / Super Admin | `401` / `403` / `403` / không 401-403-5xx | [BR-10] | ✅ `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` |
| `USER-IT-002` | Tìm kiếm + phân trang | `?keyword=nguyen&page=1&pageSize=2` | `200`, `data.items.length ≤ 2`, `data.meta.total` đúng | [BR-10] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::LayDanhSach_TimKiemVaPhanTrang_TraVeDung` |
| `USER-IT-003` | Tham số phân trang bất thường | `?page=0&pageSize=5000` | `200`, `meta.page = 1`, `meta.pageSize = 200` (không 500) | [BR-10] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::LayDanhSach_PhanTrangBatThuong_DuocChuanHoa` |

### 4.2 `GET /api/v1/users/{id}` — permission `user:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-004` | Xem chi tiết | Super Admin xem ứng viên | `200`, `data.roleIds`, `accessibleSiteIds`; không có `passwordHash` trong JSON | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XemChiTiet_TonTai_TraVe200KhongLoMatKhau` |
| `USER-IT-005` | Không tồn tại | id = 99999 | `404`, `USER_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XemChiTiet_KhongTonTai_TraVe404` |
| `USER-IT-006` | Thiếu quyền | Ứng viên | `403` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XemChiTiet_UngVien_TraVe403` |

### 4.3 `POST /api/v1/users` — permission `user:create`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-007` | Tạo thành công | Body hợp lệ, `roleIds=[Ứng viên]` | `201`, header `Location: /api/v1/users/{id}`; DB `password_hash` là BCrypt, có `user_roles`, `user_permissions` | [BR-02] [BR-05] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaoTaiKhoan_HopLe_TraVe201` |
| `USER-IT-008` | Trùng username / email | 2 request | `409` `USER_EXISTS` / `409` `EMAIL_EXISTS` | [BR-01] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaoTaiKhoan_TrungTenHoacEmail_TraVe409` |
| `USER-IT-009` | Dữ liệu không hợp lệ | Mật khẩu `abc`, `roleIds=[]` | `400`, `VALIDATION_FAILED`, `details` có `Password`, `RoleIds` | [BR-02] [BR-04] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaoTaiKhoan_DuLieuKhongHopLe_TraVe400` |
| `USER-IT-010` | Leo thang đặc quyền | “Quản trị chi nhánh” tạo tài khoản `accountType=Admin` hoặc gán vai trò Super Admin | `403`, `FORBIDDEN`; DB không có user mới | [BR-03] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaoTaiKhoan_CapThapTaoAdmin_TraVe403` |
| `USER-IT-011` | Thiếu quyền | Ứng viên | `403` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaoTaiKhoan_UngVien_TraVe403` |

### 4.4 `PUT /api/v1/users/{id}` — permission `user:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-012` | Sửa thành công + khoá | `isActive=false` cho ứng viên đang đăng nhập (JWT thật) | `200`; access token ứng viên → `401`; refresh → `401` | [BR-07] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::SuaTaiKhoan_KhoaTaiKhoan_DaPhienNgay` |
| `USER-IT-013` | Id không khớp | URL id 5, body id 6 | `400`, `INVALID_ID` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::SuaTaiKhoan_IdKhongKhop_TraVe400` |
| `USER-IT-014` | Không tồn tại | id 99999 | `404`, `USER_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::SuaTaiKhoan_KhongTonTai_TraVe404` |
| `USER-IT-015` | Sửa người cấp cao hơn | “Quản trị chi nhánh” sửa Super Admin | `403` | [BR-03] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::SuaTaiKhoan_CapThapSuaSuperAdmin_TraVe403` |
| `USER-IT-016` | Email trùng | Email của user khác | `409`, `EMAIL_EXISTS` | [BR-01] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::SuaTaiKhoan_EmailTrung_TraVe409` |

### 4.5 `DELETE /api/v1/users/{id}` — permission `user:delete`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-017` | Xoá thành công | Super Admin xoá ứng viên đang đăng nhập | `200`; DB `is_active = 0` (bản ghi vẫn còn); token ứng viên → `401` | [BR-07] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XoaTaiKhoan_HopLe_KhoaVaDaPhien` |
| `USER-IT-018` | Không tồn tại | id 99999 | `404`, `USER_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XoaTaiKhoan_KhongTonTai_TraVe404` |
| `USER-IT-019` | Thiếu quyền | NTD | `403` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XoaTaiKhoan_NhaTuyenDung_TraVe403` |
| `USER-IT-020` | Xoá người cấp cao hơn | “Quản trị chi nhánh” xoá Super Admin | `403`; Super Admin vẫn đăng nhập được | [BR-03] | ✅ `HR.IntegrationTests/Users/UsersControllerIntegrationTests.cs::DeleteUser_NguoiCapCaoHon_TraVe403` |

### 4.6 `PUT /api/v1/users/{id}/reset-password` — permission `user:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-021` | Đặt lại thành công | `{id, newPassword:"NewPass123"}` | `200`; đăng nhập bằng mật khẩu mới OK; phiên cũ `401` | [BR-08] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::DatLaiMatKhau_HopLe_DaPhienCu` |
| `USER-IT-022` | Mật khẩu yếu | `newPassword:"abc"` | `400`, `VALIDATION_FAILED` | [BR-02] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::DatLaiMatKhau_MatKhauYeu_TraVe400` |
| `USER-IT-023` | Id không khớp | URL ≠ body | `400`, `INVALID_ID` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::DatLaiMatKhau_IdKhongKhop_TraVe400` |
| `USER-IT-024` | Đặt lại mật khẩu Super Admin bởi cấp thấp | “Quản trị chi nhánh” đặt lại mật khẩu `admin@hr.local` | `403`; mật khẩu Super Admin không đổi | [BR-03] | ✅ `HR.IntegrationTests/Users/UsersControllerIntegrationTests.cs::ResetPassword_SuperAdminBoiCapThap_TraVe403` |

### 4.7 `POST /api/v1/users/{id}/avatar` — permission `user:update`, `RequestSizeLimit 5 MB`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-025` | Ảnh hợp lệ | multipart `file` = JPEG 1 MB | `200`, `data` = `/uploads/avatars/{id}/avatar_*.png`; file tồn tại | [BR-11] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaiAnh_HopLe_TraVeDuongDanPng` |
| `USER-IT-026` | Không gửi file / file rỗng | Không có `file` | `400`, `INVALID_FILE` | [BR-11] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaiAnh_KhongCoFile_TraVe400` |
| `USER-IT-027` | Không phải ảnh | `file` = PDF | `400`, `INVALID_IMAGE` | [BR-11] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaiAnh_KhongPhaiAnh_TraVe400` |
| `USER-IT-028` | Vượt 5 MB | 6 MB | `413` | [BR-11] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TaiAnh_Vuot5MB_TraVe413` |

### 4.8 `GET /api/v1/users/{id}/roles` — permission `user-role:view` | `user:view` | `user:create` | `user:update` | `user-role:assign`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-029` | Lấy vai trò | Super Admin | `200`, mảng roleId | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::LayVaiTro_HopLe_TraVe200` |
| `USER-IT-030` | Không tồn tại | id 99999 | `404`, `USER_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::LayVaiTro_KhongTonTai_TraVe404` |
| `USER-IT-031` | Thiếu quyền | Ứng viên | `403` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::LayVaiTro_UngVien_TraVe403` |

### 4.9 `PUT /api/v1/users/{id}/roles` — permission `user-role:assign`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-032` | Đổi vai trò, token cũ bị từ chối, refresh nhận quyền mới | Admin đổi vai trò thành viên | `200`; token cũ `401` (permissions-changed); refresh OK với quyền mới | [BR-09] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::AssignUserRoles_DoiVaiTro_TokenCuBiTuChoiVaRefreshNhanQuyenMoiKhongCanDangNhapLai` |
| `USER-IT-033` | Ghi audit log | Như trên | `role_change_logs` có USER_ASSIGNED + USER_REVOKED | [BR-09] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::AssignUserRoles_DoiVaiTro_GhiAuditLogGanVaThuHoi` |
| `USER-IT-034` | Cấp thấp đổi vai trò Super Admin | — | `403` | [BR-03] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::AssignUserRoles_NguoiCapThapDoiVaiTroCuaSuperAdmin_TraVe403` |
| `USER-IT-035` | Tự gán Super Admin | — | `403` | [BR-03] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::AssignUserRoles_TuGanVaiTroSuperAdmin_TraVe403` |
| `USER-IT-036` | Danh sách rỗng | Body `[]` | `400`, `VALIDATION_FAILED` (`RoleIds`) | [BR-04] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::GanVaiTro_DanhSachRong_TraVe400` |

### 4.10 `GET /api/v1/users/{id}/permissions-summary` — permission `user-role:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-037` | Tổng hợp quyền | User 2 vai trò (1 tắt) | `200`; chỉ quyền vai trò đang bật, `grantedByRoles` | [BR-05] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TongHopQuyen_HopLe_BoQuaVaiTroTat` |
| `USER-IT-038` | Không tồn tại | id 99999 | `404` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TongHopQuyen_KhongTonTai_TraVe404` |
| `USER-IT-039` | Thiếu quyền | NTD | `403` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::TongHopQuyen_NhaTuyenDung_TraVe403` |

### 4.11 `GET /api/v1/users/{id}/direct-permissions` — permission `user-role:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-040` | Lấy quyền trực tiếp | Super Admin | `200`, `[{permissionId, dataScope:"ALL"}]` | [BR-12] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::LayQuyenTrucTiep_HopLe_TraVe200` |
| `USER-IT-041` | Thiếu quyền / chưa đăng nhập | Ứng viên; ẩn danh | `403`; `401` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::LayQuyenTrucTiep_KhongDuQuyen_TraVe403Va401` |

### 4.12 `PUT /api/v1/users/{id}/direct-permissions` — permission `user-role:assign`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-042` | Super Admin gán | Body 2 quyền | `200`; DB 2 dòng `is_custom = 1` | [BR-12] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::GanQuyenTrucTiep_SuperAdmin_TraVe200` |
| `USER-IT-043` | Có `user-role:assign` nhưng không phải Super Admin | — | `403`, `FORBIDDEN` | [BR-12] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::GanQuyenTrucTiep_KhongPhaiSuperAdmin_TraVe403` |
| `USER-IT-044` | Tài khoản không tồn tại | id 99999 | `404`, `USER_NOT_FOUND` | [BR-12] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::GanQuyenTrucTiep_KhongTonTai_TraVe404` |

### 4.13 `GET /api/v1/users/me/export-data` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-045` | Ứng viên xuất dữ liệu | Có hồ sơ, đơn, việc đã lưu | `200`, `data.userId` = chính mình, `applications`, `savedJobs`, `legalNotice` | [BR-13] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XuatDuLieu_UngVien_TraVeDuLieuCuaMinh` |
| `USER-IT-046` | Chưa đăng nhập | — | `401` | [BR-13] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XuatDuLieu_ChuaDangNhap_TraVe401` |
| `USER-IT-047` | Tài khoản đã ẩn danh (header test còn hiệu lực) | — | `404`, `NOT_FOUND` | [BR-13] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::XuatDuLieu_DaAnDanh_TraVe404` |

### 4.14 `POST /api/v1/users/me/anonymize` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `USER-IT-048` | Ẩn danh thành công | Ứng viên đăng nhập JWT thật, có CV + avatar trên đĩa | `200`; đăng nhập lại bằng email cũ → `400 AUTH_INVALID_CREDENTIALS`; access token cũ → `401`; DB không còn email gốc | [BR-14] | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::AnDanh_UngVien_XoaDinhDanhVaDaPhien` |
| `USER-IT-049` | File đã upload bị xoá | Như trên | File CV + avatar không còn trên đĩa | [BR-14] | ✅ `HR.IntegrationTests/Users/UsersControllerIntegrationTests.cs::Anonymize_XoaFileCvVaAnhDaiDienTrenDia` |
| `USER-IT-050` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Users/UsersEndpointsIntegrationTests.cs::AnDanh_ChuaDangNhap_TraVe401` |

---

## 5. Frontend Tests

Đường dẫn tính từ `frontend/src/`. Chưa có spec nào cho các service dưới đây.

### 5.1 `app/core/services/user.service.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `USER-FE-001` | `getUsers(params)` | Gọi với `{keyword:'a', page:2}` | `GET /users` kèm `params` | ✅ `frontend/src/app/core/services/user.service.spec.ts::getUsers_ShouldCallApiWithParams` |
| `USER-FE-002` | `getUserById(id)` | id = 5 | `GET /users/5` | ✅ `frontend/src/app/core/services/user.service.spec.ts::getUserById_ShouldCallCorrectUrl` |

### 5.2 `app/features/user-management/services/user.service.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `USER-FE-003` | `getAll(params)` | — | `GET /users` + params; trả `res.data` | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::getAll_ShouldReturnResponseData` |
| `USER-FE-004` | `getById(id)` | — | `GET /users/{id}` | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::getById_ShouldCallCorrectUrl` |
| `USER-FE-005` | `create(data)` | — | `POST /users` đúng body | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::create_ShouldPostBody` |
| `USER-FE-006` | `update(id, data)` | — | `PUT /users/{id}` | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::update_ShouldPutBody` |
| `USER-FE-007` | `delete(id)` | — | `DELETE /users/{id}` | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::delete_ShouldCallDelete` |
| `USER-FE-008` | `resetPassword(id, password)` | — | `PUT /users/{id}/reset-password` body `{id, newPassword}` (khớp `ResetPasswordCommand`) | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::resetPassword_ShouldSendIdAndNewPassword` |
| `USER-FE-009` | `uploadAvatar(id, file)` | File ảnh | `POST /users/{id}/avatar` với `FormData` trường `file`, header multipart | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::uploadAvatar_ShouldSendFormData` |
| `USER-FE-010` | Lỗi API | API trả 409 | Promise reject, lỗi được đẩy lên (không nuốt) | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::create_WhenApiFails_ShouldReject` |

### 5.3 `app/features/user-management/services/userSession.service.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `USER-FE-011` | `getActiveSessions(search, userId)` | — | `GET /auth/sessions` params `{search, userId}` | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::getActiveSessions_ShouldPassSearchAndUserId` |
| `USER-FE-012` | `revokeSession(sessionId)` | — | `DELETE /auth/sessions/{sessionId}` | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::revokeSession_ShouldCallDelete` |
| `USER-FE-013` | `revokeAllUserSessions(userId)` | Không truyền `exceptCurrent` | `DELETE /auth/sessions/user/{userId}` params `exceptCurrent=true` | ✅ `frontend/src/app/features/user-management/services/user.service.spec.ts::revokeAllUserSessions_DefaultExceptCurrentTrue` |

### 5.4 Component `UserManagementPage` / `UserFormModal` / `UserResetPasswordModal` (khuyến khích)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `USER-FE-014` | `UserFormModal` | Bỏ trống vai trò, mật khẩu yếu | Nút Lưu bị chặn, lỗi hiển thị dưới ô | ✅ `frontend/src/app/features/user-management/components/UserFormModal/UserFormModal.spec.tsx::UserFormModal_ShouldValidateRolesAndPassword` |
| `USER-FE-015` | `UserManagementPage` | Không có quyền `user:create`/`user:delete` | Ẩn nút Thêm / Xoá | ✅ `frontend/src/app/features/user-management/pages/UserManagementPage/UserManagementPage.spec.tsx::UserManagementPage_ShouldHideActionsWithoutPermission` |

---

## 6. End-to-End (Manual) Test Checklist

Môi trường dev, FE `http://localhost:5173`. Tài khoản: `admin@hr.local` (Super Admin); tạo trước tài khoản `qtcn@hr.local` vai trò “Quản trị chi nhánh” (cấp 2, có `user:*`, phạm vi SITE = site 1).

### USER-E2E-01 Tạo tài khoản nội bộ [BR-01, BR-02, BR-04, BR-05, BR-06]
- [ ] Đăng nhập `admin@hr.local` → Quản lý người dùng → Thêm.
- [ ] Nhập username `nv.e2e01`, email, mật khẩu `Abcdefg1`, chọn 2 vai trò khác cấp, 2 chi nhánh → Lưu.
- [ ] Tạo tài khoản thứ hai trùng username, rồi trùng email.
- **Kỳ vọng**: tài khoản 1 xuất hiện đầu danh sách, cột vai trò hiển thị 2 vai trò; đăng nhập được bằng mật khẩu vừa đặt; tạo trùng báo “Tên đăng nhập đã tồn tại.” / “Email đã tồn tại.”.

### USER-E2E-02 Sửa và khoá tài khoản [BR-07, BR-09]
- [ ] Đăng nhập `nv.e2e01` ở trình duyệt B.
- [ ] Admin đổi vai trò của `nv.e2e01` → B thấy banner “Quyền của bạn đã được cập nhật”, menu đổi theo, không bị đăng xuất.
- [ ] Admin bỏ chọn “Hoạt động” → Lưu.
- **Kỳ vọng**: ở thao tác kế tiếp B bị đưa về trang đăng nhập; đăng nhập lại báo tài khoản bị khoá; mở khoá thì đăng nhập lại được.

### USER-E2E-03 Phân cấp quản trị [BR-03] (kiểm thử lại BUG-USER-03, BUG-USER-04)
- [ ] Đăng nhập `qtcn@hr.local`.
- [ ] Thử: tạo tài khoản loại Admin; gán vai trò Super Admin; sửa `admin@hr.local`; đặt lại mật khẩu `admin@hr.local`; xoá `admin@hr.local`; đổi ảnh `admin@hr.local`.
- **Kỳ vọng**: mọi thao tác đều bị từ chối (403, thông báo không đủ quyền); `admin@hr.local` vẫn đăng nhập bằng mật khẩu cũ.

### USER-E2E-04 Admin đặt lại mật khẩu [BR-02, BR-08]
- [ ] Admin đặt lại mật khẩu `nv.e2e01` thành `abc` → bị chặn; thành `NewPass123` → thành công.
- **Kỳ vọng**: phiên đang mở của `nv.e2e01` bị đăng xuất; mật khẩu cũ không dùng được.

### USER-E2E-05 Ảnh đại diện [BR-11]
- [ ] Tải ảnh JPEG 4000×3000 (< 5 MB) → ảnh hiển thị vuông, rõ.
- [ ] Tải file PDF đổi đuôi `.jpg`; tải ảnh 6 MB.
- **Kỳ vọng**: ảnh hợp lệ lưu PNG 300×300; PDF báo “File tải lên không phải ảnh hợp lệ.”; 6 MB bị từ chối (413) với thông báo dễ hiểu.

### USER-E2E-06 Quyền gán trực tiếp [BR-12]
- [ ] Super Admin mở “Phân quyền người dùng” cho `nv.e2e01`, gán thêm `report:view`.
- [ ] `qtcn@hr.local` thử cùng thao tác.
- **Kỳ vọng**: Super Admin lưu được; `qtcn` nhận 403 “Chỉ Super Admin được cấp quyền trực tiếp cho tài khoản.”.

### USER-E2E-07 Danh sách theo phạm vi chi nhánh [BR-10]
- [ ] Đăng nhập `qtcn@hr.local` (phạm vi SITE site 1) → Quản lý người dùng; đổi bộ lọc chi nhánh sang site 2.
- **Kỳ vọng**: chỉ thấy tài khoản site 1; chọn site 2 → danh sách rỗng; Super Admin thấy mọi site.

### USER-E2E-08 Xuất dữ liệu cá nhân [BR-13]
- [ ] Ứng viên có CV, 2 đơn ứng tuyển (1 đã rút/xoá), 1 việc đã lưu gọi `GET /api/v1/users/me/export-data` (Postman, Bearer của chính mình).
- **Kỳ vọng**: JSON gồm thông tin liên hệ, hồ sơ, đơn chưa xoá, việc đã lưu, ghi chú NĐ 13/2023; không có dữ liệu của người khác.

### USER-E2E-09 Ẩn danh hoá tài khoản [BR-14] (kiểm thử lại BUG-USER-02, BUG-USER-05)
- [ ] Ứng viên có CV + avatar, đăng nhập ở 2 trình duyệt; gọi `POST /api/v1/users/me/anonymize` từ trình duyệt A.
- [ ] Kiểm tra trình duyệt B; thử đăng nhập lại; Admin tìm tài khoản trong Quản lý người dùng; kiểm tra thư mục `wwwroot/uploads/cvs`, `uploads/avatars/{id}`.
- **Kỳ vọng**: B bị từ chối ngay ở request kế tiếp; đăng nhập báo sai thông tin; tài khoản hiển thị `Ẩn danh #{id}`, không còn email/SĐT gốc; file CV và avatar đã bị xoá khỏi đĩa; NTD không còn tải được CV cũ.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `roles` | `Super Admin` (0), “Quản trị chi nhánh” (2, có `user:view/create/update/delete`, `user-role:view/assign`), `Nhà tuyển dụng` (2), `Ứng viên` (5), 1 vai trò bị tắt |
| `sites` | Site 1, Site 2 |
| `users` | `admin@hr.local` (Super Admin, AccountType Admin); `qtcn@hr.local` (cấp 2, site 1, `allowedSites=1`); 3 tài khoản site 1 + 2 tài khoản site 2 (họ tên, email, SĐT khác nhau để tìm kiếm); 1 ứng viên đủ hồ sơ (học vấn, kinh nghiệm, kỹ năng), 2 đơn (1 `deleted_at`), 1 việc đã lưu, 1 CV + avatar trên đĩa; 1 tài khoản đã ẩn danh |
| `user_permissions` | 1 quyền `IsCustom = true` cho ứng viên; quyền `user-role:view` DataScope SITE cho `qtcn` |
| `user_sessions` / `refresh_tokens` | Mỗi tài khoản đang thử 2 phiên hoạt động |
| File | Ảnh JPEG 600×400, ảnh 6 MB, PDF đổi đuôi `.jpg` |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Tất cả unit test mục 3 pass; mọi Handler/Validator trong `Users/**` 100% line, ≥ 90% branch
- [ ] 14 endpoint `UsersController` đều có ≥ 1 happy + 2 error path integration và pass
- [ ] Không còn ca 🐞 (BUG-USER-02 … BUG-USER-05 đã sửa)
- [ ] FE service test mục 5.1–5.3 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] Không endpoint nào trả `passwordHash`, token reset/verify, refresh token
- [ ] Ẩn danh hoá được pháp chế/DPO xác nhận đủ phạm vi dữ liệu (NĐ 13/2023)
- [ ] Mục 9 đã có quyết định

---

## 9. Open Questions

- [ ] **Tài khoản ẩn danh trước bản sửa** (G2): các tài khoản đã ẩn danh trước khi bổ sung xoá Username/Phone/Address/token/GoogleId vẫn còn dữ liệu cũ → cần script migrate rà soát `deleted_at IS NOT NULL` và ẩn danh lại.
- [ ] **Phân cấp ở Delete / ResetPassword / UploadAvatar** (BUG-USER-03, BUG-USER-04 — phát hiện thêm ngoài G2): xác nhận áp `RbacChangeHelper.EnsureCanManageUserAsync` như UpdateUser.
- [ ] **Tự xoá / tự khoá chính mình** qua `DELETE /users/{id}` hoặc `PUT` `isActive=false`: có chặn không? (USER-UT-034)
- [ ] **Quyền gán trực tiếp** xoá cả quyền kế thừa (`IsCustom=false`) rồi thay bằng quyền riêng: có đúng ý đồ? Quyền trong token vẫn lấy từ vai trò (`GetEffectivePermissionCodesAsync`), `user_permissions` chỉ dùng cho DataScope và fallback DB — cần mô tả rõ ý nghĩa “quyền trực tiếp”.
- [ ] **Phạm vi OWN** ở `GetUsers`: khi cả `user-role:view` và `user:view` đều OWN, code rơi vào nhánh ALL (thấy mọi tài khoản). Đề xuất: chỉ thấy chính mình (USER-UT-056).
- [ ] **Tài khoản đã ẩn danh / xoá mềm** có hiện trong danh sách quản trị không? (USER-UT-057)
- [ ] **Xuất dữ liệu / ẩn danh hoá chưa có giao diện FE** (không có service nào gọi `/users/me/export-data`, `/users/me/anonymize`). Ẩn danh hoá không yêu cầu nhập lại mật khẩu — phiên bị đánh cắp có thể xoá vĩnh viễn tài khoản. Đề xuất bắt buộc xác nhận mật khẩu/OTP.
- [ ] Ẩn danh hoá tài khoản NTD là OWNER của công ty: xử lý công ty, tin tuyển dụng thế nào?
- [ ] Đổi avatar có xoá file cũ không? (USER-UT-042)
- [ ] Trường SIP (`SipUsername`, `SipPassword`) trong command/DTO không còn dùng — xoá khỏi hợp đồng API?

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint `UsersController` (14) có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong `Users/**` có unit test
- [ ] Mọi BR mục 2.1 có ít nhất 1 test (Phụ lục B)
- [ ] Chuyển trạng thái tài khoản (hoạt động → khoá → mở khoá; hoạt động → xoá mềm; → ẩn danh) có test
- [ ] Manual E2E bao phủ tạo/sửa/khoá/xoá/đặt lại mật khẩu/ảnh/quyền riêng/quyền riêng tư
- [ ] Definition of Done mục 8 đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-USER-01` | Cao | `Users/Commands/UserPrivacyCommands.cs:127-178` | AnonymizeUser sót dữ liệu cá nhân (Username, Phone, Address, token, GoogleId…) | Đã ẩn danh đủ các trường | `USER-UT-067`, `USER-UT-068`, `USER-UT-069` | Đã sửa |
| `BUG-USER-02` | Trung bình | `Users/Commands/UserPrivacyCommands.cs:127-178` | Ẩn danh hoá không xoá file đã upload (CV trong `wwwroot/uploads/cvs`, avatar trong `uploads/avatars/{id}`) → dữ liệu cá nhân vẫn còn trên đĩa, còn tải được qua URL | Lấy danh sách file của user (CV, avatar user, avatar candidate) trước khi xoá trường; xoá qua `IStorageService`; xoá đường dẫn trong DB; lỗi xoá file ghi log, không rollback | `USER-UT-070`, `USER-IT-049`, `USER-E2E-09` | Đã sửa |
| `BUG-USER-03` | Cao | `Users/CommandHandlers.cs:230-242` | (Phát hiện thêm) Tài khoản có `user:update` cấp thấp đặt lại mật khẩu của Super Admin → đăng nhập bằng mật khẩu mới, chiếm quyền cao nhất | Gọi `RbacChangeHelper.EnsureCanManageUserAsync` trước khi đổi; ném `ForbiddenException` `ROLE_LEVEL_INVALID` | `USER-UT-037`, `USER-IT-024`, `USER-E2E-03` | Đã sửa |
| `BUG-USER-04` | Cao | `Users/CommandHandlers.cs:216-228`, `:245-270` | (Phát hiện thêm) Tài khoản có `user:delete` / `user:update` cấp thấp khoá (xoá) Super Admin hoặc thay ảnh của họ | Kiểm tra phân cấp như UpdateUser ở `DeleteUserCommandHandler` và `UploadUserAvatarCommandHandler` | `USER-UT-033`, `USER-UT-041`, `USER-IT-020`, `USER-E2E-03` | Đã sửa |
| `BUG-USER-05` | Thấp | `Users/Commands/UserPrivacyCommands.cs:172-174` | (Phát hiện thêm) Ẩn danh hoá xoá bản ghi `user_sessions` nhưng không gọi `ISessionValidationService.InvalidateSessionCache` → access token có thể còn dùng được tới khi cache phiên hết hạn | Thu hồi phiên bằng `RevokeAllSessionsAsync` (có xoá cache) thay vì `RemoveRange` | `USER-UT-071`, `USER-E2E-09` | Đã sửa |
| `BUG-USER-06` | Thấp | `backend/src/HR.Application/Users/CommandHandlers.cs:216-233` | Quản trị viên gọi `DELETE /users/{id}` với id của chính mình → tài khoản bị khoá, mọi phiên (kể cả phiên hiện tại) bị thu hồi; Super Admin duy nhất có thể tự khoá mình | Nếu `request.Id == CurrentUser.UserId` ném `BadRequestException("CANNOT_DELETE_SELF")` trước khi khoá (cân nhắc tương tự cho `PUT isActive=false`) | `USER-UT-034` | Đã sửa |
| `BUG-USER-07` | Thấp | `backend/src/HR.Application/Users/CommandHandlers.cs:255-284` | Đổi ảnh đại diện lần 2: file cũ `uploads/avatars/{id}/avatar_*.png` vẫn nằm trên đĩa (rác, còn truy cập được qua URL cũ) | Sau khi lưu file mới, xoá file cũ nếu `AvatarUrl` cũ là đường dẫn nội bộ `/uploads/avatars/{id}/` (qua `IStorageService`; lỗi xoá chỉ ghi log) | `USER-UT-042` | Đã sửa |
| `BUG-USER-08` | Thấp | `backend/src/HR.Application/Users/CommandHandlers.cs:287-313` | `PUT /users/{id}/direct-permissions` với `permissionId` không tồn tại: handler không kiểm tra, trên MySQL lỗi khoá ngoại → 500 (InMemory thì lưu bản ghi mồ côi) | Kiểm tra mọi `PermissionId` tồn tại trước khi xoá/thêm; thiếu → `NotFoundException("PERMISSION_NOT_FOUND")`, không lưu gì | `USER-UT-047` | Đã sửa |
| `BUG-USER-09` | Trung bình | `backend/src/HR.Application/Users/QueryHandlers.cs:14-38` | Tài khoản có `user-role:view` và `user:view` đều phạm vi OWN gọi `GET /users` → rơi vào nhánh `else // ALL`, thấy mọi tài khoản mọi chi nhánh | Thêm nhánh `scope == DataScope.OWN` → `query.Where(x => x.Id == currentUserService.UserId)` | `USER-UT-056` | Đã sửa |
| `BUG-USER-10` | Thấp | `frontend/src/app/features/user-management/components/UserFormModal/UserFormModal.tsx:117-145` | Form tạo tài khoản không kiểm tra độ mạnh mật khẩu phía client: nhập `abc` + chọn vai trò → vẫn gọi `POST /users` (chỉ backend chặn 400) | Áp cùng quy tắc `PasswordPolicy` (8–50, hoa, thường, số) trước khi gọi API, hiển thị lỗi dưới ô Mật khẩu | `USER-FE-014` | Đã sửa |
| `BUG-USER-11` | Thấp | `frontend/src/app/features/user-management/pages/UserManagementPage/UserManagementPage.tsx:59-63`, `:184` | Người chỉ có `user:view`/`user:update` vẫn thấy nút “Thêm tài khoản” và “Vô hiệu hóa” (bấm mới nhận 403) | Ẩn nút theo `authService.getUser().permissions` (`user:create`, `user:delete`; Super Admin luôn thấy) | `USER-FE-015` | Đã sửa |
| `BUG-USER-12` | Thấp | `HR.API/Controllers/UsersController.cs` (`UploadAvatar`) | Giới hạn 5 MB chỉ nằm ở `[RequestSizeLimit]` (Kestrel áp dụng); sau IIS / reverse proxy / TestServer ảnh 6 MB vẫn vào handler và nhận `400 INVALID_IMAGE` thay vì `413` | Kiểm tra `file.Length > 5 MB` ngay trong controller → `413 FILE_TOO_LARGE`; `RequestSizeLimit` cộng thêm phần đầu multipart | `USER-IT-028` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `USER-UT-001`, `USER-UT-002`, `USER-UT-014`, `USER-UT-019`, `USER-UT-020` | `USER-IT-008`, `USER-IT-016` | `USER-E2E-01` |
| [BR-02] | `USER-UT-006`, `USER-UT-060`, `USER-UT-075`, `USER-UT-078`, `USER-UT-080` | `USER-IT-007`, `USER-IT-009`, `USER-IT-022` | `USER-E2E-01`, `USER-E2E-04` |
| [BR-03] | `USER-UT-010`…`USER-UT-013`, `USER-UT-016`…`USER-UT-018`, `USER-UT-030`, `USER-UT-033`, `USER-UT-034`, `USER-UT-037`, `USER-UT-041` | `USER-IT-010`, `USER-IT-015`, `USER-IT-020`, `USER-IT-024`, `USER-IT-034`, `USER-IT-035` | `USER-E2E-03` |
| [BR-04] | `USER-UT-003`…`USER-UT-005`, `USER-UT-077` | `USER-IT-009`, `USER-IT-036` | `USER-E2E-01` |
| [BR-05] | `USER-UT-006`, `USER-UT-009`, `USER-UT-021`, `USER-UT-027` | `USER-IT-007`, `USER-IT-037` | `USER-E2E-01` |
| [BR-06] | `USER-UT-007`, `USER-UT-008`, `USER-UT-022`, `USER-UT-023` | — | `USER-E2E-01` |
| [BR-07] | `USER-UT-025`, `USER-UT-026`, `USER-UT-032` | `USER-IT-012`, `USER-IT-017` | `USER-E2E-02` |
| [BR-08] | `USER-UT-036` | `USER-IT-021` | `USER-E2E-04` |
| [BR-09] | `USER-UT-027`…`USER-UT-029` | `USER-IT-032`, `USER-IT-033` | `USER-E2E-02` |
| [BR-10] | `USER-UT-048`…`USER-UT-056` | `USER-IT-001`…`USER-IT-003` | `USER-E2E-07` |
| [BR-11] | `USER-UT-039`, `USER-UT-040`, `USER-UT-042` | `USER-IT-025`…`USER-IT-028` | `USER-E2E-05` |
| [BR-12] | `USER-UT-043`…`USER-UT-047`, `USER-UT-061` | `USER-IT-040`…`USER-IT-044` | `USER-E2E-06` |
| [BR-13] | `USER-UT-062`…`USER-UT-065` | `USER-IT-045`…`USER-IT-047` | `USER-E2E-08` |
| [BR-14] | `USER-UT-057`, `USER-UT-065`…`USER-UT-072` | `USER-IT-048`…`USER-IT-050` | `USER-E2E-09` |
