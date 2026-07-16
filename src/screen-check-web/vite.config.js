import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// getDisplayMedia требует secure context — localhost считается secure,
// поэтому dev-сервера vite достаточно (https не нужен для localhost).
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5180,
    host: true,
  },
})
