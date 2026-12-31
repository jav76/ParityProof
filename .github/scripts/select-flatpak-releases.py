#!/usr/bin/env python3
"""
select-flatpak-releases.py: Chooses which GitHub Releases fill each Flatpak branch.

Reads GitHub release objects from stdin, one JSON object per line, and prints one
tab-separated line per bundle to publish: branch, Flatpak arch, tag, asset name.
Prints nothing when no published release has a Flatpak bundle.

stable: the newest release that is not a prerelease.
beta:   the newest release of any kind, so beta users also move on to a newer stable version.

Each architecture is chosen on its own. If a release has no bundle for one of them,
its users keep the last version that had one.
"""

import json
import re
import sys

ARCHES = {"x86_64": "x64", "aarch64": "arm64"}

NUMBER = r"(?:0|[1-9][0-9]*)"
IDENTIFIER = rf"(?:{NUMBER}|[0-9]*[A-Za-z-][0-9A-Za-z-]*)"
TAG_PATTERN = re.compile(rf"v({NUMBER})\.({NUMBER})\.({NUMBER})(?:-({IDENTIFIER}(?:\.{IDENTIFIER})*))?")


def precedence(tag):
    """Returns a sort key that follows SemVer 2.0.0 precedence, or None for any other tag."""
    match = TAG_PATTERN.fullmatch(tag)
    if match is None:
        return None

    major, minor, patch, prerelease = match.groups()
    core = (int(major), int(minor), int(patch))
    if prerelease is None:
        return (core, 1, ())

    # Numbers sort by value and before text. A longer list wins when all earlier parts are equal.
    parts = tuple(
        (0, int(part), "") if part.isdigit() else (1, 0, part)
        for part in prerelease.split(".")
    )
    return (core, 0, parts)


def select(releases):
    candidates = []
    for release in releases:
        if release["draft"]:
            continue

        tag = release["tag_name"]
        uploaded = {asset["name"] for asset in release["assets"] if asset["state"] == "uploaded"}
        key = precedence(tag)
        if key is None:
            if any(name.endswith(".flatpak") for name in uploaded):
                print(f"::warning::Release {tag} has a Flatpak bundle but is not a SemVer tag. Skipped.", file=sys.stderr)
            continue

        is_prerelease = release["prerelease"] or "-" in tag
        candidates.append((key, tag, is_prerelease, uploaded))

    candidates.sort(key=lambda candidate: candidate[0], reverse=True)

    plan = []
    for branch in ("stable", "beta"):
        chosen = {}
        for flatpak_arch, asset_arch in ARCHES.items():
            for _, tag, is_prerelease, uploaded in candidates:
                asset = f"ParityProof-{tag}-linux-{asset_arch}.flatpak"
                if asset in uploaded and not (branch == "stable" and is_prerelease):
                    chosen[flatpak_arch] = tag
                    plan.append((branch, flatpak_arch, tag, asset))
                    break

        if chosen and (len(chosen) < len(ARCHES) or len(set(chosen.values())) > 1):
            detail = ", ".join(f"{arch}: {chosen.get(arch, 'none')}" for arch in ARCHES)
            print(f"::warning::The {branch} branch does not have the same version for every architecture ({detail}).", file=sys.stderr)

    return plan


def main():
    releases = [json.loads(line) for line in sys.stdin if line.strip()]
    for row in select(releases):
        print("\t".join(row))


if __name__ == "__main__":
    main()
