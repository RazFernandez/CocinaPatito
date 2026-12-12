#!/usr/bin/env bash
# Sets a new password for a staff user of the LOCAL database and closes every session of that user. The app has
# no "forgot my password": whoever administers MichiPey runs this inside the container (vagrant ssh):
#
#   bash /vagrant/scripts/reset-staff-password.sh
#
# For Railway: bash /vagrant/scripts/railway/db-setup.sh --reset-password (docs/10-despliegue-railway.md, part 12).
set -Eeuo pipefail
source "$(dirname "$(readlink -f "$0")")/lib/common.sh"
require_env_files
export_dotnet_config owner
prompt_staff_password
cd "${MICHIPEY_DIR}"
exec dotnet run --project src/MichiPey.Tools -c Debug -- reset-password
