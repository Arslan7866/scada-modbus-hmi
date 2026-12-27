import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

const backend = process.env.SCADA_BACKEND ?? 'http://localhost:5101'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5171,
    strictPort: true,
    proxy: {
      '/api': backend,
      '/hubs': { target: backend, ws: true },
    },
  },
  preview: {
    port: 5171,
    proxy: {
      '/api': backend,
      '/hubs': { target: backend, ws: true },
    },
  },
})
