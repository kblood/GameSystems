# Asset sources: where design files live

Runtime art (exported GLBs, sidecar JSON, textures the game loads) lives in the public repositories. The **design sources** behind it
(`.blend` files, texture and HDRI sources, sketches and reference photos) are large, change as whole files and are not meant to ship, so most of them
live on a private git remote kept on the project's home server. This document is the rules, the manifest format, the fetch command and a backup proposal.

The remote URL, user name and address are deliberately **not written in any public repository**. Docs use the placeholder `<asset-remote>`.

## What goes where

| Kind | Public repo (GameSystems / OpenCity) | Asset remote |
|---|---|---|
| Exported runtime GLBs, LODs, `*.vehicle.json`, `*.seats.json`, `*.anchors.json` | yes | no |
| Generators and scripts (`scripts/car_*.py`, `scripts/bpy/**`) | yes | no |
| **One example car's design file: the Vireo coupe** (`src/vehicles/vireo_coupe.blend`) | yes, as the worked example of the pipeline | optionally also |
| Every other `.blend` design file | no (new ones go to the remote only) | yes: `vehicles/<model-id>/design.blend` |
| Texture, HDRI and audio sources, reference images, `.blend1` backups | no | yes |
| Licence and provenance manifest of any of the above | the exported file's credits | `ASSET.json` next to every source |

The example car is public so a fresh clone can see the whole path from design to runtime without any access to the remote: the Vireo coupe design,
its generator `scripts/car_vireo_coupe.py`, and its export in `export/vehicles/`. Everything else is rebuilt from the remote when someone edits art.

Existing public design files other than the Vireo coupe (`aster_sedan`, `halden_suv`, `mote_hatch`, `tolvan_box` in `src/vehicles/`) stay where they are
until a decision is taken to move them: removing a large binary from a public repository does not shrink its history, and nothing here deletes or rewrites it.
New `.blend` files are not added to the public repos.

## The remote

A plain bare git repository on a single external disk of the home server, reached over ssh with a key. No hosted forge, no Git LFS (it is not installed on the server).

```
<asset-remote>   = <user>@<server-address>:<disk>/git-assets/opencity-asset-sources.git
```

Layout (also its `README.md`):

```
vehicles/<model-id>/design.blend      the design file (key lines as curves)
vehicles/<model-id>/reference/        sketches and photos the design was drawn from
vehicles/<model-id>/textures/         texture sources used by that design
vehicles/<model-id>/ASSET.json        licence and provenance manifest (required)
textures/<set-id>/...   + ASSET.json
hdri/<id>/...           + ASSET.json
reference/<id>/...      + ASSET.json  reference material not tied to one vehicle
audio/<id>/...          + ASSET.json
```

Binary files are plain git objects; `.gitattributes` marks them `binary -delta`, so git never tries to delta-compress a `.blend` (slow and useless).
Rules for the repository:

- Keep single files under 100 MB. A changed `.blend` is stored whole, so commit a new version only when it is meant to be kept.
- Disk quirks: the disk is exFAT, which has no file modes and no hard links. The remote is configured with `receive.unpackLimit=1` so a push stores a pack
  instead of thousands of loose objects, and clones use `core.fileMode=false` (the fetch script sets it). Never `chmod`, `git config core.sharedRepository`
  or run a `git gc --aggressive` on the remote.
- Nothing else on that disk belongs to this repository. Do not write outside `git-assets/opencity-asset-sources.git`.

### Pointing a machine at the remote

Either set an environment variable, or put the URL on one line in a per-user file. Neither is ever committed.

```
# bash
export OPENCITY_ASSET_REMOTE='<user>@<server-address>:<disk>/git-assets/opencity-asset-sources.git'
# PowerShell
$env:OPENCITY_ASSET_REMOTE = '<user>@<server-address>:<disk>/git-assets/opencity-asset-sources.git'
# or, once per user:  ~/.opencity/asset-remote   (one line; lines starting with # are ignored)
```

ssh must work non-interactively (key in the agent or `~/.ssh`); the script runs ssh with `BatchMode=yes` and a 6 s connect timeout and never prompts. For a
different cache location set `OPENCITY_ASSET_DIR` (default `<repo>/.asset-sources`, ignored by git).

## Fetch script

`tools/asset-sources/fetch.mjs` (node, no dependencies):

| command | does |
|---|---|
| `node tools/asset-sources/fetch.mjs` | clone the remote into the cache, or fast-forward an existing cache. Shallow (`--depth 1`). |
| `... fetch --only vehicles/vireo_coupe [--only textures/asphalt01]` | check out only those directories (sparse checkout; the objects are still downloaded) |
| `... status` | which variable the remote came from (user name hidden), where the cache is, whether the remote answers |
| `... verify` | validate every `ASSET.json` in the cache and compare sha256 and size of every file |
| `... path vehicles/vireo_coupe` | print the cache path of one source, for scripts |
| `--require` | exit 1 instead of 0 when the remote is missing or unreachable |

**It degrades gracefully.** If the remote is not configured, the server is off or the network is away, the script prints one explanatory line, changes nothing
(an existing cache stays usable) and exits 0, so a build or CI step that does not need sources never fails because of it. Use `--require` in a script that does.
A cache with local edits is never overwritten: the update is `merge --ff-only`, and a conflict is reported and left to the user.

## The manifest: `ASSET.json` (`gamesystems.asset-source.v1`)

Every directory that holds files has one, and nothing is added without it. Schema: `tools/asset-sources/asset-source.schema.json`.

```json
{
  "schema": "gamesystems.asset-source.v1",
  "id": "vireo_coupe",
  "kind": "vehicle-design",
  "name": "Vireo coupe",
  "licence": { "spdx": "MIT", "commercialUse": true },
  "origin": { "kind": "original" },
  "author": "OpenCity contributors",
  "files": [
    { "path": "design.blend", "sha256": "<64 hex>", "bytes": 1930127, "role": "design" },
    { "path": "reference/side-sketch.png", "sha256": "<64 hex>", "bytes": 412331, "role": "reference" }
  ],
  "exports": [
    { "repo": "GameSystems", "path": "export/vehicles/vireo_coupe.glb", "generator": "scripts/car_vireo_coupe.py" }
  ]
}
```

Rules the validator enforces:

- `id` equals the directory name; `kind` is `vehicle-design | texture-set | hdri | reference | audio`.
- **Licence is one of `CC0-1.0`, `MIT`, `CC-BY-4.0`, `CC-BY-3.0`, and `commercialUse` is `true`.** The game may be sold, so no NC, no editorial-only, no marketplace licences. Original work for the project is `MIT`.
- `CC-BY` needs an `attribution` line (the exact credit shown in the game credits).
- `origin.kind` is `original` or `upstream`; upstream needs the `url` it came from (and `retrieved` date). Prefer open-source assets that already exist before making new ones; new ones are CC0 in the upstream's own format.
- Every file in the directory is listed with its `sha256` and `bytes`, and every listed file exists. (`README.md` files are ignored.)

Validate or refresh a manifest without the network:

```
node tools/asset-sources/manifest.mjs --update vehicles/vireo_coupe     # recompute sha256 and bytes from the disk
node tools/asset-sources/manifest.mjs vehicles/vireo_coupe              # validate (add --no-hash to skip hashing large files)
```

## Adding or changing a source

1. `node tools/asset-sources/fetch.mjs` (or `--only <dir>`), then work in the cache: `.asset-sources/vehicles/<model-id>/`.
2. Put `design.blend`, reference and textures in the directory; write `ASSET.json` with everything but the hashes; run `manifest.mjs --update <dir>`, then `fetch.mjs verify`.
3. `git add`, `git commit` and `git push origin HEAD:main` **inside the cache**. The push goes over ssh to the bare repo. Pull first (`fetch.mjs`) so a push is a fast-forward; never force-push the asset remote.
4. Export the runtime files with the project's generator into the public repo and commit them there. Record the export in `exports` of the manifest.

## Backup proposal (not set up)

The remote is a single exFAT disk on one machine: if that disk fails, every design source that is not the public example is lost, and exFAT has no journal (a power cut during a push can leave a corrupt pack). This is a **proposal for the owner to decide on; nothing below has been configured**:

1. **A second full copy on a different machine, weekly.** `git clone --mirror <asset-remote> <backup-dir>/opencity-asset-sources.git` once, then `git -C <backup-dir>/opencity-asset-sources.git remote update --prune` on a schedule (Task Scheduler on the Windows PC is enough). The cache created by `fetch.mjs` is shallow and is **not** a backup.
2. **An off-site copy of that mirror**, encrypted: `restic` or `rclone crypt` to any cloud storage. The sources are not secret (the licences allow publishing), but encryption keeps the choice open. Several GB at most.
3. **A health check** after each backup: `git -C <mirror> fsck --no-dangling` and `node tools/asset-sources/fetch.mjs verify` against a fresh checkout, with a failure written to the central log.
4. **A smaller server-side step:** run `git fsck` on the remote monthly (read-only), and remount the disk read-only for a moment if it reports a bad pack, before anything is pushed.

Credentials for any cloud target would be requested from the owner at setup time; they are never stored in a repository.
