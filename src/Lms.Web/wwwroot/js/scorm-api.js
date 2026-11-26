// SCORM runtime trong trình duyệt: window.API (SCORM 1.2) và window.API_1484_11 (SCORM 2004).
// Dữ liệu CMI ban đầu do server nhúng vào trang (window.LMS_SCORM.data); Commit/Finish gửi về /api/v1/scorm/{lessonId}/runtime.
(function () {
    const cfg = window.LMS_SCORM;
    if (!cfg) return;
    const data = Object.assign({}, cfg.data || {});
    const dirty = {};
    let lastError = '0', initialized = false, finished = false;
    const is12 = cfg.version === '1.2';

    // Giá trị mặc định
    const defaults = is12
        ? { 'cmi.core.student_id': cfg.learnerId, 'cmi.core.student_name': cfg.learnerName, 'cmi.core.lesson_status': 'not attempted', 'cmi.core.entry': 'ab-initio', 'cmi.core.credit': 'credit', 'cmi.core.lesson_mode': 'normal', 'cmi.launch_data': '' }
        : { 'cmi.learner_id': cfg.learnerId, 'cmi.learner_name': cfg.learnerName, 'cmi.completion_status': 'unknown', 'cmi.success_status': 'unknown', 'cmi.entry': 'ab-initio', 'cmi.credit': 'credit', 'cmi.mode': 'normal', 'cmi.launch_data': '' };
    for (const [k, v] of Object.entries(defaults)) if (!(k in data)) data[k] = v;
    if (data[is12 ? 'cmi.suspend_data' : 'cmi.suspend_data']) data[is12 ? 'cmi.core.entry' : 'cmi.entry'] = 'resume';

    async function commit(final) {
        if (!cfg.track || Object.keys(dirty).length === 0) return true;
        const payload = Object.assign({}, dirty);
        for (const k of Object.keys(dirty)) delete dirty[k];
        try {
            await lms.api('POST', `/api/v1/scorm/${cfg.lessonId}/runtime`, payload, { keepalive: final });
            return true;
        } catch (e) { Object.assign(dirty, payload); console.warn('SCORM commit lỗi', e); return false; }
    }
    function get(k) {
        lastError = '0';
        if (k.endsWith('._count')) {
            const prefix = k.slice(0, -'_count'.length);
            const idx = new Set(Object.keys(data).filter(x => x.startsWith(prefix)).map(x => x.slice(prefix.length).split('.')[0]));
            return String(idx.size);
        }
        return k in data ? String(data[k]) : '';
    }
    function set(k, v) {
        lastError = '0';
        data[k] = String(v);
        dirty[k] = String(v);
        return 'true';
    }
    setInterval(() => commit(false), 30000);
    window.addEventListener('pagehide', () => commit(true));

    window.API = {
        LMSInitialize: () => { initialized = true; return 'true'; },
        LMSFinish: () => { finished = true; commit(true); return 'true'; },
        LMSGetValue: get,
        LMSSetValue: set,
        LMSCommit: () => { commit(false); return 'true'; },
        LMSGetLastError: () => lastError,
        LMSGetErrorString: () => '',
        LMSGetDiagnostic: () => '',
    };
    window.API_1484_11 = {
        Initialize: () => { initialized = true; return 'true'; },
        Terminate: () => { finished = true; commit(true); return 'true'; },
        GetValue: get,
        SetValue: set,
        Commit: () => { commit(false); return 'true'; },
        GetLastError: () => lastError,
        GetErrorString: () => '',
        GetDiagnostic: () => '',
    };
})();
