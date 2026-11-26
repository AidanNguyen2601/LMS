// Tiện ích chung: gọi API kèm mã chống giả mạo (X-CSRF-TOKEN) cho request dùng cookie.
window.lms = {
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
