import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Dev: `npm run dev` serves the UI and forwards /api to the .NET server.
// Build: output goes straight into the server's wwwroot, so the server serves one URL.
export default defineConfig({
  plugins: [react()],
  server: {
    host: true,
    proxy: {
      '/api': 'http://localhost:5080',
    },
  },
  build: {
    outDir: '../server/src/LocalGaming.Server/wwwroot',
    emptyOutDir: true,
  },
})
