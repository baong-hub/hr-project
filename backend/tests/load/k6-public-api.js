// Kiểm thử hiệu năng (Load Testing) các endpoint công khai của HR Portal bằng k6.
//
//   Smoke (CI, vài giây):   k6 run -e BASE_URL=http://localhost:5000 tests/load/k6-public-api.js
//   Load (50 VU, 30 giây):  k6 run -e BASE_URL=http://localhost:5000 -e PROFILE=load tests/load/k6-public-api.js
//
// Không chạy load test vào môi trường production. Kết quả đọc ở http_req_duration (p95, p99),
// http_req_failed (tỷ lệ lỗi) và http_reqs (request/giây).
import http from "k6/http";
import { check, group, sleep } from "k6";

const BASE_URL = __ENV.BASE_URL || "http://localhost:5000";
const PROFILE = __ENV.PROFILE || "smoke";

const profiles = {
  smoke: { vus: 2, duration: "10s" },
  load: { vus: 50, duration: "30s" },
};

export const options = {
  ...profiles[PROFILE],
  thresholds: {
    // Ngưỡng PASS/FAIL: vượt ngưỡng -> k6 trả exit code khác 0 -> pipeline CI fail
    http_req_failed: ["rate<0.01"],
    "http_req_duration{endpoint:jobs}": ["p(95)<800"],
    "http_req_duration{endpoint:plans}": ["p(95)<500"],
    checks: ["rate>0.99"],
  },
};

export default function () {
  group("Danh sách việc làm", () => {
    const res = http.get(`${BASE_URL}/api/v1/jobs?page=1&pageSize=10`, { tags: { endpoint: "jobs" } });
    check(res, {
      "jobs: status 200": (r) => r.status === 200,
      "jobs: có danh sách items": (r) => Array.isArray(r.json("data.items")),
    });
  });

  group("Gói dịch vụ", () => {
    const res = http.get(`${BASE_URL}/api/v1/subscriptions/plans`, { tags: { endpoint: "plans" } });
    check(res, { "plans: status 200": (r) => r.status === 200 });
  });

  group("Endpoint cần đăng nhập", () => {
    const res = http.get(`${BASE_URL}/api/v1/auth/me`, { tags: { endpoint: "me" }, responseCallback: http.expectedStatuses(401) });
    check(res, { "me: không token -> 401": (r) => r.status === 401 });
  });

  sleep(1);
}
