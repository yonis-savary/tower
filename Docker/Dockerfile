# Tower: one .NET process serves the API, the frontend and the websockets, and runs the queues and the schedules.
# Built from the root of the repository, with the cube-cs submodule checked out (git submodule update --init)

# Connector zipapp, downloaded from the frontend: __main__.py and the tower_connector package, with websockets.
# No shebang : Tower appends the embedded config to the archive
# The optional C speedups of websockets would tie the archive to this architecture
FROM python:3.13-alpine AS connector

WORKDIR /build

COPY Connector/ ./
RUN pip install --no-compile --target app -r requirements.txt \
    && cp -r src/__main__.py src/tower_connector app/ \
    && find app -name '__pycache__' -prune -exec rm -rf {} + \
    && find app -name '*.so' -delete \
    && rm -rf app/bin app/*.dist-info \
    && python -m zipapp app --compress --output tower-connector.pyz


# Frontend build, served by App/Web/FrontendServer
FROM node:22-alpine AS frontend

WORKDIR /build

COPY Frontend/package.json Frontend/package-lock.json ./
RUN npm ci

COPY Frontend/ ./
RUN npm run build


# Development : the SDK, your project mounted over /var/tower (see docker-compose.override.yml)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dev

# The owner of Storage/ and .env on the host, which every process runs as (see .env.example)
ARG UID=1000
ARG GID=1000

# -o : the host ids may already belong to a user of the image (`ubuntu` is 1000 in the .NET images)
RUN groupadd -o -g ${GID} tower \
    && useradd -o -m -u ${UID} -g ${GID} tower \
    && mkdir -p /var/tower /home/tower/.nuget \
    && chown tower:tower /var/tower /home/tower/.nuget

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    ASPNETCORE_HTTP_PORTS=8080

COPY --from=connector /build/tower-connector.pyz /opt/tower/tower-connector.pyz

# `App <command>` runs a command, as in production
RUN printf '#!/bin/sh\nexec dotnet run --project /var/tower/App --no-launch-profile -- "$@"\n' > /usr/local/bin/App \
    && chmod +x /usr/local/bin/App

USER tower
WORKDIR /var/tower

CMD ["dotnet", "watch", "--project", "App", "--non-interactive", "run", "--", "web:serve"]


FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

# The restore stays cached while only the code changes
COPY global.json ./
COPY lib/cube/Directory.Build.props lib/cube/
COPY lib/cube/Cube/Cube.csproj lib/cube/Cube/
COPY App/App.csproj App/
RUN dotnet restore App/App.csproj

COPY lib/cube/Cube/ lib/cube/Cube/
COPY App/ App/
RUN dotnet publish App/App.csproj --no-restore -c Release -o /out


# Production : the published binary, the frontend build, the agent kit and the connector. The image never changes
# once built; Storage/ and .env are mounted
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS prod

ARG UID=1000
ARG GID=1000

# curl answers the health checks of docker-compose.yml and Docker/release.sh
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && groupadd -o -g ${GID} tower \
    && useradd -o -m -u ${UID} -g ${GID} tower \
    && mkdir -p /var/tower/Storage \
    && chown -R tower:tower /var/tower

# The working directory holds what Tower reads by a relative path : Storage/, .env, Frontend/dist and Agents/
WORKDIR /var/tower

COPY --from=build /out /opt/tower/app
COPY --from=connector /build/tower-connector.pyz /opt/tower/tower-connector.pyz
COPY --from=frontend /build/dist ./Frontend/dist
COPY Agents/ ./Agents/

# `App <command>` runs a command, such as App migrate:migrate ; App web:serve serves on ASPNETCORE_HTTP_PORTS
ENV PATH="/opt/tower/app:${PATH}" \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

USER tower

EXPOSE 8080
CMD ["App", "web:serve"]
