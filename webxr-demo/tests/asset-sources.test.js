import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { validateManifest, verifyDirectory, verifyTree } from '../../tools/asset-sources/manifest.mjs';
import { remoteConfig } from '../../tools/asset-sources/fetch.mjs';

const fetchScript = fileURLToPath(new URL('../../tools/asset-sources/fetch.mjs', import.meta.url));
const manifest = (extra = {}) => ({
  schema: 'gamesystems.asset-source.v1', id: 'demo_coupe', kind: 'vehicle-design', name: 'Demo coupe',
  licence: { spdx: 'MIT', commercialUse: true }, origin: { kind: 'original' }, author: 'OpenCity contributors',
  files: [{ path: 'design.blend', sha256: createHash('sha256').update('blend-bytes').digest('hex'), bytes: 11, role: 'design' }], ...extra,
});
function fixture() {
  const root = mkdtempSync(join(tmpdir(), 'asset-src-'));
  const dir = join(root, 'vehicles', 'demo_coupe');
  mkdirSync(dir, { recursive: true });
  writeFileSync(join(dir, 'design.blend'), 'blend-bytes');
  writeFileSync(join(dir, 'ASSET.json'), JSON.stringify(manifest()));
  return { root, dir };
}

test('manifest: a complete manifest validates, bad ones name the problem', () => {
  assert.equal(validateManifest(manifest(), { dirName: 'demo_coupe' }).ok, true);
  assert.equal(validateManifest(manifest({ licence: { spdx: 'CC-BY-NC-4.0', commercialUse: true } })).ok, false, 'NC licences are refused');
  assert.equal(validateManifest(manifest({ licence: { spdx: 'MIT', commercialUse: false } })).ok, false);
  assert.equal(validateManifest(manifest({ licence: { spdx: 'CC-BY-4.0', commercialUse: true } })).ok, false, 'CC-BY needs an attribution line');
  assert.equal(validateManifest(manifest({ licence: { spdx: 'CC-BY-4.0', commercialUse: true }, attribution: 'Jane Doe, CC BY 4.0' })).ok, true);
  assert.equal(validateManifest(manifest({ origin: { kind: 'upstream' } })).ok, false, 'upstream needs a url');
  assert.equal(validateManifest(manifest(), { dirName: 'other' }).ok, false, 'id must equal the directory');
  assert.equal(validateManifest(manifest({ surprise: 1 })).ok, false);
  assert.equal(validateManifest(manifest({ files: [{ path: '../x', sha256: 'a'.repeat(64), bytes: 1 }] })).ok, false);
});

test('manifest: files are checked against the disk', () => {
  const { root, dir } = fixture();
  try {
    assert.deepEqual(verifyDirectory(dir).problems, []);
    writeFileSync(join(dir, 'design.blend'), 'blend-BYTES');
    assert.match(verifyDirectory(dir).problems.join('\n'), /sha256 differs/);
    writeFileSync(join(dir, 'stray.png'), 'x');
    assert.match(verifyDirectory(dir).problems.join('\n'), /stray\.png is not listed/);
    assert.match(verifyTree(root).join('\n'), /sha256 differs/);
    mkdirSync(join(root, 'hdri', 'sky'), { recursive: true });
    writeFileSync(join(root, 'hdri', 'sky', 'sky.hdr'), 'x');
    assert.match(verifyTree(root).join('\n'), /has files but no ASSET\.json/);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('fetch: remote comes from the environment or a per-user file, never from the repo', () => {
  assert.deepEqual(remoteConfig({ OPENCITY_ASSET_REMOTE: ' user@host:/x.git ' }), { url: 'user@host:/x.git', from: 'OPENCITY_ASSET_REMOTE' });
  const dir = mkdtempSync(join(tmpdir(), 'asset-remote-'));
  try {
    const file = join(dir, 'asset-remote');
    writeFileSync(file, '# comment\n\nuser@host:/y.git\n');
    assert.equal(remoteConfig({ OPENCITY_ASSET_REMOTE_FILE: file }).url, 'user@host:/y.git');
    assert.equal(remoteConfig({ OPENCITY_ASSET_REMOTE_FILE: join(dir, 'missing') }).url, null);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('fetch degrades gracefully: unconfigured or unreachable exits 0 and changes nothing; --require turns it into 1', () => {
  const cache = mkdtempSync(join(tmpdir(), 'asset-cache-'));
  const env = { ...process.env, OPENCITY_ASSET_DIR: join(cache, 'c'), OPENCITY_ASSET_REMOTE_FILE: join(cache, 'none'), OPENCITY_ASSET_REMOTE: '' };
  try {
    const none = spawnSync(process.execPath, [fetchScript], { env, encoding: 'utf8' });
    assert.equal(none.status, 0); assert.match(none.stdout, /not configured/);
    const required = spawnSync(process.execPath, [fetchScript, '--require'], { env, encoding: 'utf8' });
    assert.equal(required.status, 1);
    // A local path that is not a repository is "unreachable" without touching the network.
    const bad = spawnSync(process.execPath, [fetchScript], { env: { ...env, OPENCITY_ASSET_REMOTE: join(cache, 'not-a-repo.git') }, encoding: 'utf8' });
    assert.equal(bad.status, 0); assert.match(bad.stdout, /not reachable/);
    const verify = spawnSync(process.execPath, [fetchScript, 'verify'], { env, encoding: 'utf8' });
    assert.equal(verify.status, 0); assert.match(verify.stdout, /nothing to verify/);
  } finally { rmSync(cache, { recursive: true, force: true }); }
});
