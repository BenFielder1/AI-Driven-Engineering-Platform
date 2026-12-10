#!/bin/sh
# Tevrin backend container entrypoint (FR-106, D-V3-10, FR-478, D-1.0.0-18).
#
# One image serves every backend host; TEVRIN_HOST picks which one starts (FR-478):
#   api (or unset)  /app/Tevrin.Api.dll                         private API + job workers, the only host with /data
#   auth            /app/hosts/auth/Tevrin.Auth.dll             OpenIddict auth server (public, stateless, no volume)
#   consumer        /app/hosts/consumer/Tevrin.ConsumerApi.dll  consumer API for developer apps (public, stateless, no volume)
# Any other value stops the container with one error line. Each host runs from its own publish folder (its own
# appsettings.json and deps), so the working directory is that folder: the content root is the current directory.
#
# Started as root (Railway, plain `docker run`): for `api`, the /data volume may be a fresh, root-owned mount. Create
# the keys and workspaces folders, hand them to $APP_UID, then drop to $APP_UID with setpriv. The app never runs as
# root. `auth` and `consumer` have no volume, so they only drop privileges.
# Started non-root (Kubernetes: runAsNonRoot, runAsUser 1654, fsGroup owns the volume): run directly.
#
# With no arguments, or arguments that aren't a command (app switches like --urls), this starts the selected host. A
# command as the first argument (e.g. /app/efbundle --connection ...) runs that instead, as $APP_UID when started as
# root (TEVRIN_HOST is then ignored).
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

HOST="${TEVRIN_HOST:-api}"
if [ "$#" -eq 0 ] || ! command -v "$1" >/dev/null 2>&1; then
    case "$HOST" in
        api) HOST_DIR=/app; HOST_DLL=Tevrin.Api.dll ;;
        auth) HOST_DIR=/app/hosts/auth; HOST_DLL=Tevrin.Auth.dll ;;
        consumer) HOST_DIR=/app/hosts/consumer; HOST_DLL=Tevrin.ConsumerApi.dll ;;
        *)
            echo "error: TEVRIN_HOST='$HOST' is not a Tevrin host; use api (the default when unset), auth or consumer." >&2
            exit 64 ;;
    esac
    if [ ! -f "$HOST_DIR/$HOST_DLL" ]; then
        echo "error: TEVRIN_HOST=$HOST, but this image has no $HOST_DIR/$HOST_DLL (the $HOST host isn't built into this version)." >&2
        exit 64
    fi
    cd "$HOST_DIR"
    set -- dotnet "$HOST_DIR/$HOST_DLL" "$@"
else
    HOST="command"
fi

if [ "$(id -u)" != "0" ]; then
    exec "$@"
fi

# Stateless hosts (auth, consumer) have no /data volume: nothing to create or hand over.
if [ "$HOST" = auth ] || [ "$HOST" = consumer ]; then
    exec setpriv --reuid="$APP_UID" --regid="$APP_UID" --clear-groups -- "$@"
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
