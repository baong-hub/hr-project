# 05 — Test Plan: Nhật ký hoạt động & Trạng thái trực tuyến (Log Activities)

> **Purpose**: Đặc tả đích toàn bộ test case của phân hệ nhật ký audit (lịch sử thay đổi bản ghi, báo cáo nhật ký, thống kê tương tác), dòng thời gian trực tuyến của người dùng, cơ chế ghi log tự động (`ActivityLogBehavior` + `ActivityLogService`) và job dọn log. Dev chỉ viết test/sửa code theo tài liệu; khi xong đổi ký hiệu TT.
> **Owner**: Dev + QA
> **Prerequisites**: Chưa có `01-feature-spec.md` … `04-ui-spec.md`; test plan này là nguồn đặc tả hành vi (BR định nghĩa ở mục 2.1).
> **Phạm vi code**: `backend/src/HR.Application/LogActivities/**` (GetLogActivities, GetLogActivitiesReport, GetLogActivitiesStats, GetUserPresenceTimeline, `Jobs/CleanOldLogActivitiesJob`), `HR.Application/Common/Behaviors/ActivityLogBehavior.cs`, `HR.Infrastructure/Services/ActivityLogService.cs`, `HR.Infrastructure/Services/UserPresenceService.cs` (nguồn số tab trực tuyến); `HR.API/Controllers/LogActivitiesController.cs`; FE `frontend/src/app/core/services/logActivity.service.ts`. Log ghi trực tiếp trong `ModerateJob`, `PromoteJob`, `RespondJobOffer` thuộc test plan `jobs`/`job_offers`.

> **Chú giải TT**: ✅ đã có test · ⏳ chưa có test · 🐞 lỗi đã biết (BUG-xx) · 🚫 không tự động hoá được

---

## 1. Meta

| Field | Value |
|-------|-------|
| Module code | `LOG` |
| Version | 2.0 |
| Status | In Review |
| Author | Team IT |
| Last updated | 2026-12-17 |

---

## 2. Test scope & strategy

| Test type | Scope | Framework | Mandatory |
|-----------|-------|-----------|-----------|
| Unit (BE) | 4 query handler, `ActivityLogBehavior`, `ActivityLogService` (phần không phụ thuộc SQL thô), `CleanOldLogActivitiesJob`; DbContext = EF Core InMemory, mock `IUserPresenceService`, `IActivityLogService`, `ICurrentUserService`, `IDateTimeProvider`, `IHttpContextAccessor` | xUnit + FluentAssertions + NSubstitute | ✅ |
| Integration (BE) | 4 endpoint `GET /api/v1/log-activities[...]`; `ActivityLogService.GetEntitySnapshotAsync` (SQL thô, cần MySQL thật) | xUnit + `HrApiFactory` + Testcontainers MySQL | ✅ |
| Unit (FE) | `logActivityService` | Vitest | ✅ |
| E2E | Admin xem nhật ký, thống kê, trạng thái trực tuyến; người không phải Admin bị chặn | Manual theo mục 6 | ✅ (manual) |

**Coverage target**:
- Handler + Behavior + Job: 100% line, ≥ 90% branch. Nhánh không thể xảy ra (liệt kê, không cần test): `GetLogActivitiesReportQuery.cs:150-164` (tra `leadInfo`/`custInfo`/`taskInfo` luôn rỗng) và các nhánh `TryGetValue` trên `provincesDict`/`sourcesDict`/`refSourcesDict`/`occupationsDict`/`groupsDict`/`stagesDict` (luôn rỗng, dòng 83-88, 105-128) — xem mục 9.
- Integration: mỗi endpoint ≥ 1 happy + 2 error path (401, 403).

### 2.1 Quy tắc nghiệp vụ được kiểm thử

| BR | Mô tả | Nguồn |
|----|-------|-------|
| [BR-01] | Chỉ người có quyền `logactivity:view` (Admin) được xem nhật ký, thống kê và trạng thái trực tuyến; chưa đăng nhập → 401, thiếu quyền → 403. | `LogActivitiesController.cs:14-53` |
| [BR-02] | Lịch sử một bản ghi: lọc đúng `ModuleName` + `EntityId`, mới nhất trước; người thực hiện không có hoặc không có họ tên → "Hệ thống". | `GetLogActivitiesQuery.cs:23-38` |
| [BR-03] | Diễn giải thay đổi: UPDATE liệt kê trường có giá trị khác nhau (bỏ trường hệ thống UpdatedAt/UpdatedBy/CreatedAt/CreatedBy, ở báo cáo bỏ thêm dạng snake_case + deleted_at/is_deleted/is_active); CREATE thêm dòng "Hành động: Tạo mới dữ liệu"; DELETE thêm "Hiện hữu → Đã xóa"; JSON hỏng không làm lỗi API. | `GetLogActivitiesQuery.cs:46-103`, `GetLogActivitiesReportQuery.cs:214-292` |
| [BR-04] | Báo cáo nhật ký: lọc kết hợp module, hành động, người dùng, từ ngày, đến ngày; tìm kiếm theo tên người thực hiện (không phân biệt hoa thường) hoặc nội dung trước/sau (phân biệt hoa thường); sắp mới nhất trước; `page ≤ 0` → 1, `pageSize ≤ 0` → 20, `pageSize > 100` → 100. | `GetLogActivitiesReportQuery.cs:26-74` |
| [BR-05] | Báo cáo nhật ký: tên/mã bản ghi lấy từ dữ liệu đã lưu (`FullName`/`TaskName`, `LeadCode`/`CustomerCode`/`ManagementCode`/`TaskCode`), mặc định "Bản ghi #<id>"; giá trị hiển thị: rỗng/null → "trống", id người dùng → "id (Họ tên)", `gender` 1/2/khác → Nam/Nữ/Khác; hành động SEARCH liệt kê điều kiện và "Số lượng kết quả". | `GetLogActivitiesReportQuery.cs:90-193, 293-322` |
| [BR-06] | Thống kê N ngày gần nhất (mặc định 10, tính cả hôm nay): nhóm Xem = VIEW/SEARCH/LOGIN/LOGOUT/LOGIN_FAILED, Tạo = CREATE, Sửa = UPDATE/MERGE, Xoá = DELETE; thống kê theo người dùng sắp theo tổng giảm dần (vai trò đầu tiên, mặc định "Nhân viên"; log không có người dùng → "Hệ thống"); xu hướng theo phân hệ có N điểm theo ngày; lọc được theo `userId`. | `GetLogActivitiesStatsQuery.cs:53-155` |
| [BR-07] | Trạng thái trực tuyến: chỉ người dùng `IsActive`; trực tuyến lên trước rồi theo tên; tên trống → username; số tab từ `IUserPresenceService`. Khi chọn người dùng: lấy phiên đăng nhập trong khoảng ngày (mặc định hôm nay, "đến ngày" tính trọn ngày), mới nhất trước; thời lượng = Logout − Login; phiên chưa đóng trong ngày hôm nay tính tới hiện tại và lấy số tab hiện tại; phiên chưa đóng ở ngày đã qua tính tới cuối ngày được chọn (cả biểu đồ theo giờ lẫn thời lượng); `HourlyMaxTabs` 24 phần tử = số tab lớn nhất mỗi giờ. | `GetUserPresenceTimelineQuery.cs:56-175` |
| [BR-08] | Ghi log tự động (`ActivityLogBehavior`): chỉ áp dụng request `IAuditableCommand` với `SkipAudit = false`; bỏ qua lần tải đầu (`IsInitialLoad = true`) và SEARCH không có bộ lọc; UPDATE/DELETE chụp giá trị trước; CREATE/UPDATE chụp giá trị sau (CREATE lấy Id từ response); response `Success = false` không ghi; CREATE/UPDATE/DELETE/VIEW thiếu EntityId hợp lệ không ghi; lỗi khi ghi log không làm hỏng request. | `ActivityLogBehavior.cs:29-190` |
| [BR-09] | `ActivityLogService.LogAsync`: UPDATE cùng người dùng + cùng bản ghi trong 2 phút được gộp vào log cũ (cập nhật AfterValue, CreatedAt); IP lấy từ `X-Forwarded-For` (phần tử đầu) nếu có, không thì RemoteIp; phân tích User-Agent ra thiết bị/HĐH/trình duyệt; giá trị không phải JSON được bọc thành chuỗi JSON. Snapshot chỉ chạy khi tên bảng khớp `^[a-zA-Z0-9_]+$` (chống SQL injection) và bỏ cột hệ thống. | `ActivityLogService.cs:24-222` |
| [BR-10] | Lưu trữ: xoá log hoạt động quá 90 ngày; giữ tối đa 500.000 log (xoá log cũ nhất phần vượt); xoá log trực tuyến quá 30 ngày; chạy mỗi ngày một lần trong `HRBackgroundWorkerService`. | `CleanOldLogActivitiesJob.cs:11-55`, `HRBackgroundWorkerService.cs:50-57` |

### 2.2 Độ phủ hiện tại (unit + integration, 2026-12-17)

| Lớp | Line % | Ghi chú |
|-----|--------|---------|
| `GetLogActivitiesHandler` | 100% | |
| `GetLogActivitiesReportQueryHandler` | 95.5% | Phần thiếu là code chết (mục 9) |
| `GetLogActivitiesStatsQueryHandler` | 100% | |
| `GetUserPresenceTimelineQueryHandler` | 100% | Có BUG-LOG-01 dù phủ đủ dòng |
| `ActivityLogBehavior<,>` | 7.6% | Chưa có test; hiện không có request nào cài `IAuditableCommand` |
| `ActivityLogService` | 5.4% | Chưa có test |
| `CleanOldLogActivitiesJob` | 0% | Chưa có test |
| `UserPresenceService` | 0% | Chưa có test |
| `LogActivitiesController` | 40% | Chỉ có ma trận phân quyền cho `GET /log-activities` |

Khoảng trống: 4 handler đã phủ tốt; toàn bộ cơ chế ghi log (behavior + service), job dọn log và 3/4 endpoint chưa có test.

---

## 3. Unit Tests (Backend)

### 3.1 `GetLogActivitiesHandler`

**File**: `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `LOG-UT-001` | `GetLogActivities_LocTheoModuleVaBanGhi_SapXepMoiNhatTruoc` | Log của nhiều module/bản ghi | Chỉ log đúng ModuleName + EntityId, CreatedAt giảm dần; `Success = true` | [BR-02] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivities_LocTheoModuleVaBanGhi_SapXepMoiNhatTruoc` |
| `LOG-UT-002` | `GetLogActivities_KhongCoNguoiThucHienHoacKhongCoTen_HienThiHeThong` | Theory: UserId = null; người dùng không có FullName | `CreatedBy = "Hệ thống"` | [BR-02] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivities_KhongCoNguoiThucHienHoacKhongCoTen_HienThiHeThong` |
| `LOG-UT-003` | `GetLogActivities_CapNhat_LietKeTruongThayDoiVaBoQuaTruongHeThong` | UPDATE, before/after khác nhau ở vài trường + UpdatedAt | Changes chỉ chứa trường nghiệp vụ thay đổi, không có UpdatedAt/UpdatedBy/CreatedAt/CreatedBy; trường mới chỉ có ở after → OldValue "" | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivities_CapNhat_LietKeTruongThayDoiVaBoQuaTruongHeThong` |
| `LOG-UT-004` | `GetLogActivities_CapNhatDuLieuKhongHopLe_KhongCoThayDoi` | Theory: before JSON hỏng; before "null"; before ""; after null | Không ném lỗi, Changes rỗng | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivities_CapNhatDuLieuKhongHopLe_KhongCoThayDoi` |
| `LOG-UT-005` | `GetLogActivities_TaoMoiVaXoa_CoDongHanhDong` | 1 log CREATE, 1 log DELETE | CREATE: 1 dòng (Hành động, "", "Tạo mới dữ liệu"); DELETE: 1 dòng (Hành động, "Hiện hữu", "Đã xóa") | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivities_TaoMoiVaXoa_CoDongHanhDong` |
| `LOG-UT-006` | `GetLogActivities_KhongCoLog_TraDanhSachRong` | Không có log khớp | `Success = true`, `Data` rỗng (không 404) | [BR-02] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivities_KhongCoLog_TraDanhSachRong` |

### 3.2 `GetLogActivitiesReportQueryHandler`

**File**: `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `LOG-UT-007` | `GetLogActivitiesReport_CacBoLoc_KetHopDung` | 4 log khác module/hành động/người/ngày; lọc lần lượt ModuleName, Action, UserId, StartDate+EndDate, kết hợp 3 bộ lọc | Đúng tổng và đúng bản ghi; khoảng ngày bao gồm 2 mốc, sắp giảm dần | [BR-04] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_CacBoLoc_KetHopDung` |
| `LOG-UT-008` | `GetLogActivitiesReport_TimKiem_TheoTenNguoiDungHoacNoiDung` | Theory: "NGUYỄN" (tên, không phân biệt hoa thường) → [2,1]; "KhachA" (before) → [1]; "SauB" (after) → [2]; "khongtimthay" → [] | Đúng danh sách EntityId | [BR-04] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TimKiem_TheoTenNguoiDungHoacNoiDung` |
| `LOG-UT-009` | `GetLogActivitiesReport_PhanTrang_ChuanHoaThamSo` | Theory (page, size → page, size, số item): (0,0→1,20,5), (−1,−5→1,20,5), (2,2→2,2,2), (3,2→3,2,1), (1,500→1,100,5) | Meta và số item đúng | [BR-04] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_PhanTrang_ChuanHoaThamSo` |
| `LOG-UT-010` | `GetLogActivitiesReport_TrangHai_BoQuaCacBanGhiTrangDau` | 5 log, page 2 size 2 | Trả đúng 2 log thứ 3–4 theo thứ tự mới nhất | [BR-04] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TrangHai_BoQuaCacBanGhiTrangDau` |
| `LOG-UT-011` | `GetLogActivitiesReport_TenVaMaBanGhi_LayTuDuLieuDaLuuHoacMacDinh` | Theory 8 bộ: FullName+LeadCode; FullName+CustomerCode; chỉ ManagementCode; TaskName+TaskCode; JSON hỏng; mảng; "null"; null | Mã/tên đúng, mặc định "Bản ghi #7" | [BR-05] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TenVaMaBanGhi_LayTuDuLieuDaLuuHoacMacDinh` |
| `LOG-UT-012` | `GetLogActivitiesReport_TenBanGhi_UuTienGiaTriTruocRoiDenGiaTriSau` | Có cả BeforeValue và AfterValue chứa FullName khác nhau | Lấy tên từ BeforeValue | [BR-05] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TenBanGhi_UuTienGiaTriTruocRoiDenGiaTriSau` |
| `LOG-UT-013` | `GetLogActivitiesReport_KhongCoEntityId_KhongCoTenBanGhiVaAnhXaThietBi` | Log LOGIN không EntityId, không người dùng, có IP/thiết bị | EntityName/Code = null, CreatedBy "Hệ thống", IP/Device/OS/Browser được ánh xạ, Changes rỗng | [BR-05] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_KhongCoEntityId_KhongCoTenBanGhiVaAnhXaThietBi` |
| `LOG-UT-014` | `GetLogActivitiesReport_CapNhat_DinhDangGiaTriTheoLoaiTruong` | UPDATE nhiều trường (care_staff_id, assignee_id không có user, gender, null, updated_at, is_active, các *_id) | 12 thay đổi; "1 (Nguyễn An)"; id không có user giữ số; gender Nam/Nữ; null → "trống"; bỏ updated_at/is_active | [BR-03] [BR-05] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_CapNhat_DinhDangGiaTriTheoLoaiTruong` |
| `LOG-UT-015` | `GetLogActivitiesReport_CapNhatGiaTriKhongDoi_KhongTinhLaThayDoi` | before = after (gender = 3) | Changes rỗng | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_CapNhatGiaTriKhongDoi_KhongTinhLaThayDoi` |
| `LOG-UT-016` | `GetLogActivitiesReport_CapNhatJsonKhongHopLe_KhongCoThayDoi` | Theory: before "{loi"; before "null" | Không ném lỗi, Changes rỗng | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_CapNhatJsonKhongHopLe_KhongCoThayDoi` |
| `LOG-UT-017` | `GetLogActivitiesReport_TaoMoi_LietKeTruongBanDauVaBoQuaTruongHeThong` | CREATE có AfterValue gồm Id, created_at, trường nghiệp vụ, giá trị rỗng | Dòng "Tạo mới dữ liệu" + mỗi trường nghiệp vụ không rỗng một dòng; bỏ Id/trường hệ thống | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TaoMoi_LietKeTruongBanDauVaBoQuaTruongHeThong` |
| `LOG-UT-018` | `GetLogActivitiesReport_TaoMoiDuLieuKhongDocDuoc_ChiCoDongHanhDong` | Theory: AfterValue "{loi", "[1]", null | Chỉ có dòng "Tạo mới dữ liệu" | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TaoMoiDuLieuKhongDocDuoc_ChiCoDongHanhDong` |
| `LOG-UT-019` | `GetLogActivitiesReport_Xoa_CoDongDaXoa` | Log DELETE | 1 dòng "Hiện hữu → Đã xóa" | [BR-03] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_Xoa_CoDongDaXoa` |
| `LOG-UT-020` | `GetLogActivitiesReport_TimKiem_LietKeDieuKienVaSoKetQua` | Log SEARCH có `SearchConditions` object và `TotalRecords` | Mỗi điều kiện một dòng + "Số lượng kết quả: N bản ghi" | [BR-05] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TimKiem_LietKeDieuKienVaSoKetQua` |
| `LOG-UT-021` | `GetLogActivitiesReport_TimKiemKhongCoDieuKienHopLe_KhongCoThayDoi` | Theory: SearchConditions là chuỗi; JSON hỏng; null | Changes rỗng, không ném lỗi | [BR-05] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_TimKiemKhongCoDieuKienHopLe_KhongCoThayDoi` |
| `LOG-UT-022` | `GetLogActivitiesReport_GioiTinhKhongXacDinh_HienThiKhac` | UPDATE `gender` 1 → 9 | NewValue "Khác" | [BR-05] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesReport_GioiTinhKhongXacDinh_HienThiKhac` |

### 3.3 `GetLogActivitiesStatsQueryHandler`

**File**: `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `LOG-UT-023` | `GetLogActivitiesStats_DemTheoNhomHanhDong_ChiTrongSoNgayYeuCau` | 10 log trong 10 ngày gồm mọi loại hành động + 1 log cách 10 ngày | Total=10, View=5 (VIEW/SEARCH/LOGIN/LOGOUT/LOGIN_FAILED), Create=1, Update=2 (UPDATE/MERGE), Delete=1 | [BR-06] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesStats_DemTheoNhomHanhDong_ChiTrongSoNgayYeuCau` |
| `LOG-UT-024` | `GetLogActivitiesStats_ThongKeTheoNguoiDung_SapXepTheoTongVaDungVaiTro` | Log của 2 người dùng + log hệ thống | Sắp theo tổng giảm dần; vai trò đầu tiên hoặc "Nhân viên"; log không người dùng → "Hệ thống" | [BR-06] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesStats_ThongKeTheoNguoiDung_SapXepTheoTongVaDungVaiTro` |
| `LOG-UT-025` | `GetLogActivitiesStats_LocTheoNguoiDung_ChiDemLogCuaNguoiDo` | `UserId = An` | Total = 1, UserStats chỉ có An | [BR-06] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesStats_LocTheoNguoiDung_ChiDemLogCuaNguoiDo` |
| `LOG-UT-026` | `GetLogActivitiesStats_XuHuongPhanHe_GomModuleVaChiaTheoNgay` | `Days = 3`, log rải 3 ngày, module gộp phân hệ, module không thuộc phân hệ | 6 phân hệ đúng thứ tự; mỗi phân hệ 3 điểm, điểm đầu = hôm kia, điểm cuối = hôm nay | [BR-06] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesStats_XuHuongPhanHe_GomModuleVaChiaTheoNgay` |
| `LOG-UT-027` | `GetLogActivitiesStats_KhongTruyenSoNgay_MacDinh10Ngay` | `new GetLogActivitiesStatsQuery()`; log hôm nay và cách 9, 10 ngày | Đếm log hôm nay + cách 9 ngày, không đếm cách 10 ngày; `DailyTrend.Count = 10` | [BR-06] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetLogActivitiesStats_KhongTruyenSoNgay_MacDinh10Ngay` |

### 3.4 `GetUserPresenceTimelineQueryHandler`

**File**: `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `IUserPresenceService`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `LOG-UT-028` | `GetUserPresenceTimeline_TrangThai_OnlineTruocRoiTheoTenVaBoQuaNguoiBiKhoa` | 3 user hoạt động (1 online 3 tab), 1 user bị khoá; không chọn user | Người bị khoá không xuất hiện; online trước rồi theo tên; tên trống → username; vai trò mặc định "Nhân viên"; timeline/biểu đồ rỗng; không gọi `GetActiveTabCount` | [BR-07] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetUserPresenceTimeline_TrangThai_OnlineTruocRoiTheoTenVaBoQuaNguoiBiKhoa` |
| `LOG-UT-029` | `GetUserPresenceTimeline_NguoiDungDuocChon_TinhThoiLuongVaSoTabTheoGio` | 3 phiên đã đóng trong ngày đã qua + phiên ngoài khoảng + phiên người khác | Timeline [3,2,1]; phiên 1 = 6300 giây; tổng 2.75 giờ; HourlyMaxTabs 24 phần tử, mỗi giờ lấy số tab lớn nhất | [BR-07] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetUserPresenceTimeline_NguoiDungDuocChon_TinhThoiLuongVaSoTabTheoGio` |
| `LOG-UT-030` | `GetUserPresenceTimeline_PhienDangMoHomNay_LaySoTabHienTaiVaTinhDenBayGio` | Phiên mở 2 phút trước, không truyền ngày | Mặc định hôm nay; CurrentTabCount = 2; thời lượng 0–600 giây; biểu đồ phủ tới giờ hiện tại | [BR-07] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetUserPresenceTimeline_PhienDangMoHomNay_LaySoTabHienTaiVaTinhDenBayGio` |
| `LOG-UT-031` | `GetUserPresenceTimeline_PhienChuaDongTrongNgayCu_SoTabTinhDenCuoiNgay` | Phiên 22:00 ngày cách 3 hôm, chưa đóng | HourlyMaxTabs[22] = [23] = 2, [21] = 0; LogoutTime null | [BR-07] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetUserPresenceTimeline_PhienChuaDongTrongNgayCu_SoTabTinhDenCuoiNgay` |
| `LOG-UT-032` | `GetUserPresenceTimeline_PhienChuaDongTrongNgayCu_ThoiLuongTinhDenCuoiNgay` | Phiên 22:00 ngày cách 3 hôm, chưa đóng; chọn đúng ngày đó | `DurationSeconds` = 7199 (22:00 → 23:59:59), `TotalOnlineHoursToday` = 2.0; KHÔNG tính tới `DateTime.Now` (~3 ngày) | [BR-07] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetUserPresenceTimeline_PhienChuaDongTrongNgayCu_ThoiLuongTinhDenCuoiNgay` |
| `LOG-UT-033` | `GetUserPresenceTimeline_KhoangNhieuNgay_DenNgayTinhTronNgay` | StartDate = hôm kia, EndDate = hôm qua; phiên 23:30 hôm qua và 00:10 hôm nay | Lấy phiên 23:30 hôm qua, không lấy phiên hôm nay | [BR-07] | ✅ `HR.UnitTests/LogActivities/LogActivitiesCoverageTests.cs::GetUserPresenceTimeline_KhoangNhieuNgay_DenNgayTinhTronNgay` |

### 3.5 `ActivityLogBehavior<TRequest, TResponse>`

**File**: đề xuất `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs`   **Phụ thuộc mock**: `IActivityLogService`, `IApplicationDbContext`, `ICurrentUserService`, `ILogger<>`; request giả cài `IAuditableCommand`

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `LOG-UT-034` | `Handle_RequestKhongAuditable_ChiGoiNext` | Request thường | Gọi `next()` 1 lần; không gọi `IActivityLogService` | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_RequestKhongAuditable_ChiGoiNext` |
| `LOG-UT-035` | `Handle_SkipAudit_KhongGhiLog` | `SkipAudit = true` | Không gọi `LogAsync`, `GetEntitySnapshotAsync` | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_SkipAudit_KhongGhiLog` |
| `LOG-UT-036` | `Handle_LanTaiDau_KhongGhiLog` | Request có `IsInitialLoad = true` | Không ghi log | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_LanTaiDau_KhongGhiLog` |
| `LOG-UT-037` | `Handle_SearchKhongCoBoLoc_KhongGhiLog` | AuditAction SEARCH, chỉ có Page/PageSize | Không ghi log | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_SearchKhongCoBoLoc_KhongGhiLog` |
| `LOG-UT-038` | `Handle_SearchCoBoLoc_GhiDieuKienVaTongBanGhi` | SEARCH, Keyword = "java", response có `Data.Total = 7` | `LogAsync(module, null, "SEARCH", userId, null, afterValue)` với afterValue chứa `SearchConditions.Keyword = "java"`, `TotalRecords = 7`; không chứa Page/PageSize/IsInitialLoad | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_SearchCoBoLoc_GhiDieuKienVaTongBanGhi` |
| `LOG-UT-039` | `Handle_Update_ChupTruocVaSau` | UPDATE, EntityId = 5 | `GetEntitySnapshotAsync` gọi trước và sau `next()`; `LogAsync(..., 5, "UPDATE", userId, before, after)` | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_Update_ChupTruocVaSau` |
| `LOG-UT-040` | `Handle_Delete_ChiChupTruoc` | DELETE, EntityId = 5 | beforeValue có, afterValue = null | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_Delete_ChiChupTruoc` |
| `LOG-UT-041` | `Handle_CreateKhongCoEntityId_LayIdTuResponse` | CREATE, EntityId null; Theory response: `int 12`, `ApiResponse<int>(12)`, `ApiResponse<Dto{Id=12}>`, DTO `{Id=12}` | Ghi log với EntityId = 12, afterValue = snapshot bản ghi 12 | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_CreateKhongCoEntityId_LayIdTuResponse` |
| `LOG-UT-042` | `Handle_CreateKhongXacDinhDuocId_BoQuaVaCanhBao` | CREATE, response không có Id | Không gọi `LogAsync`, ghi `LogWarning` | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_CreateKhongXacDinhDuocId_BoQuaVaCanhBao` |
| `LOG-UT-043` | `Handle_ResponseThatBai_KhongGhiLog` | Response `ApiResponse.Success = false` | Không gọi `LogAsync`; trả nguyên response | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_ResponseThatBai_KhongGhiLog` |
| `LOG-UT-044` | `Handle_ChuaDangNhap_UserIdNull` | `UserId = 0` | `LogAsync` nhận `userId = null` | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_ChuaDangNhap_UserIdNull` |
| `LOG-UT-045` | `Handle_GhiLogLoi_VanTraResponse` | `LogAsync` ném Exception | Không ném ra ngoài; trả response của handler; ghi `LogError` | [BR-08] | ✅ `HR.UnitTests/LogActivities/ActivityLogBehaviorTests.cs::Handle_GhiLogLoi_VanTraResponse` |

### 3.6 `ActivityLogService`

**File**: đề xuất `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory), `IDateTimeProvider`, `IHttpContextAccessor` (`DefaultHttpContext`)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `LOG-UT-046` | `LogAsync_TaoMoi_LuuLogVoiThoiGianTuDateTimeProvider` | CREATE, không có HttpContext | 1 bản ghi, CreatedAt = `IDateTimeProvider.Now`, IP/Device/OS/Browser null | [BR-09] | ✅ `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs::LogAsync_TaoMoi_LuuLogVoiThoiGianTuDateTimeProvider` |
| `LOG-UT-047` | `LogAsync_CapNhatLapLaiTrong2Phut_GopVaoLogCu` | Đã có UPDATE cùng module/bản ghi/người dùng cách 1 phút | Không thêm bản ghi; AfterValue + CreatedAt của log cũ được cập nhật | [BR-09] | ✅ `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs::LogAsync_CapNhatLapLaiTrong2Phut_GopVaoLogCu` |
| `LOG-UT-048` | `LogAsync_CapNhatSau2PhutHoacNguoiKhac_TaoLogMoi` | Theory: log cũ cách 3 phút; log cũ của người khác | Thêm bản ghi mới | [BR-09] | ✅ `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs::LogAsync_CapNhatSau2PhutHoacNguoiKhac_TaoLogMoi` |
| `LOG-UT-049` | `LogAsync_CoXForwardedFor_LayIpDauTien` | Header `X-Forwarded-For: 1.2.3.4, 10.0.0.1` | `IpAddress = "1.2.3.4"` | [BR-09] | ✅ `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs::LogAsync_CoXForwardedFor_LayIpDauTien` |
| `LOG-UT-050` | `LogAsync_PhanTichUserAgent_DungThietBiHeDieuHanhTrinhDuyet` | Theory: Chrome/Windows 10 → (Computer, Windows 10/11, Chrome); iPhone Safari → (Mobile, iOS, Safari); Android tablet → (Tablet, Android, …); Edge; Cốc Cốc; Firefox/Linux; UA rỗng → (Unknown ×3) | Đúng bộ 3 giá trị | [BR-09] | ✅ `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs::LogAsync_PhanTichUserAgent_DungThietBiHeDieuHanhTrinhDuyet` |
| `LOG-UT-051` | `LogAsync_GiaTriKhongPhaiJson_BocThanhChuoiJson` | Theory: `"abc"` → `"\"abc\""`; `{"a":1}` giữ nguyên; "" → null | BeforeValue/AfterValue đúng | [BR-09] | ✅ `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs::LogAsync_GiaTriKhongPhaiJson_BocThanhChuoiJson` |
| `LOG-UT-052` | `GetEntitySnapshotAsync_TenBangKhongHopLe_TraNull` | moduleName = `"jobs; DROP TABLE users"` (DbContext InMemory/không phải relational) | Trả null, không thực thi SQL | [BR-09] | ✅ `HR.UnitTests/LogActivities/ActivityLogServiceTests.cs::GetEntitySnapshotAsync_TenBangKhongHopLe_TraNull` |

### 3.7 `CleanOldLogActivitiesJob`

**File**: đề xuất `HR.UnitTests/LogActivities/CleanOldLogActivitiesJobTests.cs`   **Phụ thuộc mock**: `IApplicationDbContext` (InMemory)

| ID | Test method | Kịch bản (Given / When) | Kỳ vọng (Then) | Ref | TT |
|----|-------------|--------------------------|----------------|-----|----|
| `LOG-UT-053` | `CleanLogsAsync_LogQua90Ngay_BiXoa` | Log cách 91 ngày và 89 ngày | Chỉ còn log 89 ngày | [BR-10] | ✅ `HR.UnitTests/LogActivities/CleanOldLogActivitiesJobTests.cs::CleanLogsAsync_LogQua90Ngay_BiXoa` |
| `LOG-UT-054` | `CleanLogsAsync_LogTrucTuyenQua30Ngay_BiXoa` | UserPresenceLog LoginTime cách 31 ngày và 29 ngày | Chỉ còn bản ghi 29 ngày | [BR-10] | ✅ `HR.UnitTests/LogActivities/CleanOldLogActivitiesJobTests.cs::CleanLogsAsync_LogTrucTuyenQua30Ngay_BiXoa` |
| `LOG-UT-055` | `CleanLogsAsync_KhongCoGiDeXoa_KhongGoiSaveChanges` | Toàn log mới | Không thay đổi dữ liệu | [BR-10] | ✅ `HR.UnitTests/LogActivities/CleanOldLogActivitiesJobTests.cs::CleanLogsAsync_KhongCoGiDeXoa_KhongGoiSaveChanges` |
| `LOG-UT-056` | `CleanLogsAsync_VuotGioiHanLuuTru_XoaLogCuNhat` | Giới hạn 500.000 không seed được trong unit → 🚫 ở mức unit | Chuyển sang `LOG-IT-012` (seed bằng SQL bulk) hoặc tách hằng số thành cấu hình để test với giới hạn nhỏ | [BR-10] | 🚫 Seed 500.001 bản ghi InMemory quá chậm |

---

## 4. Integration Tests (Backend)

**Setup**: `HrApiFactory` (WebApplicationFactory + Testcontainers MySQL), `ResetDatabaseAsync`; client theo vai trò từ DataSeeder (`logactivity:view` chỉ có ở vai trò quản trị); seed `log_activities` và `user_presence_logs` trực tiếp qua `WithDbAsync`. Thư mục đề xuất: `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs`. Lưu ý: controller trả thẳng `ApiResponse` của handler (`Ok(result)`).

### 4.1 `GET /api/v1/log-activities?moduleName=&entityId=` — permission `logactivity:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `LOG-IT-001` | Ma trận phân quyền | Ẩn danh → 401; ứng viên, NTD → 403; Super Admin → không 401/403/5xx | Như cột kỳ vọng | [BR-01] | ✅ `HR.IntegrationTests/Authorization/RbacAuthorizationMatrixTests.cs::Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen` |
| `LOG-IT-002` | Admin xem lịch sử bản ghi | Seed 2 log `Job`/1 (UPDATE, CREATE) + 1 log `Job`/2 | `200`, `data` có 2 phần tử, mới nhất trước, `changes` đúng | [BR-02] [BR-03] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogs_Admin_TraLichSuBanGhi` |
| `LOG-IT-003` | Thiếu tham số | `GET /api/v1/log-activities` (không moduleName) | `400` (model binding — `moduleName` bắt buộc với `[ApiController]`) | [BR-02] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogs_ThieuModuleName_TraVe400` |

### 4.2 `GET /api/v1/log-activities/report` — permission `logactivity:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `LOG-IT-004` | Lọc + phân trang | Seed 25 log; `?action=UPDATE&page=2&pageSize=10` | `200`, `data.meta.page = 2`, `pageSize = 10`, `total` = số log UPDATE | [BR-04] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogReport_LocVaPhanTrang_TraDung` |
| `LOG-IT-005` | Tìm kiếm tiếng Việt trên MySQL | `?search=nguyễn` (collation MySQL) | `200`, trả log của người dùng "Nguyễn …" | [BR-04] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogReport_TimTheoTenTiengViet_TraDung` |
| `LOG-IT-006` | Chưa đăng nhập | Ẩn danh | `401` | [BR-01] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogReport_ChuaDangNhap_TraVe401` |
| `LOG-IT-007` | Nhà tuyển dụng | Client NTD | `403` | [BR-01] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogReport_NhaTuyenDung_TraVe403` |

### 4.3 `GET /api/v1/log-activities/stats` — permission `logactivity:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `LOG-IT-008` | Thống kê 7 ngày | `?days=7` | `200`, `data.subsystemTrends[*].dailyTrend` có 7 phần tử | [BR-06] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogStats_Days7_TraXuHuong7Ngay` |
| `LOG-IT-009` | Chưa đăng nhập / ứng viên | Ẩn danh; ứng viên | `401`; `403` | [BR-01] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetLogStats_KhongCoQuyen_TraVe401Hoac403` |

### 4.4 `GET /api/v1/log-activities/presence` — permission `logactivity:view`

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `LOG-IT-010` | Xem dòng thời gian người dùng | Seed 2 phiên đã đóng hôm qua; `?selectedUserId=<id>&startDate=<hôm qua>&endDate=<hôm qua>` | `200`, `data.selectedUserTimeline` 2 phần tử, `hourlyMaxTabs` 24 phần tử | [BR-07] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetPresence_NguoiDungDuocChon_TraDongThoiGian` |
| `LOG-IT-011` | Chưa đăng nhập / NTD | Ẩn danh; NTD | `401`; `403` | [BR-01] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetPresence_KhongCoQuyen_TraVe401Hoac403` |

### 4.5 Ghi log & dọn log trên MySQL thật

| ID | Tình huống | Setup / Request | Kỳ vọng (status, error.code, DB) | Ref | TT |
|----|------------|-----------------|----------------------------------|-----|----|
| `LOG-IT-012` | Giới hạn 500.000 log | Seed 500.010 log bằng `INSERT … SELECT` (CreatedAt trong 90 ngày), chạy `CleanOldLogActivitiesJob.CleanLogsAsync()` | Còn đúng 500.000 bản ghi, 10 bản ghi cũ nhất bị xoá | [BR-10] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::CleanLogs_VuotGioiHan_XoaLogCuNhat` |
| `LOG-IT-013` | Snapshot bản ghi | Seed 1 tin `jobs`; gọi `ActivityLogService.GetEntitySnapshotAsync("jobs", id)` | JSON chứa các cột của bản ghi, không chứa created_at/updated_at/deleted_at/is_active | [BR-09] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetEntitySnapshot_BangHopLe_TraJsonBoCotHeThong` |
| `LOG-IT-014` | Snapshot chống SQL injection | `GetEntitySnapshotAsync("jobs where 1=1;--", 1)` | Trả null, bảng `jobs` không đổi | [BR-09] | ✅ `HR.IntegrationTests/LogActivities/LogActivitiesControllerIntegrationTests.cs::GetEntitySnapshot_TenBangDocHai_TraNull` |

---

## 5. Frontend Tests

### 5.1 `logActivity.service.ts`

**File**: đề xuất `frontend/src/app/core/services/logActivity.service.spec.ts`

| ID | Method | Test case | Kỳ vọng | TT |
|----|--------|-----------|---------|----|
| `LOG-FE-001` | `getLogReport(params)` | Gọi với bộ lọc | `api.get('/log-activities/report', { params })`, trả `response.data.data` | ✅ `frontend/src/app/core/services/logActivity.service.spec.ts::getLogReport_WhenCalled_ShouldReturnPagedData` |
| `LOG-FE-002` | `getLogStats(days, userId)` | Không truyền `days` | `params = { days: 10, userId: undefined }` | ✅ `frontend/src/app/core/services/logActivity.service.spec.ts::getLogStats_WhenNoDays_ShouldDefaultTo10` |
| `LOG-FE-003` | `getUserPresenceTimeline(id, start, end)` | Có đủ tham số | `api.get('/log-activities/presence', { params: { selectedUserId, startDate, endDate } })` | ✅ `frontend/src/app/core/services/logActivity.service.spec.ts::getUserPresenceTimeline_WhenCalled_ShouldPassParams` |
| `LOG-FE-004` | `logout()` | Gọi | `api.post('/auth/logout')`, trả `data.data` | ✅ `frontend/src/app/core/services/logActivity.service.spec.ts::logout_WhenCalled_ShouldPostAuthLogout` |
| `LOG-FE-005` | `getLogReport(params)` | API trả 403 | Promise reject | ✅ `frontend/src/app/core/services/logActivity.service.spec.ts::getLogReport_WhenForbidden_ShouldReject` |

---

## 6. End-to-End (Manual) Test Checklist

### LOG-E2E-01 Admin xem báo cáo nhật ký [BR-01, BR-04, BR-05]
- [ ] Đăng nhập `admin@hr.local`, mở trang Nhật ký hoạt động
- [ ] Lọc theo hành động "UPDATE", người dùng, khoảng ngày; tìm "nguyễn"
- [ ] Chuyển trang, đổi cỡ trang 50
- **Kỳ vọng**: Kết quả đúng bộ lọc, mới nhất trước; mỗi dòng có IP/thiết bị/trình duyệt; chi tiết UPDATE liệt kê trường thay đổi với giá trị dễ đọc ("trống", "Nam/Nữ", "id (Họ tên)").

### LOG-E2E-02 Lịch sử thay đổi của một tin tuyển dụng [BR-02, BR-03]
- [ ] Admin duyệt (moderate) tin #X, sau đó mở lịch sử của tin #X
- **Kỳ vọng**: Có log mới nhất ở đầu, người thực hiện = tên Admin; log không có người thực hiện hiển thị "Hệ thống".

### LOG-E2E-03 Thống kê tương tác [BR-06]
- [ ] Mở tab thống kê, chọn 7 ngày rồi lọc 1 người dùng
- **Kỳ vọng**: Tổng = Xem + Tạo + Sửa + Xoá; biểu đồ phân hệ có 7 điểm; lọc người dùng chỉ còn số liệu của người đó.

### LOG-E2E-04 Trạng thái trực tuyến và kiểm thử lại BUG-LOG-01 [BR-07]
- [ ] Tài khoản `candidate@hr.local` mở 2 tab → Admin xem danh sách trực tuyến
- [ ] Đóng trình duyệt không đăng xuất từ hôm trước (hoặc sửa `logout_time = NULL` cho 1 phiên hôm qua), Admin chọn người dùng đó với ngày hôm qua
- **Kỳ vọng**: Người dùng online hiển thị đầu danh sách với 2 tab; phiên chưa đóng hôm qua có thời lượng tính tới 23:59:59 hôm đó, tổng giờ trực tuyến không vượt 24 giờ.

### LOG-E2E-05 Phân quyền [BR-01]
- [ ] Đăng nhập NTD và ứng viên, truy cập URL trang nhật ký và gọi `GET /api/v1/log-activities/report`
- **Kỳ vọng**: Không thấy menu; API trả 403; chưa đăng nhập trả 401.

### LOG-E2E-06 Dọn log định kỳ [BR-10]
- [ ] Trên môi trường dev, chèn log cách 100 ngày và presence log cách 40 ngày; khởi động lại API, chờ vòng chạy đầu của `HRBackgroundWorkerService`
- **Kỳ vọng**: Các bản ghi quá hạn bị xoá; log trong hạn còn nguyên; console API có thông báo bước "dọn log hoạt động cũ" không lỗi.

---

## 7. Test Data Seed

| Entity | Record |
|--------|--------|
| `users` / `roles` | Admin (có `logactivity:view`), 2 người dùng nội bộ có họ tên ("Nguyễn An", "Trần Bình"), 1 người dùng không họ tên, 1 người dùng bị khoá, 1 NTD, 1 ứng viên |
| `log_activities` | ≥ 25 bản ghi: đủ hành động VIEW/SEARCH/LOGIN/LOGOUT/LOGIN_FAILED/CREATE/UPDATE/MERGE/DELETE; nhiều module; có/không EntityId; có/không UserId; Before/After JSON hợp lệ và hỏng; IP/thiết bị; CreatedAt rải 0–100 ngày |
| `user_presence_logs` | Phiên đã đóng hôm qua, phiên đang mở hôm nay, phiên chưa đóng của ngày đã qua, phiên cách 40 ngày |
| `jobs` | 1 tin để kiểm tra snapshot |

---

## 8. Acceptance Criteria (Definition of Done)

- [ ] Toàn bộ unit test mục 3 pass; Handler/Behavior/Service/Job 100% line (trừ code chết ở mục 2), ≥ 90% branch
- [ ] Toàn bộ integration test mục 4 pass; 4 endpoint đều có happy + 401 + 403
- [ ] FE spec mục 5 pass
- [ ] Manual E2E mục 6 pass 100%
- [ ] BUG-LOG-01 đã sửa, test 🐞 chuyển ✅
- [ ] Không có `console.error` trên FE khi thao tác happy path
- [ ] Code được ít nhất 1 dev khác review

---

## 9. Open Questions

- [ ] **Code chết trong báo cáo nhật ký** (`GetLogActivitiesReportQuery.cs:77-79, 83-88, 150-164`): các từ điển `leadInfo`/`custInfo`/`taskInfo`/`provincesDict`… luôn rỗng (di sản CRM). Xoá đi (handler đạt 100%) hay nạp dữ liệu thật của HR (jobs, companies, candidates)?
- [ ] **Phân hệ thống kê là của CRM**: `GetLogActivitiesStatsQuery.cs:115-123` dùng leads/customers/lead_tasks/call_center…, log của HR (jobs, job_offers…) không thuộc phân hệ nào; email mặc định `system@his.vn`. Cần định nghĩa lại danh sách phân hệ HR — khi chốt, cập nhật `LOG-UT-026`.
- [ ] **`ActivityLogBehavior` chưa được dùng**: không request nào cài `IAuditableCommand` → cơ chế audit tự động không chạy; log hiện chỉ được ghi tay ở `ModerateJob`, `PromoteJob`, `RespondJobOffer`. Có gắn audit cho các command quan trọng (đổi trạng thái đơn, xoá tin, phân quyền) không?
- [ ] `GetLogActivitiesStatsQuery.Days` không có giới hạn: `days=0`/âm trả xu hướng rỗng, `days` rất lớn có thể làm `AddDays` tràn → 500. Đề xuất validator 1–90.
- [ ] `GetEntitySnapshotAsync` nuốt mọi exception (`catch (Exception) {}`) — thuộc nợ kỹ thuật chung "22 khối catch rỗng" (xem test plan integrations).
- [ ] FE `logActivity.service.ts` chưa được trang nào import (không có màn hình nhật ký trong React) — có cần xây trang hay bỏ service? E2E mục 6 giả định có trang.
- [ ] Handler dùng `DateTime.Now`/`DateTime.Today` thay vì `IDateTimeProvider` → test phụ thuộc giờ máy.

---

## 10. Checklist hoàn thành

- [ ] Mọi endpoint của `LogActivitiesController` có ít nhất 1 happy + 2 error integration test
- [ ] Mọi Handler, Behavior, Service, Job trong phạm vi có unit test
- [ ] Mọi BR trong mục 2.1 có ít nhất 1 test verify (Phụ lục B)
- [ ] Mọi lỗi ở Phụ lục A có test 🐞 tương ứng
- [ ] Manual E2E checklist cover hết luồng chính
- [ ] Definition of Done rõ ràng, đo được

---

## Phụ lục A. Lỗi đã biết

| Mã | Mức độ | Vị trí (file:dòng) | Kịch bản | Hành vi đúng / Cách sửa | Test case liên quan | Trạng thái |
|----|--------|--------------------|----------|--------------------------|---------------------|-----------|
| `BUG-LOG-01` | Trung bình | `backend/src/HR.Application/LogActivities/Queries/GetUserPresenceTimeline/GetUserPresenceTimelineQuery.cs:148` | Phiên không có `LogoutTime` ở ngày đã qua: biểu đồ theo giờ dừng ở cuối ngày (dòng 126) nhưng `DurationSeconds` lại tính tới `DateTime.Now` → thời lượng nhiều ngày, tổng giờ trực tuyến "ảo" | Dùng `actualLogoutTime` cho cả thời lượng: `duration = (int)(actualLogoutTime - log.LoginTime).TotalSeconds` | `LOG-UT-032`, `LOG-E2E-04` | Đã sửa |

---

## Phụ lục B. Truy vết BR → Test case

| BR | Unit | Integration | E2E |
|----|------|-------------|-----|
| [BR-01] | — | `LOG-IT-001`, `LOG-IT-006`, `LOG-IT-007`, `LOG-IT-009`, `LOG-IT-011` | `LOG-E2E-05` |
| [BR-02] | `LOG-UT-001`, `LOG-UT-002`, `LOG-UT-006` | `LOG-IT-002`, `LOG-IT-003` | `LOG-E2E-02` |
| [BR-03] | `LOG-UT-003`, `LOG-UT-004`, `LOG-UT-005`, `LOG-UT-014` … `LOG-UT-019` | `LOG-IT-002` | `LOG-E2E-02` |
| [BR-04] | `LOG-UT-007` … `LOG-UT-010` | `LOG-IT-004`, `LOG-IT-005` | `LOG-E2E-01` |
| [BR-05] | `LOG-UT-011` … `LOG-UT-014`, `LOG-UT-020`, `LOG-UT-021`, `LOG-UT-022` | — | `LOG-E2E-01` |
| [BR-06] | `LOG-UT-023` … `LOG-UT-027` | `LOG-IT-008` | `LOG-E2E-03` |
| [BR-07] | `LOG-UT-028` … `LOG-UT-033` | `LOG-IT-010` | `LOG-E2E-04` |
| [BR-08] | `LOG-UT-034` … `LOG-UT-045` | — | — |
| [BR-09] | `LOG-UT-046` … `LOG-UT-052` | `LOG-IT-013`, `LOG-IT-014` | — |
| [BR-10] | `LOG-UT-053` … `LOG-UT-056` | `LOG-IT-012` | `LOG-E2E-06` |
