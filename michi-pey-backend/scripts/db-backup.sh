#!/usr/bin/env bash
# Writes a compressed dump of the database to /var/backups/michipey, which is the Windows folder
# %LOCALAPPDATA%\MichiPey\backups. Restore: pg_restore --clean --if-exists -d <db> <file>
set -Eeuo pipefail
source "$(dirname "$(readlink -f "$0")")/lib/common.sh"
load_env_file "${MICHIPEY_ENV_FILE}" || die "provision/michipey.env not found"
file="/var/backups/michipey/${DB_NAME}-$(date +%Y%m%d-%H%M%S).dump"
sudo -u postgres pg_dump --format=custom --file="${file}" "${DB_NAME}"
log_ok "backup written: ${file} (Windows: %LOCALAPPDATA%\MichiPey\backups)"
