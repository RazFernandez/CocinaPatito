# syntax=docker/dockerfile:1
#
# MichiPey backend — production image (Railway or any other container host).
#
# One image holds both processes. The variable MICHIPEY_SERVICE chooses which one starts
# (deploy/start.sh):
#   MICHIPEY_SERVICE=api      MichiPey.Api, HTTP on $PORT (8080 when PORT is not set)
#   MICHIPEY_SERVICE=worker   MichiPey.Worker (no HTTP)
#
# This is NOT the development container: that one is provision/Dockerfile (used by the Vagrantfile).
# Nothing secret is baked into the image; every setting arrives as an environment variable.

# ---- build ------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig MichiPey.slnx ./
COPY src/ src/
COPY db/migrations/ db/migrations/
# ContinuousIntegrationBuild=true turns on RestoreLockedMode: the build fails if packages.lock.json
# does not match, so the image always gets exactly the reviewed package versions.
RUN dotnet publish src/MichiPey.Api/MichiPey.Api.csproj -c Release -o /out/api -p:ContinuousIntegrationBuild=true \
 && dotnet publish src/MichiPey.Worker/MichiPey.Worker.csproj -c Release -o /out/worker -p:ContinuousIntegrationBuild=true

# ---- runtime ----------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_ENVIRONMENT=Production
WORKDIR /app
COPY --from=build /out/api ./api
COPY --from=build /out/worker ./worker
COPY deploy/start.sh ./start.sh
RUN chmod 0755 /app/start.sh
# Non-root user that the .NET images provide (APP_UID).
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["/app/start.sh"]
