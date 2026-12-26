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

// Khả năng truy cập (WCAG): trình đọc màn hình cần biết mỗi ô nhập là gì.
// 1) Nhãn .form-label chưa gắn (thiếu for/id) → gắn với ô nhập ngay sau nó, hoặc ô duy nhất trong cùng khối.
// 2) Ô nhập/hộp chọn vẫn chưa có tên (bộ lọc không nhãn) → dùng chữ gợi ý: lựa chọn đầu tiên ("Mọi phòng ban") hoặc placeholder.
(function () {
    const FIELD = 'input:not([type=hidden]):not([type=submit]):not([type=button]),select,textarea';
    let seq = 0;
    function labelFields(root) {
        root.querySelectorAll('label.form-label:not([for])').forEach(label => {
            if (label.querySelector(FIELD)) return;
            const next = label.nextElementSibling;
            const scoped = label.parentElement ? label.parentElement.querySelectorAll(FIELD) : [];
            const field = next && next.matches(FIELD) ? next : scoped.length === 1 ? scoped[0] : null;
            if (!field || (field.labels && field.labels.length)) return;
            if (!field.id) field.id = 'lms-f' + (++seq);
            label.htmlFor = field.id;
        });
        root.querySelectorAll(FIELD).forEach(el => {
            if ((el.labels && el.labels.length) || el.hasAttribute('aria-label') || el.hasAttribute('aria-labelledby') || el.title) return;
            const text = el.tagName === 'SELECT' ? el.options[0]?.text : el.type === 'file' ? window.lms.t('Chọn file') : el.placeholder;
            if (text && text.trim()) el.setAttribute('aria-label', text.trim());
        });
    }
    // 3) Nút/link chỉ có biểu tượng (thùng rác, bút...) chưa có tên → đặt tên theo biểu tượng
    const ICON_NAMES = { 'bi-trash': 'Xoá', 'bi-pencil': 'Sửa', 'bi-x-lg': 'Đóng', 'bi-arrow-up': 'Lên', 'bi-arrow-down': 'Xuống', 'bi-three-dots': 'Thêm thao tác',
        'bi-download': 'Tải về', 'bi-box-arrow-down': 'Tải về', 'bi-filetype-csv': 'Tải về', 'bi-file-earmark-pdf': 'Tải về', 'bi-check2': 'Xác nhận', 'bi-arrow-repeat': 'Làm lại',
        'bi-box-arrow-right': 'Đăng xuất', 'bi-chevron-right': 'Xem', 'bi-shield-check': 'Xem' };
    function nameIconButtons(root) {
        root.querySelectorAll('button, a').forEach(el => {
            if (el.textContent.trim() || el.hasAttribute('aria-label') || el.title) return;
            const icon = el.querySelector('i.bi');
            const key = icon && [...icon.classList].find(c => ICON_NAMES[c]);
            if (key) el.setAttribute('aria-label', window.lms.t(ICON_NAMES[key]));
        });
    }
    window.lms = window.lms || {};
    window.lms.labelFields = labelFields;
    const run = () => { labelFields(document); nameIconButtons(document); };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', run);
    else run();
})();
