# Mục lục Test Plan toàn dự án HR Portal

> Tổng hợp 22 file `05-test-plan.md` (mỗi module một file). Mỗi file là **đặc tả đích**: liệt kê đủ test case cần có,
> kỳ vọng luôn theo hành vi đúng. Khi triển khai chỉ đổi ký hiệu cột TT, không sửa nội dung ca.
>
> - Quy chuẩn viết: [`../module_templates/05-test-plan.GUIDE.md`](../module_templates/05-test-plan.GUIDE.md)
> - File mẫu: [`../module_templates/05-test-plan.template.md`](../module_templates/05-test-plan.template.md)
> - Cách chạy test và đo độ phủ: [`../TESTING.md`](../TESTING.md)
>
> Số liệu đếm tự động ngày 2026-12-23.

**Chú giải**: ✅ đã có test tự động · ⏳ chưa có test · 🐞 lỗi đã biết (test viết theo hành vi đúng, fail tới khi sửa code) · 🚫 không tự động hoá được.
Cột "Bug mở/tổng" lấy từ Phụ lục A của từng file.

## Thống kê theo module

| Module | Mã | Unit BE | Integration BE | Frontend | E2E (luồng) | ✅ | ⏳ | 🐞 | 🚫 | Bug mở/tổng |
|---|---|---|---|---|---|---|---|---|---|---|
| [authentication](authentication/05-test-plan.md) | `AUTH` | 168 | 67 | 26 | 14 | 257 | 0 | 0 | 4 | 0/14 |
| [users](users/05-test-plan.md) | `USER` | 80 | 50 | 15 | 9 | 145 | 0 | 0 | 0 | 0/12 |
| [rbac_permissions](rbac_permissions/05-test-plan.md) | `RBAC` | 127 | 55 | 15 | 8 | 197 | 0 | 0 | 0 | 0/12 |
| [user_settings](user_settings/05-test-plan.md) | `SET` | 27 | 21 | 10 | 3 | 58 | 0 | 0 | 0 | 0/1 |
| [jobs](jobs/05-test-plan.md) | `JOB` | 151 | 58 | 13 | 10 | 219 | 0 | 0 | 3 | 0/7 |
| [saved_jobs](saved_jobs/05-test-plan.md) | `SAVE` | 17 | 16 | 7 | 5 | 40 | 0 | 0 | 0 | 0/0 |
| [master_data](master_data/05-test-plan.md) | `MD` | 45 | 30 | 31 | 6 | 94 | 0 | 0 | 12 | 0/2 |
| [articles](articles/05-test-plan.md) | `ART` | 27 | 19 | 7 | 4 | 53 | 0 | 0 | 0 | 0/0 |
| [applications](applications/05-test-plan.md) | `APP` | 95 | 38 | 11 | 12 | 142 | 0 | 0 | 2 | 0/1 |
| [interviews](interviews/05-test-plan.md) | `INT` | 87 | 50 | 17 | 11 | 154 | 0 | 0 | 0 | 0/2 |
| [job_offers](job_offers/05-test-plan.md) | `OFFER` | 67 | 44 | 10 | 10 | 121 | 0 | 0 | 0 | 0/4 |
| [technical_tests](technical_tests/05-test-plan.md) | `TEST` | 84 | 44 | 18 | 12 | 146 | 0 | 0 | 0 | 0/3 |
| [companies](companies/05-test-plan.md) | `COMP` | 77 | 39 | 9 | 9 | 125 | 0 | 0 | 0 | 0/3 |
| [cv_profiles](cv_profiles/05-test-plan.md) | `CV` | 99 | 40 | 12 | 8 | 151 | 0 | 0 | 0 | 0/2 |
| [subscriptions](subscriptions/05-test-plan.md) | `SUB` | 77 | 23 | 7 | 9 | 107 | 0 | 0 | 0 | 0/3 |
| [contact](contact/05-test-plan.md) | `CONT` | 16 | 7 | 6 | 6 | 29 | 0 | 0 | 0 | 0/0 |
| [reports](reports/05-test-plan.md) | `RPT` | 64 | 26 | 11 | 7 | 101 | 0 | 0 | 0 | 0/4 |
| [log_activities](log_activities/05-test-plan.md) | `LOG` | 56 | 14 | 5 | 6 | 74 | 0 | 0 | 1 | 0/1 |
| [violation_reports](violation_reports/05-test-plan.md) | `VIO` | 29 | 17 | 5 | 7 | 51 | 0 | 0 | 0 | 0/4 |
| [notifications](notifications/05-test-plan.md) | `NOTI` | 39 | 18 | 13 | 6 | 70 | 0 | 0 | 0 | 0/3 |
| [messages](messages/05-test-plan.md) | `MSG` | 47 | 27 | 10 | 7 | 82 | 0 | 0 | 2 | 0/3 |
| [integrations](integrations/05-test-plan.md) | `INTG` | 71 | 41 | 11 | 9 | 122 | 0 | 0 | 1 | 0/8 |
| **Tổng** | | **1550** | **744** | **269** | **178** | **2538** | **0** | **0** | **25** | **0/89** |

## Thứ tự ưu tiên triển khai đề xuất

1. **Toàn bộ lỗi đã sửa: 88/88** (Cao 21, Trung bình 33, Thấp 34; cập nhật 2026-12-23). Mỗi lỗi kèm unit test và/hoặc integration test, xem Phụ lục A từng file, cột Trạng thái "Đã sửa".
   - Lỗi mới phát hiện khi viết integration test đợt này: `BUG-INTG-08` (behavior MediatR bị bỏ qua với lệnh không trả về giá trị → validator không chạy), `BUG-JOB-07` (ResponseCaching phía server làm bảng tin công khai trễ 30 giây), `BUG-RBAC-09`…`12`, `BUG-USER-12`, `BUG-VIO-04`.
   - Lưu ý: middleware trả mã chung `FORBIDDEN` cho mọi `ForbiddenException`, nên ca IT kiểm 403 khẳng định `FORBIDDEN` (mã chi tiết chỉ kiểm được ở unit test).
2. **Unit / Integration / Frontend: không còn ca ⏳ hay 🐞.** Các ca 🚫 (25) là ca không tự động hoá được (cần E2E, môi trường thật hoặc dịch vụ ngoài), lý do ghi ngay ở cột TT.
3. **E2E thủ công**: chạy checklist mục 6 của từng file trước mỗi lần release (chưa có E2E tự động).
4. **Giữ trạng thái xanh**: khi thêm tính năng, viết ca mới với ID tiếp theo và test tương ứng trước khi merge.

## Quy tắc cập nhật

- Viết test đúng **tên method** ghi trong cột TT ⏳, rồi đổi ⏳ → ✅ kèm `File::Method`.
- Sửa xong một lỗi: đổi các ca 🐞 liên quan → ✅ và cột Trạng thái của dòng BUG trong Phụ lục A → "Đã sửa".
- Tính năng mới: thêm ca mới với số ID tiếp theo, không đánh lại số cũ.
- Sau khi cập nhật, chạy lại bảng thống kê này (đếm theo cột TT của từng file).
