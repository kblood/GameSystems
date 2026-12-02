// Node module-resolution hook: the GameSystems extensions import bare packages (cannon-es, jolt-physics, three) that live in
// webxr-demo/node_modules. The harness loads the extension sources directly (no stale src/vendor copy), so bare specifiers
// requested by files outside webxr-demo are resolved as if requested from webxr-demo/.
import { pathToFileURL, fileURLToPath } from 'node:url';
import { resolve as resolvePath, dirname, sep } from 'node:path';

const demo = resolvePath(dirname(fileURLToPath(import.meta.url)), '../../..');
const anchor = pathToFileURL(resolvePath(demo, 'package.json')).href;
const bare = /^(?![./]|[a-z][a-z0-9+.-]*:)/i;

export function resolve(specifier, context, nextResolve) {
  if (bare.test(specifier) && context.parentURL?.startsWith('file:') &&
      !fileURLToPath(context.parentURL).startsWith(demo + sep)) {
    return nextResolve(specifier, { ...context, parentURL: anchor });
  }
  return nextResolve(specifier, context);
}
