#!/bin/sh
# Sao lưu PostgreSQL định kỳ (chạy trong container "backup" của docker-compose).
# - Mỗi BACKUP_INTERVAL_HOURS giờ: pg_dump định dạng custom (-Fc, đã nén) → /backups/lms-YYYYMMDD-HHMMSS.dump
# - Xoá bản cũ hơn BACKUP_KEEP_DAYS ngày
# - BACKUP_FILES=true: nén thêm thư mục file bài giảng (/data/files) → /backups/files-*.tar.gz (có thể rất lớn nếu nhiều video)
# - Kiểm tra khôi phục mỗi BACKUP_VERIFY_DAYS ngày (mặc định 7, 0 = tắt): khôi phục bản vừa tạo vào database tạm lms_verify
#   trên cùng máy chủ PostgreSQL, so số dòng các bảng chính với database thật, rồi xoá database tạm (cần dung lượng trống ~ bằng database).
# - Kết quả ghi vào bảng org.backup_checks: trang Theo dõi hệ thống hiện, job nền cảnh báo quản trị nền tảng khi lỗi/ngừng.
# Khôi phục: xem README mục "Sao lưu & khôi phục".
set -eu
INTERVAL_HOURS="${BACKUP_INTERVAL_HOURS:-24}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
BACKUP_FILES="${BACKUP_FILES:-false}"
VERIFY_DAYS="${BACKUP_VERIFY_DAYS:-7}"
VERIFY_DB="lms_verify"
mkdir -p /backups

# Ghi kết quả (bảng có thể chưa có nếu ứng dụng chưa chạy migration → bỏ qua). Nội dung do script tạo, đặt trong $m$...$m$.
record() { # kind ok file size_bytes duration_ms message
  psql -q -X -c "INSERT INTO org.backup_checks (\"Id\",\"Kind\",\"Ok\",\"File\",\"SizeBytes\",\"DurationMs\",\"IntervalHours\",\"VerifyDays\",\"Message\",\"CreatedAt\")
    VALUES (gen_random_uuid(), '$1', $2, '$3', $4, $5, $INTERVAL_HOURS, $VERIFY_DAYS, \$m\$$6\$m\$, now())" >/dev/null 2>&1 || true
}

# So số dòng một bảng giữa bản khôi phục và database thật: cho lệch tối đa 1% + 20 dòng (database thật thay đổi sau lúc sao lưu)
compare_table() { # table → in "bảng: khôi_phục/thật", trả 1 nếu lệch quá
  restored=$(psql -X -Atq -d "$VERIFY_DB" -c "SELECT count(*) FROM $1" 2>/dev/null || echo -1)
  live=$(psql -X -Atq -c "SELECT count(*) FROM $1" 2>/dev/null || echo -1)
  printf '%s %s/%s; ' "$1" "$restored" "$live"
  [ "$restored" -ge 0 ] || return 1
  diff=$((live - restored)); [ $diff -lt 0 ] && diff=$((-diff))
  [ $diff -le $((live / 100 + 20)) ]
}

verify_backup() { # file
  start=$(date +%s)
  dropdb --if-exists "$VERIFY_DB" >/dev/null 2>&1 || true
  if ! createdb "$VERIFY_DB" 2>/tmp/verify.err; then
    record verify false "$(basename "$1")" 0 0 "Không tạo được database tạm: $(head -c 300 /tmp/verify.err)"
    echo "[backup] LỖI kiểm tra khôi phục: không tạo được database tạm" >&2; return
  fi
  ok=true; detail=""
  if pg_restore -d "$VERIFY_DB" --no-owner --no-privileges -j 2 "$1" 2>/tmp/verify.err; then
    for t in org.tenants org.users learning.courses learning.enrollments learning.lesson_progress assessment.exam_attempts assessment.certificates audit.audit_logs; do
      detail="$detail$(compare_table "$t")" || ok=false
    done
    tenants=$(psql -X -Atq -d "$VERIFY_DB" -c "SELECT count(*) FROM org.tenants" 2>/dev/null || echo 0)
    [ "$tenants" -gt 0 ] || { ok=false; detail="Bản khôi phục không có doanh nghiệp nào. $detail"; }
  else
    ok=false; detail="pg_restore lỗi: $(head -c 500 /tmp/verify.err)"
  fi
  dropdb --if-exists "$VERIFY_DB" >/dev/null 2>&1 || true
  ms=$(( ($(date +%s) - start) * 1000 ))
  record verify "$ok" "$(basename "$1")" 0 "$ms" "$detail"
  touch /backups/.last-verify
  echo "[backup] $(date '+%F %T') Kiểm tra khôi phục $(basename "$1"): $([ "$ok" = true ] && echo 'ĐẠT' || echo 'LỖI') — $detail"
}

verify_due() {
  [ "$VERIFY_DAYS" -gt 0 ] || return 1
  [ -f /backups/.last-verify ] || return 0
  [ -n "$(find /backups/.last-verify -mtime "+$((VERIFY_DAYS - 1))")" ]
}

run_backup() {
  stamp=$(date +%Y%m%d-%H%M%S)
  tmp="/backups/.lms-$stamp.dump.part"
  start=$(date +%s)
  if pg_dump -Fc -Z 6 -f "$tmp" 2>/tmp/backup.err; then
    file="/backups/lms-$stamp.dump"
    mv "$tmp" "$file"
    record backup true "lms-$stamp.dump" "$(stat -c %s "$file")" $(( ($(date +%s) - start) * 1000 )) ""
    echo "[backup] $(date '+%F %T') Đã sao lưu database: lms-$stamp.dump ($(du -h "$file" | cut -f1))"
    if verify_due; then verify_backup "$file"; fi
  else
    rm -f "$tmp"
    record backup false "" 0 $(( ($(date +%s) - start) * 1000 )) "pg_dump thất bại: $(head -c 500 /tmp/backup.err)"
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
echo "[backup] Bắt đầu: mỗi $INTERVAL_HOURS giờ, giữ $KEEP_DAYS ngày, sao lưu file: $BACKUP_FILES, kiểm tra khôi phục mỗi $VERIFY_DAYS ngày"
while true; do
  run_backup
  sleep $((INTERVAL_HOURS * 3600))
done
