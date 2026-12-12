// Trình phát bài học: gửi tiến độ video định kỳ, cộng thời gian học cho bài đọc/tài liệu.
(function () {
    // HLS phải khởi tạo trước mọi return (kể cả khi không theo dõi tiến độ, VD giảng viên xem thử)
    const hlsVideo = document.getElementById('lessonVideo');
    // HLS: Safari phát trực tiếp; trình duyệt khác dùng hls.js (MSE). Lỗi nghiêm trọng → quay về file gốc.
    if (hlsVideo && hlsVideo.dataset.hls) {
        const video = hlsVideo, url = video.dataset.hls, fallback = video.dataset.fallback;
        if (video.canPlayType('application/vnd.apple.mpegurl')) video.src = url;
        else if (window.Hls && Hls.isSupported()) {
            const hls = new Hls();
            hls.on(Hls.Events.ERROR, (_, data) => { if (data.fatal) { hls.destroy(); if (fallback) video.src = fallback; } });
            hls.loadSource(url);
            hls.attachMedia(video);
        } else if (fallback) video.src = fallback;
    }
    const root = document.querySelector('.lms-player');
    if (!root || root.dataset.track !== '1') return;
    const lessonId = root.dataset.lesson;
    const video = document.getElementById('lessonVideo');
    const flag = document.getElementById('doneFlag');

    if (video) {
        const start = parseInt(video.dataset.start || '0', 10);
        video.addEventListener('loadedmetadata', () => { if (start > 5 && start < video.duration - 5) video.currentTime = start; });
        let watched = 0, last = Date.now();
        const tick = setInterval(() => { if (!video.paused && !video.ended) watched += 1; }, 1000);
        async function report(final) {
            if (!video.duration || isNaN(video.duration)) return;
            const body = { position: Math.floor(video.currentTime), duration: Math.floor(video.duration), watched };
            watched = 0; last = Date.now();
            try {
                const r = await lms.api('POST', `/api/v1/lessons/${lessonId}/video-progress`, body, { keepalive: final });
                const el = document.getElementById('videoPercent');
                if (r && el) el.textContent = r.percent + '%';
                if (r && r.percent >= parseInt(video.dataset.min || '90', 10) && flag) flag.classList.remove('d-none');
            } catch (e) { console.warn('Không gửi được tiến độ video', e); }
        }
        setInterval(() => { if (!video.paused) report(false); }, 15000);
        video.addEventListener('pause', () => report(false));
        video.addEventListener('ended', () => report(false));
        window.addEventListener('pagehide', () => { clearInterval(tick); report(true); });
        return;
    }

    // Bài không phải video: cộng thời gian học khi tab đang mở
    let seconds = 0;
    setInterval(() => { if (document.visibilityState === 'visible') seconds++; }, 1000);
    function flush(final) {
        if (seconds < 5) return;
        const s = seconds; seconds = 0;
        lms.api('POST', `/api/v1/lessons/${lessonId}/time`, { seconds: s }, { keepalive: final }).catch(() => { });
    }
    setInterval(() => flush(false), 60000);
    window.addEventListener('pagehide', () => flush(true));
})();
