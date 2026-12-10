# com.gamesystems.cover licence notes

- All code here is original and MIT, like the rest of GameSystems. It follows the OpenCity cover plan (`docs/COVER_PLAN.md`);
  there is no JS source to port, so the tests are spec tests (hand-checked numbers and invariants), not goldens.
- The car cover shape follows the panel layout of GameSystems' own MIT vehicle trace (`chassisSizeM`, `chassisOffsetM`,
  wheel radius, wheelbase and track from `export/vehicles/*.vehicle.json`).
- `CoverMath.Hash` is FNV-1a (public domain) with the MurmurHash3 fmix32 finaliser (public domain).
- No assets. `Runtime/Data/*.data.json` are plain config data written from the C# defaults.
