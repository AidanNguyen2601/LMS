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
            state.textContent = 'Đang lưu...';
            try { await lms.api('PUT', `/api/v1/attempts/${attemptId}/answers/${qid}`, body); state.textContent = 'Đã lưu ' + new Date().toLocaleTimeString('vi-VN'); }
            catch (e) { state.textContent = 'Chưa lưu được: ' + e.message; }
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
        const ok = confirm(unanswered > 0 ? `Còn ${unanswered} câu chưa trả lời. Vẫn nộp bài?` : 'Nộp bài?');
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
})();
