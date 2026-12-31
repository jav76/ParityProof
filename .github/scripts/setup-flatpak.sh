#!/usr/bin/env bash
set -euo pipefail

# Prepares an Ubuntu runner for packaging/linux/build-flatpak.sh.
RUNTIME="org.freedesktop.Platform//26.08"
MAX_ATTEMPTS=3
RETRY_DELAY_SECONDS=15

retry() {
    local attempt
    for ((attempt = 1; attempt < MAX_ATTEMPTS; attempt++)); do
        if "$@"; then
            return 0
        fi
        echo "::warning::Attempt $attempt of $MAX_ATTEMPTS failed: $*"
        sleep "$RETRY_DELAY_SECONDS"
    done
    "$@"
}

sudo apt-get update -o Acquire::Retries=3 || true
sudo apt-get install -y --no-install-recommends -o Acquire::Retries=3 flatpak

retry flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
retry flatpak install --user --noninteractive -y flathub "$RUNTIME"

# Ubuntu can block the user namespaces that sandboxes need. Lift that only if a sandbox really cannot start.
if ! flatpak run --command=true "$RUNTIME"; then
    echo "::warning::The sandbox could not start, so unprivileged user namespaces are allowed on this runner."
    sudo sysctl -w kernel.apparmor_restrict_unprivileged_userns=0
    flatpak run --command=true "$RUNTIME"
fi
