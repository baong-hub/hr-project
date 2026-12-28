# 05 — Test Plan: Interview Scheduling (Lịch phỏng vấn)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Lịch phỏng vấn (lên lịch nhiều vòng, ứng viên phản hồi, huỷ, đổi trạng thái, đánh giá, đồng bộ lịch .ics/Google Calendar, nhắc lịch). Dev viết test/sửa code theo file này; khi xong chỉ đổi ký hiệu cột TT.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `02-data-model.md`, `03-api-contract.md`, `04-ui-spec.md` (bản 2026-08-19). Lưu ý: 03 chỉ mô tả EP-01..EP-05; các endpoint `status`, `evaluations`, `calendar.ics`, `calendar-sync` chưa có trong 03 — test plan này là nguồn đặc tả hành vi cho các endpoint đó.
> **Phạm vi code**:
> - `backend/src/HR.Application/Interviews/**` — `Commands.cs`, `CommandHandlers.cs` (Schedule, Respond, Cancel, UpdateInterviewStatus, SubmitInterviewEvaluation), `Queries.cs`, `QueryHandlers.cs` (GetInterviews, GetInterviewById, GetInterviewEvaluations), `Queries/GetInterviewCalendarSyncQuery.cs`, `Validators.cs`, `Dtos.cs`
> - Helper phân quyền dùng chung: `Common/Helpers/RecruitmentAccessHelper.cs` (`CanAccessCandidateRecordAsync`, `IsCompanyRecruiterAsync`)
> - Nhắc lịch nền: `backend/src/HR.Infrastructure/Services/InterviewReminderService.cs` ([BR-03])
> - `backend/src/HR.API/Controllers/InterviewsController.cs`
> - FE: `frontend/src/app/core/services/interviews.service.ts`, `features/interviews/pages/InterviewsPage.tsx`, `features/applications/components/ScheduleInterviewModal.tsx`

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được
> Với ca ✅: `File::Method` = đường dẫn ở dòng **File** của mục (tương đối từ `backend/tests/`) + tên ở cột *Test method*. Đã kiểm chứng bằng grep ngày 2026-12-17.

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `INT` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 5 Command Handler, 4 Query Handler, 2 Validator, `InterviewReminderService` | xUnit + FluentAssertions + NSubstitute + EF Core InMemory | ✅ |
| Integration (BE) | 10 route của `InterviewsController`: HTTP → MediatR → MySQL | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL | ✅ |
| Unit (FE) | `interviews.service.ts` | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `InterviewsPage`, `ScheduleInterviewModal` | Vitest + React Testing Library | 🟡 (khuyến khích) |
| E2E | Luồng NTD ↔ ứng viên xuyên trang | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch** (trừ nhánh không thể xảy ra — xem ghi chú từng mục).
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400 tuỳ endpoint).
- FE: mỗi method public của service ≥ 1 ca.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | `StartTime` phải lớn hơn thời điểm hiện tại; `EndTime > StartTime`; `InterviewType` ∈ {ONLINE, OFFLINE, PHONE}; `LocationOrLink` bắt buộc, ≤ 255 ký tự | 01-spec BR-01; `Interviews/Validators.cs:13-34` |
| [BR-02] | Chỉ lên lịch khi đơn ở `SHORTLISTED` hoặc `INTERVIEW`; trạng thái khác → `400 INTERVIEW_INVALID_APPLICATION_STATUS` | 01-spec BR-02 (xem mục 9); `CommandHandlers.cs:41-42` |
| [BR-03] | Nhắc lịch qua email cho ứng viên và người phỏng vấn với buổi `INTERVIEW_SCHEDULED`/`INTERVIEW_INVITATION` bắt đầu trong 2–2,5 giờ tới; mỗi buổi chỉ nhắc 1 lần (`ReminderSentAt`) | 01-spec BR-03; `InterviewReminderService.cs:22-37, 84-98` |
| [BR-04] | Kết quả đánh giá: `PASS` → đơn `OFFER`, `FAIL` → đơn `REJECTED` (chỉ khi `ApplicationStatusRules.CanTransition` cho phép — không đảo trạng thái cuối HIRED/WITHDRAWN); `NEXT_ROUND` giữ trạng thái đơn | 01-spec BR-04 (xem mục 9); `CommandHandlers.cs:406-476` |
| [BR-05] | Chỉ NTD thuộc công ty sở hữu tin mới được lên lịch / huỷ / đổi trạng thái / đánh giá; Admin (`IsAdmin`) được đổi trạng thái; SuperAdmin được đánh giá | `CommandHandlers.cs:50, 215, 288, 353` |
| [BR-06] | Mỗi lần lên lịch tạo vòng mới: `RoundNumber` = số vòng hiện có + 1, `RoundName` = "Vòng N", trạng thái `INTERVIEW_INVITATION`; đơn chuyển sang `INTERVIEW` | 01-spec US-01; `CommandHandlers.cs:57-82` |
| [BR-07] | Chỉ ứng viên được mời mới phản hồi; chỉ phản hồi lời mời `INTERVIEW_INVITATION` (riêng qua `/status` được từ chối lịch đã `INTERVIEW_SCHEDULED`); từ chối qua `/respond` bắt buộc lý do; lý do được nối vào `Notes` | 01-spec US-02; `CommandHandlers.cs:166-184, 256-280`; `Validators.cs:52-54` |
| [BR-08] | Không huỷ lịch đã `INTERVIEW_COMPLETED`, `EVALUATION` hoặc `CANCELLED` | `CommandHandlers.cs:219-225` |
| [BR-09] | Đánh giá 6 tiêu chí, mỗi điểm bị kẹp về [0, 10]; `OverallScore` = trung bình 6 tiêu chí làm tròn 1 chữ số; sau đánh giá lịch chuyển `INTERVIEW_COMPLETED`; `Result` ∈ {PASS, FAIL, NEXT_ROUND} (không phân biệt hoa thường) | 01-spec US-03; `CommandHandlers.cs:359-396` |
| [BR-10] | Phạm vi dữ liệu: ứng viên chỉ thấy lịch của mình; NTD chỉ thấy lịch công ty mình; SuperAdmin thấy tất cả; người khác danh sách rỗng; xem chi tiết lịch không liên quan → 404 (không lộ sự tồn tại) | 01-spec mục 2.3; `QueryHandlers.cs:38-62, 151-153` |
| [BR-11] | Đánh giá phỏng vấn là dữ liệu nội bộ: chỉ NTD của công ty (hoặc Admin) xem được, mới nhất trước; ứng viên không xem được | `InterviewsController.cs:128`; `QueryHandlers.cs:181-192` |
| [BR-12] | File `.ics` tải được không cần đăng nhập nhưng bắt buộc token ký số (purpose `interview-ics`) gắn với đúng id; `calendar-sync` chỉ cho người liên quan; lịch đã xoá mềm không đồng bộ | `InterviewsController.cs:136-145`; `GetInterviewCalendarSyncQuery.cs:48-55, 109` |
| [BR-13] | Thông báo: lên lịch → notification `INTERVIEW_INVITE` + email mời + Zalo ZNS (nếu có SĐT); đánh giá PASS/FAIL → notification `APPLICATION_STATUS` + email; NEXT_ROUND → chỉ notification. Email/ZNS chạy nền, không chặn request | `CommandHandlers.cs:86-127, 413-475` |

### 2.2 Độ phủ hiện tại (unit + integration, report 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `ScheduleInterviewCommandHandler` | 100% | |
| `RespondInterviewCommandHandler` | 100% | |
| `CancelInterviewCommandHandler` | **88%** | Thiếu nhánh huỷ lịch đã kết thúc/đã huỷ (`CommandHandlers.cs:223-224`) → `INT-UT-022` |
| `UpdateInterviewStatusCommandHandler` | 100% | |
| `SubmitInterviewEvaluationCommandHandler` | 100% | |
| `GetInterviewsQueryHandler`, `GetInterviewByIdQueryHandler`, `GetInterviewEvaluationsQueryHandler` | 100% | |
| `GetInterviewCalendarSyncHandler` | 100% | |
| `ScheduleInterviewValidator`, `RespondInterviewValidator` | 100% | |
| `InterviewReminderService` | 75% | Chỉ có ca happy path |
| `InterviewsController` | **0%** | Chưa có integration test nào |

Khoảng trống: toàn bộ tầng HTTP (Controller, permission, mapping DTO mặc định, `calendar.ics`) chưa được kiểm thử; FE service chưa có spec; một số nhánh biên (người gọi không phải NTD, side-effect khi thiếu email/SĐT) chưa có ca riêng.

---

## 3. Unit Tests (Backend)

Dữ liệu dùng chung: `HR.UnitTests/Interviews/InterviewTestData.cs` (SeedRecruitment: công ty "VNG Tech", NTD "Tran Thi HR", ứng viên "Le Van C" có email + SĐT, đơn `AppId`; SeedInterviews; công ty/NTD/ứng viên "khác"; người lạ `StrangerUserId`).

### 3.1 `ScheduleInterviewCommandHandler`

**File**: `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`, `IDateTimeProvider`, `INotificationSender`, `IEmailService`, `IZaloZnsService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-001` | `Schedule_KhiDonUngTuyenKhongTonTai_NemNotFound` | applicationId = 12345 không tồn tại | `NotFoundException` code `INTERVIEW_NOT_FOUND` | — | ✅ |
| `INT-UT-002` | `Schedule_KhiDonChuaSoTuyen_NemBadRequest` | [Theory] đơn APPLIED / SCREENING / REJECTED | `BadRequestException` `INTERVIEW_INVALID_APPLICATION_STATUS`; không tạo Interview | [BR-02] | ✅ |
| `INT-UT-003` | `Schedule_KhiDonDaRutHoacDaChot_NemBadRequest` | [Theory] đơn WITHDRAWN / OFFER / HIRED | `BadRequestException` `INTERVIEW_INVALID_APPLICATION_STATUS`; không tạo Interview, không gửi thông báo | [BR-02] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Schedule_KhiDonDaRutHoacDaChot_NemBadRequest` |
| `INT-UT-004` | `Schedule_KhiNtdCongTyKhac_NemForbiddenVaKhongTaoLich` | NTD thuộc công ty khác công ty của tin | `ForbiddenException` `INTERVIEW_FORBIDDEN`; 0 Interview; notification không được gọi | [BR-05] | ✅ |
| `INT-UT-005` | `Schedule_KhiNguoiGoiKhongPhaiNtd_NemForbidden` | UserId là ứng viên / user không có bản ghi Employer | `ForbiddenException` `INTERVIEW_FORBIDDEN`; đơn giữ nguyên trạng thái | [BR-05] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Schedule_KhiNguoiGoiKhongPhaiNtd_NemForbidden` |
| `INT-UT-006` | `Schedule_KhiHinhThucKhongHopLe_NemBadRequest` | InterviewType = "VIDEO_CALL" (lọt validator) | `BadRequestException` `VALIDATION_FAILED` | [BR-01] | ✅ |
| `INT-UT-007` | `Schedule_KhiHopLe_TaoVong1ChuyenDonSangInterviewVaGuiThongBao` | Đơn SHORTLISTED, NTD cùng công ty, ONLINE | DTO: status `INTERVIEW_INVITATION`, CompanyName, CandidateEmail, EmployerName; DB: RoundNumber 1, "Vòng 1", InterviewerId = Employer.Id, CreatedAt = `IDateTimeProvider.Now`; đơn → `INTERVIEW`; notification `INTERVIEW_INVITE` link `/interviews` 1 lần; email mời đúng tham số; ZNS tới SĐT ứng viên | [BR-06] [BR-13] | ✅ |
| `INT-UT-008` | `Schedule_KhiDaCoMotVong_TaoVong2` | Đơn INTERVIEW, đã có 1 vòng COMPLETED | Vòng mới RoundNumber 2, RoundName "Vòng 2" | [BR-02] [BR-06] | ✅ |
| `INT-UT-009` | `Schedule_KhiNtdKhongCoTen_EmployerNameLaTenCongTy` | FullName NTD rỗng | `EmployerName` = "VNG Tech" | — | ✅ |
| `INT-UT-010` | `Schedule_KhiUngVienKhongCoEmailVaSdt_ChiGuiThongBaoTrongHeThong` | User ứng viên Email rỗng, Phone/PhoneNumber null | Lịch vẫn tạo; notification 1 lần; `SendInterviewInvitationAsync` và `SendInterviewInvitationZnsAsync` KHÔNG được gọi; DTO CandidateEmail = "" | [BR-13] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Schedule_KhiUngVienKhongCoEmailVaSdt_ChiGuiThongBaoTrongHeThong` |
| `INT-UT-011` | `Schedule_HinhThucChuThuong_LuuDungEnum` | InterviewType = "offline" (gọi thẳng handler) | Lưu `InterviewType.OFFLINE`; DTO InterviewType "OFFLINE" | — | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Schedule_HinhThucChuThuong_LuuDungEnum` |

### 3.2 `RespondInterviewCommandHandler`

**File**: `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-012` | `Respond_KhiLichKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` `INTERVIEW_NOT_FOUND` | — | ✅ |
| `INT-UT-013` | `Respond_KhiKhongPhaiUngVienDuocMoi_NemForbidden` | Ứng viên khác gọi | `ForbiddenException` `INTERVIEW_FORBIDDEN` | [BR-07] | ✅ |
| `INT-UT-014` | `Respond_KhiLoiMoiKhongConCho_NemBadRequest` | Lịch đã INTERVIEW_SCHEDULED | `BadRequestException` `INTERVIEW_INVALID_APPLICATION_STATUS`, trạng thái không đổi | [BR-07] | ✅ |
| `INT-UT-015` | `Respond_KhiChapNhan_ChuyenSangDaLenLich` | Accept = true | Trả `true`; status `INTERVIEW_SCHEDULED` | [BR-07] | ✅ |
| `INT-UT-016` | `Respond_KhiTuChoiCoLyDo_ChuyenDeclinedVaGhiLyDo` | Accept = false, Reason "Bận việc" | status `DECLINED`; Notes chứa "[Ứng viên từ chối] Bận việc" | [BR-07] | ✅ |
| `INT-UT-017` | `Respond_KhiTuChoiKhongLyDo_ChuyenDeclinedGiuNguyenGhiChu` | Accept = false, Reason null (gọi thẳng handler, bỏ qua validator) | status `DECLINED`; Notes giữ nguyên giá trị cũ | [BR-07] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Respond_KhiTuChoiKhongLyDo_ChuyenDeclinedGiuNguyenGhiChu` |
| `INT-UT-088` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::Respond_UngVienXacNhan_BaoNtdDaLenLich` | Ứng viên được mời chấp nhận lời mời | Lịch `INTERVIEW_SCHEDULED`; NTD (interviewer) nhận "Ứng viên đã xác nhận lịch phỏng vấn" có tên ứng viên + vị trí, link `/interviews` | BUG-INT-03 | ✅ |
| `INT-UT-089` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::Respond_UngVienTuChoiCoLyDo_BaoNtdKemLyDo` | Ứng viên từ chối, lý do "Trùng lịch công tác" | Lịch `DECLINED`; NTD nhận "Ứng viên đã từ chối lịch phỏng vấn" kèm "Lý do: …" | BUG-INT-03 | ✅ |
| `INT-UT-090` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::Respond_KhongPhaiUngVienDuocMoi_KhongGuiThongBao` | Ứng viên khác phản hồi | `ForbiddenException`; không gửi thông báo | BUG-INT-03 | ✅ |
| `INT-UT-091` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::Respond_GuiThongBaoLoi_VanLuuPhanHoi` | `INotificationSender` ném lỗi | Trả `true`, lịch vẫn `INTERVIEW_SCHEDULED` | BUG-INT-03 | ✅ |
| `INT-UT-092` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::Respond_LichCuKhongCoInterviewer_GuiNguoiDangTin` | Lịch cũ `InterviewerId = 0` | Thông báo gửi cho NTD đăng tin | BUG-INT-03 | ✅ |

### 3.3 `CancelInterviewCommandHandler` (hiện 88% line)

**File**: `HR.UnitTests/Interviews/CancelInterviewCommandHandlerTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-018` | `Handle_WhenInterviewNotFound_ShouldThrowNotFoundException` | Id 999 | `NotFoundException` `INTERVIEW_NOT_FOUND` ("Lịch phỏng vấn không tồn tại") | — | ✅ |
| `INT-UT-019` | `Handle_WhenEmployerFromDifferentCompany_ShouldThrowForbiddenException` | NTD công ty 1, tin công ty 2 | `ForbiddenException` `INTERVIEW_FORBIDDEN` | [BR-05] | ✅ |
| `INT-UT-020` | `Cancel_KhiNguoiGoiKhongPhaiNtd_NemForbidden` | UserId không có bản ghi Employer (ứng viên của chính lịch) | `ForbiddenException` `INTERVIEW_FORBIDDEN`; trạng thái không đổi | [BR-05] | ✅ `HR.UnitTests/Interviews/CancelInterviewCommandHandlerTests.cs::Cancel_KhiNguoiGoiKhongPhaiNtd_NemForbidden` |
| `INT-UT-021` | `Handle_WhenValidRequest_ShouldSetStatusCancelled` | NTD cùng công ty, lịch INTERVIEW_SCHEDULED | Trả `true`; status `CANCELLED` | — | ✅ |
| `INT-UT-022` | `Cancel_KhiLichDaKetThucHoacDaHuy_NemBadRequest` | [Theory] status INTERVIEW_COMPLETED / EVALUATION / CANCELLED | `BadRequestException` `INTERVIEW_INVALID_APPLICATION_STATUS`; trạng thái không đổi (phủ `CommandHandlers.cs:223-224` → 100%) | [BR-08] | ✅ `HR.UnitTests/Interviews/CancelInterviewCommandHandlerTests.cs::Cancel_KhiLichDaKetThucHoacDaHuy_NemBadRequest` |
| `INT-UT-023` | `Cancel_KhiLoiMoiDangChoHoacBiTuChoi_ChuyenCancelled` | [Theory] status INTERVIEW_INVITATION / DECLINED | Trả `true`; status `CANCELLED` | [BR-08] | ✅ `HR.UnitTests/Interviews/CancelInterviewCommandHandlerTests.cs::Cancel_KhiLoiMoiDangChoHoacBiTuChoi_ChuyenCancelled` |

### 3.4 `UpdateInterviewStatusCommandHandler`

**File**: `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService` (`UserId`, `IsAdmin`)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-024` | `UpdateStatus_KhiLichKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` `INTERVIEW_NOT_FOUND` | — | ✅ |
| `INT-UT-025` | `UpdateStatus_UngVienXacNhanLoiMoi_ChuyenDaLenLich` | [Theory] ứng viên gửi "accepted" / "INTERVIEW_SCHEDULED" khi lịch INTERVIEW_INVITATION | status `INTERVIEW_SCHEDULED` | [BR-07] | ✅ |
| `INT-UT-026` | `UpdateStatus_UngVienTuChoiLichDaXacNhan_ChuyenDeclinedVaGhiLyDo` | Lịch INTERVIEW_SCHEDULED, ứng viên gửi DECLINED + lý do | status `DECLINED`; Notes chứa "[Ứng viên từ chối] …" | [BR-07] | ✅ |
| `INT-UT-027` | `UpdateStatus_UngVienMoLaiLichKhongConCho_NemNotPending` | [Theory] (CANCELLED, ACCEPTED), (INTERVIEW_COMPLETED, DECLINED), (INTERVIEW_SCHEDULED, ACCEPTED) | `BadRequestException` `INTERVIEW_NOT_PENDING`; trạng thái không đổi | [BR-07] | ✅ |
| `INT-UT-028` | `UpdateStatus_UngVienDatTrangThaiCuaNtd_NemInvalidStatus` | Ứng viên gửi CANCELLED khi lịch đang chờ | `BadRequestException` `INVALID_STATUS` | [BR-07] | ✅ |
| `INT-UT-029` | `UpdateStatus_NtdCongTyKhac_NemForbidden` | NTD công ty khác, không phải Admin | `ForbiddenException` `INTERVIEW_FORBIDDEN` | [BR-05] | ✅ |
| `INT-UT-030` | `UpdateStatus_NtdCungCongTy_CapNhatDungTrangThai` | [Theory] CANCELLED→CANCELLED, "completed"/INTERVIEW_COMPLETED→INTERVIEW_COMPLETED, ACCEPTED→INTERVIEW_SCHEDULED, EVALUATION→EVALUATION; kèm Reason | Đúng trạng thái kỳ vọng; Notes chứa "[Ghi chú] <Reason>" | [BR-05] | ✅ |
| `INT-UT-031` | `UpdateStatus_NtdGuiTrangThaiLa_NemInvalidStatus` | [Theory] "FOO" / "" / "99" (số không thuộc enum) | `BadRequestException` `INVALID_STATUS` | — | ✅ |
| `INT-UT-032` | `UpdateStatus_AdminKhongThuocCongTy_VanDuocHuy` | `IsAdmin = true`, không có Employer | status `CANCELLED` | [BR-05] | ✅ |
| `INT-UT-033` | `UpdateStatus_NguoiKhongPhaiNtdKhongPhaiUngVien_NemForbidden` | User lạ (không Employer, không Admin, không phải ứng viên của lịch) | `ForbiddenException` `INTERVIEW_FORBIDDEN` | [BR-05] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::UpdateStatus_NguoiKhongPhaiNtdKhongPhaiUngVien_NemForbidden` |
| `INT-UT-034` | `UpdateStatus_NtdKhongCoLyDo_KhongThayDoiGhiChu` | NTD gửi COMPLETED, Reason null | status `INTERVIEW_COMPLETED`; Notes giữ nguyên | — | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::UpdateStatus_NtdKhongCoLyDo_KhongThayDoiGhiChu` |
| `INT-UT-093` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::UpdateStatus_UngVienPhanHoiQuaPatchStatus_BaoNtd` | [Theory] ứng viên gửi `ACCEPTED`, `INTERVIEW_SCHEDULED`, `DECLINED` qua PATCH /status | NTD nhận thông báo xác nhận / từ chối tương ứng | BUG-INT-03 | ✅ |
| `INT-UT-094` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::UpdateStatus_UngVienHuyLichDaXacNhan_BaoNtdTuChoi` | Lịch `INTERVIEW_SCHEDULED`; ứng viên `DECLINED` lý do "Ốm" | NTD nhận "Ứng viên đã từ chối…" kèm "Lý do: Ốm" | BUG-INT-03 | ✅ |
| `INT-UT-095` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::UpdateStatus_NtdTuDoiTrangThai_KhongTuBaoChinhMinh` | NTD đổi lịch sang `CANCELLED` | Lịch `CANCELLED`; không gửi thông báo | BUG-INT-03 | ✅ |
| `INT-UT-096` | `HR.UnitTests/Interviews/InterviewResponseNotificationTests.cs::UpdateStatus_TrangThaiKhongHopLe_KhongGuiThongBao` | Ứng viên gửi `COMPLETED` | `BadRequestException`; không gửi thông báo | BUG-INT-03 | ✅ |

### 3.5 `SubmitInterviewEvaluationCommandHandler`

**File**: `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService` (`UserId`, `IsSuperAdmin`), `INotificationSender`, `IEmailService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-035` | `Evaluate_KhiLichKhongTonTai_NemNotFound` | InterviewId không tồn tại | `NotFoundException` `INTERVIEW_NOT_FOUND` | — | ✅ |
| `INT-UT-036` | `Evaluate_KhiNtdCongTyKhac_NemForbidden` | NTD công ty khác, không SuperAdmin | `ForbiddenException` `INTERVIEW_FORBIDDEN`; không lưu đánh giá | [BR-05] | ✅ |
| `INT-UT-037` | `Evaluate_KhiKetQuaKhongHopLe_NemInvalidResult` | Result = "MAYBE" | `BadRequestException` `INVALID_RESULT` | [BR-09] | ✅ |
| `INT-UT-038` | `Evaluate_KhiDat_GioiHanDiem0Den10_TinhDiemTrungBinh_ChuyenDonSangOffer` | PASS, có điểm > 10 và < 0 | Điểm kẹp [0,10]; OverallScore đúng (làm tròn 1 số); lịch `INTERVIEW_COMPLETED`; đơn `OFFER`; notification "Chúc mừng…" + email `OFFER` | [BR-04] [BR-09] [BR-13] | ✅ |
| `INT-UT-039` | `Evaluate_KhiTruot_ChuyenDonSangRejectedVaGuiEmail` | FAIL, đơn INTERVIEW | Đơn `REJECTED`; email `REJECTED`; notification | [BR-04] [BR-13] | ✅ |
| `INT-UT-040` | `Evaluate_KhiVaoVongSau_GiuTrangThaiDonVaThongBaoUngVien` | NEXT_ROUND | Đơn giữ `INTERVIEW`; notification link `/interviews`; không gửi email | [BR-04] [BR-13] | ✅ |
| `INT-UT-041` | `Evaluate_DanhGiaMuon_KhongDaoTrangThaiCuoiCuaDon` | [Theory] (FAIL, HIRED), (PASS, WITHDRAWN) | Đơn giữ nguyên trạng thái cuối; vẫn lưu đánh giá | [BR-04] | ✅ |
| `INT-UT-042` | `Evaluate_SuperAdminKhongThuocCongTy_VanDuocDanhGia` | `IsSuperAdmin = true`, không Employer | Lưu đánh giá, trả DTO | [BR-05] | ✅ |
| `INT-UT-043` | `Evaluate_KetQuaChuThuong_ParseDuoc` | Result = "pass" | Result lưu `PASS`; DTO Result "PASS" | [BR-09] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Evaluate_KetQuaChuThuong_ParseDuoc` |
| `INT-UT-044` | `Evaluate_UngVienKhongCoEmail_ChiGuiThongBao` | PASS, User ứng viên Email rỗng | Notification 1 lần; `SendApplicationStatusEmailAsync` KHÔNG được gọi | [BR-13] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Evaluate_UngVienKhongCoEmail_ChiGuiThongBao` |
| `INT-UT-045` | `Evaluate_DiemBienDung0Va10_KhongBiKep` | Mọi điểm = 0 hoặc = 10 | Lưu nguyên giá trị; OverallScore = 0 / 10 | [BR-09] | ✅ `HR.UnitTests/Interviews/InterviewCommandHandlersTests.cs::Evaluate_DiemBienDung0Va10_KhongBiKep` |

### 3.6 `GetInterviewsQueryHandler`

**File**: `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService` (`UserId`, `IsSuperAdmin`)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-046` | `GetInterviews_UngVien_ChiThayLichCuaMinh` | 2 lịch của 2 ứng viên; ứng viên A gọi | Chỉ lịch của A | [BR-10] | ✅ |
| `INT-UT-047` | `GetInterviews_Ntd_ChiThayLichCuaCongTyMinh` | 2 công ty; NTD công ty 1 gọi | Chỉ lịch công ty 1 | [BR-10] | ✅ |
| `INT-UT-048` | `GetInterviews_NguoiKhongPhaiUngVienHayNtd_KhongThayGi` | User lạ | `Items` rỗng, `Total = 0` | [BR-10] | ✅ |
| `INT-UT-049` | `GetInterviews_SuperAdmin_ThayTatCa` | `IsSuperAdmin = true` | Thấy cả 2 lịch | [BR-10] | ✅ |
| `INT-UT-050` | `GetInterviews_LocTheoTrangThai_KhongPhanBietHoaThuong` | Status = "interview_scheduled" | Chỉ lịch có trạng thái đó | — | ✅ |
| `INT-UT-051` | `GetInterviews_TimKiem_KhopNhieuTruong` | [Theory] "marketing" (vị trí), "LE VAN" (ứng viên), "tran thi" (người phỏng vấn), " other co " (công ty, có khoảng trắng) | Đúng 1 lịch kỳ vọng | — | ✅ |
| `INT-UT-052` | `GetInterviews_SapXep_DungThuTu` | [Theory] startTime / -startTime / createdAt / -createdAt / null (mặc định -startTime) | Đúng thứ tự | — | ✅ |
| `INT-UT-053` | `GetInterviews_PhanTrang_GioiHanThamSoKhongHopLe` | Page = 0, PageSize = 0 / 500 | Page = 1; PageSize kẹp [1, 100] | — | ✅ |
| `INT-UT-054` | `GetInterviews_Trang2KichThuoc1_TraVePhanTuThuHai` | Page 2, PageSize 1 | 1 phần tử thứ hai; `Total` = 2 | — | ✅ |

### 3.7 `GetInterviewByIdQueryHandler`

**File**: `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService` (`UserId`, `IsAdmin`)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-055` | `GetById_KhiKhongTonTai_TraVeNull` | Id không tồn tại | `null` (Controller → 404 `INTERVIEW_NOT_FOUND`) | — | ✅ |
| `INT-UT-056` | `GetById_NguoiKhongLienQuan_TraVeNull` | [Theory] ứng viên khác / NTD công ty khác / người lạ | `null` | [BR-10] | ✅ |
| `INT-UT-057` | `GetById_UngVienHoacNtdCuaCongTy_XemDuocChiTiet` | [Theory] ứng viên của lịch / NTD cùng công ty | DTO đủ trường (JobTitle, CandidateName, CandidateEmail, CompanyName, Status, EmployerName) | [BR-10] | ✅ |
| `INT-UT-058` | `GetById_NguoiPhongVanKhongCoTen_DungTenCongTy` | FullName người phỏng vấn rỗng | `EmployerName` = tên công ty | — | ✅ |
| `INT-UT-059` | `GetById_Admin_XemDuocMoiLich` | `IsAdmin = true`, không phải ứng viên/NTD | Trả DTO | [BR-10] | ✅ `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs::GetById_Admin_XemDuocMoiLich` |

### 3.8 `GetInterviewEvaluationsQueryHandler`

**File**: `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-060` | `GetEvaluations_NtdCuaCongTy_ThayDanhGiaMoiNhatTruoc` | 2 đánh giá khác CreatedAt | Đủ 2, sắp CreatedAt giảm dần | [BR-11] | ✅ |
| `INT-UT-061` | `GetEvaluations_KhongPhaiNtdCuaCongTy_TraVeRong` | [Theory] ứng viên của lịch / NTD công ty khác | Danh sách rỗng | [BR-11] | ✅ |
| `INT-UT-062` | `GetEvaluations_KhiLichKhongTonTai_TraVeRong` | InterviewId không tồn tại | Danh sách rỗng | — | ✅ |
| `INT-UT-063` | `GetEvaluations_Admin_ThayDanhGia` | `IsAdmin = true` | Trả đủ đánh giá | [BR-11] | ✅ `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs::GetEvaluations_Admin_ThayDanhGia` |

### 3.9 `GetInterviewCalendarSyncHandler`

**File**: `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`, `IUrlSigner`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-064` | `CalendarSync_KhiKhongTonTai_TraVeNull` | Id 12345 (Admin) | `null` | — | ✅ |
| `INT-UT-065` | `CalendarSync_NguoiKhongLienQuanKhongCoToken_TraVeNull` | Người lạ, `AuthorizedByToken = false` | `null` | [BR-12] | ✅ |
| `INT-UT-066` | `CalendarSync_CoTokenKySo_KhongCanDangNhapVanLayDuoc` | UserId = 0, `AuthorizedByToken = true` | Trả kết quả | [BR-12] | ✅ |
| `INT-UT-067` | `CalendarSync_UngVien_SinhFileIcsVaLinkGoogleCalendarDung` | Ứng viên của lịch | ICS có BEGIN:VCALENDAR, UID, DTSTART/DTEND UTC, VALARM -PT30M; Google URL `action=TEMPLATE` đúng `dates`; `FileName` `Lich_phong_van_{id}.ics`; `IcsUrl` chứa token từ `IUrlSigner.Sign("interview-ics", id)` | [BR-12] | ✅ |
| `INT-UT-068` | `CalendarSync_GioKetThucKhongHopLe_TuDatThoiLuong1Gio` | EndTime ≤ StartTime | DTEND = DTSTART + 1 giờ | — | ✅ |
| `INT-UT-069` | `CalendarSync_LichDaXoaMem_TraVeNull` | Interview có `DeletedAt` | `null` (kể cả Admin hoặc có token) | [BR-12] | ✅ `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs::CalendarSync_LichDaXoaMem_TraVeNull` |
| `INT-UT-070` | `CalendarSync_KhongCoDiaDiem_DungTrucTuyen` | LocationOrLink rỗng | `LOCATION:Trực tuyến`; tham số `location` trong Google URL tương ứng | — | ✅ `HR.UnitTests/Interviews/InterviewQueryHandlersTests.cs::CalendarSync_KhongCoDiaDiem_DungTrucTuyen` |

### 3.10 `ScheduleInterviewValidator` / `RespondInterviewValidator`

**File**: `HR.UnitTests/Interviews/InterviewValidatorsTests.cs`
**Phụ thuộc mock**: không (FluentValidation `TestValidate`)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-071` | `Schedule_DuLieuHopLe_KhongCoLoi` | [Theory] ONLINE / OFFLINE / PHONE, StartTime tương lai | Không lỗi | [BR-01] | ✅ |
| `INT-UT-072` | `Schedule_ApplicationIdBang0_BaoLoi` | ApplicationId = 0 | Lỗi trên `ApplicationId` | — | ✅ |
| `INT-UT-073` | `Schedule_ThoiGianBatDauTrongQuaKhu_BaoLoiBR01` | StartTime = hôm qua | Lỗi `StartTime` chứa "[BR-01]" | [BR-01] | ✅ |
| `INT-UT-074` | `Schedule_GioKetThucTruocGioBatDau_BaoLoi` | EndTime < StartTime | Lỗi trên `EndTime` | [BR-01] | ✅ |
| `INT-UT-075` | `Schedule_GioKetThucBangGioBatDau_BaoLoi` | EndTime = StartTime (biên) | Lỗi trên `EndTime` | [BR-01] | ✅ `HR.UnitTests/Interviews/InterviewValidatorsTests.cs::Schedule_GioKetThucBangGioBatDau_BaoLoi` |
| `INT-UT-076` | `Schedule_HinhThucKhongHopLe_BaoLoi` | [Theory] "" / "online" (phân biệt hoa thường) / "VIDEO" | Lỗi trên `InterviewType` | [BR-01] | ✅ |
| `INT-UT-077` | `Schedule_ThieuDiaDiem_BaoLoi` | [Theory] "" / null | Lỗi trên `LocationOrLink` | [BR-01] | ✅ |
| `INT-UT-078` | `Schedule_DiaDiemQua255KyTu_BaoLoi` | 256 ký tự | Lỗi trên `LocationOrLink` | [BR-01] | ✅ |
| `INT-UT-079` | `Schedule_DiaDiemDung255KyTu_HopLe` | 255 ký tự (biên) | Không lỗi | [BR-01] | ✅ `HR.UnitTests/Interviews/InterviewValidatorsTests.cs::Schedule_DiaDiemDung255KyTu_HopLe` |
| `INT-UT-080` | `Respond_ChapNhanKhongCanLyDo_HopLe` | Accept = true, Reason null | Không lỗi | [BR-07] | ✅ |
| `INT-UT-081` | `Respond_TuChoiKhongCoLyDo_BaoLoi` | [Theory] Accept = false, Reason null / "" | Lỗi trên `Reason` | [BR-07] | ✅ |
| `INT-UT-082` | `Respond_IdKhongHopLe_BaoLoi` | Id = 0 | Lỗi trên `Id` | — | ✅ |
| `INT-UT-083` | `Respond_TuChoiCoLyDo_HopLe` | Accept = false, Reason "Trùng lịch" | Không lỗi | [BR-07] | ✅ `HR.UnitTests/Interviews/InterviewValidatorsTests.cs::Respond_TuChoiCoLyDo_HopLe` |

### 3.11 `InterviewReminderService` (hiện 75% line)

**File**: `HR.UnitTests/BackgroundServices/BackgroundServicesTests.cs` (ca mới đề xuất: `HR.UnitTests/Interviews/InterviewReminderServiceTests.cs`)
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `IEmailService`, `ILogger<InterviewReminderService>`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `INT-UT-084` | `InterviewReminderService_Should_Send_Email_For_Upcoming_Interviews` | 1 lịch INTERVIEW_SCHEDULED bắt đầu sau ~2 giờ | Trả 1; email gửi ứng viên | [BR-03] | ✅ |
| `INT-UT-085` | `Reminder_LichDaNhacHoacKhongConHieuLuc_KhongGuiLai` | [Theory] `ReminderSentAt` có giá trị / status CANCELLED / DECLINED / `DeletedAt` có giá trị | Trả 0; `SendEmailAsync` không được gọi | [BR-03] | ✅ `HR.UnitTests/Interviews/InterviewReminderServiceTests.cs::Reminder_LichDaNhacHoacKhongConHieuLuc_KhongGuiLai` |
| `INT-UT-086` | `Reminder_LichNgoaiKhung2Den2Gio30_KhongGui` | [Theory] StartTime đã qua / sau 3 giờ | Trả 0 | [BR-03] | ✅ `HR.UnitTests/Interviews/InterviewReminderServiceTests.cs::Reminder_LichNgoaiKhung2Den2Gio30_KhongGui` |
| `INT-UT-087` | `Reminder_CoEmailNguoiPhongVan_GuiCaHaiVaDanhDauDaNhac` | Người phỏng vấn có email khác ứng viên | `SendEmailAsync` 2 lần; `ReminderSentAt` được set | [BR-03] | ✅ `HR.UnitTests/Interviews/InterviewReminderServiceTests.cs::Reminder_CoEmailNguoiPhongVan_GuiCaHaiVaDanhDauDaNhac` |

---

## 4. Integration Tests (Backend)

**Setup**:
- `HrApiFactory` (WebApplicationFactory<Program>) + Testcontainers MySQL; mỗi test `ResetDatabaseAsync()`; seed bằng `TestDatabaseHelper` (CreateCompanyAsync, CreateEmployerAsync, CreateCandidateAsync, NewJob) + Application/Interview tự thêm.
- Xác thực: `CreateClientForUserAsync(userId)` (TestAuthHandler, quyền lấy từ RolePermissions của vai trò user); client không header → 401.
- `IEmailService`, `INotificationSender`, `IZaloZnsService` thay bằng stub trong factory (không gửi thật).
- File đề xuất: `backend/tests/HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs` (chưa tồn tại — mọi ca ⏳).
- Permission `[RequirePermission(a, b)]` là OR (`PermissionAuthorizationHandler.cs:25`).

### 4.1 `POST /api/v1/interviews` — permission `interview:schedule` [EP-01]

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `INT-IT-001` | Lên lịch thành công | NTD công ty A; đơn SHORTLISTED của tin công ty A; body đủ trường, startTime = ngày mai | `201`, header Location `/api/v1/interviews/{id}`, `data.status = INTERVIEW_INVITATION`; DB: 1 Interview RoundNumber 1, đơn → `INTERVIEW` | [BR-06] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiHopLe_Tra201VaChuyenDonSangInterview` |
| `INT-IT-002` | Chưa đăng nhập | Không Authorization | `401` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiChuaDangNhap_Tra401` |
| `INT-IT-003` | Thiếu quyền | Ứng viên gọi | `403` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiUngVienGoi_Tra403` |
| `INT-IT-004` | StartTime quá khứ | startTime = hôm qua | `400` `VALIDATION_FAILED`, `details` chứa `StartTime` | [BR-01] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiThoiGianQuaKhu_Tra400ValidationFailed` |
| `INT-IT-005` | Đơn chưa sơ tuyển | Đơn APPLIED | `400` `INTERVIEW_INVALID_APPLICATION_STATUS`; DB không có Interview | [BR-02] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiDonChuaSoTuyen_Tra400` |
| `INT-IT-006` | NTD công ty khác | NTD công ty B | `403` `FORBIDDEN` (middleware trả mã chung cho mọi ForbiddenException) | [BR-05] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiNtdCongTyKhac_Tra403` |
| `INT-IT-007` | Đơn không tồn tại | applicationId = 99999 | `404` `INTERVIEW_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiDonKhongTonTai_Tra404` |
| `INT-IT-008` | Body dùng alias cũ | Chỉ gửi `scheduledAt`, `meetingLink`, không `startTime/endTime/interviewType` | `201`; StartTime = scheduledAt, EndTime = +1 giờ, InterviewType `ONLINE`, LocationOrLink = meetingLink | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Post_KhiDungTruongAlias_AnhXaMacDinh` |

### 4.2 `GET /api/v1/interviews/{id}` — permission `interview:view` [EP-02]

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-009` | Ứng viên xem lịch của mình | Lịch của ứng viên C | `200`, `data.id` đúng, `candidateEmail` đúng | [BR-10] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetById_UngVienCuaLich_Tra200` |
| `INT-IT-010` | NTD công ty khác | NTD công ty B | `404` `INTERVIEW_NOT_FOUND` (không lộ tồn tại) | [BR-10] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetById_NtdCongTyKhac_Tra404` |
| `INT-IT-011` | Id không tồn tại | id = 99999 | `404` `INTERVIEW_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetById_KhongTonTai_Tra404` |
| `INT-IT-012` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetById_ChuaDangNhap_Tra401` |

### 4.3 `GET /api/v1/interviews` — permission `interview:view` [EP-03]

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-013` | NTD xem danh sách | 2 lịch công ty A, 1 lịch công ty B; NTD A gọi | `200`, `meta.total = 2`, không có lịch công ty B | [BR-10] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetAll_Ntd_ChiThayLichCongTyMinh` |
| `INT-IT-014` | Lọc + tìm + kẹp trang | `?filter[status]=INTERVIEW_SCHEDULED&search=dev&pageSize=500` | `200`; chỉ lịch khớp; `meta.pageSize = 100` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetAll_LocTimKiemVaKepPageSize` |
| `INT-IT-015` | Ứng viên xem danh sách | Ứng viên C | `200`, chỉ lịch của C | [BR-10] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetAll_UngVien_ChiThayLichCuaMinh` |
| `INT-IT-016` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetAll_ChuaDangNhap_Tra401` |
| `INT-IT-017` | Thiếu quyền | User có vai trò không có `interview:view` | `403` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetAll_KhongCoQuyen_Tra403` |

### 4.4 `PATCH /api/v1/interviews/{id}/respond` — permission `interview:respond` [EP-04]

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-018` | Chấp nhận lời mời | Lịch INTERVIEW_INVITATION; ứng viên C `{accept:true}` | `200`, `data = true`; DB status `INTERVIEW_SCHEDULED` | [BR-07] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Respond_ChapNhan_Tra200VaCapNhatTrangThai` |
| `INT-IT-019` | Từ chối thiếu lý do | `{accept:false}` | `400` `VALIDATION_FAILED`, details `Reason`; DB không đổi | [BR-07] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Respond_TuChoiThieuLyDo_Tra400` |
| `INT-IT-020` | Ứng viên khác | Ứng viên D gọi | `403` `FORBIDDEN` (middleware trả mã chung cho mọi ForbiddenException) | [BR-07] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Respond_UngVienKhac_Tra403` |
| `INT-IT-021` | Lời mời không còn chờ | Lịch đã INTERVIEW_SCHEDULED | `400` `INTERVIEW_INVALID_APPLICATION_STATUS` | [BR-07] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Respond_LoiMoiKhongConCho_Tra400` |
| `INT-IT-022` | Lịch không tồn tại | id = 99999 | `404` `INTERVIEW_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Respond_KhongTonTai_Tra404` |
| `INT-IT-051` | Phản hồi lời mời báo NTD | [Theory] ứng viên PATCH `{accept:true}` / `{accept:false, reason:"Trùng lịch"}` | 200; `notifications` của NTD có đúng 1 bản ghi "Ứng viên đã xác nhận…" / "Ứng viên đã từ chối…" có tên vị trí | BUG-INT-03 | ✅ `HR.IntegrationTests/Common/BusinessFlowFixesIntegrationTests.cs::UngVienPhanHoiLichPhongVan_NtdNhanThongBao` |

### 4.5 `PATCH /api/v1/interviews/{id}/cancel` — permission `interview:schedule` [EP-05]

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-023` | Huỷ thành công | NTD công ty A, lịch INTERVIEW_SCHEDULED | `200`, `data = true`; DB `CANCELLED` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Cancel_KhiHopLe_Tra200` |
| `INT-IT-024` | Lịch đã hoàn tất | Lịch INTERVIEW_COMPLETED | `400` `INTERVIEW_INVALID_APPLICATION_STATUS` | [BR-08] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Cancel_LichDaHoanTat_Tra400` |
| `INT-IT-025` | NTD công ty khác | NTD công ty B | `403` `FORBIDDEN` (middleware trả mã chung cho mọi ForbiddenException) | [BR-05] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Cancel_NtdCongTyKhac_Tra403` |
| `INT-IT-026` | Ứng viên gọi | Ứng viên C (không có `interview:schedule`) | `403` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Cancel_UngVienGoi_Tra403` |
| `INT-IT-027` | Không tồn tại | id = 99999 | `404` `INTERVIEW_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Cancel_KhongTonTai_Tra404` |

### 4.6 `PATCH|PUT /api/v1/interviews/{id}/status` — permission `interview:schedule` | `interview:respond` | `interview:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-028` | NTD đánh dấu hoàn tất (PATCH) | `{status:"COMPLETED", reason:"Đúng giờ"}` | `200`; DB `INTERVIEW_COMPLETED`, Notes chứa "[Ghi chú] Đúng giờ" | [BR-05] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::UpdateStatus_PatchNtdHoanTat_Tra200` |
| `INT-IT-029` | Dùng PUT | Ứng viên C `PUT {status:"ACCEPTED"}` lịch đang chờ | `200`; DB `INTERVIEW_SCHEDULED` | [BR-07] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::UpdateStatus_PutUngVienXacNhan_Tra200` |
| `INT-IT-030` | Ứng viên đặt trạng thái NTD | Ứng viên `{status:"CANCELLED"}` | `400` `INVALID_STATUS` | [BR-07] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::UpdateStatus_UngVienGuiCancelled_Tra400` |
| `INT-IT-031` | Ứng viên mở lại lịch đã huỷ | Lịch CANCELLED, `{status:"ACCEPTED"}` | `400` `INTERVIEW_NOT_PENDING` | [BR-07] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::UpdateStatus_UngVienMoLaiLichDaHuy_Tra400` |
| `INT-IT-032` | NTD công ty khác | NTD công ty B | `403` `FORBIDDEN` (middleware trả mã chung cho mọi ForbiddenException) | [BR-05] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::UpdateStatus_NtdCongTyKhac_Tra403` |
| `INT-IT-033` | Trạng thái lạ | `{status:"FOO"}` | `400` `INVALID_STATUS` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::UpdateStatus_TrangThaiLa_Tra400` |
| `INT-IT-034` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::UpdateStatus_ChuaDangNhap_Tra401` |

### 4.7 `POST /api/v1/interviews/{id}/evaluations` — permission `interview:schedule` | `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-035` | Đánh giá PASS | NTD công ty A, đơn INTERVIEW; điểm 8,9,7,8,9,7, `result:"PASS"` | `200`, `data.overallScore = 8.0`, `result = PASS`; DB: 1 InterviewEvaluation, lịch `INTERVIEW_COMPLETED`, đơn `OFFER`; 1 Notification cho ứng viên | [BR-04] [BR-09] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Evaluate_Pass_Tra200VaChuyenDonOffer` |
| `INT-IT-036` | Kết quả không hợp lệ | `result:"MAYBE"` | `400` `INVALID_RESULT`; DB không có đánh giá | [BR-09] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Evaluate_KetQuaKhongHopLe_Tra400` |
| `INT-IT-037` | NTD công ty khác | NTD công ty B | `403` `FORBIDDEN` (middleware trả mã chung cho mọi ForbiddenException) | [BR-05] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Evaluate_NtdCongTyKhac_Tra403` |
| `INT-IT-038` | Ứng viên gọi | Ứng viên C | `403` | [BR-11] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Evaluate_UngVienGoi_Tra403` |
| `INT-IT-039` | Lịch không tồn tại | id = 99999 | `404` `INTERVIEW_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Evaluate_KhongTonTai_Tra404` |

### 4.8 `GET /api/v1/interviews/{id}/evaluations` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-040` | NTD xem đánh giá | 2 đánh giá | `200`, 2 phần tử, mới nhất trước | [BR-11] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetEvaluations_Ntd_Tra200MoiNhatTruoc` |
| `INT-IT-041` | Ứng viên xem | Ứng viên C | `403` (không có `job:manage`) | [BR-11] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetEvaluations_UngVien_Tra403` |
| `INT-IT-042` | NTD công ty khác | NTD công ty B | `200`, `data = []` | [BR-11] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetEvaluations_NtdCongTyKhac_TraRong` |
| `INT-IT-043` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::GetEvaluations_ChuaDangNhap_Tra401` |

### 4.9 `GET /api/v1/interviews/{id}/calendar.ics` — `[AllowAnonymous]` + token ký số

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-044` | Token hợp lệ, không đăng nhập | Lấy `icsUrl` từ `calendar-sync` (ứng viên), gọi bằng client không auth | `200`, `Content-Type: text/calendar; charset=utf-8`, filename `Lich_phong_van_{id}.ics`, body bắt đầu `BEGIN:VCALENDAR` | [BR-12] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Ics_TokenHopLe_Tra200FileLich` |
| `INT-IT-045` | Thiếu token | Không `token` | `404` | [BR-12] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Ics_ThieuToken_Tra404` |
| `INT-IT-046` | Token của lịch khác | token ký cho id khác | `404` | [BR-12] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Ics_TokenCuaLichKhac_Tra404` |
| `INT-IT-047` | Lịch đã xoá mềm | Token hợp lệ, Interview có `deleted_at` | `404` | [BR-12] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::Ics_LichDaXoa_Tra404` |

### 4.10 `GET /api/v1/interviews/{id}/calendar-sync` — permission `interview:view`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `INT-IT-048` | Ứng viên lấy link đồng bộ | Ứng viên C | `200`; `data.googleCalendarUrl` bắt đầu `https://calendar.google.com/calendar/render?action=TEMPLATE`; `data.icsUrl` chứa `token=` | [BR-12] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::CalendarSync_UngVien_Tra200` |
| `INT-IT-049` | Người không liên quan | Ứng viên D | `404` `INTERVIEW_NOT_FOUND` | [BR-12] | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::CalendarSync_NguoiKhongLienQuan_Tra404` |
| `INT-IT-050` | Chưa đăng nhập | — | `401` | — | ✅ `HR.IntegrationTests/Interviews/InterviewsControllerIntegrationTests.cs::CalendarSync_ChuaDangNhap_Tra401` |

---

## 5. Frontend Tests

### 5.1 `interviews.service.ts`

**File đề xuất**: `frontend/src/app/core/services/interviews.service.spec.ts` (chưa tồn tại). Mock `api.service` bằng `vi.mock`.

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `INT-FE-001` | `getInterviews()` | Có `status`, `page`, `search` | `api.get('/interviews', { params: { page, search, 'filter[status]': status } })`; không có khoá `status` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::getInterviews_CoStatus_DoiSangFilterStatus` |
| `INT-FE-002` | `getInterviews()` | Không truyền tham số | `params` không chứa `filter[status]` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::getInterviews_KhongThamSo_KhongCoFilterStatus` |
| `INT-FE-003` | `getInterviewById(id)` | id = 5 | `api.get('/interviews/5')` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::getInterviewById_GoiDungDuongDan` |
| `INT-FE-004` | `createInterview(data)` | Đủ `startTime/endTime/interviewType/locationOrLink` | POST `/interviews` với đúng các trường + alias `scheduledAt = startTime`, `location = locationOrLink` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::createInterview_DuTruong_GuiKemAlias` |
| `INT-FE-005` | `createInterview(data)` | Chỉ `scheduledAt` + `meetingLink` | `endTime` = startTime + 60 phút; `interviewType = 'ONLINE'`; `locationOrLink = meetingLink` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::createInterview_ChiScheduledAtVaMeetingLink_SuyRaMacDinh` |
| `INT-FE-006` | `createInterview(data)` | Chỉ `location = 'Tầng 5'`, không meetingLink | `interviewType = 'OFFLINE'`; `locationOrLink = 'Tầng 5'` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::createInterview_ChiLocation_LaOffline` |
| `INT-FE-007` | `updateStatus(id, status, reason)` | (3, 'CANCELLED', 'x') | `api.patch('/interviews/3/status', { status: 'CANCELLED', reason: 'x' })` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::updateStatus_GuiStatusVaReason` |
| `INT-FE-008` | `respondInterview(id, accept, reason)` | (3, false, 'Bận') | `api.patch('/interviews/3/respond', { accept: false, reason: 'Bận' })` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::respondInterview_GuiAcceptVaReason` |
| `INT-FE-009` | `cancelInterview(id)` | 3 | `api.patch('/interviews/3/cancel')` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::cancelInterview_GoiPatchCancel` |
| `INT-FE-010` | `getEvaluations(id)` | 3 | `api.get('/interviews/3/evaluations')` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::getEvaluations_GoiDungDuongDan` |
| `INT-FE-011` | `submitEvaluation(id, data)` | Payload 6 điểm + result | `api.post('/interviews/3/evaluations', data)` nguyên vẹn | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::submitEvaluation_GuiNguyenPayload` |
| `INT-FE-012` | `getCalendarSync(id)` | 3 | `api.get('/interviews/3/calendar-sync')` | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::getCalendarSync_GoiDungDuongDan` |
| `INT-FE-013` | (mọi method) | `api` reject lỗi 403 | Promise reject, lỗi được đẩy lên caller | ✅ `frontend/src/app/core/services/interviews.service.spec.ts::moiMethod_ApiLoi403_DayLoiLenCaller` |

### 5.2 Component quan trọng

| ID | Component | Test case | Kỳ vọng | TT |
|----|-----------|-----------|---------|----|
| `INT-FE-014` | `ScheduleInterviewModal` | Chọn giờ quá khứ / bỏ trống địa điểm → bấm gửi | Không gọi `createInterview`, hiện lỗi inline | ✅ `frontend/src/app/features/applications/components/ScheduleInterviewModal.spec.tsx::ScheduleInterviewModal_GioQuaKhuHoacThieuDiaDiem_KhongGoiApiVaHienLoiInline` |
| `INT-FE-015` | `ScheduleInterviewModal` | Dữ liệu hợp lệ | Gọi `createInterview` đúng payload; đóng modal; báo thành công | ✅ `frontend/src/app/features/applications/components/ScheduleInterviewModal.spec.tsx::ScheduleInterviewModal_DuLieuHopLe_GoiCreateInterviewDongModalBaoThanhCong` |
| `INT-FE-016` | `InterviewsPage` (ứng viên) | Lịch INTERVIEW_INVITATION | Hiện nút Chấp nhận / Từ chối; Từ chối yêu cầu nhập lý do | ✅ `frontend/src/app/features/interviews/pages/InterviewsPage.spec.tsx::InterviewsPage_UngVienTuChoi_YeuCauNhapLyDo` |
| `INT-FE-017` | `InterviewsPage` (NTD) | Lịch INTERVIEW_COMPLETED | Không hiện nút Huỷ; hiện nút Đánh giá | ✅ `frontend/src/app/features/interviews/pages/InterviewsPage.spec.tsx::InterviewsPage_NtdLichDaHoanTat_KhongHienHuyCoHienDanhGia` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản dev (seed mục 7): NTD `hr.a@test.local` (công ty A), NTD `hr.b@test.local` (công ty B), ứng viên `c.candidate@test.local` (C), `d.candidate@test.local` (D), Admin `admin@test.local`. Mật khẩu chung `Test@123`.

### INT-E2E-01 Lên lịch và ứng viên chấp nhận [US-01, US-02, BR-06, BR-13]
- [ ] Đăng nhập `hr.a` → "Đơn ứng tuyển" → đơn của C (SHORTLISTED) → "Lên lịch phỏng vấn"
- [ ] Chọn ONLINE, ngày mai 09:00–10:00, link `https://meet.google.com/abc`, ghi chú → Gửi
- [ ] Đơn chuyển "Phỏng vấn"; lịch hiển thị "Vòng 1", trạng thái chờ xác nhận
- [ ] C nhận notification realtime + email mời (Mailpit/SMTP dev)
- [ ] Đăng nhập C → "Lịch phỏng vấn" → Chấp nhận
- **Kỳ vọng**: trạng thái `INTERVIEW_SCHEDULED` ở cả hai phía; không lỗi console.

### INT-E2E-02 Ứng viên từ chối có lý do [US-02, BR-07]
- [ ] `hr.a` lên lịch vòng mới cho C; C bấm Từ chối, để trống lý do → nút gửi bị chặn/hiện lỗi
- [ ] Nhập lý do "Trùng lịch học" → Gửi
- **Kỳ vọng**: trạng thái `DECLINED`; `hr.a` xem chi tiết thấy ghi chú "[Ứng viên từ chối] Trùng lịch học".

### INT-E2E-03 Không lên lịch được cho đơn chưa sơ tuyển [BR-02]
- [ ] `hr.a` mở đơn APPLIED → Lên lịch (hoặc gọi API trực tiếp)
- **Kỳ vọng**: thông báo lỗi "Đơn ứng tuyển chưa được sơ tuyển…" (`INTERVIEW_INVALID_APPLICATION_STATUS`), không tạo lịch.

### INT-E2E-04 Thời gian trong quá khứ [BR-01]
- [ ] Chọn giờ bắt đầu hôm qua → Gửi
- **Kỳ vọng**: lỗi validation, không tạo lịch.

### INT-E2E-05 Huỷ lịch [BR-08]
- [ ] `hr.a` huỷ lịch đang `INTERVIEW_SCHEDULED` → trạng thái `CANCELLED`
- [ ] Thử huỷ lịch đã hoàn tất (qua API `PATCH /cancel`)
- **Kỳ vọng**: lần 2 trả 400 `INTERVIEW_INVALID_APPLICATION_STATUS`; C không thể "Chấp nhận" lại lịch đã huỷ (400 `INTERVIEW_NOT_PENDING`).

### INT-E2E-06 Đánh giá phỏng vấn nhiều vòng [US-03, BR-04, BR-09]
- [ ] `hr.a` đánh giá vòng 1 với `NEXT_ROUND` → đơn vẫn "Phỏng vấn", C nhận notification vòng tiếp theo
- [ ] Lên lịch vòng 2 → hiển thị "Vòng 2"
- [ ] Đánh giá vòng 2 `PASS`, nhập điểm 12 cho một tiêu chí
- **Kỳ vọng**: điểm lưu 10 (kẹp), điểm tổng = trung bình 1 chữ số thập phân; đơn → `OFFER`; C nhận notification + email chúc mừng.

### INT-E2E-07 Đánh giá FAIL và đánh giá muộn [BR-04]
- [ ] Đơn khác ở INTERVIEW → đánh giá FAIL → đơn `REJECTED`, C nhận email
- [ ] Đơn đã `HIRED` → gửi thêm đánh giá FAIL cho lịch cũ
- **Kỳ vọng**: đơn HIRED giữ nguyên.

### INT-E2E-08 Phân quyền và phạm vi dữ liệu [BR-05, BR-10, BR-11]
- [ ] `hr.b` mở URL chi tiết lịch của công ty A → "Không tìm thấy" (404)
- [ ] `hr.b` gọi `PATCH /cancel`, `POST /evaluations` lịch công ty A → 403
- [ ] D mở URL chi tiết lịch của C → 404; danh sách của D không có lịch của C
- [ ] C gọi `GET /interviews/{id}/evaluations` → 403
- **Kỳ vọng**: đúng như trên; Admin xem chi tiết được mọi lịch.

### INT-E2E-09 Đồng bộ lịch [BR-12]
- [ ] C bấm "Thêm vào Google Calendar" → mở Google Calendar đúng tiêu đề, giờ, địa điểm
- [ ] C bấm "Tải .ics" → mở bằng Outlook/Apple Calendar đúng giờ (UTC chuyển đúng múi giờ VN), có nhắc trước 30 phút
- [ ] Copy link .ics, xoá tham số `token` rồi mở ở cửa sổ ẩn danh
- **Kỳ vọng**: có token → tải được không cần đăng nhập; bỏ/sửa token → 404.

### INT-E2E-10 Nhắc lịch [BR-03]
- [ ] Tạo lịch `INTERVIEW_SCHEDULED` bắt đầu sau ~2 giờ 10 phút; chờ job Hangfire quét
- **Kỳ vọng**: C và người phỏng vấn mỗi người nhận 1 email nhắc; lần quét sau không gửi lại.

### INT-E2E-11 Smoke đa trình duyệt / hiệu năng
- [ ] Chrome, Edge mới nhất: luồng E2E-01 không lỗi
- [ ] Danh sách 500 lịch, pageSize 20 → tải < 1 s; tìm kiếm phản hồi < 1 s

---

### INT-E2E-12 NTD nhận thông báo khi ứng viên phản hồi lịch [BUG-INT-03]

- [ ] NTD lên lịch phỏng vấn; ứng viên vào trang Phỏng vấn bấm "Xác nhận"
- [ ] Lên lịch khác; ứng viên bấm "Từ chối" kèm lý do

**Kỳ vọng**: chuông của NTD hiện "Ứng viên đã xác nhận lịch phỏng vấn" rồi "Ứng viên đã từ chối lịch phỏng vấn" kèm lý do; bấm thông báo mở trang `/interviews`.

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `companies` | A "VNG Tech" (id 100), B "Other Co" (id 200) |
| `users` / `employers` | `hr.a` (userId 10, employerId 10, company 100, FullName "Tran Thi HR"); `hr.b` (userId 20, employerId 20, company 200); Admin (userId 1) |
| `users` / `candidates` | C (userId 30, FullName "Le Van C", email + phone 0901234567); D (userId 40); C2 không email/phone (cho INT-UT-010) |
| `jobs` | Job 1000 "Senior .NET Developer" công ty 100; Job 2000 "Marketing Executive" công ty 200 |
| `applications` | C→1000 SHORTLISTED; C→1000 APPLIED (đơn thứ hai, khác tin nếu ràng buộc unique); D→2000 INTERVIEW; 1 đơn HIRED, 1 đơn WITHDRAWN |
| `interviews` | Mỗi trạng thái 1 bản ghi: INTERVIEW_INVITATION, INTERVIEW_SCHEDULED, DECLINED, INTERVIEW_COMPLETED, EVALUATION, CANCELLED; 1 bản ghi `deleted_at` ≠ null; 1 bản ghi bắt đầu sau 2 giờ 10 phút |
| `interview_evaluations` | 2 đánh giá cho lịch COMPLETED, CreatedAt khác nhau |
| Roles/Permissions | Vai trò NTD có `interviews:view/create/update` (+ `job:manage`); vai trò Ứng viên có `interviews:view` (map `interview:view`, `interview:respond`), KHÔNG có `interview:schedule`, `job:manage` (xem alias tại `CurrentUserService.cs:23-25`) |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ ca UT mục 3 pass; `CancelInterviewCommandHandler` đạt 100% line; Handler + Validator ≥ 90% branch
- [ ] `InterviewReminderService` ≥ 90% line
- [ ] Toàn bộ ca IT mục 4 pass trên Testcontainers MySQL; `InterviewsController` > 0% → 100% action được gọi
- [ ] `interviews.service.spec.ts` có đủ ca mục 5.1 và pass
- [ ] Checklist E2E mục 6 pass 100%
- [ ] PR được ít nhất 1 dev khác review
- [ ] Các Open Question mục 9 đã có quyết định (cập nhật 01/03 hoặc tạo BUG)
- [ ] Không có `console.error` ở FE khi chạy happy path

---

## 9. Open Questions

- [ ] **BR-02 mâu thuẫn**: 01-spec nói "chưa bị REJECTED/WITHDRAWN", 03 nói "phải SHORTLISTED", code cho SHORTLISTED hoặc INTERVIEW. Test plan theo code (SHORTLISTED/INTERVIEW). Cần chốt và cập nhật 01/03.
- [ ] **BR-04 mâu thuẫn**: 01-spec yêu cầu chỉ sang OFFER khi đạt TẤT CẢ vòng bắt buộc; code chuyển OFFER ngay khi một vòng PASS. Cần quyết định có kiểm tra "tất cả vòng" không.
- [ ] **US-03**: spec nói sau đánh giá lịch chuyển `EVALUATION`; code đặt `INTERVIEW_COMPLETED`. Đồng thời code cho phép đánh giá cả lịch đã CANCELLED/DECLINED (không kiểm tra trạng thái lịch) — có chặn không?
- [ ] **Nhận diện Admin không thống nhất**: `GetInterviews` và `SubmitEvaluation` dùng `IsSuperAdmin`; `UpdateStatus`, `GetById`, `GetEvaluations`, `CalendarSync` dùng `IsAdmin`; `Schedule`/`Cancel` không cho Admin. Admin cấp site (không SuperAdmin) hiện thấy danh sách rỗng nhưng xem chi tiết được. Cần chốt quy tắc (các module khác — JOB, RPT — đã ghi nhận lỗi cùng loại).
- [ ] `UpdateInterviewStatus` (NTD) không có ma trận chuyển trạng thái: có thể đưa lịch CANCELLED về INTERVIEW_INVITATION hoặc COMPLETED về SCHEDULED. Có cần ràng buộc như `ApplicationStatusRules`?
- [ ] Từ chối qua `/status` (DECLINED) không bắt buộc lý do, trong khi `/respond` bắt buộc. Thống nhất?
- [x] US-02 yêu cầu thông báo cho HR khi ứng viên phản hồi — code chưa gửi. Bổ sung tính năng hay bỏ khỏi spec? → **Đã xử lý 2026-12-28 (BUG-INT-03): NTD nhận thông báo khi ứng viên xác nhận / từ chối.**
- [ ] Đơn không tồn tại khi lên lịch trả mã `INTERVIEW_NOT_FOUND` (nên là `APPLICATION_NOT_FOUND`?). Handler kiểm tra trạng thái đơn TRƯỚC kiểm tra công ty → NTD công ty khác biết được trạng thái đơn (400 thay vì 403).
- [ ] Validator so `StartTime > DateTime.UtcNow` trong khi hệ thống dùng giờ địa phương (`DateTime.Now`, `IDateTimeProvider`) → lệch 7 giờ; Controller tự gán `DateTime.Now.AddDays(1)` khi client không gửi giờ. Chốt chuẩn múi giờ.
- [ ] Validator phân biệt hoa thường InterviewType ("online" lỗi) nhưng handler parse không phân biệt. Giữ nguyên?
- [ ] Điểm ngoài [0,10] đang bị kẹp im lặng thay vì trả 400; `SubmitEvaluation` dùng `DateTime.Now` thay vì `IDateTimeProvider`.
- [ ] `GET /evaluations` với lịch không tồn tại / không có quyền trả `200 []` thay vì 404/403 — chấp nhận?
- [ ] 03-api-contract thiếu các endpoint `status`, `evaluations`, `calendar.ics`, `calendar-sync` và loại `PHONE`.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `InterviewsController` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator của `Interviews/**` có unit test
- [ ] Mọi Business Rule mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi chuyển trạng thái lịch (INVITATION→SCHEDULED/DECLINED/CANCELLED, SCHEDULED→DECLINED/CANCELLED/COMPLETED, đánh giá→COMPLETED) có test
- [ ] Manual E2E checklist cover hết user story US-01..US-03
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

Lỗi phát hiện khi viết test tự động (2026-12-22): BUG-INT-01, BUG-INT-02 (FE). Các điểm nghi vấn khác về hành vi được ghi ở mục 9; khi được xác nhận là lỗi sẽ thêm dòng `BUG-INT-NN` tại đây và đổi TT ca liên quan sang 🐞.

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-INT-01` | Thấp | `frontend/src/app/features/applications/components/ScheduleInterviewModal.tsx:26-36` | Mở modal lên lịch, chọn giờ trong quá khứ (hoặc xoá trống link họp) rồi bấm "Gửi lịch mời" → modal vẫn gọi `createInterview` (link trống bị đổi thành "Online"), chỉ hiện toast lỗi chung khi API trả 400 | Kiểm tra phía client trước khi gọi API: `scheduledAt` phải ở tương lai (thêm `min` cho input `datetime-local` + kiểm tra trong `handleScheduleInterview`), link/địa điểm không rỗng; hiển thị lỗi inline và không gọi API | `INT-FE-014` | Đã sửa |
| `BUG-INT-02` | Thấp | `frontend/src/app/features/interviews/pages/InterviewsPage.tsx:122-131, 400-405` | Ứng viên bấm "Từ chối lời mời" → chỉ hiện `window.confirm`, gọi `updateStatus(id, "DECLINED")` không kèm lý do (trái INT-E2E-02 / BR-07: từ chối phải có lý do) | Khi từ chối, mở hộp nhập lý do (bắt buộc, không rỗng) rồi gọi `respondInterview(id, false, reason)` (hoặc `updateStatus(id, "DECLINED", reason)`); để trống thì chặn gửi | `INT-FE-016` | Đã sửa |
| `BUG-INT-03` | Trung bình | `Interviews/CommandHandlers.cs` (`RespondInterviewCommandHandler`, nhánh ứng viên của `UpdateInterviewStatusCommandHandler`) | Ứng viên xác nhận / từ chối lịch (cả `PATCH /respond` lẫn `PATCH /status` mà giao diện dùng) không báo cho NTD | Sau khi lưu gửi thông báo cho NTD lên lịch (`Interviews/InterviewResponseNotifier`; lịch cũ không có interviewer thì gửi người đăng tin); lỗi gửi không làm hỏng thao tác | `INT-UT-088`…`096`, `INT-IT-051`, `INT-E2E-12` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `INT-UT-006`, `INT-UT-071`..`INT-UT-079` | `INT-IT-004` | `INT-E2E-04` |
| [BR-02] | `INT-UT-002`, `INT-UT-003`, `INT-UT-008` | `INT-IT-005` | `INT-E2E-03` |
| [BR-03] | `INT-UT-084`..`INT-UT-087` | — | `INT-E2E-10` |
| [BR-04] | `INT-UT-038`..`INT-UT-041` | `INT-IT-035` | `INT-E2E-06`, `INT-E2E-07` |
| [BR-05] | `INT-UT-004`, `INT-UT-005`, `INT-UT-019`, `INT-UT-020`, `INT-UT-029`, `INT-UT-030`, `INT-UT-032`, `INT-UT-033`, `INT-UT-036`, `INT-UT-042` | `INT-IT-006`, `INT-IT-025`, `INT-IT-028`, `INT-IT-032`, `INT-IT-037` | `INT-E2E-08` |
| [BR-06] | `INT-UT-007`, `INT-UT-008` | `INT-IT-001` | `INT-E2E-01`, `INT-E2E-06` |
| [BR-07] | `INT-UT-012`..`INT-UT-017`, `INT-UT-025`..`INT-UT-028`, `INT-UT-080`, `INT-UT-081`, `INT-UT-083` | `INT-IT-018`..`INT-IT-021`, `INT-IT-029`..`INT-IT-031` | `INT-E2E-01`, `INT-E2E-02`, `INT-E2E-05` |
| [BR-08] | `INT-UT-022`, `INT-UT-023` | `INT-IT-024` | `INT-E2E-05` |
| [BR-09] | `INT-UT-037`, `INT-UT-038`, `INT-UT-043`, `INT-UT-045` | `INT-IT-035`, `INT-IT-036` | `INT-E2E-06` |
| [BR-10] | `INT-UT-046`..`INT-UT-049`, `INT-UT-056`, `INT-UT-057`, `INT-UT-059` | `INT-IT-009`, `INT-IT-010`, `INT-IT-013`, `INT-IT-015` | `INT-E2E-08` |
| [BR-11] | `INT-UT-060`, `INT-UT-061`, `INT-UT-063` | `INT-IT-038`, `INT-IT-040`..`INT-IT-042` | `INT-E2E-08` |
| [BR-12] | `INT-UT-065`..`INT-UT-067`, `INT-UT-069` | `INT-IT-044`..`INT-IT-049` | `INT-E2E-09` |
| [BR-13] | `INT-UT-007`, `INT-UT-010`, `INT-UT-038`..`INT-UT-040`, `INT-UT-044` | `INT-IT-035` | `INT-E2E-01`, `INT-E2E-06` |
