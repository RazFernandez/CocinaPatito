#!/usr/bin/env bash
# Prepares the PostgreSQL of Railway (docs/10-despliegue-railway.md, step 7) from the development container:
#
#   vagrant ssh -c "bash /vagrant/scripts/railway/db-setup.sh"
#
# It asks for the DATABASE_PUBLIC_URL of the Railway Postgres service (hidden input, never stored) and:
#   1. checks that the server is PostgreSQL 18 and that the user is a superuser;
#   2. creates the roles michipey_owner and michipey_app with the passwords of provision/railway/secrets.env;
#   3. creates the database michipey owned by michipey_owner;
#   4. applies the migrations and the Wolverine storage (MichiPey.Tools migrate, as michipey_owner);
#   5. registers the receiving bank account and the first staff user (provision/railway.env).
#
# With --reset-password it only runs check 1 and then changes the password of one staff user (hidden input):
#
#   vagrant ssh                                                # then, inside the container:
#   bash /vagrant/scripts/railway/db-setup.sh --reset-password
#
# Every step can run again: run it after every new migration (db/migrations), before deploying.
# The connection goes over the Internet through Railway's TCP proxy, always with TLS (sslmode=require).
set -Eeuo pipefail
source "$(dirname "$(readlink -f "$0")")/../lib/common.sh"

readonly RAILWAY_INPUT="${MICHIPEY_DIR}/provision/railway.env"
readonly SECRETS_FILE="${MICHIPEY_DIR}/provision/railway/secrets.env"
readonly DB_NAME="michipey"
readonly DB_OWNER_USER="michipey_owner"
readonly MODE="${1:-}"
[[ -z "${MODE}" || "${MODE}" == "--reset-password" ]] || die "Unknown option: ${MODE} (only --reset-password)"

load_env_file "${RAILWAY_INPUT}" || die "provision/railway.env not found (step 4 of the guide)."
load_env_file "${SECRETS_FILE}" || die "provision/railway/secrets.env not found. Run first: bash /vagrant/scripts/railway/prepare.sh"
command -v psql >/dev/null || die "psql not found. Run provision/bootstrap.sh first."

# ------------------------------------------------------------ connection ----
if [[ -z "${RAILWAY_DATABASE_PUBLIC_URL:-}" ]]; then
  printf 'Paste the DATABASE_PUBLIC_URL of the Railway Postgres service (it is not shown) and press Enter: ' >&2
  IFS= read -rs RAILWAY_DATABASE_PUBLIC_URL
  printf '\n' >&2
fi
url="${RAILWAY_DATABASE_PUBLIC_URL//[[:space:]]/}"
unset RAILWAY_DATABASE_PUBLIC_URL
[[ "${url}" =~ ^postgres(ql)?://([^:/@]+):([^@]+)@([^:/@]+):([0-9]+)/([A-Za-z0-9_]+)$ ]] \
  || die "That is not a DATABASE_PUBLIC_URL like postgresql://postgres:<password>@<host>.proxy.rlwy.net:<port>/railway"
[[ "${url}" != *%* ]] || die "The URL has %-encoded characters; this script does not decode them."
export PGUSER="${BASH_REMATCH[2]}" PGPASSWORD="${BASH_REMATCH[3]}" PGHOST="${BASH_REMATCH[4]}" PGPORT="${BASH_REMATCH[5]}"
export PGDATABASE="${BASH_REMATCH[6]}" PGSSLMODE=require PGCONNECT_TIMEOUT=15 PGAPPNAME=michipey-railway-setup
unset url
export DB_OWNER_PASSWORD DB_APP_PASSWORD

# Values reach SQL only as psql variables (:'x' literal, :"x" identifier), as in provision/bootstrap.sh.
psql_admin() { psql -X -q -v ON_ERROR_STOP=1 "$@"; }
sql_value() { psql_admin -tA "$@"; }

step() { log_step "$*"; }

# ================================================================= 1 =========
step "1/5 Server checks (${PGHOST}:${PGPORT})"
version="$(sql_value -c 'SHOW server_version_num;')" || die "Cannot connect. Is Public Access (TCP proxy) on in the Postgres service?"
(( version >= 180000 )) || die "PostgreSQL ${version} found; MichiPey needs PostgreSQL 18 (uuidv7)."
[[ "$(sql_value -c 'SELECT rolsuper FROM pg_roles WHERE rolname = current_user;')" == "t" ]] \
  || die "User ${PGUSER} is not a superuser; use the DATABASE_PUBLIC_URL of the Postgres service itself."
[[ "$(sql_value -c 'SHOW ssl;')" == "on" ]] || die "The server does not use TLS; refusing to send passwords."
log_ok "PostgreSQL $(sql_value -c 'SHOW server_version;'), superuser ${PGUSER}, TLS on"

# ================================================================= 2 =========
prepare_roles_and_database() {
step "2/5 Roles ${DB_OWNER_USER} and ${MICHIPEY_APP_DB_ROLE}"
for role in "${DB_OWNER_USER}" "${MICHIPEY_APP_DB_ROLE}"; do
  if [[ "$(sql_value -v name="${role}" <<< "SELECT count(*) FROM pg_roles WHERE rolname = :'name';")" == "0" ]]; then
    psql_admin -v name="${role}" <<< 'CREATE ROLE :"name" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;'
    log_info "role ${role} created"
  fi
done
psql_admin -v owner="${DB_OWNER_USER}" -v app="${MICHIPEY_APP_DB_ROLE}" <<'SQL'
\getenv owner_password DB_OWNER_PASSWORD
\getenv app_password DB_APP_PASSWORD
ALTER ROLE :"owner" PASSWORD :'owner_password';
ALTER ROLE :"app" PASSWORD :'app_password' CONNECTION LIMIT 40;
SQL
log_ok "roles ready; passwords from provision/railway/secrets.env"

# ================================================================= 3 =========
step "3/5 Database ${DB_NAME}"
if [[ "$(sql_value -v name="${DB_NAME}" <<< "SELECT count(*) FROM pg_database WHERE datname = :'name';")" == "0" ]]; then
  psql_admin -v db="${DB_NAME}" -v owner="${DB_OWNER_USER}" <<< 'CREATE DATABASE :"db" OWNER :"owner" ENCODING '"'"'UTF8'"'"' TEMPLATE template0;'
  log_info "database ${DB_NAME} created"
fi
psql_admin -d "${DB_NAME}" -v app="${MICHIPEY_APP_DB_ROLE}" -v db="${DB_NAME}" <<'SQL'
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE :"db" TO :"app";
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
SQL
log_ok "database ${DB_NAME} ready"
}
if [[ -z "${MODE}" ]]; then
  prepare_roles_and_database
fi

# ========================================================== 4 and 5 =========
# MichiPey.Tools connects as the owner, with TLS required. Only the variables it needs are exported, and
# only inside this subshell.
(
  export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
  export MichiPey__Database__Host="${PGHOST}" MichiPey__Database__Port="${PGPORT}" MichiPey__Database__Name="${DB_NAME}"
  export MichiPey__Database__Username="${DB_OWNER_USER}" MichiPey__Database__Password="${DB_OWNER_PASSWORD}"
  export MichiPey__Database__SslMode=Require
  export MichiPey__Encryption__CurrentKeyVersion="${FIELD_ENCRYPTION_KEY_VERSION}"
  export "MichiPey__Encryption__Keys__${FIELD_ENCRYPTION_KEY_VERSION}=${FIELD_ENCRYPTION_KEY}"
  export MichiPey__Encryption__HashKey="${HASH_KEY}"
  export MichiPey__Jwt__SigningKeyPem="${JWT_SIGNING_KEY_PEM_BASE64}"
  unset PGPASSWORD
  cd "${MICHIPEY_DIR}"
  tools() { dotnet run --project src/MichiPey.Tools -c Debug -- "$@"; }

  if [[ "${MODE}" == "--reset-password" ]]; then
    step "Password of a staff user (MichiPey.Tools reset-password)"
    prompt_staff_password
    tools reset-password
    exit 0
  fi

  step "4/5 Migrations and Wolverine storage (MichiPey.Tools migrate)"
  tools migrate
  log_ok "schema michipey up to date"

  step "5/5 Seed data"
  if [[ -n "${PEY_BANK_ACCOUNT_ID:-}" ]]; then
    tools seed-bank-account
  else
    log_warn "PEY_BANK_ACCOUNT_ID is empty in provision/railway.env: no receiving bank account registered"
  fi
  if [[ -n "${STAFF_EMAIL:-}" && -n "${STAFF_PASSWORD:-}" ]]; then
    DEV_STAFF_EMAIL="${STAFF_EMAIL}" DEV_STAFF_DISPLAY_NAME="${STAFF_DISPLAY_NAME:-}" DEV_STAFF_PASSWORD="${STAFF_PASSWORD}" tools seed-staff
  else
    log_warn "STAFF_EMAIL or STAFF_PASSWORD is empty in provision/railway.env: no staff user created"
  fi
)

if [[ "${MODE}" == "--reset-password" ]]; then
  log_ok "Done. Turn Public Access OFF again on the Postgres service (step 7.5 of the guide)."
  exit 0
fi

log_step "Railway database ready"
cat <<EOF
    Now, in Railway, turn Public Access OFF again on the Postgres service (step 7.5 of the guide).
    Run this script again after every new migration in db/migrations, before deploying the api and the worker.
EOF
