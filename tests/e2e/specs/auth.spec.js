// Đăng nhập, sai mật khẩu, đăng xuất (đăng nhập thật, không dùng lại phiên).
const { test, expect } = require('@playwright/test');
const { submitLogin } = require('../helpers');

test('sai mật khẩu hiện thông báo lỗi, không vào được', async ({ page }) => {
  await submitLogin(page, 'an@demo.vn', 'demo', 'sai-mat-khau-hoan-toan');
  await expect(page.locator('.alert-danger')).toBeVisible();
  await expect(page).toHaveURL(/\/Account\/Login/);
});

test('đăng nhập rồi đăng xuất', async ({ page }) => {
  await submitLogin(page, 'binh@demo.vn', 'demo', process.env.DEMO_PASSWORD || 'Demo@2026');
  await page.waitForURL(u => !u.pathname.startsWith('/Account/Login'));
  await page.locator('form[action*="/Account/Logout"]').evaluate(f => f.submit());
  await page.waitForURL(/\/Account\/Login/);
  await page.goto('/Learn/Catalog');
  await expect(page).toHaveURL(/\/Account\/Login/);   // hết phiên: bị đưa về trang đăng nhập
});
