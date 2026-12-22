import { resolve } from "node:path"
import { firstPaint } from "@payzo/ui/vite"
import tailwindcss from "@tailwindcss/vite"
import { tanstackRouter } from "@tanstack/router-plugin/vite"
import react from "@vitejs/plugin-react"
import { defineConfig } from "vite"
import { brotliCopies } from "./vite/brotli.ts"
import { manifest } from "./vite/manifest.ts"
import { serviceWorker } from "./vite/service-worker.ts"

// `pnpm dev` reloads the app as you edit it and uses the server of a running local stack.
const stack = process.env.PAYZO_URL ?? "http://localhost:8080"

export default defineConfig({
  plugins: [
    tanstackRouter({ target: "react", autoCodeSplitting: true }),
    react(),
    tailwindcss(),
    firstPaint(),
    manifest(),
    serviceWorker(),
    brotliCopies(),
  ],
  build: {
    rolldownOptions: {
      output: {
        codeSplitting: {
          // The packages that the first screen needs. They rarely change, so after most releases a
          // phone keeps this file and fetches only our own code again.
          groups: [
            { name: "packages", test: /node_modules/, tags: ["$initial"] },
          ],
        },
      },
    },
  },
  resolve: { alias: { "@": resolve(import.meta.dirname, "src") } },
  server: {
    port: Number(process.env.PAYZO_DEV_PORT ?? 5173),
    proxy: { "/api": stack, "/telemetry": stack },
  },
})
