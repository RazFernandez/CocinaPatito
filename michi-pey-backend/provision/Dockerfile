# syntax=docker/dockerfile:1
#
# MichiPey backend — development infrastructure image (used by ../Vagrantfile).
#
# Provides ONLY the infrastructure: the operating system, an SSH server for Vagrant, the users, the
# data folder and the network ports. Project dependencies (.NET SDK, PostgreSQL, RabbitMQ, ngrok,
# NuGet packages, database) are installed afterwards by bootstrap.sh.
#
# Not a production image: the API's production image will be a separate, minimal Dockerfile.

FROM ubuntu:26.04

ENV DEBIAN_FRONTEND=noninteractive \
    LANG=C.UTF-8 \
    LC_ALL=C.UTF-8 \
    TZ=Etc/UTC

# Network ports used by the applications. Single source of truth for the scripts inside the container;
# the Vagrantfile publishes each one on the host's 127.0.0.1 only.
ENV MICHIPEY_API_PORT=8080 \
    MICHIPEY_PG_PORT=5432 \
    MICHIPEY_AMQP_PORT=5672 \
    MICHIPEY_RABBITMQ_UI_PORT=15672 \
    MICHIPEY_NGROK_UI_PORT=4040

# SSH sessions do not inherit the container's ENV: publish the port numbers to them via pam_env.
RUN env | grep '^MICHIPEY_' >> /etc/environment

# Security patches for the base image, then the minimum Vagrant needs: SSH server and sudo.
RUN apt-get update \
 && apt-get upgrade -y \
 && apt-get install -y --no-install-recommends ca-certificates openssh-server sudo tzdata \
 && rm -rf /var/lib/apt/lists/*

# Users
#  - vagrant (uid 1000): the developer account used by `vagrant ssh` and by bootstrap.sh. Passwordless
#    sudo is a Vagrant requirement; the account has no usable password ('*'), so login is key-only.
#  - postgres (uid/gid 990): created here with fixed ids so the database files on the Windows folder
#    keep a stable owner when the container is destroyed and created again.
RUN userdel --remove ubuntu 2>/dev/null || true \
 && groupadd --gid 1000 vagrant \
 && useradd --uid 1000 --gid vagrant --create-home --shell /bin/bash vagrant \
 && usermod --password '*' vagrant \
 && printf 'vagrant ALL=(ALL) NOPASSWD:ALL\n' > /etc/sudoers.d/vagrant \
 && chmod 0440 /etc/sudoers.d/vagrant \
 && groupadd --system --gid 990 postgres \
 && useradd --system --uid 990 --gid postgres --home-dir /var/lib/postgresql --no-create-home \
            --shell /bin/bash postgres \
 && install -d -o postgres -g postgres -m 0750 /var/lib/postgresql \
 && install -d -o postgres -g postgres -m 0750 /var/backups/michipey

# SSH hardening: key authentication only, only the vagrant user, no root login, no forwarding of X11.
# Host keys are generated when the container starts, so no two containers share them.
COPY keys/vagrant-insecure.pub /home/vagrant/.ssh/authorized_keys
RUN chown -R vagrant:vagrant /home/vagrant/.ssh \
 && chmod 0700 /home/vagrant/.ssh \
 && chmod 0600 /home/vagrant/.ssh/authorized_keys \
 && rm -f /etc/ssh/ssh_host_* \
 && install -d -m 0755 /run/sshd \
 && printf '%s\n' \
      'PasswordAuthentication no' \
      'KbdInteractiveAuthentication no' \
      'PermitEmptyPasswords no' \
      'PermitRootLogin no' \
      'AllowUsers vagrant' \
      'X11Forwarding no' \
      'UseDNS no' \
      > /etc/ssh/sshd_config.d/10-michipey.conf

# Start/stop of the services that bootstrap.sh installs, and the container entrypoint.
COPY --chmod=0755 services.sh /usr/local/sbin/michipey-services
COPY --chmod=0755 entrypoint.sh /usr/local/sbin/michipey-entrypoint

EXPOSE 22 8080 5432 5672 15672 4040

# PostgreSQL data. The Vagrantfile mounts %LOCALAPPDATA%\MichiPey\postgres here.
VOLUME ["/var/lib/postgresql"]

CMD ["/usr/local/sbin/michipey-entrypoint"]
