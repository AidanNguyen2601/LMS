// Đi qua mọi trang liên kết được (chỉ GET, bỏ thao tác tải/đăng xuất) với vai trò quản trị và học viên: không trang nào lỗi máy chủ.
const { test, expect } = require('@playwright/test');
const { login } = require('../helpers');

const SKIP = /handler=|\/Account\/Logout|\/language|\/files\/|\/content\/|\/api\/|\/xapi\/|\/scim\/|\/certificates\/|\/Saml2|\.(pdf|csv|xlsx|zip)(\?|$)/i;

async function crawl(page, start, limit) {
  const seen = new Set(); const patterns = {}; const queue = [start]; const errors = [];
  while (queue.length && seen.size < limit) {
    const path = queue.shift();
    if (seen.has(path)) continue;
    seen.add(path);
    let res;
    try { res = await page.goto(path, { waitUntil: 'domcontentloaded', timeout: 20_000 }); } catch (e) { errors.push(`${path}: ${e.message.split('\n')[0]}`); continue; }
    if (!res) continue;
    if (res.status() >= 500) { errors.push(`${path}: HTTP ${res.status()}`); continue; }
    if (!(res.headers()['content-type'] || '').includes('text/html')) continue;
    const links = await page.$$eval('a[href]', as => as.map(a => a.getAttribute('href')));
    for (const h of links) {
      if (!h || !h.startsWith('/') || h.startsWith('//') || SKIP.test(h)) continue;
      const key = h.split('#')[0];
      const pat = key.replace(/[0-9a-f]{8}-[0-9a-f-]{27}/gi, 'G').replace(/=\d+/g, '=N');   // mỗi mẫu đường dẫn tối đa 2 lần
      patterns[pat] = (patterns[pat] || 0) + 1;
      if (patterns[pat] <= 2 && !seen.has(key)) queue.push(key);
    }
  }
  return { pages: seen.size, errors };
}

for (const [email, limit] of [['admin@demo.vn', 260], ['em@demo.vn', 80], ['truongphong.it@demo.vn', 80]]) {
  test(`không có trang lỗi máy chủ — ${email}`, async ({ page }) => {
    test.setTimeout(600_000);
    await login(page, email);
    const r = await crawl(page, '/', limit);
    console.log(`${email}: đã mở ${r.pages} trang`);
    expect(r.errors, r.errors.join('\n')).toEqual([]);
    expect(r.pages).toBeGreaterThan(10);
  });
}
