// Tải file lớn theo từng phần (8 MB) với thanh tiến trình, tự thử lại và nối tiếp khi mạng đứt.
// Dùng: <form data-chunk-upload data-course=".." data-lesson=".."> có input[type=file], .upload-progress (.progress-bar, .upload-label), nút .upload-cancel.
// Gói SCORM/xAPI: <form data-chunk-upload data-purpose="package"> (ô name="title" tuỳ chọn) — tải xong máy chủ nhập gói.
// Không có JS hoặc trình duyệt cũ: form vẫn gửi bình thường (multipart) nên không mất chức năng.
(function () {
    'use strict';
    const form = document.querySelector('form[data-chunk-upload]');
    if (!form || !window.File || !Blob.prototype.slice || !window.XMLHttpRequest) return;
    const input = form.querySelector('input[type=file]');
    const box = form.querySelector('.upload-progress');
    const bar = box.querySelector('.progress-bar');
    const label = box.querySelector('.upload-label');
    const cancelBtn = box.querySelector('.upload-cancel');
    const submitBtn = form.querySelector('button.upload-submit');
    const sleep = ms => new Promise(r => setTimeout(r, ms));
    let busy = false, aborted = false, currentXhr = null;

    const fmtSize = b => b >= 1073741824 ? (b / 1073741824).toFixed(2) + ' GB' : (b / 1048576).toFixed(1) + ' MB';
    const fmtTime = s => `${Math.floor(s / 60)}:${String(Math.round(s % 60)).padStart(2, '0')}`;

    function putChunk(url, blob, onProgress) {
        return new Promise((resolve, reject) => {
            const xhr = new XMLHttpRequest();
            currentXhr = xhr;
            xhr.open('PUT', url);
            xhr.setRequestHeader('X-CSRF-TOKEN', lms.csrf());
            xhr.setRequestHeader('Content-Type', 'application/octet-stream');
            xhr.upload.onprogress = e => { if (e.lengthComputable) onProgress(e.loaded); };
            xhr.onload = () => xhr.status >= 200 && xhr.status < 300 ? resolve() : reject(Object.assign(new Error(parseError(xhr)), { status: xhr.status }));
            xhr.onerror = () => reject(Object.assign(new Error(lms.t('Mất kết nối mạng.')), { status: 0 }));
            xhr.onabort = () => reject(Object.assign(new Error(lms.t('Đã huỷ.')), { status: -1 }));
            xhr.send(blob);
        });
    }
    function parseError(xhr) { try { const j = JSON.parse(xhr.responseText); return j.title || j.detail || lms.t('Lỗi {0}', xhr.status); } catch (e) { return lms.t('Lỗi {0}', xhr.status); } }

    async function upload(file) {
        const started = Date.now();
        const purpose = form.dataset.purpose || 'lesson';
        const start = await lms.api('POST', '/api/v1/admin/uploads', { fileName: file.name, size: file.size, purpose });
        const id = start.uploadId, chunk = start.chunkSize;
        let offset = 0, failures = 0;
        const show = sent => {
            const pct = Math.min(100, sent * 100 / file.size);
            bar.style.width = pct.toFixed(1) + '%';
            const sec = (Date.now() - started) / 1000, speed = sent / Math.max(sec, 1);
            label.textContent = `${pct.toFixed(0)}% — ${fmtSize(sent)} / ${fmtSize(file.size)}` + (sent > 0 ? ' · ' + lms.t('{0}/giây · còn {1}', fmtSize(speed), fmtTime((file.size - sent) / Math.max(speed, 1))) : '');
        };
        while (offset < file.size) {
            if (aborted) { try { await lms.api('DELETE', `/api/v1/admin/uploads/${id}`); } catch (e) { } throw new Error(lms.t('Đã huỷ.')); }
            const end = Math.min(offset + chunk, file.size);
            try {
                await putChunk(`/api/v1/admin/uploads/${id}?offset=${offset}`, file.slice(offset, end), loaded => show(offset + loaded));
                offset = end; failures = 0; show(offset);
            } catch (e) {
                if (e.status === -1) { aborted = true; continue; }
                // Chỉ thử lại khi lỗi mạng, lỗi máy chủ 5xx hoặc lệch vị trí/đứt phần; lỗi khác (định dạng, quyền...) báo ngay
                const retriable = e.status === 0 || e.status >= 500 || (e.status === 400 && /Sai vị trí|gián đoạn|kết nối khác|Wrong offset|interrupted|another connection/.test(e.message));
                if (!retriable) throw e;
                if (++failures > 6) throw new Error(lms.t('Mất kết nối quá lâu. Bấm "Tải lên" để thử lại.'));
                label.textContent = lms.t('Mất kết nối, thử lại lần {0}...', failures);
                await sleep(Math.min(15000, 1000 * failures * failures));
                try { offset = (await lms.api('GET', `/api/v1/admin/uploads/${id}`)).received; } catch (e2) { /* lần sau thử tiếp */ }
            }
        }
        label.textContent = lms.t('Đang xử lý file...');
        if (purpose === 'package') await lms.api('POST', `/api/v1/admin/uploads/${id}/package`, { title: form.querySelector('[name=title]')?.value || null });
        else await lms.api('POST', `/api/v1/admin/uploads/${id}/complete`, { courseId: form.dataset.course, lessonId: form.dataset.lesson });
    }

    window.addEventListener('beforeunload', e => { if (busy) { e.preventDefault(); e.returnValue = ''; } });
    cancelBtn.addEventListener('click', () => { aborted = true; if (currentXhr) currentXhr.abort(); });

    form.addEventListener('submit', async e => {
        const file = input.files[0];
        if (!file) return;
        e.preventDefault();
        if (busy) return;
        busy = true; aborted = false;
        box.hidden = false; bar.style.width = '0%'; bar.classList.remove('bg-danger');
        submitBtn.disabled = true; input.disabled = true;
        try {
            await upload(file);
            bar.style.width = '100%'; label.textContent = lms.t('Hoàn tất. Đang tải lại trang...');
            busy = false;
            location.reload();
        } catch (err) {
            busy = false;
            bar.classList.add('bg-danger');
            label.textContent = err.message || lms.t('Tải lên thất bại.');
            submitBtn.disabled = false; input.disabled = false;
        }
    });
})();
