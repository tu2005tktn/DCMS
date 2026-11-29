/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  optimizeDeps: { include: ['three', 'three/addons/controls/OrbitControls.js', 'three/addons/loaders/GLTFLoader.js'] },
  server: { port: 5173, strictPort: true },
  // Vitest runs unit tests next to the code (src/**/*.test.ts[x]) only; *.spec.ts files under tests/, tests-system/
  // and systest-fr/ are Playwright browser tests (npm run test:e2e). No unit test exists yet, so an empty run passes.
  test: { include: ['src/**/*.test.{ts,tsx}'], passWithNoTests: true },
});
