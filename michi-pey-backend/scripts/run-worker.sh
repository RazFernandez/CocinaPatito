#!/usr/bin/env bash
# Runs MichiPey.Worker inside the container: processes Pey webhooks from RabbitMQ, expires QR codes
# and reconciles payments with Pey. Uses the database role michipey_app. Ctrl+C stops it.
set -Eeuo pipefail
source "$(dirname "$(readlink -f "$0")")/lib/common.sh"
require_env_files
export_dotnet_config app
[[ -n "${PEY_API_KEY:-}" ]] || log_warn "PEY_API_KEY is empty: payments cannot be verified with Pey"
export DOTNET_ENVIRONMENT="${DOTNET_ENVIRONMENT:-Development}"
log_info "MichiPey.Worker (${DOTNET_ENVIRONMENT})"
cd "${MICHIPEY_DIR}"
exec dotnet run --project src/MichiPey.Worker --no-launch-profile "$@"
