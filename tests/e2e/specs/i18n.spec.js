// Chuyển giao diện sang tiếng Anh và về lại tiếng Việt.
const { test, expect } = require('@playwright/test');
const { login } = require('../helpers');

test('đổi ngôn ngữ VI ↔ EN', async ({ page }) => {
  await login(page, 'admin@demo.vn');
  await page.goto('/language?culture=en&returnUrl=/Admin/Users');
  await expect(page.locator('h1').first()).toHaveText(/Users/);
  await page.goto('/language?culture=vi&returnUrl=/Admin/Users');
  await expect(page.locator('h1').first()).toHaveText(/Người dùng/);
});
