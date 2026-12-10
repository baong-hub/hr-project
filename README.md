# HR Portal — Hệ thống tìm việc & tuyển dụng

[![CI](https://github.com/baong-hub/hr-project/actions/workflows/ci.yml/badge.svg)](https://github.com/baong-hub/hr-project/actions/workflows/ci.yml)
[![CD](https://github.com/baong-hub/hr-project/actions/workflows/cd.yml/badge.svg?branch=main)](https://github.com/baong-hub/hr-project/actions/workflows/cd.yml)
[![Live demo](https://img.shields.io/badge/Live%20demo-hr--portal.olm--cirius.ts.net-2ea44f?logo=googlechrome&logoColor=white)](https://hr-portal.olm-cirius.ts.net)

**🌐 Dùng thử ngay:** **<https://hr-portal.olm-cirius.ts.net>**

Backend ASP.NET Core (.NET 10, Clean Architecture, MySQL) + Frontend React/Vite, đóng gói bằng Docker Compose.

## Chạy nhanh

```bash
cp .env.example .env          # điền JWT_KEY, ENCRYPTION_KEY, mật khẩu DB, ADMIN_SEED_PASSWORD...
docker compose up -d --build  # MySQL + API (127.0.0.1:5000) + Frontend (80/443)
```

Phát triển backend: `cd backend/src/HR.API && dotnet run` (Swagger tại `/swagger` ở môi trường Development).

## Kiểm thử

```bash
cd backend
dotnet test tests/HR.UnitTests          # unit test
dotnet test tests/HR.IntegrationTests   # integration/API test (cần Docker)
```

Postman collection, k6 và code coverage: xem [.docs/TESTING.md](.docs/TESTING.md).

## Tài liệu

| Chủ đề | Tài liệu |
|---|---|
| Kiến trúc | [.docs/ARCHITECTURE.md](.docs/ARCHITECTURE.md) |
| Phân quyền RBAC | [.docs/modules/rbac_permissions/README.md](.docs/modules/rbac_permissions/README.md) |
| Kiểm thử | [.docs/TESTING.md](.docs/TESTING.md) |
| CI/CD | [.docs/CICD.md](.docs/CICD.md) |
