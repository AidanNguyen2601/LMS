// Cấu hình Playwright: chạy trong container mcr.microsoft.com/playwright (scripts/e2e.sh), gọi ứng dụng qua mạng docker-compose.
const { defineConfig } = require('@playwright/test');

module.exports = defineConfig({
  testDir: './specs',
  timeout: 120_000,
  expect: { timeout: 10_000 },
  workers: 1,                       // dùng chung dữ liệu demo: chạy tuần tự
  retries: process.env.CI ? 1 : 0,
  reporter: [['list'], ['html', { outputFolder: 'playwright-report', open: 'never' }]],
  use: {
    // Tên container (không dùng "web": Chromium coi "web" là tên miền cấp cao có sẵn HSTS → luôn ép sang https)
    baseURL: process.env.BASE_URL || 'http://lms-web:8080',
    viewport: { width: 1366, height: 900 },
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
});
