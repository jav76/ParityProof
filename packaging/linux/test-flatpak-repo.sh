#!/usr/bin/env bash
set -euo pipefail

# Tests build-flatpak-repo.sh with dummy bundles, a throwaway key and a real Flatpak client.
# Everything stays in a temporary folder, so installed apps and keys are never touched.
#
# Usage: test-flatpak-repo.sh
BUILD_REPO="$(cd "$(dirname "$0")" && pwd)/build-flatpak-repo.sh"

APP_ID="io.github.jav76.ParityProof"
RUNTIME="org.freedesktop.Platform"
RUNTIME_VERSION="26.08"
HOST_ARCH=$(flatpak --default-arch)

WORK_DIR=$(mktemp -d -t "parityproof-flatpak-test-XXXXXX")
WEB_DIR="$WORK_DIR/web"
CLIENT_LOG="$WORK_DIR/client.log"
SERVER_PID=""

cleanup() {
    [ -z "$SERVER_PID" ] || kill "$SERVER_PID" 2> /dev/null || true
    for KEY_HOME in "$WORK_DIR"/key-*; do
        gpgconf --homedir "$KEY_HOME" --kill all 2> /dev/null || true
    done
    rm -rf "$WORK_DIR"
}
trap cleanup EXIT

export HOME="$WORK_DIR/home"
export FLATPAK_USER_DIR="$WORK_DIR/client"
export FLATPAK_SYSTEM_DIR="$WORK_DIR/system"
mkdir -p "$HOME" "$WEB_DIR"
unset GNUPGHOME

pass() { echo "ok: $1"; }

fail() {
    echo "::error::$1" >&2
    [ ! -s "$CLIENT_LOG" ] || cat "$CLIENT_LOG" >&2
    exit 1
}

expect_equal() {
    [ "$2" = "$3" ] || fail "$1: expected '$2', got '$3'."
    pass "$1"
}

# Usage: expect_failure <description> <text the output must contain> <command...>
expect_failure() {
    local description="$1" text="$2"
    shift 2
    if "$@" > "$CLIENT_LOG" 2>&1; then
        fail "$description: the command succeeded."
    fi
    grep -qi -- "$text" "$CLIENT_LOG" || fail "$description: failed for another reason."
    pass "$description"
}

create_key() {
    mkdir -m 700 "$WORK_DIR/key-$1"
    gpg --homedir "$WORK_DIR/key-$1" --batch --quiet --passphrase '' \
        --quick-generate-key "ParityProof Test $1" rsa4096 sign never 2> /dev/null
}

# Creates a release bundle. The dummy app is one text file that holds its version.
# Usage: create_bundle <version> <x86_64|aarch64> [app ID] [branch]
create_bundle() {
    local version="$1" arch="$2" app_id="${3:-$APP_ID}"
    local branch="stable" asset_arch="x64"
    [[ "$version" != *-* ]] || branch="beta"
    branch="${4:-$branch}"
    [ "$arch" = "x86_64" ] || asset_arch="arm64"

    local app_dir="$WORK_DIR/app" repo_dir="$WORK_DIR/app-repo"
    local release_dir="$WORK_DIR/releases/v$version"
    rm -rf "$app_dir" "$repo_dir"
    mkdir -p "$app_dir/files" "$app_dir/export" "$release_dir"
    echo "$version" > "$app_dir/files/version"
    cat << EOF > "$app_dir/metadata"
[Application]
name=$app_id
runtime=$RUNTIME/$arch/$RUNTIME_VERSION
sdk=$RUNTIME/$arch/$RUNTIME_VERSION
command=parityproof
EOF
    flatpak build-export --arch="$arch" "$repo_dir" "$app_dir" "$branch" > /dev/null
    flatpak build-bundle --arch="$arch" "$repo_dir" \
        "$release_dir/ParityProof-v$version-linux-$asset_arch.flatpak" "$app_id" "$branch"
    (cd "$release_dir" && sha256sum ./*.flatpak | sed 's|\./||' > checksums-sha256.txt)
}

# Lays out the input of build-flatpak-repo.sh.
# Usage: use_release <version> <stable|beta> [arch...]
use_release() {
    local version="$1" branch="$2" arch asset_arch
    shift 2
    local arches=("$@")
    [ "$#" -gt 0 ] || arches=(x86_64 aarch64)
    for arch in "${arches[@]}"; do
        asset_arch="x64"
        [ "$arch" = "x86_64" ] || asset_arch="arm64"
        mkdir -p "$WORK_DIR/bundles/$branch/$arch"
        cp "$WORK_DIR/releases/v$version/ParityProof-v$version-linux-$asset_arch.flatpak" \
            "$WORK_DIR/releases/v$version/checksums-sha256.txt" "$WORK_DIR/bundles/$branch/$arch/"
    done
}

reset_bundles() {
    rm -rf "$WORK_DIR/bundles" "$WORK_DIR/site"
    mkdir "$WORK_DIR/bundles"
}

build_site() {
    "$BUILD_REPO" "$WORK_DIR/bundles" "$WORK_DIR/site" "$WORK_DIR/key-${1:-good}"
}

publish() {
    build_site "${1:-good}" > "$CLIENT_LOG" 2>&1 || fail "The repository build failed."
    rm -rf "$WEB_DIR/ParityProof"
    mv "$WORK_DIR/site" "$WEB_DIR/ParityProof"
}

# The runtime is skipped, because these tests install the app but never run it.
client() {
    local command="$1"
    shift
    flatpak "$command" --user --noninteractive --assumeyes --no-deps "$@"
}

installed_version() {
    cat "$FLATPAK_USER_DIR/app/$APP_ID/$HOST_ARCH/$1/active/files/version"
}

commit_of() {
    cat "$WEB_DIR/ParityProof/repo/refs/heads/app/$APP_ID/$HOST_ARCH/$1"
}

python3 -u -m http.server 0 --bind 127.0.0.1 --directory "$WEB_DIR" > "$WORK_DIR/server.log" 2>&1 &
SERVER_PID=$!
for _ in {1..50}; do
    PORT=$(sed -n 's/.* port \([0-9]*\) .*/\1/p' "$WORK_DIR/server.log")
    [ -z "$PORT" ] || break
    sleep 0.1
done
[ -n "$PORT" ] || fail "The web server did not start."
export SITE_URL="http://127.0.0.1:$PORT/ParityProof"

create_key good
create_key other
for VERSION in 1.0.0-beta.9 1.0.0-beta.10 1.0.0 1.1.0-beta.1; do
    create_bundle "$VERSION" x86_64
    create_bundle "$VERSION" aarch64
    # Clients refuse a commit older than the installed one, and commit times have whole seconds.
    sleep 1
done

echo "== Only prereleases"
reset_bundles
use_release 1.0.0-beta.9 beta
publish
[ ! -e "$WEB_DIR/ParityProof/parityproof.flatpakref" ] || fail "There is a stable install file without a stable version."
client install "$SITE_URL/parityproof-beta.flatpakref" > "$CLIENT_LOG" 2>&1 || fail "The beta install failed."
expect_equal "Beta installs from its .flatpakref" "1.0.0-beta.9" "$(installed_version beta)"

echo "== Update"
reset_bundles
use_release 1.0.0-beta.10 beta
publish
client update > "$CLIENT_LOG" 2>&1 || fail "The update failed."
expect_equal "flatpak update installs the newer beta" "1.0.0-beta.10" "$(installed_version beta)"

echo "== A stable version newer than every beta"
reset_bundles
use_release 1.0.0 stable
use_release 1.0.0 beta
publish
client update > "$CLIENT_LOG" 2>&1 || fail "The update from beta to a stable version failed."
expect_equal "Beta users move on to the stable version" "1.0.0" "$(installed_version beta)"

STABLE_COMMIT=$(commit_of stable)
BETA_COMMIT=$(commit_of beta)
sleep 1
publish
expect_equal "Rebuilding keeps the stable commit" "$STABLE_COMMIT" "$(commit_of stable)"
expect_equal "Rebuilding keeps the beta commit" "$BETA_COMMIT" "$(commit_of beta)"

echo "== A fresh client that adds the repository"
rm -rf "$FLATPAK_USER_DIR"
flatpak remote-add --user parityproof "$SITE_URL/parityproof.flatpakrepo"
expect_equal "Signature checking is on" "true true" \
    "$(sed -n 's/^gpg-verify\(-summary\)\?=//p' "$FLATPAK_USER_DIR/repo/config" | xargs)"
client install parityproof "$APP_ID" > "$CLIENT_LOG" 2>&1 || fail "The stable install failed."
expect_equal "Stable is the default branch" "1.0.0" "$(installed_version stable)"
for ARCH in x86_64 aarch64; do
    for BRANCH in stable beta; do
        flatpak remote-info --user --arch="$ARCH" parityproof "$APP_ID//$BRANCH" > "$CLIENT_LOG" 2>&1 ||
            fail "$BRANCH for $ARCH is missing from the repository."
        pass "$BRANCH is available for $ARCH"
    done
done

echo "== A copy installed from a downloaded bundle"
rm -rf "$FLATPAK_USER_DIR"
ASSET_ARCH="x64"
[ "$HOST_ARCH" = "x86_64" ] || ASSET_ARCH="arm64"
client install "$WORK_DIR/releases/v1.0.0-beta.10/ParityProof-v1.0.0-beta.10-linux-$ASSET_ARCH.flatpak" \
    > "$CLIENT_LOG" 2>&1 || fail "The bundle install failed."
expect_failure "The repository cannot replace it" "already installed" \
    client install "$SITE_URL/parityproof-beta.flatpakref"
grep -q "flatpak uninstall $APP_ID" "$WEB_DIR/ParityProof/index.html" || fail "The website does not say how to switch."
mkdir -p "$HOME/.var/app/$APP_ID/data"
touch "$HOME/.var/app/$APP_ID/data/settings"
flatpak uninstall --user --noninteractive "$APP_ID" > "$CLIENT_LOG" 2>&1 || fail "The uninstall failed."
client install "$SITE_URL/parityproof-beta.flatpakref" > "$CLIENT_LOG" 2>&1 || fail "The install after it failed."
expect_equal "It installs after the downloaded copy is removed" "1.0.0" "$(installed_version beta)"
[ -e "$HOME/.var/app/$APP_ID/data/settings" ] || fail "Removing the downloaded copy deleted its settings."
pass "The settings are kept"

echo "== Another signing key"
client install "$SITE_URL/parityproof.flatpakref" > "$CLIENT_LOG" 2>&1 || fail "The stable install failed."
reset_bundles
use_release 1.0.0 stable
use_release 1.1.0-beta.1 beta
expect_failure "The published key is not replaced by accident" "Installed apps may stop updating" build_site other
cp -r "$WORK_DIR/key-good" "$WORK_DIR/key-extended"
EXTENDED_KEY=$(gpg --homedir "$WORK_DIR/key-extended" --with-colons --list-keys 2> /dev/null | awk -F: '$1 == "fpr" { print $10; exit }')
gpg --homedir "$WORK_DIR/key-extended" --batch --quiet --passphrase '' --quick-add-key "$EXTENDED_KEY" rsa2048 sign never
expect_failure "A new subkey on the published key is noticed" "has changed since it was published" build_site extended
ALLOW_KEY_CHANGE=true publish other
expect_failure "A repository signed with another key is rejected" "signature" \
    client install parityproof "$APP_ID//beta"

find "$WEB_DIR/ParityProof/repo" \( -name '*.sig' -o -name '*.commitmeta' \) -delete
expect_failure "An unsigned repository is rejected" "signature" \
    client install parityproof "$APP_ID//beta"
expect_equal "The installed version is untouched" "1.0.0" "$(installed_version stable)"

ALLOW_KEY_CHANGE=true publish other
flatpak uninstall --user --noninteractive "$APP_ID//stable" "$APP_ID//beta" > "$CLIENT_LOG" 2>&1 || fail "The uninstall failed."
flatpak remote-delete --user parityproof
client install "$SITE_URL/parityproof-beta.flatpakref" > "$CLIENT_LOG" 2>&1 || fail "The install with the new key failed."
expect_equal "Installing again accepts the new key" "1.1.0-beta.1" "$(installed_version beta)"

printf 'not a repository file\n' > "$WEB_DIR/ParityProof/parityproof.flatpakrepo"
expect_failure "An unreadable published key" "(unreadable)" build_site
SITE_URL="http://127.0.0.1:1" expect_failure "A site that cannot be reached" "cannot be reached" build_site
rm -rf "$WEB_DIR/ParityProof"

echo "== Bundles that must not be signed"
reset_bundles
expect_failure "No bundles" "nothing to publish" build_site
[ ! -e "$WORK_DIR/site" ] || fail "A failed build left a website behind."

use_release 1.0.0 stable x86_64
printf 'x' >> "$WORK_DIR/bundles/stable/x86_64/ParityProof-v1.0.0-linux-x64.flatpak"
expect_failure "A tampered bundle" "does not match its release checksum" build_site
[ ! -e "$WORK_DIR/site" ] || fail "A failed build left a website behind."

reset_bundles
use_release 1.0.0 stable x86_64
rm "$WORK_DIR/bundles/stable/x86_64/checksums-sha256.txt"
expect_failure "A bundle without checksums" "no checksums-sha256.txt" build_site

reset_bundles
use_release 1.1.0-beta.1 stable x86_64
expect_failure "A prerelease as stable" "cannot go to the stable branch" build_site

create_bundle 2.0.0 x86_64 io.github.jav76.Other
reset_bundles
use_release 2.0.0 stable x86_64
expect_failure "A bundle of another app" "instead of 'app/$APP_ID/x86_64/stable'" build_site

rm -rf "$WORK_DIR/releases/v2.0.0"
create_bundle 2.0.0 x86_64 "$APP_ID" beta
reset_bundles
use_release 2.0.0 stable x86_64
expect_failure "A bundle of another branch" "instead of 'app/$APP_ID/x86_64/stable'" build_site

rm -rf "$WORK_DIR/releases/v2.0.0"
create_bundle 2.0.0 aarch64
mv "$WORK_DIR/releases/v2.0.0/ParityProof-v2.0.0-linux-arm64.flatpak" "$WORK_DIR/releases/v2.0.0/ParityProof-v2.0.0-linux-x64.flatpak"
sed -i 's/arm64/x64/' "$WORK_DIR/releases/v2.0.0/checksums-sha256.txt"
reset_bundles
use_release 2.0.0 stable x86_64
expect_failure "A bundle of another architecture" "instead of 'app/$APP_ID/x86_64/stable'" build_site

echo "== One architecture missing"
reset_bundles
use_release 1.0.0 stable x86_64
publish
grep -q "::warning::No stable bundle for aarch64" "$CLIENT_LOG" || fail "The missing architecture gave no warning."
pass "The other architecture is still published, with a warning"

echo "All tests passed."
