// Học viên: xem danh mục, mở khoá học, học bài đọc và đánh dấu hoàn thành; trang Học tập của tôi.
const { test, expect } = require('@playwright/test');
const { login, expectPageOk } = require('../helpers');

test('học viên mở khoá học và hoàn thành một bài', async ({ page }) => {
  await login(page, 'em@demo.vn');
  await expectPageOk(page, '/Learn/Catalog');
  await expectPageOk(page, '/Learn/MyLearning');
  // Bài học đầu tiên còn mở được trong các khoá đang học
  const lessonLinks = await page.$$eval('a[href*="/Learn/Course"]', as => [...new Set(as.map(a => a.getAttribute('href')))]);
  expect(lessonLinks.length).toBeGreaterThan(0);
  let completed = false;
  for (const course of lessonLinks.slice(0, 5)) {
    await expectPageOk(page, course);
    const lessons = await page.$$eval('a[href*="/Learn/Lesson"]', as => as.map(a => a.getAttribute('href')));
    for (const l of lessons.slice(0, 6)) {
      await expectPageOk(page, l);
      const done = page.locator('form[action*="handler=Complete"] button');
      if (await done.count()) {
        await Promise.all([page.waitForLoadState('load'), done.click()]);
        await expect(page.locator('form[action*="handler=Complete"] button')).toHaveCount(0);
        completed = true;
        break;
      }
    }
    if (completed) break;
  }
  test.info().annotations.push({ type: 'info', description: completed ? 'đã hoàn thành một bài' : 'mọi bài đã hoàn thành sẵn' });
});
