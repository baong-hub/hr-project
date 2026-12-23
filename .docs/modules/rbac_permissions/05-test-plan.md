# 05 — Test Plan: Vai trò, Quyền & Phạm vi dữ liệu (RBAC & Permissions)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của phân hệ phân quyền: quản lý vai trò (tạo/sửa/xoá/nhân bản/ma trận quyền), gán vai trò cho người dùng, phân cấp vai trò (Hierarchical RBAC), quyền hiệu lực & đồng bộ `user_permissions`, kiểm tra quyền ở tầng API (`[RequirePermission]`), `CurrentUserService` (IsAdmin, IsSuperAdmin, DataScope), phòng ban. Kỳ vọng luôn ghi theo hành vi ĐÚNG; khi hoàn thành chỉ đổi cột TT.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có 01–04; nguồn BR là `.docs/modules/rbac_permissions/README.md` + code. **Test plan này là nguồn đặc tả hành vi.**
> **Phạm vi code**:
> - `backend/src/HR.Application/UserRoles/**` (`CommandHandlers.cs`: CreateRole, UpdateRole, DeleteRole, AssignRolePermissions, CloneRole, AssignUserRoles, AssignUsersToRole, `RbacChangeHelper`; `QueryHandlers.cs`: GetRoles, GetRoleById, GetPermissionTree, GetUserRoles, GetUserPermissionSummary, GetRoleChangeLogs, GetRoleLevels; `Validators.cs`)
> - `backend/src/HR.Application/Common/Helpers/RolePermissionHelper.cs`, `RoleLevelHelper.cs`; `UserSessionHelper.BumpPermissionsVersionAsync` (test ở `authentication`)
> - `backend/src/HR.Infrastructure/Security/**` (`RequirePermissionAttribute`, `Authorization/PermissionPolicyProvider`, `PermissionRequirement`, `PermissionAuthorizationHandler`, `UserPermissionsHelper`), `Infrastructure/Services/CurrentUserService.cs`, `Persistence/ApplicationDbContext.cs` (`SaveChangesAsync`)
> - `backend/src/HR.API/Controllers/RolesController.cs`, `PermissionsController.cs`, `DepartmentsController.cs` (truy cập DbContext trực tiếp)
> - FE: `frontend/src/app/core/services/user-role.service.ts`, `core/hooks/useHasPermission.ts`, `shared/ui/PermissionTreeCheckbox`, trang `features/user-role/pages/**`
> - Endpoint `/users/{id}/roles`, `/users/{id}/permissions-summary`: unit test ở đây, integration test ở `users/05-test-plan.md` (mục 4.8–4.10).

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `RBAC` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Handler + Validator `UserRoles/**`, `RbacChangeHelper`, `RolePermissionHelper`, `RoleLevelHelper`, `CurrentUserService`, authorization handler/provider, `UserPermissionsHelper`, `ApplicationDbContext.SaveChangesAsync`, quy ước `[RequirePermission]` (reflection) | xUnit + FluentAssertions + NSubstitute; `ApplicationDbContext` + EF InMemory qua `RbacTestBase` | ✅ |
| Integration (BE) | `RolesController` (10), `PermissionsController` (1), `DepartmentsController` (6); ma trận phân quyền, danh mục quyền, cách ly doanh nghiệp, thay đổi quyền không cần đăng nhập lại | `HrApiFactory` + Testcontainers MySQL | ✅ |
| Unit (FE) | `user-role.service`, `useHasPermission` | Vitest (+ RTL cho hook) | ✅ |
| E2E | Trang Vai trò / Phân quyền / Gán người dùng; đổi quyền thời gian thực | Manual mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator + helper: **100% line, ≥ 90% branch**. `CurrentUserService` (hiện 79.8%) và `UserPermissionsHelper` (86.7%) cũng phải đạt 100% line; khối `catch {}` rỗng phải có ca kích hoạt (DbContext ném lỗi).
- Integration: mọi endpoint ≥ 1 happy + 2 error path; mọi quyền mới có ≥ 1 ca **được phép** + 1 ca **bị từ chối** trong `RbacAuthorizationMatrixTests` (README 3.4).
- Mock chuẩn: `ICurrentUserService` (`ActAs(userId, minRoleLevel)`, `GetDataScope`, `SiteId`, `IsSuperAdmin`), `ISessionValidationService`, `IRealtimeUserNotifier`.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Tên vai trò duy nhất (`ROLE_NAME_DUPLICATE`) khi tạo, sửa, nhân bản; tên 2–100 ký tự | `UserRoles/CommandHandlers.cs:16-17`, `:72-73`; `Validators.cs`; unique index `uq_roles_name` |
| [BR-02] | Vai trò hệ thống “Super Admin” không ai sửa / xoá / phân quyền được (`ROLE_SYSTEM_PROTECTED`); `IsSystemRole = true` khi xem chi tiết | `CommandHandlers.cs:61-62`, `:117-118`, `:153-154`; `QueryHandlers.cs:88` |
| [BR-03] | Phân cấp: cấp nhỏ = quyền cao (0 Super Admin … 5). Không tạo/sửa/nhân bản vai trò cấp cao hơn mình; không đặt cấp mới cao hơn mình; chỉ xoá / phân quyền cho vai trò cấp THẤP hơn mình (Super Admin được tất cả) | README 3.2; `CommandHandlers.cs:20-21`, `:65-70`, `:121-122`, `:157-158`, `:225-226` |
| [BR-04] | Không gán vai trò cấp cao hơn mình; không đổi vai trò của người cấp cao hơn (`EnsureCanManageUserAsync`, chỉ tính vai trò đang bật) | `CommandHandlers.cs:294-303`, `:347-380`, `:444-457` |
| [BR-05] | Người dùng luôn còn ≥ 1 vai trò (`RoleIds` rỗng → `VALIDATION_FAILED`; gỡ vai trò cuối → `USER_LAST_ROLE` 409); vai trò chính luôn nằm trong danh sách, gỡ vai trò chính → chuyển sang vai trò cao nhất còn lại | `CommandHandlers.cs:282-284`, `:314-318`, `:382-395` |
| [BR-06] | Không xoá vai trò đang có người dùng (`ROLE_HAS_USERS`); xoá = xoá mềm (`IsActive=false`) + log ROLE_DELETED | `CommandHandlers.cs:124-137` |
| [BR-07] | Ma trận quyền: thay toàn bộ (transactional replace), quyền phải tồn tại (`PERMISSION_NOT_FOUND`); không đổi gì → không log, không đồng bộ | `CommandHandlers.cs:160-210` |
| [BR-08] | Mọi thay đổi ảnh hưởng quyền (gán/gỡ vai trò, sửa ma trận, bật/tắt, đổi cấp) → dựng lại `user_permissions` kế thừa (giữ `IsCustom`), tăng `PermissionsVersion` mọi phiên còn hiệu lực, xoá cache phiên SAU khi lưu, gửi `PermissionsChanged` qua SignalR; KHÔNG thu hồi phiên / refresh token | README 3.1; `CommandHandlers.cs:464-491` |
| [BR-09] | Audit log `role_change_logs` cho: ROLE_CREATED, ROLE_UPDATED (tên/cấp), ROLE_ACTIVATED/DEACTIVATED, ROLE_DELETED, ROLE_CLONED, PERMISSION_ASSIGNED/REVOKED (ghi `permissionId#scope`), USER_ASSIGNED/REVOKED; ghi `UserId`, `Username` (mặc định `system`) | `CommandHandlers.cs` toàn file |
| [BR-10] | Quyền hiệu lực = hợp quyền các vai trò ĐANG bật (chính + phụ), chỉ `Permission.IsActive`; DataScope khi gộp lấy phạm vi rộng nhất (giá trị enum nhỏ nhất); `minRoleLevel` = cấp nhỏ nhất của vai trò đang bật, mặc định 5 | `RolePermissionHelper.cs`, `RoleLevelHelper.cs` |
| [BR-11] | Phạm vi dữ liệu `user-role:assign` / `user-role:view` = SITE → chỉ xem / gán / đếm thành viên thuộc site của mình | `CommandHandlers.cs:276-280`, `:351-369`; `QueryHandlers.cs:16-44`, `:164-189` |
| [BR-12] | Kiểm tra quyền API: chưa đăng nhập / token bị thu hồi → 401; thiếu quyền → 403; nhiều mã = OR; mã quyền phải được seed hoặc có alias; mọi action khai báo phân quyền tường minh, không vừa `[RequirePermission]` vừa `[AllowAnonymous]` | README 3, 3.4; `Security/Authorization/*` |
| [BR-13] | `CurrentUserService`: `IsSuperAdmin` ⇔ `minRoleLevel == 0`; `IsAdmin` khi Super Admin, role claim Admin/Super Admin, `accountType=Admin` hoặc DB có vai trò ĐANG BẬT tên Admin/Super Admin/cấp 0; Admin có mọi quyền; `HasPermission` tra claim → alias → `user_permissions`; `GetDataScope` tra DB → claim `code#SCOPE` → mặc định OWN; header `X-Site-Id` chỉ nhận site được phép | `Infrastructure/Services/CurrentUserService.cs` |
| [BR-14] | Entity mới lưu giữ nguyên giá trị `IsActive` được gán (không bị ép `true`) | G2; `ApplicationDbContext.cs:168-174` |
| [BR-15] | Phòng ban: quyền `organization:view/create/update/delete`; danh sách/cây chỉ phòng ban chưa xoá; không xoá phòng ban còn phòng ban con (`HAS_CHILDREN`); xoá = xoá mềm | `DepartmentsController.cs` |
| [BR-16] | Cách ly doanh nghiệp (row-level): NTD công ty A không thao tác được dữ liệu công ty B dù có cùng quyền | README 3.3; `TenantIsolationIntegrationTests` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| Mọi Handler + Validator `UserRoles/**`, `RbacChangeHelper` | 100% | |
| `RoleChangeLogDto` / `RoleDetailDto` / `RolePermissionDto` / `UserRoleListItemDto` | 62.5% / 41.6% / 75% / 0% | DTO (`UserRoleListItemDto` không dùng — code chết) |
| `RolePermissionHelper`, `RoleLevelHelper` | 100% | |
| `PermissionAuthorizationHandler`, `PermissionPolicyProvider`, `PermissionRequirement`, `RequirePermissionAttribute` | 100% | |
| `CurrentUserService` | **79.8%** | chưa phủ: header `X-Site-Id`, `AllowedSites`, `StaffId`, nhánh DB của `IsAdmin`/`GetDataScope`, `catch {}` |
| `UserPermissionsHelper` | 86.7% | không có test trực tiếp |
| `RolesController` / `PermissionsController` / `DepartmentsController` | 38.8% / 100% / **0%** | `DepartmentsController` chưa có test nào |

Khoảng trống chính: `DepartmentsController` (0%), nhánh DB của `CurrentUserService`, ép `IsActive` khi thêm entity, integration cho CRUD vai trò.

---

## 3. Unit Tests (Backend)

Thư mục: `backend/tests/HR.UnitTests/UserRoles/`, `backend/tests/HR.UnitTests/Security/`. Đường dẫn cột TT tính từ `backend/tests/`. Dữ liệu chuẩn `RbacTestBase`: Super Admin (0), “Quản lý” (2), “Nhà tuyển dụng” (3), “Ứng viên” (5), “Cộng tác viên” (4, tắt); site Hà Nội (1), TP.HCM (2).

### 3.1 `CreateRoleCommandHandler` + `CreateRoleValidator`

**File**: `HR.UnitTests/UserRoles/RoleManagementTests.cs`   **Phụ thuộc mock**: `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-001` | `CreateRole_TrungTen_NemConflict` | Tên “Quản lý” đã có | `ConflictException` `ROLE_NAME_DUPLICATE` | [BR-01] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CreateRole_TrungTen_NemConflict` |
| `RBAC-UT-002` | `CreateRole_CapCaoHonNguoiTao_NemForbidden` | MinRoleLevel 2, tạo cấp 0 | `ForbiddenException` `ROLE_LEVEL_INVALID`; không thêm vai trò | [BR-03] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CreateRole_CapCaoHonNguoiTao_NemForbidden` |
| `RBAC-UT-003` | `CreateRole_HopLe_TaoVaiTroDangHoatDongVaGhiLog` | Hợp lệ | `IsActive=true`; log ROLE_CREATED với `NewValue` = tên, `Username` người tạo | [BR-09] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CreateRole_HopLe_TaoVaiTroDangHoatDongVaGhiLog` |
| `RBAC-UT-004` | `CreateRole_CungCapVoiNguoiTao_DuocPhep` | MinRoleLevel 2, tạo cấp 2 | Thành công (biên) | [BR-03] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CreateRole_CungCapVoiNguoiTao_DuocPhep` |
| `RBAC-UT-005` | `CreateRole_KhongCoUsername_LogGhiSystem` | `Username = null` | Log `Username = "system"` | [BR-09] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CreateRole_KhongCoUsername_LogGhiSystem` |
| `RBAC-UT-006` | `CreateRoleValidator_DoDaiTen` | [Theory] `""` lỗi; `"A"` lỗi; `"HR"` hợp lệ | Đúng kết quả | [BR-01] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CreateRoleValidator_DoDaiTen` |
| `RBAC-UT-007` | `CreateRoleValidator_TenQua100KyTu_BaoLoi` | 101 ký tự | Lỗi `Name` | [BR-01] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CreateRoleValidator_TenQua100KyTu_BaoLoi` |

### 3.2 `UpdateRoleCommandHandler` + `UpdateRoleValidator`

**File**: `HR.UnitTests/UserRoles/RoleManagementTests.cs`, `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs`   **Phụ thuộc mock**: `ICurrentUserService`, `ISessionValidationService`, `IRealtimeUserNotifier`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-008` | `UpdateRole_KhongTonTai_NemNotFound` | Id lạ | `ROLE_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_KhongTonTai_NemNotFound` |
| `RBAC-UT-009` | `UpdateRole_VaiTroSuperAdmin_KhongAiDuocSua` | Kể cả Super Admin sửa “Super Admin” | `ROLE_SYSTEM_PROTECTED` | [BR-02] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_VaiTroSuperAdmin_KhongAiDuocSua` |
| `RBAC-UT-010` | `UpdateRole_SuaVaiTroCapCaoHonMinh_NemForbidden` | MinRoleLevel 3 sửa vai trò cấp 2 | `ROLE_LEVEL_INVALID` | [BR-03] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_SuaVaiTroCapCaoHonMinh_NemForbidden` |
| `RBAC-UT-011` | `UpdateRole_NangCapVaiTroCaoHonMinh_NemForbidden` | Đặt `Level` mới < MinRoleLevel | `ROLE_LEVEL_INVALID` | [BR-03] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_NangCapVaiTroCaoHonMinh_NemForbidden` |
| `RBAC-UT-012` | `UpdateRole_TrungTenVaiTroKhac_NemConflict` | Tên của vai trò khác | `ROLE_NAME_DUPLICATE` | [BR-01] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_TrungTenVaiTroKhac_NemConflict` |
| `RBAC-UT-013` | `UpdateRole_ChiDoiTenVaMoTa_GhiLogKhongDongBoQuyen` | Đổi tên + mô tả | Log ROLE_UPDATED (cũ → mới); không bump, không notify | [BR-09] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_ChiDoiTenVaMoTa_GhiLogKhongDongBoQuyen` |
| `RBAC-UT-014` | `UpdateRole_DoiCap_GhiLogVaTangPhienBanQuyenThanhVien` | Đổi cấp | Log `Level a → Level b`; thành viên `PermissionsVersion+1` | [BR-08] [BR-09] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_DoiCap_GhiLogVaTangPhienBanQuyenThanhVien` |
| `RBAC-UT-015` | `UpdateRole_VoHieuHoa_XoaQuyenKeThuaVaTangPhienBanQuyenThanhVien` | Tắt vai trò có thành viên | Log ROLE_DEACTIVATED; quyền kế thừa của vai trò bị xoá khỏi `user_permissions`; bump; notify | [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::UpdateRole_VoHieuHoa_XoaQuyenKeThuaVaTangPhienBanQuyenThanhVien` |
| `RBAC-UT-016` | `UpdateRole_KichHoatLaiVaiTro_GhiLogActivatedVaCapLaiQuyen` | Bật lại | Log ROLE_ACTIVATED; quyền kế thừa được cấp lại | [BR-08] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_KichHoatLaiVaiTro_GhiLogActivatedVaCapLaiQuyen` |
| `RBAC-UT-017` | `UpdateRole_ThanhVienQuaVaiTroChinh_CungDuocDongBo` | User chỉ có `RoleId` = vai trò (không có UserRole), vai trò bị tắt | User đó cũng bị bump/notify (`GetRoleMemberIdsAsync` tính vai trò chính) | [BR-08] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRole_ThanhVienQuaVaiTroChinh_CungDuocDongBo` |
| `RBAC-UT-018` | `UpdateRoleValidator_IdVaTenKhongHopLe_BaoHaiLoi` | Id 0, tên rỗng | 2 lỗi | [BR-01] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::UpdateRoleValidator_IdVaTenKhongHopLe_BaoHaiLoi` |

### 3.3 `DeleteRoleCommandHandler`

**File**: `HR.UnitTests/UserRoles/RoleManagementTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-019` | `DeleteRole_KhongTonTai_NemNotFound` | Id lạ | `ROLE_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::DeleteRole_KhongTonTai_NemNotFound` |
| `RBAC-UT-020` | `DeleteRole_SuperAdmin_NemForbidden` | Xoá “Super Admin” | `ROLE_SYSTEM_PROTECTED` | [BR-02] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::DeleteRole_SuperAdmin_NemForbidden` |
| `RBAC-UT-021` | `DeleteRole_VaiTroKhongThapHonCapMinh_NemForbidden` | [Theory] cùng cấp 3; cấp 2 (cao hơn) — người xoá cấp 3 | `ROLE_LEVEL_INVALID` | [BR-03] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::DeleteRole_VaiTroKhongThapHonCapMinh_NemForbidden` |
| `RBAC-UT-022` | `DeleteRole_DangCoNhanVien_NemConflict` | Có UserRole | `ROLE_HAS_USERS`; vai trò vẫn bật | [BR-06] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::DeleteRole_DangCoNhanVien_NemConflict` |
| `RBAC-UT-023` | `DeleteRole_KhongConNhanVien_XoaMemVaGhiLog` | Không thành viên | `IsActive=false`; log ROLE_DELETED | [BR-06] [BR-09] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::DeleteRole_KhongConNhanVien_XoaMemVaGhiLog` |
| `RBAC-UT-024` | `DeleteRole_ConNguoiDungNhanLamVaiTroChinh_NemConflict` | Không UserRole nhưng có user `RoleId` = vai trò | `ROLE_HAS_USERS` (không để user mất vai trò chính) — xem mục 9 | [BR-06] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::DeleteRole_ConNguoiDungNhanLamVaiTroChinh_NemConflict` |

### 3.4 `AssignRolePermissionsCommandHandler`

**File**: `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs`, `HR.UnitTests/UserRoles/RoleManagementTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-025` | `AssignRolePermissions_VaiTroSuperAdmin_NemForbidden` | Vai trò Super Admin | `ROLE_SYSTEM_PROTECTED` | [BR-02] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignRolePermissions_VaiTroSuperAdmin_NemForbidden` |
| `RBAC-UT-026` | `AssignRolePermissions_NguoiThaoTacTuPhanQuyenChoVaiTroCungCap_NemForbidden` | Người cấp 2 phân quyền vai trò cấp 2 | `ROLE_LEVEL_INVALID` | [BR-03] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignRolePermissions_NguoiThaoTacTuPhanQuyenChoVaiTroCungCap_NemForbidden` |
| `RBAC-UT-027` | `AssignRolePermissions_QuyenKhongTonTai_NemNotFound` | PermissionId lạ | `PERMISSION_NOT_FOUND`; ma trận cũ giữ nguyên | [BR-07] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignRolePermissions_QuyenKhongTonTai_NemNotFound` |
| `RBAC-UT-028` | `AssignRolePermissions_VaiTroKhongTonTai_NemNotFound` | RoleId lạ | `ROLE_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignRolePermissions_VaiTroKhongTonTai_NemNotFound` |
| `RBAC-UT-029` | `AssignRolePermissions_ThayDoiQuyen_DongBoQuyenVaTangPhienBanQuyenThanhVien` | Thêm 1, bớt 1 quyền | RolePermission thay toàn bộ; log PERMISSION_ASSIGNED (`id#scope`) + PERMISSION_REVOKED; `user_permissions` thành viên dựng lại; bump; notify | [BR-07] [BR-08] [BR-09] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignRolePermissions_ThayDoiQuyen_DongBoQuyenVaTangPhienBanQuyenThanhVien` |
| `RBAC-UT-030` | `AssignRolePermissions_GuiLaiDungBoQuyenCu_KhongGhiLogKhongDongBoQuyen` | Cùng bộ quyền | Không log, không bump | [BR-07] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignRolePermissions_GuiLaiDungBoQuyenCu_KhongGhiLogKhongDongBoQuyen` |
| `RBAC-UT-031` | `AssignRolePermissions_VaiTroChuaCoThanhVien_LuuQuyenKhongBaoAi` | Vai trò không thành viên | Lưu quyền; notify không được gọi với user nào | [BR-07] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignRolePermissions_VaiTroChuaCoThanhVien_LuuQuyenKhongBaoAi` |
| `RBAC-UT-032` | `AssignRolePermissions_ChiDoiDataScope_GhiLogVaDongBo` | Cùng quyền, đổi OWN → ALL | Tính là thay đổi: log + bump | [BR-07] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignRolePermissions_ChiDoiDataScope_GhiLogVaDongBo` |
| `RBAC-UT-033` | `AssignRolePermissions_TrungLapTrongRequest_LuuMotDong` | Request lặp 1 quyền cùng scope 2 lần | Chỉ 1 RolePermission | [BR-07] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignRolePermissions_TrungLapTrongRequest_LuuMotDong` |

### 3.5 `CloneRoleCommandHandler` + `CloneRoleValidator`

**File**: `HR.UnitTests/UserRoles/RoleManagementTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-034` | `CloneRole_VaiTroNguonKhongTonTai_NemNotFound` | Id lạ | `SOURCE_ROLE_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CloneRole_VaiTroNguonKhongTonTai_NemNotFound` |
| `RBAC-UT-035` | `CloneRole_NguonCapCaoHonMinh_NemForbidden` | Người cấp 3 nhân bản vai trò cấp 2 | `ROLE_LEVEL_INVALID` | [BR-03] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CloneRole_NguonCapCaoHonMinh_NemForbidden` |
| `RBAC-UT-036` | `CloneRole_SaoChepCapVaToanBoQuyenVaGhiLog` | Hợp lệ | Vai trò mới cùng cấp, đủ RolePermission + DataScope, mô tả `Clone from …`, log ROLE_CLONED | [BR-09] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CloneRole_SaoChepCapVaToanBoQuyenVaGhiLog` |
| `RBAC-UT-037` | `CloneRole_TenMoiTrungVaiTroCoSan_NemConflict` | `NewName` = “Quản lý” | `ConflictException` `ROLE_NAME_DUPLICATE`; không tạo vai trò | [BR-01] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CloneRole_TenMoiTrungVaiTroCoSan_NemConflict` |
| `RBAC-UT-038` | `CloneRoleValidator_NguonVaTenMoiKhongHopLe_BaoHaiLoi` | SourceRoleId 0, tên rỗng | 2 lỗi | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::CloneRoleValidator_NguonVaTenMoiKhongHopLe_BaoHaiLoi` |

### 3.6 `AssignUserRolesCommandHandler`

**File**: `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs`, `HR.UnitTests/UserRoles/RoleManagementTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-039` | `AssignUserRoles_NhanVienKhongTonTai_NemNotFound` | UserId lạ | `USER_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUserRoles_NhanVienKhongTonTai_NemNotFound` |
| `RBAC-UT-040` | `AssignUserRoles_PhamViSiteGanChoNhanVienChiNhanhKhac_NemForbidden` | Scope SITE, user site khác | `ForbiddenException` | [BR-11] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUserRoles_PhamViSiteGanChoNhanVienChiNhanhKhac_NemForbidden` |
| `RBAC-UT-041` | `AssignUserRoles_DanhSachRong_NemValidation` | `RoleIds = []` | `ValidationException` key `RoleIds` | [BR-05] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUserRoles_DanhSachRong_NemValidation` |
| `RBAC-UT-042` | `AssignUserRoles_VaiTroKhongTonTai_NemNotFound` | Id vai trò lạ | `ROLE_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_VaiTroKhongTonTai_NemNotFound` |
| `RBAC-UT-043` | `AssignUserRoles_GanVaiTroCapCaoHonMinh_NemForbidden` | Người cấp 2 gán Super Admin | `ROLE_LEVEL_INVALID` | [BR-04] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_GanVaiTroCapCaoHonMinh_NemForbidden` |
| `RBAC-UT-044` | `AssignUserRoles_NguoiCapThapDoiVaiTroNguoiCapCao_NemForbidden` | Người cấp 2 đổi vai trò Super Admin | `ROLE_LEVEL_INVALID` | [BR-04] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_NguoiCapThapDoiVaiTroNguoiCapCao_NemForbidden` |
| `RBAC-UT-045` | `AssignUserRoles_DoiVaiTro_CapNhatVaiTroChinhVaQuyenKeThua` | Gỡ vai trò chính | `RoleId` = vai trò cao nhất mới; `user_permissions` theo vai trò mới | [BR-05] [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_DoiVaiTro_CapNhatVaiTroChinhVaQuyenKeThua` |
| `RBAC-UT-046` | `AssignUserRoles_DoiVaiTro_TangPhienBanQuyenGiuPhienVaRefreshToken` | User có phiên + refresh token | `PermissionsVersion+1`; phiên và token KHÔNG bị thu hồi; cache phiên xoá | [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_DoiVaiTro_TangPhienBanQuyenGiuPhienVaRefreshToken` |
| `RBAC-UT-047` | `AssignUserRoles_KhongDoiGi_KhongTangPhienBanQuyen` | Cùng bộ vai trò | Không bump, không notify | [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_KhongDoiGi_KhongTangPhienBanQuyen` |
| `RBAC-UT-048` | `AssignUserRoles_DoiVaiTro_GhiAuditLogGanVaThuHoi` | Thêm + gỡ | Log USER_ASSIGNED (NewValue `User #id (email)`) + USER_REVOKED | [BR-09] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_DoiVaiTro_GhiAuditLogGanVaThuHoi` |
| `RBAC-UT-049` | `AssignUserRoles_GiuNguyenQuyenGanRiengIsCustom` | User có quyền `IsCustom=true` | Quyền riêng giữ nguyên sau đồng bộ | [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUserRoles_GiuNguyenQuyenGanRiengIsCustom` |
| `RBAC-UT-050` | `AssignUserRoles_NguoiDichCoVaiTroCapCaoDaTat_DuocPhep` | Đích có vai trò cấp 0 nhưng đang tắt; người thao tác cấp 2 | Được phép (EnsureCanManageUser chỉ tính vai trò đang bật) | [BR-04] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUserRoles_NguoiDichCoVaiTroCapCaoDaTat_DuocPhep` |

### 3.7 `AssignUsersToRoleCommandHandler`

**File**: `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs`, `HR.UnitTests/UserRoles/RoleManagementTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-051` | `AssignUsersToRole_VaiTroKhongTonTai_NemNotFound` | RoleId lạ | `ROLE_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUsersToRole_VaiTroKhongTonTai_NemNotFound` |
| `RBAC-UT-052` | `AssignUsersToRole_VaiTroCapCaoHonMinh_NemForbidden` | Người cấp 2 gán vào Super Admin | `ROLE_LEVEL_INVALID` | [BR-04] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUsersToRole_VaiTroCapCaoHonMinh_NemForbidden` |
| `RBAC-UT-053` | `AssignUsersToRole_GoVaiTroCuoiCung_NemConflict` | Gỡ người chỉ còn vai trò này | `ConflictException` `USER_LAST_ROLE` | [BR-05] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUsersToRole_GoVaiTroCuoiCung_NemConflict` |
| `RBAC-UT-054` | `AssignUsersToRole_GoVaiTroChinh_ChuyenVaiTroChinhSangVaiTroConLai` | Vai trò bị gỡ là vai trò chính | `RoleId` = vai trò còn lại cấp cao nhất | [BR-05] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUsersToRole_GoVaiTroChinh_ChuyenVaiTroChinhSangVaiTroConLai` |
| `RBAC-UT-055` | `AssignUsersToRole_ThemThanhVien_GhiAuditLog` | Thêm 2 người | 2 log USER_ASSIGNED; bump + notify 2 người | [BR-08] [BR-09] | ✅ `HR.UnitTests/UserRoles/RbacCommandHandlersTests.cs::AssignUsersToRole_ThemThanhVien_GhiAuditLog` |
| `RBAC-UT-056` | `AssignUsersToRole_PhamViSite_ChiThayDoiThanhVienChiNhanhMinh` | Scope SITE; request bỏ thành viên site khác và thêm user site khác | Thành viên site khác giữ nguyên; user site khác không được thêm | [BR-11] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUsersToRole_PhamViSite_ChiThayDoiThanhVienChiNhanhMinh` |
| `RBAC-UT-057` | `AssignUsersToRole_KhongThayDoi_KhongDongBoQuyen` | Cùng danh sách | Không bump | [BR-08] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUsersToRole_KhongThayDoi_KhongDongBoQuyen` |
| `RBAC-UT-058` | `AssignUsersToRole_GoNguoiCapCaoHon_NemForbidden` | Người cấp 2 gỡ Super Admin khỏi vai trò cấp 3 mà Super Admin đang có | `ROLE_LEVEL_INVALID`; không thay đổi | [BR-04] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUsersToRole_GoNguoiCapCaoHon_NemForbidden` |
| `RBAC-UT-059` | `AssignUsersToRole_UserIdKhongTonTai_BoQua` | Danh sách có id lạ | Bỏ qua id lạ, không lỗi | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::AssignUsersToRole_UserIdKhongTonTai_BoQua` |

### 3.8 Query handlers (`GetRoles`, `GetRoleById`, `GetPermissionTree`, `GetUserRoles`, `GetUserPermissionSummary`, `GetRoleChangeLogs`, `GetRoleLevels`)

**File**: `HR.UnitTests/UserRoles/RoleManagementTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-060` | `GetRoles_TimKiemTheoTenHoacMoTaVaLocTrangThai` | `Search` theo tên/mô tả, `IsActive=false` | Đúng tập; sắp theo tên | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoles_TimKiemTheoTenHoacMoTaVaLocTrangThai` |
| `RBAC-UT-061` | `GetRoles_DemNhanVienTheoPhamViSite` | Scope SITE | `UserCount` chỉ đếm thành viên site mình; `PermissionCount` | [BR-11] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoles_DemNhanVienTheoPhamViSite` |
| `RBAC-UT-062` | `GetRoles_ThamSoPhanTrangKhongHopLe_DuocChuanHoa` | [Theory] page 0 / -1; pageSize 0 / 5000 | page ≥ 1, pageSize 1–200 (như GetUsers), không ném lỗi | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoles_ThamSoPhanTrangKhongHopLe_DuocChuanHoa` |
| `RBAC-UT-063` | `GetRoleById_KhongTonTai_TraVeNull` | Id lạ | `null` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoleById_KhongTonTai_TraVeNull` |
| `RBAC-UT-064` | `GetRoleById_TraVeCapQuyenVaSoNhanVien` | Vai trò có quyền + thành viên | `LevelName`, danh sách `RolePermissionDto(code, scope)`, `UserCount`, `IsSystemRole=false` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoleById_TraVeCapQuyenVaSoNhanVien` |
| `RBAC-UT-065` | `GetRoleById_SuperAdminLaVaiTroHeThong_DemTheoSite` | Super Admin, scope SITE | `IsSystemRole=true`; đếm theo site | [BR-02] [BR-11] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoleById_SuperAdminLaVaiTroHeThong_DemTheoSite` |
| `RBAC-UT-066` | `GetPermissionTree_DungCayMenuModuleVaHanhDong` | Menu gốc → menu con → quyền gắn menu | Gốc `MENU`, con `MODULE`, quyền `ACTION` (không icon, không con); thứ tự `SortOrder` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetPermissionTree_DungCayMenuModuleVaHanhDong` |
| `RBAC-UT-067` | `GetPermissionTree_QuyenKhongGanMenu_KhongXuatHien` | Permission `MenuId = null` | Không có trong cây (xem mục 9) | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetPermissionTree_QuyenKhongGanMenu_KhongXuatHien` |
| `RBAC-UT-068` | `GetUserRoles_KhongTonTai_NemNotFound` | UserId lạ | `USER_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetUserRoles_KhongTonTai_NemNotFound` |
| `RBAC-UT-069` | `GetUserRoles_PhamViSiteXemNhanVienChiNhanhKhac_NemForbidden` | Scope SITE, user site khác | `ForbiddenException` | [BR-11] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetUserRoles_PhamViSiteXemNhanVienChiNhanhKhac_NemForbidden` |
| `RBAC-UT-070` | `GetUserRoles_TraVeDanhSachVaiTro` | User 2 vai trò | 2 RoleId | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetUserRoles_TraVeDanhSachVaiTro` |
| `RBAC-UT-071` | `GetPermissionSummary_KhongTonTai_NemNotFound` | UserId lạ | `USER_NOT_FOUND` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetPermissionSummary_KhongTonTai_NemNotFound` |
| `RBAC-UT-072` | `GetPermissionSummary_PhamViSiteChiNhanhKhac_NemForbidden` | Scope SITE | `ForbiddenException` | [BR-11] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetPermissionSummary_PhamViSiteChiNhanhKhac_NemForbidden` |
| `RBAC-UT-073` | `GetPermissionSummary_GopQuyenTuCacVaiTroBoQuaVaiTroDaTat` | 2 vai trò bật + 1 tắt chung quyền | Gộp theo mã, DataScope rộng nhất, `GrantedByRoles` chỉ vai trò bật | [BR-10] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetPermissionSummary_GopQuyenTuCacVaiTroBoQuaVaiTroDaTat` |
| `RBAC-UT-074` | `GetPermissionSummary_TinhCaVaiTroChinhVaBoQuaQuyenTat` | User chỉ có vai trò chính (không UserRole); 1 quyền `IsActive=false` | Có quyền của vai trò chính; không có quyền đã tắt (thống nhất với `GetEffectivePermissionCodesAsync`) | [BR-10] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetPermissionSummary_TinhCaVaiTroChinhVaBoQuaQuyenTat` |
| `RBAC-UT-075` | `GetRoleChangeLogs_ChiLogCuaVaiTroMoiNhatTruoc` | Log của 2 vai trò | Chỉ của vai trò hỏi, mới nhất trước | [BR-09] | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoleChangeLogs_ChiLogCuaVaiTroMoiNhatTruoc` |
| `RBAC-UT-076` | `GetRoleLevels_SapXepTheoCap` | 5 cấp | Tăng dần theo `Level` | — | ✅ `HR.UnitTests/UserRoles/RoleManagementTests.cs::GetRoleLevels_SapXepTheoCap` |

### 3.9 `RbacChangeHelper`

**File đề xuất**: `HR.UnitTests/UserRoles/RbacChangeHelperTests.cs` (helper `internal` — cần `InternalsVisibleTo("HR.UnitTests")` hoặc test gián tiếp qua handler)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-077` | `EnsureCanManageUser_SuperAdmin_LuonDuocPhep` | `IsSuperAdmin=true`, đích cấp 0 | Không ném | [BR-04] | ✅ `HR.UnitTests/UserRoles/RbacChangeHelperTests.cs::EnsureCanManageUser_SuperAdmin_LuonDuocPhep` |
| `RBAC-UT-078` | `EnsureCanManageUser_DichCungCap_DuocPhep` | Người thao tác cấp 2, đích cấp 2 | Không ném (biên) | [BR-04] | ✅ `HR.UnitTests/UserRoles/RbacChangeHelperTests.cs::EnsureCanManageUser_DichCungCap_DuocPhep` |
| `RBAC-UT-079` | `EnsureCanManageUser_DichKhongConVaiTroDangBat_DuocPhep` | Mọi vai trò của đích đều tắt | Không ném (`targetLevel = null`) | [BR-04] | ✅ `HR.UnitTests/UserRoles/RbacChangeHelperTests.cs::EnsureCanManageUser_DichKhongConVaiTroDangBat_DuocPhep` |
| `RBAC-UT-080` | `GetRoleMemberIds_GopUserRolesVaVaiTroChinhKhongTrung` | User A qua UserRole, B qua RoleId, C cả hai | `[A, B, C]` không trùng | [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacChangeHelperTests.cs::GetRoleMemberIds_GopUserRolesVaVaiTroChinhKhongTrung` |
| `RBAC-UT-081` | `ApplyPermissionChange_DanhSachRong_ChiLuuKhongBaoAi` | `userIds = []` | `SaveChanges` gọi; không notify, không xoá cache | [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacChangeHelperTests.cs::ApplyPermissionChange_DanhSachRong_ChiLuuKhongBaoAi` |
| `RBAC-UT-082` | `ApplyPermissionChange_XoaCacheSauKhiLuu` | 2 user, 3 phiên | `InvalidateSessionCache` gọi 3 lần SAU `SaveChangesAsync`; `NotifyPermissionsChangedAsync(userIds)` 1 lần | [BR-08] | ✅ `HR.UnitTests/UserRoles/RbacChangeHelperTests.cs::ApplyPermissionChange_XoaCacheSauKhiLuu` |

### 3.10 `RolePermissionHelper`, `RoleLevelHelper`

**File**: `HR.UnitTests/Security/RolePermissionHelperTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-083` | `GetEffectivePermissionCodesAsync_NhieuVaiTro_HopQuyenCuaVaiTroDangKichHoat` | Vai trò chính + 2 phụ (1 tắt), 1 quyền tắt | Hợp quyền vai trò bật, bỏ quyền tắt, sắp xếp, không trùng | [BR-10] | ✅ `HR.UnitTests/Security/RolePermissionHelperTests.cs::GetEffectivePermissionCodesAsync_NhieuVaiTro_HopQuyenCuaVaiTroDangKichHoat` |
| `RBAC-UT-084` | `GetMinRoleLevelAsync_BoQuaVaiTroDaVoHieuHoa` | Vai trò cấp 0 đang tắt | Cấp nhỏ nhất của vai trò bật | [BR-10] | ✅ `HR.UnitTests/Security/RolePermissionHelperTests.cs::GetMinRoleLevelAsync_BoQuaVaiTroDaVoHieuHoa` |
| `RBAC-UT-085` | `GetMinRoleLevelAsync_KhongConVaiTroNaoKichHoat_TraVeCapThapNhat` | Mọi vai trò tắt | `5` | [BR-10] | ✅ `HR.UnitTests/Security/RolePermissionHelperTests.cs::GetMinRoleLevelAsync_KhongConVaiTroNaoKichHoat_TraVeCapThapNhat` |
| `RBAC-UT-086` | `GetActiveRoleNamesAsync_VaiTroChinhDungDau` | Nhiều vai trò | Vai trò chính đầu, còn lại theo tên | [BR-10] | ✅ `HR.UnitTests/Security/RolePermissionHelperTests.cs::GetActiveRoleNamesAsync_VaiTroChinhDungDau` |
| `RBAC-UT-087` | `RebuildUserPermissionsAsync_GiuQuyenRiengVaGopPhamViRongNhat` | 2 vai trò cùng quyền (OWN, SITE) + 1 quyền custom trùng (quyền, scope) | Xoá quyền kế thừa cũ; thêm 1 dòng scope SITE; không tạo trùng với custom; không gọi SaveChanges | [BR-08] [BR-10] | ✅ `HR.UnitTests/Security/RolePermissionHelperTests.cs::RebuildUserPermissionsAsync_GiuQuyenRiengVaGopPhamViRongNhat` |

### 3.11 `CurrentUserService`

**File**: `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs`; ca mới đề xuất `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs` (HttpContext giả + `RequestServices` chứa `IApplicationDbContext` InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-088` | `Candidate_ShouldNotHaveEmployerOrAdminPermissions` | [Theory] `job:manage`, `job:post`, `cv:search`, `interview:schedule`, `report:view`, `system:config` với quyền seed Ứng viên | `HasPermission = false` | [BR-12] [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs::Candidate_ShouldNotHaveEmployerOrAdminPermissions` |
| `RBAC-UT-089` | `Candidate_ShouldHaveCandidatePermissions` | [Theory] `job:apply`, `job:save`, `cv:manage`, `interview:view`, `interview:respond`, `notification:view` | `true` (qua alias) | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs::Candidate_ShouldHaveCandidatePermissions` |
| `RBAC-UT-090` | `Employer_ShouldHaveEmployerPermissions` | [Theory] 8 mã NTD | `true` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs::Employer_ShouldHaveEmployerPermissions` |
| `RBAC-UT-091` | `Employer_ShouldNotHaveAdminOnlyPermissions` | `report:view_all`, `user-role:manage` | `false` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs::Employer_ShouldNotHaveAdminOnlyPermissions` |
| `RBAC-UT-092` | `SuperAdmin_ShouldHaveAllPermissions` | `minRoleLevel = 0` | Mọi mã `true` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs::SuperAdmin_ShouldHaveAllPermissions` |
| `RBAC-UT-093` | `JwtKeyProvider_WhenKeyMissingOrShort_ShouldThrow` | `Jwt:Key` rỗng / ngắn | `InvalidOperationException` | — | ✅ `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs::JwtKeyProvider_WhenKeyMissingOrShort_ShouldThrow` |
| `RBAC-UT-094` | `HasPermission_ClaimCoPhamVi_KhopTheoTienTo` | Claim `permission = "jobs:create#SITE"`, hỏi `job:post` | `true` (alias + tiền tố `#`) | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::HasPermission_ClaimCoPhamVi_KhopTheoTienTo` |
| `RBAC-UT-095` | `HasPermission_KhongCoClaim_TraDbVaCacheTheoRequest` | Claim rỗng, DB có `user_permissions` | Lần 1 truy vấn DB, lần 2 dùng cache `HttpContext.Items` (DB không bị gọi lại) | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::HasPermission_KhongCoClaim_TraDbVaCacheTheoRequest` |
| `RBAC-UT-096` | `HasPermission_DbNemLoi_TraVeFalseKhongNemTiep` | `IApplicationDbContext` ném exception | `false` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::HasPermission_DbNemLoi_TraVeFalseKhongNemTiep` |
| `RBAC-UT-097` | `IsAdmin_TheoRoleClaimHoacAccountType` | [Theory] role `Admin`; role `Super Admin`; claim `accountType=Admin`; không có gì | `true`, `true`, `true`, `false` (kết quả cache theo request) | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::IsAdmin_TheoRoleClaimHoacAccountType` |
| `RBAC-UT-098` | `IsAdmin_DbCoVaiTroAdminDangBat_TraVeTrue` | Không claim; DB UserRole → vai trò “Admin” đang bật | `true` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::IsAdmin_DbCoVaiTroAdminDangBat_TraVeTrue` |
| `RBAC-UT-099` | `IsAdmin_VaiTroAdminHoacCap0DaTat_TraVeFalse` | DB UserRole → vai trò “Admin” (hoặc cấp 0) `IsActive=false`, không claim | `false`; `HasPermission("system:config") = false` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServicePermissionTests.cs::IsAdmin_VaiTroAdminHoacCap0DaTat_TraVeFalse` |
| `RBAC-UT-100` | `GetDataScope_UuTienDbRoiClaimRoiMacDinhOwn` | (a) DB `SITE`; (b) DB không có, claim `user:view#DEPARTMENT`; (c) không có gì; (d) Admin | `SITE`; `DEPARTMENT`; `OWN`; `ALL` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::GetDataScope_UuTienDbRoiClaimRoiMacDinhOwn` |
| `RBAC-UT-101` | `SiteId_HeaderSiteDuocPhep_DungHeader` | Claim `siteId=1`, `allowedSites="1,2"`; header `X-Site-Id: 2` | `2` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::SiteId_HeaderSiteDuocPhep_DungHeader` |
| `RBAC-UT-102` | `SiteId_HeaderSiteKhongDuocPhep_BoQuaHeader` | Header `X-Site-Id: 9`, không phải Super Admin | `1` (claim); Super Admin → `9` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::SiteId_HeaderSiteKhongDuocPhep_BoQuaHeader` |
| `RBAC-UT-103` | `AllowedSites_ClaimRongHoacSai_BoQuaGiaTriKhongHopLe` | `"1,abc,,0,3"`; claim thiếu | `[1,3]`; rỗng | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::AllowedSites_ClaimRongHoacSai_BoQuaGiaTriKhongHopLe` |
| `RBAC-UT-104` | `MinRoleLevel_KhongCoClaim_MacDinh5VaKhongPhaiSuperAdmin` | Không claim | `5`, `IsSuperAdmin=false`; `SessionId` lấy `sid` rồi `jti` | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::MinRoleLevel_KhongCoClaim_MacDinh5VaKhongPhaiSuperAdmin` |

### 3.12 Hạ tầng phân quyền API (`PermissionAuthorizationHandler`, `PermissionPolicyProvider`, `PermissionRequirement`, `RequirePermissionAttribute`, quy ước controller)

**File**: `HR.UnitTests/Security/Authorization/PermissionAuthorizationHandlerTests.cs`, `HR.UnitTests/Security/Authorization/PermissionPolicyProviderTests.cs`, `HR.UnitTests/Security/Authorization/AuthorizationConventionTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-105` | `HandleAsync_CoQuyenYeuCau_Succeed` | User có quyền | `Succeed` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionAuthorizationHandlerTests.cs::HandleAsync_CoQuyenYeuCau_Succeed` |
| `RBAC-UT-106` | `HandleAsync_ThieuQuyen_KhongSucceed` | Thiếu quyền | Không succeed (→ 403), ghi log cảnh báo | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionAuthorizationHandlerTests.cs::HandleAsync_ThieuQuyen_KhongSucceed` |
| `RBAC-UT-107` | `HandleAsync_NhieuMaQuyen_ChiCanCoMotQuyenLaDu` | 2 mã, có 1 | `Succeed` (OR) | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionAuthorizationHandlerTests.cs::HandleAsync_NhieuMaQuyen_ChiCanCoMotQuyenLaDu` |
| `RBAC-UT-108` | `HandleAsync_ChuaDangNhap_KhongSucceedVaKhongTraQuyen` | Chưa xác thực | Không succeed, `HasPermission` không được gọi (→ 401) | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionAuthorizationHandlerTests.cs::HandleAsync_ChuaDangNhap_KhongSucceedVaKhongTraQuyen` |
| `RBAC-UT-109` | `PermissionRequirement_KhongCoMaQuyenHopLe_NemArgumentException` | [Theory] rỗng; `""`; `" ", ""` | `ArgumentException` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionAuthorizationHandlerTests.cs::PermissionRequirement_KhongCoMaQuyenHopLe_NemArgumentException` |
| `RBAC-UT-110` | `PermissionRequirement_MaTrungLapVaKhoangTrang_DuocChuanHoa` | Mã trùng, có khoảng trắng | Trim + distinct | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionAuthorizationHandlerTests.cs::PermissionRequirement_MaTrungLapVaKhoangTrang_DuocChuanHoa` |
| `RBAC-UT-111` | `RequirePermissionAttribute_NhieuMaQuyen_SinhTenPolicyDung` | 2 mã | `Permission:a\|b` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionPolicyProviderTests.cs::RequirePermissionAttribute_NhieuMaQuyen_SinhTenPolicyDung` |
| `RBAC-UT-112` | `RequirePermissionAttribute_KhongCoMaQuyen_NemArgumentException` | Không mã | `ArgumentException` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionPolicyProviderTests.cs::RequirePermissionAttribute_KhongCoMaQuyen_NemArgumentException` |
| `RBAC-UT-113` | `GetPolicyAsync_TenPolicyPermission_TraVePolicyYeuCauDangNhapVaQuyen` | Tên policy hợp lệ | Policy có `DenyAnonymousAuthorizationRequirement` + `PermissionRequirement` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionPolicyProviderTests.cs::GetPolicyAsync_TenPolicyPermission_TraVePolicyYeuCauDangNhapVaQuyen` |
| `RBAC-UT-114` | `GetPolicyAsync_PolicyKhacDaDangKy_DungProviderMacDinh` | Policy thường | Từ provider mặc định | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionPolicyProviderTests.cs::GetPolicyAsync_PolicyKhacDaDangKy_DungProviderMacDinh` |
| `RBAC-UT-115` | `GetPolicyAsync_TenPolicyKhongHopLe_TraVeNull` | [Theory] `KhongTonTai`, `Permission:`, `Permission:\|` | `null` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/PermissionPolicyProviderTests.cs::GetPolicyAsync_TenPolicyKhongHopLe_TraVeNull` |
| `RBAC-UT-116` | `MoiAction_DeuKhaiBaoPhanQuyenTuongMinh` | Reflection mọi controller | Mỗi action có `[Authorize]`/`[RequirePermission]`/`[AllowAnonymous]` (trực tiếp hoặc ở class) | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/AuthorizationConventionTests.cs::MoiAction_DeuKhaiBaoPhanQuyenTuongMinh` |
| `RBAC-UT-117` | `RequirePermission_MaQuyenDungQuyUocTaiNguyenHanhDong` | Mọi mã | Dạng `tainguyen:hanhdong` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/AuthorizationConventionTests.cs::RequirePermission_MaQuyenDungQuyUocTaiNguyenHanhDong` |
| `RBAC-UT-118` | `ActionCoRequirePermission_KhongDongThoiAllowAnonymous` | Mọi action | Không vừa `[RequirePermission]` vừa `[AllowAnonymous]` | [BR-12] | ✅ `HR.UnitTests/Security/Authorization/AuthorizationConventionTests.cs::ActionCoRequirePermission_KhongDongThoiAllowAnonymous` |

### 3.13 `UserPermissionsHelper` (Infrastructure)

**File đề xuất**: `HR.UnitTests/Security/UserPermissionsHelperTests.cs`   **Phụ thuộc**: `ApplicationDbContext` InMemory

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-119` | `SyncUserPermissions_KhongCoVaiTroDangBat_KhongThayDoi` | User chỉ có vai trò tắt | Return sớm; `user_permissions` giữ nguyên | [BR-08] | ✅ `HR.UnitTests/Security/UserPermissionsHelperTests.cs::SyncUserPermissions_KhongCoVaiTroDangBat_KhongThayDoi` |
| `RBAC-UT-120` | `SyncUserPermissions_DungLaiQuyenKeThuaGiuQuyenRieng` | 2 vai trò bật, 1 quyền custom | Quyền kế thừa mới (scope rộng nhất), custom giữ, không trùng custom | [BR-08] | ✅ `HR.UnitTests/Security/UserPermissionsHelperTests.cs::SyncUserPermissions_DungLaiQuyenKeThuaGiuQuyenRieng` |
| `RBAC-UT-121` | `SyncRoleUsersPermissions_DongBoMoiThanhVienCuaVaiTro` | Vai trò 3 thành viên | Cả 3 được đồng bộ | [BR-08] | ✅ `HR.UnitTests/Security/UserPermissionsHelperTests.cs::SyncRoleUsersPermissions_DongBoMoiThanhVienCuaVaiTro` |
| `RBAC-UT-122` | `SyncAllUsersPermissions_XoaKeThuaCuVaDungLaiChoMoiUser` | 3 user, vai trò bật/tắt, custom | Kế thừa cũ bị xoá; chỉ vai trò bật; custom giữ; `UserId > 0` | [BR-08] | ✅ `HR.UnitTests/Security/UserPermissionsHelperTests.cs::SyncAllUsersPermissions_XoaKeThuaCuVaDungLaiChoMoiUser` |

### 3.14 `ApplicationDbContext.SaveChangesAsync` (hạ tầng dùng chung)

**File đề xuất**: `HR.UnitTests/Security/ApplicationDbContextSaveChangesTests.cs`   **Phụ thuộc**: `ApplicationDbContext` InMemory

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `RBAC-UT-123` | `SaveChanges_ThemEntityIsActiveFalse_GiuNguyenFalse` | Thêm `Role { IsActive = false }`, `Menu { IsActive = false }`, `Permission { IsActive = false }` | Sau khi lưu vẫn `IsActive = false` | [BR-14] | ✅ `HR.UnitTests/Infrastructure/ApplicationDbContextAuditTests.cs::SaveChanges_ThemEntityIsActiveFalse_GiuNguyenFalse` |
| `RBAC-UT-124` | `SaveChanges_ThemEntityKhongGanIsActive_MacDinhTheoEntity` | Thêm entity mặc định `IsActive = true` | `true` | [BR-14] | ✅ `HR.UnitTests/Security/ApplicationDbContextSaveChangesTests.cs::SaveChanges_ThemEntityKhongGanIsActive_MacDinhTheoEntity` |
| `RBAC-UT-125` | `SaveChanges_ThemMoi_GanCreatedAtVaUpdatedAt` | `CreatedAt = default` | `CreatedAt`, `UpdatedAt` ≈ now; sửa → chỉ `UpdatedAt` đổi | — | ✅ `HR.UnitTests/Security/ApplicationDbContextSaveChangesTests.cs::SaveChanges_ThemMoi_GanCreatedAtVaUpdatedAt` |
| `RBAC-UT-126` | `SaveChanges_LoiLuu_KhongGhiGiaTriNhayCamRaConsole` | Ép lỗi khi thêm User có `PasswordHash`, `PasswordResetToken` | Exception được ném lại; log không chứa hash/token (chỉ tên entity + khoá) | — | ✅ `HR.UnitTests/Security/ApplicationDbContextSaveChangesTests.cs::SaveChanges_LoiLuu_KhongGhiGiaTriNhayCamRaConsole` |
| `RBAC-UT-127` | `AllowedSites_LuonGomSiteChinhTrongClaim` | Claim `siteId = 1`, `allowedSites` rỗng / `2,3`; `siteId = 0` | `AllowedSites` luôn có site chính (1 / 2,3,1); không trùng lặp; `siteId = 0` → rỗng (BUG-RBAC-12) | [BR-13] | ✅ `HR.UnitTests/Security/CurrentUserServiceScopeTests.cs::AllowedSites_LuonGomSiteChinhTrongClaim` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL 8), `TestDatabaseHelper` seed `Super Admin` (0), `Nhà tuyển dụng` (2), `Ứng viên` (5), đầy đủ permission seed (`DataSeeder`); thêm vai trò “Quản trị chi nhánh” (2) có `user-role:view`, `user-role:manage`, `user-role:assign` để thử phân cấp. Client: `CreateClientForUserAsync(id)`, `CreateAnonymousClient()`; luồng token thật dùng `/auth/login`.
**File**: có sẵn `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs`, `RoleChangeIntegrationTests.cs`, `PermissionCatalogIntegrationTests.cs`, `TenantIsolationIntegrationTests.cs`; ca mới đề xuất `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs`, `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs`.

### 4.1 `GET /api/v1/roles` — permission `user-role:view` | `user:view` | `user:create` | `user:update` | `user-role:assign`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `RBAC-IT-001` | Ma trận | Ứng viên / NTD / Super Admin | `403` / `403` / được phép | [BR-12] | ✅ `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` |
| `RBAC-IT-002` | Lọc + phân trang | `?search=tuyển&isActive=true&page=1&pageSize=5` | `200`, `data.items` khớp, `meta.total` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayVaiTro_LocVaPhanTrang_TraVeDung` |
| `RBAC-IT-003` | Phân trang không hợp lệ | `?page=0&pageSize=0` | `200`, chuẩn hoá (không `500`) | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayVaiTro_PhanTrangKhongHopLe_DuocChuanHoa` |
| `RBAC-IT-004` | Chưa đăng nhập | — | `401` | [BR-12] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayVaiTro_ChuaDangNhap_TraVe401` |

### 4.2 `GET /api/v1/roles/levels` — cùng quyền với 4.1

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-005` | Lấy cấp | Super Admin | `200`, sắp tăng dần theo `level` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayCapVaiTro_TraVeDanhSachSapXep` |
| `RBAC-IT-006` | Thiếu quyền / chưa đăng nhập | Ứng viên; ẩn danh | `403`; `401` | [BR-12] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayCapVaiTro_KhongDuQuyen_TraVe403Va401` |

### 4.3 `GET /api/v1/roles/{id}` — cùng quyền với 4.1

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-007` | Chi tiết Super Admin | id vai trò Super Admin | `200`, `isSystem = true`, danh sách quyền | [BR-02] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::XemVaiTro_SuperAdmin_LaVaiTroHeThong` |
| `RBAC-IT-008` | Không tồn tại | id 99999 | `404`, `ROLE_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::XemVaiTro_KhongTonTai_TraVe404` |
| `RBAC-IT-009` | Thiếu quyền | NTD | `403` | [BR-12] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::XemVaiTro_NhaTuyenDung_TraVe403` |

### 4.4 `POST /api/v1/roles` — permission `user-role:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-010` | Tạo thành công | `{name:"Thực tập", level:4}` | `201`, `Location`; DB `is_active = 1`; log ROLE_CREATED | [BR-09] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::TaoVaiTro_HopLe_TraVe201` |
| `RBAC-IT-011` | Trùng tên | Tên “Ứng viên” | `409`, `ROLE_NAME_DUPLICATE` | [BR-01] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::TaoVaiTro_TrungTen_TraVe409` |
| `RBAC-IT-012` | Cấp cao hơn mình | “Quản trị chi nhánh” tạo `level:0` | `403`, `FORBIDDEN` | [BR-03] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::TaoVaiTro_CapCaoHonMinh_TraVe403` |
| `RBAC-IT-013` | Tên 1 ký tự | `{name:"A"}` | `400`, `VALIDATION_FAILED` | [BR-01] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::TaoVaiTro_TenQuaNgan_TraVe400` |

### 4.5 `PUT /api/v1/roles/{id}` — permission `user-role:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-014` | Tắt vai trò → quyền mất trong token mới | Thành viên đăng nhập; Admin tắt vai trò phụ | `200`; sau refresh token không còn quyền của vai trò | [BR-08] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::UpdateRole_VoHieuHoaVaiTro_QuyenCuaVaiTroKhongConTrongTokenMoi` |
| `RBAC-IT-015` | Sửa Super Admin | id Super Admin | `403`, `FORBIDDEN` | [BR-02] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::SuaVaiTro_SuperAdmin_TraVe403` |
| `RBAC-IT-016` | Id không khớp | URL ≠ body | `400`, `INVALID_ID` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::SuaVaiTro_IdKhongKhop_TraVe400` |
| `RBAC-IT-017` | Không tồn tại | id 99999 | `404`, `ROLE_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::SuaVaiTro_KhongTonTai_TraVe404` |

### 4.6 `DELETE /api/v1/roles/{id}` — permission `user-role:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-018` | Xoá vai trò rỗng | Vai trò không thành viên | `200`; DB `is_active = 0`; log ROLE_DELETED | [BR-06] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::XoaVaiTro_KhongThanhVien_XoaMem` |
| `RBAC-IT-019` | Đang có người dùng | Vai trò “Ứng viên” | `409`, `ROLE_HAS_USERS` | [BR-06] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::XoaVaiTro_CoNguoiDung_TraVe409` |
| `RBAC-IT-020` | Vai trò cùng cấp | “Quản trị chi nhánh” xoá vai trò cấp 2 | `403` | [BR-03] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::XoaVaiTro_CungCap_TraVe403` |

### 4.7 `PUT /api/v1/roles/{id}/permissions` — permission `user-role:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-021` | Thu hồi quyền → thành viên mất quyền sau refresh, không phải đăng nhập lại | Thành viên đang đăng nhập | `200`; token cũ `401` `X-Auth-Reason: permissions-changed`; refresh OK, không còn quyền | [BR-07] [BR-08] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::AssignRolePermissions_ThuHoiQuyenCuaVaiTro_ThanhVienRefreshLaMatQuyenKhongCanDangNhapLai` |
| `RBAC-IT-022` | Quyền không tồn tại | `permissionId: 99999` | `404`, `PERMISSION_NOT_FOUND`; ma trận cũ giữ | [BR-07] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::PhanQuyenVaiTro_QuyenKhongTonTai_TraVe404` |
| `RBAC-IT-023` | Id không khớp | URL ≠ `roleId` trong body | `400`, `INVALID_ID` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::PhanQuyenVaiTro_IdKhongKhop_TraVe400` |
| `RBAC-IT-024` | Vai trò Super Admin | — | `403` | [BR-02] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::PhanQuyenVaiTro_SuperAdmin_TraVe403` |

### 4.8 `POST /api/v1/roles/{id}/clone` — permission `user-role:manage`, body là chuỗi JSON

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-025` | Nhân bản | Body `"Nhà tuyển dụng (bản sao)"` | `200`, `data` = id mới; quyền giống nguồn | [BR-09] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::NhanBanVaiTro_HopLe_SaoChepQuyen` |
| `RBAC-IT-026` | Tên trùng | Body `"Ứng viên"` | `409`, `ROLE_NAME_DUPLICATE` (hiện `409 DUPLICATE_ENTRY` từ unique index, sau khi đã ghi dở) | [BR-01] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::NhanBanVaiTro_TenTrung_TraVe409` |
| `RBAC-IT-027` | Nguồn không tồn tại / tên rỗng | id 99999; body `""` | `404` `SOURCE_ROLE_NOT_FOUND`; `400` `VALIDATION_FAILED` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::NhanBanVaiTro_DuLieuKhongHopLe_TraVeLoi` |

### 4.9 `GET /api/v1/roles/{id}/logs` — permission `user-role:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-028` | Lấy log | Sau khi gán vai trò | `200`, mới nhất trước, có `USER_ASSIGNED` | [BR-09] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayLogVaiTro_TraVeMoiNhatTruoc` |
| `RBAC-IT-029` | Thiếu quyền | Người chỉ có `user:view` (không `user-role:view`) | `403` | [BR-12] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayLogVaiTro_ChiCoUserView_TraVe403` |
| `RBAC-IT-030` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayLogVaiTro_ChuaDangNhap_TraVe401` |

### 4.10 `PUT /api/v1/roles/{id}/users` — permission `user-role:assign`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-031` | Gỡ vai trò cuối của người dùng | Body `[]` cho vai trò “Ứng viên” | `409`, `USER_LAST_ROLE` | [BR-05] | ✅ `HR.IntegrationTests/Authorization/RoleChangeIntegrationTests.cs::AssignUsersToRole_GoVaiTroCuoiCungCuaNguoiDung_TraVe409` |
| `RBAC-IT-032` | Thêm thành viên | Body `[id1, id2]` | `200`; DB `user_roles`; log USER_ASSIGNED | [BR-09] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::GanNguoiDungVaoVaiTro_HopLe_TraVe200` |
| `RBAC-IT-033` | Gán vào vai trò cấp cao hơn | “Quản trị chi nhánh” gán người vào Super Admin | `403` | [BR-04] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::GanNguoiDungVaoVaiTro_CapCaoHon_TraVe403` |

### 4.11 `GET /api/v1/permissions/tree` — permission `user-role:view_tree`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-034` | Ma trận | NTD / Super Admin | `403` / được phép | [BR-12] | ✅ `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` |
| `RBAC-IT-035` | Cấu trúc cây | Super Admin | `200`; nút gốc `level = MENU`, lá `ACTION` có `code` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayCayQuyen_TraVeCauTrucMenuModuleAction` |
| `RBAC-IT-036` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::LayCayQuyen_ChuaDangNhap_TraVe401` |

### 4.12 `GET /api/v1/departments`, `GET /api/v1/departments/tree`, `GET /api/v1/departments/{id}` — permission `organization:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-037` | Danh sách phẳng | 3 phòng ban (1 đã xoá) | `200`, 2 phòng ban, sắp `sortOrder`, `managerName`, con chưa xoá | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::LayPhongBan_ChiPhongBanChuaXoa` |
| `RBAC-IT-038` | Cây | Cha – con – cháu | `200`, cây lồng đúng, không có phòng ban đã xoá | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::LayCayPhongBan_TraVeCayLongNhau` |
| `RBAC-IT-039` | Chi tiết không tồn tại / đã xoá | id 99999; id đã xoá | `404`, `NOT_FOUND` | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::XemPhongBan_KhongTonTaiHoacDaXoa_TraVe404` |
| `RBAC-IT-040` | Thiếu quyền / chưa đăng nhập | Ứng viên; ẩn danh | `403`; `401` | [BR-12] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::PhongBan_KhongDuQuyen_TraVe403Va401` |

### 4.13 `POST /api/v1/departments` — `organization:create`; `PUT /api/v1/departments/{id}` — `organization:update`; `DELETE /api/v1/departments/{id}` — `organization:delete`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-041` | Tạo | `{code:"KT", name:"Kế toán", isActive:false}` | `200`; DB có bản ghi, `is_active = 0` (giữ giá trị gửi lên) | [BR-14] [BR-15] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::CreateDepartment_IsActiveFalse_GiuGiaTriGuiLen` |
| `RBAC-IT-042` | Sửa | Đổi tên, `isActive=false` | `200`, DB cập nhật | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::SuaPhongBan_HopLe_TraVe200` |
| `RBAC-IT-043` | Sửa không tồn tại / đã xoá | id 99999 | `404`, `NOT_FOUND` | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::SuaPhongBan_KhongTonTai_TraVe404` |
| `RBAC-IT-044` | Xoá phòng ban có con | Cha còn con chưa xoá | `400`, `HAS_CHILDREN` | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::XoaPhongBan_ConPhongBanCon_TraVe400` |
| `RBAC-IT-045` | Xoá phòng ban lá | — | `200`; `deleted_at` có giá trị; không còn trong danh sách | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::XoaPhongBan_PhongBanLa_XoaMem` |
| `RBAC-IT-046` | Thiếu quyền | Người chỉ có `organization:view` gọi POST/PUT/DELETE | `403` | [BR-12] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::PhongBan_ChiCoQuyenXem_KhongTaoSuaXoaDuoc` |

### 4.14 Hạ tầng phân quyền dùng chung

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `RBAC-IT-047` | Mọi mã `[RequirePermission]` tồn tại | Quét controller, so với DB + alias | Không mã nào thiếu | [BR-12] | ✅ `HR.IntegrationTests/Authorization/PermissionCatalogIntegrationTests.cs::RequirePermission_MoiMaQuyen_DeuTonTaiTrongDbHoacCoAlias` |
| `RBAC-IT-048` | Alias không trỏ tới mã không tồn tại | `PermissionAliases` | Mọi mã đích có trong DB hoặc là alias khác | [BR-12] | ✅ `HR.IntegrationTests/Authorization/PermissionCatalogIntegrationTests.cs::PermissionAliases_MoiMaDich_DeuTonTaiTrongDbHoacLaAliasKhac` |
| `RBAC-IT-049` | Super Admin có toàn bộ quyền | DB seed | Không quyền nào thiếu ở vai trò Super Admin | [BR-13] | ✅ `HR.IntegrationTests/Authorization/PermissionCatalogIntegrationTests.cs::SuperAdmin_DuocCapToanBoQuyen` |
| `RBAC-IT-050` | NTD công ty khác xoá tin | — | `403`, tin không bị xoá | [BR-16] | ✅ `HR.IntegrationTests/Authorization/TenantIsolationIntegrationTests.cs::DeleteJob_NhaTuyenDungCongTyKhac_TraVe403VaTinKhongBiXoa` |
| `RBAC-IT-051` | Chủ tin xoá tin | — | Không bị từ chối | [BR-16] | ✅ `HR.IntegrationTests/Authorization/TenantIsolationIntegrationTests.cs::DeleteJob_ChinhNhaTuyenDungSoHuu_KhongBiTuChoi` |
| `RBAC-IT-052` | Báo cáo chỉ tính công ty mình | — | Số liệu chỉ của công ty mình | [BR-16] | ✅ `HR.IntegrationTests/Authorization/TenantIsolationIntegrationTests.cs::GetEmployerSummary_ChiTinhDuLieuCongTyMinh` |
| `RBAC-IT-053` | Vai trò Admin bị tắt không còn toàn quyền | User có UserRole → vai trò “Admin” đã tắt; gọi `/api/v1/log-activities` | `403` | [BR-13] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::IsAdmin_VaiTroAdminDaTat_TraVe403` |
| `RBAC-IT-054` | Header `X-Site-Id` giả mạo | User SITE site 1 gửi `X-Site-Id: 2` tới `GET /users` | Chỉ dữ liệu site 1 | [BR-13] | ✅ `HR.IntegrationTests/Authorization/RolesControllerIntegrationTests.cs::XSiteId_SiteKhongDuocPhep_BiBoQua` |
| `RBAC-IT-055` | Migration `DepartmentManagerUserFk` | Phòng ban có `ManagerUserId` | `Include(d => d.Manager)` trả đúng người quản lý; bảng `departments` không còn cột `manager_id`; có FK `manager_user_id` → `users` (BUG-RBAC-10) | [BR-15] | ✅ `HR.IntegrationTests/Authorization/DepartmentsControllerIntegrationTests.cs::Migration_ManagerAnhXaVaoManagerUserId_CoKhoaNgoai` |

---

## 5. Frontend Tests

Đường dẫn tính từ `frontend/src/`. Chưa có spec.

### 5.1 `app/core/services/user-role.service.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `RBAC-FE-001` | `getRoles(params)` | `{search, isActive, page, pageSize}` | `GET /roles` + params; trả `response.data` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::getRoles_ShouldPassParams` |
| `RBAC-FE-002` | `getRoleById(id)` | — | `GET /roles/{id}` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::getRoleById_ShouldCallCorrectUrl` |
| `RBAC-FE-003` | `getRoleLevels()` | — | `GET /roles/levels` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::getRoleLevels_ShouldCallCorrectUrl` |
| `RBAC-FE-004` | `createRole(data)` / `updateRole(id, data)` / `deleteRole(id)` | — | `POST /roles`; `PUT /roles/{id}`; `DELETE /roles/{id}` đúng body | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::roleCrud_ShouldCallCorrectEndpoints` |
| `RBAC-FE-005` | `assignPermissions(roleId, permissions)` | — | `PUT /roles/{roleId}/permissions` body `{roleId, permissions}` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::assignPermissions_ShouldIncludeRoleIdInBody` |
| `RBAC-FE-006` | `cloneRole(id, newName)` | — | `POST /roles/{id}/clone` body là chuỗi JSON (`"Tên"`), header `application/json` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::cloneRole_ShouldSendJsonString` |
| `RBAC-FE-007` | `getRoleLogs(id)` / `getPermissionTree()` | — | `GET /roles/{id}/logs`; `GET /permissions/tree` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::logsAndTree_ShouldCallCorrectEndpoints` |
| `RBAC-FE-008` | `getUserRoles(userId)` / `assignUserRoles(userId, roleIds)` | — | `GET /users/{id}/roles`; `PUT /users/{id}/roles` body mảng | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::userRoles_ShouldCallCorrectEndpoints` |
| `RBAC-FE-009` | `getUserPermissionSummary(userId)` / `assignUsers(roleId, userIds)` | — | `GET /users/{id}/permissions-summary`; `PUT /roles/{id}/users` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::summaryAndAssignUsers_ShouldCallCorrectEndpoints` |
| `RBAC-FE-010` | `getUserDirectPermissions` / `assignUserDirectPermissions` | — | `GET`/`PUT /users/{id}/direct-permissions` | ✅ `frontend/src/app/core/services/user-role.service.spec.ts::directPermissions_ShouldCallCorrectEndpoints` |

### 5.2 `app/core/hooks/useHasPermission.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `RBAC-FE-011` | `useHasPermission(code)` | Không truyền code; chưa đăng nhập | `true`; `false` | ✅ `frontend/src/app/core/hooks/useHasPermission.spec.tsx::useHasPermission_NoCodeOrAnonymous` |
| `RBAC-FE-012` | `useHasPermission(code)` | Super Admin (roles `Super Admin`) | `true` với mọi mã | ✅ `frontend/src/app/core/hooks/useHasPermission.spec.tsx::useHasPermission_SuperAdmin_AlwaysTrue` |
| `RBAC-FE-013` | `useHasPermission(code)` | Quyền `job:manage`, hỏi `job`; hỏi `module:x` | Khớp tiền tố `job:`; `module:`/`menu:` luôn `true` (chỉ UX, API vẫn kiểm tra) | ✅ `frontend/src/app/core/hooks/useHasPermission.spec.tsx::useHasPermission_PrefixAndModuleCodes` |
| `RBAC-FE-014` | `useHasPermission(code)` | User `username = 'admin'` nhưng không có vai trò Super Admin | Không được coi là Super Admin (đồng bộ với BE dùng `minRoleLevel`) — xem mục 9 | ✅ `frontend/src/app/core/hooks/useHasPermission.spec.tsx::useHasPermission_UsernameAdmin_NotSuperAdmin` |

### 5.3 Component `PermissionTreeCheckbox` (khuyến khích)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `RBAC-FE-015` | `PermissionTreeCheckbox` | Chọn nút MENU | Chọn toàn bộ ACTION con; bỏ 1 con → cha ở trạng thái “một phần” | ✅ `frontend/src/app/shared/ui/PermissionTreeCheckbox/PermissionTreeCheckbox.spec.tsx::PermissionTreeCheckbox_ShouldCascadeSelection` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản: `admin@hr.local` (Super Admin); `qtcn@hr.local` (“Quản trị chi nhánh”, cấp 2, có `user-role:*`, phạm vi SITE site 1); NTD `ntd.e2e@example.com`.

### RBAC-E2E-01 Tạo vai trò và phân quyền [BR-01, BR-07, BR-09]
- [ ] Admin → Vai trò → Thêm “Thực tập sinh” cấp 4 → mở Phân quyền → chọn cây “Tin tuyển dụng” (chỉ xem), DataScope OWN → Lưu.
- [ ] Tạo vai trò trùng tên “Thực tập sinh”.
- [ ] Mở “Lịch sử thay đổi” của vai trò.
- **Kỳ vọng**: vai trò mới bật, số quyền đúng; tạo trùng báo “Tên vai trò đã tồn tại.”; lịch sử có ROLE_CREATED, PERMISSION_ASSIGNED với người thực hiện `admin`.

### RBAC-E2E-02 Thay đổi quyền thời gian thực [BR-08]
- [ ] NTD đăng nhập ở trình duyệt B, mở trang Tin tuyển dụng.
- [ ] Admin bỏ quyền `jobs:create` khỏi vai trò NTD → Lưu.
- [ ] Ở B (không tải lại) bấm “Đăng tin”.
- **Kỳ vọng**: B hiện banner “Quyền truy cập đã được cập nhật”, menu/nút đăng tin biến mất, không bị đăng xuất; gọi API đăng tin trực tiếp nhận 403. Trả quyền lại → B có lại quyền không cần đăng nhập.

### RBAC-E2E-03 Phân cấp vai trò [BR-02, BR-03, BR-04]
- [ ] Đăng nhập `qtcn@hr.local`: tạo vai trò cấp 0; sửa / xoá / phân quyền “Super Admin”; phân quyền cho chính vai trò cấp 2 của mình; gán `admin@hr.local` sang vai trò khác; gán chính mình vào Super Admin; nhân bản Super Admin.
- **Kỳ vọng**: mọi thao tác bị từ chối 403 với thông báo về cấp; dữ liệu không đổi.

### RBAC-E2E-04 Xoá / tắt vai trò [BR-05, BR-06, BR-08]
- [ ] Xoá vai trò đang có người dùng → bị chặn (“Vai trò đang có N nhân viên”).
- [ ] Trang “Gán người dùng”: bỏ hết thành viên của vai trò mà một người chỉ có vai trò đó → bị chặn (`USER_LAST_ROLE`).
- [ ] Tắt vai trò phụ của một người đang đăng nhập.
- **Kỳ vọng**: thông báo rõ ràng; người kia mất quyền của vai trò phụ sau vài giây, không bị đăng xuất.

### RBAC-E2E-05 Phạm vi chi nhánh [BR-11, BR-13]
- [ ] `qtcn@hr.local` xem danh sách vai trò (số nhân viên), gán vai trò cho nhân viên site 2, sửa header `X-Site-Id: 2` bằng DevTools/Postman.
- **Kỳ vọng**: số nhân viên chỉ tính site 1; gán cho site 2 bị 403; header giả mạo bị bỏ qua.

### RBAC-E2E-06 Vai trò Admin bị tắt (kiểm thử lại BUG-RBAC-02)
- [ ] Tạo vai trò “Admin” (Super Admin tạo), gán cho `nv.e2e`, sau đó tắt vai trò này; `nv.e2e` đăng nhập lại, gọi `/api/v1/log-activities`.
- **Kỳ vọng**: `403`; menu quản trị không hiển thị.

### RBAC-E2E-07 Phòng ban [BR-14, BR-15] (kiểm thử lại BUG-RBAC-01)
- [ ] Tạo phòng ban “Kế toán” ở trạng thái Ngừng hoạt động; tạo phòng ban con; xoá phòng ban cha; xoá con rồi xoá cha.
- **Kỳ vọng**: phòng ban tạo ra đúng trạng thái Ngừng hoạt động; xoá cha khi còn con báo “Không thể xóa phòng ban có phòng ban con…”; xoá theo thứ tự thành công và biến mất khỏi cây.

### RBAC-E2E-08 Ẩn/hiện giao diện theo quyền [BR-12]
- [ ] Ứng viên truy cập trực tiếp `/user-roles`, `/user-roles/1/permissions`.
- **Kỳ vọng**: bị chuyển về `/`; gọi API tương ứng bằng token ứng viên nhận 403.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `role_levels` | 0 Hệ thống, 2 Quản lý, 3 Nhân viên, 4 Cộng tác, 5 Bên ngoài |
| `roles` | `Super Admin` (0), “Quản trị chi nhánh” (2), `Nhà tuyển dụng` (2/3), “Cộng tác viên” (4, `is_active = 0`), `Ứng viên` (5), “Admin” (0, dùng cho BUG-RBAC-02) |
| `permissions` | Toàn bộ seed (`DataSeeder.SeedRolesAndPermissionsAsync`) + 1 quyền `is_active = 0`; quyền gắn `menu_id` để dựng cây |
| `role_permissions` | Super Admin đủ quyền; vai trò có cùng quyền với DataScope khác nhau (OWN/SITE/ALL) |
| `users` / `user_roles` | Người chỉ có vai trò chính (không `user_roles`); người có 3 vai trò (1 tắt); người chỉ còn 1 vai trò; nhân viên site 1 và site 2; tài khoản `qtcn` (`allowedSites = 1`) |
| `user_permissions` | 1 dòng `is_custom = 1` |
| `user_sessions` | Mỗi user thử 2 phiên hoạt động (để kiểm `permissions_version`) |
| `departments` | Cây 3 cấp + 1 phòng ban `deleted_at` có giá trị; `manager_user_id` trỏ user có tên |
| `role_change_logs` | Vài log của 2 vai trò khác nhau, thời điểm khác nhau |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Unit test mục 3 pass; `UserRoles/**`, helper, authorization 100% line, ≥ 90% branch; `CurrentUserService`, `UserPermissionsHelper` ≥ 95% line
- [ ] 17 endpoint (`Roles` 10, `Permissions` 1, `Departments` 6) có ≥ 1 happy + 2 error path integration và pass
- [ ] Mọi quyền mới có cặp ca được phép / bị từ chối trong `RbacAuthorizationMatrixTests`
- [ ] Không còn ca 🐞 (BUG-RBAC-01 … BUG-RBAC-04)
- [ ] FE test mục 5 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] `AuthorizationConventionTests`, `PermissionCatalogIntegrationTests` xanh trong CI
- [ ] Mục 9 đã có quyết định

---

## 9. Open Questions

- [ ] **README lệch code**: README liệt kê phạm vi `COMPANY`, `BRANCH`, `PERSONAL` và bảng `user_data_permissions`; code dùng enum `ALL, SITE, DEPARTMENT_TREE, DEPARTMENT, OWN`. `DEPARTMENT_TREE` / `DEPARTMENT` chưa được xử lý ở đâu — `GetUsersQueryHandler` coi mọi phạm vi khác SITE (kể cả DEPARTMENT, OWN khi fallback) là ALL → rộng hơn mong đợi. Cần quyết định ngữ nghĩa và bổ sung test.
- [ ] README ghi `GET /roles` cần `user-role:view`; code cho phép thêm `user:view`, `user:create`, `user:update`, `user-role:assign`. Xác nhận.
- [ ] **UpdateRole cho phép sửa vai trò CÙNG cấp** (chỉ chặn cấp cao hơn) trong khi Delete/AssignRolePermissions chặn cùng cấp → người cấp 2 có thể tắt / đổi tên vai trò cấp 2 của chính mình hoặc đồng cấp. Có thống nhất “chỉ vai trò cấp thấp hơn” không?
- [ ] **DeleteRole** chỉ đếm `user_roles`; người nhận vai trò làm vai trò chính (`users.role_id`) nhưng không có dòng `user_roles` vẫn bị bỏ lại với vai trò đã tắt (RBAC-UT-024).
- [ ] **IsAdmin** coi mọi vai trò cấp 0 (kể cả vai trò nhân bản từ Super Admin) là Admin toàn quyền, còn `IsSuperAdmin` chỉ dựa claim `minRoleLevel` — xác nhận ý đồ.
- [ ] **FE `useHasPermission` / `PermissionRoute`** coi `username === 'admin'` là Super Admin; BE không làm vậy. Bỏ điều kiện này ở FE? (RBAC-FE-014)
- [ ] `GetPermissionTree` bỏ qua quyền không gắn menu (`MenuId = null`) → không phân quyền được trên giao diện cho các quyền đó (RBAC-UT-067).
- [ ] `DepartmentsController` truy cập `ApplicationDbContext` trực tiếp, không validator (Code/Name rỗng, `ParentId` trỏ chính nó hoặc tạo vòng) — chuyển sang CQRS + validator?
- [ ] `ApplicationDbContext.SaveChangesAsync` khi lỗi in toàn bộ giá trị entity (kể cả `PasswordHash`, token) ra Console (RBAC-UT-126) — nợ kỹ thuật bảo mật, cần chốt cách log.
- [ ] Nhiều khối `catch {}` rỗng trong `CurrentUserService` (G2 nợ kỹ thuật): lỗi DB bị nuốt → quyền bị từ chối im lặng. Có ghi log không?
- [ ] `UserRoleListItemDto` không còn dùng (0% coverage) — xoá.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint `RolesController`, `PermissionsController`, `DepartmentsController` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong `UserRoles/**` và helper phân quyền có unit test
- [ ] Mọi BR mục 2.1 có ít nhất 1 test (Phụ lục B)
- [ ] Mọi chuyển trạng thái vai trò (bật ↔ tắt, đổi cấp, xoá mềm) và thay đổi quyền (gán / gỡ / sửa ma trận) có test cả về dữ liệu lẫn `permissions_version`
- [ ] Manual E2E bao phủ phân quyền, phân cấp, phạm vi chi nhánh, realtime
- [ ] Definition of Done mục 8 đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-RBAC-01` | Trung bình | `HR.Infrastructure/Persistence/ApplicationDbContext.cs:168-174`; `HR.API/Controllers/DepartmentsController.cs:73` | Mọi entity mới có thuộc tính `IsActive` bị ép `true` khi lưu → không tạo được vai trò/menu/quyền/phòng ban ở trạng thái tắt (seed, nhân bản, import); `DepartmentsController.Create` còn bỏ qua `dto.IsActive` | Bỏ đoạn ép `IsActive`; dùng giá trị mặc định của entity / DB default; `Create` phòng ban dùng `dto.IsActive` | `RBAC-UT-123`, `RBAC-IT-041`, `RBAC-E2E-07` | Đã sửa |
| `BUG-RBAC-02` | Cao | `HR.Infrastructure/Services/CurrentUserService.cs:139-141` | (Phát hiện thêm, ngoài G2) Nhánh DB của `IsAdmin` kiểm tra `ur.Role.Name == "Admin" / "Super Admin" / Level == 0` nhưng KHÔNG lọc `Role.IsActive` → người còn dòng `user_roles` tới vai trò Admin đã bị tắt vẫn được coi là Admin, `HasPermission` luôn `true` | Thêm `ur.Role.IsActive` vào điều kiện (và thống nhất dùng `GetActiveRoleIdsAsync`) | `RBAC-UT-099`, `RBAC-IT-053`, `RBAC-E2E-06` | Đã sửa |
| `BUG-RBAC-03` | Thấp | `HR.Application/UserRoles/CommandHandlers.cs:216-237` | (Phát hiện thêm) Nhân bản vai trò không kiểm tra trùng tên: InMemory tạo 2 vai trò cùng tên; MySQL ném vi phạm `uq_roles_name` → `409 DUPLICATE_ENTRY` thay vì `ROLE_NAME_DUPLICATE` | Kiểm tra `Roles.AnyAsync(r => r.Name == NewName)` trước khi thêm, ném `ConflictException("ROLE_NAME_DUPLICATE")` | `RBAC-UT-037`, `RBAC-IT-026` | Đã sửa |
| `BUG-RBAC-04` | Thấp | `HR.Application/UserRoles/QueryHandlers.cs:30-35` | (Phát hiện thêm) `GET /roles?page=0` → `Skip` âm → 500; `pageSize` không giới hạn | Chuẩn hoá như `GetUsersQueryHandler` (page ≥ 1, pageSize 1–200, mặc định 20) | `RBAC-UT-062`, `RBAC-IT-003` | Đã sửa |
| `BUG-RBAC-05` | Trung bình | `HR.Application/UserRoles/CommandHandlers.cs:124` | `DeleteRole` chỉ đếm `role.UserRoles`; người nhận vai trò làm vai trò chính (`users.role_id`) nhưng không có dòng `user_roles` vẫn bị bỏ lại với vai trò đã xoá mềm | Đếm cả `Users.Any(u => u.RoleId == role.Id)` (hoặc dùng `RbacChangeHelper.GetRoleMemberIdsAsync`) rồi ném `ConflictException("ROLE_HAS_USERS")` | `RBAC-UT-024` | Đã sửa |
| `BUG-RBAC-06` | Trung bình | `HR.Application/UserRoles/QueryHandlers.cs:195` | `GetUserPermissionSummary` chỉ đọc `user_roles` (bỏ vai trò chính) và không lọc `Permission.IsActive` → lệch với quyền hiệu lực thật (`GetEffectivePermissionCodesAsync`) | Lấy vai trò qua `GetActiveRoleIdsAsync(user)` (chính + phụ, đang bật) và thêm điều kiện `rp.Permission.IsActive` | `RBAC-UT-074` | Đã sửa |
| `BUG-RBAC-07` | Trung bình | `HR.Infrastructure/Persistence/ApplicationDbContext.cs:179-183` | Khi `SaveChangesAsync` lỗi, mọi giá trị của entity đang thêm (kể cả `PasswordHash`, `PasswordResetToken`) bị in ra Console | Chỉ log tên entity + khoá chính qua `ILogger`, không in giá trị thuộc tính | `RBAC-UT-126` | Đã sửa |
| `BUG-RBAC-08` | Thấp | `frontend/src/app/core/hooks/useHasPermission.ts:21` | Hook coi `user.username === 'admin'` là Super Admin (luôn `true`) trong khi BE chỉ dựa vai trò / `minRoleLevel` | Bỏ điều kiện `username === 'admin'`, chỉ dựa vai trò Super Admin hoặc `minRoleLevel === 0` (sửa cả `PermissionRoute`) | `RBAC-FE-014` | Đã sửa |
| `BUG-RBAC-09` | Trung bình | `HR.Application/UserRoles/CommandHandlers.cs` (`CreateRoleCommandHandler`, `CloneRoleCommandHandler`) | Tạo / nhân bản vai trò không gán `RoleLevelId` (cột bắt buộc, FK `role_levels`) → `POST /roles` và `POST /roles/{id}/clone` trả `500` | Tạo: lấy `RoleLevel` có `Level` lớn nhất ≤ `request.Level` (không có thì cấp thấp nhất, không có cấp nào → `400 ROLE_LEVEL_NOT_FOUND`); nhân bản: chép `RoleLevelId` của vai trò nguồn | `RBAC-IT-010`, `RBAC-IT-025` | Đã sửa |
| `BUG-RBAC-10` | Trung bình | `HR.Infrastructure/Persistence/Configurations/DepartmentConfiguration.cs`; `HR.API/Controllers/DepartmentsController.cs` | Navigation `Department.Manager` được EF ánh xạ vào cột ẩn `manager_id` thay vì `manager_user_id` → `managerName` luôn `null` trong danh sách / cây phòng ban | Cấu hình `HasOne(d => d.Manager).WithMany().HasForeignKey(d => d.ManagerUserId).OnDelete(SetNull)`; migration `20261223143824_DepartmentManagerUserFk` chép `manager_id` → `manager_user_id`, bỏ tham chiếu mồ côi, xoá cột `manager_id`, thêm index + FK; controller tra tên quản lý theo lô qua `ManagerUserId` | `RBAC-IT-037`, `RBAC-IT-055` | Đã sửa |
| `BUG-RBAC-11` | Trung bình | `HR.Application/Auth/Commands/Login/LoginHandler.cs`, `RefreshToken/RefreshTokenHandler.cs`, `GoogleLogin/GoogleLoginCommand.cs`; `Common/Helpers/RolePermissionHelper.cs` | JWT cấp khi đăng nhập / làm mới có `siteId = 0` và `allowedSites` rỗng → kiểm tra `X-Site-Id` không có danh sách để đối chiếu, phạm vi SITE lọc sai | Thêm `RolePermissionHelper.GetAllowedSiteIdsAsync` (`user_sites` ∪ `users.site_id`); cả 3 luồng truyền `siteId: user.SiteId` và danh sách site được phép | `RBAC-IT-054` | Đã sửa |
| `BUG-RBAC-12` | Trung bình | `HR.Infrastructure/Services/CurrentUserService.cs` (`AllowedSites`); `HR.Application/Users/QueryHandlers.cs` (`GetUsersQueryHandler`) | `SiteId` coi site chính trong claim là hợp lệ nhưng `AllowedSites` không gồm nó; người phạm vi SITE có `allowedSites` rỗng (token cũ, không có dòng `user_sites`) nhận danh sách người dùng rỗng vì handler đối chiếu `AllowedSites.Contains(siteId)` | `AllowedSites` luôn thêm site chính trong claim `siteId` (> 0) | `RBAC-UT-127`, `RBAC-IT-054` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `RBAC-UT-001`, `RBAC-UT-006`, `RBAC-UT-007`, `RBAC-UT-012`, `RBAC-UT-018`, `RBAC-UT-037` | `RBAC-IT-011`, `RBAC-IT-013`, `RBAC-IT-026` | `RBAC-E2E-01` |
| [BR-02] | `RBAC-UT-009`, `RBAC-UT-020`, `RBAC-UT-025`, `RBAC-UT-065` | `RBAC-IT-007`, `RBAC-IT-015`, `RBAC-IT-024` | `RBAC-E2E-03` |
| [BR-03] | `RBAC-UT-002`, `RBAC-UT-004`, `RBAC-UT-010`, `RBAC-UT-011`, `RBAC-UT-021`, `RBAC-UT-026`, `RBAC-UT-035` | `RBAC-IT-012`, `RBAC-IT-020` | `RBAC-E2E-03` |
| [BR-04] | `RBAC-UT-043`, `RBAC-UT-044`, `RBAC-UT-050`, `RBAC-UT-052`, `RBAC-UT-058`, `RBAC-UT-077`…`RBAC-UT-079` | `RBAC-IT-033` (+ `USER-IT-034`, `USER-IT-035`) | `RBAC-E2E-03` |
| [BR-05] | `RBAC-UT-041`, `RBAC-UT-045`, `RBAC-UT-053`, `RBAC-UT-054` | `RBAC-IT-031` | `RBAC-E2E-04` |
| [BR-06] | `RBAC-UT-022`…`RBAC-UT-024` | `RBAC-IT-018`, `RBAC-IT-019` | `RBAC-E2E-04` |
| [BR-07] | `RBAC-UT-027`…`RBAC-UT-033` | `RBAC-IT-021`, `RBAC-IT-022` | `RBAC-E2E-01` |
| [BR-08] | `RBAC-UT-014`…`RBAC-UT-017`, `RBAC-UT-029`, `RBAC-UT-045`…`RBAC-UT-049`, `RBAC-UT-055`, `RBAC-UT-057`, `RBAC-UT-080`…`RBAC-UT-082`, `RBAC-UT-087`, `RBAC-UT-119`…`RBAC-UT-122` | `RBAC-IT-014`, `RBAC-IT-021` (+ `USER-IT-032`) | `RBAC-E2E-02`, `RBAC-E2E-04` |
| [BR-09] | `RBAC-UT-003`, `RBAC-UT-005`, `RBAC-UT-013`, `RBAC-UT-014`, `RBAC-UT-023`, `RBAC-UT-029`, `RBAC-UT-036`, `RBAC-UT-048`, `RBAC-UT-055`, `RBAC-UT-075` | `RBAC-IT-010`, `RBAC-IT-025`, `RBAC-IT-028`, `RBAC-IT-032` | `RBAC-E2E-01` |
| [BR-10] | `RBAC-UT-073`, `RBAC-UT-074`, `RBAC-UT-083`…`RBAC-UT-087` | — | `RBAC-E2E-04` |
| [BR-11] | `RBAC-UT-040`, `RBAC-UT-056`, `RBAC-UT-061`, `RBAC-UT-065`, `RBAC-UT-069`, `RBAC-UT-072` | — | `RBAC-E2E-05` |
| [BR-12] | `RBAC-UT-088`, `RBAC-UT-105`…`RBAC-UT-118` | `RBAC-IT-001`, `RBAC-IT-004`, `RBAC-IT-006`, `RBAC-IT-009`, `RBAC-IT-029`, `RBAC-IT-034`, `RBAC-IT-040`, `RBAC-IT-046`…`RBAC-IT-048` | `RBAC-E2E-08` |
| [BR-13] | `RBAC-UT-088`…`RBAC-UT-104` | `RBAC-IT-049`, `RBAC-IT-053`, `RBAC-IT-054` | `RBAC-E2E-05`, `RBAC-E2E-06` |
| [BR-14] | `RBAC-UT-123`, `RBAC-UT-124` | `RBAC-IT-041` | `RBAC-E2E-07` |
| [BR-15] | — | `RBAC-IT-037`…`RBAC-IT-046`, `RBAC-IT-055` | `RBAC-E2E-07` |
| [BR-16] | — | `RBAC-IT-050`…`RBAC-IT-052` | — |
