// Tiện ích chung: gọi API kèm mã chống giả mạo (X-CSRF-TOKEN) cho request dùng cookie; dịch chữ do JS tạo; hộp xác nhận data-confirm.

// Từ điển chữ JS (chỉ có khi giao diện tiếng Anh): trang nhúng <script type="application/json" id="lms-i18n"> — xem JsStrings.cs.
const lmsI18n = (() => {
    try { return JSON.parse(document.getElementById('lms-i18n')?.textContent || '{}'); } catch { return {}; }
})();

window.lms = {
    /** Dịch câu tiếng Việt (khoá trong SharedResource.en.resx); {0}, {1}... thay bằng tham số. Chưa có bản dịch → giữ nguyên. */
    t(text, ...args) {
        let s = lmsI18n[text] ?? text;
        args.forEach((a, i) => { s = s.split('{' + i + '}').join(String(a)); });
        return s;
    },
    csrf: () => document.querySelector('meta[name="csrf-token"]')?.content || '',
    async api(method, url, body, opts = {}) {
        const res = await fetch(url, {
            method,
            credentials: 'same-origin',
            keepalive: !!opts.keepalive,
            headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': lms.csrf() },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        if (!res.ok) {
            let msg = res.statusText;
            try { msg = (await res.json()).title || msg; } catch { }
            throw new Error(msg);
        }
        return res.status === 204 ? null : res.json().catch(() => null);
    },
};

// <form data-confirm="Câu hỏi?"> hoặc <button data-confirm="..."> (nút gửi form): hỏi lại trước khi gửi.
// Câu hỏi nằm trong thuộc tính HTML nên bộ dịch trang tự dịch sang tiếng Anh.
document.addEventListener('submit', e => {
    const msg = e.submitter?.dataset.confirm || e.target.dataset?.confirm;
    if (msg && !confirm(msg)) { e.preventDefault(); e.stopImmediatePropagation(); }
}, true);
