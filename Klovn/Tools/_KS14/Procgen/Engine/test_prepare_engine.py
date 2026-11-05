"""Verify read-only engine auditing against isolated files, never the real engine."""

import contextlib
import hashlib
import io
import json
from pathlib import Path
import shutil
import subprocess
import unittest
import uuid

from prepare_engine import prepare_engine, SUBPROCESS_FLAGS


class PrepareEngineTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(__file__).resolve().parent
        self.fixture = self.root / (".verification-" + uuid.uuid4().hex)
        self.engine = self.fixture / "engine"
        self.capsule = self.fixture / "capsule"
        self.engine.mkdir(parents=True)
        self.capsule.mkdir()
        subprocess.run(["git", "init", "--quiet", str(self.engine)], check=True, capture_output=True, creationflags=SUBPROCESS_FLAGS)
        subprocess.run(["git", "-C", str(self.engine), "config", "core.autocrlf", "true"],
                       check=True, capture_output=True, creationflags=SUBPROCESS_FLAGS)
        (self.engine / "existing.txt").write_bytes(b"old\r\n")
        digest = lambda text: hashlib.sha256(text.encode("utf-8")).hexdigest()
        self.manifest = {"files": {
            "existing.txt": {"baseSha256": digest("old\n"), "patchedSha256": digest("new\n")},
            "added.txt": {"baseSha256": None, "patchedSha256": digest("added\n")},
        }}
        self.write_manifest()
        (self.capsule / "ks-procgen.patch").write_text(
            "diff --git a/existing.txt b/existing.txt\n"
            "--- a/existing.txt\n+++ b/existing.txt\n@@ -1 +1 @@\n-old\n+new\n"
            "diff --git a/added.txt b/added.txt\nnew file mode 100644\n"
            "--- /dev/null\n+++ b/added.txt\n@@ -0,0 +1 @@\n+added\n",
            encoding="utf-8", newline="\n")

    def tearDown(self):
        target = self.fixture.resolve(strict=True)
        if target.parent != self.root or not target.name.startswith(".verification-"):
            raise RuntimeError("Unexpected test cleanup target.")
        shutil.rmtree(target)

    def write_manifest(self):
        (self.capsule / "manifest.json").write_text(json.dumps(self.manifest), encoding="utf-8")

    def prepare(self, check_only=False):
        with contextlib.redirect_stdout(io.StringIO()):
            prepare_engine(self.engine, self.capsule, check_only=check_only)

    def snapshot(self):
        return {path.relative_to(self.engine).as_posix(): path.read_bytes()
                for path in self.engine.rglob("*") if path.is_file()}

    def test_check_preserves_every_byte_including_git_metadata(self):
        before = self.snapshot()
        self.prepare(check_only=True)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual((self.engine / "existing.txt").read_bytes(), b"old\r\n")
        self.assertFalse((self.engine / "added.txt").exists())

    def test_default_and_repeated_audits_are_read_only(self):
        (self.engine / "unrelated.txt").write_bytes(b"preserve local data\r\n")
        before = self.snapshot()
        for check_only in (False, False, True):
            with self.subTest(check_only=check_only):
                self.prepare(check_only=check_only)
                self.assertEqual(self.snapshot(), before)
                self.assertFalse((self.engine / "added.txt").exists())

    def test_unknown_edits_are_preserved_and_rejected_in_both_modes(self):
        (self.engine / "existing.txt").write_bytes(b"local edits\n")
        before = self.snapshot()
        for check_only in (False, True):
            with self.subTest(check_only=check_only):
                with self.assertRaisesRegex(ValueError, "recorded upstream base"):
                    self.prepare(check_only=check_only)
                self.assertEqual(self.snapshot(), before)

    def test_partial_and_complete_retired_patches_are_never_reversed(self):
        (self.engine / "added.txt").write_bytes(b"added\n")
        for existing in (b"old\r\n", b"new\n"):
            (self.engine / "existing.txt").write_bytes(existing)
            before = self.snapshot()
            for check_only in (False, True):
                with self.subTest(existing=existing, check_only=check_only):
                    with self.assertRaisesRegex(ValueError, "recorded upstream base"):
                        self.prepare(check_only=check_only)
                    self.assertEqual(self.snapshot(), before)

    def test_manifest_cannot_escape_engine_directory(self):
        self.manifest["files"]["../outside.txt"] = {"baseSha256": None, "patchedSha256": "unused"}
        self.write_manifest()
        with self.assertRaisesRegex(ValueError, "escapes"):
            self.prepare()
        self.assertFalse((self.fixture / "outside.txt").exists())

    def test_nested_directory_cannot_silently_skip_patch_paths(self):
        nested = self.engine / "nested"
        nested.mkdir()
        with self.assertRaisesRegex(ValueError, "own Git checkout"):
            prepare_engine(nested, self.capsule)

    def test_empty_manifest_is_not_accepted_as_success(self):
        self.manifest["files"] = {}
        self.write_manifest()
        with self.assertRaisesRegex(ValueError, "no files"):
            self.prepare()


if __name__ == "__main__":
    unittest.main()
