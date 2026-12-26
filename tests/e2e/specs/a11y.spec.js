// Khả năng truy cập (WCAG 2.1 AA) bằng axe: các trang chính không có lỗi mức nghiêm trọng/nặng
// (thiếu nhãn ô nhập, nút không có tên, tương phản màu thấp, ảnh thiếu mô tả, cấu trúc ARIA sai...).
const { test, expect } = require('@playwright/test');
const AxeBuilder = require('@axe-core/playwright').default;
const { login } = require('../helpers');

async function scan(page, path) {
  await page.goto(path);
  const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze();
  return r.violations.filter(v => v.impact === 'serious' || v.impact === 'critical')
    .map(v => `${path} — ${v.id} (${v.impact}): ${v.help} — ${v.nodes.slice(0, 3).map(n => n.target.join(' ')).join(' | ')}`);
}

test('trang đăng nhập', async ({ page }) => {
  const issues = await scan(page, '/Account/Login');
  expect(issues, issues.join('\n')).toEqual([]);
});

const pages = {
  'em@demo.vn': ['/', '/Learn/Catalog', '/Learn/MyLearning', '/Notifications', '/Account/Me', '/Account/Security'],
  'admin@demo.vn': ['/Admin/Users', '/Admin/Courses', '/Admin/Assignments', '/Reports/Compliance', '/Reports/Dashboard', '/Admin/Settings', '/Admin/Groups', '/Admin/Packages', '/Admin/Users/Import', '/Admin/Export', '/Admin/Audit', '/Admin/EmailTemplates', '/Admin/Departments'],
};
for (const [email, paths] of Object.entries(pages)) {
  test(`trang chính — ${email}`, async ({ page }) => {
    test.setTimeout(180_000);
    await login(page, email);
    const issues = [];
    for (const p of paths) issues.push(...await scan(page, p));
    expect(issues, issues.join('\n')).toEqual([]);
  });
}
