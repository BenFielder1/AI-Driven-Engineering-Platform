#!/bin/sh
# Tevrin API container entrypoint (FR-106, D-V3-10).
#
# Started as root (Railway, plain `docker run`): the /data volume may be a fresh, root-owned mount. Create the keys and
# workspaces folders, hand them to $APP_UID, then drop to $APP_UID with setpriv. The app never runs as root.
# Started non-root (Kubernetes: runAsNonRoot, runAsUser 1654, fsGroup owns the volume): run directly.
#
# With no arguments, or arguments that aren't a command (app switches like --urls), this starts the API. A command as
# the first argument (e.g. /app/efbundle --connection ...) runs that instead, as $APP_UID when started as root.
set -eu

APP_UID="${APP_UID:-1654}"
# FR-368 (§4.85): TEVRIN_DATA_DIR, else /data. The pre-0.8.0 AIDE_DATA_DIR is no longer read: set without
# TEVRIN_DATA_DIR it stops the container (one error line), so a missed rename can't move the data folder.
if [ -z "${TEVRIN_DATA_DIR:-}" ] && [ -n "${AIDE_DATA_DIR:-}" ]; then
    echo "error: config name AIDE_DATA_DIR is no longer read since 0.9.0 and TEVRIN_DATA_DIR isn't set; rename it to TEVRIN_DATA_DIR." >&2
    exit 1
elif [ -n "${TEVRIN_DATA_DIR:-}" ] && [ -n "${AIDE_DATA_DIR:-}" ]; then
    echo "warning: config name AIDE_DATA_DIR is ignored because TEVRIN_DATA_DIR is set; remove the old name." >&2
fi
DATA_DIR="${TEVRIN_DATA_DIR:-/data}"

if [ "$#" -eq 0 ] || ! command -v "$1" >/dev/null 2>&1; then
    set -- dotnet /app/Tevrin.Api.dll "$@"
fi

if [ "$(id -u)" != "0" ]; then
    exec "$@"
fi

mkdir -p "$DATA_DIR/keys" "$DATA_DIR/workspaces"
# The mount point itself: never recursive (the volume may be remounted root-owned on every deploy).
chown "$APP_UID:$APP_UID" "$DATA_DIR"
for dir in "$DATA_DIR/keys" "$DATA_DIR/workspaces"; do
    # Walk a tree only while it isn't ours yet (fresh, or written as root before); afterwards this is one stat.
    if [ "$(stat -c %u "$dir")" != "$APP_UID" ]; then
        chown -R "$APP_UID:$APP_UID" "$dir"
    fi
done

exec setpriv --reuid="$APP_UID" --regid="$APP_UID" --clear-groups -- "$@"
