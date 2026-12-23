/// <reference types="vitest/config" />
import { defineConfig, type Plugin } from 'vite'
import react from '@vitejs/plugin-react'
import path from 'path'

// Mã phiên bản của bản build: CI/CD truyền APP_VERSION (git SHA); build tay thì dùng thời điểm build.
// Client so sánh với /version.json để hiện nút "Cập nhật phiên bản mới" (giống PWA trên mobile).
const appVersion = process.env.APP_VERSION?.trim() || new Date().toISOString().replace(/\D/g, '').slice(0, 14)

const appVersionPlugin = (): Plugin => ({
  name: 'hr-app-version',
  apply: 'build',
  generateBundle() {
    this.emitFile({
      type: 'asset',
      fileName: 'version.json',
      source: JSON.stringify({ version: appVersion, builtAt: new Date().toISOString() }),
    })
  },
})

// https://vitejs.dev/config/
export default defineConfig({
  plugins: [react(), appVersionPlugin()],
  define: {
    __APP_VERSION__: JSON.stringify(appVersion),
  },
  resolve: {
    dedupe: ['react', 'react-dom'],
    alias: {
      '@': path.resolve(import.meta.dirname, './src'),
    },
  },
  build: {
    rollupOptions: {
      output: {
        // Tách thư viện ổn định ra chunk riêng: deploy code mới không làm trình duyệt tải lại cả vendor
        manualChunks: {
          'vendor-react': ['react', 'react-dom', 'react-router-dom', 'react-helmet-async'],
          'vendor-i18n': ['i18next', 'react-i18next'],
          'vendor-signalr': ['@microsoft/signalr'],
          'vendor-misc': ['axios', 'dompurify'],
        },
      },
    },
  },
  // Kiểm thử bằng Vitest: `npm test`. jsdom giả lập trình duyệt (localStorage, window) cho các service.
  test: {
    environment: 'jsdom',
    include: ['src/**/*.{spec,test}.{ts,tsx}'],
  },
  server: {
    host: '0.0.0.0',
    port: 5175,
    proxy: {
      '/api': {
        target: 'http://127.0.0.1:5082',
        changeOrigin: true,
      },
      '/hubs': {
        target: 'http://127.0.0.1:5082',
        ws: true,
        changeOrigin: true,
      },
      '/uploads': {
        target: 'http://127.0.0.1:5082',
        changeOrigin: true,
      },
      '/recordings': {
        target: 'http://127.0.0.1:5082',
        changeOrigin: true,
      }
    }
  }
})
