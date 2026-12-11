// GameSystems LOD kit: programmatic API. Engine-free (Node >= 20, gltf-transform, meshoptimizer, sharp, gltf-validator).
//   import { runKit } from 'GameSystems/tools/lod/index.mjs';
//   const report = await runKit({ input: 'export/vehicles/skarv_gt.glb', hints: 'export/vehicles/skarv_gt.lod.json' });
//   if (!report.ok) console.log(report.checks.failed, report.warnings);
export { runKit, KIT_VERSION } from './lib/kit.mjs';
export { buildLevel, decide, vertexLocks } from './lib/build.mjs';
export { mergeGroups } from './lib/merge.mjs';
export { runChecks } from './lib/checks.mjs';
export { DEFAULT_CHECKS, PRESET_DIR, hintsBeside, loadHints, locked, matcher, resolveHints, validateHints } from './lib/hints.mjs';
export { boundsDriftPct, getIO, summarize, validateBytes } from './lib/inspect.mjs';
export { diffImage, makeViews, maskDiff, partsBounds, render, sceneParts } from './lib/raster.mjs';
export { erode, modelSilhouette, partSilhouettes, popAtDistance, popFromImages, screenPixels, seeThrough } from './lib/silhouette.mjs';
export { addBackers, gridRectangles } from './lib/backers.mjs';
export { quantizeLevel } from './lib/quantize.mjs';
export { countFlippedFaces, rebuildNormals, removeFlippedFaces, repairNormals, shadingStats } from './lib/normals.mjs';
export { mirrorIndices, mirrorPairs } from './lib/symmetry.mjs';
export { viewDirections, visibleParts } from './lib/visibility.mjs';
export { composeSheet } from './lib/sheet.mjs';
export { starterHints } from './lib/starter.mjs';
