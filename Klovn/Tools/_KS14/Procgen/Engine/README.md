# Procgen engine extensions

The main repository pins upstream RobustToolbox. Procgen additionally uses the fork changes in
`ks-procgen.patch`; `manifest.json` records the upstream base commit and LF-normalized UTF-8 file
hashes. Keep this patch synchronized with the engine working-tree changes when preparing a release.

The extensions provide complete input-only prototype images, independent metadata/loading defaults,
strict captured graph aliases, scoped validation dispatch, complete cardinal flag serialization, nullable validation observations, generated field-schema access
and lossless mapping-key tag access. They are required by the server
procgen implementation and its integration tests.

For local development, prepare the initialized engine from the repository root before building.
This command is idempotent, checks normalized file hashes, and refuses unknown or partially applied
changes. The engine must be its own Git checkout; no submodule revisions are reset or fetched.

```powershell
python Klovn/Tools/_KS14/Procgen/Engine/prepare_engine.py --check
python Klovn/Tools/_KS14/Procgen/Engine/prepare_engine.py
```

The build/test, packaging, renderer, documentation and YAML-linter workflows run preparation after
engine checkout/update and before dependency restore. A different upstream engine revision is
accepted only when every affected file still matches a recorded base or the complete patched image.

The underlying patch can also be reviewed and applied directly:

```powershell
git -C RobustToolbox apply --check ../Klovn/Tools/_KS14/Procgen/Engine/ks-procgen.patch
git -C RobustToolbox apply ../Klovn/Tools/_KS14/Procgen/Engine/ks-procgen.patch
```

For an engine that already contains these changes, verify the reverse patch instead:

```powershell
git -C RobustToolbox apply --reverse --check --ignore-space-change ../Klovn/Tools/_KS14/Procgen/Engine/ks-procgen.patch
```

A failed check requires reviewing the engine diff against the patch, especially after an upstream
engine update. Run restore/build after applying and repeat the procgen, serialization and sandbox
gates recorded in `Klovn/Docs/ksprocgensystem.md`. Local checkout preparation is explicit; CI runs it automatically. Script regression checks:

```powershell
python Klovn/Tools/_KS14/Procgen/Engine/test_prepare_engine.py
```

Those checks cover dry-run byte preservation, repeated application, unknown edits, partial patches,
path escapes, empty manifests and nested directories that Git would otherwise silently skip.
The real fourteen-file patch is also verified by applying to isolated files from the recorded base
and comparing every resulting hash; sparse fixture directories must be initialized as Git roots.
