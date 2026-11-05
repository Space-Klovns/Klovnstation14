"""Read-only audit of the retired procgen engine extension footprint. Never applies patches."""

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
    if not manifest["files"]:
        raise ValueError("Engine manifest contains no files.")
    for relative, hashes in manifest["files"].items():
        target = (engine / relative).resolve()
        if not target.is_relative_to(engine):
            raise ValueError("Engine manifest path escapes the engine directory: " + relative)
        actual = normalized_hash(target)
        if actual != hashes["baseSha256"]:
            raise ValueError("Retired extension footprint differs from its recorded upstream base: " + relative
                             + ". This tool never modifies the engine; review the checkout manually.")
    # Both historical invocation forms are now read-only. Keep --check accepted for old scripts,
    # but deliberately provide no install/repair/reverse-patch path.
    print("Recorded procgen extension footprint matches unmodified upstream files. No files changed.")


def main():
    capsule = Path(__file__).resolve().parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--engine", type=Path, default=capsule.parents[4] / "RobustToolbox")
    parser.add_argument("--check", action="store_true", help="Compatibility option; all invocations are read-only.")
    arguments = parser.parse_args()
    try:
        prepare_engine(arguments.engine, capsule, check_only=arguments.check)
    except (OSError, ValueError, subprocess.CalledProcessError) as exception:
        print("Procgen engine audit failed: " + str(exception), file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
