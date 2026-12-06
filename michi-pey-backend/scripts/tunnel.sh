#!/usr/bin/env bash
# Opens the public HTTPS tunnel https://<NGROK_DOMAIN> -> MichiPey.Api (port 8080) so Pey can deliver
# webhooks to this computer. ngrok terminates TLS; the inspector is at http://127.0.0.1:44040 on Windows.
# Register in the Pey portal (once per API key):  https://<NGROK_DOMAIN>/webhooks/pey
set -Eeuo pipefail
source "$(dirname "$(readlink -f "$0")")/lib/common.sh"
load_env_file "${MICHIPEY_ENV_FILE}" || die "provision/michipey.env not found"
[[ -n "${NGROK_DOMAIN:-}" ]] || die "NGROK_DOMAIN is empty in provision/michipey.env"
[[ -f "${HOME}/.config/ngrok/ngrok.yml" ]] || die "ngrok is not configured: set NGROK_AUTHTOKEN and run bootstrap.sh again"
log_info "Tunnel https://${NGROK_DOMAIN} -> http://127.0.0.1:${MICHIPEY_API_PORT:-8080}"
log_info "Pey webhook URL: https://${NGROK_DOMAIN}/webhooks/pey"
exec ngrok http --url="https://${NGROK_DOMAIN}" "${MICHIPEY_API_PORT:-8080}" --log=stdout --log-level=info
