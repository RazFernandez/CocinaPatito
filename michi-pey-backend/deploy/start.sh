#!/bin/sh
# Entry point of the production image (../Dockerfile). Starts the process named by MICHIPEY_SERVICE.
set -eu

case "${MICHIPEY_SERVICE:-}" in
  api)
    # Hosts such as Railway give the port in PORT. Kestrel listens on every interface, IPv4 and IPv6.
    export ASPNETCORE_HTTP_PORTS="${PORT:-8080}"
    # The content root is the working directory: appsettings.json lives next to the DLL.
    cd /app/api
    exec dotnet MichiPey.Api.dll
    ;;
  worker)
    cd /app/worker
    exec dotnet MichiPey.Worker.dll
    ;;
  *)
    echo "MICHIPEY_SERVICE must be 'api' or 'worker' (current value: '${MICHIPEY_SERVICE:-}')." >&2
    exit 64
    ;;
esac
