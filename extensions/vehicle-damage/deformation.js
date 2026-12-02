export const DAMAGE_BUDGETS = Object.freeze({
  HIGH: Object.freeze({ vertices: 768, debris: 24 }),
  MEDIUM: Object.freeze({ vertices: 256, debris: 10 }),
  LOW: Object.freeze({ vertices: 0, debris: 3 }),
  MINIMAL: Object.freeze({ vertices: 0, debris: 0 }),
});

// A deterministic strided sample bounds the scan as well as the number of writes.
export function dentVertices(position, point, inward, { radius, depth, limit, write = position.setXYZ.bind(position) }) {
  if (limit <= 0 || radius <= 0 || depth <= 0) return 0;
  let changed = 0;
  const stride = Math.max(1, Math.ceil(position.count / (limit * 8)));
  for (let i = 0; i < position.count && changed < limit; i += stride) {
    const x = position.getX(i), y = position.getY(i), z = position.getZ(i);
    const fraction = Math.hypot(x - point[0], y - point[1], z - point[2]) / radius;
    if (fraction >= 1) continue;
    const push = depth * (1 - fraction) ** 2;
    write(i, x + inward[0] * push, y + inward[1] * push, z + inward[2] * push);
    changed++;
  }
  return changed;
}
export function partDamage(part, amount) {
  if (amount >= (part.detach ?? Infinity)) return 'detached';
  if (amount >= (part.open ?? Infinity)) return part.kind === 'glass' ? 'cracked' : 'open';
  return null;
}
