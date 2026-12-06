#!/usr/bin/env bash
# Runs every test project. Integration tests use the database <DB_NAME>_test (owner role); without
# provision/michipey.env they are skipped and only the unit tests run.
#   bash /vagrant/scripts/test.sh                     all tests
#   bash /vagrant/scripts/test.sh --filter-class '*SplitCalculator*'   extra arguments go to dotnet test
set -Eeuo pipefail
source "$(dirname "$(readlink -f "$0")")/lib/common.sh"
if load_env_file "${MICHIPEY_ENV_FILE}"; then
  export MICHIPEY_TEST_DB_HOST="127.0.0.1"
  export MICHIPEY_TEST_DB_PORT="${MICHIPEY_PG_PORT:-5432}"
  export MICHIPEY_TEST_DB_NAME="${DB_NAME}_test"
  export MICHIPEY_TEST_DB_USER="${DB_OWNER_USER}"
  export MICHIPEY_TEST_DB_PASSWORD="${DB_OWNER_PASSWORD}"
  export MICHIPEY_TEST_DB_APP_PASSWORD="${DB_APP_PASSWORD}"
else
  log_warn "provision/michipey.env not found: database integration tests will be skipped"
fi
cd "${MICHIPEY_DIR}"
exec dotnet test --solution MichiPey.slnx "$@"
