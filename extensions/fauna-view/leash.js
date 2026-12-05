// Leash lines: every leash in one LineSegments draw. Each leash runs from a hand to a collar and sags under its own
// weight when slack (a catenary approximated by a parabola), and straightens as it goes taut. three.js is passed in.
//
//   const leashes = createLeashLines({ THREE, parent: scene, capacity: 16 });
//   leashes.update([{ from: [x, y, z], to: [x, y, z], length: 1.8 }, ...]);

/** Points along a leash of rope length L from a to b (segments + 1 points), sagging by the slack. Pure. */
export function leashCurve(a, b, length, segments = 8, out = []) {
  const d = Math.hypot(b[0] - a[0], b[1] - a[1], b[2] - a[2]);
  const slack = Math.max(0, length - d);
  // a parabola's midpoint sag that keeps the arc length about equal to the rope: s ~ sqrt(3/8 * d * slack)
  const sag = Math.min(length * 0.5, Math.sqrt(0.375 * Math.max(d, 0.05) * slack));
  out.length = 0;
  for (let i = 0; i <= segments; i++) {
    const t = i / segments;
    out.push([a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t - 4 * sag * t * (1 - t), a[2] + (b[2] - a[2]) * t]);
  }
  return out;
}

export function createLeashLines({ THREE, parent, capacity = 16, segments = 8, color = 0x2a2420 }) {
  const positions = new Float32Array(capacity * segments * 2 * 3);
  const geometry = new THREE.BufferGeometry();
  const attribute = new THREE.BufferAttribute(positions, 3);
  attribute.setUsage(THREE.DynamicDrawUsage);
  geometry.setAttribute('position', attribute);
  geometry.setDrawRange(0, 0);
  const material = new THREE.LineBasicMaterial({ color, fog: true });
  const lines = new THREE.LineSegments(geometry, material);
  lines.name = 'leashes';
  lines.frustumCulled = false;
  parent.add(lines);
  const points = [];
  let count = 0;

  function update(leashes) {
    count = 0;
    let k = 0;
    for (const leash of leashes) {
      if (count >= capacity) break;
      leashCurve(leash.from, leash.to, leash.length ?? 1.8, segments, points);
      for (let i = 0; i < segments; i++) {
        const p = points[i], q = points[i + 1];
        positions[k++] = p[0]; positions[k++] = p[1]; positions[k++] = p[2];
        positions[k++] = q[0]; positions[k++] = q[1]; positions[k++] = q[2];
      }
      count++;
    }
    geometry.setDrawRange(0, count * segments * 2);
    lines.visible = count > 0;
    if (count) attribute.needsUpdate = true;
    return count;
  }

  return {
    update,
    get count() { return count; },
    get object() { return lines; },
    dispose() { lines.removeFromParent(); geometry.dispose(); material.dispose(); },
  };
}
