.PHONY: dev dev-down build up down deploy exec test sdk

# Production reads docker-compose.yml only, never the development override
PROD = docker compose -f docker-compose.yml
APP = $(PROD) run --rm app App
EXEC = docker compose exec app

# Tests run in the SDK image : no .NET needed on your machine
DOTNET_HOME = $(CURDIR)/Storage/.dotnet
DOTNET = docker run --rm --user $$(id -u):$$(id -g) -e HOME=/home/dev -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
	-v $(DOTNET_HOME):/home/dev -v $(CURDIR):/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet

# make exec <command> : the words after exec are the command, not targets. A command with options
# goes in quotes (make exec "migrate:rollback --steps=2"), make would read them as its own
ifeq (exec,$(firstword $(MAKECMDGOALS)))
COMMAND := $(wordlist 2,$(words $(MAKECMDGOALS)),$(MAKECMDGOALS))
$(eval .PHONY: $(subst :,\:,$(COMMAND)))
$(eval $(subst :,\:,$(COMMAND)):;@:)
.DEFAULT: ; @:
endif

# Docker would create a missing mounted directory as root, which the containers could not write in
Storage:
	mkdir -p Storage

# The framework is a submodule : the image is built from its sources
lib/cube/Cube/Cube.csproj:
	git submodule update --init

dev: Storage lib/cube/Cube/Cube.csproj
	docker compose up -d --build
	@echo "Backend : http://$$(docker compose port app 8080)"
	cd Frontend && npm run dev

dev-down:
	docker compose down

build: lib/cube/Cube/Cube.csproj
	$(PROD) build

up: Storage
	$(PROD) up -d --remove-orphans

down:
	$(PROD) down

# The previous release answers during the build and the migrations : keep migrations compatible with it
# --remove-orphans stops the services a release no longer has
# Docker/release.sh then watches the release for 5 minutes, in the background so that the session can
# end : it repairs or rolls back a release that stops answering, see its log in Storage/Logs/release.log
# --skip-generation : the models are generated and committed in development, the published image has no
# App.csproj to write them into (migrate:migrate only skips it by itself when env starts with prod)
deploy: Storage
	git pull
	git submodule update --init
	./Docker/release.sh keep
	$(MAKE) build
	$(APP) migrate:migrate --skip-generation
	$(PROD) up -d --remove-orphans
	mkdir -p Storage/Logs
	setsid nohup ./Docker/release.sh watch >> Storage/Logs/release.log 2>&1 < /dev/null &

# A Tower command (make exec app:create-user you@example.com), in the running container, else in a
# one-off one (first install, stopped stack). Without a command, a shell
exec:
	@if [ -n "$$(docker compose ps -q --status running app 2>/dev/null)" ]; then \
		$(EXEC) $(if $(COMMAND),App $(COMMAND),bash); \
	else \
		$(PROD) run --rm app $(if $(COMMAND),App $(COMMAND),bash); \
	fi

test: lib/cube/Cube/Cube.csproj
	mkdir -p $(DOTNET_HOME)
	$(DOTNET) test --project Tests/Tests.csproj

# The OpenAPI document of the routes, then the client of the frontend generated from it. In the SDK image, like the
# tests : the command reads no database, the stack does not have to run
sdk: Storage lib/cube/Cube/Cube.csproj
	mkdir -p $(DOTNET_HOME)
	$(DOTNET) run --project App -- make:openapi
	cp Storage/openapi.json Frontend/openapi.json
	cd Frontend && npm run api:generate
