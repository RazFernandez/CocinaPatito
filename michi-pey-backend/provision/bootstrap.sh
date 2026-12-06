#!/usr/bin/env bash
# =============================================================================
# MichiPey backend — dependency bootstrap for the development container.
#
# Run it after `vagrant up`, as the vagrant user (NOT root):
#     vagrant ssh -c "bash /vagrant/provision/bootstrap.sh"
#
# Only the steps that need root use sudo (apt, /etc files, service users). Everything that writes
# into the project folder or the user's home (NuGet, build output, ngrok config) runs as vagrant,
# so no root-owned files end up in /vagrant.
#
# Idempotent: running it again skips what is already installed, re-applies passwords and settings
# from provision/michipey.env, rebuilds the solution and applies pending migrations.
#
# Steps
#    1. Preflight: user, sudo, project folder, provision/michipey.env
#    2. apt update + base tools
#    3. .NET 10 SDK
#    4. PostgreSQL 18: install and cluster (new or reusing the data folder from Windows)
#    5. PostgreSQL: configuration and start
#    6. PostgreSQL: roles and databases
#    7. RabbitMQ: install, configuration, vhost and user
#    8. ngrok agent
#    9. Application keys (JWT, column encryption, hashing)
#   10. NuGet restore and build
#   11. Database migrations, Wolverine storage and seed data
#
# Log of every run: /vagrant/.logs/bootstrap-<date>.log (on Windows: michi-pey-backend\.logs).
# Secrets are never printed: not on screen, not in the log.
# =============================================================================
set -Eeuo pipefail

readonly TOTAL_STEPS=11
readonly PG_VERSION="18"
readonly PG_CLUSTER="main"
readonly PG_CONF_DIR="/etc/postgresql/${PG_VERSION}/${PG_CLUSTER}"
readonly PG_DATA_DIR="/var/lib/postgresql/${PG_VERSION}/${PG_CLUSTER}"
readonly DOTNET_PACKAGE="dotnet-sdk-10.0"
readonly SOLUTION="MichiPey.slnx"
readonly TEST_DB_SUFFIX="_test"

# shellcheck source=../scripts/lib/common.sh
source "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/../scripts/lib/common.sh"

# ------------------------------------------------------------------ logging --
readonly LOG_DIR="${MICHIPEY_DIR}/.logs"
mkdir -p "${LOG_DIR}"
LOG_FILE="${LOG_DIR}/bootstrap-$(date +%Y%m%d-%H%M%S).log"
readonly LOG_FILE
exec > >(tee -a "${LOG_FILE}") 2>&1

current_step="startup"
on_error() {
  local rc=$? line=$1
  (( BASH_SUBSHELL == 0 )) || return 0   # reported once, by the main shell
  log_error "Step '${current_step}' failed (line ${line}, exit code ${rc})."
  log_error "Full log: ${LOG_FILE#"${MICHIPEY_DIR}/"} (Windows: michi-pey-backend\\.logs)"
  log_error "Fix the cause and run the script again; finished steps are skipped."
}
trap 'on_error ${LINENO}' ERR

step() { current_step="$2"; log_step "$1/${TOTAL_STEPS} $2"; }

# Runs a noisy command with its output going to the log only. On failure, shows the last lines.
run_quiet() {
  local label="$1"; shift
  local out; out="$(mktemp)"
  log_info "${label}"
  if "$@" >"${out}" 2>&1; then
    cat "${out}" >> "${LOG_FILE}"; rm -f "${out}"
  else
    local rc=$?
    cat "${out}" >> "${LOG_FILE}"
    log_error "${label} failed (exit ${rc}). Last lines:"
    tail -n 30 "${out}" | sed 's/^/        /' >&2
    rm -f "${out}"
    return "${rc}"
  fi
}

apt_install() { run_quiet "apt install: $*" sudo DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends "$@"; }

# ============================================================================
step 1 "Preflight checks"
# ============================================================================
[[ ${EUID} -ne 0 ]] || die "Do not run bootstrap.sh as root. Use: vagrant ssh -c \"bash /vagrant/provision/bootstrap.sh\""
sudo -n true 2>/dev/null || die "The user $(id -un) needs passwordless sudo (provided by provision/Dockerfile)."
[[ -f "${MICHIPEY_DIR}/${SOLUTION}" ]] || die "${MICHIPEY_DIR}/${SOLUTION} not found: is the backend folder mounted at ${MICHIPEY_DIR}?"
log_info "user=$(id -un) host=$(hostname) os=$(. /etc/os-release && echo "${PRETTY_NAME}")"
log_info "log file: ${LOG_FILE}"

load_env_file "${MICHIPEY_ENV_FILE}" \
  || die "provision/michipey.env not found. On Windows: copy provision\\michipey.env.example provision\\michipey.env, edit it, run this script again."

identifier='^[a-z_][a-z0-9_]{0,62}$'
for var in DB_NAME DB_OWNER_USER DB_OWNER_PASSWORD DB_APP_PASSWORD RABBITMQ_VHOST RABBITMQ_APP_USER RABBITMQ_APP_PASSWORD; do
  [[ -n "${!var:-}" ]] || die "${var} is empty in provision/michipey.env"
done
[[ "${DB_NAME}" =~ ${identifier} ]]        || die "DB_NAME must match ${identifier}"
[[ "${DB_OWNER_USER}" =~ ${identifier} ]]  || die "DB_OWNER_USER must match ${identifier}"
[[ "${RABBITMQ_VHOST}" =~ ${identifier} ]] || die "RABBITMQ_VHOST must match ${identifier}"
[[ "${RABBITMQ_APP_USER}" =~ ${identifier} ]] || die "RABBITMQ_APP_USER must match ${identifier}"
case "${DB_OWNER_USER}" in postgres|"${MICHIPEY_APP_DB_ROLE}") die "DB_OWNER_USER cannot be '${DB_OWNER_USER}'";; esac
for var in DB_OWNER_PASSWORD DB_APP_PASSWORD RABBITMQ_APP_PASSWORD; do
  value="${!var}"
  [[ "${value}" != change-me* ]] || die "${var} still has the placeholder value; edit provision/michipey.env"
  (( ${#value} >= 16 )) || die "${var} needs at least 16 characters"
done
unset value
[[ "${DB_OWNER_PASSWORD}" != "${DB_APP_PASSWORD}" ]] || die "DB_OWNER_PASSWORD and DB_APP_PASSWORD must be different"

missing_optional=()
for var in PEY_API_KEY PEY_WEBHOOK_SECRET PEY_BANK_ACCOUNT_ID NGROK_AUTHTOKEN NGROK_DOMAIN DEV_STAFF_EMAIL DEV_STAFF_PASSWORD; do
  [[ -n "${!var:-}" ]] || missing_optional+=("${var}")
done
if (( ${#missing_optional[@]} > 0 )); then
  log_warn "Empty in michipey.env (the related step is skipped; fill them in and run again): ${missing_optional[*]}"
fi
if [[ -n "${DEV_STAFF_PASSWORD:-}" ]] && (( ${#DEV_STAFF_PASSWORD} < 12 )); then
  die "DEV_STAFF_PASSWORD needs at least 12 characters"
fi
if [[ -n "${PEY_WEBHOOK_SECRET:-}" && "${PEY_WEBHOOK_SECRET}" != whsec_* ]]; then
  die "PEY_WEBHOOK_SECRET must start with whsec_ (copy it from the Pey portal)"
fi
log_ok "configuration loaded (database=${DB_NAME}, owner=${DB_OWNER_USER}, app role=${MICHIPEY_APP_DB_ROLE}; values not shown)"

# ============================================================================
step 2 "Package index (apt update) and base tools"
# ============================================================================
run_quiet "apt update" sudo apt-get update
apt_install curl gnupg git jq openssl unzip less nano procps iproute2 netcat-openbsd
log_ok "base tools installed"

# ============================================================================
step 3 ".NET 10 SDK (Ubuntu archive package ${DOTNET_PACKAGE})"
# ============================================================================
if dpkg -s "${DOTNET_PACKAGE}" >/dev/null 2>&1; then
  log_info "${DOTNET_PACKAGE} already installed"
else
  apt_install "${DOTNET_PACKAGE}"
fi
sudo tee /etc/profile.d/michipey.sh >/dev/null <<EOF
# MichiPey development environment (written by bootstrap.sh)
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export MICHIPEY_ARTIFACTS_PATH=\${HOME}/.cache/michipey/artifacts
export PATH="\${PATH}:\${HOME}/.dotnet/tools"
EOF
sudo chmod 0644 /etc/profile.d/michipey.sh
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
log_ok "dotnet SDK $(dotnet --version)"

# ============================================================================
step 4 "PostgreSQL ${PG_VERSION}: install and cluster"
# ============================================================================
# The cluster is created by this script, not by the package, so existing data is never overwritten.
sudo install -d -m 0755 /etc/postgresql-common
echo "create_main_cluster = false" | sudo tee /etc/postgresql-common/createcluster.conf >/dev/null
if dpkg -s "postgresql-${PG_VERSION}" >/dev/null 2>&1; then
  log_info "postgresql-${PG_VERSION} already installed"
else
  apt_install "postgresql-${PG_VERSION}" "postgresql-client-${PG_VERSION}"
fi
sudo chown postgres:postgres /var/lib/postgresql /var/backups/michipey
sudo chmod 0750 /var/lib/postgresql

if sudo test -f "${PG_CONF_DIR}/postgresql.conf"; then
  log_info "cluster ${PG_VERSION}/${PG_CLUSTER} already configured"
elif sudo test -f "${PG_DATA_DIR}/PG_VERSION"; then
  # Container was recreated: the data folder on Windows survived, the configuration in /etc did not.
  # pg_createcluster adopts an existing data directory when it contains the three configuration files.
  log_info "existing data found in ${PG_DATA_DIR} (Windows folder); adopting it"
  # pg_hba.conf is rewritten completely in step 5; a minimal one is enough for the adoption.
  for f in postgresql.conf pg_ident.conf; do
    sudo -u postgres cp "/usr/share/postgresql/${PG_VERSION}/${f}.sample" "${PG_DATA_DIR}/${f}"
  done
  echo "local all postgres peer" | sudo -u postgres tee "${PG_DATA_DIR}/pg_hba.conf" >/dev/null
  run_quiet "pg_createcluster (adopt existing data)" sudo pg_createcluster "${PG_VERSION}" "${PG_CLUSTER}"
else
  run_quiet "pg_createcluster (new)" sudo pg_createcluster --encoding UTF8 --locale C.UTF-8 "${PG_VERSION}" "${PG_CLUSTER}"
fi
log_ok "$(/usr/lib/postgresql/${PG_VERSION}/bin/postgres --version)"

# ============================================================================
step 5 "PostgreSQL ${PG_VERSION}: configuration and start"
# ============================================================================
# Settings go to conf.d/ (included from postgresql.conf), so the packaged file stays untouched.
sudo install -d -o postgres -g postgres -m 0755 "${PG_CONF_DIR}/conf.d"
if ! sudo grep -Eq "^[[:space:]]*include_dir[[:space:]]*=[[:space:]]*'conf.d'" "${PG_CONF_DIR}/postgresql.conf"; then
  echo "include_dir = 'conf.d'" | sudo -u postgres tee -a "${PG_CONF_DIR}/postgresql.conf" >/dev/null
fi
sudo -u postgres tee "${PG_CONF_DIR}/conf.d/10-michipey.conf" >/dev/null <<EOF
# MichiPey development settings (written by bootstrap.sh)
listen_addresses = '*'
port = ${MICHIPEY_PG_PORT:-5432}
password_encryption = 'scram-sha-256'
timezone = 'UTC'
log_timezone = 'UTC'
log_connections = on
log_line_prefix = '%m [%p] %q%u@%d '
EOF

# Whole file managed here (rewritten on every run). Local socket: peer authentication. TCP: passwords
# (SCRAM) only from the container itself and from the Docker network, which is how Windows reaches
# the port published on Windows (127.0.0.1:45432 by default, see the Vagrantfile). The superuser never logs in over TCP.
sudo -u postgres tee "${PG_CONF_DIR}/pg_hba.conf" >/dev/null <<'EOF'
# Managed by michi-pey-backend/provision/bootstrap.sh: local edits are overwritten.
# TYPE  DATABASE  USER      ADDRESS        METHOD
local   all       postgres                 peer
local   all       all                      peer
host    all       postgres  all            reject
host    all       all       127.0.0.1/32   scram-sha-256
host    all       all       ::1/128        scram-sha-256
host    all       all       samenet        scram-sha-256
EOF
sudo michipey-services start >/dev/null || true
if pg_lsclusters --no-header | grep -q online; then
  sudo pg_ctlcluster "${PG_VERSION}" "${PG_CLUSTER}" reload
else
  die "PostgreSQL did not start; see /var/log/postgresql/postgresql-${PG_VERSION}-${PG_CLUSTER}.log"
fi
log_ok "$(pg_lsclusters --no-header)"

# ============================================================================
step 6 "PostgreSQL ${PG_VERSION}: roles and databases"
# ============================================================================
# Values reach SQL only as psql variables (:'x' literal, :"x" identifier): nothing is concatenated
# into SQL text. Passwords travel as environment variables read with \getenv, never as arguments.
psql_admin() {
  sudo -u postgres --preserve-env=DB_OWNER_PASSWORD,DB_APP_PASSWORD psql -X -q -v ON_ERROR_STOP=1 "$@"
}
sql_true() { psql_admin -tA "$@" | grep -qx 1; }

for role in "${DB_OWNER_USER}" "${MICHIPEY_APP_DB_ROLE}"; do
  if ! sql_true -v name="${role}" <<< "SELECT 1 FROM pg_roles WHERE rolname = :'name';"; then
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
log_info "passwords applied to ${DB_OWNER_USER} and ${MICHIPEY_APP_DB_ROLE}"

for db in "${DB_NAME}" "${DB_NAME}${TEST_DB_SUFFIX}"; do
  if ! sql_true -v name="${db}" <<< "SELECT 1 FROM pg_database WHERE datname = :'name';"; then
    psql_admin -v db="${db}" -v owner="${DB_OWNER_USER}" <<< 'CREATE DATABASE :"db" OWNER :"owner" ENCODING '"'"'UTF8'"'"' TEMPLATE template0;'
    log_info "database ${db} created"
  fi
  psql_admin -d "${db}" -v app="${MICHIPEY_APP_DB_ROLE}" -v db="${db}" <<'SQL'
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE :"db" TO :"app";
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
SQL
done
log_ok "databases ${DB_NAME} and ${DB_NAME}${TEST_DB_SUFFIX} ready (schema is created in step 11)"

# ============================================================================
step 7 "RabbitMQ: install, configuration, vhost and user"
# ============================================================================
if dpkg -s rabbitmq-server >/dev/null 2>&1; then
  log_info "rabbitmq-server already installed"
else
  apt_install rabbitmq-server
fi
sudo tee /etc/rabbitmq/rabbitmq.conf >/dev/null <<EOF
# MichiPey development settings (written by bootstrap.sh)
listeners.tcp.default = ${MICHIPEY_AMQP_PORT:-5672}
management.tcp.port = ${MICHIPEY_RABBITMQ_UI_PORT:-15672}
loopback_users.guest = true
log.console = false
log.file.level = info
EOF
run_quiet "enable management plugin" sudo rabbitmq-plugins enable --offline rabbitmq_management
sudo michipey-services start >/dev/null || die "RabbitMQ did not start; see /var/log/rabbitmq/"

if ! sudo rabbitmqctl -q list_vhosts | grep -qx "${RABBITMQ_VHOST}"; then
  run_quiet "create vhost ${RABBITMQ_VHOST}" sudo rabbitmqctl add_vhost "${RABBITMQ_VHOST}"
fi
# The password goes through stdin, never on the command line.
if sudo rabbitmqctl -q list_users | awk '{print $1}' | grep -qx "${RABBITMQ_APP_USER}"; then
  printf '%s' "${RABBITMQ_APP_PASSWORD}" | run_quiet "update password of ${RABBITMQ_APP_USER}" sudo rabbitmqctl change_password "${RABBITMQ_APP_USER}"
else
  printf '%s' "${RABBITMQ_APP_PASSWORD}" | run_quiet "create user ${RABBITMQ_APP_USER}" sudo rabbitmqctl add_user "${RABBITMQ_APP_USER}"
fi
run_quiet "tag ${RABBITMQ_APP_USER} for the management UI" sudo rabbitmqctl set_user_tags "${RABBITMQ_APP_USER}" management
run_quiet "permissions on ${RABBITMQ_VHOST}" sudo rabbitmqctl set_permissions -p "${RABBITMQ_VHOST}" "${RABBITMQ_APP_USER}" ".*" ".*" ".*"
if sudo rabbitmqctl -q list_users | awk '{print $1}' | grep -qx guest; then
  run_quiet "remove default guest user" sudo rabbitmqctl delete_user guest
fi
log_ok "RabbitMQ $(sudo rabbitmqctl -q version) — vhost ${RABBITMQ_VHOST}, user ${RABBITMQ_APP_USER}"

# ============================================================================
step 8 "ngrok agent (public HTTPS URL for Pey's webhooks)"
# ============================================================================
if command -v ngrok >/dev/null 2>&1; then
  log_info "ngrok already installed"
else
  sudo install -d -m 0755 /etc/apt/keyrings
  run_quiet "download ngrok signing key" bash -c "curl -fsSL https://ngrok-agent.s3.amazonaws.com/ngrok.asc | sudo tee /etc/apt/keyrings/ngrok.asc >/dev/null"
  echo "deb [signed-by=/etc/apt/keyrings/ngrok.asc] https://ngrok-agent.s3.amazonaws.com bookworm main" \
    | sudo tee /etc/apt/sources.list.d/ngrok.list >/dev/null
  run_quiet "apt update (ngrok repository)" sudo apt-get update
  apt_install ngrok
fi
if [[ -n "${NGROK_AUTHTOKEN:-}" ]]; then
  # Written by the vagrant user with owner-only permissions; the token never appears in a command line.
  (umask 077; mkdir -p "${HOME}/.config/ngrok"; cat > "${HOME}/.config/ngrok/ngrok.yml" <<EOF
version: "3"
agent:
  authtoken: ${NGROK_AUTHTOKEN}
  web_addr: 0.0.0.0:${MICHIPEY_NGROK_UI_PORT:-4040}
EOF
  )
  log_ok "$(ngrok version) configured (start it with: bash /vagrant/scripts/tunnel.sh)"
else
  log_warn "NGROK_AUTHTOKEN is empty: ngrok installed but not configured"
fi

# ============================================================================
step 9 "Application keys (JWT ES256, AES-256-GCM, HMAC)"
# ============================================================================
if load_env_file "${MICHIPEY_KEYS_FILE}" && [[ -n "${JWT_SIGNING_KEY_PEM_BASE64:-}" && -n "${FIELD_ENCRYPTION_KEY:-}" && -n "${HASH_KEY:-}" ]]; then
  log_info "provision/michipey.keys.env already exists; keeping it"
else
  if sql_true -d "${DB_NAME}" <<< "SELECT 1 FROM pg_tables WHERE schemaname = 'michipey' AND tablename = 'staff_user';" \
     && sql_true -d "${DB_NAME}" <<< "SELECT CASE WHEN EXISTS (SELECT 1 FROM michipey.staff_user) THEN 1 END;"; then
    die "provision/michipey.keys.env is missing but the database already holds encrypted data. Restore the file (or reset the database folder) before running again."
  fi
  (umask 077; cat > "${MICHIPEY_KEYS_FILE}" <<EOF
# Generated by bootstrap.sh on $(date -u +%Y-%m-%dT%H:%M:%SZ). Ignored by git. Do not share.
# Losing this file makes the encrypted columns of the local database unreadable.
JWT_SIGNING_KEY_PEM_BASE64=$(openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 2>/dev/null | base64 -w0)
FIELD_ENCRYPTION_KEY_VERSION=1
FIELD_ENCRYPTION_KEY=$(openssl rand -base64 32)
HASH_KEY=$(openssl rand -base64 32)
EOF
  )
  load_env_file "${MICHIPEY_KEYS_FILE}"
  log_ok "keys generated in provision/michipey.keys.env"
fi

# ============================================================================
step 10 "NuGet restore and build (${SOLUTION})"
# ============================================================================
cd "${MICHIPEY_DIR}"
run_quiet "dotnet restore" dotnet restore "${SOLUTION}"
run_quiet "dotnet build" dotnet build "${SOLUTION}" --no-restore -c Debug
log_ok "solution built (output in ${MICHIPEY_ARTIFACTS_PATH})"

# ============================================================================
step 11 "Database migrations, Wolverine storage and seed data"
# ============================================================================
tools() { dotnet run --project src/MichiPey.Tools --no-build -c Debug -- "$@"; }
(
  export_dotnet_config owner
  tools migrate
  export MichiPey__Database__Name="${DB_NAME}${TEST_DB_SUFFIX}"
  tools migrate
)
log_ok "schema michipey and Wolverine storage up to date in ${DB_NAME} and ${DB_NAME}${TEST_DB_SUFFIX}"

(
  export_dotnet_config owner
  if [[ -n "${PEY_BANK_ACCOUNT_ID:-}" ]]; then tools seed-bank-account; else log_warn "PEY_BANK_ACCOUNT_ID empty: no receiving bank account registered"; fi
  if [[ -n "${DEV_STAFF_EMAIL:-}" && -n "${DEV_STAFF_PASSWORD:-}" ]]; then tools seed-staff; else log_warn "DEV_STAFF_* empty: no staff user created"; fi
)

current_step="done"
log_step "Bootstrap finished"
cat <<EOF
    Start the API:        bash /vagrant/scripts/run-api.sh       -> Windows: http://127.0.0.1:48080/health/ready
    Start the Worker:     bash /vagrant/scripts/run-worker.sh    (second terminal)
    Start the tunnel:     bash /vagrant/scripts/tunnel.sh        (third terminal; inspector on Windows: http://127.0.0.1:44040)
    Run the tests:        bash /vagrant/scripts/test.sh
    Back up the database: bash /vagrant/scripts/db-backup.sh

    PostgreSQL from Windows: 127.0.0.1:45432, database ${DB_NAME}, users ${DB_OWNER_USER} / ${MICHIPEY_APP_DB_ROLE}
    RabbitMQ UI:             http://127.0.0.1:45673 (user ${RABBITMQ_APP_USER})
    Pey webhook URL:         https://${NGROK_DOMAIN:-<NGROK_DOMAIN>}/webhooks/pey
    Log of this run:         ${LOG_FILE}
    (Windows ports are the Vagrantfile defaults; MICHIPEY_HOST_* variables change them.)
EOF
