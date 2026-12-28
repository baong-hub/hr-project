# 05 — Test Plan: Doanh nghiệp (Companies)

> **Purpose**: Đặc tả ĐÍCH toàn bộ test case của module Doanh nghiệp (hồ sơ công ty, theo dõi, xác minh, đội tuyển dụng). Dev viết test/sửa code theo tài liệu; khi xong chỉ đổi ký hiệu ⏳/🐞 → ✅.
> **Owner**: Dev + QA
> **Prerequisites**: `01-feature-spec.md`, `02-data-model.md`, `03-api-contract.md`, `04-ui-spec.md` (Draft). Khi 01/03 mâu thuẫn code → test theo hành vi đúng nghiệp vụ/bảo mật, mâu thuẫn ghi ở mục 9.
> **Phạm vi code**:
> - `backend/src/HR.Application/Companies/**`: `Commands/UpdateCompany` (Command, Handler, Validator), `Commands/VerifyCompany/VerifyCompanyCommand.cs`, `Commands/FollowCompany`, `Queries/GetCompanies` (Handler + `CompanyFilterMatcher`), `Queries/GetCompanyById`, `Team/RecruiterTeam.cs` (GetMyRecruiterTeam, AddRecruiter + Validator, RemoveRecruiter).
> - `backend/src/HR.API/Controllers/CompaniesController.cs`.
> - FE: `frontend/src/app/core/services/companies.service.ts`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `COMP` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | Handler, Validator, `CompanyFilterMatcher` | xUnit + FluentAssertions + NSubstitute, EF Core InMemory cho `IApplicationDbContext` | ✅ |
| Integration (BE) | Full endpoint `CompaniesController`: HTTP → DB | xUnit + WebApplicationFactory + Testcontainers MySQL | ✅ |
| Unit (FE) | `companies.service.ts` | Vitest (mock `api.service`) | ✅ |
| E2E | Luồng xuyên trang (trang công ty, theo dõi, xác minh, đội tuyển dụng) | Manual theo checklist mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Validator: **100% line, ≥ 90% branch**. Nhánh không thể xảy ra: `me.CompanyId!.Value` sau `GetCurrentEmployerAsync` (đã chặn null) — không cần test riêng.
- Integration: mọi endpoint ≥ 1 happy + 2 error path (401/403/404/400/409 tuỳ endpoint).
- FE: mỗi method public của service ≥ 1 test.

**Mock/phụ thuộc chuẩn (unit)**: `IApplicationDbContext` (EF Core InMemory), `ICurrentUserService` (`UserId`, `IsAdmin`), `IPasswordHasher`, `IEmailService`, `IConfiguration` (`Frontend:BaseUrl`), `ISessionValidationService`.

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Chỉ nhà tuyển dụng thuộc chính công ty đó (hoặc Admin) được cập nhật hồ sơ công ty; chưa đăng nhập → 403 `UNAUTHORIZED`; công ty khác/không phải NTD → 403 `COMPANY_FORBIDDEN_UPDATE`. (Spec yêu cầu chỉ OWNER/HR_MANAGER — xem mục 9) | 01-spec BR-01; `UpdateCompanyHandler.cs:27-57` |
| [BR-02] | Validator hồ sơ công ty: Name bắt buộc ≤ 150; Website rỗng hoặc URL tuyệt đối; SizeRange, Industry, AddressList bắt buộc; Logo/Banner phải hợp lệ. | 01-spec BR-02; `UpdateCompanyValidator.cs` |
| [BR-03] | Trường tuỳ chọn (Benefits, VideoUrl, OfficeGallery, CultureHighlights, CompanyFaqs, Testimonials, SocialLinks, Contact) = null thì giữ giá trị cũ; trường chính ghi đè. | `UpdateCompanyHandler.cs:69-76` |
| [BR-04] | Chỉ ứng viên đã đăng nhập được theo dõi công ty; thao tác là toggle (theo dõi ↔ bỏ theo dõi), trả số người theo dõi mới. NTD/Admin → 403 `FOLLOW_CANDIDATE_ONLY` (hoặc 403 thiếu quyền `job:save`). | 01-spec BR-03; `FollowCompanyHandler.cs` |
| [BR-05] | Danh sách công ty công khai ẩn công ty `REJECTED`/`SUSPENDED`, sắp xếp `CreatedAt` giảm dần rồi `Id` giảm dần; page ≥ 1, pageSize kẹp [1,100]; tìm kiếm theo tên/mô tả không phân biệt hoa thường. | 01-spec BR-05; `GetCompaniesHandler.cs:32-58` |
| [BR-06] | Lọc ngành/tỉnh theo mã chuẩn `/meta` (hoặc tên, hoặc mã cũ IT/HN/HCM…); khớp cụm từ nguyên vẹn, cụm nằm trong cụm dài hơn của mã khác thì bỏ; ngành không nhận diện → so khớp văn bản; tỉnh không nhận diện → rỗng; tổng số = số sau lọc. | `CompanyFilterMatcher.cs`; `GetCompaniesHandler.cs:60-105` |
| [BR-07] | `isFollowing` = null với khách, true/false theo chính người gọi khi đã đăng nhập; `followersCount` đếm mọi lượt theo dõi. `isVerified` = `IsVerified` OR `VerificationStatus == VERIFIED`. | `GetCompanyByIdHandler.cs`, `GetCompaniesHandler.cs:107-143` |
| [BR-08] | Xác minh: NTD chỉ được gửi `REQUEST`/`REQUEST_VERIFICATION` cho công ty của mình (kèm mã số thuế tuỳ chọn) → `PENDING_VERIFICATION`; chỉ Admin được `VERIFY`/`APPROVE` (→ VERIFIED, IsVerified=true) hoặc `REJECT` (→ REJECTED, IsVerified=false). Sai quyền → 403 `COMPANY_VERIFY_FORBIDDEN`. Action không hợp lệ → 400. Khi trở về chờ duyệt thì IsVerified phải = false. | 01-spec US-04/05; `VerifyCompanyCommand.cs:19-59` |
| [BR-09] | Đội tuyển dụng: chỉ OWNER/HR_MANAGER được thêm/xoá thành viên (`TEAM_MANAGE_FORBIDDEN`); tài khoản chưa liên kết công ty → 403 `COMPANY_REQUIRED`; danh sách chỉ gồm thành viên công ty mình, OWNER đứng đầu. | 01-spec BR-04/US-06; `RecruiterTeam.cs:45-84` |
| [BR-10] | Số thành viên đang hoạt động (User.IsActive) không vượt `MaxRecruiters` của gói hiệu lực → 403 `PLAN_RECRUITER_LIMIT_REACHED`; thành viên bị vô hiệu hoá không tính. | `RecruiterTeam.cs:100-107` |
| [BR-11] | Thêm thành viên: email chuẩn hoá (trim, lower), trùng → 409 `AUTH_EMAIL_ALREADY_EXISTS`; tạo User (role "Nhà tuyển dụng", mật khẩu ngẫu nhiên, đã xác thực email, token đặt mật khẩu 72h) + Employer RECRUITER + UserRole + UserPermission theo RolePermission; gửi email đặt mật khẩu (nội dung HTML-encode). Thiếu role → 404 `ROLE_NOT_FOUND`. | `RecruiterTeam.cs:107-170` |
| [BR-12] | Xoá thành viên: không xoá chính mình hoặc OWNER (400 `TEAM_CANNOT_REMOVE`); thành viên công ty khác/không tồn tại → 404 `EMPLOYER_NOT_FOUND`; xoá = xoá mềm Employer + khoá User + thu hồi mọi phiên/refresh token của người bị xoá. | `RecruiterTeam.cs:174-200` |

### 2.2 Độ phủ hiện tại (unit + integration, đo 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `UpdateCompanyHandler`, `UpdateCompanyValidator` | 100% | |
| `VerifyCompanyCommandHandler` | 100% | Thiếu ca action không hợp lệ (BUG-COMP-02), ca VERIFIED → REQUEST (BUG-COMP-01) |
| `FollowCompanyHandler` | 100% | |
| `GetCompaniesHandler`, `CompanyFilterMatcher` | 100% | Matcher chỉ được phủ gián tiếp qua handler |
| `GetCompanyByIdHandler` | 100% | |
| `GetMyRecruiterTeamQueryHandler`, `AddRecruiterCommandHandler`, `RemoveRecruiterCommandHandler`, `AddRecruiterValidator` | 100% | |
| `CompaniesController` | 30% | Chỉ có integration test cho GET danh sách và follow |

Khoảng trống chính: line đã 100% ở tầng Application nhưng thiếu ca hành vi đúng cho 2 lỗi xác minh, thiếu test trực tiếp `CompanyFilterMatcher`, và 6/8 endpoint chưa có integration test (PUT, verify, GET by id, đội tuyển dụng).

---

## 3. Unit Tests (Backend)

Đường dẫn tương đối từ `backend/tests/`. Ca ✅ ghi `File::Method`; ca ⏳/🐞 ghi tên đề xuất, viết vào file đề xuất của mục.

### 3.1 `UpdateCompanyHandler`

**File**: `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs`, `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyHandlerTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-001` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::UpdateCompany_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` code `UNAUTHORIZED`; DB không đổi | [BR-01] | ✅ |
| `COMP-UT-002` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::UpdateCompany_CongTyKhongTonTai_NemNotFound` | Id công ty không có trong DB | `NotFoundException` code `COMPANY_NOT_FOUND` | — | ✅ |
| `COMP-UT-003` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::UpdateCompany_KhongPhaiNhaTuyenDung_NemForbidden` | User không có bản ghi Employer, không phải Admin | `ForbiddenException` code `COMPANY_FORBIDDEN_UPDATE` | [BR-01] | ✅ |
| `COMP-UT-004` | `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyHandlerTests.cs::Handle_WhenUserNotBelongsToCompany_ShouldThrowForbidden` | NTD của công ty B sửa công ty A | `ForbiddenException` `COMPANY_FORBIDDEN_UPDATE`; công ty A không đổi | [BR-01] | ✅ |
| `COMP-UT-005` | `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyHandlerTests.cs::Handle_WhenValidInput_ShouldUpdateAndReturnCompany` | NTD thuộc công ty, input hợp lệ | Lưu Name/Logo/Banner/Description/Website/SizeRange/Industry; `Address = AddressList`; trả `CompanyDto` khớp | [BR-01] | ✅ |
| `COMP-UT-006` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::UpdateCompany_AdminCapNhatDayDuTruongTuyChon_GhiNhanTatCa` | `IsAdmin = true` (không thuộc công ty), truyền đủ 8 trường tuỳ chọn | Ghi nhận cả 8 trường; DTO trả đúng | [BR-01][BR-03] | ✅ |
| `COMP-UT-007` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::UpdateCompany_TruongTuyChonNull_GiuGiaTriCu` | Công ty có Benefits/VideoUrl…; command để null | Giá trị cũ giữ nguyên | [BR-03] | ✅ |
| `COMP-UT-008` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::UpdateCompany_CongTyDaXacMinh_GiuDanhDauXacMinh` | Công ty VERIFIED cập nhật hồ sơ | `VerificationStatus` không đổi, `IsVerified = true` | [BR-07] | ✅ |
| `COMP-UT-009` | `UpdateCompany_DaDangNhapLaUngVienTheoDoi_TraIsFollowingVaSoNguoiTheoDoi` | Admin cập nhật; công ty có 2 lượt theo dõi, 1 trong đó của chính Admin-user id | `FollowersCount = 2`, `IsFollowing = true` | [BR-07] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::UpdateCompany_DaDangNhapLaUngVienTheoDoi_TraIsFollowingVaSoNguoiTheoDoi` |

### 3.2 `UpdateCompanyValidator`

**File**: `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-010` | `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_WhenLogoSizeExceeds2MB_ShouldHaveError` | `LogoUrl` chứa `large_file` | Lỗi trên `LogoUrl` (message hiện tại `CV_FILE_TOO_LARGE` — xem mục 9) | [BR-02] | ✅ |
| `COMP-UT-011` | `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_WhenBannerNotImage_ShouldHaveError` | `BannerUrl` kết thúc `.zip` | Lỗi trên `BannerUrl` | [BR-02] | ✅ |
| `COMP-UT-012` | `Validate_DuLieuHopLe_KhongCoLoi` | Mọi trường hợp lệ; Website/Logo/Banner = null | Không có lỗi | [BR-02] | ✅ `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_DuLieuHopLe_KhongCoLoi` |
| `COMP-UT-013` | `Validate_TenRongHoacQuaDai_BaoLoi` | [Theory] Name = `""`, `" "`, 151 ký tự | Lỗi trên `Name` | [BR-02] | ✅ `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_TenRongHoacQuaDai_BaoLoi` |
| `COMP-UT-014` | `Validate_TenDung150KyTu_HopLe` | Name 150 ký tự (biên) | Không lỗi trên `Name` | [BR-02] | ✅ `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_TenDung150KyTu_HopLe` |
| `COMP-UT-015` | `Validate_WebsiteKhongPhaiUrlTuyetDoi_BaoLoi` | [Theory] `"abc"`, `"/relative/path"`, `"ftp://a.vn"`, `"javascript:alert(1)"` | Lỗi trên `Website` (chỉ nhận http/https; BUG-COMP-03) | [BR-02] | ✅ `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_WebsiteKhongPhaiUrlTuyetDoi_BaoLoi` |
| `COMP-UT-016` | `Validate_WebsiteRongHoacUrlHopLe_KhongBaoLoi` | [Theory] `null`, `""`, `"https://a.vn"` | Không lỗi trên `Website` | [BR-02] | ✅ `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_WebsiteRongHoacUrlHopLe_KhongBaoLoi` |
| `COMP-UT-017` | `Validate_ThieuQuyMoNganhHoacDiaChi_BaoLoi` | [Theory] SizeRange/Industry/AddressList = `""` | Lỗi đúng trường tương ứng | [BR-02] | ✅ `HR.UnitTests/Companies/Commands/UpdateCompany/UpdateCompanyValidatorTests.cs::Validate_ThieuQuyMoNganhHoacDiaChi_BaoLoi` |

### 3.3 `VerifyCompanyCommandHandler`

**File**: `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-018` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_CongTyKhongTonTai_NemNotFound` | CompanyId không tồn tại | `NotFoundException` `COMPANY_NOT_FOUND` | — | ✅ |
| `COMP-UT-019` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_NtdGuiYeuCauChoCongTyMinh_ChuyenChoDuyetVaCapNhatMaSoThue` | [Theory] action `REQUEST_VERIFICATION`, `" request "`; NTD thuộc công ty, TaxCode `"  0312345678  "` | Status `PENDING_VERIFICATION`, TaxCode đã trim, DTO `IsVerified = false`, `IsFollowing = false` | [BR-08] | ✅ |
| `COMP-UT-020` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_GuiYeuCauKhongKemMaSoThue_GiuMaSoThueCu` | [Theory] TaxCode `null`, `"   "` | TaxCode cũ giữ nguyên, status PENDING | [BR-08] | ✅ |
| `COMP-UT-021` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_NtdTuDuyetHoacTuChoi_NemForbidden` | [Theory] NTD gửi `VERIFY`, `APPROVE`, `REJECT` | `ForbiddenException` `COMPANY_VERIFY_FORBIDDEN`; status không đổi | [BR-08] | ✅ |
| `COMP-UT-022` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_NtdGuiYeuCauChoCongTyKhac_NemForbiddenVaKhongDoiMaSoThue` | NTD công ty B gửi REQUEST cho công ty A kèm TaxCode | 403 `COMPANY_VERIFY_FORBIDDEN`; TaxCode A không đổi | [BR-08] | ✅ |
| `COMP-UT-023` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_AdminDuyet_DanhDauDaXacMinh` | [Theory] Admin action `verify`, `APPROVE` | Status `VERIFIED`, `IsVerified = true`, DTO `IsVerified = true` | [BR-08] | ✅ |
| `COMP-UT-024` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_AdminTuChoi_BoDanhDauXacMinh` | Admin `REJECT` công ty đang VERIFIED | Status `REJECTED`, `IsVerified = false` | [BR-08] | ✅ |
| `COMP-UT-025` | `VerifyCompany_CongTyDaXacMinhGuiYeuCauMaSoThueMoi_BoDanhDauXacMinh` | Công ty VERIFIED (`IsVerified = true`); NTD chủ gửi REQUEST với TaxCode mới | Status `PENDING_VERIFICATION`, `IsVerified = false`, DTO `IsVerified = false` | [BR-08] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_CongTyDaXacMinhGuiYeuCauMaSoThueMoi_BoDanhDauXacMinh` |
| `COMP-UT-026` | `VerifyCompany_AdminGuiActionKhongHopLe_NemBadRequestVaKhongLuu` | [Theory] Admin action `"FOO"`, `""` | `BadRequestException` code `COMPANY_VERIFY_INVALID_ACTION`; status/IsVerified không đổi; không gọi SaveChanges | [BR-08] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_AdminGuiActionKhongHopLe_NemBadRequestVaKhongLuu` |
| `COMP-UT-027` | `VerifyCompany_NtdGuiActionKhongHopLe_NemForbidden` | NTD thuộc công ty gửi `"FOO"` | `ForbiddenException` `COMPANY_VERIFY_FORBIDDEN` | [BR-08] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_NtdGuiActionKhongHopLe_NemForbidden` |
| `COMP-UT-028` | `VerifyCompany_AdminGuiYeuCauThayNtd_ChuyenChoDuyet` | Admin gửi `REQUEST` cho công ty bất kỳ | Status `PENDING_VERIFICATION` (Admin không cần thuộc công ty) | [BR-08] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_AdminGuiYeuCauThayNtd_ChuyenChoDuyet` |
| `COMP-UT-029` | `VerifyCompany_TraVeSoNguoiTheoDoiVaIsFollowingFalse` | Công ty có 3 lượt theo dõi, Admin duyệt | DTO `FollowersCount = 3`, `IsFollowing = false` | [BR-07] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::VerifyCompany_TraVeSoNguoiTheoDoiVaIsFollowingFalse` |
| `COMP-UT-078` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::AdminXacMinh_KichHoatNtdChoDuyetCuaCongTyDo` | [Theory] Admin `APPROVE`, `VERIFY`; công ty có NTD `PENDING_APPROVAL`, NTD `ACTIVE`, NTD `BLOCKED`; công ty khác có NTD chờ duyệt | NTD chờ duyệt của công ty → `ACTIVE`; `BLOCKED` giữ nguyên; công ty khác vẫn `PENDING_APPROVAL` | [BR-08], BUG-COMP-04 | ✅ |
| `COMP-UT-079` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::AdminTuChoi_NtdVanChoDuyet` | Admin `REJECT` | Công ty `REJECTED`; NTD vẫn `PENDING_APPROVAL` | BUG-COMP-04 | ✅ |
| `COMP-UT-080` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::NtdGuiYeuCau_KhongTuKichHoatTaiKhoan` | NTD chủ gửi `REQUEST` | NTD vẫn `PENDING_APPROVAL` | BUG-COMP-04 | ✅ |
| `COMP-UT-081` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::AdminKhoa_ChuyenSuspendedVaTamDungTinDangDang` | Admin `suspend` công ty VERIFIED có tin PUBLISHED, DRAFT, CLOSED; công ty khác có tin PUBLISHED | Công ty `SUSPENDED`, `IsVerified = false`; chỉ tin PUBLISHED của công ty → `PAUSED`; tin công ty khác không đổi | BUG-COMP-05 | ✅ |
| `COMP-UT-082` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::NtdKhongDuocKhoaHoacMoKhoa` | [Theory] NTD gửi `SUSPEND`, `REACTIVATE` | 403 `COMPANY_VERIFY_FORBIDDEN`; trạng thái không đổi | BUG-COMP-05 | ✅ |
| `COMP-UT-083` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::CongTyBiKhoa_NtdKhongTuGuiLaiYeuCauXacMinh` | Công ty `SUSPENDED`; NTD gửi `REQUEST` | 403 `COMPANY_SUSPENDED`; vẫn `SUSPENDED` | BUG-COMP-05 | ✅ |
| `COMP-UT-084` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::AdminMoKhoa_VeVerifiedVaKichHoatNtdChoDuyet` | [Theory] Admin `REACTIVATE`, `UNSUSPEND` công ty `SUSPENDED` có tin PAUSED | Công ty `VERIFIED`, `IsVerified = true`; NTD chờ duyệt → `ACTIVE`; tin vẫn PAUSED (NTD tự bật lại) | BUG-COMP-05 | ✅ |
| `COMP-UT-085` | `HR.UnitTests/Companies/CompanyVerificationLifecycleTests.cs::MoKhoaCongTyKhongBiKhoa_NemBadRequest` | [Theory] `REACTIVATE` công ty `VERIFIED`, `PENDING_VERIFICATION`, `REJECTED` | 400 `COMPANY_NOT_SUSPENDED`; trạng thái không đổi | BUG-COMP-05 | ✅ |

### 3.4 `FollowCompanyHandler`

**File**: `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-030` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::FollowCompany_ChuaDangNhap_NemForbidden` | `UserId = 0` | `ForbiddenException` `UNAUTHORIZED` | [BR-04] | ✅ |
| `COMP-UT-031` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::FollowCompany_CongTyKhongTonTai_NemNotFound` | CompanyId không tồn tại | `NotFoundException` `COMPANY_NOT_FOUND` | — | ✅ |
| `COMP-UT-032` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::FollowCompany_KhongPhaiUngVien_NemForbidden` | User là NTD/Admin (không có Candidate) | `ForbiddenException` `FOLLOW_CANDIDATE_ONLY`; không thêm bản ghi | [BR-04] | ✅ |
| `COMP-UT-033` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::FollowCompany_GoiHaiLan_TheoDoiRoiBoTheoDoi` | Ứng viên gọi 2 lần | Lần 1: `IsFollowing = true`, count 1, có bản ghi; lần 2: `IsFollowing = false`, count 0, bản ghi bị xoá | [BR-04] | ✅ |
| `COMP-UT-034` | `FollowCompany_CongTyCoNguoiKhacTheoDoi_DemTongSoNguoiTheoDoi` | Công ty đã có 2 ứng viên khác theo dõi; ứng viên thứ 3 theo dõi | `FollowersCount = 3`; bản ghi của người khác không bị ảnh hưởng | [BR-04] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::FollowCompany_CongTyCoNguoiKhacTheoDoi_DemTongSoNguoiTheoDoi` |

### 3.5 `GetCompaniesHandler` + `CompanyFilterMatcher`

**File**: `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs`; ca matcher đề xuất `HR.UnitTests/Companies/CompanyFilterMatcherTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-035` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_KhongLoc_BoQuaCongTyBiTuChoiHoacDinhChiVaSapXepMoiNhat` | Có công ty PENDING, VERIFIED, REJECTED, SUSPENDED | Chỉ trả công ty không REJECTED/SUSPENDED, thứ tự `CreatedAt` giảm dần | [BR-05] | ✅ |
| `COMP-UT-036` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_ThamSoPhanTrangNgoaiKhoang_DuocChuanHoa` | [Theory] (0,0)→(1,1); (-3,500)→(1,100) | `Meta.Page`, `Meta.PageSize` được kẹp | [BR-05] | ✅ |
| `COMP-UT-037` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_TimKiemTheoTenHoacMoTa_KhongPhanBietHoaThuong` | Search viết hoa khác dữ liệu; khớp tên hoặc mô tả | Trả đúng công ty khớp tên/mô tả | [BR-05] | ✅ |
| `COMP-UT-038` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_DaDangNhap_TraVeSoNguoiTheoDoiVaTrangThaiTheoDoi` | Ứng viên đăng nhập, đã theo dõi 1 công ty | `FollowersCount` đúng; `IsFollowing` true/false theo từng công ty | [BR-07] | ✅ |
| `COMP-UT-039` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_LocTheoMaNganh_ChiTraVeCongTyCuaNganh` | `Industry = "cong-nghe-thong-tin"` | Trả 3, 2, 1 (mới nhất trước), bỏ công ty REJECTED; `Total = 3` | [BR-06] | ✅ |
| `COMP-UT-040` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_LocTheoNganhVaTinh_KetHopCaHaiDieuKien` | `Industry = "IT"` (mã cũ), `Province = "ha-noi"` | Khớp công ty có ProvinceCode cũ `HN` và công ty có địa chỉ Hà Nội | [BR-06] | ✅ |
| `COMP-UT-041` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_LocTheoTinhVaPhanTrang_TongSoTheoKetQuaLoc` | `Province = "Hà Nội"`, pageSize 2, trang 1 và 2 | `Total = 4`; trang 1 = [6,4], trang 2 = [3,1] | [BR-06] | ✅ |
| `COMP-UT-042` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_NganhKhongCoTrongDanhMuc_SoKhopTheoVanBan` | `Industry = "thuy san dac biet"` | Khớp theo văn bản chuẩn hoá, trả công ty 6 | [BR-06] | ✅ |
| `COMP-UT-043` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_TinhKhongNhanDien_TraVeRong` | `Province = "Atlantis"` | `Items` rỗng, `Total = 0` | [BR-06] | ✅ |
| `COMP-UT-044` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_CoCoIsVerified_TraVeDaXacMinh` | Dữ liệu cũ: `IsVerified = true`, status PENDING | DTO `IsVerified = true` | [BR-07] | ✅ |
| `COMP-UT-045` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_KhongLoc_BoQuaCongTyBiTuChoiHoacDinhChiVaSapXepMoiNhat` | `UserId = 0` (cùng test với `COMP-UT-035`) | Mọi item `IsFollowing = null`, `Total = 3` | [BR-07] | ✅ |
| `COMP-UT-046` | `GetCompanies_LocTheoTrangVuotTongSo_TraVeRongVaGiuTongSo` | Có lọc ngành, `Page = 99` | `Items` rỗng (không truy vấn chi tiết), `Total` = số khớp | [BR-06] | ✅ `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanies_LocTheoTrangVuotTongSo_TraVeRongVaGiuTongSo` |
| `COMP-UT-047` | `ResolveCategoryCode_MaTenHoacMaCu_TraMaChuan` | [Theory] `"cong-nghe-thong-tin"`, tên ngành có dấu, `"IT"`, `"khac"`/`"other"`, `"   "`, `"xyz"` | Mã chuẩn tương ứng; `"khac"`; null cho rỗng/không nhận diện | [BR-06] | ✅ `HR.UnitTests/Companies/CompanyFilterMatcherTests.cs::ResolveCategoryCode_MaTenHoacMaCu_TraMaChuan` |
| `COMP-UT-048` | `ResolveProvinceCode_MaCuTenHoacAlias_TraMaChuan` | [Theory] `"HCM"`, `"TP. Hồ Chí Minh"`, `"ha-noi"`, `null` | `ho-chi-minh`, `ho-chi-minh`, `ha-noi`, null | [BR-06] | ✅ `HR.UnitTests/Companies/CompanyFilterMatcherTests.cs::ResolveProvinceCode_MaCuTenHoacAlias_TraMaChuan` |
| `COMP-UT-049` | `MatchesCategory_CumTuNamTrongCumDaiHon_KhongTinh` | Industry `"Thương mại điện tử"`, lọc mã ngành Điện tử | false (cụm "điện tử" nằm trong cụm dài hơn của mã khác) | [BR-06] | ✅ `HR.UnitTests/Companies/CompanyFilterMatcherTests.cs::MatchesCategory_CumTuNamTrongCumDaiHon_KhongTinh` |
| `COMP-UT-050` | `MatchesCategory_MaKhac_ChiKhopCongTyKhongThuocNganhNao` | Lọc `"khac"`; công ty ngành không nhận diện vs công ty IT | true / false | [BR-06] | ✅ `HR.UnitTests/Companies/CompanyFilterMatcherTests.cs::MatchesCategory_MaKhac_ChiKhopCongTyKhongThuocNganhNao` |
| `COMP-UT-051` | `CategoriesOf_IndustryCodeCuChiDungKhiTenKhongNhanDien` | Industry rỗng + IndustryCode `"FINANCE"`; Industry nhận diện được + IndustryCode `"FINANCE"` | Ca 1 → `ngan-hang-tai-chinh`; ca 2 → chỉ mã từ tên | [BR-06] | ✅ `HR.UnitTests/Companies/CompanyFilterMatcherTests.cs::CategoriesOf_IndustryCodeCuChiDungKhiTenKhongNhanDien` |
| `COMP-UT-052` | `MatchesProvince_ProvinceCodeLuuSanHoacDiaChi_Khop` | [Theory] stored `"ho-chi-minh"`; stored `"HCM"`; stored null + địa chỉ `"Quận 7, TP. HCM"`; địa chỉ `"Hà Nam"` lọc `ha-noi` | true, true, true, false | [BR-06] | ✅ `HR.UnitTests/Companies/CompanyFilterMatcherTests.cs::MatchesProvince_ProvinceCodeLuuSanHoacDiaChi_Khop` |

### 3.6 `GetCompanyByIdHandler`

**File**: `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-053` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanyById_KhongTonTai_NemNotFound` | Id không tồn tại | `NotFoundException` `COMPANY_NOT_FOUND` | — | ✅ |
| `COMP-UT-054` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanyById_KhachChuaDangNhap_IsFollowingNullVaAnhXaDayDu` | Khách; công ty đủ trường | `IsFollowing = null`; mọi trường (Video, Gallery, FAQ, Testimonials…) ánh xạ đúng | [BR-07] | ✅ |
| `COMP-UT-055` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanyById_DaDangNhap_TraVeTrangThaiTheoDoiCuaChinhNguoiDung` | [Theory] user đã theo dõi → true; user 21 chưa theo dõi → false | `IsFollowing` đúng theo người gọi | [BR-07] | ✅ |
| `COMP-UT-056` | `HR.UnitTests/Companies/CompanyHandlersCoverageTests.cs::GetCompanyById_CoCoIsVerified_TraVeDaXacMinh` | `IsVerified = true`, status PENDING | `IsVerified = true`, `VerificationStatus = "PENDING_VERIFICATION"` | [BR-07] | ✅ |

### 3.7 `GetMyRecruiterTeamQueryHandler`

**File**: `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-057` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::GetMyRecruiterTeam_ChuDoanhNghiep_ChiThayThanhVienCongTyMinhVaChuDungDau` | 2 công ty; RECRUITER công ty 1 xem | Chỉ thành viên công ty 1, OWNER đứng đầu; không gói → FREE `MaxRecruiters = 1`; `CanManage = false`; FullName null → dùng email; `IsMe` đúng | [BR-09][BR-10] | ✅ |
| `COMP-UT-058` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::GetMyRecruiterTeam_CoGoiPro_TraVeHanMucCuaGoiVaQuyenQuanLy` | OWNER, công ty có gói PRO hiệu lực | `MaxRecruiters` theo gói PRO, `CanManage = true` | [BR-09][BR-10] | ✅ |
| `COMP-UT-059` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::GetMyRecruiterTeam_KhongPhaiNhaTuyenDung_NemForbidden` | User không có Employer | `ForbiddenException` `COMPANY_REQUIRED` | [BR-09] | ✅ |
| `COMP-UT-060` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::GetMyRecruiterTeam_EmployerChuaGanCongTy_NemForbidden` | Employer `CompanyId = null` | `ForbiddenException` `COMPANY_REQUIRED` | [BR-09] | ✅ |
| `COMP-UT-061` | `GetMyRecruiterTeam_ThanhVienDaBiXoa_KhongHienThi` | Thành viên đã xoá mềm (DeletedAt ≠ null) | Không có trong `Members` | [BR-12] | ✅ `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::GetMyRecruiterTeam_ThanhVienDaBiXoa_KhongHienThi` |

### 3.8 `AddRecruiterCommandHandler` + `AddRecruiterValidator`

**File**: `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `IPasswordHasher`, `IEmailService`, `IConfiguration`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-062` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiterValidator_DuLieuHopLe_KhongCoLoi` | FullName, Email hợp lệ | Không lỗi | [BR-11] | ✅ |
| `COMP-UT-063` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiterValidator_DuLieuKhongHopLe_BaoLoi` | [Theory] FullName `""`; Email `""`; Email `"khong-hop-le"` | Lỗi đúng trường | [BR-11] | ✅ |
| `COMP-UT-064` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiterValidator_VuotDoDaiToiDa_BaoLoi` | FullName 101, Email > 255, Position 101 ký tự | Lỗi trên cả 3 trường | [BR-11] | ✅ |
| `COMP-UT-065` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_NhaTuyenDungThuong_NemForbidden` | RECRUITER thêm thành viên | `ForbiddenException` `TEAM_MANAGE_FORBIDDEN`; không tạo User | [BR-09] | ✅ |
| `COMP-UT-066` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_GoiFreeDaDuThanhVien_NemForbiddenHanMuc` | Gói FREE, đã đủ thành viên active | `ForbiddenException` `PLAN_RECRUITER_LIMIT_REACHED` | [BR-10] | ✅ |
| `COMP-UT-067` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_ThanhVienBiVoHieuHoa_KhongTinhVaoHanMuc` | Một thành viên `User.IsActive = false` | Không tính vào hạn mức, thêm thành công | [BR-10] | ✅ |
| `COMP-UT-068` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_EmailDaTonTai_NemConflict` | Email (khác hoa thường/khoảng trắng) đã có | `ConflictException` `AUTH_EMAIL_ALREADY_EXISTS` | [BR-11] | ✅ |
| `COMP-UT-069` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_ChuaCoVaiTroNhaTuyenDung_NemNotFound` | Không có role "Nhà tuyển dụng" | `NotFoundException` `ROLE_NOT_FOUND` | [BR-11] | ✅ |
| `COMP-UT-070` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_HopLe_TaoTaiKhoanNhaTuyenDungVaGuiEmailDatMatKhau` | HR_MANAGER thêm hợp lệ | Tạo User (email lower, đã xác thực, token 72h), Employer RECRUITER cùng công ty, UserRole, UserPermission copy RolePermission; gửi email có link `/auth/reset-password?token=…&email=…`, tên được HTML-encode | [BR-11] | ✅ |
| `COMP-UT-071` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_KhongCauHinhFrontend_DungUrlMacDinhVaPositionNull` | Thiếu `Frontend:BaseUrl`; Position null | Link dùng `http://localhost:5173`; Position null | [BR-11] | ✅ |
| `COMP-UT-072` | `AddRecruiter_GuiEmailLoi_VanTaoThanhVien` | `IEmailService.SendEmailAsync` ném exception | Thành viên vẫn được tạo, handler trả DTO (email chạy nền) | [BR-11] | ✅ `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::AddRecruiter_GuiEmailLoi_VanTaoThanhVien` |

### 3.9 `RemoveRecruiterCommandHandler`

**File**: `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext`, `ICurrentUserService`, `ISessionValidationService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `COMP-UT-073` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::RemoveRecruiter_NhaTuyenDungThuong_NemForbidden` | RECRUITER xoá người khác | `ForbiddenException` `TEAM_MANAGE_FORBIDDEN` | [BR-09] | ✅ |
| `COMP-UT-074` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::RemoveRecruiter_ThanhVienCongTyKhac_NemNotFoundVaKhongDoiDuLieu` | OWNER công ty 1 xoá Employer công ty 2 | `NotFoundException` `EMPLOYER_NOT_FOUND`; dữ liệu công ty 2 không đổi | [BR-12] | ✅ |
| `COMP-UT-075` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::RemoveRecruiter_EmployerKhongTonTai_NemNotFound` | EmployerId không có | `NotFoundException` `EMPLOYER_NOT_FOUND` | [BR-12] | ✅ |
| `COMP-UT-076` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::RemoveRecruiter_XoaChinhMinhHoacChu_NemBadRequest` | [Theory] chủ tự xoá; HR_MANAGER tự xoá; HR_MANAGER xoá OWNER | `BadRequestException` `TEAM_CANNOT_REMOVE` | [BR-12] | ✅ |
| `COMP-UT-077` | `HR.UnitTests/Companies/RecruiterTeamCoverageTests.cs::RemoveRecruiter_HopLe_VoHieuHoaTaiKhoanVaThuHoiMoiPhien` | OWNER xoá RECRUITER có 2 phiên + refresh token | Employer xoá mềm (`DeletedBy` = OWNER), `User.IsActive = false`; mọi phiên/refresh token của người bị xoá bị thu hồi, của OWNER giữ nguyên; `InvalidateSessionCache` gọi đúng phiên | [BR-12] | ✅ |

---

## 4. Integration Tests (Backend)

**Setup**: `WebApplicationFactory` + Testcontainers MySQL (`backend/tests/HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs`), `ResetDatabaseAsync` mỗi test, `CreateClientForUserAsync(userId)` / `CreateAnonymousClient()`, seed qua `TestDatabaseHelper`. Lỗi trả `ApiResponse` với `error.code`.

### 4.1 `GET /api/v1/companies` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `COMP-IT-001` | Tìm theo tên | 2 công ty; khách gọi `?search=FPT` | `200`, `Items` chỉ có "FPT Software" — `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Get_WhenSearchByName_ShouldReturn200OkWithMatchingCompanies` | [BR-05] | ✅ |
| `COMP-IT-002` | Ẩn công ty bị từ chối/đình chỉ | 1 VERIFIED, 1 REJECTED, 1 SUSPENDED | `200`, chỉ có công ty VERIFIED | [BR-05] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Get_CongTyBiTuChoiHoacDinhChi_KhongNamTrongDanhSach` |
| `COMP-IT-003` | Lọc ngành + tỉnh trên MySQL (collation không dấu) | `?industry=cong-nghe-thong-tin&province=ho-chi-minh` | `200`, đúng công ty, `meta.total` khớp | [BR-06] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Get_LocNganhVaTinh_TraDungCongTyVaTongSo` |
| `COMP-IT-004` | Phân trang ngoài khoảng | `?page=0&pageSize=1000` | `200`, `meta.page = 1`, `meta.pageSize = 100` | [BR-05] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Get_PageSizeVuotGioiHan_KepVe100` |
| `COMP-IT-005` | Ứng viên đã đăng nhập thấy `isFollowing` | Ứng viên theo dõi công ty A | `200`, A `isFollowing = true`, B `false`; khách → `null` | [BR-07] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Get_UngVienDaDangNhap_TraIsFollowingTheoNguoiGoi` |

### 4.2 `GET /api/v1/companies/{id}` — AllowAnonymous

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `COMP-IT-006` | Xem chi tiết | Công ty id 10, khách | `200`, `data.id = 10`, `isFollowing = null` | [BR-07] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::GetById_CongTyTonTai_Tra200` |
| `COMP-IT-007` | Không tồn tại | id 99999 | `404`, `COMPANY_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::GetById_KhongTonTai_Tra404` |
| `COMP-IT-008` | Công ty đã xoá mềm | `DeletedAt ≠ null` | `404`, `COMPANY_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::GetById_CongTyDaXoaMem_Tra404` |

### 4.3 `PUT /api/v1/companies/{id}` — permission `company:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `COMP-IT-009` | NTD cập nhật công ty mình | NTD công ty 30, body hợp lệ `id = 30` | `200`, DB cập nhật Name/Address | [BR-01] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Put_NtdCapNhatCongTyMinh_Tra200VaLuuDb` |
| `COMP-IT-010` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Put_ChuaDangNhap_Tra401` |
| `COMP-IT-011` | Thiếu quyền | Ứng viên gọi | `403` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Put_UngVien_Tra403` |
| `COMP-IT-012` | NTD công ty khác | NTD công ty 31 sửa công ty 30 | `403`, `COMPANY_FORBIDDEN_UPDATE`; DB không đổi | [BR-01] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Put_NtdCongTyKhac_Tra403` |
| `COMP-IT-013` | Id route khác body | URL `/30`, body `id = 31` | `400`, `VALIDATION_FAILED`, details field `id` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Put_IdKhongKhop_Tra400` |
| `COMP-IT-014` | Validation | Name rỗng, Website `"abc"` | `400`, `VALIDATION_FAILED`, details chứa `Name`, `Website` | [BR-02] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Put_DuLieuKhongHopLe_Tra400` |
| `COMP-IT-015` | Không tồn tại | Admin sửa id 99999 (body id 99999) | `404`, `COMPANY_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Put_KhongTonTai_Tra404` |

### 4.4 `POST /api/v1/companies/{id}/follow` — permission `job:save`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `COMP-IT-016` | Khách | Không token | `401` — `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostFollow_WhenAnonymousUser_ShouldReturn401Unauthorized` | [BR-04] | ✅ |
| `COMP-IT-017` | NTD | NTD (không có `job:save`) | `403` — `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostFollow_WhenEmployer_ShouldReturn403Forbidden` | [BR-04] | ✅ |
| `COMP-IT-018` | Ứng viên toggle | Ứng viên gọi 2 lần | `200`; lần 1 `isFollowing = true`, lần 2 `false`; DB thêm rồi xoá — `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostFollow_WhenAuthenticatedCandidate_ShouldToggleFollowAndReturn200Ok` | [BR-04] | ✅ |
| `COMP-IT-019` | Công ty không tồn tại | Ứng viên follow id 99999 | `404`, `COMPANY_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostFollow_CongTyKhongTonTai_Tra404` |

### 4.5 `POST /api/v1/companies/{id}/verify` — permission `company:update` HOẶC `user-role:manage`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `COMP-IT-020` | NTD gửi yêu cầu | NTD công ty 30, `{action:"REQUEST", taxCode:"0101234567"}` | `200`, `verificationStatus = PENDING_VERIFICATION`, DB TaxCode cập nhật | [BR-08] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostVerify_NtdGuiYeuCau_Tra200ChoDuyet` |
| `COMP-IT-021` | Admin duyệt | Admin `{action:"APPROVE"}` | `200`, `isVerified = true`, DB `VERIFIED` | [BR-08] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostVerify_AdminDuyet_Tra200DaXacMinh` |
| `COMP-IT-022` | NTD tự duyệt | NTD `{action:"APPROVE"}` | `403`, `COMPANY_VERIFY_FORBIDDEN` | [BR-08] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostVerify_NtdTuDuyet_Tra403` |
| `COMP-IT-023` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostVerify_ChuaDangNhap_Tra401` |
| `COMP-IT-024` | Ứng viên | Ứng viên gọi | `403` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostVerify_UngVien_Tra403` |
| `COMP-IT-025` | Action không hợp lệ | Admin `{action:"FOO"}` | `400`, `COMPANY_VERIFY_INVALID_ACTION`; DB không đổi | [BR-08] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::Verify_AdminGuiActionKhongHopLe_TraVe400` |
| `COMP-IT-026` | Không tồn tại | Admin verify id 99999 | `404`, `COMPANY_NOT_FOUND` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostVerify_KhongTonTai_Tra404` |
| `COMP-IT-040` | Admin duyệt kích hoạt NTD chờ duyệt | NTD `PENDING_APPROVAL`, công ty `PENDING_VERIFICATION`; Admin POST `{action:"APPROVE"}` | 200; user NTD → `ACTIVE` | BUG-COMP-04 | ✅ `HR.IntegrationTests/Common/BusinessFlowFixesIntegrationTests.cs::AdminXacMinhDoanhNghiep_TaiKhoanNtdChoDuyetChuyenActive` |
| `COMP-IT-041` | Admin khoá rồi mở khoá | Admin `SUSPEND` → NTD PATCH tin PUBLISHED → Admin `REACTIVATE` → NTD PATCH lại | `SUSPEND` 200, công ty `SUSPENDED`, tin `PAUSED`, công ty không có trong `GET /companies`; NTD bật lại tin 403; sau `REACTIVATE` NTD bật lại 200 | BUG-COMP-05 | ✅ `HR.IntegrationTests/Common/BusinessFlowFixesIntegrationTests.cs::AdminKhoaDoanhNghiep_TinTamDungVaNtdKhongBatLaiDuoc` |

### 4.6 `GET /api/v1/companies/my/team` — permission `company:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `COMP-IT-027` | OWNER xem đội | OWNER + 1 RECRUITER | `200`, 2 thành viên, OWNER đứng đầu, `canManage = true`, `maxRecruiters` theo gói | [BR-09] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::GetMyTeam_Owner_Tra200DanhSach` |
| `COMP-IT-028` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::GetMyTeam_ChuaDangNhap_Tra401` |
| `COMP-IT-029` | Admin không thuộc công ty | Admin gọi | `403`, `COMPANY_REQUIRED` | [BR-09] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::GetMyTeam_AdminKhongThuocCongTy_Tra403` |

### 4.7 `POST /api/v1/companies/my/team` — permission `company:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `COMP-IT-030` | OWNER thêm thành viên | Gói PRO, body hợp lệ | `200`, DB có User + Employer RECRUITER + UserRole + UserPermission; `IEmailService` (fake) nhận 1 email | [BR-11] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostTeam_OwnerThemHopLe_Tra200VaTaoTaiKhoan` |
| `COMP-IT-031` | RECRUITER thêm | RECRUITER gọi | `403`, `TEAM_MANAGE_FORBIDDEN` | [BR-09] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostTeam_Recruiter_Tra403` |
| `COMP-IT-032` | Vượt hạn mức gói | Gói FREE đã đủ | `403`, `PLAN_RECRUITER_LIMIT_REACHED` | [BR-10] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostTeam_VuotHanMuc_Tra403` |
| `COMP-IT-033` | Email đã tồn tại | Email trùng user khác | `409`, `AUTH_EMAIL_ALREADY_EXISTS` | [BR-11] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostTeam_EmailTrung_Tra409` |
| `COMP-IT-034` | Validation | Email `"abc"` | `400`, `VALIDATION_FAILED` | [BR-11] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostTeam_EmailKhongHopLe_Tra400` |
| `COMP-IT-035` | Chưa đăng nhập | Không token | `401` | — | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::PostTeam_ChuaDangNhap_Tra401` |

### 4.8 `DELETE /api/v1/companies/my/team/{employerId}` — permission `company:update`

| ID | Tình huống | Setup / Request | Kỳ vọng | Ref | TT |
|----|------------|-----------------|---------|-----|----|
| `COMP-IT-036` | OWNER xoá RECRUITER | RECRUITER có phiên đăng nhập | `200`, `data = true`; DB Employer `deleted_at` ≠ null, User `is_active = 0`; phiên cũ của RECRUITER gọi API → `401` | [BR-12] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::DeleteTeam_OwnerXoaRecruiter_Tra200VaThuHoiPhien` |
| `COMP-IT-037` | Xoá OWNER | HR_MANAGER xoá OWNER | `400`, `TEAM_CANNOT_REMOVE` | [BR-12] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::DeleteTeam_XoaChu_Tra400` |
| `COMP-IT-038` | Thành viên công ty khác | OWNER công ty 30 xoá employer công ty 31 | `404`, `EMPLOYER_NOT_FOUND` | [BR-12] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::DeleteTeam_CongTyKhac_Tra404` |
| `COMP-IT-039` | RECRUITER xoá | RECRUITER gọi | `403`, `TEAM_MANAGE_FORBIDDEN` | [BR-09] | ✅ `HR.IntegrationTests/Companies/CompaniesControllerIntegrationTests.cs::DeleteTeam_Recruiter_Tra403` |

---

## 5. Frontend Tests

### 5.1 `companies.service.ts`

**File**: `frontend/src/app/core/services/companies.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `COMP-FE-001` | `getCompanies(params)` | `app/core/services/companies.service.spec.ts::getCompanies_WhenCalled_ShouldCallApiGetWithParams` | `api.get('/companies', { params })` | ✅ |
| `COMP-FE-002` | `getCompanyById(id)` | `app/core/services/companies.service.spec.ts::getCompanyById_WhenCalled_ShouldCallApiGetWithId` | `api.get('/companies/{id}')` | ✅ |
| `COMP-FE-003` | `updateCompany(id, data)` | `app/core/services/companies.service.spec.ts::updateCompany_WhenValidDto_ShouldCallApiPutWithPayload` | `api.put('/companies/{id}', { id, ...data })` | ✅ |
| `COMP-FE-004` | `followCompany(id)` | `app/core/services/companies.service.spec.ts::followCompany_WhenCalled_ShouldCallApiPostWithId` | `api.post('/companies/{id}/follow')` | ✅ |
| `COMP-FE-005` | `verifyCompany(id, action, taxCode)` | `verifyCompany_WhenCalled_ShouldPostActionAndTaxCode` | `api.post('/companies/{id}/verify', { action, taxCode })` | ✅ `frontend/src/app/core/services/companies.service.spec.ts::verifyCompany_WhenCalled_ShouldPostActionAndTaxCode` |
| `COMP-FE-006` | `getMyTeam()` | `getMyTeam_WhenCalled_ShouldSkipErrorToast` | `api.get('/companies/my/team', { headers: { 'X-Skip-Error-Toast': 'true' } })` | ✅ `frontend/src/app/core/services/companies.service.spec.ts::getMyTeam_WhenCalled_ShouldSkipErrorToast` |
| `COMP-FE-007` | `addRecruiter(data)` | `addRecruiter_WhenCalled_ShouldPostWithSkipSuccessToast` | `api.post('/companies/my/team', data, { headers: { 'X-Skip-Success-Toast': 'true' } })` | ✅ `frontend/src/app/core/services/companies.service.spec.ts::addRecruiter_WhenCalled_ShouldPostWithSkipSuccessToast` |
| `COMP-FE-008` | `removeRecruiter(employerId)` | `removeRecruiter_WhenCalled_ShouldDeleteWithSkipSuccessToast` | `api.delete('/companies/my/team/{employerId}', headers Skip-Success-Toast)` | ✅ `frontend/src/app/core/services/companies.service.spec.ts::removeRecruiter_WhenCalled_ShouldDeleteWithSkipSuccessToast` |
| `COMP-FE-009` | Mọi method | `companiesService_WhenApiRejects_ShouldPropagateError` | Lỗi từ `api` được ném tiếp (không nuốt lỗi) | ✅ `frontend/src/app/core/services/companies.service.spec.ts::companiesService_WhenApiRejects_ShouldPropagateError` |

---

## 6. End-to-End (Manual) Test Checklist

Tài khoản mẫu (mục 7): `admin@hr.test` (Super Admin), `owner@acme.test` (OWNER công ty ACME, id 30), `hrm@acme.test` (HR_MANAGER ACME), `rec@acme.test` (RECRUITER ACME), `owner@beta.test` (OWNER công ty BETA, id 31), `uv01@hr.test` (ứng viên). Mật khẩu chung `Test@123`.

### COMP-E2E-01 Cập nhật hồ sơ công ty [US-01, BR-01, BR-02, BR-03]
- [ ] Đăng nhập `owner@acme.test` → Hồ sơ doanh nghiệp.
- [ ] Sửa tên, website `https://acme.vn`, quy mô, ngành, địa chỉ, thêm Phúc lợi → Lưu.
- [ ] Mở trang công khai `/companies/30` bằng trình duyệt ẩn danh.
- [ ] Để trống Tên → Lưu; nhập Website `abc` → Lưu.
- **Kỳ vọng**: lưu thành công, trang công khai hiển thị dữ liệu mới; trường tuỳ chọn không sửa giữ nguyên; 2 ca lỗi hiển thị thông báo validation ngay dưới trường, dữ liệu không đổi.

### COMP-E2E-02 Không sửa được công ty khác [BR-01]
- [ ] Đăng nhập `owner@beta.test`, gửi `PUT /api/v1/companies/30` (DevTools/Postman) với body `id = 30`.
- **Kỳ vọng**: `403 COMPANY_FORBIDDEN_UPDATE`; dữ liệu ACME không đổi.

### COMP-E2E-03 Danh sách & lọc công ty [US-02, BR-05, BR-06]
- [ ] Khách mở `/companies`; tìm "acme" (chữ thường).
- [ ] Lọc ngành "Công nghệ thông tin", tỉnh "TP. Hồ Chí Minh"; chuyển trang.
- [ ] Admin đặt công ty BETA sang REJECTED (DB/màn hình kiểm duyệt) rồi tải lại danh sách.
- **Kỳ vọng**: tìm kiếm không phân biệt hoa thường/dấu; tổng số và số trang khớp kết quả lọc; BETA biến khỏi danh sách sau khi bị từ chối.

### COMP-E2E-04 Theo dõi công ty [US-03, BR-04]
- [ ] Khách bấm "Theo dõi" ở `/companies/30` → được chuyển tới đăng nhập.
- [ ] Đăng nhập `uv01@hr.test` → bấm "Theo dõi" → số người theo dõi +1, nút đổi "Đang theo dõi".
- [ ] Bấm lại → số người theo dõi −1.
- [ ] Đăng nhập `rec@acme.test` → nút Theo dõi không hiển thị (hoặc báo không có quyền).
- **Kỳ vọng**: đúng như từng bước; tải lại trang vẫn giữ trạng thái.

### COMP-E2E-05 Gửi và duyệt xác minh [US-04, US-05, BR-08]
- [ ] `owner@acme.test` gửi yêu cầu xác minh kèm MST `0101234567` → trạng thái "Chờ duyệt".
- [ ] `admin@hr.test` duyệt → huy hiệu "Đã xác minh" hiện trên trang công khai.
- [ ] Admin từ chối một công ty khác → huy hiệu biến mất, công ty ẩn khỏi danh sách.
- [ ] `owner@acme.test` gọi API verify với action `APPROVE` → `403 COMPANY_VERIFY_FORBIDDEN`.
- **Kỳ vọng**: như trên.

### COMP-E2E-06 Kiểm thử lại BUG-COMP-01 (đổi MST sau khi đã xác minh)
- [ ] ACME đang "Đã xác minh". `owner@acme.test` gửi yêu cầu xác minh lại với MST mới.
- **Kỳ vọng**: trạng thái "Chờ duyệt" và huy hiệu "Đã xác minh" KHÔNG còn hiển thị (`isVerified = false`) cho tới khi Admin duyệt lại.

### COMP-E2E-07 Kiểm thử lại BUG-COMP-02 (action không hợp lệ)
- [ ] `admin@hr.test` gọi `POST /api/v1/companies/30/verify` body `{"action":"FOO"}`.
- **Kỳ vọng**: `400 COMPANY_VERIFY_INVALID_ACTION`; trạng thái công ty không đổi.

### COMP-E2E-08 Quản lý đội tuyển dụng [US-06, BR-09, BR-10, BR-11, BR-12]
- [ ] `owner@acme.test` (gói PRO) → Đội tuyển dụng → Thêm `new.rec@acme.test`.
- [ ] Mở hộp thư (Mailpit/SMTP dev) → bấm "Đặt mật khẩu" → đặt mật khẩu → đăng nhập bằng tài khoản mới thành công, thấy dữ liệu ACME.
- [ ] Thêm lại cùng email → báo "Email đã được sử dụng".
- [ ] Chuyển gói FREE (hoặc dùng công ty BETA gói FREE) → thêm thành viên thứ 2 → báo vượt hạn mức, gợi ý nâng cấp.
- [ ] Xoá `new.rec@acme.test` trong khi tài khoản này đang đăng nhập ở trình duyệt khác → trình duyệt kia bị đăng xuất ở thao tác kế tiếp; không đăng nhập lại được.
- [ ] Thử xoá OWNER / xoá chính mình → nút bị ẩn hoặc báo lỗi.
- [ ] Đăng nhập `rec@acme.test` → không thấy nút Thêm/Xoá.
- **Kỳ vọng**: như từng bước; tin đăng/phỏng vấn do thành viên bị xoá tạo vẫn còn.

### COMP-E2E-09 Admin mở trang đội tuyển dụng
- [ ] `admin@hr.test` mở màn hình có mục đội tuyển dụng.
- **Kỳ vọng**: mục bị ẩn, không bật toast lỗi (API trả 403 `COMPANY_REQUIRED`, FE gửi `X-Skip-Error-Toast`).

---

### COMP-E2E-10 Duyệt doanh nghiệp kích hoạt NTD, khoá / mở khoá [BR-08, BUG-COMP-04, BUG-COMP-05]

- [ ] Đăng ký NTD mới (user `PENDING_APPROVAL`, badge "Chờ duyệt" ở quản lý người dùng)
- [ ] NTD gửi yêu cầu xác minh; Admin gọi `POST /companies/{id}/verify` `{action:"APPROVE"}`
- [ ] Admin gọi `{action:"SUSPEND"}`; NTD thử bật lại tin; mở trang danh sách công ty công khai
- [ ] Admin gọi `{action:"REACTIVATE"}`; NTD bật lại tin

**Kỳ vọng**: sau APPROVE tài khoản NTD hiển thị "Hoạt động"; sau SUSPEND tin đang đăng chuyển Tạm dừng, NTD không bật lại được (403), công ty biến khỏi danh sách công khai; sau REACTIVATE NTD bật lại tin được.

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `roles` | Super Admin, "Nhà tuyển dụng" (có RolePermission gồm `company:update`), Ứng viên (có `job:save`) |
| `users` | admin, owner ACME, hrm ACME, rec ACME, owner BETA, 2 ứng viên; 1 user đã bị khoá (`is_active = 0`) thuộc ACME |
| `companies` | ACME (id 30, VERIFIED, ngành CNTT, địa chỉ "Quận 7, TP. HCM"), BETA (id 31, PENDING, Hà Nội), 1 REJECTED, 1 SUSPENDED, 1 công ty `province_code = "HN"` (mã cũ), 1 công ty ngành tự do "Nuôi trồng Thủy Sản Đặc Biệt", 1 công ty đã xoá mềm |
| `employers` | OWNER/HR_MANAGER/RECRUITER cho ACME; OWNER cho BETA; 1 employer `company_id = null` |
| `company_subscriptions` | ACME gói PRO còn hạn; BETA không có gói (FREE) |
| `candidate_follows` | ứng viên 1 theo dõi ACME |
| `user_sessions`, `refresh_tokens` | 2 phiên còn hạn của rec ACME (cho ca xoá thành viên) |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ ca ⏳ mục 3 đã viết và pass; Handler + Validator module 100% line, ≥ 90% branch.
- [ ] Mọi endpoint mục 4 (8 endpoint) có ≥ 1 happy + 2 error path pass trên Testcontainers MySQL.
- [ ] BUG-COMP-01, BUG-COMP-02 đã sửa; ca 🐞 tương ứng chuyển ✅.
- [ ] 9 ca FE mục 5 pass.
- [ ] Checklist E2E mục 6 pass 100%.
- [ ] Code review bởi ít nhất 1 dev khác; không có `console.error` ở FE khi thao tác happy path.
- [ ] Các Open Question mục 9 đã có quyết định và cập nhật vào 01/03.

---

## 9. Open Questions

- [ ] **Ai được sửa hồ sơ / gửi xác minh?** 01-spec BR-01 chỉ cho OWNER/HR_MANAGER, code (`UpdateCompanyHandler.cs:53`, `VerifyCompanyCommand.cs:35`) cho mọi Employer của công ty (kể cả RECRUITER), trong khi quản lý đội chỉ OWNER/HR_MANAGER. Cần chốt; nếu theo spec thì thêm ca `UpdateCompany_RecruiterCapNhat_NemForbidden`, `VerifyCompany_RecruiterGuiYeuCau_NemForbidden`.
- [ ] **Validator Logo/Banner là giả lập**: rule kiểm tra chuỗi `large_file` / đuôi `.zip` thay vì định dạng và dung lượng thật (spec BR-02: ảnh jpg/png/webp, logo ≤ 2MB, banner ≤ 5MB). Message `CV_FILE_TOO_LARGE` cho logo là mã lỗi của module CV. Cần chuyển kiểm tra sang endpoint upload ảnh và đổi message.
- [ ] **Mã lỗi action không hợp lệ**: tài liệu đề xuất `COMPANY_VERIFY_INVALID_ACTION` (BadRequest) — chốt tên mã và đưa vào 03-api-contract.
- [ ] **Spec US-05 có hành động SUSPEND, REJECT kèm lý do, email thông báo; US-04 có thông báo cho Admin** — code chưa hỗ trợ (không lưu lý do, không gửi thông báo, không có action SUSPEND). Bổ sung tính năng hay sửa spec? → **Đã xử lý một phần 2026-12-28 (BUG-COMP-05): có action Admin SUSPEND / REACTIVATE; lý do khoá, email và thông báo cho Admin vẫn chưa có.**
- [ ] **Trang chi tiết công ty REJECTED/SUSPENDED** vẫn xem được qua `GET /companies/{id}` (danh sách thì ẩn). Có cần trả 404 cho khách không?
- [ ] **Theo dõi công ty → thông báo khi có tin mới** (01-spec US-03) chưa có trong code module này; xác nhận thuộc module Notifications.
- [ ] Email lời mời gửi kiểu "fire-and-forget" (`_ = SendEmailAsync`) — lỗi gửi mail bị nuốt, OWNER không biết. Có cần nút "Gửi lại lời mời"?
- [ ] `UpdateCompanyHandler` tải `Users.Include(Role)` nhưng không dùng (truy vấn thừa) — dọn code.
- [ ] `FollowedAt = DateTime.Now`, `DeletedAt = DateTime.Now` không qua `IDateTimeProvider` (nợ kỹ thuật chung).

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint trong `CompaniesController` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler/Validator trong `Companies/**` có unit test
- [ ] Mọi Business Rule mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi chuyển trạng thái xác minh (→ PENDING, → VERIFIED, → REJECTED, action sai) có test
- [ ] Manual E2E checklist cover hết user story chính (US-01 → US-06)
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản tái hiện | Hành vi đúng / Cách sửa | Test case | Trạng thái |
|----|--------|--------------------|-------------------|--------------------------|-----------|------------|
| `BUG-COMP-01` | Trung bình | `backend/src/HR.Application/Companies/Commands/VerifyCompany/VerifyCompanyCommand.cs:40-47` | Công ty VERIFIED (`IsVerified = true`) gửi REQUEST kèm MST mới → status `PENDING_VERIFICATION` nhưng `IsVerified` vẫn true → DTO và trang công khai vẫn hiển thị "Đã xác minh" với MST chưa được duyệt | Trong nhánh REQUEST đặt `company.IsVerified = false` | `COMP-UT-025`, `COMP-E2E-06` | Đã sửa |
| `BUG-COMP-02` | Trung bình | `backend/src/HR.Application/Companies/Commands/VerifyCompany/VerifyCompanyCommand.cs:48-59` | Admin gửi action `"FOO"` → không nhánh nào khớp, vẫn `SaveChanges` và trả 200 như thành công | Thêm nhánh `else throw new BadRequestException("COMPANY_VERIFY_INVALID_ACTION", ...)` trước khi lưu (hoặc validator `Action` ∈ {REQUEST, REQUEST_VERIFICATION, VERIFY, APPROVE, REJECT}) | `COMP-UT-026`, `COMP-IT-025`, `COMP-E2E-07` | Đã sửa |
| `BUG-COMP-03` | Thấp | `backend/src/HR.Application/Companies/Commands/UpdateCompany/UpdateCompanyValidator.cs:15` | Website kiểm bằng `Uri.TryCreate(..., UriKind.Absolute)`: trên Linux (môi trường production) `"/relative/path"` thành `file:///relative/path` hợp lệ; `ftp://`, `javascript:` cũng lọt | Chỉ nhận Uri tuyệt đối có scheme `http` / `https` | `COMP-UT-015` | Đã sửa |
| `BUG-COMP-04` | Trung bình | `Companies/Commands/VerifyCompany/VerifyCompanyCommand.cs` (nhánh APPROVE) | NTD tự đăng ký luôn ở `PENDING_APPROVAL`; không thao tác nào chuyển sang `ACTIVE` nên trạng thái "Chờ duyệt" tồn tại mãi | Khi Admin xác minh (APPROVE/VERIFY, hoặc mở khoá) chuyển mọi NTD `PENDING_APPROVAL` của công ty sang `ACTIVE`. Việc chặn NTD chưa được duyệt đã do điều kiện công ty `IsVerified` khi đăng / bật tin đảm nhận (không chặn đăng nhập để NTD còn gửi được yêu cầu xác minh) | `COMP-UT-078`…`080`, `COMP-IT-040`, `COMP-E2E-10` | Đã sửa |
| `BUG-COMP-05` | Trung bình | `VerifyCompanyCommand.cs`; `Jobs/Commands/ChangeJobStatus/ChangeJobStatusHandler.cs` | Trạng thái `SUSPENDED` có trong enum và bộ lọc danh sách công khai nhưng không thao tác nào đặt được | Thêm action Admin `SUSPEND` (→ `SUSPENDED`, `IsVerified = false`, tin PUBLISHED → PAUSED) và `REACTIVATE`/`UNSUSPEND` (→ `VERIFIED`); NTD của công ty bị khoá không gửi lại yêu cầu xác minh và không bật / gửi duyệt tin (`COMPANY_SUSPENDED`) | `COMP-UT-081`…`085`, `JOB-UT-152`…`154`, `COMP-IT-041`, `COMP-E2E-10` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | `COMP-UT-001`, `003`–`006` | `COMP-IT-009`, `012` | `COMP-E2E-01`, `02` |
| [BR-02] | `COMP-UT-010`–`017` | `COMP-IT-014` | `COMP-E2E-01` |
| [BR-03] | `COMP-UT-006`, `007` | `COMP-IT-009` | `COMP-E2E-01` |
| [BR-04] | `COMP-UT-030`, `032`–`034` | `COMP-IT-016`–`018` | `COMP-E2E-04` |
| [BR-05] | `COMP-UT-035`–`037` | `COMP-IT-001`, `002`, `004` | `COMP-E2E-03` |
| [BR-06] | `COMP-UT-039`–`043`, `046`–`052` | `COMP-IT-003` | `COMP-E2E-03` |
| [BR-07] | `COMP-UT-008`, `009`, `029`, `038`, `044`, `045`, `054`–`056` | `COMP-IT-005`, `006` | `COMP-E2E-04`, `05` |
| [BR-08] | `COMP-UT-019`–`028` | `COMP-IT-020`–`022`, `025` | `COMP-E2E-05`, `06`, `07` |
| [BR-09] | `COMP-UT-057`, `059`, `060`, `065`, `073` | `COMP-IT-027`, `029`, `031`, `039` | `COMP-E2E-08`, `09` |
| [BR-10] | `COMP-UT-057`, `058`, `066`, `067` | `COMP-IT-032` | `COMP-E2E-08` |
| [BR-11] | `COMP-UT-062`–`064`, `068`–`072` | `COMP-IT-030`, `033`, `034` | `COMP-E2E-08` |
| [BR-12] | `COMP-UT-061`, `074`–`077` | `COMP-IT-036`–`038` | `COMP-E2E-08` |
