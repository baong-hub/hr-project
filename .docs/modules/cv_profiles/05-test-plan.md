# 05 — Test Plan: Hồ sơ năng lực & CV ứng viên (CV Profiles)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Hồ sơ ứng viên & CV (tải lên/xoá/đặt mặc định CV, cập nhật hồ sơ, tìm kiếm ứng viên, mở khoá liên hệ, mời ứng tuyển). Dev viết test/sửa code theo tài liệu; khi xong chỉ đổi ký hiệu ⏳/🐞 → ✅.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `02-data-model.md`, `03-api-contract.md`, `04-ui-spec.md` (Draft). Khi 01/03 mâu thuẫn code → test theo hành vi đúng nghiệp vụ/bảo mật, mâu thuẫn ghi ở mục 9.
> **Phạm vi code**:
> - `backend/src/HR.Application/Cvs/**`: `Commands/UploadCv` (Command, Handler, Validator), `Commands/DeleteCv`, `Commands/SetDefaultCv`, `Commands/UpdateProfile` (Handler, Validator), `Commands/InviteCandidateToJob`, `Commands/UnlockCandidateContact`, `Queries/GetCandidateCvs`, `Queries/GetCandidateProfile` (GetMyCandidateProfile), `Queries/SearchCandidates`.
> - `backend/src/HR.Application/Common/Helpers/PdfFileValidator.cs`.
> - `backend/src/HR.API/Controllers/CandidatesController.cs`.
> - FE: `frontend/src/app/core/services/cvs.service.ts`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `CV` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Handler, Validator, `PdfFileValidator` | xUnit + FluentAssertions + NSubstitute, EF Core InMemory cho `IApplicationDbContext` | ✅ |
| Integration (BE) | Full endpoint `CandidatesController`: HTTP (kể cả multipart) → DB | xUnit + WebApplicationFactory + Testcontainers MySQL | ✅ |
| Unit (FE) | `cvs.service.ts` | Vitest (mock `api.service`) | ✅ |
| E2E | Luồng ứng viên quản lý CV/hồ sơ; NTD tìm kiếm, mở khoá, mời ứng tuyển | Manual theo checklist mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator + `PdfFileValidator`: **100% line, ≥ 90% branch**. Nhánh không thể xảy ra: `if (body != null)` trong lọc địa điểm của `SearchCandidatesHandler` (danh sách term luôn ≥ 1 phần tử) — không cần test riêng.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400/409 tuỳ endpoint).
- FE: mỗi method public của service ≥ 1 test.

**Mock/phụ thuộc chuẩn (unit)**: `IApplicationDbContext` (EF Core InMemory — query filter `DeletedAt == null` của `Candidate`, `CandidateCv`, `Employer` vẫn áp dụng), `ICurrentUserService` (`UserId`, `Username`, `IsAdmin`), `IEmailService`, `INotificationSender`. Upload ghi file thật vào `<cwd>/wwwroot/uploads/cvs` → test phải dọn file sau khi chạy.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | File CV phải là PDF thật: đuôi `.pdf` (không phân biệt hoa thường) VÀ chuỗi `%PDF-` nằm trong 1024 byte đầu, trước nó chỉ được có BOM/khoảng trắng/CR/LF/`%`; dung lượng ≤ 5MB. Sai định dạng → 400 `CV_INVALID_FORMAT`; quá dung lượng → 400 `CV_FILE_TOO_LARGE`; file rỗng/không gửi → 400 `CV_INVALID_FILE`. | 01-spec BR-01; `PdfFileValidator.cs`; `UploadCvHandler.cs:36-45`; `CandidatesController.cs:52-55` |
| [BR-02] | Mỗi ứng viên tối đa 5 CV (chưa xoá) → 400 `CV_LIMIT_EXCEEDED`; CV đầu tiên tự là mặc định; luôn chỉ 1 CV mặc định. | 01-spec BR-02; `UploadCvHandler.cs:62-101`; `SetDefaultCvHandler.cs:43-53` |
| [BR-03] | Tìm kiếm ứng viên chỉ trả hồ sơ `PUBLIC`; email/SĐT/link CV chỉ hiện khi công ty của NTD đã mở khoá hoặc ứng viên đã ứng tuyển vào tin của công ty; Admin thấy tất cả; người không thuộc công ty → ẩn hết. | 01-spec BR-03; `SearchCandidatesHandler.cs:136-176, 227-244` |
| [BR-04] | Cập nhật hồ sơ không ghi đè dữ liệu đơn ứng tuyển đã nộp. | 01-spec BR-04 |
| [BR-05] | Chỉ chủ sở hữu hoặc Admin xoá được CV (403 `CV_FORBIDDEN_DELETE`); xoá là xoá mềm (`DeletedAt`, `DeletedBy`); CV đang dùng cho đơn chưa kết thúc (khác HIRED/REJECTED/WITHDRAWN) → 400 `CV_IN_USE`. | `DeleteCvHandler.cs:39-63` |
| [BR-06] | Chỉ chủ sở hữu đặt được CV mặc định (403 `CV_FORBIDDEN_UPDATE`, kể cả Admin). | `SetDefaultCvHandler.cs:38-41` |
| [BR-07] | Cập nhật hồ sơ: tự tạo `Candidate` (Id = UserId, FullName = Username hoặc "Ứng viên mới") nếu chưa có; `ExperienceSummary` lưu vào `Objective`; kỹ năng tách theo dấu phẩy, trim, bỏ rỗng, khớp danh mục không phân biệt hoa thường, kỹ năng mới tạo với Category "General", danh sách kỹ năng cũ bị thay thế hoàn toàn; kỹ năng trùng tên phải được khử trùng. Validator: Skills ≤ 500, ExperienceSummary ≤ 4000, VisibilityStatus ∈ {PUBLIC, PRIVATE} (phân biệt hoa thường). | `UpdateProfileHandler.cs`, `UpdateProfileValidator.cs` |
| [BR-08] | Mở khoá liên hệ: chỉ ứng viên `PUBLIC` (khác → 404 `CANDIDATE_NOT_FOUND`); NTD phải thuộc công ty (403 `COMPANY_REQUIRED`); mỗi lần mở khoá mới trừ 1 lượt trong tháng theo `MaxCvViews` của gói (hết → 403 `PLAN_CV_VIEW_LIMIT_REACHED`); đã mở khoá trước đó hoặc ứng viên đã ứng tuyển vào công ty → không trừ lượt; Admin không giới hạn, không ghi nhận lượt. | `UnlockCandidateContactCommand.cs:27-93` |
| [BR-09] | Mời ứng tuyển: ứng viên phải tồn tại (404 `CANDIDATE_NOT_FOUND`) và `PUBLIC` (400 `CANDIDATE_PRIVATE`); tin phải thuộc công ty của NTD (khác → 404 `JOB_NOT_FOUND`, không gửi gì); gửi thông báo `JOB_INVITATION`, gửi email nền (lỗi email không làm hỏng lời mời), tạo mới hoặc tái sử dụng hội thoại + thêm tin nhắn lời mời, tăng `CandidateUnreadCount`. Chưa đăng nhập → 401. | `InviteCandidateToJobCommandHandler.cs` |
| [BR-10] | Bộ lọc tìm kiếm: từ khoá trong họ tên/mục tiêu/tóm tắt/kỹ năng/vị trí/công ty cũ; nhiều kỹ năng (dấu phẩy) = phải có đủ; địa điểm theo mã tỉnh/tên/tên gọi khác/khoá cũ (hanoi, hcm, tphcm, danang, haiphong, cantho, 2 ký tự); số năm kinh nghiệm tính từ mốc thời gian, không có thì ước lượng từ tóm tắt; cấp bậc Junior/Fresher ≤ 2, Mid 2–4, Senior 5–8, Lead/Manager ≥ 8, không nhận diện → không lọc; page ≥ 1, pageSize kẹp [1,100], thứ tự Id giảm dần. | `SearchCandidatesHandler.cs:38-122, 246-289` |
| [BR-11] | Danh sách CV của tôi: chỉ CV của mình, mặc định trước rồi mới nhất; chưa có hồ sơ ứng viên → rỗng. Hồ sơ của tôi: chưa có `Candidate` → hồ sơ trống từ tài khoản (PRIVATE); họ tên/ảnh rỗng lấy từ tài khoản; kỹ năng không trùng. Đường dẫn CV có mà tệp không còn trên máy chủ → cờ `FileMissing` / `DefaultCvFileMissing` / `CvFileMissing` = true để giao diện báo "Tệp CV không còn trên máy chủ" thay vì mở link 404. | `GetCandidateCvsHandler.cs`, `GetMyCandidateProfileHandler.cs`, `LocalStorageService.FileExists` |

### 2.2 Độ phủ hiện tại (unit + integration, đo 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `UploadCvHandler`, `UploadCvValidator` | 100% | |
| `PdfFileValidator` | 80.5% | Chưa phủ: stream đọc từng phần, nội dung < 5 byte, magic sau 1024 byte, tiền tố hợp lệ (BOM/CRLF) |
| `DeleteCvHandler`, `SetDefaultCvHandler` | 100% | |
| `UpdateProfileHandler`, `UpdateProfileValidator` | 100% | Thiếu ca kỹ năng trùng tên (BUG-CV-01) |
| `InviteCandidateToJobCommandHandler` | 100% | |
| `UnlockCandidateContactCommandHandler` | 100% | `CandidateContactDto` 44.4% (chưa assert đủ trường) |
| `GetCandidateCvsHandler`, `GetMyCandidateProfileHandler`, `SearchCandidatesHandler` | 100% | |
| `CandidatesController` | 26.4% | Chỉ có integration test cho tìm kiếm và đặt CV mặc định |

Khoảng trống chính: `PdfFileValidator` chưa có test trực tiếp; BUG-CV-01; 7/9 endpoint chưa có integration test (upload multipart, xoá, hồ sơ, mời, mở khoá).

---

## 3. Unit Tests (Backend)

Đường dẫn tương đối từ `backend/tests/`. Ca ✅ ghi `File::Method`; ca ⏳/🐞 ghi tên đề xuất, viết vào file đề xuất của mục.

### 3.1 `UploadCvHandler`

**File**: `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvHandlerTests.cs`, `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs`, `HR.UnitTests/Cvs/UploadCvFolderCoverageTests.cs` (ca mới viết vào `CvCommandsCoverageTests.cs`)   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`; hệ thống file thật

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-001` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` `UNAUTHORIZED`; không ghi file | — | ✅ |
| `CV-UT-002` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvHandlerTests.cs::Handle_WhenFileNotPdf_ShouldThrowBadRequestException` | File `.docx` | `BadRequestException` `CV_INVALID_FORMAT` | [BR-01] | ✅ |
| `CV-UT-003` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvHandlerTests.cs::Handle_WhenHtmlDisguisedAsPdf_ShouldThrowBadRequestException` | Đuôi `.pdf` nhưng nội dung HTML | `BadRequestException` `CV_INVALID_FORMAT` | [BR-01] | ✅ |
| `CV-UT-004` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvHandlerTests.cs::Handle_WhenFileSizeGreaterThan5MB_ShouldThrowBadRequestException` | PDF hợp lệ, `FileSizeBytes` > 5MB | `BadRequestException` `CV_FILE_TOO_LARGE` | [BR-01] | ✅ |
| `CV-UT-005` | `UploadCv_DungBang5MB_ChapNhan` | `FileSizeBytes = 5 * 1024 * 1024` (biên) | Lưu thành công | [BR-01] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_DungBang5MB_ChapNhan` |
| `CV-UT-006` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvHandlerTests.cs::Handle_WhenCvCountExceeds5_ShouldThrowBadRequestException` | Đã có 5 CV | `BadRequestException` `CV_LIMIT_EXCEEDED`; không thêm bản ghi | [BR-02] | ✅ |
| `CV-UT-007` | `UploadCv_CvDaXoaMem_KhongTinhVaoGioiHan` | 5 CV trong đó 1 đã xoá mềm | Tải lên thành công (đếm 4) | [BR-02] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_CvDaXoaMem_KhongTinhVaoGioiHan` |
| `CV-UT-008` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvHandlerTests.cs::Handle_WhenValidPdfFile_ShouldSaveToStorage` | PDF hợp lệ | File được ghi, `FileUrl` dạng `/uploads/cvs/<guid>.pdf`, DTO đúng | [BR-01] | ✅ |
| `CV-UT-009` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvHandlerTests.cs::Handle_WhenFirstCvUploaded_ShouldSetAsMain` | Chưa có CV | `IsDefault = true` | [BR-02] | ✅ |
| `CV-UT-010` | `UploadCv_CvThuHai_KhongDatMacDinh` | Đã có 1 CV mặc định | CV mới `IsDefault = false`, CV cũ vẫn mặc định | [BR-02] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_CvThuHai_KhongDatMacDinh` |
| `CV-UT-011` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_UngVienMoiKhongCoUsername_TaoHoSoTenMacDinhVaLuuNoiDungFile` | Chưa có `Candidate`, `Username = null` | Tạo Candidate FullName "Ứng viên"; nội dung file trên đĩa đúng bằng stream | — | ✅ |
| `CV-UT-012` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_UngVienMoiCoUsername_DungUsernameLamHoTen` | Chưa có Candidate, có Username | FullName = Username | — | ✅ |
| `CV-UT-013` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_XacDinhLoaiCv_TheoKieuHoacTieuDe` | [Theory] (title thường, BUILDER)→BUILDER; ("…cv builder", UPLOAD)→BUILDER; (thường, UPLOAD)→UPLOAD | `CvType` đúng | — | ✅ |
| `CV-UT-014` | `HR.UnitTests/Cvs/UploadCvFolderCoverageTests.cs::UploadCv_ThuMucUploadChuaTonTai_TuTaoThuMucVaLuuFile` | Thư mục `wwwroot/uploads/cvs` chưa tồn tại | Tự tạo thư mục và lưu file | — | ✅ |
| `CV-UT-015` | `UploadCv_TenFileGocChuaDuongDan_LuuTenNgauNhien` | `FileName = "../../evil.pdf"` (nội dung PDF hợp lệ) | File lưu đúng trong thư mục uploads với tên `<guid>.pdf`; không tạo file ngoài thư mục | [BR-01] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UploadCv_TenFileGocChuaDuongDan_LuuTenNgauNhien` |

### 3.2 `UploadCvValidator`

**File**: `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvValidatorTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-016` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvValidatorTests.cs::Validate_WhenTitleIsEmpty_ShouldHaveValidationError` | `CvTitle = ""` | Lỗi trên `CvTitle` | — | ✅ |
| `CV-UT-017` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvValidatorTests.cs::Validate_WhenTitleExceeds100Chars_ShouldHaveValidationError` | `CvTitle` 101 ký tự | Lỗi trên `CvTitle` | — | ✅ |
| `CV-UT-018` | `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvValidatorTests.cs::Validate_WhenFileContentIsNull_ShouldHaveValidationError` | `FileContent = null` | Lỗi trên `FileContent` | — | ✅ |
| `CV-UT-019` | `Validate_TenTepRong_BaoLoi` | `FileName = ""` | Lỗi trên `FileName` | — | ✅ `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvValidatorTests.cs::Validate_TenTepRong_BaoLoi` |
| `CV-UT-020` | `Validate_TieuDeDung100KyTuVaDuLieuHopLe_KhongCoLoi` | Title 100 ký tự (biên), stream, FileName hợp lệ | Không lỗi | — | ✅ `HR.UnitTests/Cvs/Commands/UploadCv/UploadCvValidatorTests.cs::Validate_TieuDeDung100KyTuVaDuLieuHopLe_KhongCoLoi` |

### 3.3 `PdfFileValidator`

**File đề xuất**: `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs`   **Phụ thuộc**: không (static, dùng `MemoryStream` + stream tự viết đọc từng phần / không seek được)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-021` | `IsPdfAsync_DuoiKhongPhaiPdf_TraFalse` | [Theory] `"cv.docx"`, `"cv"`, `""`, `"   "`, `"cv.pdf.exe"`; nội dung `%PDF-1.7` | `false` (không đọc stream) | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_DuoiKhongPhaiPdf_TraFalse` |
| `CV-UT-022` | `IsPdfAsync_DuoiPdfVietHoa_ChapNhan` | `"CV.PDF"`, nội dung `%PDF-1.7` | `true` | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_DuoiPdfVietHoa_ChapNhan` |
| `CV-UT-023` | `IsPdfAsync_TienToHopLe_ChapNhan` | [Theory] tiền tố BOM `EF BB BF`, `"\r\n"`, `"  \t"`, `"%comment\n"` rồi `%PDF-` | `true` | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_TienToHopLe_ChapNhan` |
| `CV-UT-024` | `IsPdfAsync_TienToHtmlSvgXml_TraFalse` | [Theory] `"<html>%PDF-"`, `"<svg>%PDF-"`, `"<?xml?>%PDF-"` | `false` | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_TienToHtmlSvgXml_TraFalse` |
| `CV-UT-025` | `IsPdfAsync_NoiDungNganHonMagic_TraFalse` | [Theory] nội dung rỗng, `"%PD"` | `false` | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_NoiDungNganHonMagic_TraFalse` |
| `CV-UT-026` | `IsPdfAsync_MagicNamSau1024Byte_TraFalse` | 1024 byte khoảng trắng rồi `%PDF-` | `false` | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_MagicNamSau1024Byte_TraFalse` |
| `CV-UT-027` | `IsPdfAsync_StreamTraVeTungPhan_VanDocDu1024Byte` | Stream mỗi lần `ReadAsync` chỉ trả 3 byte; `%PDF-` ở vị trí 10 | `true` | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_StreamTraVeTungPhan_VanDocDu1024Byte` |
| `CV-UT-028` | `IsPdfAsync_StreamSeekDuoc_KhoiPhucViTriBanDau` | `MemoryStream` Position = 0 | Sau khi gọi `Position == 0` (để handler copy đủ file) | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_StreamSeekDuoc_KhoiPhucViTriBanDau` |
| `CV-UT-029` | `IsPdfAsync_StreamKhongSeekDuoc_KhongNemLoi` | Stream `CanSeek = false` chứa PDF hợp lệ | `true`, không exception | [BR-01] | ✅ `HR.UnitTests/Common/Helpers/PdfFileValidatorTests.cs::IsPdfAsync_StreamKhongSeekDuoc_KhongNemLoi` |

### 3.4 `DeleteCvHandler`

**File**: `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-030` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` `UNAUTHORIZED` | — | ✅ |
| `CV-UT-031` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_CvKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` `CV_NOT_FOUND` | — | ✅ |
| `CV-UT-032` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_CvCuaUngVienKhac_NemForbiddenVaKhongXoa` | Ứng viên A xoá CV của B | `ForbiddenException` `CV_FORBIDDEN_DELETE`; CV của B còn | [BR-05] | ✅ |
| `CV-UT-033` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_ChuSoHuu_XoaMemCv` | Chủ sở hữu xoá | Trả `true`; `DeletedAt` ≠ null, `DeletedBy` = userId; biến khỏi truy vấn thường | [BR-05] | ✅ |
| `CV-UT-034` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_Admin_XoaDuocCvCuaUngVienBatKy` | `IsAdmin = true` | Xoá mềm thành công | [BR-05] | ✅ |
| `CV-UT-035` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_DangDungChoHoSoDangXuLy_NemBadRequest` | [Theory] đơn APPLIED, INTERVIEW dùng CV | `BadRequestException` `CV_IN_USE`; CV không bị xoá | [BR-05] | ✅ |
| `CV-UT-036` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_HoSoDaKetThuc_VanXoaDuoc` | [Theory] đơn HIRED, REJECTED, WITHDRAWN | Xoá mềm thành công | [BR-05] | ✅ |
| `CV-UT-037` | `DeleteCv_CvDaXoaMem_NemNotFound` | CV đã có `DeletedAt` | `NotFoundException` `CV_NOT_FOUND` | [BR-05] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::DeleteCv_CvDaXoaMem_NemNotFound` |

### 3.5 `SetDefaultCvHandler`

**File**: `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-038` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::SetDefaultCv_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` `UNAUTHORIZED` | — | ✅ |
| `CV-UT-039` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::SetDefaultCv_CvKhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` `CV_NOT_FOUND` | — | ✅ |
| `CV-UT-040` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::SetDefaultCv_CvCuaUngVienKhac_NemForbiddenVaKhongDoiMacDinh` | A đặt mặc định CV của B | `ForbiddenException` `CV_FORBIDDEN_UPDATE`; cờ mặc định không đổi | [BR-06] | ✅ |
| `CV-UT-041` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::SetDefaultCv_ChuSoHuu_ChiMotCvMacDinhVaKhongAnhHuongUngVienKhac` | A có 3 CV, chọn CV thứ 2 | Đúng 1 CV mặc định của A; CV mặc định của B giữ nguyên | [BR-02][BR-06] | ✅ |
| `CV-UT-042` | `SetDefaultCv_Admin_NemForbidden` | Admin đặt mặc định CV của ứng viên | `ForbiddenException` `CV_FORBIDDEN_UPDATE` | [BR-06] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::SetDefaultCv_Admin_NemForbidden` |

### 3.6 `UpdateProfileHandler` + `UpdateProfileValidator`

**File**: `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-043` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfile_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` `UNAUTHORIZED` | — | ✅ |
| `CV-UT-044` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfile_ChuaCoHoSo_TaoUngVienMoiVoiKyNang` | [Theory] Username `"nguyenvana"` / null; Skills `" java , Docker,, "` | Tạo Candidate Id = 7, FullName = Username / "Ứng viên mới"; Objective, Visibility đúng; "Java" dùng lại (khớp không phân biệt hoa thường), "Docker" tạo mới Category "General" | [BR-07] | ✅ |
| `CV-UT-045` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfile_DaCoHoSo_ThayTheKyNangVaKhongDungHoSoNguoiKhac` | A có Java, PHP; B có PHP; A cập nhật "Java" | A chỉ còn Java; B giữ PHP; Objective/Visibility cập nhật | [BR-07] | ✅ |
| `CV-UT-046` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfile_KhongCoKyNang_XoaHetKyNangCu` | [Theory] Skills null, `"  "` | Xoá hết liên kết kỹ năng; danh mục `Skills` không bị xoá | [BR-07] | ✅ |
| `CV-UT-047` | `UpdateProfile_KyNangTrungTenKhacHoaThuong_KhuTrungKhongLoi` | Danh mục có "Java"; Skills `"Java, java"` | Không exception; A có đúng 1 liên kết tới "Java" | [BR-07] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfile_KyNangTrungTenKhacHoaThuong_KhuTrungKhongLoi` |
| `CV-UT-048` | `UpdateProfile_KyNangMoiLapLai_TaoMotSkillVaMotLienKet` | Danh mục chưa có "Docker"; Skills `"Docker, DOCKER, docker"` | Không exception; tạo đúng 1 Skill "Docker" và 1 liên kết | [BR-07] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfile_KyNangMoiLapLai_TaoMotSkillVaMotLienKet` |
| `CV-UT-049` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfileValidator_DuLieuHopLe_KhongCoLoi` | Dữ liệu hợp lệ | Không lỗi | [BR-07] | ✅ |
| `CV-UT-050` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfileValidator_TrangThaiKhongHopLe_BaoLoi` | [Theory] `""`, `"public"`, `"HIDDEN"` | Lỗi trên `VisibilityStatus` | [BR-07] | ✅ |
| `CV-UT-051` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfileValidator_VuotDoDai_BaoLoi` | Skills 501, ExperienceSummary 4001 ký tự | 2 lỗi với đúng message | [BR-07] | ✅ |
| `CV-UT-052` | `UpdateProfileValidator_DungGioiHan_HopLe` | Skills 500, ExperienceSummary 4000 ký tự (biên) | Không lỗi | [BR-07] | ✅ `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::UpdateProfileValidator_DungGioiHan_HopLe` |

### 3.7 `GetCandidateCvsHandler`

**File**: `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-053` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetCandidateCvs_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` `UNAUTHORIZED` | — | ✅ |
| `CV-UT-054` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetCandidateCvs_ChuaCoHoSoUngVien_TraVeRong` | User chưa có Candidate | Danh sách rỗng | [BR-11] | ✅ |
| `CV-UT-055` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetCandidateCvs_CoNhieuCv_ChiTraCvCuaMinhMacDinhTruocRoiMoiNhat` | A có 3 CV, B có CV | Chỉ CV của A; mặc định đứng đầu, còn lại `CreatedAt` giảm dần; ánh xạ DTO đủ trường | [BR-11] | ✅ |
| `CV-UT-056` | `GetCandidateCvs_CvDaXoaMem_KhongTraVe` | 1 CV đã xoá mềm | Không có trong kết quả | [BR-05][BR-11] | ✅ `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetCandidateCvs_CvDaXoaMem_KhongTraVe` |

### 3.8 `GetMyCandidateProfileHandler`

**File**: `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-057` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetMyCandidateProfile_ChuaDangNhap_TraVeNull` | [Theory] `UserId` 0, -5 | `null` | — | ✅ |
| `CV-UT-058` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetMyCandidateProfile_UserKhongTonTai_TraVeNull` | User không tồn tại | `null` | — | ✅ |
| `CV-UT-059` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetMyCandidateProfile_ChuaCoHoSoUngVien_TraVeHoSoTrongTuTaiKhoan` | [Theory] User.FullName "Trần B" / null | Hồ sơ trống, FullName từ tài khoản / "Ứng viên", Visibility "PRIVATE", kỹ năng rỗng | [BR-11] | ✅ |
| `CV-UT-060` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetMyCandidateProfile_CoHoSo_TraVeThongTinVaKyNangKhongTrung` | Có Candidate, kỹ năng | Thông tin đúng, danh sách kỹ năng không trùng | [BR-11] | ✅ |
| `CV-UT-061` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::GetMyCandidateProfile_HoSoKhongCoTenVaAnh_LayTuTaiKhoan` | [Theory] Candidate.FullName rỗng, AvatarUrl null | FullName/Avatar lấy từ User (hoặc "Ứng viên") | [BR-11] | ✅ |

### 3.9 `SearchCandidatesHandler`

**File**: `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs`, `HR.UnitTests/Cvs/Queries/SearchCandidates/SearchCandidatesHandlerTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-062` | `HR.UnitTests/Cvs/Queries/SearchCandidates/SearchCandidatesHandlerTests.cs::Handle_ShouldOnlyReturnPublicCandidates` | Có ứng viên PUBLIC và PRIVATE | Chỉ PUBLIC | [BR-03] | ✅ |
| `CV-UT-063` | `HR.UnitTests/Cvs/Queries/SearchCandidates/SearchCandidatesHandlerTests.cs::Handle_ShouldHideContactUntilCompanyUnlocksCandidate` | NTD chưa mở khoá → mở khoá | Trước: email/SĐT/CV null, `Unlocked = false`; sau: hiện | [BR-03] | ✅ |
| `CV-UT-064` | `HR.UnitTests/Cvs/Queries/SearchCandidates/SearchCandidatesHandlerTests.cs::Handle_WhenFilteringBySkillAndLocation_ShouldReturnMatchingCandidates` | Lọc kỹ năng + địa điểm | Đúng ứng viên khớp | [BR-10] | ✅ |
| `CV-UT-065` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_TuKhoa_TimTrongTenMucTieuKinhNghiemKyNangVaViTri` | Từ khoá khớp từng trường khác nhau | Trả đủ ứng viên khớp ở mọi trường | [BR-10] | ✅ |
| `CV-UT-066` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_NhieuKyNang_PhaiCoDuTatCa` | `Skill = "java, sql"` | Chỉ ứng viên có cả 2 | [BR-10] | ✅ |
| `CV-UT-067` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_DiaDiemTheoMaHoacTen_KhopMoiTenGoiCuaTinh` | [Theory] `hanoi`, `HN`, `ha-noi`, `Hà Nội` | Khớp ứng viên ở Hà Nội | [BR-10] | ✅ |
| `CV-UT-068` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_KhoaCuHcm_KhopHoChiMinh` | [Theory] `hcm`, `tphcm` | Khớp TP. Hồ Chí Minh | [BR-10] | ✅ |
| `CV-UT-069` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_KhoaCuCacThanhPhoKhac_KhopDungTinh` | [Theory] danang/dn, haiphong/hp, cantho/ct | Khớp đúng tỉnh | [BR-10] | ✅ |
| `CV-UT-070` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_DiaDiemKhongNhanDien_SoKhopNguyenVan` | Địa điểm lạ | So khớp nguyên văn | [BR-10] | ✅ |
| `CV-UT-071` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_LocSoNamKinhNghiem_TinhTuMocThoiGianVaPhanTrang` | Min/Max năm + phân trang | Tính năm từ mốc, tổng số theo kết quả lọc | [BR-10] | ✅ |
| `CV-UT-072` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_KhongCoMocKinhNghiem_UocLuongTuTomTat` | [Theory] "1 năm"→1 … "5+"→5, "Senior"/"LEAD"→5, "mới ra trường"→0 | `TotalYears` đúng | [BR-10] | ✅ |
| `CV-UT-073` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_LocTheoCapBac_DungKhoangSoNam` | [Theory] Junior, fresher, Mid-level, Senior, Lead, Manager, Intern | Đúng khoảng năm; Intern không lọc | [BR-10] | ✅ |
| `CV-UT-074` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_NgoaiKhoangMinMax_BiLoai` | Ứng viên ngoài [Min, Max] | Bị loại | [BR-10] | ✅ |
| `CV-UT-075` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_Admin_ThayLienHeVaAnhXaKinhNghiemMoiNhatCvMacDinhKyNang` | Admin | Thấy liên hệ; vị trí/công ty mới nhất; CV mặc định; gộp kỹ năng bảng + cột `Skills` không trùng | [BR-03] | ✅ |
| `CV-UT-076` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_KhongPhaiNhaTuyenDung_AnLienHeVaCv` | User không thuộc công ty | Ẩn email/SĐT/CV | [BR-03] | ✅ |
| `CV-UT-077` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_NtdCongTy_ChiThayLienHeUngVienDaMoKhoaHoacDaUngTuyenVaoCongTyMinh` | Ứng viên đã mở khoá / đã ứng tuyển công ty mình / công ty khác mở khoá | Chỉ 2 trường hợp đầu hiện liên hệ | [BR-03] | ✅ |
| `CV-UT-078` | `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_ThamSoPhanTrangNgoaiKhoang_DuocChuanHoa` | [Theory] (0,0)→(1,1); (-1,1000)→(1,100) | `Meta` được kẹp | [BR-10] | ✅ |
| `CV-UT-079` | `SearchCandidates_TrangVuotTongSo_TraVeRongGiuTongSo` | 3 ứng viên, `Page = 5` | `Items` rỗng, `Total = 3` | [BR-10] | ✅ `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_TrangVuotTongSo_TraVeRongGiuTongSo` |
| `CV-UT-080` | `SearchCandidates_UngVienDaXoaMem_KhongTraVe` | Ứng viên PUBLIC đã xoá mềm | Không có trong kết quả | [BR-03] | ✅ `HR.UnitTests/Cvs/CvQueriesCoverageTests.cs::SearchCandidates_UngVienDaXoaMem_KhongTraVe` |

### 3.10 `UnlockCandidateContactCommandHandler`

**File**: `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs`; ca mới đề xuất `HR.UnitTests/Cvs/UnlockCandidateContactTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-081` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::UnlockContact_ShouldChargeOnce_AndBeFreeWhenRepeated` | NTD mở khoá cùng ứng viên 2 lần | Lần 1 `ChargedThisTime = true`, có email; lần 2 `false`; chỉ 1 bản ghi unlock | [BR-08] | ✅ |
| `CV-UT-082` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::UnlockContact_WhenMonthlyQuotaUsed_ShouldThrow` | Đã dùng hết `MaxCvViews` gói FREE | `ForbiddenException` `PLAN_CV_VIEW_LIMIT_REACHED` | [BR-08] | ✅ |
| `CV-UT-083` | `HR.UnitTests/Subscriptions/PlanLimitsAndWithdrawTests.cs::UnlockContact_WhenCandidatePrivate_ShouldNotBeFound` | Ứng viên PRIVATE | `NotFoundException` | [BR-08] | ✅ |
| `CV-UT-084` | `UnlockContact_UngVienKhongTonTai_NemNotFound` | CandidateId không tồn tại | `NotFoundException` `CANDIDATE_NOT_FOUND` | [BR-08] | ✅ `HR.UnitTests/Cvs/UnlockCandidateContactTests.cs::UnlockContact_UngVienKhongTonTai_NemNotFound` |
| `CV-UT-085` | `UnlockContact_NtdChuaLienKetCongTy_NemCompanyRequired` | User không có Employer/CompanyId | `ForbiddenException` `COMPANY_REQUIRED` | [BR-08] | ✅ `HR.UnitTests/Cvs/UnlockCandidateContactTests.cs::UnlockContact_NtdChuaLienKetCongTy_NemCompanyRequired` |
| `CV-UT-086` | `UnlockContact_UngVienDaUngTuyenVaoCongTy_KhongTruLuotKeCaKhiHetLuot` | Hết lượt tháng; ứng viên đã ứng tuyển tin của công ty | Trả liên hệ, `ChargedThisTime = false`, không thêm bản ghi | [BR-08] | ✅ `HR.UnitTests/Cvs/UnlockCandidateContactTests.cs::UnlockContact_UngVienDaUngTuyenVaoCongTy_KhongTruLuotKeCaKhiHetLuot` |
| `CV-UT-087` | `UnlockContact_Admin_KhongGioiHanVaKhongGhiNhanLuot` | `IsAdmin = true` | `ChargedThisTime = false`, `UsedThisMonth = 0`, `MonthlyLimit = int.MaxValue`, không thêm bản ghi | [BR-08] | ✅ `HR.UnitTests/Cvs/UnlockCandidateContactTests.cs::UnlockContact_Admin_KhongGioiHanVaKhongGhiNhanLuot` |
| `CV-UT-088` | `UnlockContact_KhongCoCvMacDinhVaPhoneNumberRong_LayCvMoiNhatVaPhone` | Ứng viên có 2 CV không mặc định; `PhoneNumber = null`, `Phone = "09…"` | `DefaultCvUrl/Title` = CV Id lớn nhất; `PhoneNumber` = `Phone`; `UsedThisMonth`, `MonthlyLimit` đúng gói | [BR-08] | ✅ `HR.UnitTests/Cvs/UnlockCandidateContactTests.cs::UnlockContact_KhongCoCvMacDinhVaPhoneNumberRong_LayCvMoiNhatVaPhone` |
| `CV-UT-089` | `UnlockContact_LuotThangTruoc_KhongTinhVaoThangNay` | Hết lượt nhưng tất cả `UnlockedAt` ở tháng trước | Mở khoá thành công, `UsedThisMonth = 1` | [BR-08] | ✅ `HR.UnitTests/Cvs/UnlockCandidateContactTests.cs::UnlockContact_LuotThangTruoc_KhongTinhVaoThangNay` |

### 3.11 `InviteCandidateToJobCommandHandler`

**File**: `HR.UnitTests/Cvs/Commands/InviteCandidateToJob/InviteCandidateToJobHandlerTests.cs`, `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `IEmailService`, `INotificationSender`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-090` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::InviteCandidate_ChuaDangNhap_NemUnauthorized` | [Theory] `UserId` 0, -1 | `UnauthorizedAccessException` (→ HTTP 401 `UNAUTHORIZED`) | [BR-09] | ✅ |
| `CV-UT-091` | `HR.UnitTests/Cvs/Commands/InviteCandidateToJob/InviteCandidateToJobHandlerTests.cs::Handle_WhenCandidateNotFound_ShouldThrowNotFoundException` | CandidateId 999 | `NotFoundException` `CANDIDATE_NOT_FOUND` | [BR-09] | ✅ |
| `CV-UT-092` | `HR.UnitTests/Cvs/Commands/InviteCandidateToJob/InviteCandidateToJobHandlerTests.cs::Handle_WhenCandidateIsPrivate_ShouldThrowBadRequestException` | Ứng viên PRIVATE | `BadRequestException` `CANDIDATE_PRIVATE` | [BR-09] | ✅ |
| `CV-UT-093` | `HR.UnitTests/Cvs/Commands/InviteCandidateToJob/InviteCandidateToJobHandlerTests.cs::Handle_WhenJobNotFound_ShouldThrowNotFoundException` | JobId 999 | `NotFoundException` `JOB_NOT_FOUND` | [BR-09] | ✅ |
| `CV-UT-094` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::InviteCandidate_NtdCongTyKhacMoiVaoTin_NemNotFoundVaKhongGuiGi` | NTD công ty B mời vào tin công ty A | `NotFoundException` `JOB_NOT_FOUND`; không gửi thông báo/email, không tạo hội thoại | [BR-09] | ✅ |
| `CV-UT-095` | `HR.UnitTests/Cvs/Commands/InviteCandidateToJob/InviteCandidateToJobHandlerTests.cs::Handle_WhenValid_ShouldSendNotificationAndReturnTrue` | Hợp lệ, lời nhắn tuỳ chỉnh | Trả `true`; `SendNotificationAsync` 1 lần loại `JOB_INVITATION` link `/jobs/{id}`; tạo hội thoại + tin nhắn | [BR-09] | ✅ |
| `CV-UT-096` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::InviteCandidate_DaCoHoiThoai_TaiSuDungVaTangSoChuaDoc` | Đã có hội thoại; lời nhắn có khoảng trắng đầu/cuối | Tái sử dụng hội thoại, `CandidateUnreadCount` +1, nội dung đã trim | [BR-09] | ✅ |
| `CV-UT-097` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::InviteCandidate_AdminKhongCoTaiKhoanUser_DungTenMacDinhVaLoiMoiMacDinh` | Người gửi không có User; không lời nhắn | Tên "Nhà tuyển dụng"; lời mời mặc định chứa tên công ty và tiêu đề tin | [BR-09] | ✅ |
| `CV-UT-098` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::InviteCandidate_KhongCoHoTenNaoVaKhongCoEmail_DungTenUngVienMacDinhVaKhongGuiEmail` | Ứng viên không họ tên, không email | Tên "Ứng viên"; không gọi `SendJobInvitationEmailAsync` | [BR-09] | ✅ |
| `CV-UT-099` | `HR.UnitTests/Cvs/CvCommandsCoverageTests.cs::InviteCandidate_GuiEmailLoi_KhongLamHongLoiMoi` | `IEmailService` ném exception | Vẫn trả `true`, hội thoại/tin nhắn được lưu | [BR-09] | ✅ |

### 3.12 Cờ tệp CV đã mất (`LocalStorageService.FileExists`, `FileMissing` / `DefaultCvFileMissing`)

**File**: `HR.UnitTests/Cvs/CvFileMissingTests.cs`   **Phụ thuộc mock**: `IWebHostEnvironment` (wwwroot tạm), `IStorageService`, `ICurrentUserService`

Tệp CV có bản ghi trong DB nhưng không còn trên máy chủ: API báo cờ để giao diện hiện "Tệp CV không còn trên máy chủ" thay vì mở link 404.

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `CV-UT-100` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::FileExists_TepConTrenMayChu_TraVeTrue` | Tệp `/uploads/cvs/abc.pdf` có trong wwwroot | `true` | [BR-11] | ✅ |
| `CV-UT-101` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::FileExists_TepDaMat_TraVeFalse` | DB còn đường dẫn nhưng tệp đã mất (dựng lại container trước khi có volume uploads) | `false` | [BR-11] | ✅ |
| `CV-UT-102` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::FileExists_DuongDanRong_TraVeFalse` | [Theory] `null`, `""`, `"   "` | `false` | [BR-11] | ✅ |
| `CV-UT-103` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::FileExists_UrlNgoai_KhongKiemDuocNenCoiLaCon` | [Theory] URL `http://`, `https://` | `true` (không kiểm được tệp ngoài) | [BR-11] | ✅ |
| `CV-UT-104` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::FileExists_DuongDanThoatRaNgoaiWwwroot_TraVeFalse` | `/../secret.txt`, `/uploads/../../secret.txt` (tệp có thật ngoài wwwroot) | `false` (chặn path traversal) | [BR-11] | ✅ |
| `CV-UT-105` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::IsFileMissing_ChiDungKhiCoDuongDanMaTepKhongCon` | Tệp còn / tệp mất / `null` / rỗng | Chỉ `true` khi có đường dẫn mà tệp không còn | [BR-11] | ✅ |
| `CV-UT-106` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::SearchCandidates_CvMacDinhMatTep_BaoDefaultCvFileMissing` | Admin tìm kiếm, CV mặc định mất tệp | `DefaultCvUrl` giữ nguyên, `DefaultCvFileMissing = true` | [BR-11] | ✅ |
| `CV-UT-107` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::SearchCandidates_CvMacDinhConTep_KhongBaoMat` | CV mặc định còn tệp | `DefaultCvFileMissing = false` | [BR-11] | ✅ |
| `CV-UT-108` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::SearchCandidates_ChuaMoKhoa_KhongLoDuongDanVaKhongKiemTep` | NTD chưa mở khoá | `DefaultCvUrl = null`, cờ `false`, không gọi `FileExists` | [BR-11] | ✅ |
| `CV-UT-109` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::UnlockContact_CvMacDinhMatTep_BaoDefaultCvFileMissing` | Mở khoá ứng viên có CV mặc định mất tệp | `DefaultCvFileMissing = true` | [BR-11] | ✅ |
| `CV-UT-110` | `HR.UnitTests/Cvs/CvFileMissingTests.cs::GetCandidateCvs_DanhDauDungCvMatTep` | 3 CV: còn tệp / mất tệp / không có tệp | `FileMissing` lần lượt `false` / `true` / `false` | [BR-11] | ✅ |

---

## 4. Integration Tests (Backend)

**Setup**: `WebApplicationFactory` + Testcontainers MySQL (`backend/tests/HR.IntegrationTests/Cvs/CandidatesControllerIntegrationTests.cs`), `ResetDatabaseAsync` mỗi test, `CreateClientForUserAsync(userId)` / `CreateAnonymousClient()`. Upload dùng `MultipartFormDataContent` (`cvTitle`, `file`, `cvType`); dọn thư mục `wwwroot/uploads/cvs` sau test. Lỗi trả `ApiResponse` với `error.code`.

### 4.1 `GET /api/v1/candidates/profile` — permission `cv:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `CV-IT-001` | Ứng viên xem hồ sơ | Ứng viên có kỹ năng | `200`, `data.skills` đúng, `visibilityStatus` đúng | [BR-11] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetProfile_UngVien_Tra200` |
| `CV-IT-002` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetProfile_ChuaDangNhap_Tra401` |
| `CV-IT-003` | NTD (không có `cv:manage`) | NTD gọi | `403` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetProfile_Ntd_Tra403` |

### 4.2 `PUT /api/v1/candidates/profile` — permission `cv:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-004` | Cập nhật hợp lệ | `{skills:"C#, SQL", experienceSummary:"3 năm", visibilityStatus:"PUBLIC"}` | `200`, `data = true`; DB `candidates.objective`, `candidate_skills` đúng | [BR-07] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PutProfile_HopLe_Tra200VaLuuKyNang` |
| `CV-IT-005` | Validation | `visibilityStatus = "HIDDEN"` | `400`, `VALIDATION_FAILED`, field `VisibilityStatus` | [BR-07] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PutProfile_TrangThaiKhongHopLe_Tra400` |
| `CV-IT-006` | Kỹ năng trùng tên | `skills = "Java, java"` | `200`, 1 liên kết kỹ năng (không 500) | [BR-07] | ✅ `HR.IntegrationTests/Cvs/CandidatesControllerIntegrationTests.cs::UpdateProfile_KyNangTrungTenKhacHoaThuong_TraVe200VaMotLienKet` |
| `CV-IT-007` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PutProfile_ChuaDangNhap_Tra401` |

### 4.3 `POST /api/v1/candidates/cvs` — permission `cv:manage` (multipart)

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-008` | Tải CV đầu tiên | PDF hợp lệ 50KB | `201`, `data.isDefault = true`, `fileUrl` bắt đầu `/uploads/cvs/`; DB có bản ghi; file tồn tại | [BR-01][BR-02] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostCv_PdfHopLe_Tra201VaMacDinh` |
| `CV-IT-009` | Không gửi file / file rỗng | Thiếu phần `file` hoặc 0 byte | `400`, `CV_INVALID_FILE` | [BR-01] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostCv_FileRong_Tra400` |
| `CV-IT-010` | File không phải PDF | `cv.docx` hoặc HTML đổi đuôi `.pdf` | `400`, `CV_INVALID_FORMAT` | [BR-01] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostCv_KhongPhaiPdf_Tra400` |
| `CV-IT-011` | Quá 5MB | PDF 6MB | `400`, `CV_FILE_TOO_LARGE` (hoặc 413 nếu giới hạn request body của Kestrel thấp hơn — xem mục 9) | [BR-01] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostCv_Qua5MB_Tra400` |
| `CV-IT-012` | Đã có 5 CV | Seed 5 CV | `400`, `CV_LIMIT_EXCEEDED` | [BR-02] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostCv_DaCo5Cv_Tra400` |
| `CV-IT-013` | Thiếu tiêu đề | `cvTitle = ""` | `400`, `VALIDATION_FAILED` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostCv_ThieuTieuDe_Tra400` |
| `CV-IT-014` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostCv_ChuaDangNhap_Tra401` |

### 4.4 `GET /api/v1/candidates/cvs` — permission `cv:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-015` | Danh sách CV | Ứng viên có 3 CV (1 mặc định, 1 đã xoá) | `200`, 2 CV, mặc định đầu tiên | [BR-11] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetCvs_UngVien_Tra200MacDinhTruoc` |
| `CV-IT-016` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetCvs_ChuaDangNhap_Tra401` |
| `CV-IT-017` | NTD | NTD gọi | `403` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetCvs_Ntd_Tra403` |

### 4.5 `PATCH /api/v1/candidates/cvs/{id}/main` — permission `cv:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-018` | Đặt CV mặc định | Ứng viên có 2 CV | `200`; DB chỉ CV được chọn `is_default = 1` — `HR.IntegrationTests/Cvs/CandidatesControllerIntegrationTests.cs::PatchSetDefaultCv_WhenValidCandidate_ShouldToggleMainCv` | [BR-02][BR-06] | ✅ |
| `CV-IT-019` | CV của người khác | A đặt CV của B | `403` — `HR.IntegrationTests/Cvs/CandidatesControllerIntegrationTests.cs::PatchSetDefaultCv_WhenCvBelongsToAnotherCandidate_ShouldReturn403Forbidden` | [BR-06] | ✅ |
| `CV-IT-020` | Không tồn tại | id 99999 | `404`, `CV_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PatchSetDefaultCv_KhongTonTai_Tra404` |
| `CV-IT-021` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PatchSetDefaultCv_ChuaDangNhap_Tra401` |

### 4.6 `DELETE /api/v1/candidates/cvs/{id}` — permission `cv:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-022` | Xoá CV của mình | CV không gắn đơn đang xử lý | `200`, `data = true`; DB `deleted_at` ≠ null, `deleted_by` = user | [BR-05] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::DeleteCv_ChuSoHuu_Tra200XoaMem` |
| `CV-IT-023` | CV của người khác | A xoá CV của B | `403`, `FORBIDDEN` (middleware gộp mọi ForbiddenException; handler ném `CV_FORBIDDEN_DELETE`) | [BR-05] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::DeleteCv_CvNguoiKhac_Tra403` |
| `CV-IT-024` | CV đang dùng | CV gắn đơn APPLIED | `400`, `CV_IN_USE` | [BR-05] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::DeleteCv_DangDungChoDon_Tra400` |
| `CV-IT-025` | Không tồn tại | id 99999 | `404`, `CV_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::DeleteCv_KhongTonTai_Tra404` |
| `CV-IT-026` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::DeleteCv_ChuaDangNhap_Tra401` |

### 4.7 `GET /api/v1/candidates` (tìm kiếm) — permission `cv:search`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-027` | NTD tìm kiếm | 1 PUBLIC, 1 PRIVATE; `?search=Candidate` | `200`, chỉ PUBLIC, `meta.total = 1` — `HR.IntegrationTests/Cvs/CandidatesControllerIntegrationTests.cs::GetCandidates_WhenSearchAsEmployer_ShouldOnlyReturnPublicCandidates` | [BR-03] | ✅ |
| `CV-IT-028` | Ứng viên gọi | Ứng viên (không có `cv:search`) | `403` — `HR.IntegrationTests/Cvs/CandidatesControllerIntegrationTests.cs::GetCandidates_WhenSearchAsCandidate_ShouldReturn403Forbidden` | — | ✅ |
| `CV-IT-029` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetCandidates_ChuaDangNhap_Tra401` |
| `CV-IT-030` | Ẩn liên hệ khi chưa mở khoá | NTD chưa mở khoá ứng viên | `200`, `email`, `phoneNumber`, `defaultCvUrl` = null, `unlocked = false` | [BR-03] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetCandidates_ChuaMoKhoa_AnLienHe` |
| `CV-IT-031` | Lọc địa điểm/kỹ năng trên MySQL | `?skill=java&location=ha-noi` | `200`, đúng ứng viên (collation không dấu) | [BR-10] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::GetCandidates_LocKyNangVaDiaDiem_TraDungUngVien` |

### 4.8 `POST /api/v1/candidates/{id}/invite-job` — permission `cv:search`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-032` | Mời hợp lệ | NTD công ty A, tin công ty A, ứng viên PUBLIC | `200`, `data = true`; DB có `conversations` + `chat_messages`, `notifications` loại `JOB_INVITATION` | [BR-09] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostInvite_HopLe_Tra200TaoHoiThoai` |
| `CV-IT-033` | Ứng viên riêng tư | Ứng viên PRIVATE | `400`, `CANDIDATE_PRIVATE` | [BR-09] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostInvite_UngVienRiengTu_Tra400` |
| `CV-IT-034` | Tin công ty khác | NTD công ty B mời vào tin công ty A | `404`, `JOB_NOT_FOUND`; không tạo hội thoại | [BR-09] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostInvite_TinCongTyKhac_Tra404` |
| `CV-IT-035` | Ứng viên không tồn tại | id 99999 | `404`, `CANDIDATE_NOT_FOUND` | [BR-09] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostInvite_UngVienKhongTonTai_Tra404` |
| `CV-IT-036` | Ứng viên gọi | Ứng viên | `403` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostInvite_UngVien_Tra403` |

### 4.9 `POST /api/v1/candidates/{id}/unlock-contact` — permission `cv:search`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `CV-IT-037` | Mở khoá lần đầu | NTD gói FREE, ứng viên PUBLIC | `200`, `chargedThisTime = true`, `email` có giá trị; DB `candidate_contact_unlocks` +1 | [BR-08] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostUnlock_LanDau_Tra200VaTruLuot` |
| `CV-IT-038` | Hết lượt | Đã dùng hết `MaxCvViews` | `403`, `FORBIDDEN` (middleware gộp mọi ForbiddenException; handler ném `PLAN_CV_VIEW_LIMIT_REACHED`) | [BR-08] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostUnlock_HetLuot_Tra403` |
| `CV-IT-039` | Ứng viên riêng tư | PRIVATE | `404`, `CANDIDATE_NOT_FOUND` | [BR-08] | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostUnlock_UngVienRiengTu_Tra404` |
| `CV-IT-040` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Cvs/CandidatesEndpointsIntegrationTests.cs::PostUnlock_ChuaDangNhap_Tra401` |

---

## 5. Frontend Tests

### 5.1 `cvs.service.ts`

**File**: `frontend/src/app/core/services/cvs.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `CV-FE-001` | `getProfile()` | `getProfile_WhenCalled_ShouldCallApiGetAndReturnData` | `api.get('/candidates/profile')`, trả `res.data` | ✅ `frontend/src/app/core/services/cvs.service.spec.ts::getProfile_WhenCalled_ShouldCallApiGetAndReturnData` |
| `CV-FE-002` | `updateProfile(data)` | `app/core/services/cvs.service.spec.ts::updateProfile_WhenCalled_ShouldCallApiPutWithPayload` | `api.put('/candidates/profile', data)` | ✅ |
| `CV-FE-003` | `uploadCv(title, file, type)` | `app/core/services/cvs.service.spec.ts::uploadCv_WhenCalled_ShouldSendFormDataToApiPost` | `FormData` có `cvTitle`, `file`, `cvType`; header `multipart/form-data` | ✅ |
| `CV-FE-004` | `uploadCv(title, file)` | `uploadCv_KhongTruyenLoai_MacDinhUpload` | `cvType = 'UPLOAD'` | ✅ `frontend/src/app/core/services/cvs.service.spec.ts::uploadCv_KhongTruyenLoai_MacDinhUpload` |
| `CV-FE-005` | `getCvs()` | `app/core/services/cvs.service.spec.ts::getCvs_WhenCalled_ShouldCallApiGet` | `api.get('/candidates/cvs')` | ✅ |
| `CV-FE-006` | `setDefaultCv(id)` | `app/core/services/cvs.service.spec.ts::setDefaultCv_WhenCalled_ShouldCallApiPatchWithId` | `api.patch('/candidates/cvs/{id}/main')` | ✅ |
| `CV-FE-007` | `deleteCv(id)` | `app/core/services/cvs.service.spec.ts::deleteCv_WhenCalled_ShouldCallApiDeleteWithId` | `api.delete('/candidates/cvs/{id}')` | ✅ |
| `CV-FE-008` | `searchCandidates(params)` | `app/core/services/cvs.service.spec.ts::searchCandidates_WhenCalledWithParams_ShouldCallApiGetWithParams` | `api.get('/candidates', { params })` | ✅ |
| `CV-FE-009` | `inviteToJob(id, data)` | `inviteToJob_WhenCalled_ShouldPostToInviteJob` | `api.post('/candidates/{id}/invite-job', data)` | ✅ `frontend/src/app/core/services/cvs.service.spec.ts::inviteToJob_WhenCalled_ShouldPostToInviteJob` |
| `CV-FE-010` | `unlockContact(id)` | `unlockContact_WhenCalled_ShouldPostWithSkipSuccessToast` | `api.post('/candidates/{id}/unlock-contact', null, { headers: { 'X-Skip-Success-Toast': 'true' } })` | ✅ `frontend/src/app/core/services/cvs.service.spec.ts::unlockContact_WhenCalled_ShouldPostWithSkipSuccessToast` |
| `CV-FE-011` | `getOrCreateDirectChat(userId, jobId)` | `getOrCreateDirectChat_WhenCalled_ShouldPostCandidateAndJob` | `api.post('/messages/get-or-create-direct', { candidateUserId, jobId })` | ✅ `frontend/src/app/core/services/cvs.service.spec.ts::getOrCreateDirectChat_WhenCalled_ShouldPostCandidateAndJob` |
| `CV-FE-012` | Mọi method | `cvsService_WhenApiRejects_ShouldPropagateError` | Lỗi từ `api` được ném tiếp | ✅ `frontend/src/app/core/services/cvs.service.spec.ts::cvsService_WhenApiRejects_ShouldPropagateError` |

### 5.2 Hiển thị CV mất tệp

**File**: `frontend/src/app/features/applications/pages/ApplicationsPage.spec.tsx`

| ID | Test case | Kỳ vọng | TT |
|----|-----------|---------|----|
| `CV-FE-013` | `cvFileMissing=true: thay link tải bằng nút vô hiệu và báo tệp không còn` | Không có `<a href>` tới tệp, có nút `aria-disabled` "Tệp CV không còn trên máy chủ" | ✅ |
| `CV-FE-014` | `tệp còn: vẫn có link tải CV` | Có link tải CV, không có cảnh báo | ✅ |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (mục 7): `uv01@hr.test` (ứng viên PUBLIC, 2 CV), `uv02@hr.test` (ứng viên PRIVATE), `uv03@hr.test` (ứng viên mới, chưa có hồ sơ), `ntd.free@acme.test` (NTD công ty ACME gói FREE), `ntd.pro@beta.test` (NTD công ty BETA gói PRO), `admin@hr.test`. Mật khẩu chung `Test@123`. File mẫu: `cv-hop-le.pdf` (200KB), `cv-6mb.pdf`, `cv-gia.pdf` (HTML đổi đuôi), `cv.docx`.

### CV-E2E-01 Tải lên và quản lý CV [US CV, BR-01, BR-02]
- [ ] Đăng nhập `uv03@hr.test` → Quản lý CV → tải `cv-hop-le.pdf` tiêu đề "CV chính".
- [ ] Tải thêm 4 CV khác → thử tải CV thứ 6.
- [ ] Đặt CV thứ 3 làm mặc định; tải lại trang.
- [ ] Mở link xem CV.
- **Kỳ vọng**: CV đầu tiên tự động "Mặc định"; CV thứ 6 báo "Bạn đã đạt giới hạn tối đa 5 bản CV."; sau khi đặt, chỉ CV thứ 3 có nhãn mặc định và đứng đầu danh sách; file mở được.

### CV-E2E-02 Chặn file không hợp lệ [BR-01]
- [ ] Tải lần lượt `cv.docx`, `cv-gia.pdf`, `cv-6mb.pdf`.
- **Kỳ vọng**: 2 file đầu báo "Định dạng file không hợp lệ (Chỉ nhận PDF)"; file 6MB báo vượt 5MB; danh sách CV không đổi.

### CV-E2E-03 Xoá CV [BR-05]
- [ ] `uv01@hr.test` nộp đơn bằng CV A (đơn ở APPLIED) → thử xoá CV A.
- [ ] Xoá CV B (không gắn đơn).
- **Kỳ vọng**: xoá CV A báo "CV đang được dùng cho hồ sơ ứng tuyển đang xử lý…", CV A còn; CV B biến mất. NTD vẫn mở được CV A trong đơn ứng tuyển.

### CV-E2E-04 Cập nhật hồ sơ năng lực [BR-04, BR-07]
- [ ] `uv01@hr.test` → Hồ sơ → nhập kỹ năng "React, Node.js, react", tóm tắt kinh nghiệm, chọn PUBLIC → Lưu.
- [ ] NTD mở lại đơn ứng tuyển cũ của `uv01`.
- **Kỳ vọng**: lưu thành công; kỹ năng hiển thị "React, Node.js" (không trùng, không lỗi 500 — kiểm thử lại BUG-CV-01); đơn ứng tuyển cũ vẫn hiển thị thông tin tại thời điểm nộp.

### CV-E2E-05 Chế độ riêng tư [BR-03]
- [ ] `uv02@hr.test` đặt PRIVATE.
- [ ] `ntd.pro@beta.test` tìm theo tên `uv02`; gọi trực tiếp `POST /api/v1/candidates/{id}/unlock-contact` và `/invite-job`.
- **Kỳ vọng**: không xuất hiện trong kết quả; unlock → 404 `CANDIDATE_NOT_FOUND`; invite → 400 `CANDIDATE_PRIVATE`.

### CV-E2E-06 NTD tìm kiếm và mở khoá liên hệ [BR-03, BR-08, BR-10]
- [ ] `ntd.free@acme.test` → Tìm ứng viên: lọc kỹ năng "java, sql", địa điểm "hcm", cấp bậc "Junior".
- [ ] Kết quả ban đầu ẩn email/SĐT/CV.
- [ ] Bấm "Mở khoá" ứng viên `uv01` → hiển thị liên hệ, bộ đếm lượt tháng +1.
- [ ] Mở khoá lại `uv01` → không trừ thêm lượt.
- [ ] Mở khoá các ứng viên khác tới hết lượt gói FREE → lượt tiếp theo báo hết hạn mức và gợi ý nâng cấp.
- [ ] Ứng viên đã ứng tuyển vào tin của ACME → liên hệ hiển thị sẵn, không cần mở khoá.
- **Kỳ vọng**: như từng bước; `admin@hr.test` tìm kiếm thấy liên hệ của mọi ứng viên PUBLIC.

### CV-E2E-09 CV mất tệp trên máy chủ [BR-11]
- [ ] Xoá tệp PDF của CV mặc định `uv01` trong volume uploads (giữ bản ghi DB).
- [ ] `ntd.pro@beta.test` mở chi tiết `uv01` (đã mở khoá) → hiện "Tệp CV không còn trên máy chủ", không có nút "Mở xem CV".
- [ ] Quản lý đơn ứng tuyển: cột CV hiện "Tệp CV đã mất", nút tải bị vô hiệu, khung xem PDF thay bằng thông báo.
- [ ] `uv01` vào "CV của tôi" → CV có nhãn "Tệp CV không còn trên máy chủ, vui lòng tải lại CV"; tải lại CV → xem bình thường.

### CV-E2E-07 Mời ứng viên ứng tuyển [BR-09]
- [ ] `ntd.pro@beta.test` mở hồ sơ `uv01` → "Mời ứng tuyển" → chọn tin của BETA, nhập lời nhắn → Gửi.
- [ ] Đăng nhập `uv01@hr.test`.
- [ ] Gửi lời mời lần 2.
- **Kỳ vọng**: `uv01` nhận thông báo realtime "Lời mời ứng tuyển", email mời (hộp thư dev), hội thoại mới có tin nhắn lời mời; lần 2 dùng lại hội thoại cũ, số tin chưa đọc tăng. NTD gửi mời vào tin của công ty khác (sửa JobId qua DevTools) → 404.

### CV-E2E-08 Phân quyền endpoint
- [ ] `ntd.free@acme.test` gọi `GET /api/v1/candidates/cvs` → 403.
- [ ] `uv01@hr.test` gọi `GET /api/v1/candidates?search=a` → 403.
- [ ] Khách gọi bất kỳ endpoint `/api/v1/candidates/**` → 401.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `roles` / permissions | Ứng viên có `cv:manage`; Nhà tuyển dụng có `cv:search`; Super Admin |
| `users` + `candidates` | uv01 (PUBLIC, địa chỉ TP. HCM, 2 kinh nghiệm tổng ~2 năm, kỹ năng Java/SQL), uv02 (PRIVATE), uv03 (chỉ có User, chưa có Candidate), 1 ứng viên PUBLIC đã xoá mềm, 1 ứng viên `PhoneNumber = null` nhưng có `Phone` |
| `candidate_cvs` | uv01: 2 CV (1 mặc định) + 1 CV đã xoá mềm; 1 ứng viên có đủ 5 CV |
| `skills`, `candidate_skills` | Java, SQL, PHP; liên kết cho uv01 |
| `companies`, `employers` | ACME (gói FREE), BETA (gói PRO còn hạn); 1 employer không có company |
| `jobs` | 1 tin PUBLISHED của ACME, 1 tin PUBLISHED của BETA |
| `applications` | uv01 → tin ACME trạng thái APPLIED dùng CV A; 1 đơn HIRED dùng CV khác |
| `candidate_contact_unlocks` | ACME đã mở khoá đủ `MaxCvViews` − 1 trong tháng hiện tại; vài bản ghi tháng trước |
| Thư mục | `wwwroot/uploads/cvs` sạch trước/sau mỗi test integration |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ ca ⏳ mục 3 đã viết và pass; Handler + Validator + `PdfFileValidator` 100% line, ≥ 90% branch.
- [ ] Mọi endpoint mục 4 (9 endpoint) có ≥ 1 happy + 2 error path pass trên Testcontainers MySQL.
- [ ] BUG-CV-01 đã sửa; ca 🐞 tương ứng chuyển ✅.
- [ ] Ca FE mục 5 pass.
- [ ] Checklist E2E mục 6 pass 100%.
- [ ] Code review bởi ít nhất 1 dev khác; không có `console.error` ở FE khi thao tác happy path.
- [ ] Các Open Question mục 9 đã có quyết định và cập nhật vào 01/03.

---

## 9. Open Questions

- [ ] **Nơi lưu file CV**: `UploadCvHandler.cs:72` ghi cứng `<cwd>/wwwroot/uploads/cvs` (phụ thuộc thư mục làm việc, không dùng abstraction lưu trữ) → khó test, khó triển khai nhiều instance. Có tách `IFileStorage` không?
- [ ] **CV công khai qua URL tĩnh**: `/uploads/cvs/<guid>.pdf` phục vụ tĩnh, ai có link đều tải được (kể cả khi NTD chưa mở khoá nếu link bị lộ, hoặc CV đã xoá mềm vì file vẫn còn trên đĩa). Có cần endpoint tải CV có kiểm tra quyền và xoá file vật lý khi xoá CV?
- [ ] **Xoá CV mặc định**: hiện không tự chuyển mặc định sang CV khác → ứng viên có thể không còn CV mặc định. Có cần tự chọn CV mới nhất làm mặc định?
- [ ] **Admin đặt CV mặc định**: Admin xoá được CV của ứng viên nhưng không đặt mặc định được (`SetDefaultCvHandler.cs:38`). Giữ nguyên?
- [ ] **Giới hạn kích thước request**: nếu Kestrel/IIS giới hạn body < 5MB, file 5–6MB sẽ bị chặn với 413 trước khi tới handler → chốt mã lỗi mong đợi cho `CV-IT-011`.
- [ ] **Mời ứng tuyển**: link email ghi cứng `http://localhost:5175/jobs/{id}` (`InviteCandidateToJobCommandHandler.cs:97`, khác cổng FE 5173 ở module khác) và khối `catch { }` rỗng nuốt lỗi gửi mail (không log). Cần lấy từ cấu hình `Frontend:BaseUrl` và log lỗi.
- [ ] **Mã lỗi chưa đăng nhập không thống nhất**: phần lớn handler ném `ForbiddenException("UNAUTHORIZED")` → HTTP 403, riêng InviteCandidate ném `UnauthorizedAccessException` → 401. Ở tầng HTTP, `[Authorize]` đã trả 401 trước nên chỉ ảnh hưởng gọi nội bộ; có thống nhất không?
- [ ] **BR-04 (không ghi đè đơn cũ)**: cần xác nhận Application lưu snapshot gì (CV id, kỹ năng?) để viết ca tự động thay cho kiểm tra E2E.
- [ ] `UpdateProfileHandler` gọi `SaveChangesAsync` trong vòng lặp cho mỗi kỹ năng mới (N+1) và không chạy trong transaction — lỗi giữa chừng để lại kỹ năng rác.
- [ ] `DeletedAt = DateTime.Now`, `UnlockedAt = DateTime.Now`, `CalculateTotalYears` dùng `DateTime.Now` không qua `IDateTimeProvider` (nợ kỹ thuật chung; ca `CV-UT-089` cần cố định thời gian).

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint trong `CandidatesController` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong `Cvs/**` và `PdfFileValidator` có unit test
- [ ] Mọi Business Rule mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi chuyển trạng thái (CV mặc định, xoá mềm, PUBLIC ↔ PRIVATE, mở khoá) có test
- [ ] Manual E2E checklist cover hết user story chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-CV-01` | Trung bình | `backend/src/HR.Application/Cvs/Commands/UpdateProfile/UpdateProfileHandler.cs:64-107` | `PUT /candidates/profile` với `skills = "Java, java"` (hoặc kỹ năng mới lặp lại "Docker, DOCKER"): vòng lặp thêm 2 `CandidateSkill` cùng khoá (CandidateId, SkillId) → EF ném lỗi tracking/duplicate key → HTTP 500 | Khử trùng danh sách kỹ năng theo tên không phân biệt hoa thường trước vòng lặp (`DistinctBy(s => s.ToLowerInvariant())`), giữ cách viết của lần xuất hiện đầu; chỉ thêm 1 liên kết cho mỗi SkillId | `CV-UT-047`, `CV-UT-048`, `CV-IT-006`, `CV-E2E-04` | Đã sửa |
| `BUG-CV-02` | Thấp | `backend/src/HR.Application/Common/Helpers/PdfFileValidator.cs:47-56` | Tải PDF hợp lệ có dòng comment trước magic (`%comment\n%PDF-1.7`, một số công cụ xuất PDF tạo ra): vòng kiểm tra tiền tố chỉ cho phép từng byte BOM/khoảng trắng/CR/LF/`%`, nên các chữ trong comment làm hàm trả `false` → `CV_INVALID_FORMAT`, trái với chú thích "cho phép … comment (%)" | Khi gặp `%` trong tiền tố, bỏ qua mọi byte tới hết dòng (`\r` hoặc `\n`) rồi mới kiểm tra tiếp; vẫn từ chối `<html`, `<svg`, `<?xml` | `CV-UT-023` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `CV-UT-002`–`005`, `008`, `015`, `021`–`029` | `CV-IT-008`–`011` | `CV-E2E-01`, `02` |
| [BR-02] | `CV-UT-006`, `007`, `009`, `010`, `041` | `CV-IT-008`, `012`, `018` | `CV-E2E-01` |
| [BR-03] | `CV-UT-062`, `063`, `075`–`077`, `080` | `CV-IT-027`, `030` | `CV-E2E-05`, `06` |
| [BR-04] | — (xem mục 9) | — | `CV-E2E-04` |
| [BR-05] | `CV-UT-032`–`037`, `056` | `CV-IT-022`–`024` | `CV-E2E-03` |
| [BR-06] | `CV-UT-040`–`042` | `CV-IT-018`, `019` | `CV-E2E-01` |
| [BR-07] | `CV-UT-044`–`052` | `CV-IT-004`–`006` | `CV-E2E-04` |
| [BR-08] | `CV-UT-081`–`089` | `CV-IT-037`–`039` | `CV-E2E-05`, `06` |
| [BR-09] | `CV-UT-090`–`099` | `CV-IT-032`–`035` | `CV-E2E-05`, `07` |
| [BR-10] | `CV-UT-064`–`074`, `078`, `079` | `CV-IT-031` | `CV-E2E-06` |
| [BR-11] | `CV-UT-053`–`061`, `100`–`110`; `CV-FE-013`, `014` | `CV-IT-001`, `015` | `CV-E2E-01`, `09` |
