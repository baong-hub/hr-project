# 05 — Test Plan: Nhắn tin trực tiếp & Trò chuyện thời gian thực (Messages / Chat)

> **Purpose**: Đặc tả đích toàn bộ test case của phân hệ nhắn tin 1-1 giữa Ứng viên và Nhà tuyển dụng: danh sách/chi tiết hội thoại, gửi tin, đánh dấu đã đọc, mở hội thoại từ đơn ứng tuyển, "Shortlist & Chat", chat chủ động với ứng viên (Talent Pool) và đẩy realtime qua SignalR. Dev chỉ viết test/sửa code theo tài liệu; khi xong đổi ký hiệu TT.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có `01-feature-spec.md` … `04-ui-spec.md`; nguồn nghiệp vụ là `.docs/modules/messages/README.md` (mục 1–4). Test plan này là nguồn đặc tả hành vi (BR định nghĩa ở mục 2.1).
> **Phạm vi code**: `backend/src/HR.API/Controllers/MessagesController.cs` (toàn bộ logic nằm trong controller, truy cập `ApplicationDbContext` trực tiếp — vi phạm Clean Architecture, xem mục 9), `HR.API/Hubs/ChatHub.cs` (`/hubs/chat`), phần đẩy `ReceiveNotification` qua `NotificationHub`; `HR.Application/Common/Helpers/RecruitmentAccessHelper.cs` (`CanAccessCandidateRecordAsync`); FE `frontend/src/app/features/messages/services/messages.service.ts`, `frontend/src/app/core/services/cvs.service.ts` (`getOrCreateDirectChat`), `signalr.service.ts` (kết nối chat — test ở test plan `notifications` mục 5.2).

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `MSG` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Action của `MessagesController` gọi trực tiếp (DbContext `ApplicationDbContext` InMemory, mock `ICurrentUserService`, `IEmailService`, `IHubContext<ChatHub>`, `IHubContext<NotificationHub>`); `ChatHub` (mock `HubCallerContext`, `IGroupManager`) | xUnit + FluentAssertions + NSubstitute | ✅ |
| Integration (BE) | 7 endpoint `/api/v1/messages/...`; kết nối `/hubs/chat` | xUnit + `HrApiFactory` + Testcontainers MySQL + SignalR Client | ✅ |
| Unit (FE) | `messagesService`, `cvsService.getOrCreateDirectChat` | Vitest | ✅ |
| Component (FE) | Trang tin nhắn (danh sách + khung chat) | Vitest + React Testing Library | 🟡 |
| E2E | Chat 2 chiều realtime, Shortlist & Chat, chat chủ động | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Khi logic được tách sang Application (Command/Query handler — mục 9), handler đạt 100% line, ≥ 90% branch. Trước khi tách: mỗi action của controller ≥ 1 happy + mọi nhánh lỗi.
- Integration: mỗi endpoint ≥ 1 happy + 2 error path (401/403/404/400).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Mỗi cặp (Ứng viên, Nhà tuyển dụng) chỉ có một hội thoại đang hoạt động; hội thoại trùng được gộp vào hội thoại có tin mới nhất: tin nhắn chuyển sang, số chưa đọc cộng dồn, bản trùng bị xoá mềm, tin cuối cập nhật lại. | README mục 1; `MessagesController.cs:60-113` |
| [BR-02] | Chỉ người tham gia (`CandidateUserId` hoặc `EmployerUserId`) được xem, gửi, đánh dấu đã đọc một hội thoại; người ngoài nhận `404 CONVERSATION_NOT_FOUND` (không lộ sự tồn tại). Mọi endpoint yêu cầu đăng nhập (401). | README mục 3; `MessagesController.cs:21, 241, 254-257, 453-455, 591-597` |
| [BR-03] | Gửi tin: nội dung không rỗng/khoảng trắng (`400 INVALID_CONTENT`), lưu đã cắt khoảng trắng; cập nhật `LastMessageAt/Content/SenderId`; tăng số chưa đọc của **bên nhận**; tạo `Notification` loại `CHAT_MESSAGE` cho bên nhận (nội dung cắt 100 ký tự + "...", `RedirectUrl = /messages`); đẩy `ReceiveMessage` tới nhóm `Conversation_{id}` và `ReceiveNotification` tới nhóm `User_{recipient}`; lỗi đẩy realtime không làm hỏng việc gửi. | README mục 4; `MessagesController.cs:439-581` |
| [BR-04] | Gửi tin hoặc mở hội thoại theo đơn ứng tuyển: chỉ ứng viên của đơn, nhà tuyển dụng thuộc công ty đăng tin, hoặc Admin (`CanAccessCandidateRecordAsync`); hội thoại tự tạo nếu chưa có, và được gắn `ApplicationId`/`JobId` mới nhất. Không có quyền/đơn không tồn tại/đã xoá → 404 (`APPLICATION_NOT_FOUND` hoặc `CONVERSATION_NOT_FOUND` với `/send`). | `MessagesController.cs:376-434, 457-504` |
| [BR-05] | Đọc hội thoại (xem chi tiết hoặc `POST …/read`) đưa số chưa đọc **phía người đọc** về 0, không đổi phía bên kia. | README mục 4; `MessagesController.cs:288-298, 586-606` |
| [BR-06] | Danh sách hội thoại: chỉ của người dùng, mới nhất trước; `UnreadCount` theo phía người xem; kèm `AppliedJobs` (đơn của ứng viên tại công ty, mới nhất trước); tên/ảnh lùi theo thứ tự: hồ sơ ứng viên → tài khoản → đơn ứng tuyển → "Ứng viên"; tên NTD = tên công ty → họ tên tài khoản → "Nhà tuyển dụng". Chi tiết hội thoại trả toàn bộ tin nhắn theo thời gian tăng dần, `IsMine` đúng. | `MessagesController.cs:115-229, 259-370` |
| [BR-07] | "Shortlist & Chat" (`job:manage`): chỉ NTD của công ty hoặc Admin, không phải chính ứng viên (khác → 404 `APPLICATION_NOT_FOUND`); chuyển đơn sang `SHORTLISTED` **tuân theo quy tắc chuyển trạng thái đơn** (HIRED/REJECTED → `400 APPLICATION_STATUS_FINAL`; chuyển không hợp lệ → `400 APPLICATION_INVALID_STATUS_TRANSITION`); gửi email shortlist chạy nền; tạo thông báo `APPLICATION_STATUS`; tạo/lấy hội thoại và gửi tin mở đầu (tuỳ chỉnh hoặc mặc định), số chưa đọc phía ứng viên +1. | README mục 1, 3; `MessagesController.cs:611-757`; `ChangeApplicationStatusHandler.cs:38-60` |
| [BR-08] | Chat chủ động (`cv:search` hoặc `job:manage`): đối tượng phải là **ứng viên** tồn tại, chưa xoá (`404 CANDIDATE_NOT_FOUND`); chưa có hội thoại thì tạo mới kèm tin chào, số chưa đọc ứng viên = 1; đã có thì trả hội thoại cũ, không tạo thêm tin. | `MessagesController.cs:765-833` |
| [BR-09] | Hội thoại phía tuyển dụng gắn với **người tuyển dụng đang thao tác** (thuộc công ty của tin); mọi recruiter mở hội thoại từ đơn ứng tuyển đều đọc được hội thoại mình vừa mở/gửi. | README mục 1 ("cặp Ứng viên – Doanh nghiệp"); `MessagesController.cs:394-396, 466-468, 670-672` (xem BUG-MSG-02) |
| [BR-10] | Hub `/hubs/chat` yêu cầu đăng nhập; `JoinConversation(id)` chỉ cho người tham gia (khác → `HubException("Forbidden")`, claim không hợp lệ → `HubException("Unauthorized")`). | `ChatHub.cs` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `MessagesController` | 13.8% | 3 unit test (nội dung rỗng, hội thoại không tồn tại, danh sách rỗng) |
| `ChatHub` | 0% | Chưa có test |
| `RecruitmentAccessHelper` | (phủ qua module khác) | |

Khoảng trống: gần như toàn bộ phân hệ chưa có test; không có integration test nào cho `/api/v1/messages`.

---

## 3. Unit Tests (Backend)

> Các test dưới đây gọi action của `MessagesController` trực tiếp như file hiện có. Khi tách logic sang `HR.Application/Messages/**` (mục 9), giữ nguyên ID/kịch bản/kỳ vọng, chỉ đổi đối tượng được gọi và cột `File`.

### 3.1 `GetConversations`

**File**: `HR.UnitTests/Messages/MessagesControllerTests.cs`   **Phụ thuộc mock**: `ApplicationDbContext` (InMemory), `ICurrentUserService`, `IEmailService`, `IHubContext<ChatHub>`, `IHubContext<NotificationHub>`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-001` | `GetConversations_WhenUserHasNoConversations_ShouldReturnEmptyList` | Người dùng chưa có hội thoại | `200`, `data` rỗng | [BR-06] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::GetConversations_WhenUserHasNoConversations_ShouldReturnEmptyList` |
| `MSG-UT-002` | `GetConversations_ChiTraHoiThoaiCuaMinh_MoiNhatTruoc` | 3 hội thoại của user + 1 của người khác + 1 đã xoá mềm | 3 phần tử, `LastMessageAt` giảm dần | [BR-02] [BR-06] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversations_ChiTraHoiThoaiCuaMinh_MoiNhatTruoc` |
| `MSG-UT-003` | `GetConversations_UnreadCountTheoPhiaNguoiXem` | CandidateUnread = 2, EmployerUnread = 5; xem bằng ứng viên rồi NTD | Ứng viên thấy 2, NTD thấy 5 | [BR-06] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversations_UnreadCountTheoPhiaNguoiXem` |
| `MSG-UT-004` | `GetConversations_HoiThoaiTrung_GopVaoHoiThoaiMoiNhat` | 2 hội thoại cùng cặp (A cũ có 2 tin, unread ứng viên 1; B mới có 1 tin, unread 2) | Trả 1 hội thoại (B); 3 tin thuộc B; unread ứng viên = 3; A bị xoá mềm; `LastMessageContent` = tin mới nhất | [BR-01] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversations_HoiThoaiTrung_GopVaoHoiThoaiMoiNhat` |
| `MSG-UT-005` | `GetConversations_KemDanhSachDonUngTuyenTaiCongTy` | Ứng viên có 2 đơn vào công ty X, 1 đơn vào công ty Y; hội thoại với NTD công ty X | `AppliedJobs` có 2 đơn của X, mới nhất trước; `JobTitle` = tin của đơn mới nhất | [BR-06] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversations_KemDanhSachDonUngTuyenTaiCongTy` |
| `MSG-UT-006` | `GetConversations_TenLuiTheoThuTu` | Theory: hồ sơ có tên; hồ sơ tên rỗng + tài khoản có tên; cả hai rỗng | `CandidateName` = tên hồ sơ / tên tài khoản / "Ứng viên" | [BR-06] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversations_TenLuiTheoThuTu` |

### 3.2 `GetConversationById`

**File**: `HR.UnitTests/Messages/MessagesControllerTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-007` | `GetConversationById_NguoiNgoai_TraNotFound` | User không phải ứng viên/NTD của hội thoại | `NotFoundObjectResult`, `error.code = CONVERSATION_NOT_FOUND` | [BR-02] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversationById_NguoiNgoai_TraNotFound` |
| `MSG-UT-008` | `GetConversationById_DaXoaMem_TraNotFound` | Hội thoại có DeletedAt | `404 CONVERSATION_NOT_FOUND` | [BR-02] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversationById_DaXoaMem_TraNotFound` |
| `MSG-UT-009` | `GetConversationById_TraTinNhanTheoThuTuVaIsMine` | 3 tin (2 của người xem, 1 của bên kia), 1 tin đã xoá | Trả 3 tin hợp lệ, không có tin đã xoá; sắp `SentAt` tăng dần; `IsMine` đúng; `SenderName` lùi: họ tên → tên ứng viên → tên công ty → "Thành viên" | [BR-06] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversationById_TraTinNhanTheoThuTuVaIsMine` |
| `MSG-UT-010` | `GetConversationById_UngVienXem_ResetUnreadPhiaUngVien` | CandidateUnread 3, EmployerUnread 2; ứng viên xem | CandidateUnread = 0; EmployerUnread giữ 2 | [BR-05] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversationById_UngVienXem_ResetUnreadPhiaUngVien` |
| `MSG-UT-011` | `GetConversationById_NhaTuyenDungXem_ResetUnreadPhiaNhaTuyenDung` | Như trên, NTD xem | EmployerUnread = 0; CandidateUnread giữ 3 | [BR-05] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetConversationById_NhaTuyenDungXem_ResetUnreadPhiaNhaTuyenDung` |

### 3.3 `GetOrCreateByApplication`

**File**: `HR.UnitTests/Messages/MessagesControllerTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-012` | `GetOrCreateByApplication_DonKhongTonTaiHoacDaXoa_TraNotFound` | Theory: id không có; đơn xoá mềm | `404 APPLICATION_NOT_FOUND` | [BR-04] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetOrCreateByApplication_DonKhongTonTaiHoacDaXoa_TraNotFound` |
| `MSG-UT-013` | `GetOrCreateByApplication_NhaTuyenDungCongTyKhac_TraNotFound` | NTD công ty Y mở đơn vào tin công ty X | `404 APPLICATION_NOT_FOUND`; không tạo hội thoại | [BR-04] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetOrCreateByApplication_NhaTuyenDungCongTyKhac_TraNotFound` |
| `MSG-UT-014` | `GetOrCreateByApplication_ChuaCoHoiThoai_TaoMoi` | Ứng viên của đơn mở lần đầu | Tạo 1 hội thoại (ApplicationId, JobId, Title "Ứng tuyển: <tin>", unread 0/0), trả `conversationId` | [BR-04] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetOrCreateByApplication_ChuaCoHoiThoai_TaoMoi` |
| `MSG-UT-015` | `GetOrCreateByApplication_DaCoHoiThoai_CapNhatDonMoiNhat` | Đã có hội thoại cặp này gắn đơn cũ | Không tạo mới; `ApplicationId`/`JobId` = đơn đang mở | [BR-01] [BR-04] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetOrCreateByApplication_DaCoHoiThoai_CapNhatDonMoiNhat` |
| `MSG-UT-016` | `GetOrCreateByApplication_RecruiterThuHai_HoiThoaiGanVoiNguoiDangThaoTac` | Công ty có 2 recruiter A (tạo trước), B; B mở hội thoại từ đơn rồi gọi `GetConversationById` với id nhận được | `EmployerUserId = B`; B xem được hội thoại (200) | [BR-09] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::GetOrCreateByApplication_RecruiterThuHai_HoiThoaiGanVoiNguoiDangThaoTac` |

### 3.4 `SendMessage`

**File**: `HR.UnitTests/Messages/MessagesControllerTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-017` | `SendMessage_WhenContentIsEmpty_ShouldReturnBadRequest` | `Content = ""` | `BadRequestObjectResult` | [BR-03] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::SendMessage_WhenContentIsEmpty_ShouldReturnBadRequest` |
| `MSG-UT-018` | `SendMessage_WhenConversationNotFound_ShouldReturnNotFound` | `ConversationId = 999` | `NotFoundObjectResult` | [BR-02] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::SendMessage_WhenConversationNotFound_ShouldReturnNotFound` |
| `MSG-UT-019` | `SendMessage_NoiDungToanKhoangTrang_TraInvalidContent` | `Content = "   "` | `400`, `error.code = INVALID_CONTENT`; không lưu | [BR-03] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_NoiDungToanKhoangTrang_TraInvalidContent` |
| `MSG-UT-020` | `SendMessage_NguoiNgoaiGuiVaoHoiThoai_TraNotFound` | Hội thoại tồn tại nhưng người gửi không tham gia | `404 CONVERSATION_NOT_FOUND`; không lưu tin | [BR-02] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_NguoiNgoaiGuiVaoHoiThoai_TraNotFound` |
| `MSG-UT-021` | `SendMessage_UngVienGui_TangUnreadNhaTuyenDungVaTaoThongBao` | Ứng viên gửi "  Xin chào  " | Tin lưu "Xin chào"; EmployerUnread +1; CandidateUnread không đổi; `LastMessage*` cập nhật; 1 Notification `CHAT_MESSAGE` cho NTD, RedirectUrl `/messages`; trả `IsMine = true` | [BR-03] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_UngVienGui_TangUnreadNhaTuyenDungVaTaoThongBao` |
| `MSG-UT-022` | `SendMessage_NhaTuyenDungGui_TangUnreadUngVien` | NTD gửi | CandidateUnread +1; Notification cho ứng viên | [BR-03] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_NhaTuyenDungGui_TangUnreadUngVien` |
| `MSG-UT-023` | `SendMessage_NoiDungDai_ThongBaoCat100KyTu` | Nội dung 150 ký tự | `Notification.Content` = 100 ký tự đầu + "..."; tin nhắn lưu đủ 150 | [BR-03] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_NoiDungDai_ThongBaoCat100KyTu` |
| `MSG-UT-024` | `SendMessage_DayRealtimeDungNhom` | Gửi thành công | `chatHub.Clients.Group("Conversation_{id}")` nhận `ReceiveMessage`; `notificationHub.Clients.Group("User_{recipient}")` nhận `ReceiveNotification` | [BR-03] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_DayRealtimeDungNhom` |
| `MSG-UT-025` | `SendMessage_DayRealtimeLoi_VanTraThanhCong` | `SendCoreAsync` ném Exception | `200`, tin đã lưu | [BR-03] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_DayRealtimeLoi_VanTraThanhCong` |
| `MSG-UT-026` | `SendMessage_TheoApplicationIdChuaCoHoiThoai_TaoHoiThoaiVaGui` | NTD công ty của tin gửi với `ApplicationId` | Tạo hội thoại mới + 1 tin; CandidateUnread = 1 | [BR-04] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_TheoApplicationIdChuaCoHoiThoai_TaoHoiThoaiVaGui` |
| `MSG-UT-027` | `SendMessage_TheoApplicationIdKhongCoQuyen_TraNotFound` | NTD công ty khác gửi với `ApplicationId` | `404 CONVERSATION_NOT_FOUND`; không tạo hội thoại/tin | [BR-04] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_TheoApplicationIdKhongCoQuyen_TraNotFound` |
| `MSG-UT-028` | `SendMessage_TheoApplicationIdDonDaXoa_TraNotFound` | Đơn đã xoá mềm | `404`; không tạo hội thoại (đồng nhất với `by-application`) | [BR-04] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::SendMessage_TheoApplicationIdDonDaXoa_TraNotFound` |

### 3.5 `MarkAsRead`

**File**: `HR.UnitTests/Messages/MessagesControllerTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-029` | `MarkAsRead_UngVien_ResetPhiaUngVien` | CandidateUnread 4, EmployerUnread 1; ứng viên gọi | `200 true`; CandidateUnread 0, EmployerUnread 1 | [BR-05] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::MarkAsRead_UngVien_ResetPhiaUngVien` |
| `MSG-UT-030` | `MarkAsRead_NguoiNgoai_TraNotFound` | Người không tham gia | `404 CONVERSATION_NOT_FOUND`; số chưa đọc không đổi | [BR-02] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::MarkAsRead_NguoiNgoai_TraNotFound` |

### 3.6 `ShortlistAndChat`

**File**: `HR.UnitTests/Messages/MessagesControllerTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-031` | `ShortlistAndChat_ThanhCong_ChuyenShortlistedTaoHoiThoaiVaTinMoDau` | NTD công ty của tin, đơn APPLIED, không có InitialMessage | Đơn SHORTLISTED, `UpdatedBy` = NTD; 1 Notification `APPLICATION_STATUS` cho ứng viên; hội thoại tạo mới; 1 tin mở đầu mặc định chứa tên ứng viên/công ty/tin; CandidateUnread = 1; `SendShortlistNotificationAsync` được gọi (chờ task nền) | [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::ShortlistAndChat_ThanhCong_ChuyenShortlistedTaoHoiThoaiVaTinMoDau` |
| `MSG-UT-032` | `ShortlistAndChat_CoLoiChaoTuyChinh_DungLoiChao` | `InitialMessage = "  Hẹn bạn trao đổi  "` | Tin mở đầu = "Hẹn bạn trao đổi" | [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::ShortlistAndChat_CoLoiChaoTuyChinh_DungLoiChao` |
| `MSG-UT-033` | `ShortlistAndChat_DaCoHoiThoai_KhongTaoMoi` | Đã có hội thoại cặp này | Dùng hội thoại cũ, gắn ApplicationId/JobId mới, thêm 1 tin, unread +1 | [BR-01] [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::ShortlistAndChat_DaCoHoiThoai_KhongTaoMoi` |
| `MSG-UT-034` | `ShortlistAndChat_UngVienTuShortlist_TraNotFound` | Người gọi chính là ứng viên của đơn | `404 APPLICATION_NOT_FOUND`; trạng thái đơn không đổi | [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::ShortlistAndChat_UngVienTuShortlist_TraNotFound` |
| `MSG-UT-035` | `ShortlistAndChat_NhaTuyenDungCongTyKhac_TraNotFound` | NTD công ty khác | `404 APPLICATION_NOT_FOUND` | [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::ShortlistAndChat_NhaTuyenDungCongTyKhac_TraNotFound` |
| `MSG-UT-036` | `ShortlistAndChat_DonDaKetThuc_NemApplicationStatusFinal` | Theory: đơn HIRED, REJECTED | `BadRequestException` code `APPLICATION_STATUS_FINAL` (400); đơn giữ nguyên, không tạo tin/thông báo | [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::ShortlistAndChat_DonDaKetThuc_NemApplicationStatusFinal` |
| `MSG-UT-037` | `ShortlistAndChat_ChuyenKhongHopLe_NemInvalidTransition` | Theory: đơn WITHDRAWN, OFFER, INTERVIEW | `BadRequestException` code `APPLICATION_INVALID_STATUS_TRANSITION` (400); đơn giữ nguyên | [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::ShortlistAndChat_ChuyenKhongHopLe_NemInvalidTransition` |
| `MSG-UT-038` | `ShortlistAndChat_UngVienKhongCoEmail_KhongGuiEmail` | `User.Email` rỗng | Không gọi `IEmailService`; vẫn thành công | [BR-07] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::ShortlistAndChat_UngVienKhongCoEmail_KhongGuiEmail` |

### 3.7 `GetOrCreateDirectConversation`

**File**: `HR.UnitTests/Messages/MessagesControllerTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-039` | `GetOrCreateDirect_UngVienKhongTonTai_TraNotFound` | `CandidateUserId = 999` | `404 CANDIDATE_NOT_FOUND` | [BR-08] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetOrCreateDirect_UngVienKhongTonTai_TraNotFound` |
| `MSG-UT-040` | `GetOrCreateDirect_ChuaCoHoiThoai_TaoKemTinChao` | NTD công ty X, ứng viên hợp lệ | Hội thoại mới (Title "Trao đổi tuyển dụng: <tên>", JobId theo request); 1 tin chào chứa tên công ty; CandidateUnread = 1 | [BR-08] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetOrCreateDirect_ChuaCoHoiThoai_TaoKemTinChao` |
| `MSG-UT-041` | `GetOrCreateDirect_DaCoHoiThoai_TraHoiThoaiCuKhongThemTin` | Đã có hội thoại | Trả id cũ; số tin không đổi | [BR-01] [BR-08] | ✅ `HR.UnitTests/Messages/MessagesControllerFlowTests.cs::GetOrCreateDirect_DaCoHoiThoai_TraHoiThoaiCuKhongThemTin` |
| `MSG-UT-042` | `GetOrCreateDirect_DoiTuongKhongPhaiUngVien_TraNotFound` | `CandidateUserId` = Id của một Admin/NTD (có User, không có Candidate) | `404 CANDIDATE_NOT_FOUND`; không tạo hội thoại | [BR-08] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::GetOrCreateDirect_DoiTuongKhongPhaiUngVien_TraNotFound` |
| `MSG-UT-043` | `GetOrCreateDirect_UngVienDaXoa_TraNotFound` | Candidate có DeletedAt | `404 CANDIDATE_NOT_FOUND` | [BR-08] | ✅ `HR.UnitTests/Messages/MessagesControllerTests.cs::GetOrCreateDirect_UngVienDaXoa_TraNotFound` |

### 3.8 `ChatHub`

**File**: đề xuất `HR.UnitTests/Messages/ChatHubTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `HubCallerContext`, `IGroupManager`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `MSG-UT-044` | `JoinConversation_NguoiThamGia_VaoNhom` | Claim = CandidateUserId của hội thoại 5 | `AddToGroupAsync(connId, "Conversation_5")` | [BR-10] | ✅ `HR.UnitTests/Messages/ChatHubTests.cs::JoinConversation_NguoiThamGia_VaoNhom` |
| `MSG-UT-045` | `JoinConversation_NguoiNgoai_NemForbidden` | Claim = user khác | `HubException("Forbidden")`; không vào nhóm | [BR-10] | ✅ `HR.UnitTests/Messages/ChatHubTests.cs::JoinConversation_NguoiNgoai_NemForbidden` |
| `MSG-UT-046` | `JoinConversation_ClaimKhongHopLe_NemUnauthorized` | Không có claim NameIdentifier | `HubException("Unauthorized")` | [BR-10] | ✅ `HR.UnitTests/Messages/ChatHubTests.cs::JoinConversation_ClaimKhongHopLe_NemUnauthorized` |
| `MSG-UT-047` | `LeaveConversation_RoiNhom` | Gọi `LeaveConversation(5)` | `RemoveFromGroupAsync(connId, "Conversation_5")` | [BR-10] | ✅ `HR.UnitTests/Messages/ChatHubTests.cs::LeaveConversation_RoiNhom` |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL), `ResetDatabaseAsync`; client theo vai trò từ DataSeeder (NTD có `job:manage`, `cv:search`; ứng viên không có). Thư mục đề xuất: `HR.IntegrationTests/Messages/MessagesControllerIntegrationTests.cs`. Mọi endpoint mang `[Authorize]` ở cấp controller.

### 4.1 `GET /api/v1/messages/conversations` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MSG-IT-001` | Danh sách của mình | Seed 2 hội thoại của ứng viên A + 1 của B | `200`, `data` 2 phần tử, `unreadCount` theo phía A | [BR-02] [BR-06] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetConversations_ChiTraCuaMinh` |
| `MSG-IT-002` | Gộp hội thoại trùng trên MySQL | Seed 2 hội thoại cùng cặp | `200`, 1 phần tử; DB: bản trùng có `deleted_at`, tin nhắn chuyển sang bản chính | [BR-01] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetConversations_HoiThoaiTrung_DuocGop` |
| `MSG-IT-003` | Chưa đăng nhập | Ẩn danh | `401` | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetConversations_ChuaDangNhap_TraVe401` |

### 4.2 `GET /api/v1/messages/conversations/{id}` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MSG-IT-004` | Người tham gia xem | Ứng viên A, hội thoại có 3 tin, CandidateUnread 2 | `200`, `data.messages` 3 phần tử tăng dần; DB `candidate_unread_count = 0` | [BR-05] [BR-06] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetConversationById_NguoiThamGia_TraTinNhanVaResetUnread` |
| `MSG-IT-005` | Người ngoài | Ứng viên B xem hội thoại của A | `404`, `CONVERSATION_NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetConversationById_NguoiNgoai_TraVe404` |
| `MSG-IT-006` | Chưa đăng nhập | Ẩn danh | `401` | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetConversationById_ChuaDangNhap_TraVe401` |

### 4.3 `GET /api/v1/messages/by-application/{applicationId}` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MSG-IT-007` | NTD mở chat từ đơn | NTD công ty của tin | `200`, `data.conversationId > 0`; DB có hội thoại | [BR-04] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetByApplication_NhaTuyenDung_TaoHoiThoai` |
| `MSG-IT-008` | NTD công ty khác | NTD công ty Y | `404`, `APPLICATION_NOT_FOUND` | [BR-04] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetByApplication_CongTyKhac_TraVe404` |
| `MSG-IT-009` | Recruiter thứ hai | Công ty có recruiter A, B; B mở chat từ đơn rồi `GET /conversations/{id}` | Cả hai lời gọi `200` | [BR-09] | ✅ `HR.IntegrationTests/Messages/MessagesControllerIntegrationTests.cs::ByApplication_RecruiterThuHai_MoVaXemDuocHoiThoai` |
| `MSG-IT-010` | Chưa đăng nhập | Ẩn danh | `401` | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetByApplication_ChuaDangNhap_TraVe401` |

### 4.4 `POST /api/v1/messages/send` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MSG-IT-011` | Gửi thành công | Ứng viên A, `{ conversationId, content: "Chào anh" }` | `200`, `data.isMine = true`; DB: 1 `chat_messages`, `employer_unread_count +1`, 1 `notifications` `CHAT_MESSAGE` cho NTD | [BR-03] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::SendMessage_ThanhCong_LuuTinVaThongBao` |
| `MSG-IT-012` | Nội dung rỗng | `content: "  "` | `400`, `INVALID_CONTENT` | [BR-03] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::SendMessage_NoiDungRong_TraVe400` |
| `MSG-IT-013` | Gửi vào hội thoại người khác | Ứng viên B gửi vào hội thoại của A | `404`, `CONVERSATION_NOT_FOUND`; không có tin mới | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::SendMessage_HoiThoaiNguoiKhac_TraVe404` |
| `MSG-IT-014` | Chưa đăng nhập | Ẩn danh | `401` | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::SendMessage_ChuaDangNhap_TraVe401` |
| `MSG-IT-015` | Realtime | Client SignalR của NTD join `Conversation_{id}`; ứng viên gửi tin | NTD nhận `ReceiveMessage` đúng nội dung trong ≤ 2 giây | [BR-03] [BR-10] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::SendMessage_NguoiNhanDangKetNoi_NhanReceiveMessage` |

### 4.5 `POST /api/v1/messages/conversations/{id}/read` — `[Authorize]`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MSG-IT-016` | Đánh dấu đã đọc | NTD, EmployerUnread 3 | `200 true`; DB `employer_unread_count = 0` | [BR-05] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::MarkAsRead_NguoiThamGia_ResetUnread` |
| `MSG-IT-017` | Người ngoài | User khác | `404`, `CONVERSATION_NOT_FOUND` | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::MarkAsRead_NguoiNgoai_TraVe404` |
| `MSG-IT-018` | Chưa đăng nhập | Ẩn danh | `401` | [BR-02] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::MarkAsRead_ChuaDangNhap_TraVe401` |

### 4.6 `POST /api/v1/messages/shortlist-and-chat` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MSG-IT-019` | Shortlist & Chat | NTD công ty của tin, đơn APPLIED | `200`, `data.status = "SHORTLISTED"`, `data.conversationId > 0`; DB: đơn SHORTLISTED, 1 tin, 1 thông báo | [BR-07] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::ShortlistAndChat_ThanhCong` |
| `MSG-IT-020` | Ứng viên gọi | Client ứng viên (không có `job:manage`) | `403` | [BR-07] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::ShortlistAndChat_UngVien_TraVe403` |
| `MSG-IT-021` | NTD công ty khác | NTD công ty Y | `404`, `APPLICATION_NOT_FOUND` | [BR-07] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::ShortlistAndChat_CongTyKhac_TraVe404` |
| `MSG-IT-022` | Đơn đã tuyển | Đơn HIRED | `400`, `APPLICATION_STATUS_FINAL`; DB đơn giữ HIRED | [BR-07] | ✅ `HR.IntegrationTests/Messages/MessagesControllerIntegrationTests.cs::ShortlistAndChat_DonDaTuyen_TraVe400` |
| `MSG-IT-023` | Chưa đăng nhập | Ẩn danh | `401` | [BR-07] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::ShortlistAndChat_ChuaDangNhap_TraVe401` |

### 4.7 `POST /api/v1/messages/get-or-create-direct` — permission `cv:search` hoặc `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `MSG-IT-024` | NTD chat chủ động | NTD, `{ candidateUserId: <ứng viên>, jobId }` | `200`, `data.conversationId`; gọi lại lần 2 trả cùng id, không thêm tin | [BR-08] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetOrCreateDirect_NhaTuyenDung_TaoMotLan` |
| `MSG-IT-025` | Ứng viên gọi | Client ứng viên | `403` | [BR-08] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetOrCreateDirect_UngVien_TraVe403` |
| `MSG-IT-026` | Ứng viên không tồn tại | `candidateUserId: 999999` | `404`, `CANDIDATE_NOT_FOUND` | [BR-08] | ✅ `HR.IntegrationTests/Messages/MessagesEndpointsIntegrationTests.cs::GetOrCreateDirect_KhongTonTai_TraVe404` |
| `MSG-IT-027` | Nhắm vào tài khoản Admin | `candidateUserId` = Id Super Admin | `404`, `CANDIDATE_NOT_FOUND` (hiện `200` và tạo hội thoại) | [BR-08] | ✅ `HR.IntegrationTests/Messages/MessagesControllerIntegrationTests.cs::GetOrCreateDirect_NhamVaoTaiKhoanAdmin_TraVe404` |

---

## 5. Frontend Tests

### 5.1 `messages.service.ts`

**File**: đề xuất `frontend/src/app/features/messages/services/messages.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `MSG-FE-001` | `getConversations()` | Gọi | `api.get('/messages/conversations')` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::getConversations_WhenCalled_ShouldCallApiGet` |
| `MSG-FE-002` | `getConversationById(id)` | id 7 | `api.get('/messages/conversations/7')` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::getConversationById_WhenCalled_ShouldCallApiGetWithId` |
| `MSG-FE-003` | `getByApplicationId(id)` | id 12 | `api.get('/messages/by-application/12')` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::getByApplicationId_WhenCalled_ShouldCallApiGet` |
| `MSG-FE-004` | `sendMessage(data)` | `{ conversationId: 7, content: 'Hi' }` | `api.post('/messages/send', data)` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::sendMessage_WhenCalled_ShouldPostBody` |
| `MSG-FE-005` | `markAsRead(id)` | id 7 | `api.post('/messages/conversations/7/read')` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::markAsRead_WhenCalled_ShouldPostRead` |
| `MSG-FE-006` | `shortlistAndChat(data)` | `{ applicationId: 12, initialMessage }` | `api.post('/messages/shortlist-and-chat', data)` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::shortlistAndChat_WhenCalled_ShouldPostBody` |
| `MSG-FE-007` | `getOrCreateDirectConversation(id)` | id 30 | `api.post('/messages/get-or-create-direct', { candidateUserId: 30 })` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::getOrCreateDirectConversation_WhenCalled_ShouldPostCandidate` |

### 5.2 `cvs.service.ts` — `getOrCreateDirectChat`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `MSG-FE-008` | `getOrCreateDirectChat(candidateUserId, jobId)` | (30, 5) | `api.post('/messages/get-or-create-direct', { candidateUserId: 30, jobId: 5 })`, trả `res.data` | ✅ `frontend/src/app/features/messages/services/messages.service.spec.ts::getOrCreateDirectChat_WhenCalled_ShouldReturnData` |

### 5.3 Component

| ID | Thành phần | Test case | Kỳ vọng | TT |
|----|------------|-----------|---------|----|
| `MSG-FE-009` | Trang tin nhắn | Nhận sự kiện `app-chat-message-received` của hội thoại đang mở | Tin mới hiển thị cuối khung chat, không gọi lại API | 🚫 chưa có React Testing Library trong frontend (chỉ Vitest + jsdom) — kiểm thử thủ công ở mục 6 |
| `MSG-FE-010` | Trang tin nhắn | Gửi tin rỗng | Nút gửi bị vô hiệu, không gọi `sendMessage` | 🚫 chưa có React Testing Library trong frontend (chỉ Vitest + jsdom) — kiểm thử thủ công ở mục 6 |

---

## 6. End-to-End (Manual) Test Checklist

### MSG-E2E-01 Chat 2 chiều thời gian thực [BR-03, BR-05, BR-10]
- [ ] Trình duyệt A: `candidate@hr.local`; trình duyệt B: `employer@hr.local` (công ty của tin ứng viên đã nộp)
- [ ] B mở đơn ứng tuyển → "Nhắn tin"; gửi "Chào bạn"
- [ ] A mở `/messages`
- **Kỳ vọng**: A nhận toast/badge tin nhắn mới ngay không cần F5; mở hội thoại thấy tin; badge chưa đọc của A về 0, của B không đổi; A trả lời → B thấy ngay.

### MSG-E2E-02 Shortlist & Chat [BR-07]
- [ ] B ở màn hình duyệt CV bấm "Shortlist & Chat" với lời chào tuỳ chỉnh
- **Kỳ vọng**: Đơn chuyển "Phù hợp (Shortlisted)"; A nhận thông báo + email shortlist; hội thoại có tin mở đầu đúng lời chào.

### MSG-E2E-03 Shortlist đơn đã kết thúc — kiểm thử lại BUG-MSG-01 [BR-07]
- [ ] Trên bảng pipeline: nút "Shortlist & Chat" chỉ hiện ở cột APPLIED/SCREENING, không hiện ở INTERVIEW/OFFER/HIRED/REJECTED/WITHDRAWN
- [ ] Gọi thẳng API `POST /api/v1/messages/shortlist-and-chat` với đơn HIRED (hoặc REJECTED/WITHDRAWN/INTERVIEW/OFFER)
- **Kỳ vọng**: Báo lỗi "Trạng thái đơn nộp đã hoàn thành…"/"Không thể chuyển hồ sơ…"; trạng thái đơn không đổi; không gửi email/thông báo.

### MSG-E2E-04 Nhiều recruiter cùng công ty — kiểm thử lại BUG-MSG-02 [BR-09]
- [ ] Công ty có 2 recruiter A, B; B (không phải người tạo đầu tiên) mở chat từ một đơn và gửi tin
- **Kỳ vọng**: B thấy hội thoại trong danh sách và xem được lịch sử; ứng viên thấy tin của B.

### MSG-E2E-05 Chat chủ động từ Talent Pool [BR-08]
- [ ] B tìm ứng viên trong Talent Pool → "Nhắn tin"; bấm lần 2
- [ ] Gọi API `get-or-create-direct` với Id tài khoản Admin (kiểm thử lại BUG-MSG-03)
- **Kỳ vọng**: Lần 1 tạo hội thoại kèm tin chào, lần 2 mở lại đúng hội thoại cũ; Id không phải ứng viên → 404.

### MSG-E2E-06 Riêng tư hội thoại [BR-02, BR-10]
- [ ] Ứng viên C gọi `GET /api/v1/messages/conversations/<id hội thoại của A>` và `POST /send` vào hội thoại đó
- [ ] C mở DevTools gọi `invoke('JoinConversation', <id>)` trên `/hubs/chat`
- **Kỳ vọng**: API trả 404; hub báo "Forbidden"; C không nhận được tin nhắn của A.

### MSG-E2E-07 Hội thoại trùng được gộp [BR-01]
- [ ] Ứng viên nộp 2 đơn vào 2 tin của cùng công ty, NTD mở chat từ cả 2 đơn
- **Kỳ vọng**: Ứng viên và NTD chỉ thấy 1 hội thoại; `AppliedJobs` liệt kê cả 2 vị trí.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `roles` | Super Admin, 2 recruiter công ty X (A tạo trước, B), 1 recruiter công ty Y, 3 ứng viên (A, B, C; 1 hồ sơ họ tên rỗng) |
| `companies` / `employers` | Công ty X, Y; employer tương ứng |
| `jobs` | 2 tin của X, 1 tin của Y |
| `applications` | Ứng viên A: 2 đơn vào X (APPLIED, HIRED), 1 đơn vào Y; ứng viên B: 1 đơn WITHDRAWN vào X; 1 đơn xoá mềm |
| `conversations` | A–X có tin; 2 hội thoại trùng cặp B–X; 1 hội thoại xoá mềm |
| `chat_messages` | 3–5 tin mỗi hội thoại, có tin xoá mềm |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ unit test mục 3 pass; logic nhắn tin (controller hoặc handler sau khi tách) 100% line, ≥ 90% branch
- [ ] Toàn bộ integration test mục 4 pass; 7 endpoint đều có happy + ≥ 2 error path; có test SignalR
- [ ] FE spec mục 5.1–5.2 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] BUG-MSG-01..03 đã sửa, test 🐞 chuyển ✅
- [ ] Không có `console.error` trên FE khi thao tác happy path
- [ ] Code được ít nhất 1 dev khác review

---

## 9. Open Questions

- [ ] **Vi phạm Clean Architecture**: `MessagesController` inject `ApplicationDbContext` (Infrastructure) và chứa toàn bộ nghiệp vụ (~830 dòng). Đề xuất tách thành `HR.Application/Messages/{Queries,Commands}/**` dùng `IApplicationDbContext`, `INotificationSender`, `IChatNotifier`; khi tách, test mục 3 chuyển sang handler, giữ nguyên ID.
- [ ] **Thiết kế "hội thoại theo cặp người dùng" vs "theo cặp ứng viên – doanh nghiệp"** (README mục 1): code gắn hội thoại với một tài khoản recruiter cụ thể (BUG-MSG-02). Cần chốt: (a) hội thoại thuộc recruiter đang thao tác (test hiện viết theo phương án này), hay (b) hội thoại thuộc công ty, mọi recruiter của công ty đều đọc/gửi được.
- [ ] `GET /conversations` ghi dữ liệu (gộp hội thoại trùng) — tác dụng phụ trên GET, có thể chạy trùng khi 2 tab mở cùng lúc. Có chuyển việc gộp sang lúc tạo hội thoại (ràng buộc unique cặp) không?
- [ ] Chat chủ động không kiểm tra đã "mở khoá liên hệ" (`CandidateContactUnlock`) hay hạn mức gói dịch vụ — NTD gói FREE có được nhắn tin ứng viên bất kỳ không?
- [ ] Nội dung tin nhắn không giới hạn độ dài và không lọc HTML (FE phải render dạng text) — đề xuất giới hạn 4000 ký tự, trả `400` khi vượt.
- [ ] Thông báo chat tạo trực tiếp bằng `context.Notifications.Add` và đẩy theo nhóm `User_{id}` thay vì dùng `INotificationSender` (đẩy theo `Clients.User`) — hai đường gửi khác nhau, payload `ReceiveNotification` cũng khác (thiếu `id`, `notificationType`).
- [ ] `ShortlistAndChat` gửi email bằng `Task.Run` không chờ, nuốt lỗi (`catch { }`) — thuộc nợ kỹ thuật chung (test plan integrations). `ChatMessage.IsRead` không bao giờ được đặt `true` (chỉ reset bộ đếm).
- [x] BUG-MSG-01..03 đã đưa vào GUIDE Phụ lục G2 (BUG-MSG-01 mức Cao đã sửa; BUG-MSG-02/03 mức Trung bình còn mở).

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của README mục 3 (và `get-or-create-direct`) có ít nhất 1 happy + 2 error integration test
- [ ] Mọi action/handler và `ChatHub` có unit test
- [ ] Mọi BR trong mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi lỗi ở Phụ lục A có test 🐞 tương ứng
- [ ] Manual E2E checklist cover hết luồng chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản | Hành vi đúng / Cách sửa | Test case liên quan | Trạng thái |
|----|--------|--------------------|----------|--------------------------|---------------------|------------|
| `BUG-MSG-01` | Cao | `backend/src/HR.API/Controllers/MessagesController.cs:631-634` | "Shortlist & Chat" gán thẳng `app.Status = SHORTLISTED` không qua `ApplicationStatusRules`: đơn HIRED/REJECTED/WITHDRAWN/OFFER bị kéo về SHORTLISTED, gửi email/thông báo sai | Áp dụng cùng quy tắc với `ChangeApplicationStatusHandler` (HIRED/REJECTED → `400 APPLICATION_STATUS_FINAL`; `CanTransition` sai → `400 APPLICATION_INVALID_STATUS_TRANSITION`), tốt nhất gửi `ChangeApplicationStatusCommand` qua MediatR | `MSG-UT-036`, `MSG-UT-037`, `MSG-IT-022`, `MSG-E2E-03` | Đã sửa (kiểm tra trạng thái ngay trong controller; frontend chỉ hiện nút "Shortlist & Chat" ở cột APPLIED/SCREENING) |
| `BUG-MSG-02` | Trung bình | `backend/src/HR.API/Controllers/MessagesController.cs:394-396, 466-468, 670-672` | Hội thoại tạo từ đơn luôn gắn `EmployerUserId` = employer **đầu tiên** của công ty; recruiter khác của công ty mở/gửi thì bị `GetConversationById`/`MarkAsRead` trả 404 vì không phải người tham gia, tin họ gửi nằm trong hội thoại của người khác | Dùng recruiter đang thao tác (nếu thuộc công ty) làm `EmployerUserId`; chỉ lùi về employer đầu tiên khi người thao tác là Admin (hoặc theo quyết định mục 9) | `MSG-UT-016`, `MSG-IT-009`, `MSG-E2E-04` | Đã sửa |
| `BUG-MSG-03` | Trung bình | `backend/src/HR.API/Controllers/MessagesController.cs:774-782` | `get-or-create-direct` lùi về bảng `Users` khi không có `Candidate` → NTD tạo được hội thoại (và gửi tin chào) với Admin/NTD khác hoặc ứng viên đã xoá | Chỉ chấp nhận `Candidate` tồn tại, chưa xoá; ngược lại `404 CANDIDATE_NOT_FOUND` | `MSG-UT-042`, `MSG-UT-043`, `MSG-IT-027`, `MSG-E2E-05` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `MSG-UT-004`, `MSG-UT-015`, `MSG-UT-033`, `MSG-UT-041` | `MSG-IT-002` | `MSG-E2E-07` |
| [BR-02] | `MSG-UT-002`, `MSG-UT-007`, `MSG-UT-008`, `MSG-UT-018`, `MSG-UT-020`, `MSG-UT-030` | `MSG-IT-001`, `MSG-IT-003`, `MSG-IT-005`, `MSG-IT-006`, `MSG-IT-010`, `MSG-IT-013`, `MSG-IT-014`, `MSG-IT-017`, `MSG-IT-018` | `MSG-E2E-06` |
| [BR-03] | `MSG-UT-017`, `MSG-UT-019`, `MSG-UT-021` … `MSG-UT-025` | `MSG-IT-011`, `MSG-IT-012`, `MSG-IT-015` | `MSG-E2E-01` |
| [BR-04] | `MSG-UT-012` … `MSG-UT-015`, `MSG-UT-026`, `MSG-UT-027`, `MSG-UT-028` | `MSG-IT-007`, `MSG-IT-008` | `MSG-E2E-01` |
| [BR-05] | `MSG-UT-010`, `MSG-UT-011`, `MSG-UT-029` | `MSG-IT-004`, `MSG-IT-016` | `MSG-E2E-01` |
| [BR-06] | `MSG-UT-001` … `MSG-UT-006`, `MSG-UT-009` | `MSG-IT-001`, `MSG-IT-004` | `MSG-E2E-07` |
| [BR-07] | `MSG-UT-031` … `MSG-UT-038` | `MSG-IT-019` … `MSG-IT-023` | `MSG-E2E-02`, `MSG-E2E-03` |
| [BR-08] | `MSG-UT-039` … `MSG-UT-043` | `MSG-IT-024` … `MSG-IT-027` | `MSG-E2E-05` |
| [BR-09] | `MSG-UT-016` | `MSG-IT-009` | `MSG-E2E-04` |
| [BR-10] | `MSG-UT-044` … `MSG-UT-047` | `MSG-IT-015` | `MSG-E2E-01`, `MSG-E2E-06` |
