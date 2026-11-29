#!/usr/bin/env bash
# michipey-services start|stop|status
#
# Containers have no systemd, so this script starts and stops the services that bootstrap.sh installs.
# Services that are not installed yet are skipped. Installed in the image as /usr/local/sbin/michipey-services
# and called by the entrypoint (start on `vagrant up`, stop on `vagrant halt`) and by bootstrap.sh.
# Must run as root: `sudo michipey-services status`.
set -uo pipefail

readonly PG_VERSION="18"
readonly PG_CLUSTER="main"
readonly RABBITMQ_LOG="/var/log/rabbitmq/michipey-startup.log"

log() { printf '[%(%Y-%m-%d %H:%M:%S)T] [services] %s\n' -1 "$*"; }

if [[ ${EUID} -ne 0 ]]; then
  echo "michipey-services must run as root: sudo michipey-services $*" >&2
  exit 1
fi

pg_installed()     { [[ -x "/usr/lib/postgresql/${PG_VERSION}/bin/postgres" ]]; }
pg_has_cluster()   { [[ -f "/etc/postgresql/${PG_VERSION}/${PG_CLUSTER}/postgresql.conf" ]]; }
pg_online()        { pg_lsclusters --no-header 2>/dev/null | awk -v v="${PG_VERSION}" -v c="${PG_CLUSTER}" '$1==v && $2==c {print $4}' | grep -q online; }
rabbit_installed() { [[ -x /usr/sbin/rabbitmq-server ]]; }
rabbit_running()   { rabbitmq-diagnostics -q check_running >/dev/null 2>&1; }

# The data folders are bind mounts from Windows: make sure their owner is right before starting.
prepare_dirs() {
  chown postgres:postgres /var/lib/postgresql /var/backups/michipey 2>/dev/null || true
  chmod 0750 /var/lib/postgresql 2>/dev/null || true
}

start_postgres() {
  if ! pg_installed;   then log "PostgreSQL: not installed yet (run bootstrap.sh)"; return 0; fi
  if ! pg_has_cluster; then log "PostgreSQL: no cluster configured yet (run bootstrap.sh)"; return 0; fi
  if pg_online; then log "PostgreSQL ${PG_VERSION}: already running"; return 0; fi
  prepare_dirs
  if pg_ctlcluster "${PG_VERSION}" "${PG_CLUSTER}" start; then
    log "PostgreSQL ${PG_VERSION}: started"
  else
    log "PostgreSQL ${PG_VERSION}: FAILED to start; see /var/log/postgresql/postgresql-${PG_VERSION}-${PG_CLUSTER}.log"
    return 1
  fi
}

start_rabbitmq() {
  if ! rabbit_installed; then log "RabbitMQ: not installed yet (run bootstrap.sh)"; return 0; fi
  if rabbit_running; then log "RabbitMQ: already running"; return 0; fi
  install -d -o rabbitmq -g rabbitmq /var/log/rabbitmq
  # The packaged wrapper switches to the rabbitmq user by itself.
  setsid nohup /usr/sbin/rabbitmq-server >>"${RABBITMQ_LOG}" 2>&1 < /dev/null &
  for _ in $(seq 1 60); do
    if rabbit_running; then log "RabbitMQ: started"; return 0; fi
    sleep 1
  done
  log "RabbitMQ: FAILED to start within 60 s; see ${RABBITMQ_LOG} and /var/log/rabbitmq/"
  return 1
}

stop_postgres() {
  if pg_installed && pg_online; then
    pg_ctlcluster "${PG_VERSION}" "${PG_CLUSTER}" stop -m fast && log "PostgreSQL ${PG_VERSION}: stopped"
  fi
}

stop_rabbitmq() {
  if rabbit_installed && rabbit_running; then
    rabbitmqctl -q stop && log "RabbitMQ: stopped"
  fi
}

status() {
  if pg_installed; then pg_lsclusters; else echo "PostgreSQL: not installed"; fi
  if rabbit_installed; then
    if rabbit_running; then echo "RabbitMQ: running"; else echo "RabbitMQ: stopped"; fi
  else
    echo "RabbitMQ: not installed"
  fi
}

case "${1:-}" in
  start)
    rc=0
    start_postgres || rc=1
    start_rabbitmq || rc=1
    exit "${rc}"
    ;;
  stop)
    stop_rabbitmq
    stop_postgres
    ;;
  restart)
    stop_rabbitmq; stop_postgres
    start_postgres; start_rabbitmq
    ;;
  status)
    status
    ;;
  *)
    echo "usage: michipey-services start|stop|restart|status" >&2
    exit 2
    ;;
esac
