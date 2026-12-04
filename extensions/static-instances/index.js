/**
 * Batch immutable instances by horizontal world cell. Matrices are relative to parent, and
 * geometry and material remain caller-owned. Levels are ordered from lowest to highest.
 */
export function createStaticInstances({ THREE, parent, geometry, material, instances, cellSize, levelCount }) {
  const cells = new Map();
  for (const instance of instances) {
    const { 12: x, 14: z } = instance.matrix.elements;
    const key = `${Math.floor(x / cellSize)},${Math.floor(z / cellSize)}`;
    if (!cells.has(key)) cells.set(key, []);
    cells.get(key).push(instance);
  }

  const batches = [];
  for (const [key, items] of cells) {
    items.sort((a, b) => a.level - b.level);
    const mesh = new THREE.InstancedMesh(geometry, material, items.length);
    mesh.name = `${parent.name || 'Static instances'} ${key}`;
    const counts = Array(levelCount).fill(0);
    items.forEach(({ matrix, color, level }, i) => {
      mesh.setMatrixAt(i, matrix);
      if (color) mesh.setColorAt(i, color);
      counts[level]++;
    });
    for (let level = 1; level < counts.length; level++) counts[level] += counts[level - 1];
    // Keep the full bounds across level changes to avoid recomputing them while switching quality.
    mesh.computeBoundingSphere();
    parent.add(mesh);
    batches.push({ mesh, counts });
  }

  return {
    setLevel(level) {
      for (const { mesh, counts } of batches) {
        mesh.count = counts[level];
        mesh.visible = mesh.count > 0;
      }
    },
    dispose() {
      for (const { mesh } of batches) {
        mesh.removeFromParent();
        mesh.dispose();
      }
      batches.length = 0;
    },
  };
}
