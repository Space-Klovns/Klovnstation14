"""Exercise patch preparation against isolated files, never the real engine."""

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

    def test_dry_run_preserves_every_byte_and_adds_no_files(self):
        self.prepare(check_only=True)
        self.assertEqual((self.engine / "existing.txt").read_bytes(), b"old\r\n")
        self.assertFalse((self.engine / "added.txt").exists())

    def test_apply_and_repeated_preparation_are_idempotent(self):
        self.prepare()
        first = {path.name: path.read_bytes() for path in self.engine.iterdir() if path.is_file()}
        self.prepare()
        self.assertEqual(first, {path.name: path.read_bytes() for path in self.engine.iterdir() if path.is_file()})
        self.assertEqual(first["existing.txt"].replace(b"\r\n", b"\n"), b"new\n")
        self.assertEqual(first["added.txt"].replace(b"\r\n", b"\n"), b"added\n")

    def test_unknown_edits_are_preserved_and_rejected(self):
        (self.engine / "existing.txt").write_bytes(b"local edits\n")
        with self.assertRaisesRegex(ValueError, "differs from both"):
            self.prepare()
        self.assertEqual((self.engine / "existing.txt").read_bytes(), b"local edits\n")
        self.assertFalse((self.engine / "added.txt").exists())

    def test_partial_patch_is_rejected_before_other_files_change(self):
        (self.engine / "added.txt").write_bytes(b"added\n")
        with self.assertRaisesRegex(ValueError, "partially applied"):
            self.prepare()
        self.assertEqual((self.engine / "existing.txt").read_bytes(), b"old\r\n")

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
