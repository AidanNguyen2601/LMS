// Tiện ích chung cho kịch bản k6 (chạy bằng scripts/loadtest.sh, dữ liệu từ lệnh load-data create).
import http from 'k6/http';
import { check, fail } from 'k6';

export const BASE = __ENV.BASE_URL || 'http://lms-web:8080';
export const PASSWORD = __ENV.LOAD_PASSWORD;
export const USERS = parseInt(__ENV.LOAD_USERS || '10000', 10);   // u1..uN@loadtest.vn

/** Đăng nhập API bằng người dùng thứ n (u1 là trưởng phòng, kịch bản dùng từ u100 trở đi). Trả về header Authorization. */
export function login(n) {
  const res = http.post(`${BASE}/api/v1/auth/token`, JSON.stringify({ tenant: 'loadtest', email: `u${n}@loadtest.vn`, password: PASSWORD }),
    { headers: { 'Content-Type': 'application/json' }, tags: { name: 'POST /auth/token' } });
  if (!check(res, { 'đăng nhập 200': r => r.status === 200 })) fail(`đăng nhập u${n} lỗi ${res.status}: ${res.body && res.body.slice(0, 200)}`);
  return { headers: { Authorization: `Bearer ${res.json('accessToken')}`, 'Content-Type': 'application/json' } };
}

/** Người dùng riêng cho mỗi người dùng ảo + lượt lặp (không trùng giữa các VU). */
export function userFor(vu, iter, vus) {
  return 100 + ((iter * vus + vu) % (USERS - 100));
}
