import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  optimizeDeps: { include: ['three', 'three/addons/controls/OrbitControls.js', 'three/addons/loaders/GLTFLoader.js'] },
  server: { port: 5173, strictPort: true },
  // Unit tests only; Playwright specs in tests/, tests-system/, systest-fr/ run with `npx playwright test`.
  test: { include: ['src/**/*.test.{ts,tsx}'] },
});
