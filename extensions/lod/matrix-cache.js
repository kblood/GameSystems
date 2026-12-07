// Update-rate LOD for a three.js scene graph: compose a node's local matrix only when its position, rotation or scale
// changed, and multiply its world matrix only when that or its parent's changed.
//
// three.js walks the whole scene every frame (Object3D.updateMatrixWorld). Each node with `matrixAutoUpdate` composes its
// local matrix from position / quaternion / scale and flags its world matrix dirty, and the scene itself is such a node, so
// every frame forces every world matrix below it to be multiplied again: a parked car, a skeleton standing still and a
// shop sign cost the same as a moving bus. With the cache installed, a node whose transform is unchanged costs ten number
// comparisons; the world-matrix multiply runs for what moved and what hangs below it.
//
// Same results as three.js for every documented way of moving a node (position / rotation / quaternion / scale, lookAt,
// applyMatrix4, updateMatrix, matrixWorldNeedsUpdate, re-parenting, matrixWorldAutoUpdate switched off and on again). What it does not see: a `.matrix` written by hand on a
// node with `matrixAutoUpdate` off and no `matrixWorldNeedsUpdate = true` after it (three.js documents that flag for this),
// and a world matrix written by hand (three.js overwrites those too, a frame later).
//
// Engine-free: pass three's Object3D class. Opt in once at start-up: `installMatrixCache(THREE.Object3D)`.

const INSTALLED = Symbol.for('gamesystems.lod.matrixCache');

/** Stores the transform a node's local matrix was composed from (`composed` 1) or last seen at (0, a hand-kept matrix). */
function store(object, composed) {
  const cache = object._lodLocal ??= new Float64Array(11);
  const { position: p, quaternion: q, scale: s } = object;
  cache[0] = p.x; cache[1] = p.y; cache[2] = p.z;
  cache[3] = q._x; cache[4] = q._y; cache[5] = q._z; cache[6] = q._w;
  cache[7] = s.x; cache[8] = s.y; cache[9] = s.z;
  cache[10] = composed;
}

/** True when the node's transform differs from the stored one. */
function moved(cache, object) {
  const { position: p, quaternion: q, scale: s } = object;
  return cache[0] !== p.x || cache[1] !== p.y || cache[2] !== p.z ||
    cache[3] !== q._x || cache[4] !== q._y || cache[5] !== q._z || cache[6] !== q._w ||
    cache[7] !== s.x || cache[8] !== s.y || cache[9] !== s.z;
}

/**
 * Patches `Object3D.prototype` (`updateMatrix`, `updateMatrixWorld`) of the given three.js build. Idempotent. Returns a
 * function that restores the original methods. `stats` (optional) counts per walk: `{ visited, composed, multiplied }`.
 */
export function installMatrixCache(Object3D, { stats = null } = {}) {
  const proto = Object3D.prototype;
  if (proto[INSTALLED]) return proto[INSTALLED];
  const compose = proto.updateMatrix, walk = proto.updateMatrixWorld;

  proto.updateMatrix = function updateMatrix() {
    compose.call(this);
    store(this, 1);
  };

  proto.updateMatrixWorld = function updateMatrixWorld(force) {
    if (stats) stats.visited++;
    const cache = this._lodLocal;
    if (this.matrixAutoUpdate) {
      // Composed from this very transform already: nothing to do (three composes again every frame).
      if (cache === undefined || cache[10] !== 1 || moved(cache, this)) {
        this.updateMatrix(); // flags the world matrix
        if (stats) stats.composed++;
      }
    } else if (cache === undefined || cache[10] !== 0 || moved(cache, this)) {
      // A node with a hand-kept matrix that applyMatrix4 / decompose moved: its world matrix follows, as three's walk would.
      store(this, 0);
      this.matrixWorldNeedsUpdate = true;
    }
    // A node moved under another parent (or seen for the first time) gets its world matrix from the new one.
    if (this._lodParent !== this.parent) {
      this._lodParent = this.parent;
      this.matrixWorldNeedsUpdate = true;
    }
    // `_lodStale`: a change arrived while `matrixWorldAutoUpdate` was off. three composes every frame, so it multiplies
    // as soon as the flag is back on; without the per-frame compose the cache has to remember the change.
    if (this.matrixWorldNeedsUpdate || force || (this._lodStale === true && this.matrixWorldAutoUpdate === true)) {
      if (this.matrixWorldAutoUpdate === true) {
        if (this.parent === null) this.matrixWorld.copy(this.matrix);
        else this.matrixWorld.multiplyMatrices(this.parent.matrixWorld, this.matrix);
        this._lodStale = false;
        if (stats) stats.multiplied++;
      } else this._lodStale = true;
      this.matrixWorldNeedsUpdate = false;
      force = true;
    }
    const children = this.children;
    for (let i = 0, l = children.length; i < l; i++) children[i].updateMatrixWorld(force);
  };

  const uninstall = () => {
    proto.updateMatrix = compose;
    proto.updateMatrixWorld = walk;
    delete proto[INSTALLED];
  };
  proto[INSTALLED] = uninstall;
  return uninstall;
}
