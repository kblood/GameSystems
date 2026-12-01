import { fileURLToPath } from 'node:url';
import { mergeConfig } from 'vite';
import demo from './vite.config.js';

export default mergeConfig(demo, {
  build: { rollupOptions: { input: { drive: fileURLToPath(new URL('./drive.html', import.meta.url)) } } },
});
