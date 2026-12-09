import { defineConfig } from 'vitest/config';

// Frontend birim testleri: servisler gerçek backend'e gitmez, fetch taklit edilir (mock).
export default defineConfig({
  test: {
    environment: 'happy-dom',          // sessionStorage, FormData, File gibi tarayıcı API'leri
    include: ['tests/**/*.test.js'],
    env: {
      VITE_API_BASE_URL: 'http://api.test'
    },
    restoreMocks: true,
    unstubGlobals: true,
    unstubEnvs: true
  }
});
