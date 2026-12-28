# Triển khai bản mới lên link public

Link public: https://hr-portal.olm-cirius.ts.net

## Thành viên: làm sao để bản mới lên link public?

Chỉ cần đưa code vào nhánh `main` (merge PR hoặc push). Không cần truy cập máy chủ.

1. Sửa code trên máy mình. Chạy thử bằng `docker compose up -d --build`; đây là bản thử riêng, không ảnh hưởng link public.
2. Push nhánh và mở PR vào `main`. **CI** chạy toàn bộ test.
3. Merge vào `main`. Workflow **CD** chạy lại CI, build image rồi đẩy lên GHCR, mất khoảng 10–15 phút.
4. Khi CD xanh, **máy chủ tự kéo bản mới** trong vòng khoảng 5 phút:
   - sao lưu CSDL;
   - khởi động lại `hr-api` và `hr-frontend`;
   - kiểm tra `/health/ready`.

Nếu CD đỏ (test hỏng), bản mới **không** được triển khai và link public giữ bản cũ.

Muốn triển khai lại commit mới nhất mà không có thay đổi gì: vào tab **Actions → CD → Run workflow** trên nhánh `main`.

## Cách hoạt động

```
push main ──► GitHub Actions: CI (test) ──► CD: build & push ghcr.io/baong-hub/hr-project/{hr-api,hr-frontend}:sha-<commit>
                                                          │
máy chủ (Task Scheduler, 5 phút/lần) ◄── hỏi API GitHub "lần CD thành công mới nhất trên main?" (chỉ đọc)
   └─ commit mới ─► sao lưu CSDL ─► kéo image sha-<commit> ─► docker compose -p hr up hr-api hr-frontend ─► kiểm tra health
                                                                                      └─ lỗi ─► quay về image commit trước
```

- GitHub **không** chạy được lệnh nào trên máy chủ: không mở SSH, không cài runner. Repo đang công khai, nên một self-hosted runner có thể bị PR từ fork lợi dụng.
- MySQL và các volume (`hr_mysql_data`, `hr_api_uploads`, `hr_api_recordings`) giữ nguyên qua mỗi lần triển khai.
- Bí mật của máy chủ (mật khẩu DB, JWT, SMTP…) nằm trong `%USERPROFILE%\hr-cd\.env` trên máy chủ, không có trong git.

## Dành cho người quản lý máy chủ

- **Cài đặt** (chỉ một lần): `powershell -ExecutionPolicy Bypass -File deploy\install-auto-deploy.ps1`
- **Trạng thái**:
  - `%USERPROFILE%\hr-cd\state\last-check` cho biết commit nào đã qua CD và commit nào đang chạy.
  - Nhật ký ở `%USERPROFILE%\hr-cd\logs\auto-deploy.log`.
- **Chạy ngay hoặc buộc triển khai lại**: `"C:\Program Files\Git\bin\bash.exe" ~/hr-cd/auto-deploy.sh --force`
- **Bản sao lưu CSDL** trước mỗi lần triển khai nằm ở `%USERPROFILE%\hr-cd\backups\`; giữ 14 bản gần nhất.
- **Sửa `.env`**: sửa `%USERPROFILE%\hr-cd\.env`, rồi chạy lại với `--force`.
- **Tạm dừng tự triển khai**: `Disable-ScheduledTask -TaskName 'HR Portal Auto Deploy'`; bật lại bằng `Enable-ScheduledTask`.
- Máy chủ phải đang đăng nhập Windows và Docker Desktop phải chạy. Nếu không, task sẽ chờ lượt sau.
