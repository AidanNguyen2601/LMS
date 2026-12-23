// Phiên đăng nhập: hai thiết bị, xem danh sách, đăng xuất thiết bị kia từ xa → thiết bị đó bị đưa về trang đăng nhập.
const { test, expect } = require('@playwright/test');
const { submitLogin, submitConfirmed, DEMO_PASSWORD } = require('../helpers');

test('đăng xuất thiết bị khác từ xa', async ({ browser }) => {
  const a = await (await browser.newContext()).newPage();
  const b = await (await browser.newContext({ userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 Version/18.1 Mobile/15E148 Safari/604.1' })).newPage();
  for (const p of [a, b]) {
    await submitLogin(p, 'cuong@demo.vn', 'demo', DEMO_PASSWORD);
    await p.waitForURL(u => !u.pathname.startsWith('/Account/Login'));
  }
  await a.goto('/Account/Security');
  const card = a.locator('#sessions');
  await expect(card).toContainText('Thiết bị này');
  await expect(card).toContainText('Safari · iPhone');
  await submitConfirmed(a, card.locator('form[action*="handler=RevokeOthers"] button'));
  await expect(a.locator('.alert-success')).toBeVisible();
  await expect(a.locator('#sessions')).not.toContainText('Safari · iPhone');
  // Thiết bị B: lần mở trang tiếp theo bị đăng xuất
  await b.goto('/Learn/Catalog');
  await expect(b).toHaveURL(/\/Account\/Login/);
  // Thiết bị A vẫn dùng được
  await a.goto('/Learn/Catalog');
  await expect(a).not.toHaveURL(/\/Account\/Login/);
});
