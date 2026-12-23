// Quản trị nền tảng (cần biến PLATFORM_ADMIN_PASSWORD; bỏ qua nếu không có).
const { test, expect } = require('@playwright/test');
const { login, expectPageOk } = require('../helpers');

test('quản trị nền tảng xem Theo dõi hệ thống và danh sách doanh nghiệp', async ({ page }) => {
  test.skip(!process.env.PLATFORM_ADMIN_PASSWORD, 'Chưa đặt PLATFORM_ADMIN_PASSWORD');
  await login(page, process.env.PLATFORM_ADMIN_EMAIL || 'admin@lms.local', { tenant: 'system', password: process.env.PLATFORM_ADMIN_PASSWORD });
  await expectPageOk(page, '/Platform/Monitor');
  await expect(page.locator('.card-header', { hasText: 'Job nền' })).toBeVisible();
  await expectPageOk(page, '/Platform/Tenants');
  await expect(page.locator('code', { hasText: /^demo$/ })).toBeVisible();
});
