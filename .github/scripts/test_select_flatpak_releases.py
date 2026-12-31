#!/usr/bin/env python3
"""Tests for select-flatpak-releases.py. Run: python3 -m unittest discover -s .github/scripts"""

import importlib.util
import random
import unittest
from contextlib import redirect_stderr
from io import StringIO
from pathlib import Path

SCRIPT = Path(__file__).with_name("select-flatpak-releases.py")
SPEC = importlib.util.spec_from_file_location("select_flatpak_releases", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


def release(tag, arches=("x64", "arm64"), prerelease=None, draft=False, state="uploaded"):
    names = ["checksums-sha256.txt", f"ParityProof-{tag}-linux-x64.tar.gz"]
    names += [f"ParityProof-{tag}-linux-{arch}.flatpak" for arch in arches]
    return {
        "tag_name": tag,
        "draft": draft,
        "prerelease": "-" in tag if prerelease is None else prerelease,
        "assets": [{"name": name, "state": state} for name in names],
    }


def select(*releases):
    """Returns {(branch, arch): tag} and the warnings."""
    warnings = StringIO()
    with redirect_stderr(warnings):
        plan = MODULE.select(releases)
    return {(branch, arch): tag for branch, arch, tag, _ in plan}, warnings.getvalue()


def both(branch, tag):
    return {(branch, "x86_64"): tag, (branch, "aarch64"): tag}


class SelectFlatpakReleasesTests(unittest.TestCase):
    def test_precedence_follows_the_semver_example(self):
        ordered = [
            "v1.0.0-alpha", "v1.0.0-alpha.1", "v1.0.0-alpha.beta", "v1.0.0-beta", "v1.0.0-beta.2",
            "v1.0.0-beta.11", "v1.0.0-rc.1", "v1.0.0", "v1.0.1-rc.1", "v1.2.0", "v1.10.0", "v2.0.0",
        ]
        shuffled = random.Random(1).sample(ordered, len(ordered))
        self.assertEqual(ordered, sorted(shuffled, key=MODULE.precedence))

    def test_tags_that_are_not_semver_are_rejected(self):
        for tag in ("1.0.0", "v1.0", "v01.0.0", "v1.0.0-", "v1.0.0-a..b", "v1.0.0-01", "v1.0.0\n", "v1.0.0-$(id)"):
            self.assertIsNone(MODULE.precedence(tag), tag)

    def test_no_bundles_selects_nothing(self):
        self.assertEqual(({}, ""), select())
        self.assertEqual(({}, ""), select(release("v1.0.0", arches=()), release("v1.1.0-beta.1", arches=())))

    def test_only_prereleases_fill_only_beta(self):
        plan, warnings = select(release("v0.1.0-beta.2"), release("v0.1.0-beta.10"), release("v0.1.0-beta.9"))
        self.assertEqual(both("beta", "v0.1.0-beta.10"), plan)
        self.assertEqual("", warnings)

    def test_only_stable_fills_both_branches(self):
        plan, _ = select(release("v1.0.0"))
        self.assertEqual(both("stable", "v1.0.0") | both("beta", "v1.0.0"), plan)

    def test_beta_moves_on_to_a_newer_stable_version(self):
        plan, _ = select(release("v1.0.0-rc.1"), release("v1.0.0"))
        self.assertEqual(both("stable", "v1.0.0") | both("beta", "v1.0.0"), plan)

    def test_beta_stays_ahead_of_a_later_stable_patch(self):
        plan, _ = select(release("v1.0.1"), release("v1.1.0-beta.1"), release("v1.0.0"))
        self.assertEqual(both("stable", "v1.0.1") | both("beta", "v1.1.0-beta.1"), plan)

    def test_newest_release_without_bundles_is_ignored(self):
        plan, _ = select(release("v1.1.0", arches=()), release("v1.0.0"))
        self.assertEqual(both("stable", "v1.0.0") | both("beta", "v1.0.0"), plan)

    def test_a_missing_architecture_keeps_its_last_version_and_warns(self):
        plan, warnings = select(release("v1.1.0-beta.1", arches=("x64",)), release("v1.0.0-beta.1"))
        self.assertEqual({("beta", "x86_64"): "v1.1.0-beta.1", ("beta", "aarch64"): "v1.0.0-beta.1"}, plan)
        self.assertIn("aarch64: v1.0.0-beta.1", warnings)

        plan, warnings = select(release("v1.0.0-beta.1", arches=("arm64",)))
        self.assertEqual({("beta", "aarch64"): "v1.0.0-beta.1"}, plan)
        self.assertIn("x86_64: none", warnings)

    def test_drafts_and_unfinished_uploads_are_ignored(self):
        plan, _ = select(release("v2.0.0", draft=True), release("v1.5.0", state="starter"), release("v1.0.0"))
        self.assertEqual("v1.0.0", plan["stable", "x86_64"])

    def test_a_release_marked_as_prerelease_never_reaches_stable(self):
        plan, _ = select(release("v1.1.0", prerelease=True), release("v1.1.0-rc.1", prerelease=False), release("v1.0.0"))
        self.assertEqual(both("stable", "v1.0.0") | both("beta", "v1.1.0"), plan)

    def test_a_bundle_named_for_another_version_is_ignored(self):
        mismatched = release("v1.0.0", arches=())
        mismatched["assets"].append({"name": "ParityProof-v9.0.0-linux-x64.flatpak", "state": "uploaded"})
        self.assertEqual({}, select(mismatched)[0])


if __name__ == "__main__":
    unittest.main()
