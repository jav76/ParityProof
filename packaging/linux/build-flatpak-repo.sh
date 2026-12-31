#!/usr/bin/env bash
set -euo pipefail

# Builds the signed Flatpak repository and its website from release bundles.
#
# Usage: build-flatpak-repo.sh <bundles_dir> <output_dir> <gpg_home>
#   bundles_dir  <stable|beta>/<x86_64|aarch64>/ folders, each with one release bundle
#                and the checksums-sha256.txt of the same release
#   output_dir   must not exist yet. It appears only after everything succeeded.
#   gpg_home     GnuPG folder with exactly one secret key, without a passphrase
#
# Set SITE_URL to build for another address.
# Set ALLOW_KEY_CHANGE=true to replace a published site that was signed with another key.
BUNDLES_DIR="${1:?Bundles directory required}"
OUTPUT_DIR="${2:?Output directory required}"
GPG_HOME="${3:?GnuPG home directory required}"
SITE_URL="${SITE_URL:-https://jav76.github.io/ParityProof}"

APP_ID="io.github.jav76.ParityProof"
HOMEPAGE="https://github.com/jav76/ParityProof"
RUNTIME_REPO="https://dl.flathub.org/repo/flathub.flatpakrepo"

fail() {
    echo "::error::$1" >&2
    exit 1
}

[ ! -e "$OUTPUT_DIR" ] || fail "$OUTPUT_DIR already exists."

SECRET_KEYS=$(gpg --homedir "$GPG_HOME" --batch --with-colons --list-secret-keys)
[ "$(grep -c '^sec:' <<< "$SECRET_KEYS")" = 1 ] || fail "$GPG_HOME must hold exactly one secret key."
KEY_ID=$(awk -F: '$1 == "fpr" { print $10; exit }' <<< "$SECRET_KEYS")
SIGN_ARGS=("--gpg-sign=$KEY_ID" "--gpg-homedir=$GPG_HOME")
PUBLIC_KEY=$(gpg --homedir "$GPG_HOME" --batch --export "$KEY_ID" | base64 -w0)

mkdir -p "$(dirname "$OUTPUT_DIR")"
WORK_DIR=$(mktemp -d "$(dirname "$OUTPUT_DIR")/flatpak-repo-XXXXXX")
trap 'rm -rf "$WORK_DIR"' EXIT
SITE_DIR="$WORK_DIR/site"
REPO_DIR="$SITE_DIR/repo"

# Neither flatpak build-import-bundle nor build-commit-from creates the repository it writes to.
init_repo() {
    mkdir -p "$1/objects" "$1/refs/heads" "$1/refs/remotes" "$1/tmp"
    printf '[core]\nrepo_version=1\nmode=archive-z2\n' > "$1/config"
}

# Installed apps trust only the key they were installed with, so a different key would silently end their updates.
# They also keep their copy of it: a new subkey or expiry date on the same key never reaches them.
check_published_key() {
    local published="$WORK_DIR/published.flatpakrepo" status published_value published_key
    status=$(curl -sSL --retry 3 --max-time 60 -o "$published" -w '%{http_code}' "$SITE_URL/parityproof.flatpakrepo") ||
        fail "$SITE_URL cannot be reached, so its signing key was not checked."
    if [ "$status" = 404 ]; then
        echo "$SITE_URL has no repository yet."
        return
    fi
    [ "$status" = 200 ] || fail "$SITE_URL answered with HTTP $status, so its signing key was not checked."

    published_value=$(sed -n 's/^GPGKey=//p' "$published")
    [ "$published_value" != "$PUBLIC_KEY" ] || return 0

    published_key=$(base64 -d <<< "$published_value" |
        gpg --homedir "$GPG_HOME" --batch --with-colons --show-keys |
        awk -F: '$1 == "fpr" && !found { print $10; found = 1 }') || published_key=""

    local change="The published site uses signing key ${published_key:-(unreadable)}, not $KEY_ID"
    [ "$published_key" != "$KEY_ID" ] || change="Signing key $KEY_ID has changed since it was published (subkeys, expiry date or user IDs)"
    [ "${ALLOW_KEY_CHANGE:-}" = "true" ] || fail "$change. Installed apps may stop updating."
    echo "::warning::$change. Installed apps may stop updating until users install again." >&2
}

check_published_key
init_repo "$REPO_DIR"

# Checks one bundle and adds it, signed, to the repository.
add_bundle() {
    local branch="$1" arch="$2" folder="$3"
    local asset_arch="x64"
    [ "$arch" = "x86_64" ] || asset_arch="arm64"

    local bundles=("$folder"/*.flatpak)
    [ "${#bundles[@]}" = 1 ] && [ -f "${bundles[0]}" ] || fail "$folder must hold exactly one bundle."
    local bundle="${bundles[0]}"
    local name="${bundle##*/}"

    [[ "$name" =~ ^ParityProof-v([0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?)-linux-${asset_arch}\.flatpak$ ]] ||
        fail "$name is not a release bundle name for $arch."
    local bundle_branch="stable"
    [ -z "${BASH_REMATCH[2]}" ] || bundle_branch="beta"
    [ "$branch" = "beta" ] || [ "$bundle_branch" = "stable" ] || fail "Prerelease $name cannot go to the stable branch."

    [ -f "$folder/checksums-sha256.txt" ] || fail "The release of $name has no checksums-sha256.txt."
    local expected actual
    expected=$(awk -v name="$name" '$2 == name { print $1 }' "$folder/checksums-sha256.txt")
    actual=$(sha256sum < "$bundle")
    [ "$expected" = "${actual%% *}" ] || fail "$name does not match its release checksum."

    # An unsigned scratch import shows what the bundle really contains before anything is signed.
    local scratch="$WORK_DIR/scratch-$branch-$arch"
    local bundle_ref="app/$APP_ID/$arch/$bundle_branch"
    init_repo "$scratch"
    flatpak build-import-bundle --no-update-summary "$scratch" "$bundle" > /dev/null
    local found
    found=$(cd "$scratch/refs/heads" && find . -type f -printf '%P\n')
    [ "$found" = "$bundle_ref" ] || fail "$name contains '$found' instead of '$bundle_ref'."

    if [ "$branch" = "$bundle_branch" ]; then
        flatpak build-import-bundle --no-update-summary "${SIGN_ARGS[@]}" "$REPO_DIR" "$bundle" > /dev/null
    else
        # Clients reject a commit that names another branch, so a stable build needs a new commit for beta.
        flatpak build-commit-from --no-update-summary "${SIGN_ARGS[@]}" \
            --src-repo="$scratch" --src-ref="$bundle_ref" "$REPO_DIR" "app/$APP_ID/$arch/$branch" > /dev/null
    fi
    rm -rf "$scratch"
    echo "Added $name to $branch ($arch)."
}

write_flatpakref() {
    cat << EOF > "$SITE_DIR/$1"
[Flatpak Ref]
Title=ParityProof ($2)
Name=$APP_ID
Branch=$2
Url=$SITE_URL/repo/
SuggestRemoteName=parityproof
Homepage=$HOMEPAGE
RuntimeRepo=$RUNTIME_REPO
IsRuntime=false
GPGKey=$PUBLIC_KEY
EOF
}

BRANCHES=()
for BRANCH in stable beta; do
    for ARCH in x86_64 aarch64; do
        if [ -d "$BUNDLES_DIR/$BRANCH/$ARCH" ]; then
            add_bundle "$BRANCH" "$ARCH" "$BUNDLES_DIR/$BRANCH/$ARCH"
            [[ " ${BRANCHES[*]} " == *" $BRANCH "* ]] || BRANCHES+=("$BRANCH")
        else
            echo "::warning::No $BRANCH bundle for $ARCH." >&2
        fi
    done
done
[ "${#BRANCHES[@]}" -gt 0 ] || fail "$BUNDLES_DIR has no bundles, so there is nothing to publish."

flatpak build-update-repo "${SIGN_ARGS[@]}" \
    --title="ParityProof" \
    --comment="Checks that a memory card is backed up" \
    --homepage="$HOMEPAGE" \
    --default-branch="${BRANCHES[0]}" \
    "$REPO_DIR"

cat << EOF > "$SITE_DIR/parityproof.flatpakrepo"
[Flatpak Repo]
Title=ParityProof
Comment=Checks that a memory card is backed up
Url=$SITE_URL/repo/
Homepage=$HOMEPAGE
GPGKey=$PUBLIC_KEY
EOF

INSTALL_HTML=""
for BRANCH in "${BRANCHES[@]}"; do
    REF_FILE="parityproof.flatpakref"
    HEADING="Stable"
    if [ "$BRANCH" = "beta" ]; then
        REF_FILE="parityproof-beta.flatpakref"
        HEADING="Beta"
    fi
    write_flatpakref "$REF_FILE" "$BRANCH"
    INSTALL_HTML+="<h2>$HEADING</h2>
<pre>flatpak install --user $SITE_URL/$REF_FILE</pre>
"
done

cat << EOF > "$SITE_DIR/index.html"
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>ParityProof for Flatpak</title>
<style>body { font-family: sans-serif; max-width: 45rem; margin: 2rem auto; padding: 0 1rem; } pre { overflow-x: auto; }</style>
</head>
<body>
<h1>ParityProof for Flatpak</h1>
<p>Run one of these commands to install <a href="$HOMEPAGE">ParityProof</a>.</p>
$INSTALL_HTML<h2>Already installed?</h2>
<p>Keep only one version installed. With both stable and beta, ParityProof cannot open your folders. A copy from a downloaded .flatpak file does not get updates.</p>
<p>To switch, remove the installed version, then run an install command above. Your settings are kept.</p>
<pre>flatpak uninstall $APP_ID</pre>
<h2>Update</h2>
<pre>flatpak update $APP_ID</pre>
</body>
</html>
EOF

mv "$SITE_DIR" "$OUTPUT_DIR"
echo "Generated $OUTPUT_DIR"
