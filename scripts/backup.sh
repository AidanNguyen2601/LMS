#!/bin/sh
# Sao lưu PostgreSQL định kỳ (chạy trong container "backup" của docker-compose).
# - Mỗi BACKUP_INTERVAL_HOURS giờ: pg_dump định dạng custom (-Fc, đã nén) → /backups/lms-YYYYMMDD-HHMMSS.dump
# - Xoá bản cũ hơn BACKUP_KEEP_DAYS ngày
# - BACKUP_FILES=true: nén thêm thư mục file bài giảng (/data/files) → /backups/files-*.tar.gz (có thể rất lớn nếu nhiều video)
# Khôi phục: xem README mục "Sao lưu & khôi phục".
set -eu
INTERVAL_HOURS="${BACKUP_INTERVAL_HOURS:-24}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
BACKUP_FILES="${BACKUP_FILES:-false}"
mkdir -p /backups

run_backup() {
  stamp=$(date +%Y%m%d-%H%M%S)
  tmp="/backups/.lms-$stamp.dump.part"
  if pg_dump -Fc -Z 6 -f "$tmp"; then
    mv "$tmp" "/backups/lms-$stamp.dump"
    echo "[backup] $(date '+%F %T') Đã sao lưu database: lms-$stamp.dump ($(du -h "/backups/lms-$stamp.dump" | cut -f1))"
  else
    rm -f "$tmp"
    echo "[backup] $(date '+%F %T') LỖI: pg_dump thất bại" >&2
  fi
  if [ "$BACKUP_FILES" = "true" ] && [ -d /data/files ]; then
    tar -czf "/backups/.files-$stamp.tar.gz.part" -C /data files 2>/dev/null \
      && mv "/backups/.files-$stamp.tar.gz.part" "/backups/files-$stamp.tar.gz" \
      && echo "[backup] Đã sao lưu file bài giảng: files-$stamp.tar.gz" \
      || { rm -f "/backups/.files-$stamp.tar.gz.part"; echo "[backup] LỖI: nén file bài giảng thất bại" >&2; }
  fi
  find /backups -maxdepth 1 \( -name 'lms-*.dump' -o -name 'files-*.tar.gz' \) -mtime "+$KEEP_DAYS" -print -delete | sed 's/^/[backup] Đã xoá bản cũ: /'
}

# Chờ database sẵn sàng
until pg_isready -q; do sleep 3; done
echo "[backup] Bắt đầu: mỗi $INTERVAL_HOURS giờ, giữ $KEEP_DAYS ngày, sao lưu file: $BACKUP_FILES"
while true; do
  run_backup
  sleep $((INTERVAL_HOURS * 3600))
done
