# 05 — Test Plan: Thông báo (Notifications) — trong ứng dụng, thời gian thực & email

> **Purpose**: Đặc tả đích toàn bộ test case của phân hệ thông báo: API thông báo trong ứng dụng (danh sách, số chưa đọc, đánh dấu đã đọc), dịch vụ gửi thông báo `INotificationSender` + đẩy thời gian thực qua SignalR, và dịch vụ gửi email `IEmailService`. Dev chỉ viết test/sửa code theo tài liệu; khi xong đổi ký hiệu TT.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md` (US-01, US-02, BR-01..03), `03-api-contract.md` (EP-01..04, mã lỗi) của module. BR-04 trở đi định nghĩa ở mục 2.1 từ code.
> **Phạm vi code**: `backend/src/HR.Application/Notifications/**` (GetNotifications, GetUnreadCount, MarkAsRead + Validator, MarkAllAsRead + Validator), `HR.Application/Common/Interfaces/INotificationSender.cs`, `IEmailService.cs`; `HR.API/Services/NotificationSender.cs`, `HR.API/Hubs/NotificationHub.cs` (`/hubs/notifications`), `HR.Infrastructure/Services/EmailService.cs`; `HR.API/Controllers/NotificationsController.cs`; FE `frontend/src/app/core/services/notification.service.ts`, `signalr.service.ts` (kết nối `/hubs/chat`), `features/notifications/components/NotificationBell`, `features/notifications/pages/NotificationsPage.tsx`. Việc **khi nào** gửi thông báo/email (đổi trạng thái đơn, mời phỏng vấn, offer…) được kiểm thử ở test plan của từng module nghiệp vụ bằng mock `INotificationSender`/`IEmailService`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `NOTI` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 4 handler + 2 validator; `NotificationSender` (mock `IHubContext<NotificationHub>`); `NotificationHub` (mock `HubCallerContext`, `IGroupManager`); `EmailService` (máy chủ SMTP giả `FakeSmtpServer`, mock `IIntegrationSettings`) | xUnit + FluentAssertions + NSubstitute | ✅ |
| Integration (BE) | 4 endpoint `/api/v1/notifications`; kết nối SignalR `/hubs/notifications` qua `TestServer` | xUnit + `HrApiFactory` + Testcontainers MySQL + `Microsoft.AspNetCore.SignalR.Client` | ✅ |
| Unit (FE) | `notificationService`, `chatSignalRService` | Vitest | ✅ |
| Component (FE) | `NotificationBell`, `NotificationsPage` | Vitest + React Testing Library | 🟡 |
| E2E | Nhận thông báo thời gian thực, đọc/đọc tất cả, email thật | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: 100% line, ≥ 90% branch. `MarkAllAsReadCommandValidator` không có rule (chỉ cần được khởi tạo).
- `NotificationSender`, `NotificationHub`: 100% line. `EmailService`: 100% `SendEmailAsync` + `ClassifyFailure`; template: mỗi method ≥ 1 test nội dung.
- Integration: mỗi endpoint ≥ 1 happy + 2 error path (401/403/404/400).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Thông báo riêng tư tuyệt đối: người dùng chỉ xem/đếm/đánh dấu thông báo có `UserId = CurrentUser.Id`; thao tác trên thông báo của người khác → 403 và không đổi dữ liệu. | `01-feature-spec.md` BR-01; `GetNotificationsQueryHandler.cs:16-21`, `MarkAsReadCommandHandler.cs:29-34` |
| [BR-02] | Loại thông báo theo enum `NotificationType` (APPLICATION_STATUS, INTERVIEW_INVITE, JOB_ALERT, CHAT_MESSAGE, ASSESSMENT_INVITE/RESULT, OFFER_RECEIVED/ACCEPTED/NEGOTIATING/DECLINED, JOB_INVITATION); API trả tên loại dạng chuỗi. | `01-feature-spec.md` BR-02; `HR.Domain/Enums/NotificationType.cs`, `GetNotificationsQueryHandler.cs:32` |
| [BR-03] | Thông báo luôn được lưu DB (chưa đọc) trước khi đẩy realtime; người dùng offline vẫn thấy lại khi đăng nhập. Lỗi lưu/đẩy không làm hỏng nghiệp vụ gọi tới (chỉ ghi log). | `01-feature-spec.md` BR-03; `NotificationSender.cs:26-62` |
| [BR-04] | Danh sách: mới nhất trước, mặc định `page = 1`, `pageSize = 10`; `meta.total` = tổng thông báo của người dùng. `page`/`pageSize` ≤ 0 không được gây lỗi 500 (chuẩn hoá về mặc định). | `03-api-contract.md` EP-01; `GetNotificationsQuery.cs`, `GetNotificationsQueryHandler.cs:18-47` |
| [BR-05] | Đánh dấu đã đọc: id ≤ 0 → 400 `VALIDATION_FAILED`; không tồn tại → 404 `NOTIFICATION_NOT_FOUND`; của người khác → 403; đã đọc rồi → vẫn trả `true`, không ghi DB. Đọc tất cả: chỉ thông báo chưa đọc của chính mình, luôn trả `true`. | `03-api-contract.md` EP-03/04; `MarkAsReadCommandValidator.cs`, `MarkAsReadCommandHandler.cs`, `MarkAllAsReadCommandHandler.cs` |
| [BR-06] | Mọi endpoint yêu cầu đăng nhập và quyền `notification:view`; chưa đăng nhập → 401. | `NotificationsController.cs:17-47` |
| [BR-07] | Hub `/hubs/notifications` yêu cầu đăng nhập; khi kết nối tự vào nhóm `User_{id}` theo claim; `JoinUserGroup(id)` chỉ cho phép id của chính mình (khác → `HubException("Forbidden")`). Sự kiện `ReceiveNotification` gửi tới `Clients.User(userId)` với payload id, userId, title, content, notificationType, isRead, redirectUrl, createdAt. | `NotificationHub.cs`, `NotificationSender.cs:44-57` |
| [BR-08] | Email: người nhận rỗng → `false`, không kết nối SMTP; cấu hình SMTP ưu tiên Cấu hình hệ thống (đã giải mã), lỗi đọc thì lùi về `appsettings`/.env; thiếu host/port/user/password → `false` ngay; mật khẩu bỏ dấu cách; From mặc định = SMTP user hoặc `no-reply@hrportal.com`. | `EmailService.cs:29-78` |
| [BR-09] | Email: lỗi xác thực (530/534/535, hoặc lỗi ở bước `AuthCommand`/5.7.8) và lỗi vĩnh viễn 5xx → dừng ngay, không thử lại; lỗi tạm thời → thử lại tối đa 5 lần với backoff 1s, 2s, 4s, 8s. | `EmailService.cs:80-170` |
| [BR-10] | Email template: dữ liệu do người dùng nhập (tên ứng viên, tên công ty, tiêu đề tin, ghi chú) phải được mã hoá HTML; liên kết trong email dùng địa chỉ FE cấu hình (không ghi cứng `localhost`). | `EmailService.cs:174-734` (xem BUG-NOTI-02, BUG-NOTI-03) |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `GetNotificationsQueryHandler` | 100% | Chỉ phủ qua integration test |
| `GetUnreadCountQueryHandler` | 100% | Chỉ phủ qua integration test |
| `MarkAsReadCommandHandler` + Validator | 100% | |
| `MarkAllAsReadCommandHandler` + Validator | 100% | |
| `NotificationsController` | 100% | |
| `NotificationSender` | 89.7% | Nhánh `catch` chưa phủ |
| `NotificationHub` | 0% | Chưa có test |
| `EmailService` | 21.5% | Chỉ phủ `SendEmailAsync`/`ClassifyFailure`; 10 template chưa có test |

Khoảng trống: API đã phủ tốt; còn thiếu unit test handler đọc (đang dựa vào integration), toàn bộ `NotificationHub`, nhánh lỗi của `NotificationSender` và các template email.

---

## 3. Unit Tests (Backend)

### 3.1 `GetNotificationsQueryHandler`

**File**: đề xuất `HR.UnitTests/Notifications/Queries/GetNotificationsHandlerTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-001` | `Handle_ChiLayThongBaoCuaMinh_MoiNhatTruoc` | User 1 có 3 thông báo (CreatedAt khác nhau), user 2 có 2 | 3 phần tử của user 1, CreatedAt giảm dần; `meta.total = 3` | [BR-01] [BR-04] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_ChiLayThongBaoCuaMinh_MoiNhatTruoc` |
| `NOTI-UT-002` | `Handle_PhanTrang_TraDungTrang` | 15 thông báo; `Page = 2`, `PageSize = 10` | 5 phần tử; `meta.page = 2`, `pageSize = 10`, `total = 15` | [BR-04] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_PhanTrang_TraDungTrang` |
| `NOTI-UT-003` | `Handle_AnhXaDto_LoaiThongBaoDangChuoi` | Thông báo `OFFER_RECEIVED`, có RedirectUrl | `NotificationType = "OFFER_RECEIVED"`, RedirectUrl/IsRead/CreatedAt đúng | [BR-02] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_AnhXaDto_LoaiThongBaoDangChuoi` |
| `NOTI-UT-004` | `Handle_KhongCoThongBao_TraRong` | User chưa có thông báo | Items rỗng, total 0 | [BR-04] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_KhongCoThongBao_TraRong` |
| `NOTI-UT-005` | `Handle_TrangKhongHopLe_ChuanHoaVeMacDinh` | Theory: (Page 0, PageSize 10), (Page −1, PageSize 0) | Không ném lỗi; `meta.page = 1`, `pageSize = 10` | [BR-04] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_TrangKhongHopLe_ChuanHoaVeMacDinh` |

### 3.2 `GetUnreadCountQueryHandler`

**File**: đề xuất `HR.UnitTests/Notifications/Queries/GetUnreadCountHandlerTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-006` | `Handle_DemChuaDocCuaMinh` | User 1: 2 chưa đọc + 1 đã đọc; user 2: 3 chưa đọc | `Count = 2` | [BR-01] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_DemChuaDocCuaMinh` |
| `NOTI-UT-007` | `Handle_KhongCoChuaDoc_Tra0` | Toàn bộ đã đọc | `Count = 0` | [BR-05] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_KhongCoChuaDoc_Tra0` |

### 3.3 `MarkAsReadCommandHandler`

**File**: `HR.UnitTests/Notifications/Commands/MarkAsRead/MarkAsReadHandlerTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-008` | `Handle_WhenNotificationNotExists_ShouldThrowNotFoundException` | Id không tồn tại | `NotFoundException` code `NOTIFICATION_NOT_FOUND` | [BR-05] | ✅ `HR.UnitTests/Notifications/Commands/MarkAsRead/MarkAsReadHandlerTests.cs::Handle_WhenNotificationNotExists_ShouldThrowNotFoundException` |
| `NOTI-UT-009` | `Handle_WhenUserNotOwnNotification_ShouldThrowForbiddenException` | Thông báo của người khác | `ForbiddenException`; IsRead không đổi | [BR-01] | ✅ `HR.UnitTests/Notifications/Commands/MarkAsRead/MarkAsReadHandlerTests.cs::Handle_WhenUserNotOwnNotification_ShouldThrowForbiddenException` |
| `NOTI-UT-010` | `Handle_WhenValidInput_ShouldMarkAsRead` | Thông báo của mình, chưa đọc | Trả `true`, IsRead = true | [BR-05] | ✅ `HR.UnitTests/Notifications/Commands/MarkAsRead/MarkAsReadHandlerTests.cs::Handle_WhenValidInput_ShouldMarkAsRead` |
| `NOTI-UT-011` | `Handle_DaDocRoi_TraTrueKhongGhiDb` | Thông báo của mình, đã đọc | Trả `true`; `SaveChangesAsync` không được gọi (dùng DbContext mock hoặc kiểm `UpdatedAt` không đổi) | [BR-05] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_DaDocRoi_TraTrueKhongGhiDb` |

### 3.4 `MarkAsReadCommandValidator`

**File**: đề xuất `HR.UnitTests/Notifications/Commands/MarkAsRead/MarkAsReadValidatorTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-012` | `Validate_IdKhongDuong_CoLoi` | Theory: `Id = 0`, `Id = −1` | Lỗi trên `Id`, message "ID thông báo không hợp lệ." | [BR-05] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Validate_IdKhongDuong_CoLoi` |
| `NOTI-UT-013` | `Validate_IdDuong_HopLe` | `Id = 1` | Không có lỗi | [BR-05] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Validate_IdDuong_HopLe` |

### 3.5 `MarkAllAsReadCommandHandler` + Validator

**File**: `HR.UnitTests/Notifications/Commands/MarkAllAsRead/MarkAllAsReadHandlerTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-014` | `Handle_WhenCalled_ShouldMarkAllUnreadNotificationsAsRead` | User có nhiều thông báo chưa đọc | Trả `true`; mọi thông báo của user IsRead = true | [BR-05] | ✅ `HR.UnitTests/Notifications/Commands/MarkAllAsRead/MarkAllAsReadHandlerTests.cs::Handle_WhenCalled_ShouldMarkAllUnreadNotificationsAsRead` |
| `NOTI-UT-015` | `Handle_KhongDongVaoThongBaoNguoiKhac` | User 2 có 2 thông báo chưa đọc | Thông báo của user 2 vẫn chưa đọc | [BR-01] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_KhongDongVaoThongBaoNguoiKhac` |
| `NOTI-UT-016` | `Handle_KhongCoChuaDoc_TraTrueKhongGhiDb` | Không có thông báo chưa đọc | Trả `true`, không gọi `SaveChangesAsync` | [BR-05] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Handle_KhongCoChuaDoc_TraTrueKhongGhiDb` |
| `NOTI-UT-017` | `Validate_LenhKhongThamSo_LuonHopLe` | `new MarkAllAsReadCommand()` qua `MarkAllAsReadCommandValidator` | `IsValid = true` | [BR-05] | ✅ `HR.UnitTests/Notifications/NotificationHandlersTests.cs::Validate_LenhKhongThamSo_LuonHopLe` |

### 3.6 `NotificationSender`

**File**: đề xuất `HR.UnitTests/Notifications/NotificationSenderTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `IHubContext<NotificationHub>` (`Clients.User(...)` trả `IClientProxy` mock), `ILogger<NotificationSender>`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-018` | `SendNotificationAsync_LuuDbVaDayRealtime` | userId 7, type `INTERVIEW_INVITE`, redirectUrl "/interviews" | DB có 1 thông báo chưa đọc đúng dữ liệu; `Clients.User("7").SendCoreAsync("ReceiveNotification", [payload])` với payload có `id` = Id vừa lưu, `notificationType = "INTERVIEW_INVITE"`, `isRead = false` | [BR-03] [BR-07] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::SendNotificationAsync_LuuDbVaDayRealtime` |
| `NOTI-UT-019` | `SendNotificationAsync_DayRealtimeLoi_VanLuuDbVaKhongNemLoi` | `SendCoreAsync` ném Exception | Không ném ra ngoài; thông báo vẫn có trong DB; ghi `LogError` | [BR-03] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::SendNotificationAsync_DayRealtimeLoi_VanLuuDbVaKhongNemLoi` |
| `NOTI-UT-020` | `SendNotificationAsync_LuuDbLoi_KhongNemLoiVaKhongDay` | `SaveChangesAsync` ném Exception | Không ném ra ngoài; không gọi hub; ghi `LogError` | [BR-03] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::SendNotificationAsync_LuuDbLoi_KhongNemLoiVaKhongDay` |

### 3.7 `NotificationHub`

**File**: đề xuất `HR.UnitTests/Notifications/NotificationHubTests.cs`   **Phụ thuộc mock**: `HubCallerContext` (User claims, ConnectionId), `IGroupManager`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-021` | `OnConnectedAsync_CoClaimUserId_VaoNhomCuaMinh` | Theory: claim `userId = 5`; chỉ có `NameIdentifier = 5` | `AddToGroupAsync(connId, "User_5")` | [BR-07] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::OnConnectedAsync_CoClaimUserId_VaoNhomCuaMinh` |
| `NOTI-UT-022` | `OnConnectedAsync_KhongCoClaimHopLe_KhongVaoNhom` | Không có claim / claim "abc" | Không gọi `AddToGroupAsync` | [BR-07] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::OnConnectedAsync_KhongCoClaimHopLe_KhongVaoNhom` |
| `NOTI-UT-023` | `JoinUserGroup_IdCuaNguoiKhac_NemHubException` | Claim NameIdentifier = 5, gọi `JoinUserGroup(6)` | Ném `HubException("Forbidden")`, không vào nhóm `User_6` | [BR-01] [BR-07] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::JoinUserGroup_IdCuaNguoiKhac_NemHubException` |
| `NOTI-UT-024` | `JoinUserGroup_IdCuaMinh_VaoNhom` | `JoinUserGroup(5)` | `AddToGroupAsync(connId, "User_5")` | [BR-07] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::JoinUserGroup_IdCuaMinh_VaoNhom` |
| `NOTI-UT-025` | `OnDisconnectedAsync_RoiNhom` | Claim `userId = 5` | `RemoveFromGroupAsync(connId, "User_5")` | [BR-07] | ✅ `HR.UnitTests/Notifications/NotificationRealtimeTests.cs::OnDisconnectedAsync_RoiNhom` |

### 3.8 `EmailService`

**File**: `HR.UnitTests/Notifications/EmailServiceTests.cs`   **Phụ thuộc mock**: `IIntegrationSettings` (qua `IServiceScopeFactory`), `IConfiguration`, `FakeSmtpServer` (trong file test)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `NOTI-UT-026` | `ClassifyFailure_TheoMaTrangThaiSmtp` | Theory: 535, 530 → AuthenticationFailed; 550, 554 → Permanent; 421, 451 → Transient | Đúng phân loại | [BR-09] | ✅ `HR.UnitTests/Notifications/EmailServiceTests.cs::ClassifyFailure_TheoMaTrangThaiSmtp` |
| `NOTI-UT-027` | `ClassifyFailure_RotMangKhongPhaiBuocDangNhap_LaLoiTamThoi` | `SmtpException` bọc `IOException` "connection was closed" | Transient | [BR-09] | ✅ `HR.UnitTests/Notifications/EmailServiceTests.cs::ClassifyFailure_RotMangKhongPhaiBuocDangNhap_LaLoiTamThoi` |
| `NOTI-UT-028` | `SendEmailAsync_MayChuTuChoiDangNhapRoiDongKetNoi_DungNgayKhongThuLai` | SMTP giả trả 535 5.7.8 rồi đóng kết nối | `false`; đúng 1 kết nối; < 5 giây | [BR-09] | ✅ `HR.UnitTests/Notifications/EmailServiceTests.cs::SendEmailAsync_MayChuTuChoiDangNhapRoiDongKetNoi_DungNgayKhongThuLai` |
| `NOTI-UT-029` | `SendEmailAsync_ChuaCauHinhSmtp_TraVeFalseNgay` | `IIntegrationSettings` trả null mọi khoá, config rỗng | `false` | [BR-08] | ✅ `HR.UnitTests/Notifications/EmailServiceTests.cs::SendEmailAsync_ChuaCauHinhSmtp_TraVeFalseNgay` |
| `NOTI-UT-030` | `SendEmailAsync_NguoiNhanRong_TraFalseKhongKetNoi` | Theory: `""`, `"  "` | `false`; SMTP giả không nhận kết nối | [BR-08] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::SendEmailAsync_NguoiNhanRong_TraFalseKhongKetNoi` |
| `NOTI-UT-031` | `SendEmailAsync_DocCauHinhLoi_LuiVeAppsettings` | `IIntegrationSettings.GetAsync` ném Exception; `Smtp:*` trong IConfiguration trỏ SMTP giả nhận thư | `true`; SMTP giả nhận 1 thư | [BR-08] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::SendEmailAsync_DocCauHinhLoi_LuiVeAppsettings` |
| `NOTI-UT-032` | `SendEmailAsync_ThanhCong_DungFromVaMatKhauBoDauCach` | Mật khẩu "abcd efgh", FromEmail trống | `true`; thư gửi từ SMTP user; xác thực với "abcdefgh" | [BR-08] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::SendEmailAsync_ThanhCong_DungFromVaMatKhauBoDauCach` |
| `NOTI-UT-033` | `SendEmailAsync_LoiVinhVien550_KhongThuLai` | SMTP giả trả 550 | `false`; đúng 1 lần gửi | [BR-09] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::SendEmailAsync_LoiVinhVien550_KhongThuLai` |
| `NOTI-UT-034` | `SendEmailAsync_LoiTamThoiRoiThanhCong_ThuLai` | SMTP giả trả 421 lần đầu, 250 lần 2 | `true`; 2 kết nối | [BR-09] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::SendEmailAsync_LoiTamThoiRoiThanhCong_ThuLai` |
| `NOTI-UT-035` | `SendEmailAsync_HuyGiuaChung_NemOperationCanceled` | `CancellationToken` bị huỷ trong lúc backoff | Ném `OperationCanceledException` (không nuốt) | [BR-09] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::SendEmailAsync_HuyGiuaChung_NemOperationCanceled` |
| `NOTI-UT-036` | `SendApplicationStatusEmailAsync_TheoTrangThai_DungTieuDeVaNoiDung` | Theory: SHORTLISTED, INTERVIEW, OFFER, HIRED, REJECTED, giá trị khác | Subject chứa tiêu đề tin + tên công ty; body chứa đúng nhãn trạng thái | [BR-10] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::SendApplicationStatusEmailAsync_TheoTrangThai_DungTieuDeVaNoiDung` |
| `NOTI-UT-037` | `CacTemplateEmail_GoiSendEmailAsyncVoiNguoiNhanDung` | Mỗi template còn lại (Shortlist, InterviewInvitation, OfferLetter, AssessmentInvitation, AssessmentResult, DetailedOfferLetter, OfferResponseNotification, JobInvitation) | Gửi tới đúng email; body chứa tên ứng viên, tiêu đề tin | [BR-10] | ✅ `HR.UnitTests/Notifications/EmailServiceSmtpTests.cs::CacTemplateEmail_GoiSendEmailAsyncVoiNguoiNhanDung` |
| `NOTI-UT-038` | `CacTemplateEmail_DuLieuNguoiDung_DuocMaHoaHtml` | candidateName = `<script>alert(1)</script>`, notes = `<a href="http://evil">` | Body chứa `&lt;script&gt;…`, không chứa thẻ thô | [BR-10] | ✅ `HR.UnitTests/Notifications/EmailTemplateTests.cs::CacTemplateEmail_DuLieuNguoiDung_DuocMaHoaHtml` |
| `NOTI-UT-039` | `CacTemplateEmail_LienKetDungDiaChiCauHinh` | Cấu hình `Frontend:BaseUrl = https://tuyendung.hamo.vn` (hoặc biến môi trường `FRONTEND_URL`) | Mọi liên kết trong body bắt đầu bằng `https://tuyendung.hamo.vn`, không có `localhost` | [BR-10] | ✅ `HR.UnitTests/Notifications/EmailTemplateTests.cs::CacTemplateEmail_LienKetDungDiaChiCauHinh` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL), `ResetDatabaseAsync`; client đăng nhập qua `CreateClientForUserAsync`, quyền `notification:view` từ DataSeeder (mọi vai trò có). File hiện có: `HR.IntegrationTests/Notifications/NotificationsControllerIntegrationTests.cs`.

### 4.1 `GET /api/v1/notifications` — permission `notification:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `NOTI-IT-001` | Chỉ trả thông báo của mình | Seed thông báo cho user hiện tại và user khác | `200`, `data.items` chỉ của user hiện tại, mới nhất trước | [BR-01] [BR-04] | ✅ `HR.IntegrationTests/Notifications/NotificationsControllerIntegrationTests.cs::Get_WhenCalled_ShouldReturnNotificationsForCurrentUser` |
| `NOTI-IT-002` | Chưa đăng nhập | Client ẩn danh | `401` | [BR-06] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::Get_ChuaDangNhap_TraVe401` |
| `NOTI-IT-003` | Phân trang | 15 thông báo; `?page=2&pageSize=10` | `200`, 5 phần tử, `meta.total = 15` | [BR-04] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::Get_Trang2_TraDungSoPhanTu` |
| `NOTI-IT-004` | Trang không hợp lệ | `?page=0` | `200`, `meta.page = 1` (hiện `500`) | [BR-04] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::Get_Page0_KhongLoi500` |

### 4.2 `GET /api/v1/notifications/unread-count` — permission `notification:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `NOTI-IT-005` | Đếm đúng | Seed chưa đọc/đã đọc cho 2 user | `200`, `data.count` = số chưa đọc của user hiện tại | [BR-01] | ✅ `HR.IntegrationTests/Notifications/NotificationsControllerIntegrationTests.cs::GetUnreadCount_WhenCalled_ShouldReturnCorrectCount` |
| `NOTI-IT-006` | Token thật từ đăng nhập | Đăng nhập lấy access token, gọi endpoint bằng Bearer | `200` | [BR-06] | ✅ `HR.IntegrationTests/Authentication/AuthenticationIntegrationTests.cs::Login_IssuedAccessToken_ShouldCarrySameIdentityAsTestAuthHandler` |
| `NOTI-IT-007` | Chưa đăng nhập | Client ẩn danh | `401` | [BR-06] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::GetUnreadCount_ChuaDangNhap_TraVe401` |

### 4.3 `PATCH /api/v1/notifications/{id}/read` — permission `notification:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `NOTI-IT-008` | Đánh dấu thành công | Thông báo #30 của mình, chưa đọc | `200`, `data = true`; DB IsRead = true | [BR-05] | ✅ `HR.IntegrationTests/Notifications/NotificationsControllerIntegrationTests.cs::PatchRead_WhenValidId_ShouldMarkAsRead` |
| `NOTI-IT-009` | Thông báo của người khác | Thông báo #50 của user khác | `403`; DB IsRead vẫn false | [BR-01] | ✅ `HR.IntegrationTests/Notifications/NotificationsControllerIntegrationTests.cs::PatchRead_WhenNotificationBelongsToAnotherUser_ShouldNotMarkItAsRead` |
| `NOTI-IT-010` | Không tồn tại | `PATCH /notifications/999999/read` | `404`, `error.code = NOTIFICATION_NOT_FOUND` | [BR-05] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::PatchRead_KhongTonTai_TraVe404` |
| `NOTI-IT-011` | Id ≤ 0 | `PATCH /notifications/0/read` | `400`, `VALIDATION_FAILED` | [BR-05] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::PatchRead_Id0_TraVe400` |
| `NOTI-IT-012` | Chưa đăng nhập | Client ẩn danh | `401` | [BR-06] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::PatchRead_ChuaDangNhap_TraVe401` |

### 4.4 `POST /api/v1/notifications/read-all` — permission `notification:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `NOTI-IT-013` | Đọc tất cả | Seed chưa đọc cho user hiện tại và user khác | `200`, `data = true`; user hiện tại còn 0 chưa đọc, user khác giữ nguyên | [BR-01] [BR-05] | ✅ `HR.IntegrationTests/Notifications/NotificationsControllerIntegrationTests.cs::PostReadAll_WhenCalled_ShouldMarkAllAsRead` |
| `NOTI-IT-014` | Không có gì để đọc | User không có thông báo | `200`, `data = true` | [BR-05] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::PostReadAll_KhongCoThongBao_TraVe200` |
| `NOTI-IT-015` | Chưa đăng nhập | Client ẩn danh | `401` | [BR-06] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::PostReadAll_ChuaDangNhap_TraVe401` |

### 4.5 SignalR `/hubs/notifications`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `NOTI-IT-016` | Nhận thông báo thời gian thực | Client SignalR (qua `TestServer.CreateHandler()`, token user A) kết nối; gọi `INotificationSender.SendNotificationAsync(A, …)` | Client A nhận `ReceiveNotification` với đúng title/type; DB có bản ghi | [BR-03] [BR-07] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::Hub_NguoiDungDangKetNoi_NhanReceiveNotification` |
| `NOTI-IT-017` | Không nhận thông báo của người khác | Client A kết nối; gửi thông báo cho user B | Client A không nhận sự kiện trong 2 giây | [BR-01] [BR-07] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::Hub_ThongBaoNguoiKhac_KhongNhan` |
| `NOTI-IT-018` | Kết nối không có token | Kết nối hub không kèm access token | Kết nối bị từ chối (401) | [BR-07] | ✅ `HR.IntegrationTests/Notifications/NotificationsEndpointsIntegrationTests.cs::Hub_KhongCoToken_TuChoiKetNoi` |

---

## 5. Frontend Tests

### 5.1 `notification.service.ts`

**File**: `frontend/src/app/core/services/notification.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `NOTI-FE-001` | `getAll(params)` | Gọi với `{ page, pageSize }` | `api.get('/notifications', { params })` | ✅ `app/core/services/notification.service.spec.ts::getAll_WhenCalled_ShouldCallApiGetWithParams` |
| `NOTI-FE-002` | `getUnreadCount()` | Gọi | `api.get('/notifications/unread-count')` | ✅ `app/core/services/notification.service.spec.ts::getUnreadCount_WhenCalled_ShouldCallApiGet` |
| `NOTI-FE-003` | `markAsRead(id)` | Gọi với id 5 | `api.patch('/notifications/5/read')` | ✅ `app/core/services/notification.service.spec.ts::markAsRead_WhenCalled_ShouldCallApiPatchWithId` |
| `NOTI-FE-004` | `markAllAsRead()` | Gọi | `api.post('/notifications/read-all')` | ✅ `app/core/services/notification.service.spec.ts::markAllAsRead_WhenCalled_ShouldCallApiPost` |
| `NOTI-FE-005` | `markAsRead(id)` | API reject 403 | Promise reject, không nuốt lỗi | ✅ `frontend/src/app/core/services/notification.service.spec.ts::markAsRead_WhenForbidden_ShouldReject` |

### 5.2 `signalr.service.ts` (`chatSignalRService`)

**File**: đề xuất `frontend/src/app/core/services/signalr.service.spec.ts` (mock `@microsoft/signalr`)

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `NOTI-FE-006` | `startConnection()` | Chưa kết nối | Tạo kết nối tới `/hubs/chat` với `accessTokenFactory` trả token hiện tại, `withAutomaticReconnect`; đăng ký `ReceiveMessage` | ✅ `frontend/src/app/core/services/signalr.service.spec.ts::startConnection_WhenNotConnected_ShouldBuildChatHub` |
| `NOTI-FE-007` | `startConnection()` | Đã Connected | Không tạo kết nối mới | ✅ `frontend/src/app/core/services/signalr.service.spec.ts::startConnection_WhenConnected_ShouldNoop` |
| `NOTI-FE-008` | `startConnection()` | `start()` reject | `console.error`, hẹn thử lại sau 5 giây (fake timers) | ✅ `frontend/src/app/core/services/signalr.service.spec.ts::startConnection_WhenStartFails_ShouldRetryAfter5s` |
| `NOTI-FE-009` | Sự kiện `ReceiveMessage` | Server phát sự kiện | Gọi callback đã đăng ký và phát `app-chat-message-received` trên `window` | ✅ `frontend/src/app/core/services/signalr.service.spec.ts::onReceiveMessage_ShouldInvokeCallbackAndDispatchEvent` |
| `NOTI-FE-010` | `joinConversation(id)` / `leaveConversation(id)` | Đang Connected | `invoke('JoinConversation', id)` / `invoke('LeaveConversation', id)`; leave xoá `currentConversationId` | ✅ `frontend/src/app/core/services/signalr.service.spec.ts::joinLeaveConversation_WhenConnected_ShouldInvokeHub` |
| `NOTI-FE-011` | `stopConnection()` | Đang kết nối | `stop()` được gọi; `connection = null` kể cả khi `stop()` reject | ✅ `frontend/src/app/core/services/signalr.service.spec.ts::stopConnection_ShouldResetState` |

### 5.3 Component

| ID | Thành phần | Test case | Kỳ vọng | TT |
|----|------------|-----------|---------|----|
| `NOTI-FE-012` | `NotificationBell` | Có 3 chưa đọc | Badge hiển thị 3; bấm 1 thông báo → gọi `markAsRead`, badge còn 2, điều hướng `redirectUrl` | ✅ `frontend/src/app/features/notifications/components/NotificationBell/NotificationBell.spec.tsx::NotificationBell_Co3ChuaDoc_BamThongBao_GiamBadgeVaDieuHuong` |
| `NOTI-FE-013` | `NotificationsPage` | Bấm "Đánh dấu tất cả đã đọc" | Gọi `markAllAsRead`, mọi mục chuyển trạng thái đã đọc | ✅ `frontend/src/app/features/notifications/pages/NotificationsPage.spec.tsx::NotificationsPage_BamDanhDauTatCa_MoiMucDaDoc` |

---

## 6. End-to-End (Manual) Test Checklist

### NOTI-E2E-01 Nhận thông báo thời gian thực [US-01, BR-03, BR-07]
- [ ] Đăng nhập `candidate@hr.local` (trình duyệt A); đăng nhập `employer@hr.local` (trình duyệt B)
- [ ] B chuyển trạng thái đơn của ứng viên sang SHORTLISTED
- **Kỳ vọng**: Trong ≤ 3 giây, A hiện popup thông báo, chuông tăng 1, không cần F5; bấm thông báo mở đúng trang đơn ứng tuyển.

### NOTI-E2E-02 Người dùng offline [BR-03]
- [ ] Đăng xuất A; B mời phỏng vấn ứng viên; A đăng nhập lại
- **Kỳ vọng**: Thông báo "mời phỏng vấn" có trong danh sách ở trạng thái Chưa đọc, chuông hiển thị đúng số chưa đọc.

### NOTI-E2E-03 Đọc / đọc tất cả [US-02, BR-05]
- [ ] Mở chuông, bấm 1 thông báo chưa đọc → badge giảm 1
- [ ] Vào trang Thông báo, bấm "Đánh dấu tất cả đã đọc"
- **Kỳ vọng**: Badge về 0; F5 vẫn giữ trạng thái đã đọc; phân trang hoạt động khi > 10 thông báo.

### NOTI-E2E-04 Riêng tư thông báo [BR-01]
- [ ] Với token của A, gọi `PATCH /api/v1/notifications/<id thông báo của B>/read`
- [ ] Dùng DevTools gọi `connection.invoke('JoinUserGroup', <id của B>)` trên `/hubs/notifications`
- **Kỳ vọng**: API trả 403 và thông báo của B không đổi; hub ném lỗi "Forbidden"; A không nhận thông báo của B.

### NOTI-E2E-05 Email thật và kiểm thử lại BUG-NOTI-02/03 [BR-08, BR-09, BR-10]
- [ ] Cấu hình SMTP thật (Gmail App Password) trong Cấu hình hệ thống
- [ ] Đổi tên ứng viên thành `<b>Test</b>`, NTD chuyển đơn sang INTERVIEW
- [ ] Nhập sai App Password, lặp lại thao tác
- **Kỳ vọng**: Email đến hộp thư, tên hiển thị đúng chuỗi `<b>Test</b>` (không in đậm); nút trong email trỏ tới domain thật (không `localhost`); sai mật khẩu → thao tác nghiệp vụ vẫn thành công, log ghi "rejected the login… Not retrying", không treo ~25 giây.

### NOTI-E2E-06 Phân trang lỗi — kiểm thử lại BUG-NOTI-01 [BR-04]
- [ ] Gọi `GET /api/v1/notifications?page=0` và `?page=-1&pageSize=0`
- **Kỳ vọng**: `200`, trả trang đầu với cỡ trang mặc định; không có "Có lỗi xảy ra trên hệ thống".

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` | Ứng viên A, ứng viên B, 1 NTD (đều có `notification:view` từ DataSeeder) |
| `notifications` | A: 15 thông báo (5 chưa đọc, đủ các loại `NotificationType`, có/không RedirectUrl, CreatedAt khác nhau); B: 3 thông báo chưa đọc |
| `system_configs` | Nhóm SMTP: 1 bộ trỏ `FakeSmtpServer`/Mailpit cho integration, 1 bộ rỗng |
| `applications` / `interviews` | 1 đơn của A vào tin của NTD (để kích hoạt thông báo E2E) |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ unit test mục 3 pass; Handler/Validator/Sender/Hub 100% line, ≥ 90% branch
- [ ] Toàn bộ integration test mục 4 pass; 4 endpoint đều có happy + ≥ 2 error path; có test SignalR
- [ ] FE spec mục 5.1–5.2 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] BUG-NOTI-01..03 đã sửa, test 🐞 chuyển ✅
- [ ] Không có `console.error` trên FE khi thao tác happy path
- [ ] Code được ít nhất 1 dev khác review

---

## 9. Open Questions

- [ ] **Mã lỗi 403**: `03-api-contract.md` quy định `NOTIFICATION_FORBIDDEN`, handler ném `ForbiddenException("NOTIFICATION_FORBIDDEN", …)` nhưng `ExceptionHandlingMiddleware.cs:142-146` luôn trả `error.code = "FORBIDDEN"`. Giữ mã chung hay để middleware dùng `forbiddenException.Code`? `NOTI-IT-009` hiện chỉ khẳng định status 403.
- [ ] **Quyền**: `03-api-contract.md` ghi `[Authorize]` (mọi người dùng), controller yêu cầu thêm `notification:view`. Vai trò mới tạo không có quyền này sẽ không xem được thông báo — cần chốt.
- [ ] `pageSize` không có giới hạn trên (`?pageSize=100000` trả toàn bộ) — đề xuất giới hạn 100 như các danh sách khác.
- [ ] `NotificationSender` đẩy qua `Clients.User(userId)` (dựa vào `IUserIdProvider` mặc định = claim NameIdentifier) trong khi hub tự quản lý nhóm `User_{id}` nhưng không gửi theo nhóm — một trong hai cơ chế là thừa.
- [ ] FE không lắng nghe `ReceiveNotification`: `realtime-auth.service.ts` kết nối `/hubs/notifications` chỉ để nhận `PermissionsChanged`; `signalr.service.ts` chỉ dùng `/hubs/chat`. US-01 (popup realtime) có được hiện thực ở component nào? Nếu chưa, `NOTI-E2E-01` sẽ fail.
- [ ] Gửi email đồng bộ trong request (thử lại tới ~15 giây) làm chậm thao tác nghiệp vụ — có chuyển sang hàng đợi nền (Hangfire/BackgroundService) không? (liên quan lỗi AUTH lộ email qua thời gian phản hồi).
- [ ] `NotificationSender` và `EmailService` nuốt lỗi bằng `catch` — thuộc nợ kỹ thuật chung (xem test plan integrations).
- [ ] BUG-NOTI-01..03 phát hiện khi viết test plan này (không có trong danh sách lỗi G2) — cần người xác nhận mức độ ưu tiên.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint trong `03-api-contract.md` (EP-01..04) có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator, `NotificationSender`, `NotificationHub`, `EmailService` có unit test
- [ ] Mọi BR trong mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi lỗi ở Phụ lục A có test 🐞 tương ứng
- [ ] Manual E2E checklist cover US-01, US-02
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản | Hành vi đúng / Cách sửa | Test case liên quan | Trạng thái |
|----|--------|--------------------|----------|--------------------------|---------------------|-----------|
| `BUG-NOTI-01` | Thấp | `backend/src/HR.Application/Notifications/Queries/GetNotifications/GetNotificationsQueryHandler.cs:26-27` (không có validator cho `GetNotificationsQuery`) | `GET /notifications?page=0` → `Skip(-10)` → lỗi truy vấn → `500` | Chuẩn hoá `page ≤ 0 → 1`, `pageSize ≤ 0 → 10` (và giới hạn trên) như các handler danh sách khác, hoặc thêm validator trả 400 | `NOTI-UT-005`, `NOTI-IT-004`, `NOTI-E2E-06` | Đã sửa |
| `BUG-NOTI-02` | Trung bình | `backend/src/HR.Infrastructure/Services/EmailService.cs:174-734` (mọi template, ví dụ dòng 183-184) | Tên ứng viên/công ty/tiêu đề tin/ghi chú chèn thẳng vào HTML email → NTD hoặc người dùng có thể chèn thẻ HTML/liên kết giả mạo vào email gửi ứng viên | Mã hoá `WebUtility.HtmlEncode` mọi giá trị do người dùng nhập trước khi ghép HTML | `NOTI-UT-038`, `NOTI-E2E-05` | Đã sửa |
| `BUG-NOTI-03` | Trung bình | `backend/src/HR.Infrastructure/Services/EmailService.cs:192, 242, 327, 375, 402, 487, 586, 593, 670` | Liên kết trong email ghi cứng `http://localhost:5175/...` → trên môi trường thật người nhận bấm không vào được | Đọc địa chỉ FE từ cấu hình (ví dụ `App:FrontendUrl`/Cấu hình hệ thống) | `NOTI-UT-039`, `NOTI-E2E-05` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `NOTI-UT-001`, `NOTI-UT-006`, `NOTI-UT-009`, `NOTI-UT-015`, `NOTI-UT-023` | `NOTI-IT-001`, `NOTI-IT-005`, `NOTI-IT-009`, `NOTI-IT-013`, `NOTI-IT-017` | `NOTI-E2E-04` |
| [BR-02] | `NOTI-UT-003` | — | `NOTI-E2E-01` |
| [BR-03] | `NOTI-UT-018`, `NOTI-UT-019`, `NOTI-UT-020` | `NOTI-IT-016` | `NOTI-E2E-01`, `NOTI-E2E-02` |
| [BR-04] | `NOTI-UT-001`, `NOTI-UT-002`, `NOTI-UT-004`, `NOTI-UT-005` | `NOTI-IT-001`, `NOTI-IT-003`, `NOTI-IT-004` | `NOTI-E2E-03`, `NOTI-E2E-06` |
| [BR-05] | `NOTI-UT-007`, `NOTI-UT-008`, `NOTI-UT-010` … `NOTI-UT-014`, `NOTI-UT-016`, `NOTI-UT-017` | `NOTI-IT-008`, `NOTI-IT-010`, `NOTI-IT-011`, `NOTI-IT-013`, `NOTI-IT-014` | `NOTI-E2E-03` |
| [BR-06] | — | `NOTI-IT-002`, `NOTI-IT-006`, `NOTI-IT-007`, `NOTI-IT-012`, `NOTI-IT-015` | — |
| [BR-07] | `NOTI-UT-018`, `NOTI-UT-021` … `NOTI-UT-025` | `NOTI-IT-016`, `NOTI-IT-017`, `NOTI-IT-018` | `NOTI-E2E-01`, `NOTI-E2E-04` |
| [BR-08] | `NOTI-UT-029` … `NOTI-UT-032` | — | `NOTI-E2E-05` |
| [BR-09] | `NOTI-UT-026`, `NOTI-UT-027`, `NOTI-UT-028`, `NOTI-UT-033` … `NOTI-UT-035` | — | `NOTI-E2E-05` |
| [BR-10] | `NOTI-UT-036` … `NOTI-UT-039` | — | `NOTI-E2E-05` |
