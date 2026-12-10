# CI/CD với GitHub Actions — HR Portal

> Áp dụng tài liệu "Xây dựng quy trình CI/CD với GitHub Actions".

## 1. Luồng tổng quát

```
Pull Request / push develop ──> ci.yml
   ├─ backend      : restore → build → unit test → integration test (Testcontainers) → coverage
   ├─ frontend     : npm ci → lint → type-check & build
   ├─ api-tests    : docker compose (MySQL + API bản Production) → Newman → k6 smoke     (needs: backend)
   └─ docker-build : build thử image hr-api, hr-frontend (chỉ với PR)

Push main / tag vX.Y.Z ──> cd.yml
   ci (gọi lại ci.yml) ──needs──> build-and-push (GHCR) ──needs──> deploy (SSH, environment "production")
```

`needs: ci` bảo đảm image chỉ được build & đẩy khi **toàn bộ** kiểm thử đã PASS. Kết quả test (`.trx`), báo cáo coverage HTML, kết quả Newman (JUnit) và k6 được lưu thành artifact của mỗi lần chạy.

## 2. Image Docker

Image được đẩy lên GitHub Container Registry, dùng `GITHUB_TOKEN` nên **không cần khai báo secret nào** cho bước này:

- `ghcr.io/<owner>/<repo>/hr-api` và `ghcr.io/<owner>/<repo>/hr-frontend`
- Tag: `latest` (nhánh main), `sha-<commit>`, và `X.Y.Z`, `X.Y` khi push tag `vX.Y.Z`.

## 3. Triển khai lên máy chủ (tuỳ chọn)

Job `deploy` tự bỏ qua (kèm thông báo) cho tới khi khai báo đủ secrets. Thiết lập một lần:

1. Trên máy chủ: cài Docker + Docker Compose, clone repository vào `/opt/hr-project` (hoặc đường dẫn khác, khai báo ở biến `DEPLOY_PATH`), tạo file `.env` từ `.env.example` với bí mật thật.
2. GitHub → **Settings → Secrets and variables → Actions**:
   - Secrets: `SERVER_HOST`, `SERVER_USER`, `SERVER_SSH_KEY` (private key, **không** ghi vào workflow), tuỳ chọn `SERVER_PORT`.
   - Variables (tuỳ chọn): `DEPLOY_PATH`.
3. Tuỳ chọn: **Settings → Environments → production → Required reviewers** để duyệt thủ công trước mỗi lần deploy (Continuous Delivery thay vì Continuous Deployment).

Máy chủ kéo đúng image `sha-<commit>` vừa build (`docker-compose.prod.yml` thay `build:` bằng `image:`), khởi động lại và kiểm tra `/health`. Token kéo image là `GITHUB_TOKEN` của lần chạy, chỉ còn hiệu lực trong lúc job chạy.

Triển khai thủ công cùng cách:

```bash
IMAGE_REGISTRY=ghcr.io/<owner>/<repo> IMAGE_TAG=latest \
  docker compose -f docker-compose.yml -f docker-compose.prod.yml pull hr-api hr-frontend
IMAGE_REGISTRY=ghcr.io/<owner>/<repo> IMAGE_TAG=latest \
  docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d --no-build
```

## 4. Branch Protection (thiết lập trên GitHub)

**Settings → Branches → Add branch protection rule** cho `main`:

1. Bật **Require a pull request before merging** (và **Require approvals** nếu làm nhóm).
2. Bật **Require status checks to pass before merging**, chọn các check:
   - `Backend - build, unit & integration tests (.NET 10)`
   - `Frontend - lint & build (React + Vite)`
   - `API tests (Newman) & load smoke test (k6) tren Docker Compose`
   - `Kiem tra build Docker image (hr-api)`, `Kiem tra build Docker image (hr-frontend)`
3. Bật **Require branches to be up to date before merging**.

Quy trình làm việc: tạo nhánh feature → mở PR vào `main` → CI chạy, chặn merge nếu lỗi → merge → CD build, đẩy image và triển khai.

## 5. Secrets & biến môi trường

- Không ghi mật khẩu, khoá API, token vào workflow hay commit file `.env`.
- Job `api-tests` tự sinh `JWT_KEY`, `ENCRYPTION_KEY`, mật khẩu DB và `ADMIN_SEED_PASSWORD` ngẫu nhiên cho mỗi lần chạy (mật khẩu admin được mask trong log).

## 6. Lỗi thường gặp

| Tình huống | Cách xử lý |
|---|---|
| Integration test lỗi kết nối Docker | Runner phải có Docker (ubuntu-latest có sẵn); chạy local cần Docker Desktop đang bật |
| `api-tests` timeout khi `docker compose up --wait` | Xem bước "Log API khi that bai"; thường do thiếu biến môi trường bắt buộc hoặc migration lỗi |
| `denied` khi push image | Kiểm tra `permissions: packages: write` của job và quyền Actions của package trên GHCR |
| Deploy bị bỏ qua | Chưa khai báo đủ `SERVER_HOST`, `SERVER_USER`, `SERVER_SSH_KEY` |
| Máy chủ không kéo được image | Package GHCR riêng tư: deploy dùng token của lần chạy; kéo thủ công cần `docker login ghcr.io` bằng PAT có quyền `read:packages` |
