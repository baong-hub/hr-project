# 05 — Test Plan: Thư mời nhận việc (Job Offers)

> **Purpose**: Đặc tả đầy đủ bộ test case đích của module Job Offers (đã có + chưa viết + ca code đang sai). Dev viết test/sửa code theo tài liệu; khi xong chỉ đổi ký hiệu cột TT.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có `01-feature-spec.md` … `04-ui-spec.md`; nguồn nghiệp vụ là `README.md` cùng thư mục + code hiện tại. **Test plan này là nguồn đặc tả hành vi** của module.
> **Phạm vi code**:
> - `backend/src/HR.Application/JobOffers/**` — `CreateJobOfferCommand`, `RespondJobOfferCommand`, `CancelJobOfferCommand`, `GetJobOfferByIdQuery`, `GetJobOfferByApplicationIdQuery`, `GetJobOffersByEmployerQuery`, `GetJobOffersByCandidateQuery`, `Dtos/JobOfferDtos.cs`
> - Helper dùng chung: `Common/Helpers/RecruitmentAccessHelper.cs` (`IsCompanyRecruiterAsync`, `CanAccessCandidateRecordAsync`), `HR.Domain/Rules/ApplicationStatusRules.cs`, `Common/Helpers/PdfFileValidator`
> - `backend/src/HR.API/Controllers/JobOffersController.cs` (gồm logic upload thư mời PDF nằm trực tiếp trong controller)
> - FE: `frontend/src/app/core/services/job-offer.service.ts`; trang/component `frontend/src/app/features/job-offers/**` (`JobOfferModal`, `CandidateOfferModal`, `CandidateOfferDetailPage`)

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `OFFER` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 7 handler của `JobOffers/**`, `JobOfferDto` (giá trị tính toán) | xUnit + FluentAssertions + NSubstitute + EF Core InMemory (`IApplicationDbContext`) | ✅ |
| Integration (BE) | 8 endpoint `JobOffersController`: HTTP → middleware → DB | xUnit + `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL + `TestAuthHandler` | ✅ |
| Unit (FE) | `job-offer.service.ts` | Vitest (mock `api.service`) | ✅ |
| Component (FE) | `JobOfferModal`, `CandidateOfferModal`, `CandidateOfferDetailPage` | Vitest + React Testing Library | 🟡 (khuyến khích) |
| E2E | Luồng NTD phát hành → UV phản hồi, thu hồi, quá hạn | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler (Command/Query) của module: **100% line, ≥ 90% branch**. Nhánh không thể xảy ra: `candidateUserId > 0` sai trong `RespondJobOfferCommandHandler` (endpoint có `[Authorize]` nên UserId luôn > 0) — chỉ phủ bằng unit test, không bắt buộc ở integration.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400 tuỳ endpoint).
- FE: mỗi method public của service ≥ 1 ca.

**Mock / phụ thuộc chung (unit)**: `IApplicationDbContext` = `ApplicationDbContext` InMemory (mỗi test 1 DB Guid), `ICurrentUserService` (UserId, IsAdmin, IsSuperAdmin), `INotificationSender`, `IEmailService` (`SendDetailedOfferLetterEmailAsync`, `SendOfferResponseNotificationAsync`), `IZaloZnsService` (`SendOfferIssuedZnsAsync`).
Lưu ý: handler dùng `DateTime.Now` trực tiếp (không qua `IDateTimeProvider`) → dữ liệu test dùng mốc tương đối `DateTime.Now.AddDays(±n)`.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Chỉ NTD thuộc công ty đăng tin hoặc Admin (`IsAdmin`) được phát hành / thu hồi offer; người khác nhận `404` (không lộ sự tồn tại). | `CreateJobOfferCommand.cs:53`, `CancelJobOfferCommand.cs:31`, `RecruitmentAccessHelper.cs:32-43` |
| [BR-02] | Dữ liệu offer hợp lệ: `BasicSalary > 0` (`INVALID_SALARY`); `ExpiryDate > now` (`INVALID_EXPIRY_DATE`); `StartDate ≥ hôm nay` (`INVALID_START_DATE`); các khoản tiền (`Allowance`, `DesiredSalary`) không âm. | `CreateJobOfferCommand.cs:29-42`; README §2 |
| [BR-03] | Chỉ phát hành khi đơn được phép chuyển sang `OFFER` theo `ApplicationStatusRules` (đơn `HIRED/REJECTED/WITHDRAWN` → `400 APPLICATION_STATUS_FINAL`). | `CreateJobOfferCommand.cs:65-68` |
| [BR-04] | Phát hành offer mới: huỷ (`CANCELLED`) mọi offer `PENDING/NEGOTIATING` cũ của cùng đơn; offer mới `PENDING`, `IssuedAt = now`; đơn chuyển `OFFER`. | `CreateJobOfferCommand.cs:70-115`; README §4 |
| [BR-05] | Giá trị mặc định khi tạo: `PositionTitle` ← `Job.Title`; `WorkLocation` ← `Job.Office ?? Job.City`; `WorkingHours` ← "Thứ 2 - Thứ 6: 08:30 - 17:30"; `Currency` ← "VND"; thử việc 2 tháng / 85%; Admin tạo thay → `CreatedByEmployerId = Job.EmployerId`. | `CreateJobOfferCommand.cs:58-107`; README §2 |
| [BR-06] | Thông báo UV khi phát hành: in-app `OFFER_RECEIVED` (link `/candidate/offers/{id}`); email chi tiết (ưu tiên `CandidateEmail` trong request, không có thì email tài khoản); Zalo ZNS nếu có số điện thoại. | `CreateJobOfferCommand.cs:117-170` |
| [BR-07] | Chỉ UV nhận offer được phản hồi; người khác → `403 FORBIDDEN`. | `RespondJobOfferCommand.cs:38-42` |
| [BR-08] | Chỉ phản hồi offer `PENDING/NEGOTIATING`; trạng thái khác → `400 OFFER_ALREADY_RESOLVED`. | `RespondJobOfferCommand.cs:44-47` |
| [BR-09] | Quá `ExpiryDate` → offer lưu `EXPIRED` và trả `400 OFFER_EXPIRED`. | `RespondJobOfferCommand.cs:49-54` |
| [BR-10] | `ACCEPT`: offer `ACCEPTED`, `RespondedAt`; đơn `HIRED`; `Job.HiredCount++`, đủ chỉ tiêu (`max(1, Openings)`) và tin `PUBLISHED` → `CLOSED`; lưu chữ ký (`SignerFullName` mặc định tên UV, `SignedAt`); audit log `OFFER_E_SIGNED`; báo NTD (`OFFER_ACCEPTED` + email). | `RespondJobOfferCommand.cs:68-125`; README §4 |
| [BR-11] | `NEGOTIATE`: offer `NEGOTIATING`, lưu `CandidateDesiredSalary` + ghi chú; đơn giữ nguyên; báo NTD (`OFFER_NEGOTIATING` + email). | `RespondJobOfferCommand.cs:127-159` |
| [BR-12] | `DECLINE`: offer `DECLINED`, lưu `DeclineReason`; đơn `REJECTED`; báo NTD (`OFFER_DECLINED` + email). | `RespondJobOfferCommand.cs:161-194` |
| [BR-13] | `Action` được trim + không phân biệt hoa thường; giá trị khác `ACCEPT/NEGOTIATE/DECLINE` → `400 INVALID_ACTION`, không lưu gì. | `RespondJobOfferCommand.cs:56,196-197` |
| [BR-14] | Phản hồi offer chỉ đổi trạng thái đơn khi chuyển hợp lệ theo `ApplicationStatusRules` (không đè trạng thái cuối `HIRED/REJECTED/WITHDRAWN`). | `ApplicationStatusRules.cs`; **BUG-OFFER-01** |
| [BR-15] | Thu hồi: chỉ offer `PENDING/NEGOTIATING` (`400 CANNOT_CANCEL`); lý do nối vào `Notes` dạng `[Lý do thu hồi: …]`; đơn đang `OFFER` → `INTERVIEW` (trạng thái khác giữ nguyên); báo UV. | `CancelJobOfferCommand.cs:36-66` |
| [BR-16] | Xem chi tiết / theo đơn: chỉ Admin, UV chủ offer, NTD thuộc công ty của tin. Chi tiết → `404 OFFER_NOT_FOUND`; theo đơn → `data = null`. Theo đơn trả offer **mới nhất** (`CreatedAt` giảm dần). | `GetJobOfferByIdQuery.cs:25`, `GetJobOfferByApplicationIdQuery.cs:17-26`, `RecruitmentAccessHelper.cs:12-27` |
| [BR-17] | Danh sách phía NTD: NTD có công ty → offer của mọi tin thuộc công ty; người không thuộc công ty → offer do chính mình tạo; Admin → tất cả; lọc `jobId`, `status`; mới nhất trước. | `GetJobOffersByEmployerQuery.cs:23-56` |
| [BR-18] | Danh sách phía UV: chỉ offer gửi tới UV đang đăng nhập (`CandidateId == UserId`), lọc `status`, mới nhất trước. | `GetJobOffersByCandidateQuery.cs:19-38` |
| [BR-19] | Upload thư mời: file rỗng → `INVALID_FILE`; không phải PDF (đuôi + magic bytes) → `INVALID_FILE_FORMAT`; > 10 MB → `FILE_TOO_LARGE`; thành công trả `fileUrl = /uploads/offers/Offer_<guid>.pdf`, `fileName`, `fileSizeBytes`. | `JobOffersController.cs:44-80`; README §3 |
| [BR-20] | Phân quyền endpoint: tạo/upload/thu hồi/danh sách NTD cần `job:manage`; phản hồi/danh sách UV cần `job:apply`; xem chi tiết/theo đơn cần `job:apply` hoặc `job:manage`; chưa đăng nhập → `401`. | `JobOffersController.cs` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `CreateJobOfferCommandHandler` | 80.8% | Chỉ có 1 test happy path; thiếu toàn bộ nhánh lỗi (`INVALID_SALARY`, `INVALID_EXPIRY_DATE`, `INVALID_START_DATE`, `APPLICATION_NOT_FOUND`, `APPLICATION_STATUS_FINAL`), huỷ offer cũ, giá trị mặc định, Admin tạo thay, email/ZNS |
| `RespondJobOfferCommandHandler` | 100% | Thiếu kiểm side-effect email, chữ ký mặc định, NEGOTIATE không lương |
| `CancelJobOfferCommandHandler` | 100% | — |
| `GetJobOfferByIdQueryHandler` / `GetJobOfferByApplicationIdQueryHandler` | 100% / 100% | — |
| `GetJobOffersByEmployerQueryHandler` / `GetJobOffersByCandidateQueryHandler` | 100% / 100% | — |
| `JobOfferDto` | 98.7% | `IsExpired` chưa phủ nhánh true |
| `JobOffersController` | 0% | **Chưa có integration test nào**; logic upload PDF chỉ nằm ở controller |

Khoảng trống chính: toàn bộ tầng integration (8 endpoint, kể cả upload file), nhánh lỗi của `CreateJobOfferCommandHandler`, và FE service chưa có spec.

---

## 3. Unit Tests (Backend)

File hiện có: `HR.UnitTests/JobOffers/JobOffersHandlerTests.cs` (viết tắt **JOH**), `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs` (viết tắt **JOL** — seed: công ty 1/NTD user 100/offer 1/đơn 50/tin 5/UV 200; công ty 2/NTD user 300/offer 2 ACCEPTED/đơn 51/tin 6/UV 201).
File đề xuất cho ca mới của Create: `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs` (viết tắt **CJO**).

### 3.1 `CreateJobOfferCommandHandler`

**File**: `HR.UnitTests/JobOffers/JobOffersHandlerTests.cs` + `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs` (mới)
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`, `IEmailService`, `INotificationSender`, `IZaloZnsService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-001` | `CreateJobOffer_ValidRequest_ShouldCreateOfferAndTransitionApplicationToOffer` | NTD user 100 (công ty 1), đơn 50 ở `INTERVIEW`, lương 35tr + phụ cấp 2tr, 85% | Trả DTO `PENDING`, `TotalSalary = 37tr`, `ProbationSalary = 35tr×85%+2tr`; đơn → `OFFER`; `SendNotificationAsync(200, …, OFFER_RECEIVED, …)` gọi 1 lần | [BR-04] [BR-06] | ✅ `HR.UnitTests/JobOffers/JobOffersHandlerTests.cs::CreateJobOffer_ValidRequest_ShouldCreateOfferAndTransitionApplicationToOffer` |
| `OFFER-UT-002` | `Create_LuongCoBanKhongDuong_NemInvalidSalary` | [Theory] `BasicSalary` = 0; -1 | `BadRequestException` code `INVALID_SALARY`; không tạo offer, đơn giữ nguyên | [BR-02] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_LuongCoBanKhongDuong_NemInvalidSalary` |
| `OFFER-UT-003` | `Create_HanPhanHoiKhongOTuongLai_NemInvalidExpiryDate` | [Theory] `ExpiryDate` = now − 1 phút; now − 1 ngày | `BadRequestException` `INVALID_EXPIRY_DATE` | [BR-02] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_HanPhanHoiKhongOTuongLai_NemInvalidExpiryDate` |
| `OFFER-UT-004` | `Create_NgayBatDauTrongQuaKhu_NemInvalidStartDate` | `StartDate` = hôm qua | `BadRequestException` `INVALID_START_DATE` | [BR-02] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_NgayBatDauTrongQuaKhu_NemInvalidStartDate` |
| `OFFER-UT-005` | `Create_NgayBatDauLaHomNay_TaoThanhCong` | `StartDate = DateTime.Today` (chỉ ngày, như FE gửi), còn lại hợp lệ | Tạo thành công (đúng thông điệp "lớn hơn hoặc bằng ngày hôm nay") | [BR-02] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_NgayBatDauLaHomNay_TaoThanhCong` |
| `OFFER-UT-006` | `Create_PhuCapAm_NemBadRequest` | `Allowance = -5_000_000` | `BadRequestException` (đề xuất code `INVALID_ALLOWANCE`); không tạo offer | [BR-02] | ✅ `HR.UnitTests/JobOffers/JobOffersHandlerTests.cs::Create_PhuCapAm_NemBadRequest` |
| `OFFER-UT-007` | `Create_DonKhongTonTai_NemApplicationNotFound` | `ApplicationId = 999` | `NotFoundException` `APPLICATION_NOT_FOUND` | [BR-01] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_DonKhongTonTai_NemApplicationNotFound` |
| `OFFER-UT-008` | `Create_NtdCongTyKhacHoacUngVien_NemApplicationNotFound` | [Theory] UserId = NTD công ty 2; UserId = UV 200; `IsAdmin = false` | `NotFoundException` `APPLICATION_NOT_FOUND` (không lộ đơn tồn tại); không gửi thông báo | [BR-01] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_NtdCongTyKhacHoacUngVien_NemApplicationNotFound` |
| `OFFER-UT-009` | `Create_AdminKhongPhaiNtd_GhiNhanChoNtdSoHuuTin` | `IsAdmin = true`, UserId 1 không có bản ghi Employer, tin có `EmployerId = 10` | Tạo thành công, `CreatedByEmployerId = 10` | [BR-05] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_AdminKhongPhaiNtd_GhiNhanChoNtdSoHuuTin` |
| `OFFER-UT-010` | `Create_DonODaKetThuc_NemApplicationStatusFinal` | [Theory] đơn `HIRED`; `REJECTED`; `WITHDRAWN` | `BadRequestException` `APPLICATION_STATUS_FINAL`; không tạo offer | [BR-03] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_DonODaKetThuc_NemApplicationStatusFinal` |
| `OFFER-UT-011` | `Create_DonDangOfferCoThuMoiCu_HuyThuMoiCuVaTaoMoi` | Đơn `OFFER`, có offer A `PENDING` + offer B `NEGOTIATING` + offer C `DECLINED` | A, B → `CANCELLED`; C giữ `DECLINED`; offer mới `PENDING`; đơn vẫn `OFFER` | [BR-04] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_DonDangOfferCoThuMoiCu_HuyThuMoiCuVaTaoMoi` |
| `OFFER-UT-012` | `Create_ThieuThongTinTuyChon_DungGiaTriMacDinh` | `PositionTitle = "  "`, `WorkLocation = null` (tin có `Office = null`, `City = "Hà Nội"`), `WorkingHours = null`, `Currency = ""`, `ProbationPeriodMonths = 0`, `ProbationSalaryPercentage = 0` | `PositionTitle = Job.Title`, `WorkLocation = "Hà Nội"`, `WorkingHours = "Thứ 2 - Thứ 6: 08:30 - 17:30"`, `Currency = "VND"`, thử việc 2 tháng / 85% | [BR-05] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_ThieuThongTinTuyChon_DungGiaTriMacDinh` |
| `OFFER-UT-013` | `Create_CoGiaTriCoKhoangTrang_TrimTruocKhiLuu` | `PositionTitle = "  Dev  "`, `DepartmentName`, `Benefits`, `SpecialTerms`, `Notes` có khoảng trắng đầu/cuối | Các trường được trim; `IssuedAt` gần `DateTime.Now`; `OfferLetterFileUrl/FileName` giữ nguyên | [BR-05] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_CoGiaTriCoKhoangTrang_TrimTruocKhiLuu` |
| `OFFER-UT-014` | `Create_CoCandidateEmail_GuiEmailToiDiaChiTrongRequest` | `CandidateEmail = " other@mail.vn "` | `SendDetailedOfferLetterEmailAsync("other@mail.vn", …, offer.Id, …)` gọi 1 lần | [BR-06] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_CoCandidateEmail_GuiEmailToiDiaChiTrongRequest` |
| `OFFER-UT-015` | `Create_KhongCoCandidateEmail_GuiEmailTaiKhoanUngVien` | `CandidateEmail = null`, User.Email = `candidate@example.com` | Email gửi tới `candidate@example.com` | [BR-06] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_KhongCoCandidateEmail_GuiEmailTaiKhoanUngVien` |
| `OFFER-UT-016` | `Create_UngVienKhongCoEmailVaSoDienThoai_KhongGuiEmailVaZns` | User không có Email, Phone, PhoneNumber | Không gọi `SendDetailedOfferLetterEmailAsync`, không gọi `SendOfferIssuedZnsAsync`; vẫn gửi in-app | [BR-06] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_UngVienKhongCoEmailVaSoDienThoai_KhongGuiEmailVaZns` |
| `OFFER-UT-017` | `Create_UngVienCoSoDienThoai_GuiZnsVoiTongThuNhap` | [Theory] `Phone = "0901…"`; `Phone = null, PhoneNumber = "0902…"` | `SendOfferIssuedZnsAsync(sđt tương ứng, tên UV, PositionTitle, tên công ty, ExpiryDate, BasicSalary + Allowance, …)` | [BR-06] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_UngVienCoSoDienThoai_GuiZnsVoiTongThuNhap` |
| `OFFER-UT-018` | `Create_CongTyKhongCoTen_DungTenMacDinhTrongThongBao` | `Job.Company = null` khi đọc (CompanyId hợp lệ, Admin tạo) | Nội dung thông báo chứa "Công ty tuyển dụng" | [BR-06] | ✅ `HR.UnitTests/JobOffers/CreateJobOfferHandlerTests.cs::Create_CongTyKhongCoTen_DungTenMacDinhTrongThongBao` |

### 3.2 `RespondJobOfferCommandHandler`

**File**: `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs`, `HR.UnitTests/JobOffers/JobOffersHandlerTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`, `IEmailService`, `INotificationSender`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-019` | `Respond_KhiKhongTonTai_NemNotFound` | OfferId không tồn tại | `NotFoundException` `OFFER_NOT_FOUND` | — | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_KhiKhongTonTai_NemNotFound` |
| `OFFER-UT-020` | `Respond_UngVienKhac_NemForbidden` | UserId = UV 201 phản hồi offer của UV 200 | `ForbiddenException`; offer không đổi | [BR-07] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_UngVienKhac_NemForbidden` |
| `OFFER-UT-021` | `Respond_NtdCuaCongTy_NemForbidden` | UserId = NTD 100 (người phát hành) tự phản hồi | `ForbiddenException` (NTD không được chấp nhận thay UV) | [BR-07] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_NtdCuaCongTy_NemForbidden` |
| `OFFER-UT-022` | `Respond_ThuMoiDaKetThuc_NemAlreadyResolved` | [Theory] offer `ACCEPTED`; `CANCELLED` | `BadRequestException` `OFFER_ALREADY_RESOLVED` | [BR-08] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuMoiDaKetThuc_NemAlreadyResolved` |
| `OFFER-UT-023` | `Respond_ThuMoiDaTuChoiHoacHetHan_NemAlreadyResolved` | [Theory] offer `DECLINED`; `EXPIRED` | `BadRequestException` `OFFER_ALREADY_RESOLVED` | [BR-08] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuMoiDaTuChoiHoacHetHan_NemAlreadyResolved` |
| `OFFER-UT-024` | `Respond_ThuMoiQuaHan_ChuyenExpiredVaNemOfferExpired` | Offer `PENDING`, `ExpiryDate` = hôm qua | `BadRequestException` `OFFER_EXPIRED`; DB: offer `EXPIRED`; đơn giữ nguyên | [BR-09] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuMoiQuaHan_ChuyenExpiredVaNemOfferExpired` |
| `OFFER-UT-025` | `Respond_ThuMoiDangThuongLuongDaQuaHan_ChuyenExpired` | Offer `NEGOTIATING`, quá hạn | `OFFER_EXPIRED`; offer `EXPIRED` | [BR-09] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuMoiDangThuongLuongDaQuaHan_ChuyenExpired` |
| `OFFER-UT-026` | `Respond_HanhDongKhongHopLe_NemInvalidAction` | [Theory] `Action` = ""; "MAYBE" | `BadRequestException` `INVALID_ACTION`; offer vẫn `PENDING`, không gửi thông báo | [BR-13] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_HanhDongKhongHopLe_NemInvalidAction` |
| `OFFER-UT-027` | `Respond_HanhDongChuThuongCoKhoangTrang_DuocChapNhan` | `Action = "  accept "` | Xử lý như `ACCEPT` | [BR-13] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_HanhDongChuThuongCoKhoangTrang_DuocChapNhan` |
| `OFFER-UT-028` | `RespondJobOffer_Accept_ShouldSetOfferAcceptedAndApplicationHired` | UV chấp nhận offer `PENDING` kèm ghi chú | Offer `ACCEPTED`, `CandidateResponseNote` lưu; đơn `HIRED` | [BR-10] | ✅ `HR.UnitTests/JobOffers/JobOffersHandlerTests.cs::RespondJobOffer_Accept_ShouldSetOfferAcceptedAndApplicationHired` |
| `OFFER-UT-029` | `Respond_ChapNhanDuChiTieu_DongTinTuyenDungVaGhiAuditLogKySo` | `Openings = 1`, tin `PUBLISHED` | `HiredCount = 1`, tin `CLOSED`; có `LogActivity` `Action = OFFER_E_SIGNED`, `ModuleName = JobOffers`; `SignedAt` có giá trị | [BR-10] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ChapNhanDuChiTieu_DongTinTuyenDungVaGhiAuditLogKySo` |
| `OFFER-UT-030` | `Respond_ChapNhanChuaDuChiTieu_TinVanMo` | `Openings = 3` | `HiredCount = 1`, tin vẫn `PUBLISHED` | [BR-10] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ChapNhanChuaDuChiTieu_TinVanMo` |
| `OFFER-UT-031` | `Respond_ChapNhanTinDaTamDung_KhongDoiTrangThaiTin` | `Openings = 1`, tin `PAUSED` | `HiredCount = 1`, tin vẫn `PAUSED` | [BR-10] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ChapNhanTinDaTamDung_KhongDoiTrangThaiTin` |
| `OFFER-UT-032` | `Respond_ChapNhanKhongNhapTenKy_DungTenUngVien` | `SignerFullName = null`, `SignatureData = " data:image… "` | `SignerFullName = Candidate.FullName`; `CandidateSignature` đã trim | [BR-10] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ChapNhanKhongNhapTenKy_DungTenUngVien` |
| `OFFER-UT-033` | `Respond_ChapNhan_BaoNtdQuaThongBaoVaEmail` | NTD có UserId 100, email `hr@vng.vn` | `SendNotificationAsync(100, …, OFFER_ACCEPTED, "/employer/applications", …)`; `SendOfferResponseNotificationAsync("hr@vng.vn", …, "ACCEPT", …)` | [BR-10] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ChapNhan_BaoNtdQuaThongBaoVaEmail` |
| `OFFER-UT-034` | `RespondJobOffer_Negotiate_ShouldSetOfferNegotiating` | UV thương lượng 40tr + ghi chú | Offer `NEGOTIATING`, `CandidateDesiredSalary = 40tr`, ghi chú lưu | [BR-11] | ✅ `HR.UnitTests/JobOffers/JobOffersHandlerTests.cs::RespondJobOffer_Negotiate_ShouldSetOfferNegotiating` |
| `OFFER-UT-035` | `Respond_ThuongLuong_KhongDoiTrangThaiDonVaBaoNtd` | Đơn `OFFER`, action `NEGOTIATE` | Đơn vẫn `OFFER`; thông báo NTD `OFFER_NEGOTIATING` chứa "Mức lương mong muốn"; email action "NEGOTIATE" kèm `DesiredSalary` | [BR-11] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuongLuong_KhongDoiTrangThaiDonVaBaoNtd` |
| `OFFER-UT-036` | `Respond_ThuongLuongKhongNhapLuong_ThongBaoKhongCoMucLuong` | `DesiredSalary = null` | Offer `NEGOTIATING`, `CandidateDesiredSalary = null`; nội dung thông báo không chứa "Mức lương mong muốn" | [BR-11] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuongLuongKhongNhapLuong_ThongBaoKhongCoMucLuong` |
| `OFFER-UT-037` | `Respond_ThuongLuongLuongAm_NemBadRequest` | [Theory] `DesiredSalary` = 0; -1 | `BadRequestException` (đề xuất code `INVALID_DESIRED_SALARY`); offer giữ `PENDING` | [BR-02] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuongLuongLuongAm_NemBadRequest` |
| `OFFER-UT-038` | `Respond_ThuongLuongLanHai_TuNegotiatingVanPhanHoiDuoc` | Offer `NEGOTIATING`, UV gửi `ACCEPT` | Offer `ACCEPTED`, đơn `HIRED` | [BR-08] [BR-10] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ThuongLuongLanHai_TuNegotiatingVanPhanHoiDuoc` |
| `OFFER-UT-039` | `Respond_TuChoi_LuuLyDoChuyenDonRejectedVaBaoNtd` | UV từ chối kèm lý do | Offer `DECLINED`, `DeclineReason` lưu; đơn `REJECTED`; thông báo NTD `OFFER_DECLINED` | [BR-12] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_TuChoi_LuuLyDoChuyenDonRejectedVaBaoNtd` |
| `OFFER-UT-040` | `Respond_TuChoiKhongLyDo_ThongBaoLyDoCaNhan` | `DeclineReason = null` | Nội dung thông báo NTD chứa "Lý do cá nhân" | [BR-12] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_TuChoiKhongLyDo_ThongBaoLyDoCaNhan` |
| `OFFER-UT-041` | `Respond_NtdKhongCoEmail_KhongGuiEmail` | `CreatedByEmployer.User.Email = null` | Không gọi `SendOfferResponseNotificationAsync`; vẫn lưu kết quả | [BR-10] [BR-11] [BR-12] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_NtdKhongCoEmail_KhongGuiEmail` |
| `OFFER-UT-042` | `Respond_ChapNhanKhiDonDaBiTuChoi_KhongChuyenDonSangHired` | Đơn đã `REJECTED` (NTD đổi trạng thái qua Applications), offer vẫn `PENDING`; UV `ACCEPT` | `BadRequestException` (đề xuất `APPLICATION_STATUS_FINAL`); đơn giữ `REJECTED`; `HiredCount` không tăng; offer không đổi | [BR-14] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_ChapNhanKhiDonDaBiTuChoi_KhongChuyenDonSangHired` |
| `OFFER-UT-043` | `Respond_TuChoiKhiDonDaHired_KhongChuyenDonSangRejected` | Đơn đã `HIRED` (NTD chuyển tay), offer `PENDING`; UV `DECLINE` | `BadRequestException` `APPLICATION_STATUS_FINAL`; đơn giữ `HIRED` | [BR-14] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Respond_TuChoiKhiDonDaHired_KhongChuyenDonSangRejected` |

### 3.3 `CancelJobOfferCommandHandler`

**File**: `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs`
**Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `INotificationSender`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-044` | `Cancel_KhiKhongTonTai_NemNotFound` | OfferId không tồn tại | `NotFoundException` `OFFER_NOT_FOUND` | — | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_KhiKhongTonTai_NemNotFound` |
| `OFFER-UT-045` | `Cancel_KhongPhaiNtdCuaCongTy_NemNotFoundDeKhongLoThongTin` | [Theory] UserId = NTD công ty 2 (300); UV 200 | `NotFoundException` `OFFER_NOT_FOUND`; offer giữ `PENDING` | [BR-01] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_KhongPhaiNtdCuaCongTy_NemNotFoundDeKhongLoThongTin` |
| `OFFER-UT-046` | `Cancel_Admin_ThuHoiDuocThuMoiCongTyBatKy` | `IsAdmin = true`, UserId không phải Employer | Offer `CANCELLED` | [BR-01] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_Admin_ThuHoiDuocThuMoiCongTyBatKy` |
| `OFFER-UT-047` | `Cancel_ThuMoiDaKetThuc_NemCannotCancel` | [Theory] `ACCEPTED`; `DECLINED`; `CANCELLED`; `EXPIRED` | `BadRequestException` `CANNOT_CANCEL` | [BR-15] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_ThuMoiDaKetThuc_NemCannotCancel` |
| `OFFER-UT-048` | `Cancel_ThuMoiDangCho_ThuHoiGhiLyDoTraDonVeInterviewVaBaoUngVien` | Offer `PENDING`, đơn `OFFER`, lý do "Đổi ngân sách" | Offer `CANCELLED`; `Notes` chứa `[Lý do thu hồi: Đổi ngân sách]`; đơn → `INTERVIEW`; thông báo UV 200 | [BR-15] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_ThuMoiDangCho_ThuHoiGhiLyDoTraDonVeInterviewVaBaoUngVien` |
| `OFFER-UT-049` | `Cancel_KhongCoLyDo_GiuNguyenGhiChu` | `Reason = null` | `Notes` giữ "Offer vòng cuối" | [BR-15] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_KhongCoLyDo_GiuNguyenGhiChu` |
| `OFFER-UT-050` | `Cancel_DonKhongODuocBuocOffer_KhongDoiTrangThaiDon` | Đơn ở trạng thái khác `OFFER` | Offer `CANCELLED`; trạng thái đơn giữ nguyên | [BR-15] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_DonKhongODuocBuocOffer_KhongDoiTrangThaiDon` |
| `OFFER-UT-051` | `Cancel_ThuMoiDangThuongLuong_ThuHoiDuoc` | Offer `NEGOTIATING` | Offer `CANCELLED`, đơn `OFFER` → `INTERVIEW` | [BR-15] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::Cancel_ThuMoiDangThuongLuong_ThuHoiDuoc` |

### 3.4 `GetJobOfferByIdQueryHandler`

**File**: `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs`   **Phụ thuộc mock**: InMemory, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-052` | `GetById_ChiUngVienVaNtdCuaCongTyXemDuoc` | [Theory] UV 200 → xem được; NTD 100 → xem được; NTD 300 → không; UV 201 → không | Xem được: trả DTO đúng Id; không được: `NotFoundException` `OFFER_NOT_FOUND` | [BR-16] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetById_ChiUngVienVaNtdCuaCongTyXemDuoc` |
| `OFFER-UT-053` | `GetById_Admin_XemDuocMoiThuMoi` | `IsAdmin = true` | Trả DTO | [BR-16] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetById_Admin_XemDuocMoiThuMoi` |
| `OFFER-UT-054` | `GetById_KhongTonTai_NemNotFound` | Id = 999 | `NotFoundException` `OFFER_NOT_FOUND` | [BR-16] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetById_KhongTonTai_NemNotFound` |

### 3.5 `GetJobOfferByApplicationIdQueryHandler`

**File**: `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-055` | `GetByApplicationId_TraVeThuMoiMoiNhatCuaDon` | Đơn 50 có 2 offer (cũ `CANCELLED`, mới `PENDING`) | Trả offer có `CreatedAt` lớn nhất | [BR-16] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByApplicationId_TraVeThuMoiMoiNhatCuaDon` |
| `OFFER-UT-056` | `GetByApplicationId_KhongCoHoacKhongCoQuyen_TraVeNull` | [Theory] đơn 12345 không có offer; UV 201 xem đơn 50 | Trả `null` (không ném lỗi) | [BR-16] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByApplicationId_KhongCoHoacKhongCoQuyen_TraVeNull` |

### 3.6 `GetJobOffersByEmployerQueryHandler`

**File**: `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-057` | `GetByEmployer_NtdChiThayThuMoiCuaCongTyMinh` | UserId 100 | Chỉ offer 1 | [BR-17] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByEmployer_NtdChiThayThuMoiCuaCongTyMinh` |
| `OFFER-UT-058` | `GetByEmployer_NguoiKhongPhaiNtdKhongPhaiAdmin_KhongThayGi` | UserId 999, không Employer, không Admin | Danh sách rỗng | [BR-17] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByEmployer_NguoiKhongPhaiNtdKhongPhaiAdmin_KhongThayGi` |
| `OFFER-UT-059` | `GetByEmployer_SuperAdmin_ThayTatCaMoiNhatTruoc` | `IsSuperAdmin = true` | Offer 2, 1 (theo `CreatedAt` giảm dần) | [BR-17] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByEmployer_SuperAdmin_ThayTatCaMoiNhatTruoc` |
| `OFFER-UT-060` | `GetByEmployer_LocTheoTinVaTrangThai` | [Theory] (jobId 5) → [1]; (6) → [2]; (7) → []; (status ACCEPTED) → [2]; (5, ACCEPTED) → [] — với SuperAdmin | Đúng danh sách Id kỳ vọng | [BR-17] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByEmployer_LocTheoTinVaTrangThai` |
| `OFFER-UT-061` | `GetByEmployer_NtdKhongThuocCongTy_ChiThayThuMoiMinhTao` | Employer Id 40, `CompanyId = null`, đã tạo 1 offer | Chỉ offer có `CreatedByEmployerId = 40` | [BR-17] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByEmployer_NtdKhongThuocCongTy_ChiThayThuMoiMinhTao` |
| `OFFER-UT-062` | `GetByEmployer_AdminKhongPhaiSuperAdmin_ThayTatCa` | `IsAdmin = true`, `IsSuperAdmin = false`, không Employer | Thấy cả offer 1 và 2 (nhất quán với quyền tạo/thu hồi của Admin) | [BR-17] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByEmployer_AdminKhongPhaiSuperAdmin_ThayTatCa` |

### 3.7 `GetJobOffersByCandidateQueryHandler`

**File**: `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-063` | `GetByCandidate_ChiTraVeThuMoiCuaUngVienDangNhap` | UserId 200 | Chỉ offer 1 | [BR-18] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByCandidate_ChiTraVeThuMoiCuaUngVienDangNhap` |
| `OFFER-UT-064` | `GetByCandidate_LocTheoTrangThai` | [Theory] `PENDING` → 1; `ACCEPTED` → 0 | Đúng số lượng | [BR-18] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByCandidate_LocTheoTrangThai` |
| `OFFER-UT-065` | `GetByCandidate_NhieuThuMoi_MoiNhatTruoc` | UV 200 có 2 offer khác `CreatedAt` | Offer mới hơn đứng đầu | [BR-18] | ✅ `HR.UnitTests/JobOffers/JobOfferLifecycleAndQueryTests.cs::GetByCandidate_NhieuThuMoi_MoiNhatTruoc` |

### 3.8 `JobOfferDto` (giá trị tính toán)

**File đề xuất**: `HR.UnitTests/JobOffers/JobOfferDtoTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-066` | `IsExpired_PendingQuaHan_TraVeTrue` | [Theory] (`PENDING`, hôm qua) → true; (`PENDING`, ngày mai) → false; (`ACCEPTED`, hôm qua) → false | Đúng giá trị | [BR-09] | ✅ `HR.UnitTests/JobOffers/JobOfferDtoTests.cs::IsExpired_PendingQuaHan_TraVeTrue` |
| `OFFER-UT-067` | `FromEntity_ThieuNavigation_TraChuoiRong` | Entity không có `Job`, `Candidate` | `JobTitle`, `CompanyName`, `CandidateName`, `CandidateEmail` = "" ; `CandidatePhone` lấy `Phone ?? PhoneNumber` | — | ✅ `HR.UnitTests/JobOffers/JobOfferDtoTests.cs::FromEntity_ThieuNavigation_TraChuoiRong` |

---

### 3.9 `JobOfferExpiryService` (tác vụ nền, chạy mỗi 15 phút trong `HRBackgroundWorkerService`)

**File**: `HR.UnitTests/BackgroundServices/JobOfferExpiryServiceTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `INotificationSender`, `ILogger`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `OFFER-UT-068` | `HR.UnitTests/BackgroundServices/JobOfferExpiryServiceTests.cs::ThuMoiQuaHan_ChoPhanHoiHoacDangDamPhan_ChuyenExpired` | Offer PENDING hết hạn 1 phút trước, NEGOTIATING hết hạn 2 ngày trước | Trả 2; cả hai → `EXPIRED` | BUG-OFFER-05 | ✅ |
| `OFFER-UT-069` | `HR.UnitTests/BackgroundServices/JobOfferExpiryServiceTests.cs::ThuMoiDaKetThuc_KhongDoiTrangThai` | [Theory] ACCEPTED, DECLINED, CANCELLED, EXPIRED đã quá hạn | Trả 0; trạng thái giữ nguyên; không gửi thông báo | BUG-OFFER-05 | ✅ |
| `OFFER-UT-070` | `HR.UnitTests/BackgroundServices/JobOfferExpiryServiceTests.cs::ThuMoiConHan_HoacDaXoa_KhongDoi` | Offer PENDING còn hạn 1 giờ; offer quá hạn đã xoá mềm | Trả 0; cả hai vẫn PENDING | BUG-OFFER-05 | ✅ |
| `OFFER-UT-071` | `HR.UnitTests/BackgroundServices/JobOfferExpiryServiceTests.cs::ThuMoiQuaHan_BaoUngVienVaNhaTuyenDung` | Offer 7 quá hạn | Ứng viên nhận "Thư mời nhận việc đã hết hạn" link `/candidate/offers/7`; NTD tạo offer nhận thông báo có tên ứng viên, link `/employer/applications` | BUG-OFFER-05 | ✅ |
| `OFFER-UT-072` | `HR.UnitTests/BackgroundServices/JobOfferExpiryServiceTests.cs::ChayLanHai_KhongBaoLai` | Chạy 2 lần liên tiếp | Lần 2 trả 0, không gửi thêm thông báo | BUG-OFFER-05 | ✅ |
| `OFFER-UT-073` | `HR.UnitTests/BackgroundServices/JobOfferExpiryServiceTests.cs::KhongCoThuMoiQuaHan_TraVe0` | Không có offer | Trả 0 | BUG-OFFER-05 | ✅ |
| `OFFER-UT-074` | `HR.UnitTests/BackgroundServices/HRBackgroundWorkerServiceTests.cs::ExecuteAsync_MotBuocLoi_CacBuocSauVanChay` | Vòng lặp worker, bước hết hạn tin lỗi | Bước hết hạn thư mời (`IJobOfferExpiryService.ExpireOverdueOffersAsync`) vẫn được gọi 1 lần | BUG-OFFER-05 | ✅ |

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory) + Testcontainers MySQL 8 (`backend/tests/HR.IntegrationTests/Common`), xác thực giả qua `TestAuthHandler` (UserId + danh sách permission theo test), dữ liệu qua `TestDatabaseHelper`. File đề xuất: `backend/tests/HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs` (viết tắt **JOI**). Hiện **chưa có** integration test nào cho controller này → mọi ca ⏳ (trừ ca 🐞).
`IEmailService`, `INotificationSender`, `IZaloZnsService` thay bằng fake trong factory (không gửi thật).

### 4.1 `POST /api/v1/job-offers` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-001` | Phát hành thành công | NTD công ty A, đơn ở `INTERVIEW`, body hợp lệ | `201`, `data.status = PENDING`, `data.totalSalary = basic + allowance`; DB: 1 `job_offers`, đơn `OFFER` | [BR-04] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_HopLe_Tra201VaDonChuyenOffer` |
| `OFFER-IT-002` | Chưa đăng nhập | Không header Authorization | `401` | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_ChuaDangNhap_Tra401` |
| `OFFER-IT-003` | Thiếu quyền | User chỉ có `job:apply` | `403` | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_KhongCoJobManage_Tra403` |
| `OFFER-IT-004` | NTD công ty khác | NTD công ty B, đơn của công ty A | `404 APPLICATION_NOT_FOUND`; DB không đổi | [BR-01] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_NtdCongTyKhac_Tra404` |
| `OFFER-IT-005` | Lương không hợp lệ | `basicSalary = 0` | `400 INVALID_SALARY` | [BR-02] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_LuongBang0_Tra400` |
| `OFFER-IT-006` | Hạn phản hồi quá khứ | `expiryDate` = hôm qua | `400 INVALID_EXPIRY_DATE` | [BR-02] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_HanPhanHoiQuaKhu_Tra400` |
| `OFFER-IT-007` | Đơn đã kết thúc | Đơn `REJECTED` | `400 APPLICATION_STATUS_FINAL` | [BR-03] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_DonDaTuChoi_Tra400` |
| `OFFER-IT-008` | Phát hành lại | Đơn đã có offer `PENDING` | `201`; DB: offer cũ `CANCELLED`, offer mới `PENDING` | [BR-04] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_DaCoThuMoiCho_HuyThuMoiCu` |
| `OFFER-IT-009` | Ngày bắt đầu là hôm nay | `startDate` = hôm nay (yyyy-MM-dd) | `201` | [BR-02] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::CreateOffer_NgayBatDauHomNay_Tra201` |

### 4.2 `POST /api/v1/job-offers/upload-letter` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-010` | Upload PDF hợp lệ | multipart `file` = PDF 100 KB (bắt đầu `%PDF-`) | `200`, `data.fileUrl` khớp `^/uploads/offers/Offer_[0-9a-f]{32}\.pdf$`, `fileName`, `fileSizeBytes` đúng; file tồn tại trên đĩa | [BR-19] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::UploadLetter_PdfHopLe_TraFileUrl` |
| `OFFER-IT-011` | File rỗng / thiếu file | `file` 0 byte | `400 INVALID_FILE` | [BR-19] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::UploadLetter_FileRong_Tra400` |
| `OFFER-IT-012` | Không phải PDF | `.pdf` nhưng nội dung PNG; hoặc `.docx` | `400 INVALID_FILE_FORMAT`; không ghi file | [BR-19] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::UploadLetter_KhongPhaiPdf_Tra400` |
| `OFFER-IT-013` | Vượt 10 MB | PDF 10 MB + 1 byte | `400 FILE_TOO_LARGE`; không ghi file | [BR-19] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::UploadLetter_Qua10MB_Tra400` |
| `OFFER-IT-014` | Thiếu quyền / chưa đăng nhập | [Theory] user chỉ `job:apply` → `403`; không token → `401` | Đúng status | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::UploadLetter_KhongCoQuyen_Tra401Hoac403` |

### 4.3 `POST /api/v1/job-offers/{id}/respond` — permission `job:apply`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-015` | Chấp nhận | UV chủ offer `PENDING`, `{action:"ACCEPT", signerFullName:"Lê Văn C"}` | `200`, `data.status = ACCEPTED`; DB: đơn `HIRED`, `jobs.hired_count + 1`, có `log_activities.action = OFFER_E_SIGNED` | [BR-10] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_ChapNhan_Tra200VaDonHired` |
| `OFFER-IT-016` | Thương lượng | `{action:"NEGOTIATE", desiredSalary:40000000, note:"…"}` | `200`, `status = NEGOTIATING`, `candidateDesiredSalary = 40000000` | [BR-11] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_ThuongLuong_Tra200` |
| `OFFER-IT-017` | Từ chối | `{action:"DECLINE", declineReason:"Lương thấp"}` | `200`, `status = DECLINED`; DB đơn `REJECTED` | [BR-12] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_TuChoi_Tra200VaDonRejected` |
| `OFFER-IT-018` | UV khác phản hồi | UV B gọi offer của UV A | `403 FORBIDDEN` | [BR-07] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_UngVienKhac_Tra403` |
| `OFFER-IT-019` | Thiếu quyền | NTD (chỉ `job:manage`) gọi | `403` | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_NtdGoi_Tra403` |
| `OFFER-IT-020` | Không tồn tại | id = 999999 | `404 OFFER_NOT_FOUND` | — | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_KhongTonTai_Tra404` |
| `OFFER-IT-021` | Đã phản hồi | Offer `ACCEPTED` | `400 OFFER_ALREADY_RESOLVED` | [BR-08] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_DaPhanHoi_Tra400` |
| `OFFER-IT-022` | Quá hạn | `expiry_date` = hôm qua (seed trực tiếp DB) | `400 OFFER_EXPIRED`; DB offer `EXPIRED` (đã commit dù trả lỗi) | [BR-09] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_QuaHan_Tra400VaLuuExpired` |
| `OFFER-IT-023` | Action sai | `{action:"MAYBE"}` | `400 INVALID_ACTION` | [BR-13] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_HanhDongSai_Tra400` |
| `OFFER-IT-024` | Đơn đã bị NTD từ chối | NTD `PATCH /applications/{id}/status` → REJECTED (offer PENDING của đơn bị huỷ), rồi UV `ACCEPT` | `400 OFFER_ALREADY_RESOLVED`; DB đơn vẫn `REJECTED`, offer `CANCELLED` | [BR-14] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Respond_ChapNhanSauKhiDonBiTuChoi_TraVe400` |

### 4.4 `POST /api/v1/job-offers/{id}/cancel` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-025` | Thu hồi thành công | NTD cùng công ty, offer `PENDING`, body `{reason:"Đổi ngân sách"}` | `200`, `status = CANCELLED`, `notes` chứa lý do; DB đơn `INTERVIEW` | [BR-15] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Cancel_HopLe_Tra200VaDonVeInterview` |
| `OFFER-IT-026` | Không gửi body | Body rỗng/null | `200`, `notes` giữ nguyên | [BR-15] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Cancel_KhongBody_Tra200` |
| `OFFER-IT-027` | NTD công ty khác | NTD công ty B | `404 OFFER_NOT_FOUND` | [BR-01] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Cancel_NtdCongTyKhac_Tra404` |
| `OFFER-IT-028` | Đã chấp nhận | Offer `ACCEPTED` | `400 CANNOT_CANCEL` | [BR-15] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Cancel_DaChapNhan_Tra400` |
| `OFFER-IT-029` | Thiếu quyền | UV (chỉ `job:apply`) | `403` | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::Cancel_UngVienGoi_Tra403` |

### 4.5 `GET /api/v1/job-offers/{id}` — permission `job:apply` hoặc `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-030` | UV chủ offer xem | UV A | `200`, `data.id`, `data.companyName`, `data.probationSalary` đúng | [BR-16] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetById_UngVienChu_Tra200` |
| `OFFER-IT-031` | NTD cùng công ty xem | NTD công ty A | `200` | [BR-16] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetById_NtdCungCongTy_Tra200` |
| `OFFER-IT-032` | Người ngoài xem | [Theory] UV B; NTD công ty B | `404 OFFER_NOT_FOUND` | [BR-16] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetById_NguoiNgoai_Tra404` |
| `OFFER-IT-033` | Chưa đăng nhập / không quyền | [Theory] không token → `401`; user không có cả 2 quyền → `403` | Đúng status | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetById_KhongXacThucHoacKhongQuyen_Tra401Hoac403` |

### 4.6 `GET /api/v1/job-offers/application/{applicationId}` — permission `job:apply` hoặc `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-034` | Lấy offer mới nhất | Đơn có offer cũ `CANCELLED` + mới `PENDING`; UV chủ đơn | `200`, `data.id` = offer mới | [BR-16] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetByApplication_TraThuMoiMoiNhat` |
| `OFFER-IT-035` | Đơn chưa có offer | UV chủ đơn | `200`, `data = null` | [BR-16] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetByApplication_ChuaCoThuMoi_TraNull` |
| `OFFER-IT-036` | Người ngoài | NTD công ty B | `200`, `data = null` (không lộ dữ liệu) | [BR-16] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetByApplication_NguoiNgoai_TraNull` |
| `OFFER-IT-037` | Chưa đăng nhập | Không token | `401` | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetByApplication_ChuaDangNhap_Tra401` |

### 4.7 `GET /api/v1/job-offers/employer?jobId=&status=` — permission `job:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-038` | NTD xem danh sách công ty | NTD công ty A; DB có offer của A và B | `200`, chỉ offer của A, mới nhất trước | [BR-17] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetEmployerOffers_ChiThayCongTyMinh` |
| `OFFER-IT-039` | Lọc theo tin + trạng thái | `?jobId=<tin A1>&status=PENDING` | Chỉ offer khớp cả hai điều kiện | [BR-17] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetEmployerOffers_LocTheoTinVaTrangThai` |
| `OFFER-IT-040` | Trạng thái không hợp lệ | `?status=FOO` | `400` (lỗi model binding enum) | [BR-17] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetEmployerOffers_TrangThaiSai_Tra400` |
| `OFFER-IT-041` | UV gọi | User chỉ `job:apply` | `403` | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetEmployerOffers_UngVienGoi_Tra403` |

### 4.8 `GET /api/v1/job-offers/candidate?status=` — permission `job:apply`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-042` | UV xem offer của mình | UV A có 2 offer, UV B có 1 | `200`, đúng 2 offer của A, mới nhất trước | [BR-18] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetCandidateOffers_ChiThayCuaMinh` |
| `OFFER-IT-043` | Lọc trạng thái | `?status=ACCEPTED` | Chỉ offer `ACCEPTED` | [BR-18] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetCandidateOffers_LocTrangThai` |
| `OFFER-IT-044` | NTD gọi / chưa đăng nhập | [Theory] NTD chỉ `job:manage` → `403`; không token → `401` | Đúng status | [BR-20] | ✅ `HR.IntegrationTests/JobOffers/JobOffersControllerIntegrationTests.cs::GetCandidateOffers_KhongQuyen_Tra401Hoac403` |

---

### 4.9 Tác vụ nền hết hạn thư mời (gọi `IJobOfferExpiryService` từ DI, không qua HTTP)

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|-----------|-----------------|----------------------------------|-----|----|
| `OFFER-IT-045` | Offer PENDING quá hạn 2 giờ | Resolve `IJobOfferExpiryService` trong scope, gọi `ExpireOverdueOffersAsync()` | Trả 1; offer `EXPIRED` trong MySQL; `notifications` có 1 bản ghi cho ứng viên và 1 cho NTD | BUG-OFFER-05 | ✅ `HR.IntegrationTests/Common/BusinessFlowFixesIntegrationTests.cs::TacVuNen_ThuMoiQuaHanChuyenExpiredVaBaoHaiBen` |

## 5. Frontend Tests

### 5.1 `job-offer.service.ts`

**File đề xuất**: `frontend/src/app/core/services/job-offer.service.spec.ts` (chưa có) — mock `api.service` bằng `vi.mock`.

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `OFFER-FE-001` | `createOffer(data)` | Gọi với body mẫu | `api.post('/job-offers', data)` | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::createOffer_WhenCalled_ShouldPostBody` |
| `OFFER-FE-002` | `uploadOfferLetter(file)` | Truyền `File` PDF | `api.post('/job-offers/upload-letter', FormData)` có field `file`, header multipart | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::uploadOfferLetter_WhenCalled_ShouldPostMultipartFormData` |
| `OFFER-FE-003` | `respondOffer(id, data)` | id = 7, `{action:'ACCEPT'}` | `api.post('/job-offers/7/respond', data)` | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::respondOffer_WhenCalled_ShouldPostToRespondUrl` |
| `OFFER-FE-004` | `cancelOffer(id, data?)` | [2 ca] có `{reason}`; không truyền data | URL `/job-offers/7/cancel`; body = data hoặc `{}` | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::cancelOffer_WithOrWithoutReason_ShouldPostDataOrEmptyObject` |
| `OFFER-FE-005` | `getOfferById(id)` | id = 7; API trả lỗi 404 | GET `/job-offers/7`; lỗi được ném lên (không nuốt) | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::getOfferById_WhenApiFails_ShouldRethrow` |
| `OFFER-FE-006` | `getOfferByApplicationId(appId)` / `getOfferByApplication(appId)` | appId = 50 | Cả hai gọi GET `/job-offers/application/50` | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::getOfferByApplication_BothAliases_ShouldGetApplicationUrl` |
| `OFFER-FE-007` | `getEmployerOffers(jobId?, status?)` | [3 ca] không tham số; `jobId=5`; `jobId=5,status='PENDING'` | URL `/job-offers/employer?` + query tương ứng, không có tham số rỗng | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::getEmployerOffers_WithOptionalFilters_ShouldBuildQueryString` |
| `OFFER-FE-008` | `getCandidateOffers(status?)` | [2 ca] không tham số; `status='ACCEPTED'` | URL `/job-offers/candidate?` + `status=ACCEPTED` khi có | ✅ `frontend/src/app/core/services/job-offer.service.spec.ts::getCandidateOffers_WithOptionalStatus_ShouldBuildQueryString` |

### 5.2 Component quan trọng (khuyến khích)

| ID | Component | Test case | Kỳ vọng | TT |
|----|-----------|-----------|---------|----|
| `OFFER-FE-009` | `JobOfferModal.tsx` | Lương = 0 hoặc thiếu hạn phản hồi → bấm Gửi | Không gọi `createOffer`, hiện lỗi bằng toast (component không có lỗi inline); hiển thị lỗi API `INVALID_SALARY` dạng thông báo | ✅ `frontend/src/app/features/job-offers/components/JobOfferModal.spec.tsx::JobOfferModal_InvalidSalaryOrMissingExpiry_ShouldNotCallCreateOffer`, `JobOfferModal_WhenApiReturnsInvalidSalary_ShouldShowToast` |
| `OFFER-FE-010` | `CandidateOfferModal.tsx` / `CandidateOfferDetailPage.tsx` | Offer `PENDING` → hiện 3 nút Chấp nhận/Thương lượng/Từ chối; offer `ACCEPTED`/`EXPIRED`/`CANCELLED` → ẩn nút; chọn Thương lượng: ô lương có `required` (xoá trống thì về 0 và gửi `desiredSalary` rỗng — BR-11 cho phép null) | Đúng trạng thái nút; gọi `respondOffer` đúng `action` | ✅ `frontend/src/app/features/job-offers/components/CandidateOfferModal.spec.tsx::CandidateOfferModal_ButtonsByStatus_AndRespondWithCorrectAction` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (môi trường dev, xem mục 7): NTD `hr.a@congtya.vn` (công ty A), NTD `hr.b@congtyb.vn` (công ty B), UV `uv.a@mail.vn`, UV `uv.b@mail.vn`, Admin `admin`.

### OFFER-E2E-01 Phát hành thư mời có PDF và UV chấp nhận [BR-04, BR-06, BR-10, BR-19]
- [ ] Đăng nhập `hr.a@congtya.vn`, mở đơn của `uv.a@mail.vn` ở trạng thái INTERVIEW (tin "Senior .NET", Openings = 1)
- [ ] Mở "Gửi thư mời", upload file `offer.pdf` (2 MB) → hiện tên file
- [ ] Nhập lương 30.000.000, phụ cấp 2.000.000, thử việc 2 tháng 85%, ngày bắt đầu +14 ngày, hạn phản hồi +7 ngày → Gửi
- [ ] Đơn chuyển OFFER; UV nhận thông báo in-app "Thư Mời Nhận Việc" và email chi tiết (kiểm tra hộp thư dev / log)
- [ ] Đăng nhập `uv.a@mail.vn` → mở thư mời: hiển thị tổng thu nhập 32.000.000, lương thử việc 27.500.000, tải được PDF
- [ ] Chấp nhận, ký điện tử → **Kỳ vọng**: offer ACCEPTED, đơn HIRED, tin chuyển CLOSED (đủ chỉ tiêu), NTD nhận thông báo "ĐÃ KÝ ĐIỆN TỬ", có log `OFFER_E_SIGNED`

### OFFER-E2E-02 UV thương lượng, NTD phát hành lại [BR-04, BR-11]
- [ ] UV `uv.a` mở offer PENDING → Thương lượng, nhập 35.000.000 và ghi chú
- [ ] **Kỳ vọng**: offer NEGOTIATING; NTD nhận thông báo kèm "Mức lương mong muốn: 35,000,000"
- [ ] NTD gửi thư mời mới cho cùng đơn với lương 33.000.000
- [ ] **Kỳ vọng**: offer cũ CANCELLED, offer mới PENDING; UV chỉ phản hồi được offer mới (offer cũ báo "không còn hiệu lực")

### OFFER-E2E-03 UV từ chối [BR-12]
- [ ] UV từ chối với lý do "Đã nhận việc nơi khác"
- [ ] **Kỳ vọng**: offer DECLINED, đơn REJECTED, NTD nhận thông báo kèm lý do; phản hồi lại lần nữa → lỗi `OFFER_ALREADY_RESOLVED`

### OFFER-E2E-04 NTD thu hồi [BR-15]
- [ ] NTD thu hồi offer PENDING với lý do "Đổi ngân sách"
- [ ] **Kỳ vọng**: offer CANCELLED, ghi chú có "[Lý do thu hồi: Đổi ngân sách]", đơn về INTERVIEW, UV nhận thông báo "đã được thu hồi"
- [ ] Thu hồi lại offer đó → lỗi `CANNOT_CANCEL`

### OFFER-E2E-05 Thư mời quá hạn [BR-09]
- [ ] Sửa DB `expiry_date` của 1 offer PENDING về hôm qua
- [ ] UV mở offer → giao diện báo quá hạn (`isExpired = true`); bấm Chấp nhận → lỗi `OFFER_EXPIRED`
- [ ] **Kỳ vọng**: DB offer chuyển EXPIRED; đơn không đổi

### OFFER-E2E-06 Phân quyền và cô lập công ty [BR-01, BR-07, BR-16, BR-20]
- [ ] `hr.b@congtyb.vn` mở URL chi tiết offer của công ty A → "không tồn tại" (404)
- [ ] `hr.b` gọi API thu hồi offer của A → 404; danh sách `/employer` không có offer của A
- [ ] `uv.b@mail.vn` mở `/candidate/offers/<id offer của uv.a>` → 404; gọi API respond → 403
- [ ] UV gọi API `POST /job-offers` → 403

### OFFER-E2E-07 Upload file không hợp lệ [BR-19]
- [ ] Upload file `.docx` đổi đuôi thành `.pdf` → lỗi "Chỉ chấp nhận file định dạng PDF"
- [ ] Upload PDF 12 MB → lỗi "vượt quá giới hạn 10MB"

### OFFER-E2E-08 Validation khi phát hành [BR-02, BR-03]
- [ ] Lương 0 → lỗi `INVALID_SALARY`; hạn phản hồi hôm qua → `INVALID_EXPIRY_DATE`; ngày bắt đầu hôm qua → `INVALID_START_DATE`
- [ ] Đơn đã REJECTED → gửi thư mời → lỗi `APPLICATION_STATUS_FINAL`

### OFFER-E2E-09 Kiểm thử lại lỗi đã biết [BUG-OFFER-01..04]
- [ ] BUG-01: NTD gửi offer, sau đó đổi đơn sang REJECTED ở màn Ứng viên; UV chấp nhận offer → **Kỳ vọng**: bị từ chối, đơn vẫn REJECTED, `hired_count` không tăng
- [ ] BUG-02: Phát hành với ngày bắt đầu = hôm nay → **Kỳ vọng**: thành công
- [ ] BUG-03: Phụ cấp -5.000.000 hoặc UV thương lượng lương 0 → **Kỳ vọng**: lỗi 400
- [ ] BUG-04: Đăng nhập Admin (không phải Super Admin) → danh sách thư mời NTD thấy tất cả công ty

### OFFER-E2E-10 Rút đơn khi đang có offer (liên module Applications)
- [ ] UV rút đơn đang có offer PENDING → **Kỳ vọng**: offer chuyển DECLINED, không còn phản hồi được

---

### OFFER-E2E-11 Thư mời tự hết hạn [BUG-OFFER-05]

- [ ] NTD phát hành thư mời hạn phản hồi sau 20 phút; ứng viên không phản hồi
- [ ] Chờ quá hạn + tối đa 15 phút (chu kỳ worker), mở danh sách thư mời của NTD và ứng viên

**Kỳ vọng**: thư mời chuyển "Hết hạn" mà không cần ứng viên thao tác; cả hai bên nhận thông báo "Thư mời nhận việc đã hết hạn".

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `companies` | Công ty A (Id 1, "VNG Tech"), Công ty B (Id 2, "Other Co") |
| `users` / `employers` | NTD A (user 100 → employer 10, company 1, email `hr.a@congtya.vn`), NTD B (user 300 → employer 30, company 2), Employer không công ty (employer 40, `CompanyId = null`), Admin (IsAdmin, không phải Super Admin), Super Admin |
| `users` / `candidates` | UV A (Id 200, có email + phone), UV B (Id 201, không phone) |
| `jobs` | Tin 5 (company 1, employer 10, `PUBLISHED`, Openings 1), Tin 6 (company 2, employer 30, `PUBLISHED`), Tin 7 (company 1, `PAUSED`, Openings 2) |
| `applications` | Đơn 50 (UV A, tin 5, `INTERVIEW`), đơn 51 (UV B, tin 6, `OFFER`), đơn 52 (UV A, tin 7, `REJECTED`) |
| `job_offers` | Offer 1 (đơn 50, `PENDING`, hạn +7 ngày), offer 2 (đơn 51, `ACCEPTED`), offer 3 (đơn 50, `CANCELLED`, `CreatedAt` cũ hơn), offer 4 (`PENDING`, hạn hôm qua) |
| Permissions | NTD: `job:manage`; UV: `job:apply`; Admin: tất cả |
| File | `offer.pdf` hợp lệ 100 KB, `fake.pdf` (nội dung PNG), `big.pdf` 10 MB + 1 byte |

---

## 8. Acceptance Criteria (Definition of Done)

Module coi là **Done** khi:

- [ ] Tất cả unit test mục 3 pass (kể cả ca 🐞 sau khi sửa); handler `JobOffers/**` đạt 100% line, ≥ 90% branch
- [ ] Tất cả integration test mục 4 pass; mỗi endpoint ≥ 1 happy + 2 error path
- [ ] `job-offer.service.spec.ts` có đủ 8 ca mục 5.1
- [ ] Manual E2E mục 6 pass 100%
- [ ] 4 lỗi trong Phụ lục A đã sửa và chuyển trạng thái "Đã sửa"
- [ ] Code đã được ít nhất 1 dev khác review và approve PR
- [ ] Không có `console.error` trên FE khi thao tác happy path
- [ ] Open Questions mục 9 đã được chốt

---

## 9. Open Questions

- [ ] Có cần bổ sung `01–04` cho module (hiện chỉ có README)? Test plan này đang là nguồn đặc tả.
- [ ] **Tỷ lệ lương thử việc**: Bộ luật Lao động 2019 (Điều 26) yêu cầu ≥ 85%; code chấp nhận mọi giá trị > 0 (ví dụ 50%) và > 100%. Có chặn `ProbationSalaryPercentage` ngoài [85; 100] và `ProbationPeriodMonths` vượt mức luật cho phép không?
- [ ] **Quan hệ StartDate/ExpiryDate**: code không kiểm `ExpiryDate ≤ StartDate`. Có bắt buộc hạn phản hồi trước ngày bắt đầu không?
- [ ] **File thư mời công khai**: PDF lưu ở `wwwroot/uploads/offers` và phục vụ qua `UseStaticFiles` không xác thực (chỉ dựa vào tên Guid khó đoán) — chứa thông tin lương. Có chuyển sang endpoint tải có kiểm quyền không? Ngoài ra đường dẫn ghi cứng `<cwd>/wwwroot/...` (giống UploadCv).
- [ ] **Upload nằm trong controller** (không qua MediatR handler) → chỉ test được ở mức integration; có tách thành `UploadOfferLetterCommand` không?
- [x] **Không có cơ chế tự động hết hạn**: offer chỉ chuyển `EXPIRED` khi UV cố phản hồi; danh sách vẫn trả `PENDING` (`isExpired` tính ở DTO). Có cần job Hangfire quét hết hạn và thông báo NTD không? → **Đã xử lý 2026-12-28 (BUG-OFFER-05): IJobOfferExpiryService chạy trong HRBackgroundWorkerService mỗi 15 phút, chuyển EXPIRED và báo hai bên.**
- [ ] Thu hồi offer gửi thông báo loại `OFFER_DECLINED` cho UV — có cần loại riêng `OFFER_CANCELLED` không?
- [ ] ZNS gửi kiểu fire-and-forget nhưng truyền `cancellationToken` của request (email dùng `CancellationToken.None`) — có thể bị huỷ khi request kết thúc; thống nhất dùng `CancellationToken.None`?
- [ ] README ghi "gia hạn thư mời" nhưng chưa có endpoint gia hạn — bỏ khỏi phạm vi hay bổ sung?
- [ ] Handler dùng `DateTime.Now` thay `IDateTimeProvider` → khó test biên thời gian (nợ kỹ thuật chung, xem INTG).

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `JobOffersController` (8) có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler trong `JobOffers/**` (7) có unit test, kể cả nhánh lỗi của `CreateJobOfferCommandHandler`
- [ ] Mọi Business Rule mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi chuyển trạng thái offer có test: PENDING → ACCEPTED / NEGOTIATING / DECLINED / CANCELLED / EXPIRED; NEGOTIATING → ACCEPTED / DECLINED / CANCELLED / EXPIRED; trạng thái cuối → bị chặn
- [ ] Manual E2E checklist cover hết luồng chính (phát hành, chấp nhận, thương lượng, từ chối, thu hồi, quá hạn)
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-OFFER-01` | Cao | `JobOffers/Commands/RespondJobOffer/RespondJobOfferCommand.cs:71` (ACCEPT → `HIRED`), `:165` (DECLINE → `REJECTED`) | NTD gửi offer (đơn `OFFER`), sau đó đổi đơn sang `REJECTED` qua `ChangeApplicationStatus` (được phép; handler này không đụng tới offer). Offer vẫn `PENDING` → UV `ACCEPT` → đơn từ `REJECTED` thành `HIRED`, `HiredCount++`, tin có thể bị đóng. Ngược lại đơn đã `HIRED` thủ công + UV `DECLINE` → đơn thành `REJECTED`. | Trước khi đổi trạng thái đơn, kiểm `ApplicationStatusRules.CanTransition(app.Status, HIRED/REJECTED)`; sai → `400 APPLICATION_STATUS_FINAL`, không lưu. Đồng thời `ChangeApplicationStatusHandler` nên huỷ offer `PENDING/NEGOTIATING` khi đơn chuyển trạng thái cuối (như `WithdrawApplication` đang làm). | `OFFER-UT-042`, `OFFER-UT-043`, `OFFER-IT-024`, `OFFER-E2E-09` | Đã sửa |
| `BUG-OFFER-02` | Thấp | `JobOffers/Commands/CreateJobOffer/CreateJobOfferCommand.cs:39` | Thông điệp nói "lớn hơn hoặc bằng ngày hôm nay" nhưng điều kiện `StartDate <= DateTime.Now.Date` từ chối `StartDate` = hôm nay 00:00 (FE gửi chỉ ngày) → `400 INVALID_START_DATE`; trong khi hôm nay 09:00 lại được chấp nhận. | Đổi thành `req.StartDate.Date < DateTime.Now.Date`. | `OFFER-UT-005`, `OFFER-IT-009`, `OFFER-E2E-09` | Đã sửa |
| `BUG-OFFER-03` | Trung bình | `CreateJobOfferCommand.cs:93` (`Allowance = req.Allowance` không kiểm), `RespondJobOfferCommand.cs:129` (`CandidateDesiredSalary = DesiredSalary` không kiểm) | Phát hành với `Allowance = -5.000.000` → lưu, `TotalSalary`/`ProbationSalary` bị giảm, email/ZNS gửi số sai; UV thương lượng `DesiredSalary = 0` hoặc âm → lưu. | `Allowance < 0` → `400 INVALID_ALLOWANCE`; `NEGOTIATE` với `DesiredSalary ≤ 0` → `400 INVALID_DESIRED_SALARY` (null vẫn hợp lệ). Nên thêm FluentValidation validator cho 2 command. | `OFFER-UT-006`, `OFFER-UT-037`, `OFFER-E2E-09` | Đã sửa |
| `BUG-OFFER-04` | Thấp | `JobOffers/Queries/GetJobOffersByEmployer/GetJobOffersByEmployerQuery.cs:39` | Admin (`IsAdmin = true`, không phải Super Admin, không có bản ghi Employer) tạo/thu hồi được offer mọi công ty (helper dùng `IsAdmin`) nhưng danh sách `/employer` trả rỗng vì nhánh này dùng `IsSuperAdmin`. | Dùng `currentUserService.IsAdmin` (nhất quán `RecruitmentAccessHelper`). | `OFFER-UT-062`, `OFFER-E2E-09` | Đã sửa |
| `BUG-OFFER-05` | Trung bình | `HR.Infrastructure/Services/HRBackgroundWorkerService.cs` (thiếu bước), `JobOffers/Commands/RespondJobOffer/RespondJobOfferCommand.cs:49-54` | Thư mời quá hạn vẫn hiển thị PENDING / NEGOTIATING cho tới khi ứng viên bấm phản hồi (lúc đó mới chuyển EXPIRED) | Thêm `IJobOfferExpiryService` (`Infrastructure/Services/JobOfferExpiryService.cs`) chạy trong worker 15 phút: PENDING / NEGOTIATING có `ExpiryDate < now` → EXPIRED và báo ứng viên + NTD | `OFFER-UT-068`…`074`, `OFFER-IT-045`, `OFFER-E2E-11` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `OFFER-UT-007`, `008`, `045`, `046` | `OFFER-IT-004`, `027` | `OFFER-E2E-06` |
| [BR-02] | `OFFER-UT-002`, `003`, `004`, `005`, `006`, `037` | `OFFER-IT-005`, `006`, `009` | `OFFER-E2E-08`, `09` |
| [BR-03] | `OFFER-UT-010` | `OFFER-IT-007` | `OFFER-E2E-08` |
| [BR-04] | `OFFER-UT-001`, `011` | `OFFER-IT-001`, `008` | `OFFER-E2E-01`, `02` |
| [BR-05] | `OFFER-UT-009`, `012`, `013` | — | — |
| [BR-06] | `OFFER-UT-001`, `014`–`018` | — (fake sender) | `OFFER-E2E-01` |
| [BR-07] | `OFFER-UT-020`, `021` | `OFFER-IT-018` | `OFFER-E2E-06` |
| [BR-08] | `OFFER-UT-022`, `023`, `038` | `OFFER-IT-021` | `OFFER-E2E-03` |
| [BR-09] | `OFFER-UT-024`, `025`, `066` | `OFFER-IT-022` | `OFFER-E2E-05` |
| [BR-10] | `OFFER-UT-028`–`033`, `038`, `041` | `OFFER-IT-015` | `OFFER-E2E-01` |
| [BR-11] | `OFFER-UT-034`, `035`, `036`, `041` | `OFFER-IT-016` | `OFFER-E2E-02` |
| [BR-12] | `OFFER-UT-039`, `040`, `041` | `OFFER-IT-017` | `OFFER-E2E-03` |
| [BR-13] | `OFFER-UT-026`, `027` | `OFFER-IT-023` | — |
| [BR-14] | `OFFER-UT-042`, `043` | `OFFER-IT-024` | `OFFER-E2E-09` |
| [BR-15] | `OFFER-UT-047`–`051` | `OFFER-IT-025`, `026`, `028` | `OFFER-E2E-04` |
| [BR-16] | `OFFER-UT-052`–`056` | `OFFER-IT-030`–`036` | `OFFER-E2E-06` |
| [BR-17] | `OFFER-UT-057`–`062` | `OFFER-IT-038`, `039`, `040` | `OFFER-E2E-06`, `09` |
| [BR-18] | `OFFER-UT-063`, `064`, `065` | `OFFER-IT-042`, `043` | `OFFER-E2E-01` |
| [BR-19] | — (logic trong controller) | `OFFER-IT-010`–`014` | `OFFER-E2E-01`, `07` |
| [BR-20] | — | `OFFER-IT-002`, `003`, `014`, `019`, `029`, `033`, `037`, `041`, `044` | `OFFER-E2E-06` |
