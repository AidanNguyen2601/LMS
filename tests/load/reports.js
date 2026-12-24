// Kịch bản "cuối tháng": nhiều cán bộ đào tạo cùng mở báo cáo tuân thủ TOÀN doanh nghiệp (10.000 người) và tải Excel.
// Đăng nhập một lần bằng admin@loadtest.vn (người có quyền xem báo cáo trong dữ liệu thử). Biến: VUS (mặc định 30), HOLD (mặc định 2m).
import http from 'k6/http';
import { check, sleep, fail } from 'k6';
import { BASE, PASSWORD } from './common.js';

const VUS = parseInt(__ENV.VUS || '30', 10);
export const options = {
  scenarios: { reports: { executor: 'ramping-vus', startVUs: 0, stages: [{ duration: '20s', target: VUS }, { duration: __ENV.HOLD || '2m', target: VUS }, { duration: '10s', target: 0 }] } },
  thresholds: {
    http_req_failed: ['rate<0.01'],
    'http_req_duration{name:GET /admin/reports/compliance}': ['p(95)<2000'],
    'http_req_duration{name:GET /admin/reports/compliance xlsx}': ['p(95)<5000'],
  },
};

export function setup() {
  const res = http.post(`${BASE}/api/v1/auth/token`, JSON.stringify({ tenant: 'loadtest', email: 'admin@loadtest.vn', password: PASSWORD }), { headers: { 'Content-Type': 'application/json' } });
  if (res.status !== 200) fail(`đăng nhập admin lỗi ${res.status}`);
  return { headers: { Authorization: `Bearer ${res.json('accessToken')}` } };
}

export default function (auth) {
  const r = http.get(`${BASE}/api/v1/admin/reports/compliance`, { ...auth, tags: { name: 'GET /admin/reports/compliance' } });
  check(r, { 'báo cáo 200': x => x.status === 200 });
  if (Math.random() < 0.15) {
    const x = http.get(`${BASE}/api/v1/admin/reports/compliance?format=xlsx`, { ...auth, tags: { name: 'GET /admin/reports/compliance xlsx' } });
    check(x, { 'Excel 200': y => y.status === 200 });
  }
  sleep(2 + Math.random() * 3);
}
