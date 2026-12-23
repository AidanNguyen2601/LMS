// Quản trị: tạo/xoá nhóm người dùng, tải báo cáo tuân thủ CSV/Excel, xuất dữ liệu doanh nghiệp chạy nền.
const { test, expect } = require('@playwright/test');
const { login, submitConfirmed, expectPageOk } = require('../helpers');

test.beforeEach(async ({ page }) => { await login(page, 'admin@demo.vn'); });

test('tạo rồi xoá nhóm người dùng', async ({ page }) => {
  const name = `E2E nhóm ${Date.now()}`;
  await expectPageOk(page, '/Admin/Groups');
  await page.locator('form[action*="handler=Save"] [name="Name"]').fill(name);
  await Promise.all([page.waitForLoadState('load'), page.locator('form[action*="handler=Save"] button.btn-primary').click()]);
  await expect(page.locator('.alert-success')).toBeVisible();
  await page.locator('a.fw-semibold', { hasText: name }).click();
  await submitConfirmed(page, page.locator('form[action*="handler=Delete"] button'));
  await expect(page.locator('a.fw-semibold', { hasText: name })).toHaveCount(0);
});

test('báo cáo tuân thủ: xem, tải CSV và Excel', async ({ page }) => {
  await expectPageOk(page, '/Reports/Compliance');
  const csv = await page.request.get('/Reports/Compliance?handler=Csv');
  expect(csv.status()).toBe(200);
  const text = (await csv.body()).toString('utf8');
  expect(text.split('\n').length).toBeGreaterThan(1);
  const xlsx = await page.request.get('/Reports/Compliance?handler=Xlsx');
  expect(xlsx.status()).toBe(200);
  expect((await xlsx.body()).subarray(0, 2).toString()).toBe('PK');   // file Excel là zip
});

test('xuất dữ liệu doanh nghiệp chạy nền rồi tải về', async ({ page }) => {
  test.setTimeout(180_000);
  await expectPageOk(page, '/Admin/Export');
  const button = page.locator('form button.btn-primary');
  if (await button.isEnabled()) await submitConfirmed(page, button);
  const download = page.locator('a[href*="handler=Download"]').first();
  for (let i = 0; i < 40 && !(await download.count()); i++) { await page.waitForTimeout(3000); await page.reload(); }
  await expect(download).toBeVisible();
  const res = await page.request.get(await download.getAttribute('href'));
  expect(res.status()).toBe(200);
  expect((await res.body()).subarray(0, 2).toString()).toBe('PK');
});
