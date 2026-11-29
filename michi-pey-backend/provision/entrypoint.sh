#!/usr/bin/env bash
# MichiPey container entrypoint (PID 1 is tini, added by `--init` in the Vagrantfile).
#  1. Generates this container's SSH host keys (first start only).
#  2. Starts PostgreSQL and RabbitMQ if bootstrap.sh already installed them.
#  3. Runs sshd in the foreground; on `vagrant halt` (SIGTERM) stops the services cleanly first.
set -u

ssh-keygen -A >/dev/null

/usr/local/sbin/michipey-services start || echo "[entrypoint] WARN: some services did not start; see 'sudo michipey-services status'"

/usr/sbin/sshd -D -e &
sshd_pid=$!

shutdown() {
  echo "[entrypoint] stopping services"
  /usr/local/sbin/michipey-services stop || true
  kill -TERM "${sshd_pid}" 2>/dev/null || true
}
trap shutdown TERM INT

wait "${sshd_pid}"
