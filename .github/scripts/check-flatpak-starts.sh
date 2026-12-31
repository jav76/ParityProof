#!/usr/bin/env bash
set -euo pipefail

# Usage: check-flatpak-starts.sh <flatpak_ref>
# Starts the installed app on the current X display and waits for its window. Run it with xvfb-run.
FLATPAK_REF="${1:?Flatpak ref required}"
WINDOW_TITLE='"ParityProof - '
TIMEOUT_SECONDS=60
SETTLE_SECONDS=5

APP_LOG=$(mktemp)
flatpak run --user "$FLATPAK_REF" > "$APP_LOG" 2>&1 &
APP_PID=$!

finish() {
    echo "=== App output ==="
    cat "$APP_LOG"
    rm -f "$APP_LOG"
    flatpak kill "${FLATPAK_REF%%/*}" 2> /dev/null || true
}
trap finish EXIT

for ((second = 0; second < TIMEOUT_SECONDS; second++)); do
    if ! kill -0 "$APP_PID" 2> /dev/null; then
        echo "::error::The app exited before it opened a window."
        exit 1
    fi

    WINDOWS=$(xwininfo -root -tree)
    if grep -F "$WINDOW_TITLE" <<< "$WINDOWS"; then
        sleep "$SETTLE_SECONDS"
        if ! kill -0 "$APP_PID" 2> /dev/null; then
            echo "::error::The app exited soon after it opened its window."
            exit 1
        fi
        echo "The app window opened."
        exit 0
    fi
    sleep 1
done

echo "::error::No app window after $TIMEOUT_SECONDS seconds. Windows found:"
echo "$WINDOWS"
exit 1
