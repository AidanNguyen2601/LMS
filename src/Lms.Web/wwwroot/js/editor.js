// Trình soạn thảo văn bản định dạng tối giản (không thư viện ngoài).
// Dùng: <textarea data-rich-editor name="..."></textarea> + <script src="~/js/editor.js"></script>
// HTML gửi lên luôn được lọc lại ở máy chủ (IHtmlSanitizer), nên editor chỉ cần tiện cho người soạn.
(function () {
    'use strict';
    const buttons = [
        ['bold', 'type-bold', 'Đậm (Ctrl+B)'], ['italic', 'type-italic', 'Nghiêng (Ctrl+I)'], ['underline', 'type-underline', 'Gạch chân (Ctrl+U)'],
        ['|'], ['h2', 'type-h2', 'Tiêu đề lớn'], ['h3', 'type-h3', 'Tiêu đề nhỏ'], ['p', 'paragraph', 'Đoạn văn thường'],
        ['|'], ['insertUnorderedList', 'list-ul', 'Danh sách chấm'], ['insertOrderedList', 'list-ol', 'Danh sách số'], ['blockquote', 'quote', 'Trích dẫn'],
        ['|'], ['image', 'image', 'Chèn ảnh (PNG, JPG, GIF, WebP ≤ 5 MB)'], ['table', 'table', 'Chèn bảng'], ['|'], ['link', 'link-45deg', 'Chèn liên kết'], ['unlink', 'link-break', 'Bỏ liên kết'], ['removeFormat', 'eraser', 'Xoá định dạng'],
        ['|'], ['undo', 'arrow-counterclockwise', 'Hoàn tác (Ctrl+Z)'], ['redo', 'arrow-clockwise', 'Làm lại (Ctrl+Y)'],
    ];
    const looksHtml = s => /<(p|br|div|h[1-6]|ul|ol|li|strong|b|em|i|u|a|blockquote|img|table)\b/i.test(s);
    const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
    const plainToHtml = s => s.trim() === '' ? '' : s.replace(/\r/g, '').trim().split(/\n\s*\n/)
        .map(p => '<p>' + p.trim().split('\n').map(esc).join('<br>') + '</p>').join('');


    // Thu nhỏ ảnh PNG/JPEG quá lớn (cạnh dài > 1600 px) trước khi tải lên để tiết kiệm dung lượng; chỉ dùng bản nhỏ khi thật sự nhẹ hơn
    async function shrink(file) {
        const MAX = 1600;
        if (!/^image\/(png|jpeg)$/.test(file.type) || !window.createImageBitmap) return file;
        try {
            const bmp = await createImageBitmap(file);
            const scale = Math.min(1, MAX / Math.max(bmp.width, bmp.height));
            if (scale === 1 && file.size < 1024 * 1024) { bmp.close && bmp.close(); return file; }
            const c = document.createElement('canvas');
            c.width = Math.round(bmp.width * scale); c.height = Math.round(bmp.height * scale);
            c.getContext('2d').drawImage(bmp, 0, 0, c.width, c.height);
            bmp.close && bmp.close();
            const out = await new Promise(r => c.toBlob(r, file.type, 0.85));
            return out && out.size < file.size ? out : file;
        } catch (e) { return file; }
    }

    // Chọn ảnh → tải lên máy chủ (lưu theo doanh nghiệp, kiểm tra nội dung file) → chèn vào vị trí con trỏ
    function pickImage(area) {
        const sel = window.getSelection();
        const saved = sel && sel.rangeCount ? sel.getRangeAt(0).cloneRange() : null;
        const input = document.createElement('input');
        input.type = 'file'; input.accept = 'image/png,image/jpeg,image/gif,image/webp';
        input.addEventListener('change', async () => {
            let file = input.files && input.files[0];
            if (!file) return;
            file = await shrink(file);
            if (file.size > 5 * 1024 * 1024) { alert(lms.t('Ảnh tối đa 5 MB.')); return; }
            try {
                const res = await fetch('/api/v1/admin/editor-images', {
                    method: 'POST', credentials: 'same-origin',
                    headers: { 'X-CSRF-TOKEN': lms.csrf(), 'Content-Type': 'application/octet-stream' }, body: file,
                });
                const data = await res.json().catch(() => ({}));
                if (!res.ok) { alert(data.detail || data.title || lms.t('Không tải được ảnh.')); return; }
                area.focus();
                if (saved) { const s = window.getSelection(); s.removeAllRanges(); s.addRange(saved); }
                const alt = (prompt(lms.t('Mô tả ảnh (cho người khiếm thị, có thể bỏ trống)'), '') || '').replace(/[<>"&]/g, '');
                document.execCommand('insertHTML', false, '<img src="' + data.url + '" alt="' + alt + '">');
                area.dispatchEvent(new Event('input'));
            } catch (e) { alert(lms.t('Không tải được ảnh. Kiểm tra kết nối mạng.')); }
        });
        input.click();
    }

    function exec(area, cmd) {
        area.focus();
        if (cmd === 'h2' || cmd === 'h3' || cmd === 'p' || cmd === 'blockquote') return document.execCommand('formatBlock', false, cmd.toUpperCase());
        if (cmd === 'image') return pickImage(area);
        if (cmd === 'table') {
            const spec = prompt(lms.t('Số hàng x số cột (ví dụ 3x3). Hàng đầu là tiêu đề.'), '3x3');
            const m = spec && /^\s*(\d{1,2})\s*[xX×*]\s*(\d{1,2})\s*$/.exec(spec);
            if (!m) return;
            const rows = Math.min(+m[1], 30), cols = Math.min(+m[2], 10);
            let h = '<table><tbody>';
            for (let r = 0; r < rows; r++) h += '<tr>' + Array.from({ length: cols }, () => (r === 0 ? '<th><br></th>' : '<td><br></td>')).join('') + '</tr>';
            return document.execCommand('insertHTML', false, h + '</tbody></table><p><br></p>');
        }
        if (cmd === 'link') {
            const url = prompt(lms.t('Địa chỉ liên kết (https://...)'), 'https://');
            if (!url || !/^(https?:\/\/|mailto:)/i.test(url.trim())) return;
            document.execCommand('createLink', false, url.trim());
            const sel = window.getSelection();
            const a = sel && sel.anchorNode && (sel.anchorNode.nodeType === 1 ? sel.anchorNode : sel.anchorNode.parentElement).closest('a');
            if (a) a.setAttribute('target', '_blank');
            return;
        }
        document.execCommand(cmd, false, null);
    }

    function init(textarea) {
        const wrap = document.createElement('div');
        wrap.className = 'lms-editor';
        const bar = document.createElement('div');
        bar.className = 'lms-editor-toolbar';
        bar.setAttribute('role', 'toolbar');
        const area = document.createElement('div');
        area.className = 'lms-editor-area lms-rich';
        area.contentEditable = 'true';
        area.setAttribute('role', 'textbox');
        area.setAttribute('aria-multiline', 'true');
        area.style.minHeight = (parseInt(textarea.getAttribute('rows') || '8', 10) * 1.6) + 'em';
        const v = textarea.value;
        area.innerHTML = looksHtml(v) ? v : plainToHtml(v);

        buttons.forEach(([cmd, icon, title]) => {
            if (cmd === '|') { const s = document.createElement('span'); s.className = 'lms-editor-sep'; bar.appendChild(s); return; }
            const b = document.createElement('button');
            b.type = 'button'; b.className = 'btn btn-sm btn-light'; b.title = lms.t(title); b.setAttribute('aria-label', lms.t(title));
            b.innerHTML = '<i class="bi bi-' + icon + '"></i>';
            b.addEventListener('mousedown', e => e.preventDefault()); // giữ vùng chọn
            b.addEventListener('click', () => { exec(area, cmd); sync(); });
            bar.appendChild(b);
        });

        // Dán: chỉ lấy chữ thuần (tránh rác định dạng từ Word/web), giữ xuống dòng
        area.addEventListener('paste', e => {
            e.preventDefault();
            const text = (e.clipboardData || window.clipboardData).getData('text/plain');
            document.execCommand('insertHTML', false, plainToHtml(text).replace(/^<p>|<\/p>$/g, '').replace(/<\/p><p>/g, '<br><br>'));
        });
        const sync = () => { textarea.value = area.innerText.trim() === '' && !area.querySelector('img') ? '' : area.innerHTML; };
        // Trong bảng: Tab sang ô kế tiếp (Shift+Tab: ô trước)
        area.addEventListener('keydown', e => {
            if (e.key !== 'Tab') return;
            const s = window.getSelection();
            const node = s && s.anchorNode && (s.anchorNode.nodeType === 1 ? s.anchorNode : s.anchorNode.parentElement);
            const cell = node && node.closest && node.closest('td,th');
            if (!cell || !area.contains(cell)) return;
            e.preventDefault();
            const cells = Array.from(cell.closest('table').querySelectorAll('td,th'));
            const next = cells[cells.indexOf(cell) + (e.shiftKey ? -1 : 1)];
            if (next) { const r = document.createRange(); r.selectNodeContents(next); r.collapse(false); s.removeAllRanges(); s.addRange(r); }
        });
        area.addEventListener('input', sync);
        textarea.form && textarea.form.addEventListener('submit', sync);

        textarea.style.display = 'none';
        textarea.parentNode.insertBefore(wrap, textarea);
        wrap.appendChild(bar);
        wrap.appendChild(area);
        wrap.appendChild(textarea);
        document.execCommand('defaultParagraphSeparator', false, 'p');
    }

    document.querySelectorAll('textarea[data-rich-editor]').forEach(init);
})();
