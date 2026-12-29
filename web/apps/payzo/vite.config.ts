import { resolve } from "node:path"
import { classTables, firstPaint } from "@payzo/ui/vite"
import tailwindcss from "@tailwindcss/vite"
import { tanstackRouter } from "@tanstack/router-plugin/vite"
import react from "@vitejs/plugin-react"
import { defineConfig } from "vite"
import { compression } from "vite-plugin-compression2"
import { pwa } from "./vite/pwa.ts"

// `pnpm dev` reloads the app as you edit it and uses the server of a running local stack.
const stack = process.env.PAYZO_URL ?? "http://localhost:8080"

export default defineConfig({
  plugins: [
    tanstackRouter({ target: "react", autoCodeSplitting: true }),
    react(),
    tailwindcss(),
    classTables(),
    firstPaint(),
    pwa(),
    // Brotli at its strongest is too slow to do for every visitor, so it is done once. Caddy sends
    // these copies, such as `index.js.br`. They are a sixth smaller than what it makes itself.
    compression({
      algorithms: ["brotliCompress"],
      include: /\.(html|js|css|svg|webmanifest|wasm)$/,
      logLevel: "silent",
    }),
  ],
  build: {
    rolldownOptions: {
      output: {
        codeSplitting: {
          // The packages that the first screen needs. They rarely change, so after most releases a
          // phone keeps this file and fetches only our own code again.
          groups: [
            {
              name: "packages",
              test: /node_modules/,
              tags: ["$initial"],
              priority: 3,
            },
            // Our own code that every first screen needs, in one file instead of a dozen tiny ones. It is smaller together.
            { name: "every-screen", tags: ["$initial"], priority: 2 },
            // The first screen with its picture and movements, and what the routes draw around it. A customer never fetches it, and
            // the phone doesn't keep it. So what customers need too comes in files of its own, and so does what these routes
            // show without a connection.
            { name: "logo", test: /ui\/src\/logo/, priority: 1 },
            { name: "use-language", test: /shared\/use-language/, priority: 1 },
            { name: "format", test: /ui\/src\/lib\/format/, priority: 2 },
            // What Home needs besides, in three files instead of twenty.
            {
              name: "home-parts",
              includeDependenciesRecursively: false, // others share them, also a visitor
              test: /shared\/(quiet-error|balance|api\/use-last-error)|payments\/(kind|list-movement|payment-row)\.|banks\/(news|account-detail)\.|ui\/src\/(list|badge|lib\/dates)\.|model\/passkeyOptionsResponse/,
              priority: 1,
            },
            // The offers on Home, with an empty place for one that comes later.
            {
              name: "update-offer",
              includeDependenciesRecursively: false,
              test: /install\/install-(offer|words)|icons\/app-icon|shared\/(offer-card|late-offer|focus-moves-on|releases\/update-offer)/,
              priority: 1,
            },
            // Everything about notifications except for their page, and how an open app hears of money. It comes after the first screen,
            // for whoever is signed in. The small message about that money has a file of its own, which comes with the first one.
            {
              name: "notifications",
              includeDependenciesRecursively: false,
              test: /shared\/notifications\/|features\/notifications\/(in-step|seen|use-switch-here|here-words|offer-words|notifications-offer|arrivals|arrivals-on-screen|arrival-words|news|tell-arrivals)\.|generated\/(notifications|arrivals|model\/(notifications|email|newEmail|arrivals)Response)\./,
              priority: 1,
            },
            // What stands in place of a screen that needs a bank account, a connection or a file that comes later.
            {
              name: "needs-bank",
              includeDependenciesRecursively: false,
              test: /banks\/needs-bank\.|shared\/late-part\.|i18n\/qr-words\./,
              priority: 1,
            },
            // What several ways to somebody share: their name, or why there is nobody.
            {
              name: "pay-words",
              includeDependenciesRecursively: false,
              test: /payments\/(pay-words|answer)\.|icons\/smartphone\.m?js/,
              priority: 1,
            },
            // The field for a code, for the sign-in and for an email address.
            {
              name: "received-code",
              test: /ui\/src\/(field|form|code-field)\.|sign-in\/received-code/,
              priority: 1,
            },
            {
              name: "customer-words",
              test: /\/(customer|account|payment)-words\./,
              priority: 1,
            },
            {
              name: "home-icons",
              test: /icons\/(arrow-(down-left|up-right)|landmark|ellipsis|x|clock|undo-2|octagon-exclamation-point|eye|eye-off|scan-face|delete|chevron-right)\.m?js/,
              priority: 1,
            },
            // Small ones that the page of a payment shares with others. Each would cost more by its name than it weighs.
            {
              name: "icons",
              test: /icons\/(copy|share|check)\.m?js/,
              priority: 1,
            },
            {
              name: "first-screen",
              test: /features\/sign-in\/(first-screen|brand-row|visitor-layout)|_visitor\/(sign-in\/)?route\.tsx\?tsr-split=component/,
            },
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
