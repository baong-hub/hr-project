#!/usr/bin/env bash
# HR Portal - CD kiểu "máy chủ tự kéo bản mới về" (pull-based), chạy định kỳ bằng Task Scheduler (5 phút/lần).
#
# Vì sao không dùng SSH hay self-hosted runner: repo công khai và máy chủ nằm sau Tailscale.
# Với cách này GitHub KHÔNG chạy được lệnh nào trên máy chủ, máy chỉ ĐỌC từ GitHub (API công khai, không cần token).
#
# Mỗi lần chạy:
#   1. Hỏi GitHub lần chạy workflow CD thành công mới nhất trên main
#      (CD chỉ thành công khi CI xanh và đã đẩy image ghcr.io/<repo>/hr-api|hr-frontend:sha-<commit>).
#   2. Nếu commit đó chưa được triển khai: sao lưu CSDL -> checkout commit vào ./app -> kéo image -> khởi động lại
#      hr-api, hr-frontend (MySQL và volume uploads giữ nguyên) -> kiểm tra /health/ready và trang chủ.
#   3. Lỗi thì quay về image của commit trước; mỗi commit thử tối đa 3 lần.
#
# Cài đặt:   powershell -ExecutionPolicy Bypass -File deploy/install-auto-deploy.ps1
# Chạy tay:  "C:\Program Files\Git\bin\bash.exe" ~/hr-cd/auto-deploy.sh [--force]
# Nhật ký:   ~/hr-cd/logs/auto-deploy.log      Trạng thái: ~/hr-cd/state/{last-check,deployed-sha}
set -uo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
APP="$ROOT/app"
STATE="$ROOT/state"
LOG="$ROOT/logs/auto-deploy.log"
BACKUPS="$ROOT/backups"
ENV_FILE="$ROOT/.env"
REPO="${HR_REPO:-baong-hub/hr-project}"
IMAGE_REGISTRY="ghcr.io/${REPO,,}"
PROJECT="hr"            # PHẢI là "hr": dùng lại volume hr_mysql_data / hr_api_uploads / hr_api_recordings đang có
MAX_ATTEMPTS=3
KEEP_BACKUPS=14
FORCE="${1:-}"

mkdir -p "$STATE" "$ROOT/logs" "$BACKUPS"
log() { echo "$(date '+%F %T') $*" >> "$LOG"; }

# Nhật ký quá 5 MB thì xoay vòng.
if [ -f "$LOG" ] && [ "$(wc -c < "$LOG")" -gt 5242880 ]; then mv -f "$LOG" "$LOG.1"; fi

# Khóa: không chạy chồng lên nhau (khóa cũ hơn 60 phút coi như treo).
LOCK="$STATE/lock"
if ! mkdir "$LOCK" 2>/dev/null; then
    if [ -n "$(find "$LOCK" -maxdepth 0 -mmin +60 2>/dev/null)" ]; then
        log "Khóa cũ quá 60 phút, gỡ khóa."; rm -rf "$LOCK"; mkdir "$LOCK" || exit 0
    else
        exit 0
    fi
fi
trap 'rm -rf "$LOCK"' EXIT

beat() { echo "$(date '+%F %T') $*" > "$STATE/last-check"; }

# Docker Desktop chưa chạy (vừa đăng nhập Windows) thì để lượt sau.
docker info >/dev/null 2>&1 || { beat "Docker chưa sẵn sàng"; exit 0; }
[ -f "$ENV_FILE" ] || { beat "Thiếu $ENV_FILE"; log "Thiếu $ENV_FILE (bản sao .env của máy chủ)."; exit 1; }

RUNS=$(curl -fsS --max-time 20 -H "Accept: application/vnd.github+json" \
    "https://api.github.com/repos/$REPO/actions/workflows/cd.yml/runs?branch=main&status=success&per_page=1") \
    || { log "Không gọi được GitHub API, bỏ qua lượt này."; exit 0; }
SHA=$(printf '%s' "$RUNS" | grep -oE '"head_sha": *"[0-9a-f]{40}"' | head -n1 | grep -oE '[0-9a-f]{40}')
[ -n "$SHA" ] || { log "Không tìm thấy lần chạy CD thành công nào."; exit 0; }

DEPLOYED=$(cat "$STATE/deployed-sha" 2>/dev/null || true)
beat "OK - main đã qua CD: ${SHA:0:7}, đang chạy: ${DEPLOYED:0:7}"
[ "$SHA" = "$DEPLOYED" ] && [ "$FORCE" != "--force" ] && exit 0

ATTEMPT_FILE="$STATE/attempts-$SHA"
ATTEMPTS=$(cat "$ATTEMPT_FILE" 2>/dev/null || echo 0)
if [ "$ATTEMPTS" -ge "$MAX_ATTEMPTS" ] && [ "$FORCE" != "--force" ]; then
    exit 0   # đã thử đủ số lần cho commit này, chờ commit mới
fi
echo $((ATTEMPTS + 1)) > "$ATTEMPT_FILE"

SHORT="${SHA:0:7}"
log "===== Triển khai $SHORT (lần thử $((ATTEMPTS + 1))/$MAX_ATTEMPTS, đang chạy: ${DEPLOYED:0:7})"

# Khởi động lại hr-api + hr-frontend bằng image sha-<commit> trên GHCR (không đụng MySQL, volume giữ nguyên).
compose_up() {
    local sha="$1"
    ( cd "$APP" \
      && export IMAGE_REGISTRY IMAGE_TAG="sha-$sha" \
      && docker compose -p "$PROJECT" --env-file "$ENV_FILE" -f docker-compose.yml -f docker-compose.prod.yml \
            pull -q hr-api hr-frontend \
      && docker compose -p "$PROJECT" --env-file "$ENV_FILE" -f docker-compose.yml -f docker-compose.prod.yml \
            up -d --no-build --no-deps --wait --wait-timeout 300 hr-api hr-frontend ) >> "$LOG" 2>&1
}

healthy() {
    curl -fsS --max-time 10 --retry 12 --retry-delay 5 --retry-all-errors http://127.0.0.1:5000/health/ready >/dev/null 2>&1 \
        && curl -fsS --max-time 10 --retry 6 --retry-delay 5 --retry-all-errors -o /dev/null http://127.0.0.1/ 2>/dev/null
}

cd "$APP" || { log "Không thấy thư mục $APP"; exit 1; }
if ! { git fetch -q origin main && git checkout -q --force --detach "$SHA"; } >> "$LOG" 2>&1; then
    log "Lỗi git fetch/checkout $SHORT."; exit 1
fi

# Sao lưu CSDL trước khi API mới chạy migration.
BK="$BACKUPS/hr_db_$(date +%Y%m%d_%H%M%S)_truoc_$SHORT.sql"
if docker exec hr_mysql sh -c 'exec mysqldump -uroot -p"$MYSQL_ROOT_PASSWORD" --single-transaction --routines --triggers --databases "$MYSQL_DATABASE"' > "$BK" 2>/dev/null \
    && tail -c 200 "$BK" | grep -q "Dump completed"; then
    log "Đã sao lưu CSDL: $BK"
    ls -1t "$BACKUPS"/hr_db_*.sql 2>/dev/null | tail -n +$((KEEP_BACKUPS + 1)) | xargs -r rm -f
else
    rm -f "$BK"; log "Sao lưu CSDL thất bại, DỪNG triển khai $SHORT."; exit 1
fi

if compose_up "$SHA" && healthy; then
    echo "$SHA" > "$STATE/deployed-sha"
    rm -f "$ATTEMPT_FILE"
    docker image prune -f >> "$LOG" 2>&1
    log "===== THÀNH CÔNG: đang chạy $SHORT ($IMAGE_REGISTRY/*:sha-$SHA)"
    beat "OK - đã triển khai $SHORT"
    exit 0
fi

log "===== THẤT BẠI khi triển khai $SHORT."
if [ -n "$DEPLOYED" ]; then
    log "Quay về ${DEPLOYED:0:7}. CSDL không tự khôi phục; bản sao lưu: $BK"
    if git checkout -q --force --detach "$DEPLOYED" >> "$LOG" 2>&1 && compose_up "$DEPLOYED" && healthy; then
        log "Đã quay về ${DEPLOYED:0:7}."
    else
        log "Quay về thất bại, cần xử lý tay: docker logs hr_api --tail 100"
    fi
fi
exit 1
