# Retired procgen engine extensions

The procgen system must work with unmodified RobustToolbox. This requirement supersedes the
previous extension installation instructions as of 2026-11-01. Do not apply `ks-procgen.patch`.
The patch and `manifest.json` remain historical migration references, not build dependencies.

The eight CI workflow installation steps have been removed. `prepare_engine.py` is now a
read-only audit of the fourteen recorded extension paths. Neither invocation form installs,
repairs, reverses, fetches, resets or writes engine files:

```powershell
python Klovn/Tools/_KS14/Procgen/Engine/prepare_engine.py --check
```

The audit compares against the recorded upstream file images. An intentional upstream version
change can require reviewing this historical footprint; a failed check never authorizes changing
the engine. It does not certify that content has finished migrating away from the old APIs.

The old `test_prepare_engine.py` installation tests describe the retired installer and must be
rewritten after implementation, in line with the current instruction to defer test work. They
must not be used as evidence for the replacement read-only behavior.

Migration tasks and remaining unsupported dependencies are tracked in
`Klovn/Docs/ksprocgensystem.md` under the 2026-11-01 unmodified-engine amendment. Previous patched
engine test results remain historical and do not establish compatibility with upstream engine.
