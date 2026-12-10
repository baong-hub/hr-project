# Phân Hệ Quản Lý Quyền & Phân Quyền Nâng Cao (RBAC & Permissions Module)

> **Mã phân hệ**: `RBAC`  
> **Mục tiêu**: Cung cấp kiến trúc phân quyền dựa trên vai trò (Role-Based Access Control) kết hợp phân quyền chi tiết (Attribute/Permission-Based) và phạm vi dữ liệu (Data Scope Isolation: All, Company, Branch, Personal).  
> **Liên kết kỹ thuật**: `HR.Domain.Entities.Role`, `Permission`, `RolePermission`, `UserPermission`, `UserDataPermission`, `RequirePermissionAttribute`, `UserPermissionsHelper`, `RolesController`, `PermissionsController`.

---

## 1. Bối cảnh & Mục tiêu nghiệp vụ

Một hệ thống HR chuyên nghiệp đòi hỏi phân quyền đa tầng linh hoạt:
- **Vai trò (Roles)**: Nhóm các quyền nghiệp vụ (Admin, HR Director, Recruiter, Interviewer, Candidate...).
- **Quyền hạn (Permissions)**: Cây phân cấp chức năng theo định dạng `resource:action` (ví dụ: `job:view`, `job:create`, `job:update`, `job:manage`, `candidate:view_cv`, `report:export`...).
- **Phạm vi dữ liệu (Data Scopes)**: Giới hạn phạm vi truy cập bản ghi của từng người dùng:
  - `ALL`: Toàn hệ thống (Super Admin).
  - `COMPANY`: Tất cả chi nhánh trong cùng Doanh nghiệp.
  - `BRANCH / SITE`: Chỉ các chi nhánh được phân công phụ trách.
  - `PERSONAL`: Chỉ các bản ghi do chính tài khoản tạo ra hoặc được chỉ định trực tiếp.
- **Kế thừa & Ngoại lệ (Custom Permissions)**: Tự động đồng bộ quyền từ Role xuống `UserPermissions`, nhưng cho phép gán quyền cá nhân hóa (`IsCustom = true`) cho từng nhân viên mà không ảnh hưởng tới toàn bộ Role.

---

## 2. Mô hình dữ liệu (Data Model)

```mermaid
erDiagram
    User ||--o{ UserRole : has
    Role ||--o{ UserRole : belongs_to
    Role ||--o{ RolePermission : contains
    Permission ||--o{ RolePermission : defines
    User ||--o{ UserPermission : owns
    Permission ||--o{ UserPermission : targets
    User ||--o{ UserDataPermission : constrained_by
```

### Các bảng chính:
1. **`roles`**: Danh sách vai trò (`Id`, `Code`, `Name`, `Description`, `Level`, `IsActive`).
2. **`permissions`**: Bảng từ điển quyền hạn (`Id`, `Code`, `Name`, `ParentId`, `Category`, `SortOrder`).
3. **`role_permissions`**: Gán quyền cho vai trò kèm phạm vi mặc định (`RoleId`, `PermissionId`, `DataScope`).
4. **`user_permissions`**: Bộ quyền thực thi hiệu lực của từng người dùng (`UserId`, `PermissionId`, `DataScope`, `IsCustom`).
5. **`user_data_permissions`**: Giới hạn ID chi nhánh/phòng ban mà user được phép xem (`UserId`, `ScopeType`, `ScopeEntityId`).

---

## 3. Kiểm soát quyền tại tầng API (Policy-based Authorization)

Backend dùng **Policy-based Authorization theo Permission** của ASP.NET Core:

```csharp
[HttpPost]
[RequirePermission("job:post")]                 // = [Authorize(Policy = "Permission:job:post")]
public async Task<IActionResult> CreateJob(...)

[RequirePermission("job:apply", "job:manage")]  // nhiều mã = chỉ cần có MỘT quyền (OR)
```

| Thành phần | Vị trí | Vai trò |
|---|---|---|
| `RequirePermissionAttribute` | `HR.Infrastructure/Security` | `AuthorizeAttribute` gán policy `Permission:<mã>\|<mã>` |
| `PermissionPolicyProvider` | `Security/Authorization` | Sinh policy động cho mọi mã quyền (không khai báo từng policy trong `Program.cs`), policy khác đi qua provider mặc định |
| `PermissionRequirement` | `Security/Authorization` | Danh sách mã quyền yêu cầu |
| `PermissionAuthorizationHandler` | `Security/Authorization` | Kiểm tra quyền qua `ICurrentUserService.HasPermission` (claim `permission` → alias → bảng `user_permissions`) |

Đăng ký trong `AddInfrastructure` (`IAuthorizationPolicyProvider` singleton, `IAuthorizationHandler` scoped).
Kết quả: **chưa đăng nhập / token bị thu hồi → `401`**, **đã đăng nhập nhưng thiếu quyền → `403`**.

**Mã quyền**: quy ước `tainguyen:hanhdong`. Mã dạng hành động trong attribute (`job:manage`, `job:apply`...) được ánh xạ sang mã seed theo module qua `CurrentUserService.PermissionAliases`. Mọi mã dùng trong `[RequirePermission]` phải được seed hoặc có alias (test `PermissionCatalogIntegrationTests` kiểm tra).

### 3.1 Quyền hiệu lực & thu hồi quyền
- Quyền trong JWT = hợp quyền của **mọi vai trò đang kích hoạt** của user (vai trò chính `users.role_id` + `user_roles`), bỏ vai trò/quyền đã vô hiệu hoá (`RolePermissionHelper`).
- Khi quyền của user thay đổi — gán/gỡ vai trò (`PUT /users/{id}/roles`, `PUT /roles/{id}/users`, sửa user), sửa ma trận quyền của vai trò, bật/tắt hoặc đổi cấp vai trò — hệ thống:
  1. đồng bộ lại `user_permissions` (giữ quyền gán riêng `IsCustom = true`);
  2. **tăng `user_sessions.permissions_version`** của mọi phiên còn hiệu lực của các user bị ảnh hưởng (kể cả người đang thao tác nếu tự đổi quyền mình) và xoá cache phiên → access token mang quyền cũ (claim `pv` nhỏ hơn) bị từ chối ngay với `401` + header `X-Auth-Reason: permissions-changed`;
  3. **không thu hồi phiên / refresh token**: client gọi `POST /auth/refresh` (cùng phiên `sid`) là nhận token mang quyền mới — **không phải đăng nhập lại**;
  4. đẩy sự kiện SignalR `PermissionsChanged` qua `/hubs/notifications` tới mọi máy / tab đang mở tài khoản đó;
  5. ghi **audit log** `role_change_logs` (ai, gán/thu hồi vai trò/quyền gì, cho ai, khi nào).

#### Cập nhật quyền & phiên bản mới ở client (không đăng xuất)

| Tình huống | Client xử lý |
|---|---|
| Nhận `PermissionsChanged` (realtime, máy / tab đang mở) | `realtime-auth.service.ts`: refresh token → tải lại `/auth/me` → menu sidebar tự tải lại → banner **"Quyền truy cập đã được cập nhật"** với nút *Tải lại trang* |
| Không nhận được realtime (mất mạng, máy ngủ) | Request kế tiếp nhận `401` + `X-Auth-Reason: permissions-changed` → interceptor `api.service.ts` refresh, gửi lại request và hiện cùng banner |
| Nhiều tab cùng trình duyệt | Khoá Web Locks `hr-auth-refresh`: chỉ một tab xoay refresh token, các tab khác dùng token mới trong `localStorage` (sự kiện `storage` đồng bộ giao diện) |
| Có bản build mới trên máy chủ | `AppUpdateBanner` so `/version.json` (sinh lúc build, `APP_VERSION` = git SHA trong CD) với `__APP_VERSION__` khi mở lại tab / focus / mỗi 5 phút → banner **"Đã có phiên bản mới"** với nút *Cập nhật ngay* (cập nhật service worker, xoá cache, tải lại). `index.html`, `sw.js`, `version.json` không bị cache (nginx `expires -1`, service worker bỏ qua) |

Đăng xuất bắt buộc chỉ còn cho: đăng xuất / thu hồi phiên thủ công, đổi / reset mật khẩu, khoá hoặc xoá tài khoản.

### 3.2 Phân cấp vai trò (Hierarchical RBAC) & Least Privilege
- Cấp nhỏ hơn = quyền cao hơn (`0` Super Admin, `2` Quản lý doanh nghiệp, `5` Ứng viên). Người thao tác (trừ Super Admin) **không được**: gán vai trò cấp cao hơn mình, đổi vai trò/sửa tài khoản của người cấp cao hơn, phân quyền cho vai trò cùng cấp hoặc cao hơn, tạo tài khoản loại `Admin`.
- Tài khoản tạo mới không chọn vai trò nhận vai trò **ít quyền nhất**; user luôn phải còn ít nhất 1 vai trò.

### 3.3 Row-level & cách ly doanh nghiệp
RBAC chỉ trả lời "vai trò có quyền `job:manage` không"; handler nghiệp vụ còn kiểm tra **bản ghi thuộc về ai** (tin tuyển dụng của chính NTD, CV của chính ứng viên, báo cáo theo công ty). Test `TenantIsolationIntegrationTests` xác nhận NTD công ty A không thao tác được dữ liệu công ty B.

### 3.4 Quy ước bắt buộc khi thêm endpoint
- Mọi action phải khai báo `[RequirePermission]`/`[Authorize]` hoặc `[AllowAnonymous]` tường minh — `AuthorizationConventionTests` fail nếu thiếu.
- Mỗi quyền mới cần ít nhất một test **được phép** và một test **bị từ chối** (xem `RbacAuthorizationMatrixTests`).
- Ẩn nút/menu ở frontend chỉ là UX, không thay thế kiểm tra ở API.

---

## 4. API Contract (`/api/v1/roles` & `/api/v1/permissions`)

| Method | Endpoint | Quyền | Mô tả |
|---|---|---|---|
| `GET` | `/api/v1/permissions/tree` | `user-role:view_tree` | Lấy cây phân cấp toàn bộ quyền trong hệ thống |
| `GET` | `/api/v1/roles` | `user-role:view` | Danh sách vai trò kèm bộ lọc phân trang |
| `GET` | `/api/v1/roles/levels` | `user-role:view` | Lấy danh sách cấp bậc vai trò |
| `GET` | `/api/v1/roles/{id}` | `user-role:view` | Xem chi tiết vai trò và danh sách quyền gán |
| `POST` | `/api/v1/roles` | `user-role:manage` | Tạo mới vai trò |
| `PUT` | `/api/v1/roles/{id}` | `user-role:manage` | Chỉnh sửa tên, mô tả vai trò |
| `DELETE` | `/api/v1/roles/{id}` | `user-role:manage` | Xóa vai trò |
| `PUT` | `/api/v1/roles/{id}/permissions`| `user-role:manage` | Cập nhật ma trận quyền cho vai trò & tự động sync tới user |
