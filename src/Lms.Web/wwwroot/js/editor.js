// Trình soạn thảo văn bản định dạng tối giản (không thư viện ngoài).
// Dùng: <textarea data-rich-editor name="..."></textarea> + <script src="~/js/editor.js"></script>
// HTML gửi lên luôn được lọc lại ở máy chủ (IHtmlSanitizer), nên editor chỉ cần tiện cho người soạn.
(function () {
    'use strict';
    const buttons = [
        ['bold', 'type-bold', 'Đậm (Ctrl+B)'], ['italic', 'type-italic', 'Nghiêng (Ctrl+I)'], ['underline', 'type-underline', 'Gạch chân (Ctrl+U)'],
        ['|'], ['h2', 'type-h2', 'Tiêu đề lớn'], ['h3', 'type-h3', 'Tiêu đề nhỏ'], ['p', 'paragraph', 'Đoạn văn thường'],
        ['|'], ['insertUnorderedList', 'list-ul', 'Danh sách chấm'], ['insertOrderedList', 'list-ol', 'Danh sách số'], ['blockquote', 'quote', 'Trích dẫn'],
        ['|'], ['link', 'link-45deg', 'Chèn liên kết'], ['unlink', 'link-break', 'Bỏ liên kết'], ['removeFormat', 'eraser', 'Xoá định dạng'],
        ['|'], ['undo', 'arrow-counterclockwise', 'Hoàn tác (Ctrl+Z)'], ['redo', 'arrow-clockwise', 'Làm lại (Ctrl+Y)'],
    ];
    const looksHtml = s => /<(p|br|div|h[1-6]|ul|ol|li|strong|b|em|i|u|a|blockquote)\b/i.test(s);
    const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
    const plainToHtml = s => s.trim() === '' ? '' : s.replace(/\r/g, '').trim().split(/\n\s*\n/)
        .map(p => '<p>' + p.trim().split('\n').map(esc).join('<br>') + '</p>').join('');

    function exec(area, cmd) {
        area.focus();
        if (cmd === 'h2' || cmd === 'h3' || cmd === 'p' || cmd === 'blockquote') return document.execCommand('formatBlock', false, cmd.toUpperCase());
        if (cmd === 'link') {
            const url = prompt('Địa chỉ liên kết (https://...)', 'https://');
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
            b.type = 'button'; b.className = 'btn btn-sm btn-light'; b.title = title; b.setAttribute('aria-label', title);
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
