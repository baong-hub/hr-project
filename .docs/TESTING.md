# Kiểm thử phần mềm — HR Portal

> Áp dụng tài liệu "Hướng dẫn viết Unit Test" và "Hướng dẫn kiểm thử API". Mọi bộ test dưới đây chạy tự động trên CI (`.github/workflows/ci.yml`).

## 1. Kim tự tháp kiểm thử của dự án

| Tầng | Công cụ | Vị trí | Chạy |
|---|---|---|---|
| Unit test | xUnit, NSubstitute (mock), FluentAssertions, EF Core InMemory | `backend/tests/HR.UnitTests` | `dotnet test backend/tests/HR.UnitTests` |
| Integration / API test | `WebApplicationFactory<Program>` + Testcontainers MySQL (cần Docker) | `backend/tests/HR.IntegrationTests` | `dotnet test backend/tests/HR.IntegrationTests` |
| Frontend unit test | Vitest + jsdom (mock `api.service`) | `frontend/src/**/*.spec.ts` | `cd frontend && npm test` |
| API test qua HTTP thật | Postman collection + Newman | `backend/tests/api/postman` | xem mục 4 |
| Load test | k6 | `backend/tests/load/k6-public-api.js` | xem mục 5 |

## 2. Unit test

- Cấu trúc **Arrange – Act – Assert**, tên test `PhuongThuc_DieuKien_KetQua` (ví dụ `AssignUserRoles_NguoiCapThapDoiVaiTroNguoiCapCao_NemForbidden`).
- `[Fact]` cho một trường hợp, `[Theory] + [InlineData]` cho nhiều bộ dữ liệu / trường hợp biên.
- Chỉ mock phụ thuộc bên ngoài (`ICurrentUserService`, `ISessionValidationService`, `IPasswordHasher`...). Database dùng EF Core InMemory, mỗi test một database riêng (`Guid.NewGuid()`), nên test độc lập, không phụ thuộc thứ tự.
- Kiểm tra cả **trường hợp lỗi** và **hành động không được xảy ra** (ví dụ `DidNotReceive()`, dữ liệu không đổi sau khi bị từ chối).
- Dự án dùng **NSubstitute** thay cho Moq (cùng vai trò): `Substitute.For<T>()` ≈ `new Mock<T>().Object`, `x.Method().Returns(v)` ≈ `Setup(...).Returns(v)`, `Received(1)` ≈ `Verify(..., Times.Once)`.

Các nhóm test phân quyền: `Security/Authorization/*` (handler, policy provider, quy ước khai báo phân quyền cho mọi endpoint), `UserRoles/RbacCommandHandlersTests` (phân cấp vai trò, audit log, tăng phiên bản quyền thay vì đăng xuất, Least Privilege), `Security/RolePermissionHelperTests`.

### Frontend (Vitest)

- `npm test` chạy một lần (CI dùng lệnh này), `npm run test:watch` tự chạy lại khi sửa code.
- Cấu hình ở khối `test` trong `frontend/vite.config.ts`: môi trường `jsdom` để có `localStorage`, `window`.
- Mock API bằng `vi.mock('./api.service', ...)`, ép kiểu bằng `(api.get as Mock)`; import `describe/it/expect/vi` từ `'vitest'` (không bật globals).
- Windows + Git Bash: `cd /d/...` rồi `npm test` có thể báo `Cannot read properties of undefined (reading 'config')` do ký tự ổ đĩa `d:`/`D:` khác hoa thường làm Vitest bị nạp hai lần. Dùng `cd D:/Projects/HR/frontend` hoặc PowerShell.

## 3. Integration / API test (xUnit)

`HrApiFactory` khởi chạy toàn bộ API trong bộ nhớ (middleware, routing, authentication, `[RequirePermission]`, migration + `DataSeeder` thật) trên một container MySQL riêng; mỗi test gọi `ResetDatabaseAsync()` để tự tạo dữ liệu cần thiết.

- Đăng nhập trong test: `CreateClientForUserAsync(userId)` (claims giống token thật) hoặc đăng nhập thật qua `/api/v1/auth/login` và dùng JWT (xem `RoleChangeIntegrationTests`).
- `Authorization/RbacAuthorizationMatrixTests`: ma trận endpoint × vai trò (Khách / Ứng viên / NTD / Super Admin) — mỗi vai trò có ca **được phép** và **bị từ chối** (401/403).
- `Authorization/RoleChangeIntegrationTests`: đổi vai trò/quyền → token cũ bị từ chối (`X-Auth-Reason: permissions-changed`), refresh (không đăng nhập lại) nhận quyền mới, audit log, phân cấp vai trò.
- `Authorization/TenantIsolationIntegrationTests`: rò rỉ chéo doanh nghiệp.
- `Authorization/PermissionCatalogIntegrationTests`: mọi mã quyền dùng trong code đều có thật.
- `ApiSecurity/ApiSecurityIntegrationTests`: rate limit `429`, Swagger có Bearer JWT, kiểm tra Content-Type + cấu trúc JSON, `400` khi thiếu dữ liệu.

Lưu ý: `GET /api/v1/jobs` có response cache 30 giây — test gọi endpoint này nên dùng query string riêng để không dùng chung cache với test khác.

## 4. Kiểm thử thủ công & tự động bằng Postman / Swagger

**Swagger** (môi trường Development): chạy API rồi mở `http://localhost:5000/swagger` (hoặc cổng của `dotnet run`). Gọi `POST /api/v1/auth/login`, bấm **Authorize** và dán `accessToken` để thử các endpoint có phân quyền.

**Postman**: import `backend/tests/api/postman/HR-Portal.postman_collection.json` và environment `local.postman_environment.json`, điền `adminPassword` (mật khẩu `ADMIN_SEED_PASSWORD` của môi trường đang test) rồi chạy bằng Collection Runner. Collection tự tạo ứng viên mới mỗi lần chạy, lưu token vào biến và kiểm tra status code, cấu trúc JSON, thời gian phản hồi, các ca 401/403 theo vai trò, đăng xuất thu hồi token.

**Newman** (dòng lệnh, giống CI):

```bash
npx newman run backend/tests/api/postman/HR-Portal.postman_collection.json \
  -e backend/tests/api/postman/local.postman_environment.json \
  --env-var baseUrl=http://localhost:5000 --env-var adminPassword=<ADMIN_SEED_PASSWORD>
```

Không chạy collection vào môi trường production: collection tạo tài khoản ứng viên thử nghiệm.

## 5. Load test (k6)

```bash
k6 run -e BASE_URL=http://localhost:5000 backend/tests/load/k6-public-api.js                 # smoke: 2 VU, 10 giây
k6 run -e BASE_URL=http://localhost:5000 -e PROFILE=load backend/tests/load/k6-public-api.js  # 50 VU, 30 giây
```

Ngưỡng PASS: lỗi < 1%, p95 danh sách việc làm < 800 ms, p95 gói dịch vụ < 500 ms. CI chạy profile smoke sau Newman.

## 6. Code coverage

```bash
cd backend
dotnet test --collect:"XPlat Code Coverage" --results-directory ./TestResults
dotnet tool install -g dotnet-reportgenerator-globaltool
reportgenerator -reports:"TestResults/**/coverage.cobertura.xml" -targetdir:coverage-report \
  -classfilters:"-HR.Infrastructure.Migrations.*"
```

Coverage là chỉ số tham khảo để tìm code chưa được test, không phải mục tiêu. Trên CI, bảng tóm tắt coverage nằm ở trang Summary của lần chạy, báo cáo HTML nằm trong artifact `backend-test-results`.

## Thiết kế test case

Thiết kế test case cho toàn bộ 22 module nằm trong `.docs/modules/<module>/05-test-plan.md`. Bảng tổng hợp và thứ tự ưu tiên triển khai xem tại [modules/00-test-plan-index.md](modules/00-test-plan-index.md). Khi viết test mới, đặt đúng tên method ghi trong test plan, rồi đổi ký hiệu ⏳ thành ✅.
