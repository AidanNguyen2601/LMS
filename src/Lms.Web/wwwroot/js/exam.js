// Làm bài thi: tự lưu đáp án khi chọn/gõ, đồng hồ đếm ngược, tự nộp khi hết giờ.
(function () {
    const form = document.getElementById('examForm');
    if (!form) return;
    const attemptId = form.dataset.attempt;
    const state = document.getElementById('saveState');
    let submitting = false;

    function answerOf(card) {
        const qid = card.dataset.qid;
        const selected = [...card.querySelectorAll(`input[name="q_${qid}"]:checked`)].map(i => i.value);
        const textEl = card.querySelector(`[name="t_${qid}"]`);
        return { qid, body: { selected, text: textEl ? textEl.value : null } };
    }
    const timers = new Map();
    function save(card, delay) {
        clearTimeout(timers.get(card));
        timers.set(card, setTimeout(async () => {
            const { qid, body } = answerOf(card);
            state.textContent = lms.t('Đang lưu...');
            try { await lms.api('PUT', `/api/v1/attempts/${attemptId}/answers/${qid}`, body); state.textContent = lms.t('Đã lưu {0}', new Date().toLocaleTimeString(document.documentElement.lang === 'en' ? 'en-GB' : 'vi-VN')); }
            catch (e) { state.textContent = lms.t('Chưa lưu được: {0}', e.message); }
        }, delay));
    }
    form.querySelectorAll('.lms-question').forEach(card => {
        card.addEventListener('change', () => save(card, 100));
        card.addEventListener('input', e => { if (e.target.matches('textarea, input[type=text], input:not([type])')) save(card, 1200); });
    });

    window.confirmSubmit = function () {
        if (submitting) return true;
        const unanswered = [...form.querySelectorAll('.lms-question')].filter(c => {
            const a = answerOf(c).body; return a.selected.length === 0 && !(a.text && a.text.trim());
        }).length;
        const ok = confirm(unanswered > 0 ? lms.t('Còn {0} câu chưa trả lời. Vẫn nộp bài?', unanswered) : lms.t('Nộp bài?'));
        if (ok) submitting = true;
        return ok;
    };
    window.addEventListener('beforeunload', e => { if (!submitting) { e.preventDefault(); e.returnValue = ''; } });

    const remaining = parseInt(form.dataset.remaining, 10);
    const timer = document.getElementById('timer');
    if (!isNaN(remaining) && timer) {
        const end = Date.now() + remaining * 1000;
        const label = timer.querySelector('span');
        const iv = setInterval(() => {
            const left = Math.max(0, Math.round((end - Date.now()) / 1000));
            label.textContent = `${String(Math.floor(left / 60)).padStart(2, '0')}:${String(left % 60).padStart(2, '0')}`;
            timer.classList.toggle('warn', left <= 60);
            if (left === 0) { clearInterval(iv); submitting = true; form.submit(); }
        }, 500);
    }

    // ---------- Giám sát khi thi (chỉ chạy khi đề bật giám sát) ----------
    // Chỉ là biện pháp răn đe và ghi bằng chứng; máy chủ quyết định đếm vi phạm và tự nộp bài.
    if (form.dataset.proctor === '1') {
        const needFullscreen = form.dataset.fullscreen === '1';
        const needCamera = form.dataset.camera === '1';
        const maxViolations = parseInt(form.dataset.maxViolations || '0', 10);
        let violations = parseInt(form.dataset.violations || '0', 10);
        const gate = document.getElementById('proctorGate');
        const gateBtn = document.getElementById('gateBtn');
        const gateMsg = document.getElementById('gateMsg');
        const warn = document.getElementById('proctorWarn');
        const video = document.getElementById('camPreview');
        let started = false, stream = null;

        const report = async type => {
            if (submitting) return;
            try {
                const r = await lms.api('POST', `/api/v1/attempts/${attemptId}/events`, { type });
                if (r && typeof r.violations === 'number') { violations = r.violations; showViolations(); }
                if (r && r.autoSubmitted) { submitting = true; location.href = `/Learn/ExamResult?id=${attemptId}`; }
            } catch (e) { /* mất mạng tạm thời: bỏ qua, không làm gián đoạn bài thi */ }
        };
        function showViolations() {
            if (violations <= 0) return;
            warn.hidden = false;
            warn.textContent = maxViolations > 0
                ? lms.t('Cảnh báo: bạn đã rời khỏi bài thi {0}/{1} lần. Đủ {1} lần bài thi sẽ tự nộp.', violations, maxViolations)
                : lms.t('Cảnh báo: hệ thống đã ghi nhận {0} lần bạn rời khỏi bài thi.', violations);
        }
        showViolations();

        // Rời tab / cửa sổ (chuyển tab thường bắn cả hai sự kiện; máy chủ gộp trong 3 giây)
        document.addEventListener('visibilitychange', () => { if (started && document.visibilityState === 'hidden') report(1); });
        window.addEventListener('blur', () => { if (started && document.visibilityState === 'visible') report(2); });

        // Sao chép / dán / chuột phải: chặn và ghi nhận (giới hạn tần suất)
        let lastInfo = 0;
        const info = type => { if (Date.now() - lastInfo > 5000) { lastInfo = Date.now(); report(type); } };
        ['copy', 'cut', 'paste'].forEach(ev => document.addEventListener(ev, e => { e.preventDefault(); info(4); }));
        document.addEventListener('contextmenu', e => { e.preventDefault(); info(5); });

        // Toàn màn hình
        const inFullscreen = () => !!document.fullscreenElement;
        if (needFullscreen) document.addEventListener('fullscreenchange', () => {
            if (started && !inFullscreen()) { report(3); openGate(lms.t('Bạn đã thoát chế độ toàn màn hình. Bấm nút để quay lại làm bài.')); }
        });

        // Camera + ảnh chụp định kỳ
        const canvas = document.createElement('canvas');
        canvas.width = 320; canvas.height = 240;
        async function snapshot() {
            if (!stream || submitting || video.readyState < 2) return;
            canvas.getContext('2d').drawImage(video, 0, 0, 320, 240);
            canvas.toBlob(async blob => {
                if (!blob) return;
                try {
                    await fetch(`/api/v1/attempts/${attemptId}/snapshot`, { method: 'POST', credentials: 'same-origin',
                        headers: { 'Content-Type': 'image/jpeg', 'X-CSRF-TOKEN': lms.csrf() }, body: blob });
                } catch (e) { /* bỏ qua */ }
            }, 'image/jpeg', 0.6);
        }
        async function startCamera() {
            stream = await navigator.mediaDevices.getUserMedia({ video: { width: 320, height: 240 }, audio: false });
            video.srcObject = stream; video.hidden = false;
            stream.getVideoTracks()[0].addEventListener('ended', () => { stream = null; report(6); openGate(lms.t('Camera đã bị tắt. Bật lại camera để tiếp tục làm bài.')); });
            setInterval(snapshot, parseInt(form.dataset.snapshotInterval || '60', 10) * 1000);
            setTimeout(snapshot, 4000);
        }

        function openGate(message) { started = false; if (message) gateMsg.textContent = message; gate.hidden = false; document.body.classList.add('lms-proctor-locked'); }
        function closeGate() { gate.hidden = true; document.body.classList.remove('lms-proctor-locked'); started = true; }

        gateBtn.addEventListener('click', async () => {
            try {
                if (needFullscreen && !inFullscreen()) await document.documentElement.requestFullscreen();
                if (needCamera && !stream) {
                    if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) throw new Error('nocam');
                    await startCamera();
                }
                closeGate();
            } catch (e) {
                if (needCamera && !stream) report(6);
                gateMsg.textContent = needCamera && !stream
                    ? lms.t('Bài thi yêu cầu camera. Hãy cho phép trình duyệt dùng camera (biểu tượng ổ khoá cạnh thanh địa chỉ) rồi bấm lại.')
                    : lms.t('Không vào được chế độ toàn màn hình. Hãy thử lại.');
            }
        });
        // Phải có thao tác bấm của người dùng mới vào được toàn màn hình/camera → luôn mở cổng khi tải trang
        openGate();
    }
})();
