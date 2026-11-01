"""Apply the recorded procgen engine patch without overwriting unknown engine edits."""

import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys


SUBPROCESS_FLAGS = subprocess.CREATE_NO_WINDOW if sys.platform == "win32" else 0


def normalized_hash(path):
    if not path.exists():
        return None
    return hashlib.sha256(path.read_text(encoding="utf-8").replace("\r\n", "\n").encode("utf-8")).hexdigest()


def prepare_engine(engine, capsule, check_only=False):
    engine = engine.resolve(strict=True)
    repository = subprocess.run(["git", "rev-parse", "--show-toplevel"], cwd=engine,
                                check=True, capture_output=True, text=True, creationflags=SUBPROCESS_FLAGS)
    if Path(repository.stdout.strip()).resolve(strict=True) != engine:
        raise ValueError("The engine directory must be its own Git checkout.")
    manifest = json.loads((capsule / "manifest.json").read_text(encoding="utf-8"))
    base_files = []
    patched_files = []
    for relative, hashes in manifest["files"].items():
        target = (engine / relative).resolve()
        if not target.is_relative_to(engine):
            raise ValueError("Engine manifest path escapes the engine directory: " + relative)
        actual = normalized_hash(target)
        if actual == hashes["patchedSha256"]:
            patched_files.append(relative)
        elif actual == hashes["baseSha256"]:
            base_files.append(relative)
        else:
            raise ValueError("Engine file differs from both recorded versions: " + relative)
    if not manifest["files"]:
        raise ValueError("Engine manifest contains no files.")
    if base_files and patched_files:
        raise ValueError("Engine patch is partially applied; review the engine diff before continuing.")
    if patched_files:
        print("Procgen engine extensions already match the manifest.")
        return
    patch = (capsule / "ks-procgen.patch").resolve(strict=True)
    subprocess.run(["git", "apply", "--check", str(patch)], cwd=engine, check=True, creationflags=SUBPROCESS_FLAGS)
    if check_only:
        print("Procgen engine patch can be applied to the recorded base files.")
        return
    subprocess.run(["git", "apply", str(patch)], cwd=engine, check=True, creationflags=SUBPROCESS_FLAGS)
    for relative, hashes in manifest["files"].items():
        if normalized_hash(engine / relative) != hashes["patchedSha256"]:
            raise ValueError("Applied engine file does not match the manifest: " + relative)
    print("Applied and verified procgen engine extensions.")


def main():
    capsule = Path(__file__).resolve().parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--engine", type=Path, default=capsule.parents[4] / "RobustToolbox")
    parser.add_argument("--check", action="store_true", help="Check recorded files and patch applicability without modifying the engine.")
    arguments = parser.parse_args()
    try:
        prepare_engine(arguments.engine, capsule, check_only=arguments.check)
    except (OSError, ValueError, subprocess.CalledProcessError) as exception:
        print("Procgen engine preparation failed: " + str(exception), file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
