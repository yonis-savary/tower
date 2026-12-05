#!/bin/sh
# The safety net of `make deploy`, run on the host :
#   release.sh keep   tags the running image of Tower as the previous release, before the build replaces it
#   release.sh watch  checks /api/health for WATCH_SECONDS after the deploy ; past FAILURES_IN_A_ROW
#                     failed checks, empties the caches and restarts Tower, and as a last resort brings
#                     the previous release back and writes DEGRADED_FILE, which the application shows
#                     (App/Domain/Release/DegradedMode)
# The database is never rolled back : the previous release runs on the migrated schema.
set -u

cd "$(dirname "$0")/.."

PROD="docker compose -f docker-compose.yml"
WATCH_SECONDS=${WATCH_SECONDS:-300}
CHECK_INTERVAL=${CHECK_INTERVAL:-15}
FAILURES_IN_A_ROW=3
DEGRADED_FILE=Storage/release-degraded.json

# A rolled back release answers, the others leave the application down
degrade() {
    printf '{"since": "%s", "state": "%s", "failing": "%s"}\n' "$(date -Iseconds)" "$1" "$2" > "$DEGRADED_FILE"
}

log() {
    echo "$(date '+%Y-%m-%d %H:%M:%S') $*"
}

app_image() {
    $PROD config --images | grep -- '-app$' | sort -u
}

# The status Tower answers from inside its container : 000 when nothing answers at all
status() {
    code=$($PROD exec -T app curl -s -o /dev/null -m 10 -w '%{http_code}' http://127.0.0.1:8080/api/health 2>/dev/null)
    echo "${code:-000}"
}

# True once the application answers 200, within a minute
recovers() {
    for _ in 1 2 3 4; do
        sleep "$CHECK_INTERVAL"
        [ "$(status)" = 200 ] && return 0
    done
    return 1
}

empty_caches() {
    rm -rf Storage/Cache/*
}

keep() {
    rm -f "$DEGRADED_FILE"
    image=$(app_image)
    if docker image inspect "$image" > /dev/null 2>&1; then
        docker tag "$image" "$image:previous"
        log "Kept $image as $image:previous"
    fi
}

recover() {
    failing=$1

    log "Emptying the caches and restarting Tower"
    empty_caches
    $PROD restart app
    recovers && { log "Recovered by emptying the caches"; return; }

    image=$(app_image)
    if ! docker image inspect "$image:previous" > /dev/null 2>&1; then
        log "No previous release to bring back : the application stays down"
        degrade no_previous_release "$failing"
        return
    fi

    log "Bringing the previous release back"
    docker tag "$image:previous" "$image"
    empty_caches
    $PROD up -d --no-build
    if recovers; then
        log "The previous release answers : run make deploy once the cause is fixed"
        degrade rolled_back "$failing"
        return
    fi
    log "The previous release does not answer either"
    degrade previous_release_down "$failing"
}

watch() {
    failures=0
    elapsed=0
    log "Watching the release for $WATCH_SECONDS seconds"
    while [ "$elapsed" -lt "$WATCH_SECONDS" ]; do
        code=$(status)
        if [ "$code" = 200 ]; then
            failures=0
        else
            failures=$((failures + 1))
            log "Health check answered $code ($failures in a row)"
            if [ "$failures" -ge "$FAILURES_IN_A_ROW" ]; then
                recover "$code"
                return
            fi
        fi
        sleep "$CHECK_INTERVAL"
        elapsed=$((elapsed + CHECK_INTERVAL))
    done
    log "The release answered for $WATCH_SECONDS seconds"
}

case "${1:-}" in
    keep) keep ;;
    watch) watch ;;
    *) echo "usage: $0 keep|watch" >&2; exit 1 ;;
esac
