// Kịch bản "giờ thi": nhiều nhân viên cùng vào thi lúc 9 giờ. Mỗi người ảo: đăng nhập, xem đề, bắt đầu, trả lời 10 câu (nghĩ 1–3 giây/câu), nộp, xem kết quả.
// Biến: EXAM_ID (Id đề "Thi đồng thời"), VUS (mặc định 300), RAMP (thời gian tăng tải, mặc định 30s), HOLD (mặc định 3m).
import http from 'k6/http';
import { check, sleep } from 'k6';
import { BASE, login, userFor } from './common.js';

const VUS = parseInt(__ENV.VUS || '300', 10);
export const options = {
  scenarios: {
    exam_rush: {
      executor: 'ramping-vus', startVUs: 0,
      stages: [{ duration: __ENV.RAMP || '30s', target: VUS }, { duration: __ENV.HOLD || '3m', target: VUS }, { duration: '20s', target: 0 }],
      gracefulRampDown: '60s',
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],                                   // lỗi < 1%
    'http_req_duration{name:PUT /attempts/{id}/answers}': ['p(95)<500'],
    'http_req_duration{name:POST /exams/{id}/attempts}': ['p(95)<1500'],
    'http_req_duration{name:POST /attempts/{id}/submit}': ['p(95)<1500'],
    http_req_duration: ['p(95)<1000'],
  },
};

export default function () {
  const examId = __ENV.EXAM_ID;
  const auth = login(userFor(__VU, __ITER, VUS));
  const info = http.get(`${BASE}/api/v1/exams/${examId}`, { ...auth, tags: { name: 'GET /exams/{id}' } });
  check(info, { 'xem đề 200': r => r.status === 200 });
  // Đang làm dở (lượt trước bị ngắt) thì làm tiếp lượt đó
  let attemptId = info.status === 200 ? info.json('inProgressAttemptId') : null;
  if (!attemptId) {
    const start = http.post(`${BASE}/api/v1/exams/${examId}/attempts`, null, { ...auth, tags: { name: 'POST /exams/{id}/attempts' } });
    if (!check(start, { 'bắt đầu thi 200': r => r.status === 200 })) return;
    attemptId = start.json('id');
  }
  const take = http.get(`${BASE}/api/v1/attempts/${attemptId}`, { ...auth, tags: { name: 'GET /attempts/{id}' } });
  if (!check(take, { 'lấy câu hỏi 200': r => r.status === 200 })) return;
  for (const q of take.json('questions')) {
    sleep(1 + Math.random() * 2);
    const pick = q.options[Math.floor(Math.random() * q.options.length)];
    const ans = http.put(`${BASE}/api/v1/attempts/${attemptId}/answers/${q.attemptQuestionId}`, JSON.stringify({ selected: [pick.id] }),
      { ...auth, tags: { name: 'PUT /attempts/{id}/answers' } });
    check(ans, { 'lưu câu trả lời 204': r => r.status === 204 });
  }
  const submit = http.post(`${BASE}/api/v1/attempts/${attemptId}/submit`, null, { ...auth, tags: { name: 'POST /attempts/{id}/submit' } });
  check(submit, { 'nộp bài 200': r => r.status === 200 });
  const result = http.get(`${BASE}/api/v1/attempts/${attemptId}/result`, { ...auth, tags: { name: 'GET /attempts/{id}/result' } });
  check(result, { 'xem kết quả 200': r => r.status === 200 });
  sleep(2);
}
