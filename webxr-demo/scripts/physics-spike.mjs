import { cpus } from 'node:os';
import { run } from './physics-spike-scenes.mjs';

console.log(JSON.stringify({ runtime: process.version, cpu: cpus()[0]?.model,
  result: await run(() => process.memoryUsage()) }, null, 2));
