// Tiện ích chung cho các kịch bản kiểm thử.
const { expect } = require('@playwright/test');

const DEMO_PASSWORD = process.env.DEMO_PASSWORD || 'Demo@2026';
// Đăng nhập giới hạn 10 lần/phút mỗi địa chỉ IP: mỗi tài khoản chỉ đăng nhập một lần, các kịch bản sau dùng lại cookie phiên.
const sessions = new Map();

async function submitLogin(page, email, tenant, password) {
  for (let attempt = 0; ; attempt++) {
    const res = await page.goto('/Account/Login');
    let limited = res?.status() === 429;
    if (!limited) {
      const form = page.locator('form:has(input[type=password])');
      await form.locator('input[name="TenantCode"]').fill(tenant);
      await form.locator('input[type=email]').fill(email);
      await form.locator('input[type=password]').fill(password);
      const [post] = await Promise.all([
        page.waitForResponse(r => r.request().method() === 'POST' && new URL(r.url()).pathname.startsWith('/Account/Login')),
        form.locator('button[type=submit], button.btn-primary').first().click(),
      ]);
      limited = post.status() === 429;
      if (!limited) return;
    }
    // Trang đăng nhập giới hạn 10 lượt/phút mỗi IP (bảo vệ dò mật khẩu): chờ hết cửa sổ rồi thử lại
    if (attempt >= 2) throw new Error('Đăng nhập bị giới hạn tốc độ liên tục');
    await page.waitForTimeout(61_000);
  }
}

/** Đăng nhập (mặc định doanh nghiệp demo), dùng lại phiên đã có của tài khoản này nếu còn hiệu lực. */
async function login(page, email, { tenant = 'demo', password = DEMO_PASSWORD } = {}) {
  const key = `${tenant}|${email}`;
  if (sessions.has(key)) {
    await page.context().addCookies(sessions.get(key));
    await page.goto('/');
    if (!new URL(page.url()).pathname.startsWith('/Account/Login')) return;
  }
  await submitLogin(page, email, tenant, password);
  await page.waitForURL(u => !u.pathname.startsWith('/Account/Login'));
  sessions.set(key, await page.context().cookies());
}

/** Bấm nút gửi form có hỏi xác nhận (data-confirm dùng confirm() của trình duyệt). */
async function submitConfirmed(page, button) {
  page.once('dialog', d => d.accept());
  await Promise.all([page.waitForLoadState('load'), button.click()]);
}

/** Trang mở được: mã < 400 (không lỗi máy chủ, không bị chặn quyền). */
async function expectPageOk(page, path) {
  const res = await page.goto(path);
  expect(res, path).not.toBeNull();
  expect(res.status(), `${path} trả về ${res.status()}`).toBeLessThan(400);
  return res;
}

module.exports = { login, submitLogin, submitConfirmed, expectPageOk, DEMO_PASSWORD };
