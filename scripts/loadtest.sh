#!/bin/sh
# Kiểm thử tải đồng thời bằng k6 (tests/load) trên dữ liệu doanh nghiệp loadtest.
# Chuẩn bị (một lần):
#   1. Trong .env đặt LOGIN_RATE_LIMIT_PER_MINUTE=100000 (k6 đăng nhập hàng trăm người từ một IP), rồi docker compose up -d web
#   2. docker compose exec -e LMS_TEST_ADMIN_PASSWORD='<mật khẩu>' web dotnet Lms.Web.dll load-data create
# Chạy:
#   LOAD_PASSWORD='<mật khẩu ở bước 2>' sh scripts/loadtest.sh exam-rush      # 300 người cùng thi (VUS=500 để tăng)
#   LOAD_PASSWORD='<mật khẩu ở bước 2>' sh scripts/loadtest.sh browse         # 200 người cùng xem khoá học
# Xong: load-data remove, trả LOGIN_RATE_LIMIT_PER_MINUTE về mặc định (xoá dòng trong .env) rồi docker compose up -d web.
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
SCENARIO="${1:-exam-rush}"
: "${LOAD_PASSWORD:?Đặt LOAD_PASSWORD (mật khẩu đã dùng khi load-data create)}"
EXAM_ID=$(docker compose -f "$ROOT/docker-compose.yml" exec -T db psql -U lms -d lms -Atc \
  "SELECT e.\"Id\" FROM assessment.exams e JOIN org.tenants t ON t.\"Id\" = e.\"TenantId\" WHERE t.\"Code\" = 'loadtest' AND e.\"Title\" = 'Thi đồng thời'")
[ -n "$EXAM_ID" ] || { echo "Chưa có dữ liệu loadtest (chạy load-data create)"; exit 1; }
MSYS_NO_PATHCONV=1 docker run --rm --network "${E2E_NETWORK:-lms_default}" \
  -e LOAD_PASSWORD -e EXAM_ID="$EXAM_ID" -e VUS="${VUS:-}" -e HOLD="${HOLD:-}" -e RAMP="${RAMP:-}" -e BASE_URL="${BASE_URL:-http://lms-web:8080}" \
  -v "$ROOT/tests/load:/load" grafana/k6:latest run --summary-trend-stats "avg,p(50),p(95),p(99),max" "/load/$SCENARIO.js"
