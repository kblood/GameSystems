// Contact shadows: the sky a car hides from the street under and around it. One instanced quad per car on the ground, darkest under
// the body and fading out past its outline, so a car sits on the road instead of hovering over it. The sun's own shadow is the shadow
// map's job; this is the ambient occlusion that the hemisphere light cannot cast. One draw call for every car. Takes THREE.

const FADE_M = 0.45;       // the shadow reaches this far past the body's outline
const FADE = FADE_M.toFixed(3);

const VERTEX = `
attribute vec4 aShadow; // half width, half length (m), strength, unused
varying vec2 vMetres;
varying vec3 vShadow;
#include <common>
#include <fog_pars_vertex>
void main() {
  vShadow = aShadow.xyz;
  vMetres = (uv * 2.0 - 1.0) * (aShadow.xy + ${FADE});
  vec4 mvPosition = modelViewMatrix * instanceMatrix * vec4(position, 1.0);
  gl_Position = projectionMatrix * mvPosition;
  #include <fog_vertex>
}`;

const FRAGMENT = `
varying vec2 vMetres;
varying vec3 vShadow;
#include <common>
#include <fog_pars_fragment>
void main() {
  // Distance to the body's footprint (a rounded rectangle), negative inside.
  vec2 half_ = vShadow.xy;
  float corner = min(0.35, min(half_.x, half_.y) * 0.5);
  vec2 q = abs(vMetres) - half_ + corner;
  float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - corner;
  // Deepest under the middle of the car (the sills and bumpers let some sky in), soft past the outline.
  float inside = 1.0 - smoothstep(-min(half_.x, half_.y) * 0.9, 0.0, d);
  float occlusion = mix(0.55, 0.85, inside) * (1.0 - smoothstep(-0.12, ${FADE}, d));
  gl_FragColor = vec4(vec3(0.0), occlusion * vShadow.z);
  #include <fog_fragment>
}`;

export function createContactShadows({ THREE, capacity = 64, strength = 0.62 } = {}) {
  if (!THREE) throw new TypeError('createContactShadows needs THREE');
  const geometry = new THREE.PlaneGeometry(1, 1).rotateX(-Math.PI / 2);
  const shadow = new THREE.InstancedBufferAttribute(new Float32Array(capacity * 4), 4);
  shadow.setUsage(THREE.DynamicDrawUsage);
  geometry.setAttribute('aShadow', shadow);
  const material = new THREE.ShaderMaterial({
    vertexShader: VERTEX,
    fragmentShader: FRAGMENT,
    uniforms: THREE.UniformsUtils.clone(THREE.UniformsLib.fog),
    transparent: true, depthWrite: false, fog: true,
    polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -4,
  });
  const mesh = new THREE.InstancedMesh(geometry, material, capacity);
  mesh.name = 'Vehicle_ContactShadows';
  mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
  mesh.frustumCulled = false;
  mesh.renderOrder = -1; // before the cars' glass and other see-through things
  mesh.count = 0;
  const matrix = new THREE.Matrix4(), position = new THREE.Vector3(), scale = new THREE.Vector3(), turn = new THREE.Quaternion();
  const up = new THREE.Vector3(0, 1, 0), bodyUp = new THREE.Vector3(), forward = new THREE.Vector3();
  let level = 1;

  return {
    mesh,
    get count() { return mesh.count; },
    // Start a frame's list.
    begin() { mesh.count = 0; },
    // One car: `position` its ground point (the model origin, between the tyres' contact patches), `quaternion` its body rotation,
    // `width` and `length` the body (m), `lift` its ride height above that point now (m: an airborne car's shadow fades), `ground`
    // the road height under it. A car on its side or roof casts none.
    add({ position: at, quaternion, width, length, lift = 0, ground = at[1] }) {
      if (mesh.count >= capacity) return false;
      const q = Array.isArray(quaternion) ? turn.fromArray(quaternion) : turn.copy(quaternion);
      const upright = bodyUp.set(0, 1, 0).applyQuaternion(q).y;
      const fadeAir = 1 - Math.min(1, Math.max(0, lift - 0.15) / 0.9);
      const opacity = strength * level * fadeAir * Math.min(1, Math.max(0, (upright - 0.55) / 0.3));
      if (opacity <= 0.01) return false;
      // Yaw only: the shadow lies on the road whatever the body's pitch and roll.
      forward.set(0, 0, 1).applyQuaternion(q);
      const yaw = Math.atan2(forward.x, forward.z);
      const i = mesh.count++;
      position.set(at[0] ?? at.x, (ground ?? at[1] ?? at.y) + 0.012, at[2] ?? at.z);
      matrix.compose(position, turn.setFromAxisAngle(up, yaw), scale.set(width + 2 * FADE_M, 1, length + 2 * FADE_M));
      mesh.setMatrixAt(i, matrix);
      shadow.setXYZW(i, width / 2, length / 2, opacity, 0);
      return true;
    },
    // Upload the frame's list.
    end() {
      mesh.instanceMatrix.needsUpdate = true;
      shadow.needsUpdate = true;
    },
    // The sky's share of the light (1 in daylight, less at night when lamps light the street from other directions).
    set level(value) { level = Math.max(0, Math.min(1, value)); },
    get level() { return level; },
    dispose() { geometry.dispose(); material.dispose(); mesh.dispose?.(); },
  };
}
