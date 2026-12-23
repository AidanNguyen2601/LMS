// Kịch bản "đầu tháng": nhiều nhân viên cùng mở ứng dụng xem khoá học bắt buộc sau khi nhận email nhắc. Mỗi người ảo: đăng nhập, trang của tôi,
// khoá của tôi, danh mục, mở một khoá, mở và hoàn thành một bài (nghĩ 2–5 giây giữa các bước). Biến: VUS (mặc định 200), HOLD (mặc định 3m).
import http from 'k6/http';
import { check, sleep } from 'k6';
import { BASE, login, userFor } from './common.js';

const VUS = parseInt(__ENV.VUS || '200', 10);
export const options = {
  scenarios: {
    browse: { executor: 'ramping-vus', startVUs: 0, stages: [{ duration: '30s', target: VUS }, { duration: __ENV.HOLD || '3m', target: VUS }, { duration: '20s', target: 0 }] },
  },
  thresholds: { http_req_failed: ['rate<0.01'], http_req_duration: ['p(95)<1000'] },
};

const think = () => sleep(2 + Math.random() * 3);

export default function () {
  const auth = login(userFor(__VU, __ITER, VUS));
  check(http.get(`${BASE}/api/v1/me`, { ...auth, tags: { name: 'GET /me' } }), { 'me 200': r => r.status === 200 });
  think();
  const mine = http.get(`${BASE}/api/v1/me/courses`, { ...auth, tags: { name: 'GET /me/courses' } });
  check(mine, { 'khoá của tôi 200': r => r.status === 200 });
  think();
  check(http.get(`${BASE}/api/v1/catalog`, { ...auth, tags: { name: 'GET /catalog' } }), { 'danh mục 200': r => r.status === 200 });
  think();
  const courses = mine.status === 200 ? mine.json() : [];
  if (!courses.length) return;
  const c = courses[Math.floor(Math.random() * courses.length)];
  const courseId = c.courseId;
  const detail = http.get(`${BASE}/api/v1/courses/${courseId}`, { ...auth, tags: { name: 'GET /courses/{id}' } });
  check(detail, { 'chi tiết khoá 200': r => r.status === 200 });
  think();
  const lessons = detail.status === 200 ? (detail.json('sections') || []).flatMap(s => s.lessons) : [];
  const lesson = lessons.find(l => l.unlocked && l.type === 3) || lessons.find(l => l.unlocked);   // 3 = bài đọc
  if (!lesson) return;
  const lid = lesson.id;
  check(http.get(`${BASE}/api/v1/courses/${courseId}/lessons/${lid}`, { ...auth, tags: { name: 'GET /courses/{id}/lessons/{id}' } }), { 'mở bài < 500': r => r.status < 500 });
  think();
  check(http.post(`${BASE}/api/v1/lessons/${lid}/complete`, null, { ...auth, tags: { name: 'POST /lessons/{id}/complete' } }), { 'hoàn thành bài < 500': r => r.status < 500 });
}
