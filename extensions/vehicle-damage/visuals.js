import { createCrackedGlassMap, projectGlassUV } from './glass.js';
import { DAMAGE_BUDGETS, dentCurve, dentIncrement, dentVertices, patchVertexNormals, partDamage } from './deformation.js';

export function createDamageDebris({ scene, physics, group, mask, capacity = 24 }) {
  const slots = [];
  let active = 0;
  function release(slot) {
    if (slot.body && !physics.suspendBody?.(slot.body)) {
      physics.remove(slot.body);
      slot.body = null;
    }
    scene.remove(slot.mesh);
    slot.mesh.traverse(node => {
      if (!node.isMesh) return;
      node.geometry.dispose();
      for (const material of [node.material].flat()) material.dispose();
    });
    slot.mesh = null;
    active--;
  }
  return {
    burst(mesh, limit, velocity = [0, 1.8, 0]) {
      if (!limit || active >= Math.min(capacity, limit)) return false;
      const slot = slots.find(slot => !slot.mesh) ?? {};
      if (!slots.includes(slot)) slots.push(slot);
      const pose = { position: mesh.position.toArray(), quaternion: mesh.quaternion.toArray() };
      const spin = [1, 2, -1];
      if (physics && (!slot.body || !physics.resumeBody?.(slot.body, pose, velocity, spin))) {
        if (slot.body) physics.remove(slot.body);
        slot.body = physics.addBody({ type: 'box', size: [0.23, 0.12, 0.24] }, 1, pose,
          { group, mask, contacts: false, velocity, spin, sleepTimeLimit: 0.6 });
      }
      slot.mesh = mesh;
      active++;
      slot.life = 5;
      scene.add(mesh);
      return true;
    },
    step(dt) {
      if (!active) return;
      for (const slot of slots) {
        if (!slot.mesh) continue;
        slot.life -= dt;
        if (slot.life <= 0) { release(slot); continue; }
        if (!slot.body) continue;
        const { position, quaternion } = physics.pose(slot.body);
        slot.mesh.position.fromArray(position);
        slot.mesh.quaternion.fromArray(quaternion);
      }
    },
    get active() { return active; },
    clear() { for (const slot of slots) if (slot.mesh) release(slot); },
    dispose() {
      for (const slot of slots) {
        if (slot.mesh) release(slot);
        if (slot.body) physics.remove(slot.body);
      }
      slots.length = 0;
    },
  };
}

// `dent` overrides the dent depth/radius curve (see DENT_CURVES): tier defaults, then `rig.dent` (one vehicle), then this option.
export function createDamageVisual({ THREE, root, rig = {}, quality = 'HIGH', debris, emit = () => {}, dent: dentOptions }) {
  const budget = DAMAGE_BUDGETS[quality] ?? DAMAGE_BUDGETS.MEDIUM;
  const curve = dentCurve(quality, rig.dent, dentOptions);
  // Damage already dented per spot (zone + 0.4 m cell): hits within ~0.4 m add up, so a crash's follow-up reports deepen the same
  // dent along the curve instead of each starting a new one.
  const dented = new Map();
  const geometries = new Map(), materials = new Set(), originals = new Map(), parts = new Map();
  const bodyNames = rig.body && new Set(rig.body);
  const bodyMaterials = rig.bodyMaterials && new Set(rig.bodyMaterials);
  const projectedGlass = new Map();
  let wrecked = false, crackMap;

  function dentable(node) {
    if (!node.isMesh || !node.geometry.attributes.position || node.visible === false) return false;
    if (bodyMaterials && ![node.material].flat().some(material => bodyMaterials.has(material.name))) return false;
    if (!bodyNames) return !/glass|lamp|wheel|steer|seat|interior/i.test(node.name);
    // glTF loaders may wrap a multi-primitive node in a group.
    for (let ancestor = node; ancestor; ancestor = ancestor === root ? null : ancestor.parent) {
      if (bodyNames.has(ancestor.name)) return true;
    }
    return false;
  }
  const pivot = new THREE.Vector3(), direction = new THREE.Vector3();
  const axes = { front: [0, 0, -1], rear: [0, 0, 1], left: [1, 0, 0], right: [-1, 0, 0] };
  const transform = new THREE.Matrix4();

  // A dent is a list of per-mesh jobs. Each clones its mesh on the first write and recomputes the vertex normals, which costs
  // milliseconds on a detailed body, so a host that is short of frame time runs the jobs a few at a time (`dentJobs`) instead of
  // all at once (`dent`). The jobs read the contact point in the vehicle's own frame, so they land in the right place on a moving
  // vehicle however many frames later they run.
  function dentJobs(detail) {
    if (!budget.vertices || !detail.localPoint || !detail.damage) return [];
    const key = `${detail.zone ?? ''}:${detail.localPoint.map(value => Math.round(value / 0.4)).join(',')}`;
    const step = dentIncrement(dented.get(key) ?? 0, detail.damage, curve);
    if (!step) return [];
    dented.set(key, Math.min(1, (dented.get(key) ?? 0) + detail.damage));
    const progress = { remaining: budget.vertices };
    const jobs = [];
    root.traverse(node => {
      if (!dentable(node)) return;
      jobs.push(() => {
        if (!progress.remaining) return;
        node.updateWorldMatrix(true, false);
        root.updateWorldMatrix(true, false);
        const geometry = node.geometry;
        if (!geometry.boundingSphere) geometry.computeBoundingSphere();
        const p = node.worldToLocal(root.localToWorld(pivot.fromArray(detail.localPoint)));
        const { radius } = step;
        if (geometry.boundingSphere.center.distanceTo(p) > geometry.boundingSphere.radius + radius) return;
        transform.copy(node.matrixWorld).invert().multiply(root.matrixWorld);
        if (detail.localNormal) direction.fromArray(detail.localNormal).negate();
        else direction.fromArray(axes[detail.zone] ?? axes.front);
        direction.transformDirection(transform);
        const position = node.geometry.attributes.position;
        const moved = [];
        const changed = dentVertices(position, p.toArray(), direction.toArray(), {
          radius, depth: step.depth, limit: progress.remaining,
          write(i, x, y, z) {
            if (!geometries.has(node)) {
              geometries.set(node, geometry);
              node.geometry = geometry.clone();
            }
            node.geometry.attributes.position.setXYZ(i, x, y, z);
            moved.push(i);
          },
        });
        if (!changed) return;
        progress.remaining -= changed;
        node.geometry.attributes.position.needsUpdate = true;
        if (!patchVertexNormals(geometries.get(node), node.geometry, moved)) node.geometry.computeVertexNormals();
        node.geometry.computeBoundingSphere();
      });
    });
    return jobs;
  }

  function dent(detail) {
    if (!budget.vertices || !detail.localPoint || !detail.damage) return;
    root.updateWorldMatrix(true, true);
    for (const job of dentJobs(detail)) job();
  }

  function paint(node, color, crack = false) {
    node.traverse(mesh => {
      if (!mesh.isMesh) return;
      if (!originals.has(mesh)) originals.set(mesh, mesh.material);
      if (crack && !mesh.geometry.attributes.uv) {
        projectedGlass.set(mesh, mesh.geometry);
        mesh.geometry = mesh.geometry.clone();
        projectGlassUV(THREE, mesh.geometry);
      }
      const tint = material => {
        const copy = material.clone();
        copy.color?.set(color);
        copy.emissive?.set(0);
        if (crack) {
          copy.roughness = 0.94;
          copy.opacity = 0.72;
          if (mesh.geometry.attributes.uv) {
            crackMap ??= createCrackedGlassMap(THREE);
            copy.map = crackMap;
            copy.transparent = true;
            copy.depthWrite = false;
          }
        }
        materials.add(copy);
        return copy;
      };
      mesh.material = Array.isArray(mesh.material) ? mesh.material.map(tint) : tint(mesh.material);
    });
  }

  function sync(detail, zones, effects = false, tires = {}) {
    if (quality === 'MINIMAL') return;
    if (effects) dent(detail);
    for (const part of rig.parts ?? []) {
      const amount = Math.max(...[part.zone].flat().map(zone => zones[zone] ?? 0));
      const mode = part.wheel ? (detail.wheel === part.wheel || tires[part.wheel]?.state === 'detached' ? 'detached' : null)
        : partDamage(part, amount);
      if (!mode) continue;
      const node = root.getObjectByName(part.node);
      if (!node) continue;
      const previous = parts.get(part);
      if (previous?.mode === 'detached') continue;
      const base = previous?.base ?? node.quaternion.clone();
      parts.set(part, { mode, base, node });
      if (mode === 'open' && part.axis) {
        node.quaternion.copy(base).multiply(new THREE.Quaternion().setFromAxisAngle(
          direction.fromArray(part.axis).normalize(), part.angle ?? 0.65));
      } else if (mode === 'cracked' && previous?.mode !== mode) {
        paint(node, part.crackedColor ?? '#b7c8cb', true);
      } else if (mode === 'detached') {
        if (effects && debris && part.kind !== 'light') {
          node.updateWorldMatrix(true, false);
          if (part.kind === 'glass') {
            new THREE.Box3().setFromObject(node).getCenter(pivot);
            for (let i = 0; i < Math.min(7, budget.debris); i++) {
              const shard = new THREE.Mesh(new THREE.TetrahedronGeometry(0.07 + (i % 3) * 0.02),
                new THREE.MeshStandardMaterial({ color: '#b7d5df', transparent: true, opacity: 0.7 }));
              shard.position.copy(pivot);
              if (!debris.burst(shard, budget.debris, [Math.cos(i * 2.4) * 2, 1 + i * 0.24, Math.sin(i * 2.4) * 2])) {
                shard.geometry.dispose();
                shard.material.dispose();
                break;
              }
            }
          } else {
            const fragment = node.clone(true);
            fragment.traverse(mesh => {
              if (!mesh.isMesh) return;
              mesh.geometry = mesh.geometry.clone();
              mesh.material = Array.isArray(mesh.material) ? mesh.material.map(m => m.clone()) : mesh.material.clone();
            });
            node.matrixWorld.decompose(fragment.position, fragment.quaternion, fragment.scale);
            let velocity;
            if (part.wheel) {
              root.getWorldPosition(pivot);
              direction.copy(fragment.position).sub(pivot).setY(0).normalize();
              velocity = [direction.x * 3, 1.8, direction.z * 3];
            }
            if (!debris.burst(fragment, budget.debris, velocity)) fragment.traverse(mesh => {
              if (!mesh.isMesh) return;
              mesh.geometry.dispose();
              for (const material of [mesh.material].flat()) material.dispose();
            });
          }
        }
        node.visible = false;
      }
      if (!effects || previous?.mode === mode) continue;
      const event = { ...detail, part: part.node, wheel: part.wheel, state: mode };
      if (part.kind === 'glass') emit('damage:glass', event);
      if (mode === 'detached') emit('damage:part-detached', event);
    }
    if (detail.health === 0 && !wrecked) {
      wrecked = true;
      paint(root, '#282726');
    }
  }

  return {
    apply: sync,
    dent,
    dentJobs,
    get stats() {
      return { dentedMeshes: geometries.size, parts: Object.fromEntries([...parts].map(([part, record]) => [part.node, record.mode])) };
    },
    enforce() {
      for (const { mode, base, node } of parts.values()) {
        if (mode === 'detached') node.visible = false;
      }
      for (const [part, { mode, base, node }] of parts) {
        if (mode === 'open' && part.axis) node.quaternion.copy(base).multiply(
          new THREE.Quaternion().setFromAxisAngle(direction.fromArray(part.axis).normalize(), part.angle ?? 0.65));
      }
    },
    dispose() {
      for (const [mesh, original] of projectedGlass) {
        mesh.geometry.dispose();
        mesh.geometry = original;
      }
      projectedGlass.clear();
      for (const [node, original] of geometries) {
        node.geometry.dispose();
        node.geometry = original;
      }
      for (const [mesh, material] of originals) mesh.material = material;
      for (const { node, base, mode } of parts.values()) {
        node.quaternion.copy(base);
        if (mode === 'detached') node.visible = true;
      }
      originals.clear();
      dented.clear();
      crackMap?.dispose();
      crackMap = null;
      for (const material of materials) material.dispose();
      geometries.clear();
      materials.clear();
      parts.clear();
    },
  };
}
