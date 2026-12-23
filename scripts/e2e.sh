#!/bin/sh
# Chạy kiểm thử giao diện tự động (tests/e2e, Playwright) với ứng dụng đang chạy bằng docker compose (dữ liệu demo).
# Dùng:   sh scripts/e2e.sh                 — chạy tất cả
#         sh scripts/e2e.sh specs/auth.spec.js
# Biến:   PLATFORM_ADMIN_PASSWORD (tuỳ chọn, để chạy kịch bản quản trị nền tảng), E2E_NETWORK (mặc định lms_default)
# Lưu ý: kịch bản chạy trên dữ liệu demo thật của máy (có thể đánh dấu hoàn thành bài học, tạo lần xuất dữ liệu). Báo cáo: tests/e2e/playwright-report/
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
NETWORK="${E2E_NETWORK:-lms_default}"
MSYS_NO_PATHCONV=1 docker run --rm --network "$NETWORK" --ipc=host \
  -e CI="${CI:-}" -e PLATFORM_ADMIN_PASSWORD="${PLATFORM_ADMIN_PASSWORD:-}" -e PLATFORM_ADMIN_EMAIL="${PLATFORM_ADMIN_EMAIL:-}" -e DEMO_PASSWORD="${DEMO_PASSWORD:-}" \
  -v "$ROOT/tests/e2e:/e2e" -v lms-e2e-node:/e2e/node_modules -w /e2e \
  mcr.microsoft.com/playwright:v1.49.0-jammy \
  sh -c 'npm ci --no-audit --no-fund --loglevel=error && npx playwright test "$@"' e2e "$@"
