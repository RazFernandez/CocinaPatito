#!/usr/bin/env bash
# Runs MichiPey.Api inside the container on 0.0.0.0:8080 (published on Windows as 127.0.0.1:48080 by default).
# Uses the least-privilege database role michipey_app. Ctrl+C stops it.
set -Eeuo pipefail
source "$(dirname "$(readlink -f "$0")")/lib/common.sh"
require_env_files
export_dotnet_config app
[[ -n "${PEY_API_KEY:-}" ]]        || log_warn "PEY_API_KEY is empty: issuing QR codes will fail"
[[ -n "${PEY_WEBHOOK_SECRET:-}" ]] || log_warn "PEY_WEBHOOK_SECRET is empty: every webhook will be rejected"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"
export ASPNETCORE_URLS="http://0.0.0.0:${MICHIPEY_API_PORT:-8080}"
log_info "MichiPey.Api on ${ASPNETCORE_URLS} (${ASPNETCORE_ENVIRONMENT})"
cd "${MICHIPEY_DIR}"
exec dotnet run --project src/MichiPey.Api --no-launch-profile "$@"
